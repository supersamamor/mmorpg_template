using Game.Server.Calendar;
using Game.Server.Events;
using Game.Server.World;
using Game.Server.World.Calendar;
using Game.Server.World.Combat;
using Game.Server.World.Dialogue;
using Game.Server.World.Effects;
using Game.Server.World.Inventory;
using Game.Server.World.LiveEvents;
using Game.Server.World.Quests;
using Game.Shared.Calendar;
using Game.Shared.Definitions;
using Game.Shared.LiveEvents;
using Game.Shared.Protocol;
using Game.Shared.Random;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Calendar;
using Game.Tests.Server;
using Game.Tests.World;

namespace Game.Tests.LiveEvents;

/// <summary>
/// The real content on the real pipeline (<see cref="QuestRig"/>) under a wall clock the test sets (T-1015): the calendar service samples the fake clock, each
/// instance's calendar system moves its view, and the live event system sets the bonuses the other systems read.
/// </summary>
public sealed class LiveEventRig
{
    public const string Night = "event.night_differential";
    public const string Surge = "event.side_hustle_surge";

    public readonly FakeWallClock Wall = new();
    public readonly WorldTime Time = new();
    public readonly CalendarService Service;
    public readonly QuestRig Play;

    public LiveEventRig(long startUtcMs)
    {
        Wall.UtcNowMilliseconds = startUtcMs;
        Service = new CalendarService(Wall, Time, 1_000);
        Service.Sample();
        Play = new QuestRig(worldTime: Time);
    }

    /// <summary>Sets the wall clock, lets the service look at it as its timer would, and ticks until every instance has acted on it.</summary>
    public void At(long utcMs)
    {
        Wall.UtcNowMilliseconds = utcMs;
        Service.Sample();
        Play.Ticks(3);
    }

    public IActiveBonuses Bonuses => Play.Instance.Bonuses;

    public string[] Active(string mapId = QuestRig.Meadow) => Play.World.GetInstance(mapId).Bonuses.Active.Select(e => e.Id).ToArray();

    /// <summary>The live event edges of every map, as text, in the order they were delivered.</summary>
    public List<string> Edges() => Play.Events.Select(e => e.Event switch
    {
        LiveEventStarted s => "started " + s.EventId,
        LiveEventEnded s => "ended " + s.EventId,
        _ => null,
    }).Where(t => t is not null).Select(t => t!).ToList();

    /// <summary>A boosted new character standing in the field, where attacks work.</summary>
    public EntityId Fighter()
    {
        var player = Play.Join(QuestRig.Field);
        Play.Boost(player);
        return player;
    }
}

public class LiveEventServerTests
{
    // 2026-11-08 is no danger day or payday: by day nothing is on, by night only the night differential. (November since T-1018: the Pamasko Rush is on all
    // December, and these tests are about the other two events. Until then the same days of December 2026.)
    private static readonly long Day = Cal.Mnl(2026, 11, 8, 10);
    private static readonly long Evening = Cal.Mnl(2026, 11, 8, 21, 59, 59);
    private static readonly long Night = Cal.Mnl(2026, 11, 8, 23);
    private static readonly long Morning = Cal.Mnl(2026, 11, 9, 6);
    private static readonly long DangerDay = Cal.Mnl(2026, 11, 12, 10);
    private static readonly long DangerNight = Cal.Mnl(2026, 11, 12, 23);
    private static readonly long Payday = Cal.Mnl(2026, 11, 15, 10);

    private static MonsterDef Slime => TestGrids.SampleContent.Monsters.Get("monster.gel_slime");

    private static LiveEventDef Sample(string id) => TestGrids.SampleContent.LiveEvents.Get(id);

    // ---- the kill: EXP and job EXP ----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_kill_at_night_gives_twenty_percent_more_exp_and_job_exp()
    {
        var rig = new LiveEventRig(Night);
        var player = rig.Fighter();
        rig.Active().ShouldBe([LiveEventRig.Night]);
        (rig.Bonuses.Exp, rig.Bonuses.JobExp, rig.Bonuses.Currency, rig.Bonuses.DropRate).ShouldBe((20, 20, 20, 0));

        rig.Play.Kill(player, Slime.Id);

        var gain = rig.Play.Of<ExpGained>().ShouldHaveSingleItem();
        gain.BaseExp.ShouldBe(LiveEventRules.Apply(Slime.BaseExp, 20));
        gain.JobExp.ShouldBe(LiveEventRules.Apply(Slime.JobExp, 20));
        gain.BaseExp.ShouldBeGreaterThan(Slime.BaseExp, "test setup: the slime's EXP must be large enough for 20% to show");
        gain.JobExp.ShouldBeGreaterThan(Slime.JobExp);
    }

