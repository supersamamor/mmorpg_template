using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Server.World.Inventory;
using Game.Server.World.RiskModes;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Server;
using Game.Tests.World;

namespace Game.Tests.RiskModes;

/// <summary>
/// T-1023 on the real content and the whole pipeline (<see cref="QuestRig"/>), under the rig's manual clock: the toggle and its refusals, the bonus, Burnout
/// stacking and going, pick-ups to the pouch, banking in the safe zone, the loss on death, and the ways around the loss that are closed.
/// </summary>
public sealed class RiskModeServerTests
{
    internal const string Overtime = "risk_mode.overtime";
    internal const string Burnout = "status.burnout";
    private const string Glob = "item.gel_glob";
    private const string Draught = "item.healing_draught";
    private const long Minute = 60_000;
    private const long Cooldown = 30_000;

    /// <summary>A boosted new character in the field, outside the safe zone.</summary>
    internal static EntityId Fielded(QuestRig rig)
    {
        var player = rig.Join(QuestRig.Field);
        rig.Boost(player);
        return player;
    }

    internal static void Toggle(QuestRig rig, EntityId player, bool on, string mode = Overtime)
    {
        rig.Send(new ToggleRiskMode(player, mode, on));
        rig.Ticks(2);
    }

    internal static EntityId On(QuestRig rig, EntityId player)
    {
        Toggle(rig, player, true);
        rig.Get(player).Risk.ShouldNotBeNull().ModeId.ShouldBe(Overtime, "test setup: " + string.Join(", ", rig.Of<RiskModeRefused>().Select(r => r.Reason)));
        return player;
    }

    /// <summary>Puts a ground item on the player's cell: a monster's drop unless <paramref name="loot"/> is false, pouch loot with <paramref name="pouch"/>.</summary>
    internal static EntityId Ground(QuestRig rig, EntityId near, string itemId, int quantity, bool loot = true, bool pouch = false, EntityId? owner = null)
    {
        var item = new GroundItem(itemId, quantity, default, owner, 0, pouch ? long.MaxValue : 0, long.MaxValue) { Loot = loot, Pouch = pouch };
        var ground = rig.World.Spawn(EntityKind.Item, rig.Get(near).MapId, rig.Get(near).Cell, Directions.S, e =>
        {
            e.DefinitionId = itemId;
            e.GroundItem = item;
        });
        rig.Ticks();
        return ground;
    }

    internal static EntityId Take(QuestRig rig, EntityId player, string itemId, int quantity, bool loot = true, bool pouch = false, EntityId? owner = null)
    {
        var ground = Ground(rig, player, itemId, quantity, loot, pouch, owner);
        rig.Send(new PickUp(player, ground));
        rig.Ticks(3);
        return ground;
    }

    private static (string, int)[] Pouch(QuestRig rig, EntityId player) => rig.Get(player).Risk?.Pouch.Select(p => (p.ItemId, p.Quantity)).ToArray() ?? [];

    private static int Stacks(QuestRig rig, EntityId player) => rig.Get(player).Statuses?.Find(Burnout)?.Stacks ?? 0;

    private static void WalkTo(QuestRig rig, EntityId player, GridCell cell)
    {
        rig.Send(new MoveTo(player, cell));
        rig.TickUntil(() => rig.Get(player).Cell.Equals(cell), 200, "the walk to " + cell);
        rig.Ticks(2);
    }

    /// <summary>The player dies to a monster of the meadow's own herds: beside one of them with one HP and no boost, it attacks and is hit back.</summary>
    private static void Die(QuestRig rig, EntityId player)
    {
        rig.Get(player).Stats!.Modifiers.RemoveBySource("test:boost");
        var grid = rig.Instance.Grid;
        for (var i = 0; i < 1500 && !rig.Get(player).Dead; i++)
        {
            var own = rig.Get(player);
            own.Vitals!.Hp = 1;
            if (i % 50 == 0)
            {
                var boar = rig.Instance.Entities.First(e => e.Kind == EntityKind.Monster && !e.Dead && e.DefinitionId == "monster.thornback_boar");
                var beside = new[] { new GridCell(boar.Cell.X - 1, boar.Cell.Y), new GridCell(boar.Cell.X + 1, boar.Cell.Y), new GridCell(boar.Cell.X, boar.Cell.Y - 1), new GridCell(boar.Cell.X, boar.Cell.Y + 1) }
                    .First(c => grid.IsWalkable(c.X, c.Y));
                if (GridDistance.Chebyshev(own.Cell, boar.Cell) > 1) rig.World.Warp(player, QuestRig.Meadow, beside);
                rig.Ticks();
                rig.Send(new AttackTarget(player, boar.Id));
            }
            rig.Ticks();
        }
        rig.Get(player).Dead.ShouldBeTrue("test setup: the boar kills a character with one HP");
        rig.Ticks(2);
    }

