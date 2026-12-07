using Game.Server.Calendar;
using Game.Server.Events;
using Game.Server.Hosting;
using Game.Server.World;
using Game.Server.World.Calendar;
using Game.Server.World.Dialogue;
using Game.Shared.Calendar;
using Game.Shared.Definitions;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Accounts;
using Game.Tests.Reload;
using Game.Tests.Server;
using Game.Tests.World;

namespace Game.Tests.Calendar;

/// <summary>
/// Two small maps running the calendar system, movement and the dialogue system under a wall clock the test sets (T-1014). The calendar is Manila's with a noon
/// reset and three schedules: <c>schedule.december</c>, <c>schedule.night</c> (22:00 to 06:00) and <c>schedule.payday</c> (the 15th and the 30th). One NPC's
/// dialogue has a choice for the night, one for the day and one for always. The test moves the clock, lets the service look at it and ticks the instances by hand.
/// </summary>
public sealed class CalendarRig
{
    public const string MapA = TestCombat.MapId;
    public const string MapB = "map.other";
    public const string Night = "schedule.night";
    public const string Payday = "schedule.payday";
    public const string December = "schedule.december";
    public const string GuardNpc = "npc.guard";
    public static readonly GridCell GuardCell = new(10, 5);

    public readonly FakeWallClock Wall = new();
    public readonly WorldTime Time = new();
    public readonly CalendarService Service;
    public readonly GameWorld World;
    public readonly ManualClock Clock = new();
    public readonly ListLog Log = new();
    public readonly List<(string Map, long Tick, IGameEvent Event)> Events = new();
    public readonly List<(long Tick, string System, bool NightActive, long GameDay)> Seen = new();
    public readonly GameCalendar Calendar;

    public CalendarRig(long startUtcMs, bool sample = true)
    {
        Calendar = GameCalendar.Create(Cal.Settings(), Cal.Manila, Schedules());
        Wall.UtcNowMilliseconds = startUtcMs;
        Service = new CalendarService(Wall, Time, 1_000, Log);
        if (sample) Service.Sample();
        var content = new DialogueContent([new NpcDef { Id = GuardNpc, Name = "Guard", DialogueId = "dialogue.guard" }], [Dialogue()], new DialogueBalanceDef { TalkRange = 2 });
        var savePoints = new InMemorySavePointStore();
        var pipeline = new SystemPipeline()
            .Add(() => new LambdaSystem("before", c => Look("before", c)))        // before the calendar system: sees the last tick's view
            .Add(() => new CalendarSystem(Calendar, Time))
            .Add(() => new MovementSystem(TestGrids.Roomy))
            .Add(() => new DialogueSystem(content, savePoints))
            .Add(() => new LambdaSystem("after", c => Look("after", c)));
        World = new GameWorld(
            [DialogueRig.Grid(MapA, 20, 12, [new GridNpc { NpcId = GuardNpc, Cell = GuardCell, Facing = Directions.S }], null), DialogueRig.Grid(MapB, 20, 12, [], null)],
            pipeline, 1, Clock, Log);
        foreach (var instance in World.Instances) instance.Events.SubscribeAll(e => Events.Add((instance.MapId, instance.TickNumber, e)));
    }

    public MapInstance A => World.GetInstance(MapA);

    public MapInstance B => World.GetInstance(MapB);

    public static ScheduleDef[] Schedules() =>
    [
        Cal.Schedule(Payday, Cal.Window(days: [15, 30])),
        Cal.Schedule(Night, Cal.Window("22:00", "06:00")),
        Cal.Schedule(December, Cal.Window(months: [12])),
    ];

    private static DialogueDef Dialogue() => new()
    {
        Id = "dialogue.guard", Name = "Guard", Start = "start",
        Nodes = new Dictionary<string, DialogueNodeDef>
        {
            ["start"] = new()
            {
                Text = "Halt.",
                Choices =
                [
                    new() { Text = "always", Next = "end" },
                    new() { Text = "night only", Next = "end", Conditions = [new ScheduleActiveCondition { ScheduleId = Night }] },
                    new() { Text = "day only", Next = "end", Conditions = [new ScheduleInactiveCondition { ScheduleId = Night }] },
                    new() { Text = "unknown schedule", Next = "end", Conditions = [new ScheduleActiveCondition { ScheduleId = "schedule.none" }] },
                ],
            },
            ["end"] = new() { Text = "Pass." },
        },
    };