    [Fact]
    public void A_kill_by_day_gives_the_monsters_own_exp()
    {
        var rig = new LiveEventRig(Day);
        var player = rig.Fighter();
        rig.Active().ShouldBeEmpty();
        (rig.Bonuses.Exp, rig.Bonuses.JobExp, rig.Bonuses.Currency, rig.Bonuses.DropRate).ShouldBe((0, 0, 0, 0));

        rig.Play.Kill(player, Slime.Id);

        var gain = rig.Play.Of<ExpGained>().ShouldHaveSingleItem();
        (gain.BaseExp, gain.JobExp).ShouldBe((Slime.BaseExp, Slime.JobExp));
    }

    [Fact]
    public void Without_a_wall_time_no_event_is_on_and_every_number_is_as_before()
    {
        // The pipeline every other test of the suite runs: no calendar service, so the calendar is never known (the goldens' case).
        var rig = new QuestRig();
        var player = rig.Join(QuestRig.Field);
        rig.Boost(player);

        rig.Kill(player, Slime.Id);
        rig.Ticks(5);

        rig.Instance.Calendar.Known.ShouldBeFalse();
        rig.Instance.Bonuses.Active.ShouldBeEmpty();
        var gain = rig.Of<ExpGained>().ShouldHaveSingleItem();
        (gain.BaseExp, gain.JobExp).ShouldBe((Slime.BaseExp, Slime.JobExp));
        rig.Of<LiveEventStarted>().ShouldBeEmpty();
    }

    // ---- start and end under the fake clock ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_night_differential_starts_at_ten_and_ends_at_six_once_on_every_instance()
    {
        var rig = new LiveEventRig(Evening);
        var player = rig.Fighter();
        rig.Active().ShouldBeEmpty();
        rig.Play.Kill(player, Slime.Id);
        rig.Play.Of<ExpGained>().Last().BaseExp.ShouldBe(Slime.BaseExp, "one second before ten");

        rig.At(Evening + 1_000);   // 22:00:00

        var maps = rig.Play.World.Instances.Select(i => i.MapId).ToList();
        foreach (var map in maps) rig.Active(map).ShouldBe([LiveEventRig.Night], map);
        rig.Play.Of<LiveEventStarted>().Count.ShouldBe(maps.Count, "one start per instance");
        rig.Play.Of<LiveEventStarted>().ShouldAllBe(e => e.EventId == LiveEventRig.Night && e.Announcement == Sample(LiveEventRig.Night).StartAnnouncement);
        rig.Play.Kill(player, Slime.Id);
        rig.Play.Of<ExpGained>().Last().BaseExp.ShouldBe(LiveEventRules.Apply(Slime.BaseExp, 20));

        rig.At(Night);             // still night: no new edge
        rig.At(Morning - 1);       // 05:59:59.999
        rig.Active().ShouldBe([LiveEventRig.Night]);
        rig.Play.Of<LiveEventStarted>().Count.ShouldBe(maps.Count);
        rig.Play.Of<LiveEventEnded>().ShouldBeEmpty();

        rig.At(Morning);           // 06:00:00

        foreach (var map in maps) rig.Active(map).ShouldBeEmpty(map);
        rig.Play.Of<LiveEventEnded>().Count.ShouldBe(maps.Count);
        rig.Play.Of<LiveEventEnded>().ShouldAllBe(e => e.EventId == LiveEventRig.Night && e.Announcement == Sample(LiveEventRig.Night).EndAnnouncement);
        rig.Bonuses.Exp.ShouldBe(0);
        rig.Play.Kill(player, Slime.Id);
        rig.Play.Of<ExpGained>().Last().BaseExp.ShouldBe(Slime.BaseExp);
    }

    [Fact]
    public void An_event_already_on_when_the_server_starts_raises_no_start_but_its_bonus_counts_and_it_ends()
    {
        var rig = new LiveEventRig(Night);
        rig.Play.Ticks(5);

        rig.Active().ShouldBe([LiveEventRig.Night]);
        rig.Edges().ShouldBeEmpty("the first look only takes the state: the view is the truth");

        rig.At(Morning);

        rig.Play.Of<LiveEventEnded>().Count.ShouldBe(rig.Play.World.Instances.Count);
    }