    private static List<string> Notices(QuestRig rig, EntityId player) =>
        rig.Of<RiskChanged>().Where(e => e.Player == player && e.Message.Notice is not null).Select(e => e.Message.Notice!).ToList();

    private static int OutOfCombatTicks => TestGrids.SampleContent.Balance.Regen.OutOfCombatDelayMs / TickRate.IntervalMs + 1;

    // ---- the toggle -------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Switching_on_is_refused_in_a_safe_zone_for_an_unknown_mode_and_twice_and_taken_outside()
    {
        var rig = new QuestRig();
        var safe = rig.Join();   // the start cell is in the meadow's safe zone
        Toggle(rig, safe, true);
        rig.Of<RiskModeRefused>().ShouldHaveSingleItem().ShouldBe(new RiskModeRefused(safe, Overtime, RiskReasons.SafeZone));
        rig.Get(safe).Risk.ShouldBeNull("a refusal changes nothing");

        var player = rig.Join(QuestRig.Field);
        Toggle(rig, player, true, "risk_mode.nowhere");
        rig.Of<RiskModeRefused>().Last().Reason.ShouldBe(RiskReasons.UnknownMode);
        Toggle(rig, player, false);
        rig.Of<RiskModeRefused>().Last().Reason.ShouldBe(RiskReasons.NotOn);

        Toggle(rig, player, true);
        var def = TestGrids.SampleContent.RiskModes.Get(Overtime);
        var on = rig.Of<RiskChanged>().ShouldHaveSingleItem().Message;
        (on.On, on.Notice, on.CooldownMs, on.PouchSlots, on.Pouch.Count).ShouldBe((Overtime, RiskNotices.On, Cooldown, 20, 0));
        on.Modes.ShouldHaveSingleItem().ShouldBe(new RiskModeRecord(Overtime, "Overtime", def.Description, def.RiskText, "Unbanked OT loot"));

        rig.Clock.Advance(Cooldown);
        Toggle(rig, player, true);
        rig.Of<RiskModeRefused>().Last().Reason.ShouldBe(RiskReasons.AlreadyOn);
    }

    [Fact]
    public void A_switch_waits_for_the_cooldown_and_off_is_refused_in_combat()
    {
        var rig = new QuestRig();
        var player = On(rig, Fielded(rig));

        Toggle(rig, player, false);
        rig.Of<RiskModeRefused>().Last().Reason.ShouldBe(RiskReasons.OnCooldown, "the toggle cannot be flipped around a fight");
        rig.Clock.Advance(Cooldown - 1);
        Toggle(rig, player, false);
        rig.Of<RiskModeRefused>().Last().Reason.ShouldBe(RiskReasons.OnCooldown);
        rig.Clock.Advance(1);

        // In combat: a hit dealt within regen.out_of_combat_delay_ms.
        rig.Kill(player, "monster.gel_slime");
        Toggle(rig, player, false);
        rig.Of<RiskModeRefused>().Last().Reason.ShouldBe(RiskReasons.InCombat);
        rig.Get(player).Risk!.ModeId.ShouldBe(Overtime);

        rig.Ticks(OutOfCombatTicks);
        Toggle(rig, player, false);
        rig.Get(player).Risk!.ModeId.ShouldBeNull();
        Notices(rig, player).Last().ShouldBe(RiskNotices.Off);

        // Off starts the cooldown too: no flipping back on for the next fight.
        Toggle(rig, player, true);
        rig.Of<RiskModeRefused>().Last().Reason.ShouldBe(RiskReasons.OnCooldown);
        rig.Clock.Advance(Cooldown);
        Toggle(rig, player, true);
        rig.Get(player).Risk!.ModeId.ShouldBe(Overtime);
    }

    // ---- the bonus --------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Kills slimes and counts what dropped: the monster's own roll, and pouch loot (the owner's for its whole lifetime).</summary>
    private static (int Plain, int PouchLoot) Drops(QuestRig rig, EntityId player, int kills)
    {
        var before = rig.Of<ItemDropped>().Count;
        for (var i = 0; i < kills; i++) rig.Kill(player, "monster.gel_slime");
        var items = rig.Of<ItemDropped>().Skip(before).ToList();
        var pouch = items.Count(d => d.OwnerUntilMs == d.ExpiresAtMs);
        return (items.Count - pouch, pouch);
    }

