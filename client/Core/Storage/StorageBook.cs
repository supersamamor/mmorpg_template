using System;
using Game.Client.Core.Guild;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Client.Core.Storage;

/// <summary>
/// The account's personal storage as the server last sent it (T-818, ARCHITECTURE §6.8.1): what it holds, while a <c>storage</c> service is open. A plain holder the storage window draws
/// from; the server decides every move. <see cref="Version"/> moves on every change so the window redraws only then.
/// </summary>
public sealed class StorageBook
{
    /// <summary>Moves on every change.</summary>
    public int Version { get; private set; }

    /// <summary>The storage as last sent, or null before the service sent it (and after it closed).</summary>
    public StorageMessage? Storage { get; private set; }

    /// <summary>The last refused move, as words, until the next storage arrives; null when there is none.</summary>
    public string? Notice { get; private set; }

    /// <summary>A <c>storage</c> arrived: the answer to the service opening, or to a move that landed.</summary>
    public void Apply(StorageMessage storage)
    {
        Storage = storage;
        Notice = null;
        Version++;
    }

    /// <summary>A move was refused: <paramref name="words"/> say why (the window shows them under its heading).</summary>
    public void Refused(string words)
    {
        Notice = words;
        Version++;
    }

    /// <summary>T-1046: the player asked for another move: the last refusal's words go (they stay beside the buttons only until the next move).</summary>
    public void Moving()
    {
        if (Notice is null) return;
        Notice = null;
        Version++;
    }

    /// <summary>The service closed (walked away, the dialogue ended, or the server said so): the window closes and forgets what it showed.</summary>
    public void Close()
    {
        if (Storage is null && Notice is null) return;
        Storage = null;
        Notice = null;
        Version++;
    }

    /// <summary>Forgets everything (a new login).</summary>
    public void Reset() => Close();
}

/// <summary>
/// What the storage window shows and sends, whichever storage it is (T-818): the guild's (T-905) or the account's personal one. The window is one; its source decides what is there, what this
/// player may do, and where a move goes.
/// </summary>
public interface IStorageSource
{
    /// <summary>True while this storage can be shown at all (in a guild; a storage service open).</summary>
    bool Available { get; }

    /// <summary>True when the window opens by itself once the storage arrives (a service an NPC opened), rather than from a button.</summary>
    bool OpensItself { get; }

    /// <summary>True when this kind of storage has a log (the guild's).</summary>
    bool HasLog { get; }

    /// <summary>Moves whenever what the window shows from this source changed (the bag is the window's own concern).</summary>
    int Version { get; }

    /// <summary>The storage as last sent, in the window's shape (no log for a personal storage), or null before it arrived.</summary>
    GuildStorageMessage? Storage { get; }

    /// <summary>Words to show under the heading (a refused move), or null.</summary>
    string? Notice { get; }

    /// <summary>Whether this player may do what a "Guild permissions" term names here; a personal storage allows everything but the log (it has none).</summary>
    bool May(string permission);

    /// <summary>The window opened.</summary>
    void Opened();

    /// <summary>The window was closed (by the player, or because the storage went away).</summary>
    void Closed();

    /// <summary>Puts units of a bag entry in.</summary>
    void Deposit(long entry, int quantity);

    /// <summary>Takes units of a storage entry out.</summary>
    void Withdraw(long entry, int quantity);

    /// <summary>Puts coins in.</summary>
    void DepositCurrency(long amount);

    /// <summary>Takes coins out.</summary>
    void WithdrawCurrency(long amount);
}

/// <summary>The guild's storage (T-905): opened from the guild panel, its permissions the rank's, kept fresh by renewals while open (T-810).</summary>
public sealed class GuildStorageSource(ClientSession session) : IStorageSource
{
    private GuildBook Guild => session.Guild;

    /// <inheritdoc />
    public bool Available => Guild.InGuild;

    /// <inheritdoc />
    public bool OpensItself => false;

    /// <inheritdoc />
    public bool HasLog => true;

    /// <inheritdoc />
    public int Version => unchecked(Guild.Version * 397 + Guild.StorageVersion);

    /// <inheritdoc />
    public GuildStorageMessage? Storage => Guild.Storage;

    /// <inheritdoc />
    public string? Notice => null;   // the guild's refusals go to the flash line, as every guild refusal does

    /// <inheritdoc />
    public bool May(string permission) => Guild.May(permission);

    /// <inheritdoc />
    public void Opened() => session.OpenGuildStorage();

    /// <inheritdoc />
    public void Closed() => session.CloseGuildStorage();

    /// <inheritdoc />
    public void Deposit(long entry, int quantity) => session.DepositToGuild(entry, quantity);

    /// <inheritdoc />
    public void Withdraw(long entry, int quantity) => session.WithdrawFromGuild(entry, quantity);

    /// <inheritdoc />
    public void DepositCurrency(long amount) => session.DepositCurrencyToGuild(amount);

    /// <inheritdoc />
    public void WithdrawCurrency(long amount) => session.WithdrawCurrencyFromGuild(amount);
}

/// <summary>
/// The account's personal storage (T-818): the window opens when a storage NPC's service sends it and closes when the service ends; closing the window ends the dialogue, so the service
/// closes too. Every move is allowed here (the server checks the service, the room and the bag).
/// </summary>
public sealed class PersonalStorageSource(ClientSession session) : IStorageSource
{
    private GuildStorageMessage? _shaped;
    private StorageMessage? _from;

    /// <inheritdoc />
    public bool Available => session.Dialogue.Service == ServiceIds.Storage && session.Storage.Storage is not null;

    /// <inheritdoc />
    public bool OpensItself => true;

    /// <inheritdoc />
    public bool HasLog => false;

    /// <inheritdoc />
    public int Version => session.Storage.Version;

    /// <inheritdoc />
    public GuildStorageMessage? Storage
    {
        get
        {
            var now = session.Storage.Storage;
            if (!ReferenceEquals(now, _from))
            {
                _from = now;
                _shaped = now is null ? null : new GuildStorageMessage(now.Size, now.Currency, now.Entries, null);
            }
            return _shaped;
        }
    }

    /// <inheritdoc />
    public string? Notice => session.Storage.Notice;

    /// <inheritdoc />
    public bool May(string permission) => !string.Equals(permission, GuildPermissions.StorageLog, StringComparison.Ordinal);

    /// <inheritdoc />
    public void Opened()
    {
    }

    /// <inheritdoc />
    public void Closed() => session.CloseStorage();

    /// <inheritdoc />
    public void Deposit(long entry, int quantity)
    {
        session.Storage.Moving();
        session.DepositToStorage(entry, quantity);
    }

    /// <inheritdoc />
    public void Withdraw(long entry, int quantity)
    {
        session.Storage.Moving();
        session.WithdrawFromStorage(entry, quantity);
    }

    /// <inheritdoc />
    public void DepositCurrency(long amount)
    {
        session.Storage.Moving();
        session.DepositCurrencyToStorage(amount);
    }

    /// <inheritdoc />
    public void WithdrawCurrency(long amount)
    {
        session.Storage.Moving();
        session.WithdrawCurrencyFromStorage(amount);
    }
}