    [Fact]
    public void On_a_danger_night_both_events_are_on_and_each_ends_on_its_own_schedule()
    {
        var rig = new LiveEventRig(DangerDay);
        rig.Play.Ticks(2);
        rig.Active().ShouldBe([LiveEventRig.Surge]);
        (rig.Bonuses.Exp, rig.Bonuses.Percent(BonusKinds.Affinity)).ShouldBe((0, 50));

        rig.At(DangerNight);

        rig.Active().ShouldBe([LiveEventRig.Night, LiveEventRig.Surge]);   // id order
        (rig.Bonuses.Exp, rig.Bonuses.JobExp, rig.Bonuses.Currency, rig.Bonuses.DropRate, rig.Bonuses.Percent(BonusKinds.Affinity)).ShouldBe((20, 20, 20, 0, 50));
        rig.Bonuses.Percent("gold").ShouldBe(0);

        rig.At(Cal.Mnl(2026, 11, 15, 0, 0, 1));   // the 15th, just after midnight: the danger days are over, the night goes on
        rig.Active().ShouldBe([LiveEventRig.Night]);
        rig.At(Payday);
        rig.Active().ShouldBeEmpty();
    }

    // ---- stacking and the cap, on a pipeline of its own -------------------------------------------------------------------------------------------

    private sealed class SmallRig
    {
        public readonly WorldTime Time = new();
        public readonly GameWorld World;
        public readonly List<IGameEvent> Events = new();
        public readonly List<(int Exp, int Drop, int Count)> Seen = new();

        public SmallRig(int cap, params LiveEventDef[] events)
        {
            var calendar = GameCalendar.Create(Cal.Settings(), Cal.Manila,
                [Cal.Schedule("schedule.night", Cal.Window("22:00", "06:00")), Cal.Schedule("schedule.december", Cal.Window(months: [12])), Cal.Schedule("schedule.payday", Cal.Window(days: [15, 30]))]);
            var content = new LiveEventContent(events, new LiveEventBalanceDef { MaxBonusPercent = cap });
            var pipeline = new SystemPipeline()
                .Add(() => new CalendarSystem(calendar, Time))
                .Add(() => new LiveEventSystem(content))
                .Add(() => new LambdaSystem("reader", c => Seen.Add((c.Bonuses.Exp, c.Bonuses.DropRate, c.Bonuses.Active.Count))));
            World = new GameWorld([TestCombat.Open(8, 8)], pipeline, 1, new ManualClock(), new ListLog());
            Instance.Events.SubscribeAll(Events.Add);
        }

        public MapInstance Instance => World.Instances.Single();

        public (int Exp, int Drop, int Count) At(long utcMs)
        {
            Time.Advance(utcMs);
            for (var i = 0; i < 3; i++) Instance.Tick();
            return Seen[^1];
        }
    }

    [Fact]
    public void Two_events_on_at_once_add_up_and_the_sum_is_cut_at_the_cap()
    {
        LiveEventDef[] events =
        [
            LiveEventRulesTests.Event("event.december", "schedule.december", (BonusKinds.Exp, 60), (BonusKinds.DropRate, 10)),
            LiveEventRulesTests.Event("event.night", "schedule.night", (BonusKinds.Exp, 30)),
            LiveEventRulesTests.Event("event.payday", "schedule.payday", (BonusKinds.Exp, 50), (BonusKinds.DropRate, 15)),
        ];

        var rig = new SmallRig(100, events);
        rig.At(Cal.Mnl(2026, 11, 20, 10)).ShouldBe((0, 0, 0));        // November, by day: nothing
        rig.At(Cal.Mnl(2026, 12, 8, 10)).ShouldBe((60, 10, 1));       // December
        rig.At(Cal.Mnl(2026, 12, 8, 23)).ShouldBe((90, 10, 2));       // and the night: 60 + 30
        rig.At(Cal.Mnl(2026, 12, 15, 10)).ShouldBe((100, 25, 2));     // December and payday: 110, cut at 100; the drop rate adds up below it
        rig.At(Cal.Mnl(2026, 12, 15, 23)).ShouldBe((100, 25, 3));     // all three: 140, cut
        rig.At(Cal.Mnl(2027, 1, 2, 10)).ShouldBe((0, 0, 0));

        new SmallRig(200, events).At(Cal.Mnl(2026, 12, 15, 23)).ShouldBe((140, 25, 3));   // a wider cap lets the sum through
        new SmallRig(0, events).At(Cal.Mnl(2026, 12, 15, 23)).ShouldBe((0, 0, 3));        // the neutral default: the events are on, no bonus counts
    }

