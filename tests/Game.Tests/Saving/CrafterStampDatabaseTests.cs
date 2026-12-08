using Game.Server.Accounts;
using Game.Server.Persistence;
using Game.Server.World.Saving;
using Game.Shared.Accounts;
using Game.Shared.Items;
using Game.Tests.Accounts;
using Microsoft.EntityFrameworkCore;

namespace Game.Tests.Saving;

/// <summary>
/// T-1022 against a real PostgreSQL: the crafter's stamp is stored with the item and read back, a row from before the column loads without one, a
/// stamp's name is the character's current one and nobody's once the character is deleted, and erasing an account or deleting a character blanks
/// its stamps on the items other players hold and leaves the items. (The storages: <c>PersonalStorageDatabaseTests</c>, <c>GuildStorageDatabaseTests</c>.)
/// </summary>
[Trait("Category", "Database")]
public sealed class CrafterStampDatabaseTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    private static readonly DateTime Now = new(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc);
    private static long _lastItem = 9_300_000_000;

    private GameDatabase Database => fixture.Database ?? throw new InvalidOperationException(DatabaseFactAttribute.ConnectionVariable + " is not set.");

    private PostgresCharacterStore Store => new(Database);

    private PostgresAccountStore Accounts => new(Database);

    private static long NewId() => Interlocked.Increment(ref _lastItem);

    private static string UniqueName() => new(System.Security.Cryptography.RandomNumberGenerator.GetItems<char>("abcdefghijklmnopqrstuvwxyz", 12));

    private async Task<(Guid Account, Guid Character, string Name)> CharacterAsync()
    {
        var account = Guid.NewGuid();
        (await Accounts.TryCreateAccountAsync(account, "u" + Guid.NewGuid().ToString("N")[..16], "hash", Now, default)).ShouldBeTrue();
        var name = UniqueName();
        var (outcome, character) = await Accounts.CreateCharacterAsync(account, Guid.NewGuid(), name, CharacterNameRules.Key(name), "job.wanderer", 3, null, Now, default);
        outcome.ShouldBe(CreateCharacterOutcome.Created);
        return (account, character!.Id, name);
    }

    /// <summary>Saves <paramref name="items"/> as the bag of <paramref name="character"/> and leaves, as a server run does.</summary>
    private async Task SaveBagAsync(Guid character, params InventoryEntry[] items)
    {
        var run = await Store.StartRunAsync(default);
        var claim = await Store.ClaimAsync(character, run, default);
        claim.Outcome.ShouldBe(ClaimOutcome.Claimed);
        var ticket = new CharacterTicket(character) { Claim = claim.Claim, TakenVersion = claim.Version, LandedVersion = claim.Version };
        var state = SavedContent.Full(NewId, Now) with { Items = items, AsideItems = [] };
        (await Store.SaveAsync([new CharacterSave(ticket, ++ticket.TakenVersion, state, true, [])], default)).ShouldBeOfType<SaveResult.Saved>();
    }

    private async Task<IReadOnlyList<InventoryEntry>> BagAsync(Guid character)
    {
        var run = await Store.StartRunAsync(default);
        var claim = await Store.ClaimAsync(character, run, default);
        claim.State.ShouldNotBeNull();
        return claim.State.Items.OrderBy(e => e.Id).ToList();
    }

    [DatabaseFact]
    public async Task A_stamp_is_stored_with_its_item_read_back_and_replaced_or_removed_by_a_later_save()
    {
        var (_, owner, _) = await CharacterAsync();
        var (_, crafter, _) = await CharacterAsync();
        var (_, next, _) = await CharacterAsync();
        var blade = new InventoryEntry(NewId(), "item.iron_blade", 1, "weapon") { Refine = 4, Crafter = crafter };
        var vest = new InventoryEntry(NewId(), "item.padded_vest", 1) { Refine = 1 };

        await SaveBagAsync(owner, blade, vest);
        (await BagAsync(owner)).ShouldBe([blade, vest]);

        await SaveBagAsync(owner, blade with { Crafter = next }, vest with { Crafter = crafter });   // only the stamps changed: still written
        (await BagAsync(owner)).Select(e => e.Crafter).ShouldBe([next, crafter]);

        await SaveBagAsync(owner, blade with { Crafter = null }, vest);
        (await BagAsync(owner)).Select(e => e.Crafter).ShouldBe([null, null]);
    }

    [DatabaseFact]
    public async Task An_item_row_from_before_the_stamp_existed_loads_with_none()
    {
        var (_, owner, _) = await CharacterAsync();
        await SaveBagAsync(owner);
        var id = NewId();
        // What a save from before T-1022 wrote: no crafter column named, so the migration's NULL.
        var sql = $"INSERT INTO character_items (id, character_id, item_id, quantity, cards, refine) VALUES ({id}, '{owner}', 'item.iron_blade', 1, ARRAY[]::text[], 3)";
        await using (var db = Database.Open()) await db.Database.ExecuteSqlRawAsync(sql);

        var entry = (await BagAsync(owner)).ShouldHaveSingleItem();
        (entry.Id, entry.Refine, entry.Crafter).ShouldBe((id, 3, null));
    }

    [DatabaseFact]
    public async Task A_stamps_name_is_the_characters_current_one_and_nobodys_once_it_is_deleted()
    {
        var (_, mika, mikaName) = await CharacterAsync();
        var (talaAccount, tala, talaName) = await CharacterAsync();
        var nobody = Guid.NewGuid();

        var names = await Store.NamesOfAsync([mika, tala, nobody], default);
        names.Count.ShouldBe(2);
        (names[mika], names[tala]).ShouldBe((mikaName, talaName));
        (await Store.NamesOfAsync([], default)).ShouldBeEmpty();

        (await Accounts.DeleteCharacterAsync(talaAccount, tala, Now, default)).ShouldBe(DeleteCharacterOutcome.Deleted);
        (await Store.NamesOfAsync([mika, tala], default)).Keys.ShouldBe([mika]);
    }

    [DatabaseFact]
    public async Task Erasing_an_account_or_deleting_a_character_blanks_its_stamps_on_other_players_items_and_leaves_the_items()
    {
        var (_, owner, _) = await CharacterAsync();
        var (erasedAccount, erased, _) = await CharacterAsync();
        var (deletedAccount, deleted, _) = await CharacterAsync();
        var (_, stays, _) = await CharacterAsync();
        var byErased = new InventoryEntry(NewId(), "item.iron_blade", 1, "weapon") { Refine = 4, Crafter = erased };
        var byDeleted = new InventoryEntry(NewId(), "item.padded_vest", 1) { Refine = 2, Crafter = deleted };
        var byStays = new InventoryEntry(NewId(), "item.bone_dirk", 1) { Refine = 1, Crafter = stays };
        await SaveBagAsync(owner, byErased, byDeleted, byStays);

        (await Accounts.TryRequestErasureAsync(erasedAccount, "hash", Now, Now, default)).ShouldNotBeNull();
        (await Accounts.EraseAsync(erasedAccount, Now, default)).ShouldBe(EraseOutcome.Erased);
        (await BagAsync(owner)).ShouldBe([byErased with { Crafter = null }, byDeleted, byStays]);

        (await Accounts.DeleteCharacterAsync(deletedAccount, deleted, Now, default)).ShouldBe(DeleteCharacterOutcome.Deleted);
        (await BagAsync(owner)).ShouldBe([byErased with { Crafter = null }, byDeleted with { Crafter = null }, byStays], "the items stay with their levels; another crafter's stamp is not touched");

        await using var db = Database.Open();
        (await db.Items.AsNoTracking().CountAsync(i => i.Crafter == erased || i.Crafter == deleted)).ShouldBe(0);
    }
}
