using Game.Server.Accounts;
using Game.Server.Persistence;
using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Inventory;
using Game.Server.World.RiskModes;
using Game.Server.World.Saving;
using Game.Shared.Accounts;
using Game.Shared.RiskModes;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Accounts;
using Game.Tests.Saving;
using Game.Tests.World;
using Microsoft.EntityFrameworkCore;

namespace Game.Tests.RiskModes;

/// <summary>
/// T-1023: the risk mode and the pouch are saved with the character (an optional key of the <c>quests</c> document) and come back as they were, so a logout or a
/// dropped connection neither banks the pouch nor dodges its loss; a save from before has neither.
/// </summary>
public sealed class RiskSavingTests
{
    private const string Overtime = RiskModeServerTests.Overtime;
    private const string Burnout = RiskModeServerTests.Burnout;
    private static readonly Guid Ada = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly GridCell Field = new(20, 12);
    private static readonly GridCell Safe = new(12, 12);

    private static CharacterState Full(SavedRisk? risk)
    {
        long made = 700;
        return SavedContent.Full(() => ++made, new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc)) with { Risk = risk };
    }

    private static EntityId Loot(SaveRig rig, EntityId player, string itemId, int quantity)
    {
        var item = new GroundItem(itemId, quantity, default, null, 0, 0, long.MaxValue) { Loot = true };
        var ground = rig.World.Spawn(EntityKind.Item, rig.Get(player).MapId, rig.Get(player).Cell, Directions.S, e =>
        {
            e.DefinitionId = itemId;
            e.GroundItem = item;
        });
        rig.Ticks(1);
        rig.Send(new PickUp(player, ground));
        rig.Ticks(3);
        return ground;
    }

    // ---- the copy and its way back ----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_copy_holds_the_mode_the_stacks_the_pouch_and_the_times_left_and_restores_them_on_another_clock()
    {
        var risk = new RiskState { ModeId = Overtime, StatusId = Burnout, Stacks = 3, NextStackAtMs = 10_000 + 42_000, ReadyAtMs = 10_000 + 7_000 };
        RiskRules.TryAdd(risk.Pouch, "item.gel_glob", 5, 20);
        RiskRules.TryAdd(risk.Pouch, "item.healing_draught", 1, 20);

        var saved = CharacterKeeper.Saved(risk, 10_000).ShouldNotBeNull();
        (saved.Mode, saved.Status, saved.Stacks, saved.StackInMs, saved.CooldownMs).ShouldBe((Overtime, Burnout, 3, 42_000, 7_000));
        saved.Pouch.ShouldBe([new SavedPouchItem("item.gel_glob", 5), new SavedPouchItem("item.healing_draught", 1)]);

        var back = CharacterKeeper.Restore(saved, 900_000).ShouldNotBeNull();
        (back.ModeId, back.StatusId, back.Stacks, back.NextStackAtMs, back.ReadyAtMs).ShouldBe((Overtime, Burnout, 3, 942_000, 907_000));
        back.Pouch.Select(p => (p.ItemId, p.Quantity)).ShouldBe([("item.gel_glob", 5), ("item.healing_draught", 1)]);

        CharacterKeeper.Saved(null, 0).ShouldBeNull();
        CharacterKeeper.Saved(new RiskState(), 0).ShouldBeNull("nothing to keep is not written");
        CharacterKeeper.Saved(new RiskState { ReadyAtMs = 500 }, 0).ShouldNotBeNull("a running cooldown is kept: a logout does not clear it");
        CharacterKeeper.Restore(null, 0).ShouldBeNull();
    }

    [Fact]
    public void The_loader_runs_the_cooldown_down_by_the_time_away_keeps_the_stack_time_and_drops_broken_pouch_entries()
    {
        long item = 9_000;
        var loader = new CharacterLoader(TestGrids.SampleContent, () => ++item);
        var saved = Full(new SavedRisk(Overtime, Burnout, 3, 42_000, 20_000,
            [new SavedPouchItem("item.gel_glob", 5), new SavedPouchItem("", 3), new SavedPouchItem("item.antidote", 0), new SavedPouchItem("item.gone_from_content", 2)]));

        var loaded = loader.Load(saved, saved.TakenAt.AddSeconds(15)).Risk.ShouldNotBeNull();
        (loaded.Mode, loaded.Status, loaded.Stacks, loaded.StackInMs, loaded.CooldownMs).ShouldBe((Overtime, Burnout, 3, 42_000, 5_000),
            "the cooldown ran while away; the mode's own time only runs in the world");
        loaded.Pouch.ShouldBe([new SavedPouchItem("item.gel_glob", 5), new SavedPouchItem("item.gone_from_content", 2)],
            "an item the content lost stays in the pouch until the content has it again");
        loader.Load(saved, saved.TakenAt.AddHours(1)).Risk!.CooldownMs.ShouldBe(0);
        loader.Load(Full(null), saved.TakenAt).Risk.ShouldBeNull();
    }

    [Fact]
    public void The_save_document_carries_it_and_a_document_from_before_has_no_mode_and_an_empty_pouch()
    {
        var risk = new SavedRisk(Overtime, Burnout, 2, 30_000, 0, [new SavedPouchItem("item.gel_glob", 4)]);
        var json = PostgresCharacterStore.WriteQuests(Full(risk));
        json.ShouldContain("\"risk\":{\"mode\":\"risk_mode.overtime\",\"status\":\"status.burnout\",\"stacks\":2,\"stack_in_ms\":30000,\"cooldown_ms\":0,\"pouch\":[{\"item\":\"item.gel_glob\",\"quantity\":4}]}");
        var read = PostgresCharacterStore.ReadQuests(json).Risk.ShouldNotBeNull();
        (read.Mode, read.Status, read.Stacks, read.StackInMs, read.CooldownMs).ShouldBe((Overtime, Burnout, 2, 30_000, 0));
        read.Pouch.ShouldBe([new SavedPouchItem("item.gel_glob", 4)]);

        PostgresCharacterStore.WriteQuests(Full(null)).ShouldContain("\"risk\":null", Case.Sensitive, "nothing is written for none");
        const string old = """{"active":[],"done":["quest.first_hunt"],"unlocked":[],"paid":[],"owed":[],"day":3,"maps":["map.starter_meadow"],"dungeons":{"map.after_hours_floor":3}}""";   // as T-1020 wrote it
        PostgresCharacterStore.ReadQuests(old).Risk.ShouldBeNull();
    }

    // ---- logging out and back in ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Logging_out_on_overtime_neither_banks_the_pouch_nor_ends_the_mode_and_it_all_comes_back()
    {
        var store = new MemoryCharacterStore();
        int draughts;
        await using (var first = SaveRig.Start(store))
        {
            var id = await first.EnterAsync(Ada, Field);
            first.Send(new ToggleRiskMode(id, Overtime, true));
            first.Ticks(2);
            first.Get(id).Risk.ShouldNotBeNull().ModeId.ShouldBe(Overtime);
            Loot(first, id, "item.gel_glob", 4);
            Loot(first, id, "item.healing_draught", 2);
            first.Get(id).Risk!.Stacks = 2;   // as two minutes on the clock would
            first.Ticks(4);
            first.Get(id).Statuses!.Find(Burnout)!.Stacks.ShouldBe(2);
            draughts = first.Count(id, "item.healing_draught");

            await first.LeaveAsync(id);
        }
        var saved = store.StateOf(Ada).ShouldNotBeNull();
        saved.Risk.ShouldNotBeNull().Pouch.ShouldBe([new SavedPouchItem("item.gel_glob", 4), new SavedPouchItem("item.healing_draught", 2)]);
        (saved.Risk.Mode, saved.Risk.Stacks).ShouldBe((Overtime, 2));
        saved.Items.ShouldNotContain(i => i.ItemId == "item.gel_glob", "the bag was saved without the pouch's items: a logout banks nothing");
        saved.Items.Where(i => i.ItemId == "item.healing_draught").Sum(i => i.Quantity).ShouldBe(draughts);

        await using var second = SaveRig.Start(store);
        var again = await second.EnterAsync(Ada);
        second.Ticks(6);
        var risk = second.Get(again).Risk.ShouldNotBeNull();
        (risk.ModeId, risk.Stacks).ShouldBe((Overtime, 2), "still on overtime, still burnt out: a logout dodges nothing");
        risk.Pouch.Select(p => (p.ItemId, p.Quantity)).ShouldBe([("item.gel_glob", 4), ("item.healing_draught", 2)]);
        second.Get(again).Statuses!.Find(Burnout)!.Stacks.ShouldBe(2, "Burnout is held again at its count");
        second.Count(again, "item.gel_glob").ShouldBe(0);

        // And the pouch is still at risk: walked into the safe zone it is banked, as if it had never left.
        second.Send(new MoveTo(again, Safe));
        second.TickUntil(() => second.Get(again).Cell.Equals(Safe), "the walk into the safe zone");
        second.Ticks(3);
        second.Count(again, "item.gel_glob").ShouldBe(4);
        second.Get(again).Risk!.Pouch.ShouldBeEmpty();
        await second.SaveAsync(again);
        var banked = store.StateOf(Ada)!;
        banked.Risk!.Pouch.ShouldBeEmpty("one save holds the bag with the items and the pouch without them");
        banked.Items.Where(i => i.ItemId == "item.gel_glob").Sum(i => i.Quantity).ShouldBe(4);
    }

    [Fact]
    public async Task A_character_that_died_on_overtime_is_saved_without_its_pouch()
    {
        var store = new MemoryCharacterStore();
        await using var rig = SaveRig.Start(store);
        var id = await rig.EnterAsync(Ada, Field);
        rig.Send(new ToggleRiskMode(id, Overtime, true));
        rig.Ticks(2);
        Loot(rig, id, "item.gel_glob", 4);
        rig.Get(id).Risk!.Pouch.Count.ShouldBe(1);

        // Killed, and gone in the same breath (the connection dropped as the hit landed): the death is heard in the tick it happens, before the last copy.
        var entity = rig.Get(id);
        entity.Dead = true;
        entity.Vitals!.Hp = 0;
        rig.On(id).Events.Publish(new EntityDied(id, null, EntityKind.Player, null, entity.Cell));
        await rig.LeaveAsync(id);

        var saved = store.StateOf(Ada).ShouldNotBeNull();
        saved.Hp.ShouldBe(0);
        (saved.Risk?.Mode, saved.Risk?.Pouch.Count ?? 0, saved.Risk?.Stacks ?? 0).ShouldBe((null, 0, 0));
        saved.Items.ShouldNotContain(i => i.ItemId == "item.gel_glob");
    }

    [Fact]
    public async Task A_save_from_before_risk_modes_enters_with_the_mode_off_and_an_empty_pouch()
    {
        var store = new MemoryCharacterStore();
        store.Put(Ada, Full(null));
        await using var rig = SaveRig.Start(store);
        var id = await rig.EnterAsync(Ada);
        rig.Ticks(3);
        rig.Get(id).Risk.ShouldBeNull();
        var view = rig.On(id).RiskView.MessageFor(id).ShouldNotBeNull();
        (view.On, view.Pouch.Count, view.CooldownMs).ShouldBe((null, 0, 0));
    }

    [Fact]
    public async Task A_mode_the_content_no_longer_has_goes_off_and_its_pouch_stays()
    {
        var store = new MemoryCharacterStore();
        store.Put(Ada, Full(new SavedRisk("risk_mode.retired", null, 0, 0, 0, [new SavedPouchItem("item.gel_glob", 2)])) with { MapId = "map.starter_meadow", Cell = Field });
        await using var rig = SaveRig.Start(store);
        var id = await rig.EnterAsync(Ada);
        rig.Ticks(4);
        var risk = rig.Get(id).Risk.ShouldNotBeNull();
        risk.ModeId.ShouldBeNull();
        risk.Pouch.Select(p => (p.ItemId, p.Quantity)).ShouldBe([("item.gel_glob", 2)]);
        rig.Of<RiskChanged>().ShouldContain(e => e.Message.Notice == RiskNotices.Ended);
    }
}