    [Fact]
    public void A_bonus_is_acted_on_the_tick_after_its_schedules_edge_and_edges_come_ended_first_in_id_order()
    {
        var rig = new SmallRig(100,
            LiveEventRulesTests.Event("event.b_night", "schedule.night", (BonusKinds.Exp, 30)),
            LiveEventRulesTests.Event("event.a_night", "schedule.night", (BonusKinds.Exp, 5)),
            LiveEventRulesTests.Event("event.payday", "schedule.payday", (BonusKinds.Exp, 50)));
        rig.At(Cal.Mnl(2026, 11, 15, 21));   // payday evening
        rig.Events.Clear();
        rig.Seen.Clear();

        rig.Time.Advance(Cal.Mnl(2026, 11, 15, 22));
        rig.Instance.Tick();   // the calendar's edge is raised in this tick and delivered at its end
        rig.Seen[^1].ShouldBe((50, 0, 1));
        rig.Events.OfType<ScheduleStarted>().ShouldHaveSingleItem();
        rig.Events.OfType<LiveEventStarted>().ShouldBeEmpty();
        rig.Instance.Tick();   // acted on now
        rig.Seen[^1].ShouldBe((85, 0, 3));
        rig.Events.OfType<LiveEventStarted>().Select(e => e.EventId).ShouldBe(["event.a_night", "event.b_night"]);

        rig.Events.Clear();
        rig.At(Cal.Mnl(2026, 11, 16, 0, 0, 1));   // payday is over, the night goes on
        rig.Events.Where(e => e is LiveEventStarted or LiveEventEnded).ShouldBe([new LiveEventEnded("event.payday", null)]);
        rig.Seen[^1].ShouldBe((35, 0, 2));
    }

    [Fact]
    public void A_tick_with_nothing_new_allocates_nothing()
    {
        var rig = new SmallRig(100, LiveEventRulesTests.Event("event.night", "schedule.night", (BonusKinds.Exp, 30)));
        rig.At(Cal.Mnl(2026, 11, 8, 23));
        rig.Seen.Capacity = 100_000;
        var instance = rig.Instance;

        var allocated = AllocationProbe.MinAllocatedBytes(() =>
        {
            for (var i = 0; i < 200; i++) instance.Tick();
        });

        allocated.ShouldBe(0);
        rig.Seen[^1].ShouldBe((30, 0, 1));
    }

    // ---- drops ---------------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_drop_rate_bonus_raises_every_chance_and_draws_the_same_random_numbers()
    {
        var table = TestCombat.Drops("drop.t", new DropEntryDef { ItemId = "item.half", Chance = 0.5 }, new DropEntryDef { ItemId = "item.rare", Chance = 0.1 },
            new DropEntryDef { ItemId = "item.never", Chance = 0 });
        (int Half, int Rare, int Never, int Next) Run(int? bonus)
        {
            IRandom random = new Pcg32Random(15, 4);
            var rolled = new List<RolledDrop>();
            for (var i = 0; i < 4_000; i++)
            {
                if (bonus is { } percent) DropRoller.Roll(table, random, rolled, percent);
                else DropRoller.Roll(table, random, rolled);
            }
            return (rolled.Count(r => r.ItemId == "item.half"), rolled.Count(r => r.ItemId == "item.rare"), rolled.Count(r => r.ItemId == "item.never"), random.Next(1_000_000));
        }

        var plain = Run(null);
        Run(0).ShouldBe(plain, "no event on: the same drops from the same seed");
        plain.Half.ShouldBeInRange(1_900, 2_100);
        plain.Rare.ShouldBeInRange(340, 460);
        var half = Run(50);    // 0.5 -> 0.75, 0.1 -> 0.15
        half.Half.ShouldBeInRange(2_900, 3_100);
        half.Rare.ShouldBeInRange(520, 680);
        half.Never.ShouldBe(0);
        half.Next.ShouldBe(plain.Next, "the bonus changes no draw: the random stream is where it would have been");
        var doubled = Run(100);   // 0.5 -> 1, 0.1 -> 0.2
        doubled.Half.ShouldBe(4_000);
        doubled.Rare.ShouldBeInRange(700, 900);
        doubled.Next.ShouldBe(plain.Next);
    }

