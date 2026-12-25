using Game.Server.Accounts;
using Game.Server.Admin;
using Game.Server.Events;
using Game.Server.World;
using Game.Shared.Premium;
using Game.Shared.Vocabulary;

namespace Game.Server.Premium;

/// <summary><c>PremiumBalanceChanged</c> (T-1053): <paramref name="Account"/>'s premium currency is now <paramref name="Balance"/> (paid and earned together: what the client shows).</summary>
public sealed record PremiumBalanceChanged(Guid Account, long Balance) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.PremiumBalanceChanged;
}

/// <summary><c>PremiumShortfall</c> (T-1053, ADR-008 R17): the refund of <paramref name="OrderId"/> could not take <paramref name="Unrecovered"/> from <paramref name="Account"/> (spent already). For staff.</summary>
public sealed record PremiumShortfall(Guid Account, string OrderId, long Unrecovered, long LedgerId) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.PremiumShortfall;
}

/// <summary>
/// The premium currency's service (T-1053, ADR-008 R9-R14, R17): every grant, spend, refund and staff change goes through it to the store (<see cref="IPremiumStore"/>), and what came of it is
/// told on its event bus (rule 7): <see cref="PremiumBalanceChanged"/> after every change that was made (the gateway sends the account's sessions their balance), and
/// <see cref="PremiumShortfall"/> after a refund that could not take everything back. It knows nothing of pesos, bags, trades, stalls, storage or drops, and none of them know it (R10).
/// Thread-safe; never called on a tick thread (the store may wait for the database). Logs ids and amounts, never a name.
/// </summary>
public sealed class PremiumWallet
{
    private readonly object _raise = new();
    private readonly IServerLog _log;
    private readonly TimeProvider _time;

    /// <summary>Creates the service over <paramref name="store"/>.</summary>
    public PremiumWallet(IPremiumStore store, IServerLog log, TimeProvider time)
    {
        Store = store;
        _log = log;
        _time = time;
        Bus = new EventBus((e, ex) => log.Error($"[premium] a handler of {e.Name} failed", ex));
    }

    /// <summary>The store (reads: the admin API's balance and ledger).</summary>
    public IPremiumStore Store { get; }

    /// <summary>The wallet's event bus, for subscribing (at setup). Dispatched at once, on the caller's thread, one event at a time.</summary>
    public EventBus Bus { get; }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    /// <summary>A grant for <paramref name="reason"/> (a store order, an ad reward, a pass reward), unique by <paramref name="refId"/>: a repeat pays nothing.</summary>
    public Task<PremiumResult> GrantAsync(Guid account, string reason, string refId, long amount, CancellationToken cancellation) =>
        TellAsync(Store.GrantAsync(new PremiumChange(account, reason, refId, amount, Now), cancellation));

    /// <summary>
    /// A purchase of the catalogue entry <paramref name="entryId"/> at <paramref name="price"/> for the account on <paramref name="world"/>, unique by the client's <paramref name="requestId"/>, and
    /// its <paramref name="delivery"/>: both or neither.
    /// </summary>
    public Task<PremiumResult> SpendAsync(Guid account, string world, string entryId, string requestId, long price, PremiumDelivery delivery, CancellationToken cancellation) =>
        TellAsync(Store.SpendAsync(new PremiumChange(account, PremiumReasons.Purchase, requestId, price, Now) { World = world, EntryId = entryId }, delivery, cancellation));

    /// <summary>A store order refunded or charged back: what it granted is taken back, down to zero; a shortfall is logged and raised for staff.</summary>
    public async Task<PremiumResult> RefundAsync(string orderId, CancellationToken cancellation)
    {
        var result = await TellAsync(Store.RefundAsync(orderId, Now, cancellation)).ConfigureAwait(false);
        if (result is { Outcome: PremiumOutcomes.Done, Entry: { Unrecovered: > 0 } row })
        {
            _log.Warn($"[premium] the refund of an order of {row.Account} left {row.Unrecovered} unrecovered (spent already); ledger row {row.Id} is for staff to decide.");
            Raise(new PremiumShortfall(row.Account, orderId, row.Unrecovered, row.Id));
        }
        return result;
    }

    /// <summary>Staff give <paramref name="amount"/> (earned) with the audit row <paramref name="audit"/> makes, unique by the admin request id.</summary>
    public Task<PremiumResult> StaffGrantAsync(Guid account, string requestId, long amount, Func<PremiumBalance, PremiumBalance, AuditDraft> audit, CancellationToken cancellation) =>
        TellAsync(Store.GrantAsync(new PremiumChange(account, PremiumReasons.StaffGrant, requestId, amount, Now) { Audit = audit }, cancellation));

    /// <summary>Staff take <paramref name="amount"/> (no more than the balance) with the audit row <paramref name="audit"/> makes, unique by the admin request id.</summary>
    public Task<PremiumResult> StaffRevokeAsync(Guid account, string requestId, long amount, Func<PremiumBalance, PremiumBalance, AuditDraft> audit, CancellationToken cancellation) =>
        TellAsync(Store.RevokeAsync(new PremiumChange(account, PremiumReasons.StaffRevoke, requestId, amount, Now) { Audit = audit }, cancellation));

    /// <summary>A game started for <paramref name="account"/> (null: a dev login, which has none): its balance is read in the background and raised, so its session is told.</summary>
    public void Welcomed(Guid? account)
    {
        if (account is { } id) _ = Task.Run(() => WelcomeAsync(id, CancellationToken.None));
    }

    /// <summary><see cref="Welcomed"/>, awaited (tests).</summary>
    public async Task WelcomeAsync(Guid account, CancellationToken cancellation)
    {
        try
        {
            var balance = await Store.BalanceAsync(account, cancellation).ConfigureAwait(false);
            Raise(new PremiumBalanceChanged(account, balance.Total));
        }
        catch (StoreUnavailableException e)
        {
            _log.Warn($"[premium] the balance of {account} could not be read: {e.Message}.");
        }
    }

    private async Task<PremiumResult> TellAsync(Task<PremiumResult> change)
    {
        var result = await change.ConfigureAwait(false);
        if (result is { Outcome: PremiumOutcomes.Done, Entry: { } row }) Raise(new PremiumBalanceChanged(row.Account, result.Balance.Total));
        return result;
    }

    private void Raise<T>(T e) where T : IGameEvent
    {
        lock (_raise)
        {
            Bus.Publish(e);
            Bus.Dispatch();
        }
    }
}
