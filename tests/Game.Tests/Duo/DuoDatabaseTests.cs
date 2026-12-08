using Game.Server.Accounts;
using Game.Server.Duo;
using Game.Server.Persistence;
using Game.Shared.Accounts;
using Game.Shared.Duo;
using Game.Shared.Vocabulary;
using Game.Tests.Accounts;
using Microsoft.EntityFrameworkCore;

namespace Game.Tests.Duo;

/// <summary>
/// T-1019 against a real PostgreSQL (<c>duo_profiles</c>, <c>duo_bonds</c>, migration <c>Duo</c>): a card stored and read, one bond per character checked in the
/// transaction (two asks racing on two stores), the wait after a break stored with it, affinity counted on the locked row by the same rules as in memory, a bond only
/// within one world, the account's export, and that erasing an account and deleting a character take the card and the bond and leave the other side free.
/// </summary>
[Trait("Category", "Database")]
public sealed class DuoDatabaseTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    private static readonly DateTime Now = new(2026, 12, 8, 9, 0, 0, DateTimeKind.Utc);

    private GameDatabase Database => fixture.Database ?? throw new InvalidOperationException(DatabaseFactAttribute.ConnectionVariable + " is not set.");

    private PostgresDuoStore Store => new(Database);

    private PostgresAccountStore Accounts => new(Database);

    private static string Tag() => new(System.Security.Cryptography.RandomNumberGenerator.GetItems<char>("abcdefghijklmnopqrstuvwxyz", 10));

    private async Task<(Guid Account, Guid Character, string Name)> CharacterAsync(Guid? account = null)
    {
        var owner = account ?? Guid.NewGuid();
        if (account is null) (await Accounts.TryCreateAccountAsync(owner, "d" + Tag(), "hash", Now, default)).ShouldBeTrue();
        var name = "D" + Tag();
        var (_, made) = await Accounts.CreateCharacterAsync(owner, Guid.NewGuid(), name, CharacterNameRules.Key(name), "job.wanderer", 3, null, Now, default);
        return (owner, made!.Id, name);
    }

    [DatabaseFact]
    public async Task A_card_is_stored_and_read_and_a_character_without_one_has_none()
    {
        var (_, ada, name) = await CharacterAsync();
        var none = await Store.LoadAsync(ada, name, default);
        (none.Card, none.UnbondedAt, none.Bond).ShouldBe((null, null, null));

        var card = DuoTestKit.Card("playstyle.grind", "shift.night", "voice.yes", true, "dept.a", "dept.c");
        (await Store.SaveCardAsync(ada, card, Now, default)).ShouldBeTrue();
        (await Store.SaveCardAsync(ada, card with { Looking = false }, Now.AddMinutes(1), default)).ShouldBeTrue();
        var read = (await Store.LoadAsync(ada, name, default)).Card!;
        (read.Playstyle, read.Shift, read.Voice, read.Looking).ShouldBe(("playstyle.grind", "shift.night", "voice.yes", false));
        read.Tags.ShouldBe(["dept.a", "dept.c"]);
        (await Store.SaveCardAsync(Guid.NewGuid(), card, Now, default)).ShouldBeFalse("no such character");
        Store.KeepsUnsavedCharacters.ShouldBeFalse();
    }

    [DatabaseFact]
    public async Task A_bond_is_made_once_per_character_and_two_asks_racing_on_two_stores_make_one()
    {
        var (_, ada, adaName) = await CharacterAsync();
        var (_, bo, boName) = await CharacterAsync();
        var (_, cy, _) = await CharacterAsync();

        var (refusal, bond) = await Store.BondAsync(ada, bo, Now, 60_000, default);
        refusal.ShouldBeNull();
        (bond!.A, bond.AName, bond.B, bond.BName, bond.Affinity, bond.CheckInDay).ShouldBe((ada, adaName, bo, boName, 0L, DuoRules.NoDay));
        (await Store.LoadAsync(bo, boName, default)).Bond!.Id.ShouldBe(bond.Id);
        (await Store.BondAsync(cy, ada, Now, 60_000, default)).Refusal.ShouldBe(DuoReasons.AlreadyBonded);
        (await Store.BondAsync(bo, cy, Now, 60_000, default)).Refusal.ShouldBe(DuoReasons.AlreadyBonded);
        (await Store.BondAsync(cy, cy, Now, 60_000, default)).Refusal.ShouldBe(DuoReasons.Unavailable);
        (await Store.BondAsync(cy, Guid.NewGuid(), Now, 60_000, default)).Refusal.ShouldBe(DuoReasons.Unavailable);

        // Di and Ed both accept Cy at the same moment, on two server processes: one bond.
        var (_, di, _) = await CharacterAsync();
        var (_, ed, _) = await CharacterAsync();
        var both = await Task.WhenAll(new PostgresDuoStore(Database).BondAsync(cy, di, Now, 0, default), new PostgresDuoStore(Database).BondAsync(ed, cy, Now, 0, default));
        both.Count(r => r.Refusal is null).ShouldBe(1);
        both.Single(r => r.Refusal is not null).Refusal.ShouldBe(DuoReasons.AlreadyBonded);
        await using var db = Database.Open();
        (await db.DuoBonds.CountAsync(b => b.CharacterA == cy || b.CharacterB == cy)).ShouldBe(1);
    }

    [DatabaseFact]
    public async Task Breaking_removes_the_bond_and_both_wait_before_the_next()
    {
        var (_, ada, _) = await CharacterAsync();
        var (_, bo, boName) = await CharacterAsync();
        var (_, cy, _) = await CharacterAsync();
        (await Store.BreakAsync(ada, Now, default)).ShouldBeNull("no bond to break");
        var made = (await Store.BondAsync(ada, bo, Now, 60_000, default)).Bond!;

        var broken = await Store.BreakAsync(bo, Now.AddMinutes(5), default);
        broken!.Id.ShouldBe(made.Id);
        var after = await Store.LoadAsync(bo, boName, default);
        (after.Bond, after.UnbondedAt, after.Card).ShouldBe((null, Now.AddMinutes(5), null), "the wait is stored; a row for it is not a card");
        (await Store.BondAsync(ada, cy, Now.AddMinutes(5).AddSeconds(59), 60_000, default)).Refusal.ShouldBe(DuoReasons.Cooldown);
        (await Store.BondAsync(cy, bo, Now.AddMinutes(5).AddSeconds(59), 60_000, default)).Refusal.ShouldBe(DuoReasons.Cooldown);
        (await Store.BondAsync(ada, bo, Now.AddMinutes(6), 60_000, default)).Refusal.ShouldBeNull();
    }

    [DatabaseFact]
    public async Task Affinity_is_counted_on_the_row_by_the_rules_and_a_bond_that_is_gone_counts_nothing()
    {
        var (_, ada, _) = await CharacterAsync();
        var (_, bo, _) = await CharacterAsync();
        var bond = (await Store.BondAsync(ada, bo, Now, 0, default)).Bond!;
        var rules = DuoTestKit.Rules;

        var first = await Store.EarnAsync(bond.Id, [new DuoEarning(100, 0, 0, true), new DuoEarning(100, 2, 50, false)], rules, default);
        (first!.Gained, first.CheckedIn, first.Bond.Affinity, first.Bond.Day, first.Bond.DayPoints, first.Bond.CheckInDay).ShouldBe((13L, true, 13L, 100L, 12, 100L));
        var second = await Store.EarnAsync(bond.Id, [new DuoEarning(100, 0, 0, true), new DuoEarning(100, 9, 0, false)], rules, default);
        (second!.Gained, second.CheckedIn, second.Bond.DayPoints).ShouldBe((3L, false, 15), "the cap of 15, and one check-in a day");

        // Two processes count at once: nothing is lost.
        await Store.EarnAsync(bond.Id, [new DuoEarning(101, 0, 0, false)], rules, default);
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => new PostgresDuoStore(Database).EarnAsync(bond.Id, [new DuoEarning(101, 2, 0, false)], rules, default)));
        (await Store.LoadAsync(ada, "", default)).Bond!.Affinity.ShouldBe(26);

        await Store.BreakAsync(ada, Now, default);
        (await Store.EarnAsync(bond.Id, [new DuoEarning(101, 2, 0, false)], rules, default)).ShouldBeNull();
    }

    [DatabaseFact]
    public async Task Erasing_an_account_and_deleting_a_character_take_the_card_and_the_bond_and_leave_the_other_side_free()
    {
        var (account, gone, _) = await CharacterAsync();
        var (_, stays, staysName) = await CharacterAsync();
        await Store.SaveCardAsync(gone, DuoTestKit.Card("playstyle.chill", looking: true), Now, default);
        await Store.SaveCardAsync(stays, DuoTestKit.Card("playstyle.grind", looking: true), Now, default);
        var bond = (await Store.BondAsync(gone, stays, Now, 60_000, default)).Bond!;

        var export = (await new PostgresModerationStore(Database).ExportAsync(account, Now, default))!;
        export["duo_cards"]!.AsArray().ShouldHaveSingleItem()!["playstyle"]!.GetValue<string>().ShouldBe("playstyle.chill");
        var exported = export["duo_bonds"]!.AsArray().ShouldHaveSingleItem()!;
        exported["character_id"]!.GetValue<string>().ShouldBe(gone.ToString());
        exported.ToJsonString().ShouldNotContain(stays.ToString(), Case.Insensitive, "the other side is not named");
        exported.ToJsonString().ShouldNotContain(staysName);

        (await Accounts.TryRequestErasureAsync(account, "hash", Now, Now, default)).ShouldNotBeNull();
        (await Accounts.EraseAsync(account, Now, default)).ShouldBe(EraseOutcome.Erased);
        await using (var db = Database.Open())
        {
            (await db.DuoProfiles.AnyAsync(p => p.CharacterId == gone)).ShouldBeFalse();
            (await db.DuoBonds.AnyAsync(b => b.Id == bond.Id)).ShouldBeFalse();
        }
        var left = await Store.LoadAsync(stays, staysName, default);
        (left.Bond, left.UnbondedAt, left.Card!.Playstyle).ShouldBe((null, null, "playstyle.grind"), "it keeps its card and does not wait: it broke nothing");
        (await Store.EarnAsync(bond.Id, [new DuoEarning(1, 2, 0, false)], DuoTestKit.Rules, default)).ShouldBeNull();

        // Deleting a character (the account stays) does the same.
        var (owner, deleted, _) = await CharacterAsync();
        await Store.SaveCardAsync(deleted, DuoTestKit.Card(looking: true), Now, default);
        (await Store.BondAsync(stays, deleted, Now, 60_000, default)).Refusal.ShouldBeNull();
        (await Accounts.DeleteCharacterAsync(owner, deleted, Now, default)).ShouldBe(DeleteCharacterOutcome.Deleted);
        (await Store.LoadAsync(stays, staysName, default)).Bond.ShouldBeNull();
        await using (var db = Database.Open()) (await db.DuoProfiles.AnyAsync(p => p.CharacterId == deleted)).ShouldBeFalse();
        (await Store.BondAsync(stays, deleted, Now, 0, default)).Refusal.ShouldBe(DuoReasons.Unavailable, "a deleted character bonds with nobody");
    }

    [DatabaseFact]
    public async Task A_bond_is_between_two_characters_of_this_servers_world()
    {
        var (_, ada, _) = await CharacterAsync();
        var (_, bo, _) = await CharacterAsync();
        (await new PostgresDuoStore(Database, "world.elsewhere").BondAsync(ada, bo, Now, 0, default)).Refusal.ShouldBe(DuoReasons.Unavailable, "neither is of that world");
        await using (var db = Database.Open()) await db.Characters.Where(c => c.Id == bo).ExecuteUpdateAsync(s => s.SetProperty(c => c.WorldId, "world.elsewhere"));
        (await Store.BondAsync(ada, bo, Now, 0, default)).Refusal.ShouldBe(DuoReasons.Unavailable);
    }
}