    [Fact]
    public void Combat_rolls_a_kills_drops_with_the_instances_drop_rate_bonus()
    {
        static int Drops(int dropBonus)
        {
            var monster = TestCombat.Monster("monster.dummy", maxHp: 1, drops: ["drop.half"]);
            var rig = new CombatRig(TestCombat.Open(12, 12), [monster], drops: [TestCombat.Drops("drop.half", new DropEntryDef { ItemId = "item.gel_glob", Chance = 0.5 })], seed: 7);
            if (dropBonus > 0)
                rig.Instance.BonusState.Set([LiveEventRulesTests.Event("event.loot", "schedule.x", (BonusKinds.DropRate, dropBonus))], 100);
            var player = rig.AddPlayer(new GridCell(5, 5));
            for (var i = 0; i < 20; i++)
            {
                var target = rig.AddMonster(monster, new GridCell(6, 5));
                rig.Instance.Tick();
                rig.World.TryEnqueue(new AttackTarget(player, target)).ShouldBe(EnqueueResult.Accepted);
                for (var t = 0; t < 60 && !rig.Events.Any(e => e.Event is MonsterKilled k && k.Monster == target); t++) rig.Instance.Tick();
                rig.Events.ShouldContain(e => e.Event is MonsterKilled && ((MonsterKilled)e.Event).Monster == target);
            }
            return rig.Events.Count(e => e.Event is ItemDropped);
        }

        Drops(0).ShouldBeInRange(4, 16);    // a half chance over 20 kills
        Drops(100).ShouldBe(20);            // doubled to certain
    }

    // ---- quest rewards: EXP, job EXP and currency ---------------------------------------------------------------------------------------------------

    private static void FirstHunt(QuestRig rig, EntityId player)
    {
        rig.Talk(player, "npc.guide");
        rig.Choose(player, "help with");
        rig.Choose(player, "grab a mop");
        rig.TickUntil(() => rig.Of<QuestStarted>().Any(), 10, "the start");
        rig.Close(player);
        rig.Send(new MoveTo(player, QuestRig.Field));
        rig.TickUntil(() => rig.Get(player).Cell.Equals(QuestRig.Field), 100, "the walk out");
        rig.Boost(player);
        for (var i = 0; i < 5; i++) rig.Kill(player, "monster.gel_slime");
        rig.PickUp(player, "item.gel_glob", 3);
        rig.Send(new MoveTo(player, QuestRig.Start));
        rig.TickUntil(() => rig.Get(player).Cell.Equals(QuestRig.Start), 100, "the walk back");
        rig.Talk(player, "npc.guide");
        rig.TickUntil(() => rig.Of<QuestRewarded>().Any(), 20, "the rewards");
        rig.Ticks(2);
    }

    [Fact]
    public void A_quest_turned_in_at_night_pays_twenty_percent_more_exp_job_exp_and_currency()
    {
        var rig = new LiveEventRig(Night);
        var player = rig.Play.Join();
        var draughts = rig.Play.Count(player, "item.healing_draught");

        FirstHunt(rig.Play, player);

        rig.Play.Bag(player).Currency.ShouldBe(180);   // 150
        rig.Play.Of<InventoryChanged>().Single(e => e.Player == player && e.Cause == InventoryChanges.Quest).Currency.ShouldBe(180);
        var rewarded = rig.Play.Of<QuestRewarded>().ShouldHaveSingleItem();
        (rewarded.BaseExp, rewarded.JobExp).ShouldBe((48, 30));   // 40 and 25
        rig.Play.Count(player, "item.healing_draught").ShouldBe(draughts + 5, "items are not a bonus kind");
    }

    [Fact]
    public void A_quest_turned_in_by_day_pays_what_it_says()
    {
        var rig = new LiveEventRig(Day);
        var player = rig.Play.Join();

        FirstHunt(rig.Play, player);

        rig.Play.Bag(player).Currency.ShouldBe(150);
        var rewarded = rig.Play.Of<QuestRewarded>().ShouldHaveSingleItem();
        (rewarded.BaseExp, rewarded.JobExp).ShouldBe((40, 25));
    }

    // ---- the side-hustle surge: bounties, the meal, the IOU ------------------------------------------------------------------------------------------

    private static string[] Choices(DialogueShown shown) => shown.Choices.Select(c => c.Text).ToArray();

    private static string[] LastChoices(QuestRig game, EntityId player) => Choices(game.Of<DialogueShown>().Last(e => e.Player == player));

    private static void TakeMopShiftAndMop(QuestRig game, EntityId player)
    {
        game.Talk(player, "npc.merchant");
        game.Choose(player, "Petsa de Peligro");
        game.Choose(player, "Mop Shift");
        game.TickUntil(() => game.Of<QuestStarted>().Any(q => q.QuestId == "quest.raket_mop_shift"), 10, "the bounty");
        game.Close(player);
        game.Send(new MoveTo(player, QuestRig.Field));
        game.TickUntil(() => game.Get(player).Cell.Equals(QuestRig.Field), 100, "the walk out");
        game.Boost(player);
        for (var i = 0; i < 8; i++) game.Kill(player, "monster.gel_slime");
        game.Ticks(2);
    }

