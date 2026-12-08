using Game.Server.Accounts;
using Game.Server.Chat;
using Game.Server.Net;
using Game.Server.World;
using Game.Server.World.Storage;
using Game.Shared.Definitions;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Server.Storage;

/// <summary>
/// Personal storage (T-818, ARCHITECTURE §6.8.1): a bank opened at an NPC's <c>storage</c> service and shared by the characters of one account. It takes the guild storage's road (T-905,
/// ADR-002 row 480) with the account as owner:
/// <list type="bullet">
/// <item><b>Open</b>: when the service opens (the dialogue's <c>open_service</c>, its fee paid with the choice) the gateway calls <see cref="ShowAsync"/>; the storage is read and sent.</item>
/// <item><b>A move</b>: (1) a hold in the database: the account's storage locked, the room or the stock checked, a withdrawal's entry or currency taken out of the storage; (2) the bag's side on
/// the tick (<see cref="StorageTransfer"/>), where the open service and the NPC's range are checked too; (3) the character's save that has that side settles the hold in its transaction. A
/// refusal on the tick, a tick that never runs it, or a save that never lands undoes the hold; a crash leaves the hold to the character's next claim, which undoes it.</item>
/// <item><b>Answers</b>: a landed move is answered with the storage read again (<c>storage</c>); a refusal with <c>rejected</c> and a "Storage reasons" term. The bag changes on the
/// tick and arrives as an <c>inventory_changed</c>, as for every change.</item>
/// </list>
/// Each account's moves go one after the other (a session hands them over in order); an account has a rate limit of its own. Thread-safe; every call runs in the caller's task.
/// </summary>
public sealed class PersonalStorage
{
    private readonly IPersonalStorageStore _store;
    private readonly Func<long> _newId;
    private readonly Func<IIntent, bool> _enqueue;
    private readonly int _waitMs;
    private readonly TimeProvider _time;
    private readonly IServerLog _log;
    private readonly ChatLimits _limits;

    /// <summary>
    /// Creates the service. <paramref name="enqueue"/> queues a tick intent (the gateway's); <paramref name="waitMs"/> is how long a move waits for its tick; <paramref name="intentsPerMinute"/>
    /// and <paramref name="burst"/> are each account's rate limit.
    /// </summary>
    public PersonalStorage(StorageBalanceDef settings, IPersonalStorageStore store, Func<long> newId, Func<IIntent, bool> enqueue, int waitMs, double intentsPerMinute, int burst,
        TimeProvider time, IServerLog log)
    {
        Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _newId = newId ?? throw new ArgumentNullException(nameof(newId));
        _enqueue = enqueue ?? throw new ArgumentNullException(nameof(enqueue));
        _waitMs = waitMs;
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _limits = new ChatLimits(new ChatOptions { LinesPerMinute = intentsPerMinute, Burst = burst }, time);
    }

    /// <summary>T-1022: told the crafter's stamp of an entry on its way into a bag, so its name is known when the bag shows it. Null: nothing is told.</summary>
    public Game.Server.World.Inventory.CrafterDirectory? Crafters { get; set; }

    /// <summary>The storage's settings (<c>balance.yaml</c> <c>storage</c>).</summary>
    public StorageBalanceDef Settings { get; }

    /// <summary>The storage message of <paramref name="view"/>.</summary>
    public StorageMessage Message(PersonalStorageView view) => new(Settings.MaxEntries, view.Currency,
        view.Entries.Select(e => new InventoryEntryRecord(e.Id, e.ItemId, e.Quantity, null, e.Cards.Count == 0 ? null : e.Cards, e.Refine)).ToList());

    /// <summary>
    /// A <c>storage</c> service opened for <paramref name="peer"/>: its account's storage, sent. Nothing for a dev login (no account: its moves are refused <c>unavailable</c>) or when the
    /// database does not answer (the window shows nothing; a move says why). Never throws.
    /// </summary>
    public async Task ShowAsync(ChatPeer peer, CancellationToken cancellation)
    {
        if (peer.AccountId is not { } account) return;
        try
        {
            Post(peer, Message(await _store.ReadAsync(account, cancellation).ConfigureAwait(false)));
        }
        catch (StoreUnavailableException e)
        {
            _log.Warn($"[storage] the storage of {account} could not be read ({e.Message}).");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // the session ended
        }
    }

