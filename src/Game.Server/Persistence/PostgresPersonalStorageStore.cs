using Game.Server.Accounts;
using Game.Server.Storage;
using Game.Shared.Items;
using Game.Shared.Vocabulary;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Game.Server.Persistence;

/// <summary>
/// Personal storage in PostgreSQL (T-818): the one table <c>account_storage</c> (<see cref="AccountStorageRow"/>: a head row with the currency, entries, and moves under way). A hold takes the
/// account's head row (<c>FOR UPDATE</c>, made at the first hold) and then reads the storage, so two of an account's characters moving at once on two server processes are run one after the
/// other: the last unit cannot be taken twice and the room cannot be given twice. The character's save settles the hold in its own transaction (<see cref="LandAsync"/>), so the bag's side and the
/// storage's side land together or not at all; a hold whose save never lands is undone by <see cref="ReleaseAsync"/> or at the next claim of a character of the account
/// (<see cref="ReleaseHoldsAtClaimAsync"/>), when no older stay of the mover can save any more. This is guild storage's road (T-905, <c>PostgresGuildStorageStore</c>) with the account as owner.
/// <para>T-819 (ADR-004 point 4, ADR-002 row 601): the storage is the account's on one world. Every row carries its <c>world_id</c>, the head index and every account filter are on
/// (account, world), and this store serves <paramref name="world"/>, the world this process is. A save lands a move on the world of the character that made it.</para>
/// </summary>
public sealed class PostgresPersonalStorageStore(GameDatabase database, string world = WorldIds.Main) : IPersonalStorageStore
{
    /// <inheritdoc />
    public Task<PersonalStorageView> ReadAsync(Guid account, CancellationToken cancellation) => RunAsync(async db =>
    {
        var currency = await db.AccountStorage.Where(s => s.AccountId == account && s.WorldId == world && s.ItemId == null && s.HoldId == null).Select(s => (long?)s.Currency)
            .SingleOrDefaultAsync(cancellation).ConfigureAwait(false) ?? 0;
        var entries = await db.AccountStorage.AsNoTracking().Where(s => s.AccountId == account && s.WorldId == world && s.HoldId == null && s.ItemId != null && s.EntryId != null).OrderBy(s => s.Id)
            .ToListAsync(cancellation).ConfigureAwait(false);
        return new PersonalStorageView(currency, entries.Select(Entry).ToList());
    });