    [Fact]
    public void The_drop_bonus_is_one_more_roll_for_the_player_on_overtime_only_while_it_is_on()
    {
        var rig = new QuestRig();
        var player = Fielded(rig);
        Drops(rig, player, 30).PouchLoot.ShouldBe(0, "off: the monster's own roll and nothing else");

        On(rig, player);
        var (plain, extra) = Drops(rig, player, 60);
        plain.ShouldBeGreaterThan(15, "the monster's own roll is untouched (a glob at 0.6)");
        extra.ShouldBeInRange(6, 40, "one more roll at half of every chance: about 0.3 globs a kill");
        rig.Of<ItemDropped>().Last(d => d.OwnerUntilMs == d.ExpiresAtMs).Owner.ShouldBe(player, "pouch loot is the player's for its whole lifetime");

        rig.Clock.Advance(Cooldown);
        rig.Ticks(OutOfCombatTicks);
        Toggle(rig, player, false);
        rig.Get(player).Risk!.ModeId.ShouldBeNull();
        Drops(rig, player, 30).PouchLoot.ShouldBe(0, "off again");
    }

    [Fact]
    public void The_bonus_shares_the_cap_with_a_live_event_and_a_run_bonus()
    {
        var content = RiskContent.From(TestGrids.SampleContent);
        var rig = new QuestRig();
        var player = On(rig, Fielded(rig));
        var entity = rig.Get(player);

        RiskBonus.Total(entity, content, BonusKinds.DropRate, 0).ShouldBe(50);
        RiskBonus.Total(entity, content, BonusKinds.DropRate, 20).ShouldBe(70, "a live event's 20 before it");
        RiskBonus.Total(entity, content, BonusKinds.DropRate, 70).ShouldBe(100, "an event's 40 and a run bonus's 30 before it: 120 is cut at events.max_bonus_percent");
        RiskBonus.Total(entity, content, BonusKinds.DropRate, 100).ShouldBe(100);
        RiskBonus.Total(entity, content, BonusKinds.Exp, 20).ShouldBe(20, "Overtime gives drops, nothing else");
        RiskBonus.Total(rig.Get(rig.Join(QuestRig.Field)), content, BonusKinds.DropRate, 20).ShouldBe(20, "nobody else's number moves");
        RiskBonus.Total(null, content, BonusKinds.DropRate, 20).ShouldBe(20);

        // The run bonus itself, as the dungeon queue gives it (30 on drops), on top of an event's 40: the kill reads the three in this order.
        var run = new Game.Server.World.DungeonQueue.RunBonus("map.x", "Hazard Pay", BonusKinds.All.Ordered.Select(k => k == BonusKinds.DropRate ? 30 : 0).ToArray(), 100);
        Game.Shared.RiskModes.RiskRules.Total(40, 30, run.Cap).ShouldBe(70);
        RiskBonus.Total(entity, content, BonusKinds.DropRate, 70).ShouldBe(100);

        // On the tick: with the events' drop bonus at the cap already, the mode adds no roll at all.
        rig.Instance.BonusState.Set([Game.Tests.LiveEvents.LiveEventRulesTests.Event("event.loot", "schedule.x", (BonusKinds.DropRate, 100))], 100);
        Drops(rig, player, 20).PouchLoot.ShouldBe(0);
    }

    [Fact]
    public void A_mode_that_gives_exp_raises_it_under_the_cap()
    {
        var mode = RiskRulesTests.Mode(status: null, bonuses: [(BonusKinds.Exp, 50), (BonusKinds.JobExp, 80)]);
        var content = new RiskContent([mode], [], new Game.Shared.Definitions.LiveEventBalanceDef { MaxBonusPercent = 60 });
        var rig = new QuestRig();
        var player = rig.Join(QuestRig.Field);
        rig.Get(player).Risk = new RiskState { ModeId = mode.Id };
        var entity = rig.Get(player);
        RiskBonus.Total(entity, content, BonusKinds.Exp, 0).ShouldBe(50);
        RiskBonus.Total(entity, content, BonusKinds.Exp, 20).ShouldBe(60, "cut at the cap with the event's");
        RiskBonus.Total(entity, content, BonusKinds.JobExp, 0).ShouldBe(60);
        RiskBonus.Total(entity, content, BonusKinds.DropRate, 0).ShouldBe(0);
    }