    [Fact]
    public void On_a_danger_day_the_clerk_offers_a_raket_bounty_that_pays_a_sweldo_iou_again_and_again()
    {
        var rig = new LiveEventRig(DangerDay);
        var game = rig.Play;
        var player = game.Join();
        rig.Active().ShouldBe([LiveEventRig.Surge]);

        Choices(game.Talk(player, "npc.merchant")).ShouldContain(t => t.Contains("Petsa de Peligro"));
        game.Choose(player, "Petsa de Peligro");
        LastChoices(game, player).ShouldContain(t => t.StartsWith("Mop Shift"));
        LastChoices(game, player).ShouldNotContain(t => t.StartsWith("Pigeon Patrol"), "a new hire is below its level");
        game.Close(player);

        TakeMopShiftAndMop(game, player);
        game.Of<QuestMarkersChanged>().ShouldAllBe(m => !m.Offer.Contains("npc.merchant"));
        game.Of<QuestMarkersChanged>().Last(e => e.Player == player).TurnIn.ShouldBe(["npc.merchant"]);
        game.Count(player, "item.sweldo_iou").ShouldBe(0);

        game.Talk(player, "npc.merchant", 150);
        game.TickUntil(() => game.Of<QuestCompleted>().Any(q => q.QuestId == "quest.raket_mop_shift"), 20, "the turn-in");
        game.Ticks(2);

        game.Count(player, "item.sweldo_iou").ShouldBe(1);
        game.Bag(player).Currency.ShouldBe(0, "a bounty pays an IOU, not pesos");
        var rewarded = game.Of<QuestRewarded>().Single(r => r.QuestId == "quest.raket_mop_shift");
        (rewarded.BaseExp, rewarded.JobExp).ShouldBe((30, 20));   // by day: no night differential on top

        // Repeatable: it is offered again at once.
        game.Close(player);
        game.Talk(player, "npc.merchant");
        game.Choose(player, "Petsa de Peligro");
        game.Choose(player, "Mop Shift");
        game.TickUntil(() => game.Of<QuestStarted>().Count(q => q.QuestId == "quest.raket_mop_shift") == 2, 10, "the bounty again");
    }

    [Fact]
    public void A_bounty_taken_on_a_danger_day_is_turned_in_after_them_but_not_offered_any_more()
    {
        var rig = new LiveEventRig(DangerDay);
        var game = rig.Play;
        var player = game.Join();
        TakeMopShiftAndMop(game, player);

        rig.At(Payday);   // the danger days are over
        game.Talk(player, "npc.merchant", 150);
        game.TickUntil(() => game.Of<QuestCompleted>().Any(), 20, "the turn-in");
        game.Ticks(2);

        game.Count(player, "item.sweldo_iou").ShouldBe(1);
        LastChoices(game, player).ShouldNotContain(t => t.Contains("Petsa de Peligro"));
    }

    [Fact]
    public void An_open_dialogue_loses_its_danger_day_choices_the_moment_the_danger_days_end()
    {
        var rig = new LiveEventRig(Cal.Mnl(2026, 11, 14, 23, 59, 59));
        var game = rig.Play;
        var player = game.Join();
        Choices(game.Talk(player, "npc.merchant")).ShouldContain(t => t.Contains("Petsa de Peligro"));

        rig.At(Cal.Mnl(2026, 11, 15));   // the first node, still open: its choice goes

        var after = LastChoices(game, player);
        after.ShouldNotContain(t => t.Contains("Petsa de Peligro"));
        after.ShouldContain(t => t.Contains("wares"));

        // And inside the danger days' own node: the meal and the bounties go, each choice being checked on its own.
        var late = new LiveEventRig(Cal.Mnl(2026, 11, 14, 23, 59, 59));
        var other = late.Play.Join();
        late.Play.Talk(other, "npc.merchant");
        late.Play.Choose(other, "Petsa de Peligro");
        LastChoices(late.Play, other).ShouldContain(t => t.Contains("Tipid Meal"));
        LastChoices(late.Play, other).ShouldContain(t => t.StartsWith("Mop Shift"));
        late.At(Cal.Mnl(2026, 11, 15));
        LastChoices(late.Play, other).ShouldBe(["Maybe later."]);
    }

