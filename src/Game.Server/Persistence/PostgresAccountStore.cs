using Game.Server.Accounts;
using Game.Shared.Protocol;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Game.Server.Persistence;

/// <summary>
/// The accounts, sessions and characters in PostgreSQL. Uniqueness is the database's: an insert is tried and a unique violation is the answer, so two requests
/// at once can never both win.
/// </summary>
public sealed class PostgresAccountStore(GameDatabase database) : IAccountStore
{
    /// <inheritdoc />
    public Task<AccountAuth?> FindAccountAsync(string username, CancellationToken cancellation) => RunAsync(db =>
        db.Accounts.Where(a => a.Username == username).Select(a => new AccountAuth(a.Id, a.PasswordHash, a.EraseAfter)).SingleOrDefaultAsync(cancellation));

    /// <inheritdoc />
    public Task<AccountAuth?> FindAccountAsync(Guid id, CancellationToken cancellation) => RunAsync(db =>
        db.Accounts.Where(a => a.Id == id).Select(a => new AccountAuth(a.Id, a.PasswordHash, a.EraseAfter)).SingleOrDefaultAsync(cancellation));

    /// <inheritdoc />
    public Task<bool> TryCreateAccountAsync(Guid id, string username, string passwordHash, DateTime now, CancellationToken cancellation) => RunAsync(async db =>
    {
        db.Accounts.Add(new AccountRow { Id = id, Username = username, PasswordHash = passwordHash, CreatedAt = now, PasswordChangedAt = now });
        return await TrySaveAsync(db, GameDb.UsernameIndex, cancellation).ConfigureAwait(false);
    });

