using Game.Server.Accounts;
using Game.Server.Duo;
using Game.Shared.Definitions;
using Game.Shared.Duo;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Game.Server.Persistence;

/// <summary>
/// Profile cards and bonds in PostgreSQL (T-1019): <c>duo_profiles</c> (a character's card and when a bond of it was last broken) and <c>duo_bonds</c> (two
/// characters and their affinity). Every change is one transaction (rule 10). Whatever makes or breaks a bond takes the two <b>characters'</b> rows first
/// (<c>FOR NO KEY UPDATE</c>, in id order, so two changes never wait on each other in a circle), and erasing an account and deleting a character take theirs
/// (<c>FOR UPDATE</c>) before they come here: so "one bond per character" is checked on rows nobody else can bond meanwhile, on any server process. Counting affinity locks the bond's row and runs <see cref="DuoRules"/> on
/// what it reads. Only ids, option ids, numbers and times are stored: nothing a player typed.
/// <para>ADR-004: a bond is between two characters of one world, the world this process is (<paramref name="world"/>).</para>
/// </summary>
public sealed class PostgresDuoStore(GameDatabase database, string world = WorldIds.Main) : IDuoStore
{
    /// <inheritdoc />
    public bool KeepsUnsavedCharacters => false;

    /// <inheritdoc />
    public Task<DuoStored> LoadAsync(Guid character, string name, CancellationToken cancellation) => RunAsync(async db =>
    {
        var profile = await db.DuoProfiles.AsNoTracking().SingleOrDefaultAsync(p => p.CharacterId == character, cancellation).ConfigureAwait(false);
        var bond = await db.DuoBonds.AsNoTracking().SingleOrDefaultAsync(b => b.CharacterA == character || b.CharacterB == character, cancellation).ConfigureAwait(false);
        return new DuoStored(profile is null || profile.UpdatedAt is null ? null : new DuoCardRecord(profile.Playstyle, profile.Shift, profile.Voice, profile.Tags, profile.Looking),
            profile?.UnbondedAt, bond is null ? null : await RecordAsync(db, bond, cancellation).ConfigureAwait(false));
    });