    // ---- Burnout ----------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Burnout_grows_a_stack_a_minute_up_to_ten_and_weakens_per_stack()
    {
        var rig = new QuestRig();
        var player = On(rig, rig.Join(QuestRig.Field));
        var sheet = rig.Get(player).Stats!;
        var atk = sheet.Get("atk");
        Stacks(rig, player).ShouldBe(0);

        rig.Clock.Advance(Minute - 1);
        rig.Ticks(4);
        Stacks(rig, player).ShouldBe(0, "not a minute yet");
        rig.Clock.Advance(1);
        rig.Ticks(4);
        Stacks(rig, player).ShouldBe(1);
        var active = rig.Get(player).Statuses!.Find(Burnout)!;
        (active.Held, active.EndsAtMs).ShouldBe((true, Game.Shared.Effects.StatusSet.NoEnd), "no timer: it does not run out by itself");
        sheet.Get("atk").ShouldBe(atk * 0.97, 0.0001);

        rig.Clock.Advance(2 * Minute);
        rig.Ticks(4);
        Stacks(rig, player).ShouldBe(3, "the time passed counts, however many ticks it took");
        sheet.Get("atk").ShouldBe(atk * 0.91, 0.0001);
        rig.Of<StatusApplied>().Where(s => s.Target == player && s.StatusId == Burnout).Select(s => s.Stacks).ShouldBe([1, 3]);

        rig.Clock.Advance(30 * Minute);
        rig.Ticks(4);
        Stacks(rig, player).ShouldBe(10, "the status's max_stacks");
        sheet.Get("atk").ShouldBe(atk * 0.70, 0.0001);
        rig.Get(player).Risk!.Stacks.ShouldBe(10);
    }

    [Fact]
    public void Burnout_stays_when_the_mode_goes_off_goes_in_a_safe_zone_and_is_held_again_when_something_takes_it()
    {
        var rig = new QuestRig();
        var player = On(rig, rig.Join(QuestRig.Field));
        var atk = rig.Get(player).Stats!.Get("atk");
        rig.Clock.Advance(2 * Minute);
        rig.Ticks(4);
        Stacks(rig, player).ShouldBe(2);

        // Walking into the safe zone with the mode on rests nothing.
        WalkTo(rig, player, QuestRig.Start);
        Stacks(rig, player).ShouldBe(2);

        // Taken away by something else (a cleanse, a map change): it is owed, so it is held again.
        rig.Publish(new Game.Server.World.Auras.AuraUncovered(player, Burnout));
        rig.Ticks(2);
        rig.TickUntil(() => Stacks(rig, player) == 2, 10, "Burnout held again at its count");

        // Off outside: the stacks stay and stop growing.
        WalkTo(rig, player, QuestRig.Field);
        Toggle(rig, player, false);
        rig.Get(player).Risk!.ModeId.ShouldBeNull();
        rig.Clock.Advance(5 * Minute);
        rig.Ticks(4);
        Stacks(rig, player).ShouldBe(2);

        // Off and safe: rested.
        WalkTo(rig, player, QuestRig.Start);
        rig.TickUntil(() => Stacks(rig, player) == 0, 10, "Burnout gone");
        rig.Of<StatusRemoved>().Last(s => s.Target == player && s.StatusId == Burnout).Reason.ShouldBe(StatusEndReasons.AuraEnded);
        rig.Get(player).Stats!.Get("atk").ShouldBe(atk, 0.0001);
        rig.Clock.Advance(Cooldown);
        rig.Ticks(4);
        rig.Get(player).Risk.ShouldBeNull("nothing is left to keep");
    }

    [Fact]
    public void Switching_off_and_on_again_does_not_reset_the_stacks()
    {
        var rig = new QuestRig();
        var player = On(rig, rig.Join(QuestRig.Field));
        rig.Clock.Advance(3 * Minute);
        rig.Ticks(4);
        Toggle(rig, player, false);
        rig.Clock.Advance(Cooldown);
        Toggle(rig, player, true);
        rig.Ticks(3);
        (rig.Get(player).Risk!.ModeId, Stacks(rig, player)).ShouldBe((Overtime, 3));
        rig.Clock.Advance(Minute);
        rig.Ticks(4);
        Stacks(rig, player).ShouldBe(4);
    }