    /// <inheritdoc />
    public Task<IReadOnlyList<byte[]>?> TryAddSessionAsync(Guid account, string expectedHash, string? rehash, byte[] tokenHash, DateTime now, DateTime expires, int maxSessions,
        CancellationToken cancellation) => RunAsync<IReadOnlyList<byte[]>?>(async db =>
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        // Locking the account makes this wait for a password change in progress, and a password change wait for this: it then ends this session too.
        var row = await LockAccountAsync(db, account, cancellation).ConfigureAwait(false);
        if (row is null || row.PasswordHash != expectedHash || row.EraseAfter is not null) return null; // T-703: nobody signs in to an account that waits to be erased
        if (rehash is not null) row.PasswordHash = rehash;
        db.Sessions.Add(new SessionRow { TokenHash = tokenHash, AccountId = account, CreatedAt = now, ExpiresAt = expires });
        await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
        await db.Sessions.Where(s => s.AccountId == account && s.ExpiresAt <= now).ExecuteDeleteAsync(cancellation).ConfigureAwait(false);
        var surplus = await db.Sessions.Where(s => s.AccountId == account && s.TokenHash != tokenHash)
            .OrderByDescending(s => s.CreatedAt).ThenBy(s => s.TokenHash).Skip(Math.Max(0, maxSessions - 1))
            .Select(s => s.TokenHash).ToListAsync(cancellation).ConfigureAwait(false);
        foreach (var hash in surplus) await db.Sessions.Where(s => s.TokenHash == hash).ExecuteDeleteAsync(cancellation).ConfigureAwait(false);
        await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        return surplus;
    });

    /// <inheritdoc />
    public Task<Guid?> FindSessionAsync(byte[] tokenHash, DateTime now, CancellationToken cancellation) => RunAsync(db =>
        db.Sessions.Where(s => s.TokenHash == tokenHash && s.ExpiresAt > now).Select(s => (Guid?)s.AccountId).SingleOrDefaultAsync(cancellation));

    /// <inheritdoc />
    public Task<bool> DeleteSessionAsync(byte[] tokenHash, CancellationToken cancellation) => RunAsync(async db =>
        await db.Sessions.Where(s => s.TokenHash == tokenHash).ExecuteDeleteAsync(cancellation).ConfigureAwait(false) > 0);

    /// <inheritdoc />
    public Task<IReadOnlyList<byte[]>?> TryChangePasswordAsync(Guid account, string expectedHash, string newHash, DateTime now, CancellationToken cancellation) => RunAsync<IReadOnlyList<byte[]>?>(async db =>
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        var row = await LockAccountAsync(db, account, cancellation).ConfigureAwait(false);
        if (row is null || row.PasswordHash != expectedHash) return null;
        row.PasswordHash = newHash;
        row.PasswordChangedAt = now;
        await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
        var ended = await db.Sessions.Where(s => s.AccountId == account).Select(s => s.TokenHash).ToListAsync(cancellation).ConfigureAwait(false); // none can be added meanwhile: that takes the same lock
        await db.Sessions.Where(s => s.AccountId == account).ExecuteDeleteAsync(cancellation).ConfigureAwait(false);
        await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        return ended;
    });

    /// <inheritdoc />
    public Task<IReadOnlyList<byte[]>?> TryRequestErasureAsync(Guid account, string expectedHash, DateTime now, DateTime eraseAfter, CancellationToken cancellation) =>
        RunAsync<IReadOnlyList<byte[]>?>(async db =>
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        var row = await LockAccountAsync(db, account, cancellation).ConfigureAwait(false);
        if (row is null || row.PasswordHash != expectedHash) return null;
        if (row.EraseAfter is null)
        {
            row.EraseAfter = eraseAfter;
            db.AccountDeletions.Add(new AccountDeletionRow { AccountId = account, RequestedAt = now });
            await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }
        var ended = await db.Sessions.Where(s => s.AccountId == account).Select(s => s.TokenHash).ToListAsync(cancellation).ConfigureAwait(false);
        await db.Sessions.Where(s => s.AccountId == account).ExecuteDeleteAsync(cancellation).ConfigureAwait(false);
        await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        return ended;
    });

    /// <inheritdoc />
    public Task<bool> TryCancelErasureAsync(Guid account, string expectedHash, CancellationToken cancellation) => RunAsync(async db =>
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        var row = await LockAccountAsync(db, account, cancellation).ConfigureAwait(false); // waits for an erasure in progress: the account is gone then
        if (row is null || row.PasswordHash != expectedHash || row.EraseAfter is null) return false;
        row.EraseAfter = null;
        await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
        await db.AccountDeletions.Where(d => d.AccountId == account).ExecuteDeleteAsync(cancellation).ConfigureAwait(false);
        await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        return true;
    });

    /// <inheritdoc />
    public Task<IReadOnlyList<Guid>> ListErasableAsync(DateTime now, int limit, CancellationToken cancellation) => RunAsync<IReadOnlyList<Guid>>(async db =>
        await db.Accounts.Where(a => a.EraseAfter <= now).OrderBy(a => a.EraseAfter).Take(limit).Select(a => a.Id).ToListAsync(cancellation).ConfigureAwait(false));

    /// <inheritdoc />
    public Task<EraseOutcome> EraseAsync(Guid account, DateTime now, CancellationToken cancellation) => RunAsync(async db =>
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        // The account first, as everything here that takes several locks does; another server that is at it already is left to it.
        var row = await db.Accounts.FromSql($"SELECT * FROM accounts WHERE id = {account} AND erase_after <= {now} FOR UPDATE SKIP LOCKED").SingleOrDefaultAsync(cancellation).ConfigureAwait(false);
        if (row is null) return EraseOutcome.Nothing;
        // Then its characters in the order a save locks them. Entering the world takes the same lock first, so from here nobody claims one, and a save that waits finds it gone.
        var characters = await db.Characters.FromSql($"SELECT * FROM characters WHERE account_id = {account} ORDER BY id FOR UPDATE").Select(c => c.Id).ToListAsync(cancellation).ConfigureAwait(false);
        var holders = await db.CharacterStates.Where(s => characters.Contains(s.CharacterId) && s.HeldBy != null).Select(s => s.HeldBy!.Value).Distinct().ToListAsync(cancellation).ConfigureAwait(false);
        foreach (var run in holders)
            if (await PostgresCharacterStore.IsAliveAsync(db, run, cancellation).ConfigureAwait(false)) return EraseOutcome.InUse;
        // T-806: the mark of staff-made items that go with it (an item it gave away keeps its mark: it is someone else's now), its bans and mutes, its support requests.
        await db.AdminItems.Where(a => db.Items.Any(i => i.Id == a.ItemInstanceId && characters.Contains(i.CharacterId))).ExecuteDeleteAsync(cancellation).ConfigureAwait(false);
        await db.Sanctions.Where(s => s.AccountId == account).ExecuteDeleteAsync(cancellation).ConfigureAwait(false);
        await db.SupportRequests.Where(r => r.AccountId == account).ExecuteDeleteAsync(cancellation).ConfigureAwait(false);
        // T-901: chat reports it made or that name what it said, its blocks and the blocks of its characters by others (the lines and the ids go with either side).
        await db.ChatReports.Where(r => r.ReporterAccountId == account || r.SenderAccountId == account || characters.Contains(r.ReporterCharacterId) || characters.Contains(r.SenderCharacterId))
            .ExecuteDeleteAsync(cancellation).ConfigureAwait(false);
        await db.ChatBlocks.Where(b => b.AccountId == account || characters.Contains(b.BlockedCharacterId)).ExecuteDeleteAsync(cancellation).ConfigureAwait(false);
        // T-904: its characters leave their guilds (a leader hands over by the same rule as leaving; a guild left empty goes, its name free).
        // T-905: first the log forgets who they were and their storage holds are undone.
        await PostgresGuildStorageStore.ForgetAsync(db, characters, cancellation).ConfigureAwait(false);
        foreach (var character in characters) await PostgresGuildStore.RemoveCharacterAsync(db, character, Game.Shared.Vocabulary.GuildNews.Left, cancellation).ConfigureAwait(false);
        await PostgresDuoStore.ForgetAsync(db, characters, cancellation).ConfigureAwait(false);   // T-1019: their profile cards and their bonds (the other side keeps its own card)
        await PostgresCharacterStore.ForgetCraftersAsync(db, characters, cancellation).ConfigureAwait(false);   // T-1022: their stamps on items others hold (the items stay, the name goes)
        await db.Items.Where(i => characters.Contains(i.CharacterId)).ExecuteDeleteAsync(cancellation).ConfigureAwait(false);
        await db.Outfits.Where(o => characters.Contains(o.CharacterId)).ExecuteDeleteAsync(cancellation).ConfigureAwait(false);
        await db.CharacterStates.Where(s => characters.Contains(s.CharacterId)).ExecuteDeleteAsync(cancellation).ConfigureAwait(false);
        await db.Characters.Where(c => c.AccountId == account).ExecuteDeleteAsync(cancellation).ConfigureAwait(false);
        await db.Sessions.Where(s => s.AccountId == account).ExecuteDeleteAsync(cancellation).ConfigureAwait(false);
        await db.AccountPresence.Where(p => p.AccountId == account).ExecuteDeleteAsync(cancellation).ConfigureAwait(false);   // T-819 (the cascade would too)
        await PostgresPersonalStorageStore.DeleteOfAsync(db, account, cancellation).ConfigureAwait(false);   // T-818: its storage goes with it
        await db.Accounts.Where(a => a.Id == account).ExecuteDeleteAsync(cancellation).ConfigureAwait(false);
        await db.AccountDeletions.Where(d => d.AccountId == account).ExecuteUpdateAsync(s => s.SetProperty(d => d.ErasedAt, now), cancellation).ConfigureAwait(false);
        await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        return EraseOutcome.Erased;
    });

    /// <inheritdoc />
    public Task<IReadOnlyList<CharacterEntry>> ListCharactersAsync(Guid account, string world, CancellationToken cancellation) => RunAsync<IReadOnlyList<CharacterEntry>>(async db =>
        await db.Characters.Where(c => c.AccountId == account && c.WorldId == world && c.DeletedAt == null).OrderBy(c => c.Slot)
            .Select(c => new CharacterEntry(c.Id, c.Slot, c.Name, c.JobId, new AppearanceChoice(c.Gender, c.SkinToneId, c.FaceId, c.HairstyleId, c.HairColorId), c.WorldId))
            .ToListAsync(cancellation).ConfigureAwait(false));

    /// <summary>The account's characters on world <c>main</c>: what a call without a world meant before T-819.</summary>
    public Task<IReadOnlyList<CharacterEntry>> ListCharactersAsync(Guid account, CancellationToken cancellation) =>
        ListCharactersAsync(account, Game.Shared.Vocabulary.WorldIds.Main, cancellation);

    /// <summary>Creates a character on world <c>main</c>: what a call without a world meant before T-819.</summary>
    public Task<(CreateCharacterOutcome Outcome, CharacterEntry? Character)> CreateCharacterAsync(Guid account, Guid character, string name, string nameKey, string jobId, int maxSlots,
        AppearanceRecord? appearance, DateTime now, CancellationToken cancellation) =>
        CreateCharacterAsync(account, Game.Shared.Vocabulary.WorldIds.Main, character, name, nameKey, jobId, maxSlots, appearance, now, cancellation);

    /// <inheritdoc />
    public Task<CharacterEntry?> FindCharacterAsync(Guid account, Guid character, CancellationToken cancellation) => RunAsync(db =>
        db.Characters.Where(c => c.Id == character && c.AccountId == account && c.DeletedAt == null)
            .Select(c => new CharacterEntry(c.Id, c.Slot, c.Name, c.JobId, new AppearanceChoice(c.Gender, c.SkinToneId, c.FaceId, c.HairstyleId, c.HairColorId), c.WorldId))
            .SingleOrDefaultAsync(cancellation));

    /// <inheritdoc />
    public Task<(CreateCharacterOutcome Outcome, CharacterEntry? Character)> CreateCharacterAsync(Guid account, string world, Guid character, string name, string nameKey, string jobId, int maxSlots,
        AppearanceRecord? appearance, DateTime now, CancellationToken cancellation) => RunAsync<(CreateCharacterOutcome, CharacterEntry?)>(async db =>
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        // One creation per account at a time, so two at once take two slots; the index on (account, world, slot) is the backstop.
        if (await LockAccountAsync(db, account, cancellation).ConfigureAwait(false) is not { EraseAfter: null }) return (CreateCharacterOutcome.AccountGone, null); // T-703
        var used = await db.Characters.Where(c => c.AccountId == account && c.WorldId == world && c.DeletedAt == null).Select(c => c.Slot).ToListAsync(cancellation).ConfigureAwait(false);
        var slot = 0;
        while (used.Contains(slot)) slot++;
        if (used.Count >= maxSlots || slot >= maxSlots) return (CreateCharacterOutcome.NoFreeSlot, null);
        db.Characters.Add(new CharacterRow { Id = character, AccountId = account, WorldId = world, Slot = slot, Name = name, NameKey = nameKey, JobId = jobId, CreatedAt = now,
            Gender = appearance?.Gender, SkinToneId = appearance?.Skin, FaceId = appearance?.Face, HairstyleId = appearance?.Hair, HairColorId = appearance?.HairColor });
        if (!await TrySaveAsync(db, GameDb.CharacterNameIndex, cancellation).ConfigureAwait(false)) return (CreateCharacterOutcome.NameTaken, null);
        await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        return (CreateCharacterOutcome.Created, new CharacterEntry(character, slot, name, jobId,
            appearance is null ? null : new AppearanceChoice(appearance.Gender, appearance.Skin, appearance.Face, appearance.Hair, appearance.HairColor), world));
    });

    /// <inheritdoc />
    public Task<DeleteCharacterOutcome> DeleteCharacterAsync(Guid account, Guid character, DateTime now, CancellationToken cancellation) => RunAsync(async db =>
    {
        // ADR-002 row 289: entering the world (PostgresCharacterStore.ClaimAsync) takes the same lock first, so either it sees the character deleted, or this sees it held.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        var row = await db.Characters.FromSql($"SELECT * FROM characters WHERE id = {character} AND account_id = {account} AND deleted_at IS NULL FOR UPDATE")
            .SingleOrDefaultAsync(cancellation).ConfigureAwait(false);
        if (row is null) return DeleteCharacterOutcome.Unknown;
        var holder = await db.CharacterStates.Where(s => s.CharacterId == character).Select(s => s.HeldBy).SingleOrDefaultAsync(cancellation).ConfigureAwait(false);
        if (holder is { } run && await PostgresCharacterStore.IsAliveAsync(db, run, cancellation).ConfigureAwait(false)) return DeleteCharacterOutcome.InUse;
        row.DeletedAt = now;
        await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
        // T-904: a deleted character leaves its guild; T-905: not as its last member while the storage holds anything (nothing is changed then).
        if (await PostgresGuildStore.RemoveCharacterAsync(db, character, Game.Shared.Vocabulary.GuildNews.Left, cancellation, keepStorage: true).ConfigureAwait(false) is { Refusal: not null })
            return DeleteCharacterOutcome.GuildStorageNotEmpty;
        await PostgresDuoStore.ForgetAsync(db, [character], cancellation).ConfigureAwait(false);   // T-1019: a deleted character's card and bond go with it
        await PostgresCharacterStore.ForgetCraftersAsync(db, [character], cancellation).ConfigureAwait(false);   // T-1022: and its stamps on items, its own and others'
        await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        return DeleteCharacterOutcome.Deleted;
    });

    private static Task<AccountRow?> LockAccountAsync(GameDb db, Guid account, CancellationToken cancellation) =>
        db.Accounts.FromSql($"SELECT * FROM accounts WHERE id = {account} FOR UPDATE").SingleOrDefaultAsync(cancellation);

    /// <summary>Saves; false when <paramref name="uniqueIndex"/> refused the row.</summary>
    private static async Task<bool> TrySaveAsync(GameDb db, string uniqueIndex, CancellationToken cancellation)
    {
        try
        {
            await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } p && p.ConstraintName == uniqueIndex)
        {
            return false;
        }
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