/// <summary>
/// T-1023 against a real PostgreSQL: the risk mode and the pouch are stored in the <c>quests</c> column with the character's save and read back, and a row
/// written before the key existed reads as none.
/// </summary>
[Trait("Category", "Database")]
public sealed class RiskDatabaseTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    private static readonly DateTime Now = new(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc);
    private static long _lastItem = 9_400_000_000;

    private GameDatabase Database => fixture.Database ?? throw new InvalidOperationException(DatabaseFactAttribute.ConnectionVariable + " is not set.");

    private PostgresCharacterStore Store => new(Database);

    private static long NewId() => Interlocked.Increment(ref _lastItem);

    private async Task<Guid> CharacterAsync()
    {
        var account = Guid.NewGuid();
        var accounts = new PostgresAccountStore(Database);
        (await accounts.TryCreateAccountAsync(account, "u" + Guid.NewGuid().ToString("N")[..16], "hash", Now, default)).ShouldBeTrue();
        var name = new string(System.Security.Cryptography.RandomNumberGenerator.GetItems<char>("abcdefghijklmnopqrstuvwxyz", 12));
        var (outcome, character) = await accounts.CreateCharacterAsync(account, Guid.NewGuid(), name, CharacterNameRules.Key(name), "job.wanderer", 3, null, Now, default);
        outcome.ShouldBe(CreateCharacterOutcome.Created);
        return character!.Id;
    }

    private async Task SaveAsync(Guid character, SavedRisk? risk)
    {
        var run = await Store.StartRunAsync(default);
        var claim = await Store.ClaimAsync(character, run, default);
        claim.Outcome.ShouldBe(ClaimOutcome.Claimed);
        var ticket = new CharacterTicket(character) { Claim = claim.Claim, TakenVersion = claim.Version, LandedVersion = claim.Version };
        var state = SavedContent.Full(NewId, Now) with { Risk = risk, AsideItems = [] };
        (await Store.SaveAsync([new CharacterSave(ticket, ++ticket.TakenVersion, state, true, [])], default)).ShouldBeOfType<SaveResult.Saved>();
    }

    private async Task<CharacterState> LoadAsync(Guid character)
    {
        var run = await Store.StartRunAsync(default);
        var claim = await Store.ClaimAsync(character, run, default);
        return claim.State.ShouldNotBeNull();
    }

    [DatabaseFact]
    public async Task The_mode_and_the_pouch_are_stored_with_the_save_read_back_and_replaced_by_a_later_save()
    {
        var character = await CharacterAsync();
        var risk = new SavedRisk("risk_mode.overtime", "status.burnout", 3, 42_000, 7_000, [new SavedPouchItem("item.gel_glob", 5), new SavedPouchItem("item.healing_draught", 1)]);

        await SaveAsync(character, risk);
        var read = (await LoadAsync(character)).Risk.ShouldNotBeNull();
        (read.Mode, read.Status, read.Stacks, read.StackInMs, read.CooldownMs).ShouldBe(("risk_mode.overtime", "status.burnout", 3, 42_000, 7_000));
        read.Pouch.ShouldBe(risk.Pouch);

        await SaveAsync(character, null);   // banked or lost, and off: the next save has none
        (await LoadAsync(character)).Risk.ShouldBeNull();
    }

    [DatabaseFact]
    public async Task A_row_written_before_the_key_existed_reads_as_no_mode_and_an_empty_pouch()
    {
        var character = await CharacterAsync();
        await SaveAsync(character, new SavedRisk("risk_mode.overtime", null, 0, 0, 0, []));
        // What a save from before T-1023 wrote: a quests document without "risk".
        const string old = """{"active":[],"done":[],"unlocked":[],"paid":[],"owed":[],"day":0}""";
        var sql = $"UPDATE character_states SET quests = '{old}'::jsonb WHERE character_id = '{character}'";
        await using (var db = Database.Open()) await db.Database.ExecuteSqlRawAsync(sql);

        (await LoadAsync(character)).Risk.ShouldBeNull();
    }
}