    // ---- the pouch --------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_monsters_drop_goes_to_the_pouch_while_the_mode_is_on_and_to_the_bag_otherwise()
    {
        var rig = new QuestRig();
        var player = rig.Join(QuestRig.Field);
        Take(rig, player, Glob, 2);
        rig.Count(player, Glob).ShouldBe(2, "off: the bag, as ever");
        rig.Get(player).Risk.ShouldBeNull();

        On(rig, player);
        var revision = rig.Bag(player).Revision;
        var ground = Take(rig, player, Glob, 3);
        Take(rig, player, Glob, 1);
        Take(rig, player, Draught, 1);
        Pouch(rig, player).ShouldBe([(Glob, 4), (Draught, 1)]);
        rig.Count(player, Glob).ShouldBe(2, "nothing reached the bag");
        rig.Bag(player).Revision.ShouldBe(revision, "and the bag was not touched: no inventory_changed");
        rig.Of<ItemAcquired>().ShouldContain(a => a.Player == player && a.Source == ground, "the pick-up is still an acquisition (the autopilot waits for it)");
        rig.Instance.TryGetEntity(ground, out _).ShouldBeFalse("the ground item is gone");
        var told = rig.Of<RiskChanged>().Last(e => e.Player == player).Message;
        (told.Notice, told.On).ShouldBe((RiskNotices.Pouched, Overtime));
        told.Pouch.ShouldBe([new RiskPouchRecord(Glob, 4), new RiskPouchRecord(Draught, 1)]);

        // What a player put down was in a bag already: it goes back to a bag.
        Take(rig, player, Glob, 5, loot: false);
        rig.Count(player, Glob).ShouldBe(7);
        Pouch(rig, player).ShouldBe([(Glob, 4), (Draught, 1)]);
    }

    [Fact]
    public void A_full_pouch_refuses_a_new_item_and_still_stacks_one_it_has()
    {
        var rig = new QuestRig();
        var player = On(rig, rig.Join(QuestRig.Field));
        var items = TestGrids.SampleContent.Items.All.Select(i => i.Id).Where(id => id != Glob).Take(20).ToArray();
        foreach (var item in items) Take(rig, player, item, 1);
        Pouch(rig, player).Length.ShouldBe(20, "pouch_slots");

        var left = Take(rig, player, Glob, 1);
        rig.Of<ItemRefused>().Last().ShouldBe(new ItemRefused(player, MessageTypes.PickUp, ItemReasons.PouchFull, left.Value));
        rig.Instance.TryGetEntity(left, out var still).ShouldBeTrue();
        still!.GroundItem.ShouldNotBeNull("refused: it stays on the ground");
        rig.Count(player, Glob).ShouldBe(0, "and never falls through to the bag");

        Take(rig, player, items[0], 4);
        Pouch(rig, player)[0].ShouldBe((items[0], 5));
    }

    // ---- banking ----------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Walking_into_a_safe_zone_banks_the_pouch_in_one_change()
    {
        var rig = new QuestRig();
        var player = On(rig, rig.Join(QuestRig.Field));
        Take(rig, player, Glob, 4);
        Take(rig, player, Draught, 2);
        var draughts = rig.Count(player, Draught);
        var changes = rig.Of<InventoryChanged>().Count(c => c.Player == player);

        WalkTo(rig, player, QuestRig.Start);

        Pouch(rig, player).ShouldBeEmpty();
        (rig.Count(player, Glob), rig.Count(player, Draught)).ShouldBe((4, draughts + 2));
        var change = rig.Of<InventoryChanged>().Where(c => c.Player == player).Skip(changes).ShouldHaveSingleItem("both stacks in one change: never half a bank");
        change.Cause.ShouldBe(InventoryChanges.Banked);
        var told = rig.Of<RiskChanged>().Last(e => e.Player == player).Message;
        (told.Notice, told.Reason, told.Pouch.Count, told.On).ShouldBe((RiskNotices.Banked, null, 0, Overtime), "the mode stays on: banking is the safe zone's, not the switch's");

        // A pick-up inside the safe zone with the mode on is pouched and banked on the next tick.
        Take(rig, player, Glob, 1);
        rig.Ticks(2);
        (rig.Count(player, Glob), Pouch(rig, player).Length).ShouldBe((5, 0));
    }