    private void Look(string system, TickContext context)
    {
        if (context.Instance.MapId == MapA) Seen.Add((context.TickNumber, system, context.Calendar.IsActive(Night), context.Calendar.GameDay));
    }

    /// <summary>Sets the wall clock and lets the service look at it, as its timer would.</summary>
    public void At(long utcMs)
    {
        Wall.UtcNowMilliseconds = utcMs;
        Service.Sample();
    }

    public void Ticks(int n = 1)
    {
        for (var i = 0; i < n; i++)
            foreach (var instance in World.Instances) instance.Tick();
    }

    /// <summary>The calendar events of one map, as text, in the order they were delivered.</summary>
    public List<string> CalendarEvents(string map) => Events.Where(e => e.Map == map).Select(e => e.Event switch
    {
        ScheduleStarted s => "started " + s.ScheduleId,
        ScheduleEnded s => "ended " + s.ScheduleId,
        DailyReset d => "day " + d.GameDay,
        WeeklyReset w => "week " + w.GameWeek,
        _ => null,
    }).Where(t => t is not null).Select(t => t!).ToList();

    public EntityId Talking()
    {
        var player = World.Spawn(EntityKind.Player, MapA, new GridCell(9, 5), Directions.S, e => e.Stats = TestCombat.PlayerSheet());
        Ticks(2);
        var npc = A.Entities.First(e => e.Kind == EntityKind.Npc).Id;
        World.TryEnqueue(new TalkTo(player, npc)).ShouldBe(EnqueueResult.Accepted);
        Ticks(2);
        return player;
    }

    public string[] Choices(EntityId player) =>
        Events.Select(e => e.Event).OfType<DialogueShown>().Last(e => e.Player == player).Choices.Select(c => c.Text).ToArray();

    public int ShownCount => Events.Count(e => e.Event is DialogueShown);
}

public class CalendarServerTests
{
    private static readonly long Monday9 = Cal.Mnl(2026, 12, 7, 9);     // a Monday morning in December: only schedule.december is on
    private static readonly long Monday22 = Cal.Mnl(2026, 12, 7, 22);

    // ---- edges ----------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_schedule_that_starts_and_ends_raises_one_event_per_edge_on_every_instance()
    {
        var rig = new CalendarRig(Monday9);
        rig.Ticks(3);
        rig.CalendarEvents(CalendarRig.MapA).ShouldBeEmpty();

        rig.At(Monday22 - 1);
        rig.Ticks(2);
        rig.CalendarEvents(CalendarRig.MapA).ShouldBe(["day " + CalendarMath.DayNumber(2026, 12, 7), "week " + rig.Calendar.GameWeek(Monday22)]);   // noon passed
        rig.A.Calendar.IsActive(CalendarRig.Night).ShouldBeFalse();

        rig.At(Monday22);
        rig.Ticks(5);                       // many ticks, one edge
        rig.At(Monday22 + 3 * Cal.Hour);    // still night: no edge
        rig.Ticks(5);
        rig.A.Calendar.IsActive(CalendarRig.Night).ShouldBeTrue();

        rig.At(Cal.Mnl(2026, 12, 8, 6));
        rig.Ticks(5);

        foreach (var map in new[] { CalendarRig.MapA, CalendarRig.MapB })
            rig.CalendarEvents(map).Skip(2).ShouldBe(["started schedule.night", "ended schedule.night"], map);
        rig.A.Calendar.IsActive(CalendarRig.Night).ShouldBeFalse();
        rig.Log.Lines.ShouldBeEmpty();
    }