    [Fact]
    public void The_tipid_meal_costs_one_on_a_danger_day_and_feeds_for_five_minutes()
    {
        var rig = new LiveEventRig(DangerDay);
        var game = rig.Play;
        var player = game.Join();
        game.Bag(player).Currency = 5;

        game.Talk(player, "npc.merchant");
        game.Choose(player, "Petsa de Peligro");
        game.Choose(player, "Tipid Meal");
        game.TickUntil(() => game.Of<ShopOpened>().Any(e => e.Player == player), 10, "the tray");
        var shop = game.Of<ShopOpened>().Last(e => e.Player == player);
        shop.ShopId.ShouldBe("shop.street_food");
        shop.Stock.Select(s => (s.Item, s.Price)).ShouldBe([("item.tipid_meal", 1L)]);
        game.Send(new ShopBuy(player, "item.tipid_meal", 3));
        game.Ticks(2);

        game.Count(player, "item.tipid_meal").ShouldBe(3);
        game.Bag(player).Currency.ShouldBe(2);

        var meal = game.Bag(player).Entries.First(e => e.ItemId == "item.tipid_meal");
        game.Send(new UseItem(player, meal.Id));
        game.TickUntil(() => game.Of<StatusApplied>().Any(s => s.Target == player && s.StatusId == "status.busog"), 10, "the meal's status");
        game.Count(player, "item.tipid_meal").ShouldBe(2);
        var applied = game.Of<StatusApplied>().Last(s => s.Target == player && s.StatusId == "status.busog");
        (applied.EndsAtMs - game.Instance.TickNumber * TickRate.IntervalMs).ShouldBeInRange(299_000, 300_000);
    }

    [Fact]
    public void On_any_other_day_the_clerk_offers_no_raket_and_no_meal_and_the_usual_shop_does_not_sell_it()
    {
        var rig = new LiveEventRig(Day);
        var game = rig.Play;
        var player = game.Join();
        game.Bag(player).Currency = 5;

        var shown = Choices(game.Talk(player, "npc.merchant"));
        shown.ShouldNotContain(t => t.Contains("Petsa de Peligro"));
        shown.ShouldNotContain(t => t.Contains("Tipid"));
        game.Choose(player, "wares");
        game.TickUntil(() => game.Of<ShopOpened>().Any(e => e.Player == player), 10, "the shop");
        game.Of<ShopOpened>().Last(e => e.Player == player).Stock.ShouldNotContain(s => s.Item == "item.tipid_meal");
        game.Send(new ShopBuy(player, "item.tipid_meal", 1));   // a client that asks anyway
        game.Ticks(2);

        game.Count(player, "item.tipid_meal").ShouldBe(0);
        game.Bag(player).Currency.ShouldBe(5);
        game.Of<ItemRefused>().ShouldContain(r => r.Player == player && r.ItemId == "item.tipid_meal");
    }

    private const string Office = "map.office_floor";
    private static readonly GridCell ByPayables = new(7, 27);

    [Fact]
    public void On_payday_the_payables_lead_changes_sweldo_ious_for_envelopes_one_or_five_at_a_time()
    {
        var rig = new LiveEventRig(Payday);
        var game = rig.Play;
        var player = game.Join(ByPayables, Office);
        game.Put(player, "item.sweldo_iou", 6);

        var shown = Choices(game.Talk(player, "npc.payables_lead"));
        shown.ShouldContain("Redeem a Sweldo IOU.");
        shown.ShouldContain("Redeem five Sweldo IOUs.");
        shown.ShouldNotContain(t => t.StartsWith("About my Sweldo"));
        game.Choose(player, "five");
        game.Ticks(3);
        (game.Count(player, "item.sweldo_iou"), game.Count(player, "item.sweldo_envelope")).ShouldBe((1, 5));

        game.Close(player);
        shown = Choices(game.Talk(player, "npc.payables_lead"));
        shown.ShouldContain("Redeem a Sweldo IOU.");
        shown.ShouldNotContain("Redeem five Sweldo IOUs.", "one IOU left");
        game.Choose(player, "Redeem a Sweldo IOU");
        game.Ticks(3);
        (game.Count(player, "item.sweldo_iou"), game.Count(player, "item.sweldo_envelope")).ShouldBe((0, 6));

        game.Close(player);
        Choices(game.Talk(player, "npc.payables_lead")).ShouldNotContain(t => t.Contains("Sweldo"), "nothing left to redeem or to ask about");
        TestGrids.SampleContent.Items.Get("item.sweldo_envelope").SellPrice.ShouldBe(80);   // what a store pays for each
    }