    [Fact]
    public void A_full_bag_banks_what_fits_says_why_and_banks_the_rest_once_there_is_room()
    {
        var rig = new QuestRig();
        var player = On(rig, rig.Join(QuestRig.Field));
        rig.Get(player).Stats!.Modifiers.Add("test:strong", "weight_limit", Game.Shared.Definitions.ModifierOp.Flat, 1_000_000);
        rig.Ticks(2);
        var draughts = rig.Count(player, Draught);
        draughts.ShouldBeGreaterThan(0, "test setup: a new character carries draughts, so the pouch's join a stack");
        var max = TestGrids.SampleContent.Balance.Inventory.MaxEntries;
        while (rig.Bag(player).Entries.Count < max - 1) rig.Put(player, "item.leather_cap");   // equipment takes an entry each: one entry is left
        Take(rig, player, Glob, 3);
        Take(rig, player, Draught, 1);
        Take(rig, player, "item.antidote", 2);

        WalkTo(rig, player, QuestRig.Start);

        // The globs take the last entry; the draught joins the stack the bag has; the antidotes need an entry there is none of.
        (rig.Count(player, Glob), rig.Count(player, Draught)).ShouldBe((3, draughts + 1));
        Pouch(rig, player).ShouldBe([("item.antidote", 2)]);
        var told = rig.Of<RiskChanged>().Last(e => e.Player == player).Message;
        (told.Notice, told.Reason).ShouldBe((RiskNotices.BankRefused, ItemReasons.InventoryFull));
        var notices = Notices(rig, player).Count;
        rig.Ticks(20);
        Notices(rig, player).Count.ShouldBe(notices, "it does not try, or say so, every tick");

        // Room: the next change of the bag banks the rest.
        rig.Send(new DropItem(player, rig.Bag(player).Entries.First(e => e.ItemId == "item.leather_cap").Id, 1));
        rig.Ticks(3);
        Pouch(rig, player).ShouldBeEmpty();
        rig.Count(player, "item.antidote").ShouldBe(2);
        Notices(rig, player).Last().ShouldBe(RiskNotices.Banked);
    }

    [Fact]
    public void A_pouch_too_heavy_for_the_bag_banks_the_part_that_fits()
    {
        var rig = new QuestRig();
        var player = On(rig, rig.Join(QuestRig.Field));
        var weight = TestGrids.SampleContent.Items.Get(Glob).Weight;
        weight.ShouldBeGreaterThan(0, "test setup: a glob weighs something");
        Take(rig, player, Glob, 50);
        var bag = rig.Bag(player);
        // Room for exactly seven globs.
        rig.Get(player).Stats!.Modifiers.Add("test:weak", "weight_limit", Game.Shared.Definitions.ModifierOp.Flat, bag.Weight + 8 * weight - 1 - bag.WeightLimit);
        rig.Ticks(2);
        bag.WeightLimit.ShouldBe(bag.Weight + 8 * weight - 1, "test setup");

        WalkTo(rig, player, QuestRig.Start);

        rig.Count(player, Glob).ShouldBe(7);
        Pouch(rig, player).ShouldBe([(Glob, 43)]);
        bag.Weight.ShouldBeLessThanOrEqualTo(bag.WeightLimit);
        var told = rig.Of<RiskChanged>().Last(e => e.Player == player).Message;
        (told.Notice, told.Reason).ShouldBe((RiskNotices.BankRefused, ItemReasons.TooHeavy));

        // Stronger: the limit changed, so it is tried again without anything else happening.
        rig.Get(player).Stats!.Modifiers.Add("test:strong", "weight_limit", Game.Shared.Definitions.ModifierOp.Flat, 100_000);
        rig.Ticks(3);
        (rig.Count(player, Glob), Pouch(rig, player).Length).ShouldBe((50, 0));
    }

    // ---- death ------------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Dying_destroys_the_pouch_ends_the_mode_and_the_stacks_and_drops_nothing()
    {
        var rig = new QuestRig();
        var player = On(rig, rig.Join(QuestRig.Field));
        Take(rig, player, Glob, 6);
        Take(rig, player, Draught, 1);
        rig.Clock.Advance(2 * Minute);
        rig.Ticks(4);
        Stacks(rig, player).ShouldBe(2);
        var (globs, draughts) = (rig.Count(player, Glob), rig.Count(player, Draught));
        var grounded = rig.Instance.Entities.Count(e => e.Kind == EntityKind.Item);

        Die(rig, player);

        var risk = rig.Get(player).Risk.ShouldNotBeNull();
        (risk.ModeId, risk.Stacks, risk.Pouch.Count).ShouldBe((null, 0, 0));
        (rig.Count(player, Glob), rig.Count(player, Draught)).ShouldBe((globs, draughts), "nothing of the pouch reached the bag");
        rig.Instance.Entities.Count(e => e.Kind == EntityKind.Item).ShouldBe(grounded, "and nothing of it lies on the ground for anyone");
        var told = rig.Of<RiskChanged>().Last(e => e.Player == player).Message;
        (told.Notice, told.On, told.Pouch.Count).ShouldBe((RiskNotices.Lost, null, 0));
        told.CooldownMs.ShouldBeGreaterThan(0, "the death starts the cooldown");

        rig.Send(new Respawn(player));
        rig.TickUntil(() => !rig.Get(player).Dead, 20, "the respawn");
        rig.Ticks(5);
        (Stacks(rig, player), rig.Get(player).Risk?.Pouch.Count ?? 0, rig.Get(player).Risk?.ModeId).ShouldBe((0, 0, null), "nothing comes back with the respawn");
    }