    [Fact]
    public void A_schedule_already_active_at_boot_raises_nothing_and_the_view_tells_the_truth()
    {
        var rig = new CalendarRig(Cal.Mnl(2026, 12, 15, 23));   // a December payday, at night: all three are on

        rig.A.Calendar.Known.ShouldBeFalse();                   // before its first tick an instance knows no time
        rig.A.Calendar.IsActive(CalendarRig.Night).ShouldBeFalse();
        rig.Ticks(3);

        rig.CalendarEvents(CalendarRig.MapA).ShouldBeEmpty();
        rig.CalendarEvents(CalendarRig.MapB).ShouldBeEmpty();
        foreach (var instance in rig.World.Instances)
        {
            var view = instance.Calendar;
            view.Known.ShouldBeTrue();
            (view.IsActive(CalendarRig.Night), view.IsActive(CalendarRig.Payday), view.IsActive(CalendarRig.December)).ShouldBe((true, true, true));
            view.IsActive("schedule.none").ShouldBeFalse();
            view.GameDay.ShouldBe(CalendarMath.DayNumber(2026, 12, 15));
            view.GameWeek.ShouldBe(rig.Calendar.GameWeek(Cal.Mnl(2026, 12, 15, 23)));
            view.UtcNowMs.ShouldBe(Cal.Mnl(2026, 12, 15, 23));
            view.Calendar.ShouldBeSameAs(rig.Calendar);
        }

        // The end is an edge like any other.
        rig.At(Cal.Mnl(2026, 12, 16, 0));
        rig.Ticks(2);
        rig.CalendarEvents(CalendarRig.MapA).ShouldBe(["ended schedule.payday"]);
    }

    [Fact]
    public void Edges_come_in_a_fixed_order_resets_then_ends_then_starts_each_by_schedule_id()
    {
        // From December 30 (a payday) at 21:00 to January 4 at 23:00: the day and the week moved on, December and payday ended, the night began.
        var rig = new CalendarRig(Cal.Mnl(2026, 12, 30, 21));
        rig.Ticks();

        rig.At(Cal.Mnl(2027, 1, 4, 23));   // a Monday night
        rig.Ticks();

        var expected = new[]
        {
            "day " + CalendarMath.DayNumber(2027, 1, 4), "week " + rig.Calendar.GameWeek(Cal.Mnl(2027, 1, 4, 23)),
            "ended schedule.december", "ended schedule.payday", "started schedule.night",
        };
        rig.CalendarEvents(CalendarRig.MapA).ShouldBe(expected);
        rig.CalendarEvents(CalendarRig.MapB).ShouldBe(expected);
    }

    // ---- resets ----------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_daily_reset_is_raised_once_when_noon_passes_and_the_weekly_one_with_mondays()
    {
        var sundayNoon = Cal.Mnl(2026, 12, 6, 12);
        var rig = new CalendarRig(sundayNoon - 1);
        rig.Ticks(2);
        var day = CalendarMath.DayNumber(2026, 12, 6);
        var week = rig.Calendar.GameWeek(sundayNoon);
        rig.A.Calendar.GameDay.ShouldBe(day - 1);

        rig.At(sundayNoon);
        rig.Ticks(3);
        rig.CalendarEvents(CalendarRig.MapA).ShouldBe(["day " + day]);      // Sunday's reset begins no week
        (rig.A.Calendar.GameDay, rig.A.Calendar.GameWeek).ShouldBe((day, week));

        rig.At(sundayNoon + Cal.Day - 1);
        rig.Ticks(3);
        rig.CalendarEvents(CalendarRig.MapA).Where(e => e.StartsWith("day", StringComparison.Ordinal) || e.StartsWith("week", StringComparison.Ordinal)).ShouldBe(["day " + day]);

        rig.At(sundayNoon + Cal.Day);
        rig.Ticks(3);
        foreach (var map in new[] { CalendarRig.MapA, CalendarRig.MapB })
            rig.CalendarEvents(map).Where(e => e.StartsWith("day", StringComparison.Ordinal) || e.StartsWith("week", StringComparison.Ordinal))
                .ShouldBe(["day " + day, "day " + (day + 1), "week " + (week + 1)], map);
        (rig.B.Calendar.GameDay, rig.B.Calendar.GameWeek).ShouldBe((day + 1, week + 1));
    }

    [Fact]
    public void Days_that_passed_unseen_raise_one_reset_with_the_newest_day()
    {
        var rig = new CalendarRig(Cal.Mnl(2026, 12, 1, 13));
        rig.Ticks();

        rig.At(Cal.Mnl(2026, 12, 20, 13));   // the process slept for nineteen days
        rig.Ticks(2);

        rig.CalendarEvents(CalendarRig.MapA).ShouldBe(["day " + CalendarMath.DayNumber(2026, 12, 20), "week " + rig.Calendar.GameWeek(Cal.Mnl(2026, 12, 20, 13))]);
    }