    /// <summary>
    /// One storage message of <paramref name="peer"/> (a character that plays now): a deposit or a withdrawal. Never throws for what a client sent; a database that does not answer refuses
    /// it as <c>unavailable</c>.
    /// </summary>
    public async Task HandleAsync(ChatPeer peer, ClientMessage message, CancellationToken cancellation)
    {
        var (entry, quantity, currency) = message switch
        {
            StorageDepositMessage d => (d.Entry, d.Quantity, d.Currency),
            StorageWithdrawMessage w => (w.Entry, w.Quantity, w.Currency),
            _ => (null, 0, 0L),
        };
        if (message is not (StorageDepositMessage or StorageWithdrawMessage)) return;
        string? refusal;
        try
        {
            refusal = await MoveAsync(peer, message, entry, quantity, currency, cancellation).ConfigureAwait(false);
        }
        catch (StoreUnavailableException e)
        {
            _log.Warn($"[storage] a move of {peer.AccountId} was not made ({e.Message}).");
            refusal = StorageReasons.Unavailable;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return;   // the session ended: a hold made before is undone by RunAsync, or by the next claim
        }
        if (refusal is not null) Post(peer, new RejectedMessage(message.Type, refusal, null, Entry: entry));
    }

    private async Task<string?> MoveAsync(ChatPeer peer, ClientMessage message, long? entry, int quantity, long currency, CancellationToken cancellation)
    {
        if (peer.AccountId is not { } account || peer.CharacterId is not { } character) return StorageReasons.Unavailable;   // a dev login has no stored account
        if (!_limits.TryTake(ChatLimits.Of(account), out _)) return StorageReasons.RateLimited;
        if (!Valid(entry, quantity, currency)) return StorageReasons.ItemGone;
        var now = _time.GetUtcNow().UtcDateTime;
        StorageTransfer transfer;
        if (message is StorageDepositMessage)
        {
            var hold = await _store.HoldDepositAsync(account, character, entry is not null, currency, Settings.MaxEntries, Settings.MaxCurrency, now, cancellation).ConfigureAwait(false);
            if (hold.Refusal is not null) return hold.Refusal;
            transfer = new StorageTransfer(peer.Character, hold.Hold, account, GuildStorageMoves.Deposit, entry, quantity, null, currency);
        }
        else
        {
            var hold = await _store.HoldWithdrawAsync(account, character, entry, quantity, currency, _newId, now, cancellation).ConfigureAwait(false);
            if (hold.Refusal is not null) return hold.Refusal;
            if (Crafters is not null && hold.Entry?.Crafter is { } crafter) await Crafters.PrimeAsync([crafter], CancellationToken.None).ConfigureAwait(false);   // the hold is made: not given up with the connection
            transfer = new StorageTransfer(peer.Character, hold.Hold, account, GuildStorageMoves.Withdraw, null, 0, hold.Entry, entry is null ? currency : 0);
        }
        var reason = await RunAsync(transfer).ConfigureAwait(false);
        if (reason is not null) return reason;
        _log.Info($"[storage] {transfer.Move} by {character} of account {account} landed (hold {transfer.Hold}).");
        try
        {
            Post(peer, Message(await _store.ReadAsync(account, CancellationToken.None).ConfigureAwait(false)));
        }
        catch (StoreUnavailableException e)
        {
            _log.Warn($"[storage] the storage of {account} could not be read after a move ({e.Message}).");   // it landed; the next open shows it
        }
        return null;
    }

    /// <summary>Exactly one of an entry (with at least one unit) and currency.</summary>
    private static bool Valid(long? entry, int quantity, long currency) => entry is not null ? quantity >= 1 && currency == 0 : currency > 0;

    /// <summary>The bag's side on the tick, then the save; the hold is undone when either does not happen. Null when it landed.</summary>
    private async Task<string?> RunAsync(StorageTransfer transfer)
    {
        string? reason;
        if (!_enqueue(transfer)) reason = StorageReasons.Unavailable;
        else
        {
            var done = transfer.Done;
            if (await Task.WhenAny(done, Task.Delay(TimeSpan.FromMilliseconds(_waitMs), _time)).ConfigureAwait(false) != done && transfer.TryAbandon()) reason = StorageReasons.Unavailable;
            else reason = await done.ConfigureAwait(false);
        }
        if (reason is null && !await transfer.Note!.Landed.ConfigureAwait(false)) reason = StorageReasons.Unavailable;   // the stay ended before the save: neither side moved
        if (reason is null) return null;
        try
        {
            await _store.ReleaseAsync(transfer.Hold, CancellationToken.None).ConfigureAwait(false);
        }
        catch (StoreUnavailableException e)
        {
            _log.Warn($"[storage] hold {transfer.Hold} of account {transfer.Account} not undone now ({e.Message}): the character's next claim undoes it.");
        }
        return reason;
    }

    private static void Post(ChatPeer peer, ServerMessage message) => peer.Sink.Post(message, ProtocolJson.ToBytes(message));
}