    [Fact]
    public void Switching_off_before_dying_does_not_save_the_pouch()
    {
        var rig = new QuestRig();
        var player = On(rig, rig.Join(QuestRig.Field));
        Take(rig, player, Glob, 6);
        rig.Clock.Advance(Cooldown);
        Toggle(rig, player, false);
        rig.Get(player).Risk!.ModeId.ShouldBeNull();
        Pouch(rig, player).ShouldBe([(Glob, 6)], "switching off banks nothing outside a safe zone");

        Die(rig, player);

        Pouch(rig, player).ShouldBeEmpty();
        rig.Count(player, Glob).ShouldBe(0);
        Notices(rig, player).Last().ShouldBe(RiskNotices.Lost);
    }

    [Fact]
    public void A_dead_character_in_a_safe_zone_banks_nothing()
    {
        var rig = new QuestRig();
        var player = On(rig, rig.Join(QuestRig.Field));
        Take(rig, player, Glob, 6);
        // Dead, and in the safe zone by whatever moved it: the bank is for the living.
        var entity = rig.Get(player);
        entity.Dead = true;
        entity.Cell = QuestRig.Start;
        rig.Ticks(3);
        rig.Count(player, Glob).ShouldBe(0);
        Pouch(rig, player).ShouldBe([(Glob, 6)]);
    }

    // ---- the ways around the loss -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Pouch_loot_is_its_owners_alone_and_is_pouched_even_after_switching_off()
    {
        var rig = new QuestRig();
        var player = On(rig, rig.Join(QuestRig.Field));
        var friend = rig.Join(QuestRig.Field);
        var loot = Ground(rig, player, Glob, 2, pouch: true, owner: player);

        // A friend who is not on overtime cannot collect the bonus, however long it lies there.
        rig.Send(new PickUp(friend, loot));
        rig.Ticks(3);
        rig.Of<ItemRefused>().Last().ShouldBe(new ItemRefused(friend, MessageTypes.PickUp, ItemReasons.NotYours, loot.Value));
        rig.Count(friend, Glob).ShouldBe(0);

        // Nor can its owner take it to the bag by switching off first.
        rig.Clock.Advance(Cooldown);
        Toggle(rig, player, false);
        rig.Get(player).Risk!.ModeId.ShouldBeNull();
        rig.Send(new PickUp(player, loot));
        rig.Ticks(3);
        Pouch(rig, player).ShouldBe([(Glob, 2)]);
        rig.Count(player, Glob).ShouldBe(0);
    }

    [Fact]
    public void Combat_marks_the_bonus_rolls_drops_as_pouch_loot_for_their_whole_lifetime()
    {
        var rig = new QuestRig();
        var player = On(rig, Fielded(rig));
        Drops(rig, player, 40).PouchLoot.ShouldBeGreaterThan(0);
        var loot = rig.Instance.Entities.Where(e => e.GroundItem is { Pouch: true }).Select(e => e.GroundItem!).ToList();
        var plain = rig.Instance.Entities.Where(e => e.GroundItem is { Pouch: false }).Select(e => e.GroundItem!).ToList();
        loot.ShouldNotBeEmpty();
        loot.ShouldAllBe(i => i.Loot && i.Owner == player && i.OwnerUntilMs == i.ExpiresAtMs);
        plain.ShouldAllBe(i => i.Loot && i.OwnerUntilMs < i.ExpiresAtMs, "the monster's own roll keeps the loot priority's three seconds");
        var other = rig.Join(QuestRig.Field);
        LootRules.MayPickUp(loot[0], other, loot[0].ExpiresAtMs - 1).ShouldBeFalse();
        LootRules.MayPickUp(loot[0], player, loot[0].ExpiresAtMs - 1).ShouldBeTrue();
    }