    // ---- the clock -------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_clock_set_back_changes_nothing_until_time_has_caught_up()
    {
        var rig = new CalendarRig(Monday22 + Cal.Hour);
        rig.Ticks();

        rig.At(Monday9);                    // somebody set the clock back to the morning
        rig.Ticks(3);

        rig.Service.Sample().ShouldBe(Monday22 + Cal.Hour);
        rig.CalendarEvents(CalendarRig.MapA).ShouldBeEmpty();
        rig.A.Calendar.IsActive(CalendarRig.Night).ShouldBeTrue();
        rig.A.Calendar.GameDay.ShouldBe(CalendarMath.DayNumber(2026, 12, 7));
        rig.A.Calendar.UtcNowMs.ShouldBe(Monday22 + Cal.Hour);

        rig.At(Cal.Mnl(2026, 12, 8, 6));    // and time went on
        rig.Ticks();
        rig.CalendarEvents(CalendarRig.MapA).ShouldBe(["ended schedule.night"]);
    }

    [Fact]
    public void Without_a_wall_time_the_calendar_is_unknown_and_the_first_one_raises_nothing()
    {
        var rig = new CalendarRig(Monday22, sample: false);
        rig.Ticks(3);

        rig.A.Calendar.Known.ShouldBeFalse();
        (rig.A.Calendar.IsActive(CalendarRig.Night), rig.A.Calendar.GameDay, rig.A.Calendar.GameWeek).ShouldBe((false, 0L, 0L));
        rig.Time.TryGet(out _).ShouldBeFalse();

        rig.Service.Sample();
        rig.Ticks();

        rig.CalendarEvents(CalendarRig.MapA).ShouldBeEmpty();
        rig.A.Calendar.IsActive(CalendarRig.Night).ShouldBeTrue();
    }

    [Fact]
    public void A_pipeline_without_the_calendar_system_has_an_unknown_calendar()
    {
        var world = new GameWorld([Grids.Room("map.a")], new SystemPipeline().Add(() => new LambdaSystem("noop", _ => { })), 1, new ManualClock(), new ListLog());
        world.Instances[0].Tick();

        world.Instances[0].Calendar.Known.ShouldBeFalse();
        world.Instances[0].Calendar.IsActive(CalendarRig.Night).ShouldBeFalse();
        world.Instances[0].Calendar.Calendar.ShouldBeSameAs(GameCalendar.Empty);
    }

    // ---- where in the tick ------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_view_changes_at_the_start_of_one_tick_for_every_system_and_the_edge_is_delivered_in_that_tick()
    {
        var rig = new CalendarRig(Monday22 - 1);
        rig.Ticks(2);                          // ticks 0 and 1
        rig.At(Monday22);                      // between tick 1 and tick 2

        rig.Ticks(2);                          // ticks 2 and 3

        // A system before the calendar system still sees the old view in tick 2; every system after it sees the new one, in the same tick.
        rig.Seen.Where(s => s.Tick is 1 or 2 or 3).Select(s => (s.Tick, s.System, s.NightActive)).ShouldBe(
        [
            (1, "before", false), (1, "after", false),
            (2, "before", false), (2, "after", true),
            (3, "before", true), (3, "after", true),
        ]);
        // The event was published by the first system of tick 2 and dispatched in that tick's phase 4 (the bus's listeners hear it before the tick number moves on).
        rig.Events.Where(e => e.Map == CalendarRig.MapA && e.Event is ScheduleStarted).Select(e => e.Tick).ShouldBe([2L]);
        rig.Events.Where(e => e.Map == CalendarRig.MapB && e.Event is ScheduleStarted).Select(e => e.Tick).ShouldBe([2L]);
    }

    [Fact]
    public void A_wall_time_read_in_the_middle_of_a_tick_waits_for_the_next_one()
    {
        var rig = new CalendarRig(Monday22 - 1);
        var looked = false;
        using var subscription = rig.A.Events.Subscribe<EntityEnteredMap>(_ =>
        {
            rig.At(Monday22);   // the service's timer fires while the instance is in its tick
            looked = true;
        });
        rig.World.Spawn(EntityKind.Player, CalendarRig.MapA, new GridCell(2, 2), Directions.S);

        rig.A.Tick();

        looked.ShouldBeTrue();
        rig.A.Calendar.IsActive(CalendarRig.Night).ShouldBeFalse();   // this tick's view stood
        rig.A.Tick();
        rig.A.Calendar.IsActive(CalendarRig.Night).ShouldBeTrue();
    }