    /// <inheritdoc />
    public Task<PersonalStorageHold> HoldDepositAsync(Guid account, Guid character, bool item, long currency, int size, long maxCurrency, DateTime now, CancellationToken cancellation) =>
        RunAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
            var head = await LockHeadAsync(db, account, world, now, cancellation).ConfigureAwait(false);
            if (item && await PlacesAsync(db, account, world, cancellation).ConfigureAwait(false) >= size) return PersonalStorageHold.Refused(StorageReasons.StorageFull);
            if (currency > 0)
            {
                var coming = await db.AccountStorage.Where(s => s.AccountId == account && s.WorldId == world && s.HoldId != null && s.HoldMove == GuildStorageMoves.Deposit && s.ItemId == null)
                    .SumAsync(s => (long?)s.Currency, cancellation).ConfigureAwait(false) ?? 0;
                if (currency > maxCurrency - head.Currency - coming) return PersonalStorageHold.Refused(StorageReasons.StorageFull);
            }
            var hold = Guid.NewGuid();
            db.AccountStorage.Add(new AccountStorageRow
            {
                AccountId = account, WorldId = world, ItemId = item ? string.Empty : null, Currency = item ? 0 : currency, HoldId = hold, HoldCharacterId = character, HoldMove = GuildStorageMoves.Deposit,
                CreatedAt = now,
            });
            await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
            await transaction.CommitAsync(cancellation).ConfigureAwait(false);
            return new PersonalStorageHold(null, hold);
        });

    /// <inheritdoc />
    public Task<PersonalStorageHold> HoldWithdrawAsync(Guid account, Guid character, long? entry, int quantity, long currency, Func<long> newId, DateTime now,
        CancellationToken cancellation) => RunAsync(async db =>
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        var head = await LockHeadAsync(db, account, world, now, cancellation).ConfigureAwait(false);
        var hold = Guid.NewGuid();
        InventoryEntry? taken = null;
        if (entry is { } id)
        {
            var row = await db.AccountStorage.SingleOrDefaultAsync(s => s.AccountId == account && s.WorldId == world && s.EntryId == id && s.HoldId == null, cancellation).ConfigureAwait(false);
            if (row is null || quantity < 1 || quantity > row.Quantity) return PersonalStorageHold.Refused(StorageReasons.ItemGone);
            if (quantity == row.Quantity)
            {
                (row.HoldId, row.HoldCharacterId, row.HoldMove) = (hold, character, GuildStorageMoves.Withdraw);   // the whole entry leaves now, its row kept as the hold
                taken = Entry(row);
            }
            else
            {
                row.Quantity -= quantity;   // part of a stack: a new entry with a new id (ADR-002 row 485)
                taken = new InventoryEntry(newId(), row.ItemId!, quantity);
                db.AccountStorage.Add(new AccountStorageRow
                {
                    AccountId = account, WorldId = world, EntryId = taken.Id, ItemId = taken.ItemId, Quantity = quantity, HoldId = hold, HoldCharacterId = character, HoldMove = GuildStorageMoves.Withdraw,
                    CreatedAt = now,
                });
            }
        }
        else
        {
            if (currency < 1 || currency > head.Currency) return PersonalStorageHold.Refused(StorageReasons.ItemGone);
            head.Currency -= currency;
            db.AccountStorage.Add(new AccountStorageRow
                { AccountId = account, WorldId = world, Currency = currency, HoldId = hold, HoldCharacterId = character, HoldMove = GuildStorageMoves.Withdraw, CreatedAt = now });
        }
        await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
        await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        return new PersonalStorageHold(null, hold, taken);
    });

    /// <inheritdoc />
    public Task ReleaseAsync(Guid hold, CancellationToken cancellation) => RunAsync(async db =>
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        var owner = await db.AccountStorage.Where(s => s.HoldId == hold).Select(s => new { s.AccountId, s.WorldId }).FirstOrDefaultAsync(cancellation).ConfigureAwait(false);
        if (owner is not null)
        {
            var head = await LockHeadAsync(db, owner.AccountId, owner.WorldId, DateTime.UtcNow, cancellation).ConfigureAwait(false);
            await UndoAsync(db, head, hold, cancellation).ConfigureAwait(false);
        }
        await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        return 0;
    });

    // ---- what other transactions call (in theirs) --------------------------------------------------------------------------------------------

    /// <summary>
    /// The character's save (T-818), in its transaction: the storage's side of <paramref name="move"/>, whose bag side this save is the first to have. A deposit puts the entry and currency in
    /// the storage (even when its kept place was given back meanwhile: what left the bag is never lost); a withdrawal's hold is settled (the entry and currency left the storage when it was
    /// made). A withdrawal whose hold is gone throws (the save rolls back): it would mean the storage has the entry back while the bag has it too, which the claim's release makes impossible.
    /// </summary>
    internal static async Task LandAsync(GameDb db, PersonalStorageMove move, Guid character, DateTime at, CancellationToken cancellation)
    {
        var settled = await db.Database.ExecuteSqlAsync($"DELETE FROM account_storage WHERE hold_id = {move.Hold} AND hold_character_id = {character}", cancellation).ConfigureAwait(false);
        if (move.Move == GuildStorageMoves.Withdraw)
        {
            if (settled == 0) throw new InvalidOperationException($"personal storage hold {move.Hold} of {character} is gone before its save landed");
            return;
        }
        var home = await db.Characters.AsNoTracking().Where(c => c.Id == character).Select(c => c.WorldId).SingleAsync(cancellation).ConfigureAwait(false);   // T-819: the mover's world
        if (move.Entry is { } entry)
            db.AccountStorage.Add(new AccountStorageRow
                { AccountId = move.Account, WorldId = home, EntryId = entry.Id, ItemId = entry.ItemId, Quantity = entry.Quantity, Cards = entry.Cards.ToArray(), Refine = entry.Refine, Crafter = entry.Crafter, CreatedAt = at });
        if (move.Currency > 0)
            await db.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO account_storage (account_id, world_id, quantity, cards, refine, currency, created_at) VALUES ({move.Account}, {home}, 0, ARRAY[]::text[], 0, {move.Currency}, {at})
                 ON CONFLICT (account_id, world_id) WHERE item_id IS NULL AND hold_id IS NULL DO UPDATE SET currency = account_storage.currency + EXCLUDED.currency
                 """, cancellation).ConfigureAwait(false);
        if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
    }

    /// <summary>
    /// A character of <paramref name="account"/> on <paramref name="world"/> is claimed (a new stay, on any server process), in the claim's transaction: its own holds belong to stays that can
    /// no longer save, and so do the holds of the account's other characters there that no live server run holds now (a crash, then another character played, or the character deleted).
    /// None of them will land; they are undone. Returns how many holds were undone. The account's storage on another world is not touched (T-819).
    /// </summary>
    internal static async Task<int> ReleaseHoldsAtClaimAsync(GameDb db, Guid account, string world, Guid character, CancellationToken cancellation)
    {
        var movers = await db.AccountStorage.AsNoTracking().Where(s => s.AccountId == account && s.WorldId == world && s.HoldId != null).Select(s => s.HoldCharacterId!.Value).Distinct()
            .ToListAsync(cancellation).ConfigureAwait(false);
        if (movers.Count == 0) return 0;
        var stale = new List<Guid>();
        foreach (var mover in movers)
        {
            if (mover != character)
            {
                var holder = await db.CharacterStates.Where(s => s.CharacterId == mover).Select(s => s.HeldBy).SingleOrDefaultAsync(cancellation).ConfigureAwait(false);
                if (holder is { } run && await PostgresCharacterStore.IsAliveAsync(db, run, cancellation).ConfigureAwait(false)) continue;   // a stay that may still save
            }
            stale.Add(mover);
        }
        if (stale.Count == 0) return 0;
        var head = await LockHeadAsync(db, account, world, DateTime.UtcNow, cancellation).ConfigureAwait(false);
        var holds = await db.AccountStorage.AsNoTracking().Where(s => s.AccountId == account && s.WorldId == world && s.HoldId != null && stale.Contains(s.HoldCharacterId!.Value)).Select(s => s.HoldId!.Value)
            .Distinct().ToListAsync(cancellation).ConfigureAwait(false);
        foreach (var hold in holds) await UndoAsync(db, head, hold, cancellation).ConfigureAwait(false);
        return holds.Count;
    }

    /// <summary>Erasing an account (T-703), in the erasure's transaction: its storage on every world goes with it, entries, currency and moves under way.</summary>
    internal static Task<int> DeleteOfAsync(GameDb db, Guid account, CancellationToken cancellation) =>
        db.AccountStorage.Where(s => s.AccountId == account).ExecuteDeleteAsync(cancellation);

    // ---- helpers -----------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The account's head row on <paramref name="world"/>, made if it is not there yet, locked until the transaction ends: every change to the account's storage there outside a save takes it
    /// first.
    /// </summary>
    private static async Task<AccountStorageRow> LockHeadAsync(GameDb db, Guid account, string world, DateTime now, CancellationToken cancellation)
    {
        await db.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO account_storage (account_id, world_id, quantity, cards, refine, currency, created_at) VALUES ({account}, {world}, 0, ARRAY[]::text[], 0, 0, {now})
             ON CONFLICT (account_id, world_id) WHERE item_id IS NULL AND hold_id IS NULL DO NOTHING
             """, cancellation).ConfigureAwait(false);
        return await db.AccountStorage.FromSql($"SELECT * FROM account_storage WHERE account_id = {account} AND world_id = {world} AND item_id IS NULL AND hold_id IS NULL FOR UPDATE")
            .SingleAsync(cancellation).ConfigureAwait(false);
    }

    /// <summary>Places taken: entries, and holds that keep or hold one (a withdrawal under way may come back).</summary>
    private static Task<int> PlacesAsync(GameDb db, Guid account, string world, CancellationToken cancellation) =>
        db.AccountStorage.CountAsync(s => s.AccountId == account && s.WorldId == world && s.ItemId != null, cancellation);

    /// <summary>
    /// Undoes one hold (the account's <paramref name="head"/> locked by the caller): a withdrawal's entry goes back (part of a stack onto a stack of the same item, if one is there) and its
    /// currency; a deposit's place or currency to come is given up.
    /// </summary>
    private static async Task UndoAsync(GameDb db, AccountStorageRow head, Guid hold, CancellationToken cancellation)
    {
        var rows = await db.AccountStorage.Where(s => s.HoldId == hold).ToListAsync(cancellation).ConfigureAwait(false);
        foreach (var row in rows)
        {
            if (row.HoldMove != GuildStorageMoves.Withdraw)
            {
                db.AccountStorage.Remove(row);
                continue;
            }
            if (row.ItemId is null)
            {
                head.Currency += row.Currency;
                db.AccountStorage.Remove(row);
                continue;
            }
            var stack = row.Cards.Length == 0 && row.Refine == 0 && row.Crafter == null
                ? await db.AccountStorage.FirstOrDefaultAsync(s => s.AccountId == row.AccountId && s.WorldId == row.WorldId && s.HoldId == null && s.ItemId == row.ItemId && s.Cards.Length == 0 && s.Refine == 0 && s.Id != row.Id,
                    cancellation).ConfigureAwait(false)
                : null;
            if (stack is not null && (long)stack.Quantity + row.Quantity <= int.MaxValue)
            {
                stack.Quantity += row.Quantity;
                db.AccountStorage.Remove(row);
            }
            else (row.HoldId, row.HoldCharacterId, row.HoldMove) = (null, null, null);   // back in the storage with its id
        }
        await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
    }

    private static InventoryEntry Entry(AccountStorageRow s) => new(s.EntryId!.Value, s.ItemId!, s.Quantity) { Cards = s.Cards, Refine = s.Refine, Crafter = s.Crafter };

    private async Task<T> RunAsync<T>(Func<GameDb, Task<T>> work)
    {
        try
        {
            await using var db = database.Open();
            return await work(db).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException && GameDatabase.CauseOf(e) is { } cause)
        {
            throw new StoreUnavailableException(cause is PostgresException p ? $"database error {p.SqlState}" : $"database not answering ({cause.GetType().Name})");
        }
    }
}
