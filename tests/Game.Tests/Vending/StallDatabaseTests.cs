using Game.Server.Accounts;
using Game.Server.Persistence;
using Game.Server.World.Saving;
using Game.Shared.Accounts;
using Game.Shared.Vocabulary;
using Game.Tests.Accounts;
using Game.Tests.Saving;
using Microsoft.EntityFrameworkCore;

namespace Game.Tests.Vending;

/// <summary>
/// T-1024 against a real PostgreSQL: a stall's held proceeds and its untold end are stored in the <c>quests</c> column with the character's save and read back at
/// the next claim (what a restart finds), a later save without them clears them, and a row written before the key existed reads as nothing held. No table, no
/// column and no migration belong to stalls: everything of one is in the character's save.
/// </summary>
[Trait("Category", "Database")]
public sealed class StallDatabaseTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    private static readonly DateTime Now = new(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);
    private static long _lastItem = 9_500_000_000;

    private GameDatabase Database => fixture.Database ?? throw new InvalidOperationException(DatabaseFactAttribute.ConnectionVariable + " is not set.");

    private PostgresCharacterStore Store => new(Database);

    private static long NewId() => Interlocked.Increment(ref _lastItem);

    private async Task<(Guid Account, Guid Character)> CharacterAsync()
    {
        var account = Guid.NewGuid();
        var accounts = new PostgresAccountStore(Database);
        (await accounts.TryCreateAccountAsync(account, "u" + Guid.NewGuid().ToString("N")[..16], "hash", Now, default)).ShouldBeTrue();
        var name = new string(System.Security.Cryptography.RandomNumberGenerator.GetItems<char>("abcdefghijklmnopqrstuvwxyz", 12));
        var (outcome, character) = await accounts.CreateCharacterAsync(account, Guid.NewGuid(), name, CharacterNameRules.Key(name), "job.wanderer", 3, null, Now, default);
        outcome.ShouldBe(CreateCharacterOutcome.Created);
        return (account, character!.Id);
    }

    private async Task SaveAsync(Guid character, SavedStall? stall, long currency = 500)
    {
        var run = await Store.StartRunAsync(default);
        var claim = await Store.ClaimAsync(character, run, default);
        claim.Outcome.ShouldBe(ClaimOutcome.Claimed);
        var ticket = new CharacterTicket(character) { Claim = claim.Claim, TakenVersion = claim.Version, LandedVersion = claim.Version };
        var state = SavedContent.Full(NewId, Now) with { Stall = stall, Currency = currency, AsideItems = [] };
        (await Store.SaveAsync([new CharacterSave(ticket, ++ticket.TakenVersion, state, true, [])], default)).ShouldBeOfType<SaveResult.Saved>();
    }

    private async Task<CharacterState> LoadAsync(Guid character)
    {
        var run = await Store.StartRunAsync(default);
        var claim = await Store.ClaimAsync(character, run, default);
        return claim.State.ShouldNotBeNull();
    }

    [DatabaseFact]
    public async Task The_proceeds_and_the_untold_end_are_stored_with_the_save_found_by_the_next_server_run_and_cleared_by_a_later_save()
    {
        var (_, character) = await CharacterAsync();
        // The last copy of a character whose stall was open when the server stopped: the proceeds, and "restart".
        await SaveAsync(character, new SavedStall(855, StallEnds.Restart));
        var found = await LoadAsync(character);   // another server run claims it
        found.Stall.ShouldBe(new SavedStall(855, StallEnds.Restart));
        found.Currency.ShouldBe(500, "the proceeds are held beside the bag's currency, not in it");

        await SaveAsync(character, null, currency: 1_355);   // paid out and told: the next save has none
        var after = await LoadAsync(character);
        (after.Stall, after.Currency).ShouldBe((null, 1_355));
    }

    [DatabaseFact]
    public async Task A_row_written_before_the_key_existed_reads_as_nothing_held()
    {
        var (_, character) = await CharacterAsync();
        await SaveAsync(character, new SavedStall(10, null));
        const string old = """{"active":[],"done":[],"unlocked":[],"paid":[],"owed":[],"day":0}""";
        var sql = $"UPDATE character_states SET quests = '{old}'::jsonb WHERE character_id = '{character}'";
        await using (var db = Database.Open()) await db.Database.ExecuteSqlRawAsync(sql);
        (await LoadAsync(character)).Stall.ShouldBeNull();
    }

    [DatabaseFact]
    public async Task Erasing_the_account_takes_the_held_proceeds_with_the_characters_state()
    {
        var (account, character) = await CharacterAsync();
        await SaveAsync(character, new SavedStall(77, StallEnds.Expired));
        var accounts = new PostgresAccountStore(Database);
        await using (var before = Database.Open()) (await before.CharacterStates.CountAsync(s => s.CharacterId == character)).ShouldBe(1);
        (await accounts.TryRequestErasureAsync(account, "hash", Now, Now.AddDays(14), default)).ShouldNotBeNull();
        (await accounts.EraseAsync(account, Now.AddDays(14), default)).ShouldBe(EraseOutcome.Erased);
        await using var db = Database.Open();
        (await db.CharacterStates.CountAsync(s => s.CharacterId == character)).ShouldBe(0, "the state, with its stall key, is gone: nothing of a stall is in another table");
    }
}