    [Fact]
    public void A_tick_with_no_new_wall_time_does_no_calendar_work()
    {
        var time = new WorldTime();
        time.Advance(Monday22);
        TickContext? context = null;
        var calendar = GameCalendar.Create(Cal.Settings(), Cal.Manila, CalendarRig.Schedules());
        var pipeline = new SystemPipeline().Add(() => new CalendarSystem(calendar, time)).Add(() => new LambdaSystem("holder", c => context = c));
        var world = new GameWorld([Grids.Room("map.c")], pipeline, 1, new ManualClock(), new ListLog());
        var instance = world.Instances[0];
        instance.Tick();
        var system = instance.Systems.OfType<CalendarSystem>().Single();

        // The system alone, against the instance's own context, with the wall time where it was.
        var bytes = AllocationProbe.MinAllocatedBytes(() =>
        {
            for (var i = 0; i < 100; i++) system.Tick(context!);
        });

        bytes.ShouldBe(0);
        instance.Events.PendingCount.ShouldBe(0);
        (system.Name, system.IntentTypes.Count).ShouldBe(("calendar", 0));
    }

    // ---- the dialogue condition ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_choice_gated_by_a_schedule_appears_when_it_starts_and_disappears_when_it_ends()
    {
        var rig = new CalendarRig(Monday9);
        var player = rig.Talking();
        rig.Choices(player).ShouldBe(["always", "day only"]);
        var shown = rig.ShownCount;

        rig.Ticks(20);                         // nothing changes: the node is not sent again
        rig.ShownCount.ShouldBe(shown);

        rig.At(Monday22);                      // the night begins while the node is open
        rig.Ticks(2);
        rig.Choices(player).ShouldBe(["always", "night only"]);
        rig.ShownCount.ShouldBe(shown + 1);

        rig.At(Cal.Mnl(2026, 12, 8, 6));       // and ends
        rig.Ticks(2);
        rig.Choices(player).ShouldBe(["always", "day only"]);
        rig.ShownCount.ShouldBe(shown + 2);
    }

    [Fact]
    public void A_choice_whose_schedule_is_off_cannot_be_picked_and_one_whose_schedule_is_on_can()
    {
        var rig = new CalendarRig(Monday9);
        var player = rig.Talking();

        rig.World.TryEnqueue(new DialogueChoose(player, 1)).ShouldBe(EnqueueResult.Accepted);   // "night only", by day
        rig.Ticks(2);
        rig.Events.Select(e => e.Event).OfType<DialogueRefused>().ShouldHaveSingleItem().Reason.ShouldBe(DialogueReasons.InvalidChoice);

        rig.At(Monday22);
        rig.Ticks();
        rig.World.TryEnqueue(new DialogueChoose(player, 1)).ShouldBe(EnqueueResult.Accepted);   // now it is night
        rig.Ticks(2);
        rig.Events.Select(e => e.Event).OfType<DialogueRefused>().Count().ShouldBe(1);
        rig.Events.Select(e => e.Event).OfType<DialogueShown>().Last().NodeKey.ShouldBe("end");
    }

    [Fact]
    public void A_talk_that_begins_at_night_shows_the_night_choice_at_once()
    {
        var rig = new CalendarRig(Monday22);

        var player = rig.Talking();

        rig.Choices(player).ShouldBe(["always", "night only"]);
    }

    // ---- the service and the clock --------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_service_reads_the_clock_on_its_own_once_started()
    {
        var wall = new FakeWallClock { UtcNowMilliseconds = Monday9 };
        var time = new WorldTime();
        await using var service = new CalendarService(wall, time, CalendarRules.MinCheckIntervalMs);

        service.Start();
        time.TryGet(out var first).ShouldBeTrue();   // read at start, before any timer
        first.ShouldBe(Monday9);
        wall.UtcNowMilliseconds = Monday22;
        for (var i = 0; i < 100 && !(time.TryGet(out var now) && now == Monday22); i++) await Task.Delay(50);

        time.TryGet(out var seen).ShouldBeTrue();
        seen.ShouldBe(Monday22);
        Should.Throw<InvalidOperationException>(service.Start);
    }