    /// <inheritdoc />
    public Task<bool> SaveCardAsync(Guid character, DuoCardRecord card, DateTime now, CancellationToken cancellation) => RunAsync(async db =>
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        if (await LockAsync(db, [character], cancellation).ConfigureAwait(false) != 1) return false;
        var row = await ProfileAsync(db, character, cancellation).ConfigureAwait(false);
        row.Playstyle = card.Playstyle;
        row.Shift = card.Shift;
        row.Voice = card.Voice;
        row.Tags = card.Tags.ToArray();
        row.Looking = card.Looking;
        row.UpdatedAt = now;
        await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
        await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        return true;
    });

    /// <inheritdoc />
    public Task<(string? Refusal, DuoBondRecord? Bond)> BondAsync(Guid asker, Guid asked, DateTime now, long rebondCooldownMs, CancellationToken cancellation) =>
        RunAsync<(string?, DuoBondRecord?)>(async db =>
        {
            if (asker == asked) return (DuoReasons.Unavailable, null);
            await using var transaction = await db.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
            if (await LockAsync(db, [asker, asked], cancellation).ConfigureAwait(false) != 2) return (DuoReasons.Unavailable, null);   // gone, deleted, or of another world
            if (await db.DuoBonds.AnyAsync(b => b.CharacterA == asker || b.CharacterB == asker || b.CharacterA == asked || b.CharacterB == asked, cancellation).ConfigureAwait(false))
                return (DuoReasons.AlreadyBonded, null);
            var since = now.AddMilliseconds(-rebondCooldownMs);
            if (await db.DuoProfiles.AnyAsync(p => (p.CharacterId == asker || p.CharacterId == asked) && p.UnbondedAt != null && p.UnbondedAt > since, cancellation).ConfigureAwait(false))
                return (DuoReasons.Cooldown, null);
            var row = new DuoBondRow { WorldId = world, CharacterA = asker, CharacterB = asked, CheckInDay = DuoRules.NoDay, CreatedAt = now };
            db.DuoBonds.Add(row);
            await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
            var record = await RecordAsync(db, row, cancellation).ConfigureAwait(false);
            await transaction.CommitAsync(cancellation).ConfigureAwait(false);
            return (null, record);
        });

    /// <inheritdoc />
    public Task<DuoBondRecord?> BreakAsync(Guid character, DateTime now, CancellationToken cancellation) => RunAsync(async db =>
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        // Which two is read first and without a lock; both are then locked in id order, and the bond is read again on locked rows.
        var seen = await db.DuoBonds.AsNoTracking().SingleOrDefaultAsync(b => b.CharacterA == character || b.CharacterB == character, cancellation).ConfigureAwait(false);
        if (seen is null) return null;
        await LockAsync(db, [seen.CharacterA, seen.CharacterB], cancellation).ConfigureAwait(false);
        var row = await db.DuoBonds.SingleOrDefaultAsync(b => b.Id == seen.Id, cancellation).ConfigureAwait(false);
        if (row is null) return null;
        var record = await RecordAsync(db, row, cancellation).ConfigureAwait(false);
        db.DuoBonds.Remove(row);
        foreach (var side in new[] { row.CharacterA, row.CharacterB }) (await ProfileAsync(db, side, cancellation).ConfigureAwait(false)).UnbondedAt = now;
        await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
        await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        return record;
    });

    /// <inheritdoc />
    public Task<DuoEarnResult?> EarnAsync(long bond, IReadOnlyList<DuoEarning> earnings, DuoBalanceDef rules, CancellationToken cancellation) => RunAsync(async db =>
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        var row = await db.DuoBonds.FromSql($"SELECT * FROM duo_bonds WHERE id = {bond} FOR UPDATE").SingleOrDefaultAsync(cancellation).ConfigureAwait(false);
        if (row is null) return null;
        var state = new DuoAffinity { Affinity = row.Affinity, Day = row.Day, DayPoints = row.DayPoints, CheckInDay = row.CheckInDay };
        var (gained, checkedIn) = MemoryDuoStore.Count(rules, state, earnings);
        row.Affinity = state.Affinity;
        row.Day = state.Day;
        row.DayPoints = state.DayPoints;
        row.CheckInDay = state.CheckInDay;
        await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
        var record = await RecordAsync(db, row, cancellation).ConfigureAwait(false);
        await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        return (DuoEarnResult?)new DuoEarnResult(record, gained, checkedIn);
    });

    /// <summary>
    /// Takes <paramref name="characters"/> out of the duo tables, in the caller's transaction, which holds their rows already (T-703's erasure, a character's
    /// deletion): their cards go and their bonds go. A bond's other side keeps its own card and does not wait: it broke nothing.
    /// </summary>
    internal static async Task ForgetAsync(GameDb db, IReadOnlyCollection<Guid> characters, CancellationToken cancellation)
    {
        if (characters.Count == 0) return;
        var ids = characters.ToArray();
        await db.DuoBonds.Where(b => ids.Contains(b.CharacterA) || ids.Contains(b.CharacterB)).ExecuteDeleteAsync(cancellation).ConfigureAwait(false);
        await db.DuoProfiles.Where(p => ids.Contains(p.CharacterId)).ExecuteDeleteAsync(cancellation).ConfigureAwait(false);
    }

    /// <summary>Locks the rows of those of <paramref name="characters"/> that exist, are not deleted and are of this world, in id order; how many it locked.</summary>
    private async Task<int> LockAsync(GameDb db, Guid[] characters, CancellationToken cancellation) =>
        (await db.Characters.FromSql($"SELECT * FROM characters WHERE id = ANY({characters}) AND deleted_at IS NULL AND world_id = {world} ORDER BY id FOR NO KEY UPDATE")
            .Select(c => c.Id).ToListAsync(cancellation).ConfigureAwait(false)).Count;

    /// <summary>The character's profile row, added (empty: no card stored yet) when it has none.</summary>
    private static async Task<DuoProfileRow> ProfileAsync(GameDb db, Guid character, CancellationToken cancellation)
    {
        var row = await db.DuoProfiles.SingleOrDefaultAsync(p => p.CharacterId == character, cancellation).ConfigureAwait(false);
        if (row is null) db.DuoProfiles.Add(row = new DuoProfileRow { CharacterId = character });
        return row;
    }

    private static async Task<DuoBondRecord> RecordAsync(GameDb db, DuoBondRow row, CancellationToken cancellation)
    {
        var names = await db.Characters.AsNoTracking().Where(c => c.Id == row.CharacterA || c.Id == row.CharacterB).ToDictionaryAsync(c => c.Id, c => c.Name, cancellation)
            .ConfigureAwait(false);
        return new DuoBondRecord(row.Id, row.CharacterA, names.GetValueOrDefault(row.CharacterA, string.Empty), row.CharacterB, names.GetValueOrDefault(row.CharacterB, string.Empty),
            row.Affinity, row.Day, row.DayPoints, row.CheckInDay);
    }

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