    [Fact]
    public void Nothing_that_names_a_bag_entry_reaches_the_pouch()
    {
        var rig = new QuestRig();
        var player = On(rig, rig.Join(QuestRig.Field));
        var carried = rig.Count(player, Draught);
        Take(rig, player, Draught, 3);
        rig.Count(player, Draught).ShouldBe(carried, "the pouch is no bag entry: it has no id to name");

        // Using, dropping, equipping and selling take a bag entry's id (so do a trade's offer and the storages); an id the bag does not have is refused.
        var unknown = rig.Bag(player).Entries.Max(e => e.Id) + 1000;
        var refused = rig.Of<ItemRefused>().Count(r => r.Player == player);
        rig.Send(new UseItem(player, unknown));
        rig.Send(new DropItem(player, unknown, 1));
        rig.Send(new Equip(player, unknown, null));
        rig.Ticks(3);
        rig.Of<ItemRefused>().Count(r => r.Player == player).ShouldBe(refused + 3);
        Pouch(rig, player).ShouldBe([(Draught, 3)]);

        // Dropping every draught of the bag drops the bag's, never the pouch's.
        foreach (var entry in rig.Bag(player).Entries.Where(e => e.ItemId == Draught).ToArray()) rig.Send(new DropItem(player, entry.Id, entry.Quantity));
        rig.Ticks(3);
        rig.Count(player, Draught).ShouldBe(0);
        Pouch(rig, player).ShouldBe([(Draught, 3)]);
    }

    [Fact]
    public void A_map_change_carries_the_mode_the_stacks_and_the_pouch_and_arriving_in_a_safe_zone_banks()
    {
        var rig = new QuestRig();
        var player = On(rig, rig.Join(QuestRig.Field));
        Take(rig, player, Glob, 2);
        rig.Clock.Advance(Minute);
        rig.Ticks(4);
        Stacks(rig, player).ShouldBe(1);

        // To another map (statuses end on a map change), onto a safe cell there.
        var office = TestGrids.SampleContent.Grids["map.office_floor"];
        var arrival = Enumerable.Range(0, office.Width * office.Height).Select(i => new GridCell(i % office.Width, i / office.Width))
            .First(c => office.IsWalkable(c.X, c.Y) && SafeZones.Contains(office, c));
        rig.World.Warp(player, "map.office_floor", arrival);
        rig.TickUntil(() => rig.World.GetInstance("map.office_floor").TryGetEntity(player, out _), 20, "the warp");
        rig.Ticks(8);

        var risk = rig.Get(player).Risk.ShouldNotBeNull();
        (risk.ModeId, risk.Stacks).ShouldBe((Overtime, 1), "the mode and what it is owed travel with the character");
        Stacks(rig, player).ShouldBe(1, "Burnout is held again on the new map");
        risk.Pouch.ShouldBeEmpty("arriving in a safe zone banks");
        rig.Count(player, Glob).ShouldBe(2);
    }

    // ---- the rest ---------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Without_a_mode_on_nothing_is_kept_and_a_fresh_view_still_names_the_modes()
    {
        var rig = new QuestRig();
        var player = Fielded(rig);
        rig.Kill(player, "monster.gel_slime");
        rig.Ticks(20);
        rig.Get(player).Risk.ShouldBeNull();
        rig.Of<RiskChanged>().ShouldBeEmpty();
        rig.Of<StatusHoldRequested>().ShouldBeEmpty();
        var view = rig.Instance.RiskView.MessageFor(player).ShouldNotBeNull();
        (view.On, view.Notice, view.Modes.Count, view.Pouch.Count).ShouldBe((null, null, 1, 0));
    }

    [Fact]
    public void The_same_seed_and_the_same_clock_give_the_same_run()
    {
        static string Run()
        {
            var rig = new QuestRig();
            var player = On(rig, Fielded(rig));
            for (var i = 0; i < 12; i++)
            {
                rig.Kill(player, "monster.gel_slime");
                rig.Clock.Advance(20_000);
            }
            Take(rig, player, Glob, 2);
            WalkTo(rig, player, QuestRig.Start);
            return string.Join("\n", rig.Events.Select(e => e.Event switch
            {
                ItemDropped d => $"{e.Tick} drop {d.ItemId} x{d.Quantity} at {d.Cell} until {d.OwnerUntilMs}",
                RiskChanged r => $"{e.Tick} risk {r.Message.Notice} {string.Join(",", r.Message.Pouch.Select(p => p.ItemId + "x" + p.Quantity))}",
                StatusApplied s when s.StatusId == Burnout => $"{e.Tick} burnout x{s.Stacks}",
                InventoryChanged c => $"{e.Tick} bag {c.Cause} {c.Revision}",
                _ => null,
            }).Where(l => l is not null));
        }

        var first = Run();
        first.ShouldContain("burnout x");
        first.ShouldContain("risk banked");
        Run().ShouldBe(first);
    }
}