    [Fact]
    public void The_check_interval_must_be_within_its_bounds()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new CalendarService(new FakeWallClock(), new WorldTime(), CalendarRules.MinCheckIntervalMs - 1));
        Should.Throw<ArgumentOutOfRangeException>(() => new CalendarService(new FakeWallClock(), new WorldTime(), CalendarRules.MaxCheckIntervalMs + 1));
    }

    [Fact]
    public void The_world_time_only_goes_forward()
    {
        var time = new WorldTime();
        time.TryGet(out _).ShouldBeFalse();

        time.Advance(100).ShouldBe(100);
        time.Advance(50).ShouldBe(100);
        time.Advance(0).ShouldBe(100);
        time.Advance(101).ShouldBe(101);

        time.TryGet(out var now).ShouldBeTrue();
        now.ShouldBe(101);
        new WorldTime().Advance(0).ShouldBe(0);   // the epoch itself is a time
    }

    [Fact]
    public void The_system_wall_clock_is_the_time_providers_and_may_be_set_for_local_play()
    {
        var fake = new FakeTime { Now = new DateTimeOffset(2026, 12, 7, 1, 0, 0, TimeSpan.Zero) };

        new SystemWallClock(fake).UtcNowMilliseconds.ShouldBe(Cal.Utc(2026, 12, 7, 1));
        var set = SystemWallClock.StartingAt(fake, new DateTimeOffset(2026, 12, 15, 13, 59, 0, TimeSpan.Zero));
        set.UtcNowMilliseconds.ShouldBe(Cal.Utc(2026, 12, 15, 13, 59));
        fake.Now += TimeSpan.FromMinutes(2);          // it runs on from there
        set.UtcNowMilliseconds.ShouldBe(Cal.Utc(2026, 12, 15, 14, 1));
    }

    [Fact]
    public void Setting_the_calendar_clock_is_an_option_for_development_only()
    {
        var options = ServerOptions.Parse(["--calendar-now", "2026-12-15T13:59:00Z"], out var error);

        error.ShouldBeNull();
        options!.CalendarNow.ShouldBe(new DateTimeOffset(2026, 12, 15, 13, 59, 0, TimeSpan.Zero));
        options.CalendarClockProblems(development: true).ShouldBeEmpty();
        options.CalendarClockProblems(development: false).ShouldHaveSingleItem().ShouldContain("development servers only");
        ServerOptions.Parse(["--calendar-now", "2026-12-15T21:59:00+08:00"], out _)!.CalendarNow!.Value.ToUnixTimeMilliseconds().ShouldBe(Cal.Mnl(2026, 12, 15, 21, 59));

        var none = ServerOptions.Parse([], out _)!;
        none.CalendarNow.ShouldBeNull();
        none.CalendarClockProblems(development: false).ShouldBeEmpty();
        ServerOptions.Parse(["--calendar-now", "tonight"], out error).ShouldBeNull();
        error!.ShouldContain("--calendar-now takes an instant");
        ServerOptions.Parse(["--calendar-now"], out _).ShouldBeNull();
    }
}

/// <summary>The real pipeline on the sample content, and a hot reload of schedules (T-1014).</summary>
public sealed class CalendarOnSampleContentTests : IDisposable
{
    private readonly ReloadRig _rig = new();

    public void Dispose() => _rig.Dispose();

    [Fact]
    public void The_servers_pipeline_runs_the_calendar_first_and_every_instance_hears_the_night_shift_begin()
    {
        _rig.Instance.Systems[0].ShouldBeOfType<CalendarSystem>();
        _rig.Time.Advance(Cal.Mnl(2026, 12, 7, 21, 59, 59));
        _rig.Ticks(2);
        _rig.Instance.Calendar.IsActive("schedule.december").ShouldBeTrue();
        _rig.Instance.Calendar.IsActive("schedule.night_shift").ShouldBeFalse();
        _rig.Instance.Calendar.GameDay.ShouldBe(CalendarMath.DayNumber(2026, 12, 7));

        _rig.Time.Advance(Cal.Mnl(2026, 12, 7, 22));
        _rig.Ticks(2);

        _rig.Events.Select(e => e.Event).OfType<ScheduleStarted>().Select(e => e.ScheduleId).ShouldBe(Enumerable.Repeat("schedule.night_shift", _rig.World.Instances.Count));
        _rig.Events.Select(e => e.Event).OfType<ScheduleEnded>().ShouldBeEmpty();
        foreach (var instance in _rig.World.Instances) instance.Calendar.IsActive("schedule.night_shift").ShouldBeTrue();
    }

