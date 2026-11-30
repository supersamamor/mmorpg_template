using Game.Shared.Items;

namespace Game.Server.Storage;

/// <summary>
/// One move between a character and its account's personal storage (T-818), as the character's save carries it: the hold the store made (<see cref="Hold"/>), the account, the
/// "Guild storage moves" term (<c>deposit</c>, <c>withdraw</c>: the same two words), the entry (for a deposit: as it leaves the bag, set on the tick; for a withdrawal: as it left the
/// storage) and the currency. The save that first has the bag's side lands the storage's side in its transaction (rule 10).
/// </summary>
public sealed record PersonalStorageMove(Guid Hold, Guid Account, string Move, InventoryEntry? Entry, long Currency);

/// <summary>What a hold came to (T-818): a refusal ("Storage reasons"), or the hold's token, and for a withdrawal of an item the entry taken out (with its id in the bag to be).</summary>
public sealed record PersonalStorageHold(string? Refusal, Guid Hold = default, InventoryEntry? Entry = null)
{
    /// <summary>A refusal.</summary>
    public static PersonalStorageHold Refused(string reason) => new(reason);
}

/// <summary>An account's personal storage (T-818): its entries (oldest first) and currency. Moves under way are not in it.</summary>
public sealed record PersonalStorageView(long Currency, IReadOnlyList<InventoryEntry> Entries);

/// <summary>
/// Personal storage in the database (T-818), the road of guild storage (T-905, ADR-002 row 480): a move is a hold made in one transaction that locks the account's storage and checks the
/// room and the stock, then the character's save that has the bag's side settles the hold in its own transaction. A hold whose save never lands is undone (<see cref="ReleaseAsync"/>, and at
/// the character's next claim). Every method throws <see cref="Accounts.StoreUnavailableException"/> when the database does not answer.
/// </summary>
public interface IPersonalStorageStore
{
    /// <summary>The storage of <paramref name="account"/> (empty when it never held anything).</summary>
    Task<PersonalStorageView> ReadAsync(Guid account, CancellationToken cancellation);

    /// <summary>
    /// A deposit's hold by <paramref name="character"/>: a place when <paramref name="item"/>, and room for <paramref name="currency"/>. Refusal: <c>storage_full</c> (<paramref name="size"/>
    /// entries, or more than <paramref name="maxCurrency"/>).
    /// </summary>
    Task<PersonalStorageHold> HoldDepositAsync(Guid account, Guid character, bool item, long currency, int size, long maxCurrency, DateTime now, CancellationToken cancellation);

    /// <summary>
    /// A withdrawal's hold by <paramref name="character"/>: the entry (all of it, or <paramref name="quantity"/> units of a stack as a new entry with an id from <paramref name="newId"/>) or
    /// <paramref name="currency"/> leave the storage now. Refusal: <c>item_gone</c> (no such entry, too few units, too little currency).
    /// </summary>
    Task<PersonalStorageHold> HoldWithdrawAsync(Guid account, Guid character, long? entry, int quantity, long currency, Func<long> newId, DateTime now, CancellationToken cancellation);

    /// <summary>Undoes a hold whose bag side never happened (or whose save will never land): a withdrawal's entry and currency go back. Nothing when it was settled already.</summary>
    Task ReleaseAsync(Guid hold, CancellationToken cancellation);
}