    [Fact]
    public void On_any_other_day_the_ious_are_not_redeemed_and_she_says_when()
    {
        var rig = new LiveEventRig(DangerDay);
        var game = rig.Play;
        var player = game.Join(ByPayables, Office);
        game.Put(player, "item.sweldo_iou", 6);

        var shown = Choices(game.Talk(player, "npc.payables_lead"));
        shown.ShouldNotContain(t => t.StartsWith("Redeem"));
        shown.ShouldContain("About my Sweldo IOUs...");
        game.Choose(player, "About my Sweldo");
        game.Of<DialogueShown>().Last(e => e.Player == player).Text.ShouldContain("15th and the 30th");
        (game.Count(player, "item.sweldo_iou"), game.Count(player, "item.sweldo_envelope")).ShouldBe((6, 0));

        // The day comes while the player stands there: the choices follow the calendar.
        game.Close(player);
        game.Talk(player, "npc.payables_lead");
        rig.At(Payday);
        LastChoices(game, player).ShouldContain("Redeem a Sweldo IOU.");
    }

    // ---- the announcement: once for the whole world ------------------------------------------------------------------------------------------------

    [Fact]
    public void A_start_and_an_end_are_announced_once_however_many_instances_raise_them()
    {
        var rig = new LiveEventRig(Evening);
        var said = new List<AnnouncementMessage>();
        _ = new LiveEventAnnouncer(rig.Play.World, m => { said.Add(m); return 1; });
        rig.Play.Ticks(2);
        var night = Sample(LiveEventRig.Night);

        rig.At(Evening + 1_000);
        said.ShouldBe([new AnnouncementMessage(AnnouncementKinds.Event, night.StartAnnouncement, null)]);

        rig.At(Morning);
        said.ShouldBe([new AnnouncementMessage(AnnouncementKinds.Event, night.StartAnnouncement, null), new AnnouncementMessage(AnnouncementKinds.Event, night.EndAnnouncement, null)]);

        rig.At(Morning + 16 * Cal.Hour);   // the next night
        said.Count.ShouldBe(3);
        said[^1].Text!.Length.ShouldBeLessThanOrEqualTo(AnnouncementKinds.MaxTextLength);
    }

    [Fact]
    public void An_event_that_was_on_at_boot_is_still_announced_when_it_ends_and_one_without_words_says_nothing()
    {
        var rig = new LiveEventRig(Night);
        var said = new List<AnnouncementMessage>();
        _ = new LiveEventAnnouncer(rig.Play.World, m => { said.Add(m); return 1; });
        rig.Play.Ticks(3);
        said.ShouldBeEmpty();

        rig.At(Morning);
        said.Select(m => m.Text).ShouldBe([Sample(LiveEventRig.Night).EndAnnouncement]);

        var silent = new SmallRig(100, LiveEventRulesTests.Event("event.night", "schedule.night", (BonusKinds.Exp, 30)));
        var quiet = new List<AnnouncementMessage>();
        _ = new LiveEventAnnouncer(silent.World, m => { quiet.Add(m); return 1; });
        silent.At(Cal.Mnl(2026, 11, 8, 21));
        silent.At(Cal.Mnl(2026, 11, 8, 23));
        silent.Events.OfType<LiveEventStarted>().ShouldHaveSingleItem();
        quiet.ShouldBeEmpty();
    }

    // ---- what a client is told ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_list_for_a_client_has_names_words_and_end_times_and_no_number()
    {
        var rig = new LiveEventRig(DangerNight);
        rig.Play.Ticks(3);
        var instance = rig.Play.Instance;

        var message = instance.BonusState.ToMessage(instance.Calendar);

        var night = Sample(LiveEventRig.Night);
        var surge = Sample(LiveEventRig.Surge);
        message.Events.ShouldBe(
        [
            new ActiveEventRecord(night.Id, night.Name, night.Description, Cal.Mnl(2026, 11, 13, 6)),      // the night ends at six
            new ActiveEventRecord(surge.Id, surge.Name, surge.Description, Cal.Mnl(2026, 11, 15)),         // the danger days at the 15th's midnight
        ]);
        message.Now.ShouldBe(DangerNight, "the calendar's own time, so the client needs no clock of its own to say how long is left");
        var json = System.Text.Encoding.UTF8.GetString(Game.Server.Net.ProtocolJson.ToBytes(message));
        json.ShouldNotContain("percent");
        json.ShouldNotContain("bonus");
        json.ShouldNotContain("schedule");

        rig.At(Payday);
        instance.BonusState.ToMessage(instance.Calendar).Events.ShouldBeEmpty();
        var none = new QuestRig().Instance;   // no calendar: nothing on, and no time to count from
        (none.BonusState.ToMessage(none.Calendar).Events.Count, none.BonusState.ToMessage(none.Calendar).Now).ShouldBe((0, 0L));
    }
}