    [Fact]
    public void A_reloaded_schedule_changes_state_once_and_a_removed_one_ends()
    {
        _rig.Time.Advance(Cal.Mnl(2026, 12, 7, 15));   // a December afternoon
        _rig.Ticks(2);
        _rig.Instance.Calendar.IsActive("schedule.night_shift").ShouldBeFalse();
        var instances = _rig.World.Instances.Count;

        // The night shift now begins at 14:00, and December is gone.
        _rig.Edit("schedules/night_shift.yaml", t => t.Replace("from: \"22:00\"", "from: \"14:00\"", StringComparison.Ordinal));
        _rig.Delete("schedules/december.yaml");
        // T-1018: what keeps that schedule goes with it, or the reload would be refused for the missing reference: the horde's event, and the monster's own schedule.
        _rig.Delete("events/pamasko_rush.yaml");
        _rig.Edit("monsters/christmas_inaanak.yaml", t => t.Replace("schedule_id: schedule.december\n", "", StringComparison.Ordinal));
        _rig.Write("schedules/afternoon.yaml", "id: schedule.afternoon\nwindows:\n  - time: { from: \"13:00\", to: \"18:00\" }\n");
        _rig.Reloader.TryReload().ShouldBe(ReloadOutcome.Swapped);
        _rig.Ticks(3);

        _rig.Events.Select(e => e.Event).OfType<ScheduleEnded>().Select(e => e.ScheduleId).ShouldBe(Enumerable.Repeat("schedule.december", instances));
        _rig.Events.Select(e => e.Event).OfType<ScheduleStarted>().Select(e => e.ScheduleId).Distinct().Order(StringComparer.Ordinal)
            .ShouldBe(["schedule.afternoon", "schedule.night_shift"]);
        _rig.Events.Select(e => e.Event).OfType<ScheduleStarted>().Count().ShouldBe(2 * instances);
        _rig.Events.Select(e => e.Event).OfType<DailyReset>().ShouldBeEmpty();
        _rig.Instance.Calendar.IsActive("schedule.night_shift").ShouldBeTrue();
        _rig.Instance.Calendar.IsActive("schedule.december").ShouldBeFalse();
        _rig.Log.Lines.ShouldContain(l => l.Contains("[reload] schedules:", StringComparison.Ordinal));
    }

    [Fact]
    public void The_calendar_settings_need_a_restart()
    {
        _rig.Edit("balance.yaml", t => t.Replace("daily_reset: \"12:00\"", "daily_reset: \"06:00\"", StringComparison.Ordinal));

        _rig.Reloader.TryReload().ShouldBe(ReloadOutcome.NeedsRestart);

        _rig.Log.Lines.ShouldContain(l => l.Contains("balance.yaml calendar cannot hot-reload", StringComparison.Ordinal));
    }

    [Fact]
    public void A_schedule_a_dialogue_still_names_cannot_be_reloaded_away()
    {
        _rig.Edit("dialogue/guide_intro.yaml", t => t.Replace("\r\n", "\n", StringComparison.Ordinal).Replace(
            "          - type: quest_state\n            quest_id: quest.first_hunt\n            state: available",
            "          - type: quest_state\n            quest_id: quest.first_hunt\n            state: available\n          - type: schedule_active\n            schedule_id: schedule.december",
            StringComparison.Ordinal));
        _rig.Reloader.TryReload().ShouldBe(ReloadOutcome.Swapped);
        _rig.Ticks();

        _rig.Delete("schedules/december.yaml");
        // T-1018: what keeps that schedule goes with it, or the reload would be refused for the missing reference: the horde's event, and the monster's own schedule.
        _rig.Delete("events/pamasko_rush.yaml");
        _rig.Edit("monsters/christmas_inaanak.yaml", t => t.Replace("schedule_id: schedule.december\n", "", StringComparison.Ordinal));

        _rig.Reloader.TryReload().ShouldBe(ReloadOutcome.Invalid);
    }
}
