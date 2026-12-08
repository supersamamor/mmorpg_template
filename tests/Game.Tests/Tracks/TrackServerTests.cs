using Game.Server.Calendar;
using Game.Server.Net;
using Game.Server.Persistence;
using Game.Server.World;
using Game.Server.World.Calendar;
using Game.Server.World.Combat;
using Game.Server.World.Dialogue;
using Game.Server.World.Inventory;
using Game.Server.World.Quests;
using Game.Server.World.Saving;
using Game.Server.World.Tracks;
using Game.Shared.Items;
using Game.Shared.Progression;
using Game.Shared.Tracks;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Calendar;
using Game.Tests.Saving;
using Game.Tests.Server;
using Game.Tests.World;

namespace Game.Tests.Tracks;

/// <summary>
/// The real content on the real pipeline (<see cref="QuestRig"/>) under a wall clock the test sets (T-1016): the sample's DTR track, its four daily quests and
/// the timekeeper on the office floor. A task is finished through the events the world raises for it, so a test is about the track, not about walking.
/// </summary>
public sealed class DtrRig
{
    public const string Floor = "map.office_floor";
    public const string Dtr = "track.dtr";
    public const string TimeIn = "quest.dtr_time_in";
    public const string Coffee = "quest.dtr_coffee_run";
    public const string Inbox = "quest.dtr_clear_inbox";
    public const string Upgrade = "quest.dtr_upgrade";
    public const string DuoCheckIn = "quest.dtr_duo_check_in";   // T-1019
    public const string DungeonRun = "quest.dtr_dungeon_run";    // T-1020
    public static readonly GridCell ByClock = new(22, 30);   // within talk range of the timekeeper (21,29)

    public readonly FakeWallClock Wall = new();
    public readonly WorldTime Time = new();
    public readonly CalendarService Service;
    public readonly QuestRig Play;
    private readonly NewCharacters _start = new(TestGrids.SampleContent);

    public DtrRig(long startUtcMs)
    {
        Wall.UtcNowMilliseconds = startUtcMs;
        Service = new CalendarService(Wall, Time, 1_000);
        Service.Sample();
        Play = new QuestRig(worldTime: Time);
        Play.Ticks(1);   // every instance has seen the time
    }

    /// <summary>Sets the wall clock, lets the service look at it as its timer would, and ticks until every system has acted on it.</summary>
    public void At(long utcMs, int ticks = 6)
    {
        Wall.UtcNowMilliseconds = utcMs;
        Service.Sample();
        Play.Ticks(ticks);
    }

    public long GameDay => Play.World.GetInstance(Floor).Calendar.GameDay;

    public long GameWeek => Play.World.GetInstance(Floor).Calendar.GameWeek;

    /// <summary>A new character beside the Bundy clock.</summary>
    public EntityId Employee()
    {
        var id = Play.Join(ByClock, Floor);
        Play.Ticks(3);
        return id;
    }

    /// <summary>A character that comes back with what was saved of it, as the keeper puts a loaded character into the stores.</summary>
    public EntityId Arrive(ProgressionState state, InventoryState? bag = null)
    {
        var id = Play.World.Spawn(EntityKind.Player, Floor, ByClock, Directions.S, e =>
        {
            e.Stats = _start.CreateStats();
            e.DefinitionId = _start.JobId;
            Play.Progressions.GetOrCreate(e.Id, () => state);
            if (bag is not null) Play.Inventories.GetOrCreate(e.Id, () => bag, out _);
        });
        Play.Ticks(5);
        return id;
    }

    public TrackProgress Track(EntityId player) => Play.Progress(player).Tracks[Dtr];

    /// <summary>Punches in at the clock: the choice that starts the day's six tasks.</summary>
    public void PunchIn(EntityId player)
    {
        Play.Talk(player, "npc.timekeeper");
        Play.Choose(player, "Time in");
        Play.Ticks(4);
        Play.Close(player);
    }

    /// <summary>Finishes a task of the day by raising what the world raises for it.</summary>
    public void Finish(EntityId player, string questId)
    {
        var bus = Play.InstanceOf(player).Events;
        switch (questId)
        {
            case Coffee:
                bus.Publish(new NpcTalked(player, Play.Npc("npc.merchant"), "npc.merchant"));
                Play.Ticks(3);
                bus.Publish(new NpcTalked(player, Play.Npc("npc.receptionist"), "npc.receptionist"));
                break;
            case Inbox:
                for (var i = 0; i < 30; i++) bus.Publish(new MonsterKilled(new EntityId(9_000_000 + i), "monster.gel_slime", Play.Get(player).Cell, [player]));
                break;
            case Upgrade:
                bus.Publish(new ItemRefined(player, 1, "item.leather_cap", RefineResults.Keep, 0));
                break;
            case DuoCheckIn:   // T-1019: what the duo system raises when the two check in near each other; it counts for the partner too
                bus.Publish(new Game.Server.World.Duo.DuoCheckedIn(new EntityId(8_000_000), player));
                break;
            case DungeonRun:   // T-1020: what a private instance raises when it is cleared, for everyone inside
                bus.Publish(new Game.Server.World.Instances.DungeonCleared("map.after_hours_floor", [player]));
                break;
            default: throw new ArgumentException(questId);
        }
        Play.Ticks(4);
    }

    public void FinishAll(EntityId player)
    {
        PunchIn(player);
        Finish(player, Coffee);
        Finish(player, Inbox);
        Finish(player, Upgrade);
        Finish(player, DuoCheckIn);
        Finish(player, DungeonRun);
    }

    public void Claim(EntityId player, int points)
    {
        Play.Send(new ClaimTrack(player, Dtr, points, false));
        Play.Ticks(5);
    }

    public void UseVoucher(EntityId player)
    {
        Play.Send(new ClaimTrack(player, Dtr, 0, true));
        Play.Ticks(5);
    }

    public string? LastRefusal(EntityId player) => Play.Of<TrackRefused>().LastOrDefault(e => e.Player == player)?.Reason;

    public string BagText(EntityId player) =>
        string.Join(",", Play.Bag(player).Entries.OrderBy(e => e.Id).Select(e => e.ItemId + "x" + e.Quantity)) + " $" + Play.Bag(player).Currency;
}

public class TrackServerTests
{
    // 2026-12-08 is a Tuesday. The sample calendar: Manila, a game day from noon to noon, a game week from Monday noon.
    private static readonly long Tuesday = Cal.Mnl(2026, 12, 8, 13);
    private static readonly long WednesdayNoon = Cal.Mnl(2026, 12, 9, 12);
    private static readonly long NextMondayNoon = Cal.Mnl(2026, 12, 14, 12);

    private static readonly string[] Tasks = [DtrRig.Inbox, DtrRig.Coffee, DtrRig.DungeonRun, DtrRig.DuoCheckIn, DtrRig.TimeIn, DtrRig.Upgrade];   // by id (T-1019: the Duo Check-In is the fifth; T-1020: the Dungeon Run the sixth)

    // ---- the day's play ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Punching_in_starts_the_days_tasks_and_is_itself_the_first_one_done()
    {
        var rig = new DtrRig(Tuesday);
        var player = rig.Employee();
        rig.Play.Of<QuestMarkersChanged>().ShouldBeEmpty("the offer over the timekeeper is known on arrival");

        rig.PunchIn(player);

        rig.Play.Of<QuestStarted>().Where(e => e.Player == player).Select(e => e.QuestId).OrderBy(q => q, StringComparer.Ordinal).ShouldBe(Tasks);
        var state = rig.Play.Progress(player);
        state.CompletedQuests.ShouldBe([DtrRig.TimeIn]);
        state.ActiveQuests.Keys.OrderBy(q => q, StringComparer.Ordinal).ShouldBe([DtrRig.Inbox, DtrRig.Coffee, DtrRig.DungeonRun, DtrRig.DuoCheckIn, DtrRig.Upgrade]);
        var track = rig.Track(player);
        (track.Day, track.Points, track.Vouchers).ShouldBe((rig.GameDay, 25, 2));
        track.Done.ShouldBe([DtrRig.TimeIn]);
        var shown = rig.Play.Of<TrackChanged>().Last(e => e.Player == player).Message.Tracks.Single();
        (shown.Id, shown.Name, shown.PointsName, shown.Points, shown.Max, shown.VoucherName, shown.Vouchers, shown.Missed).ShouldBe((DtrRig.Dtr, "DTR", "KPI Points", 25, 100, "PTO Voucher", 2, null));
        shown.Entries.Single(e => e.Done).Quest.ShouldBe(DtrRig.TimeIn);
        shown.ResetsAt.ShouldBe(WednesdayNoon);

        // The same day he offers no second punch, only the tasks that were dropped.
        var again = rig.Play.Talk(player, "npc.timekeeper");
        again.Choices.Select(c => c.Text).ShouldNotContain(t => t.Contains("Time in"));
        again.Choices.Select(c => c.Text).ShouldContain(t => t.Contains("lost one"));
    }

    [Fact]
    public void A_dropped_task_is_taken_again_the_same_day_and_counts_once()
    {
        var rig = new DtrRig(Tuesday);
        var player = rig.Employee();
        rig.PunchIn(player);
        rig.Play.Send(new AbandonQuest(player, DtrRig.Coffee));
        rig.Play.Ticks(3);
        rig.Play.Progress(player).ActiveQuests.ShouldNotContainKey(DtrRig.Coffee);

        rig.Play.Talk(player, "npc.timekeeper");
        rig.Play.Choose(player, "lost one");
        rig.Play.Choose(player, "coffee run");
        rig.Play.Ticks(3);
        rig.Play.Progress(player).ActiveQuests.ShouldContainKey(DtrRig.Coffee);
        rig.Finish(player, DtrRig.Coffee);

        rig.Track(player).Points.ShouldBe(50);
        rig.Play.Progress(player).CompletedQuests.ShouldContain(DtrRig.Coffee);
    }

    [Fact]
    public void The_days_tasks_reach_every_chest_and_each_is_paid_once_in_one_bag_change()
    {
        var rig = new DtrRig(Tuesday);
        var player = rig.Employee();
        rig.FinishAll(player);
        rig.Track(player).Points.ShouldBe(100);
        rig.Track(player).Done.ShouldBe(Tasks);
        var bag = rig.Play.Bag(player);
        var (pandesal, coffee, chips, pesos) = (rig.Play.Count(player, "item.healing_draught"), rig.Play.Count(player, "item.focus_tonic"), rig.Play.Count(player, "item.temper_shard"), bag.Currency);
        var changes = rig.Play.Of<InventoryChanged>().Count(e => e.Player == player && e.Cause == InventoryChanges.Quest);
        var exp = rig.Play.Of<QuestRewarded>().Count(e => e.QuestId == DtrRig.Dtr);

        rig.Claim(player, 25);

        rig.Track(player).Claimed.ShouldBe([25]);
        (rig.Play.Count(player, "item.healing_draught"), bag.Currency).ShouldBe((pandesal + 1, pesos + 20));
        rig.Play.Of<InventoryChanged>().Count(e => e.Player == player && e.Cause == InventoryChanges.Quest).ShouldBe(changes + 1, "the item and the pesos arrive in one change");
        rig.Play.Of<TrackChanged>().Last(e => e.Player == player).Message.Tracks.Single().Milestones.Select(m => (m.Points, m.Name, m.Claimed))
            .ShouldBe([(25, "Kape Chest", true), (50, "Merienda Chest", false), (75, "Overtime Chest", false), (100, "Perfect DTR Chest", false)]);

        foreach (var points in new[] { 50, 75, 100 }) rig.Claim(player, points);

        rig.Track(player).Claimed.ShouldBe([25, 50, 75, 100]);
        (rig.Play.Count(player, "item.healing_draught"), rig.Play.Count(player, "item.focus_tonic"), rig.Play.Count(player, "item.temper_shard"), bag.Currency)
            .ShouldBe((pandesal + 3, coffee + 1, chips + 1, pesos + 150));
        var paid = rig.Play.Of<QuestRewarded>().Where(e => e.QuestId == DtrRig.Dtr).Skip(exp).ToList();
        paid.Select(e => (e.BaseExp, e.JobExp)).ShouldBe([(60, 40), (100, 60)]);
        rig.Play.Progress(player).OwedRewards.ShouldBeEmpty();
        rig.Track(player).Pending.ShouldBeNull();
        rig.Play.Of<TrackRefused>().ShouldBeEmpty();
    }

    // ---- claims the server refuses ----------------------------------------------------------------------------------------------------

    [Fact]
    public void A_chest_claimed_twice_is_paid_once()
    {
        var rig = new DtrRig(Tuesday);
        var player = rig.Employee();
        rig.PunchIn(player);
        rig.Claim(player, 25);
        var after = rig.BagText(player);

        rig.Claim(player, 25);

        rig.LastRefusal(player).ShouldBe(TrackReasons.AlreadyClaimed);
        rig.BagText(player).ShouldBe(after);
    }

    [Fact]
    public void Two_claims_in_one_tick_pay_once()
    {
        var rig = new DtrRig(Tuesday);
        var player = rig.Employee();
        rig.PunchIn(player);
        var pesos = rig.Play.Bag(player).Currency;

        rig.Play.Send(new ClaimTrack(player, DtrRig.Dtr, 25, false));
        rig.Play.Send(new ClaimTrack(player, DtrRig.Dtr, 25, false));
        rig.Play.Ticks(6);

        rig.LastRefusal(player).ShouldBe(TrackReasons.Busy);
        rig.Play.Of<TrackRefused>().Count.ShouldBe(1);
        rig.Play.Bag(player).Currency.ShouldBe(pesos + 20);
        rig.Track(player).Claimed.ShouldBe([25]);
    }

    [Theory]
    [InlineData(50, false, DtrRig.Dtr, TrackReasons.NotEnoughPoints)]
    [InlineData(30, false, DtrRig.Dtr, TrackReasons.UnknownMilestone)]
    [InlineData(25, false, "track.none", TrackReasons.UnknownTrack)]
    [InlineData(0, true, DtrRig.Dtr, TrackReasons.NoMissedDay)]
    public void A_claim_that_is_not_due_is_refused_and_nothing_changes(int points, bool voucher, string track, string reason)
    {
        var rig = new DtrRig(Tuesday);
        var player = rig.Employee();
        rig.PunchIn(player);
        var before = rig.BagText(player);

        rig.Play.Send(new ClaimTrack(player, track, points, voucher));
        rig.Play.Ticks(5);

        rig.LastRefusal(player).ShouldBe(reason);
        rig.BagText(player).ShouldBe(before);
        rig.Track(player).Claimed.ShouldBeEmpty();
        rig.Track(player).Vouchers.ShouldBe(2);
    }

    [Fact]
    public void A_full_bag_refuses_the_whole_claim_and_it_can_be_claimed_after_making_room()
    {
        var rig = new DtrRig(Tuesday);
        var player = rig.Employee();
        rig.PunchIn(player);
        var bag = rig.Play.Bag(player);
        rig.Play.Remove(player, "item.healing_draught");   // so the chest's pandesal needs an entry of its own
        while (bag.Entries.Count < TestGrids.SampleContent.Balance.Inventory.MaxEntries) rig.Play.Put(player, "item.leather_cap");
        rig.Play.Ticks();
        var before = rig.BagText(player);

        rig.Claim(player, 25);

        rig.LastRefusal(player).ShouldBeOneOf(TrackReasons.InventoryFull, TrackReasons.TooHeavy);
        rig.BagText(player).ShouldBe(before, "not the pesos either: all or nothing");
        rig.Track(player).Claimed.ShouldBeEmpty();
        rig.Track(player).Pending.ShouldBeNull();

        foreach (var entry in bag.Entries.Where(e => e.ItemId == "item.leather_cap" && e.Slot is null).Take(3).ToList()) rig.Play.Send(new DropItem(player, entry.Id, entry.Quantity));
        rig.Play.Ticks(3);
        rig.Claim(player, 25);

        rig.Track(player).Claimed.ShouldBe([25]);
        rig.Play.Count(player, "item.healing_draught").ShouldBe(1);
    }

    // ---- the daily reset --------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_reset_comes_at_the_calendars_time_to_the_millisecond_for_a_player_who_is_online_in_the_middle_of_a_task()
    {
        var rig = new DtrRig(Tuesday);
        var player = rig.Employee();
        var state = rig.Play.Progress(player);
        state.CompletedQuests.Add("quest.first_hunt");   // not daily: it stays
        rig.PunchIn(player);
        rig.Finish(player, DtrRig.Coffee);
        rig.Claim(player, 25);
        var today = rig.GameDay;
        for (var i = 0; i < 12; i++)   // the inbox, twelve spills in
            rig.Play.InstanceOf(player).Events.Publish(new MonsterKilled(new EntityId(8_000_000 + i), "monster.gel_slime", rig.Play.Get(player).Cell, [player]));
        rig.Play.Ticks(3);
        state.ActiveQuests[DtrRig.Inbox].Counters[0].ShouldBe(12);

        rig.At(WednesdayNoon - 1);

        rig.Play.Of<DailyQuestsReset>().Count(e => e.Player == player).ShouldBe(1, "only the one of its first arrival");
        (state.DailyQuestDay, rig.Track(player).Points).ShouldBe((today, 50));
        state.CompletedQuests.ShouldBe([DtrRig.Coffee, DtrRig.TimeIn, "quest.first_hunt"], ignoreOrder: true);

        rig.At(WednesdayNoon);

        var reset = rig.Play.Of<DailyQuestsReset>().Last(e => e.Player == player);
        (reset.FromDay, reset.GameDay).ShouldBe((today, today + 1));
        reset.Dropped.ShouldBe([DtrRig.Inbox, DtrRig.DungeonRun, DtrRig.DuoCheckIn, DtrRig.Upgrade], "a daily task in progress is dropped at the boundary, counters and all");
        state.DailyQuestDay.ShouldBe(today + 1);
        state.CompletedQuests.ShouldBe(["quest.first_hunt"]);
        state.ActiveQuests.ShouldBeEmpty();
        var track = rig.Track(player);
        (track.Day, track.Points, track.Done.Count, track.Claimed.Count).ShouldBe((today + 1, 0, 0, 0));
        (track.Missed!.Day, track.Missed.Points).ShouldBe((today, 50));
        track.Missed.Claimed.ShouldBe([25]);
        rig.Play.Of<QuestMarkersChanged>().Last(e => e.Player == player).Offer.ShouldContain("npc.timekeeper");
        var shown = rig.Play.Of<TrackChanged>().Last(e => e.Player == player).Message.Tracks.Single();
        (shown.Points, shown.Missed, shown.ResetsAt).ShouldBe((0, 50, WednesdayNoon + Cal.Day));
        shown.Entries.ShouldAllBe(e => !e.Done);

        // The new day is played like the first: the inbox starts from nothing.
        rig.PunchIn(player);
        state.ActiveQuests[DtrRig.Inbox].Counters[0].ShouldBe(0);
        rig.Track(player).Points.ShouldBe(25);
    }

    [Fact]
    public void A_turn_in_being_paid_at_the_boundary_is_let_through_before_the_day_changes()
    {
        var rig = new DtrRig(Tuesday);
        var player = rig.Employee();
        rig.PunchIn(player);
        var state = rig.Play.Progress(player);
        var inbox = state.ActiveQuests[DtrRig.Inbox];
        var today = state.DailyQuestDay;
        // As if the inventory had been asked for the inbox's turn-in in this very tick.
        inbox.Waiting = true;
        inbox.AskedAt = rig.Play.InstanceOf(player).TickNumber;

        rig.At(WednesdayNoon, ticks: 2);
        state.DailyQuestDay.ShouldBe(today, "the day waits while the turn-in is on its way");
        state.ActiveQuests.ShouldContainKey(DtrRig.Inbox);

        rig.Play.Ticks(6);
        state.DailyQuestDay.ShouldBe(today + 1, "nobody answered: the day goes on");
        state.ActiveQuests.ShouldBeEmpty();
    }

    [Fact]
    public void A_claim_being_paid_at_the_boundary_lands_on_the_day_it_was_asked_in()
    {
        var rig = new DtrRig(WednesdayNoon - 1);
        var player = rig.Employee();
        rig.PunchIn(player);
        var today = rig.GameDay;
        var pesos = rig.Play.Bag(player).Currency;

        rig.Play.Send(new ClaimTrack(player, DtrRig.Dtr, 25, false));
        rig.At(WednesdayNoon, ticks: 8);   // the reset arrives while the bag pays

        rig.Play.Bag(player).Currency.ShouldBe(pesos + 20);
        var track = rig.Track(player);
        (track.Day, track.Points, track.Pending).ShouldBe((today + 1, 0, null));
        track.Claimed.ShouldBeEmpty("it was yesterday's chest");
        track.Missed!.Claimed.ShouldBe([25]);
        rig.Play.Of<TrackRefused>().ShouldBeEmpty();
    }

    [Fact]
    public void Without_a_calendar_nothing_resets_and_the_track_still_counts()
    {
        var rig = new QuestRig();   // the pipeline most of the suite runs: the calendar is never known
        var player = rig.Join(DtrRig.ByClock, DtrRig.Floor);
        rig.Talk(player, "npc.timekeeper");
        rig.Choose(player, "Time in");
        rig.Ticks(6);

        var state = rig.Progress(player);
        state.DailyQuestDay.ShouldBe(0);
        rig.Of<DailyQuestsReset>().ShouldBeEmpty();
        var track = state.Tracks[DtrRig.Dtr];
        (track.Day, track.Points, track.Vouchers).ShouldBe((0, 25, 0));
        rig.Send(new ClaimTrack(player, DtrRig.Dtr, 25, false));
        rig.Ticks(5);
        track.Claimed.ShouldBe([25]);
    }

    // ---- vouchers ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_voucher_pays_what_the_missed_day_left_unclaimed_once_and_never_touches_today()
    {
        var rig = new DtrRig(Tuesday);
        var player = rig.Employee();
        rig.PunchIn(player);
        rig.Finish(player, DtrRig.Coffee);
        rig.Claim(player, 25);
        rig.At(WednesdayNoon);
        var bag = rig.Play.Bag(player);
        var (pandesal, coffee, chips, pesos) = (rig.Play.Count(player, "item.healing_draught"), rig.Play.Count(player, "item.focus_tonic"), rig.Play.Count(player, "item.temper_shard"), bag.Currency);
        var changes = rig.Play.Of<InventoryChanged>().Count(e => e.Player == player && e.Cause == InventoryChanges.Quest);

        rig.UseVoucher(player);

        // Tuesday had 50 points and its first chest: the voucher fills it to 100 and pays the second, third and fourth, never the first again.
        (rig.Play.Count(player, "item.healing_draught"), rig.Play.Count(player, "item.focus_tonic"), rig.Play.Count(player, "item.temper_shard"), bag.Currency)
            .ShouldBe((pandesal + 2, coffee + 1, chips + 1, pesos + 130));
        rig.Play.Of<InventoryChanged>().Count(e => e.Player == player && e.Cause == InventoryChanges.Quest).ShouldBe(changes + 1, "one transaction");
        var paid = rig.Play.Of<QuestRewarded>().Last(e => e.Player == player && e.QuestId == DtrRig.Dtr);
        (paid.BaseExp, paid.JobExp).ShouldBe((160, 100));
        var track = rig.Track(player);
        (track.Vouchers, track.Missed, track.Points).ShouldBe((1, null, 0));
        track.Claimed.ShouldBeEmpty("today's chests are still to be earned");
        rig.Play.Of<TrackChanged>().Last(e => e.Player == player).Message.Tracks.Single().Missed.ShouldBeNull();

        var after = rig.BagText(player);
        rig.UseVoucher(player);
        rig.LastRefusal(player).ShouldBe(TrackReasons.NoMissedDay, "once per missed day");
        rig.Claim(player, 25);
        rig.LastRefusal(player).ShouldBe(TrackReasons.NotEnoughPoints, "a voucher is no points for today");
        rig.BagText(player).ShouldBe(after);
        track.Vouchers.ShouldBe(1);
    }

    [Fact]
    public void Vouchers_run_out_and_come_back_with_the_week_up_to_the_cap()
    {
        var rig = new DtrRig(Tuesday);
        var player = rig.Employee();
        var week = rig.GameWeek;
        rig.At(WednesdayNoon);
        rig.UseVoucher(player);                       // Tuesday
        rig.At(WednesdayNoon + Cal.Day);
        rig.UseVoucher(player);                       // Wednesday
        rig.Track(player).Vouchers.ShouldBe(0);
        rig.At(WednesdayNoon + 2 * Cal.Day);

        rig.UseVoucher(player);

        rig.LastRefusal(player).ShouldBe(TrackReasons.NoVoucher);
        rig.Track(player).Missed.ShouldNotBeNull();

        rig.At(NextMondayNoon - 1);
        (rig.GameWeek, rig.Track(player).Vouchers).ShouldBe((week, 0));
        rig.At(NextMondayNoon);
        (rig.GameWeek, rig.Track(player).Vouchers, rig.Track(player).Week).ShouldBe((week + 1, 2, week + 1));
        rig.At(NextMondayNoon + Cal.Day);
        rig.Track(player).Vouchers.ShouldBe(2, "a day of the same week grants nothing, and two is the cap");
    }

    // ---- saved, away, back ------------------------------------------------------------------------------------------------------------

    private static readonly DateTime SavedAt = new(2026, 12, 8, 6, 0, 0, DateTimeKind.Utc);
    private long _lastId = 500;

    private long NewId() => ++_lastId;

    /// <summary>A character of the sample content as it was saved on Tuesday: three tasks done, two chests claimed, the upgrade still open, no voucher left.</summary>
    private CharacterState SavedOnTuesday(long day, long week, SavedTrackClaim? pending = null) => SavedContent.Full(NewId, SavedAt) with
    {
        MapId = DtrRig.Floor, Cell = DtrRig.ByClock,
        ActiveQuests = [new SavedQuest("quest.first_hunt", 0, [2, 3, 0], 4), new SavedQuest(DtrRig.Upgrade, 0, [0], 0)],
        CompletedQuests = ["quest.warden_trial", DtrRig.TimeIn, DtrRig.Coffee, DtrRig.Inbox],
        SettledTurnIns = [],   // the hunt's turn-in was asked and not paid, so it stays where it is
        DailyQuestDay = day,
        Tracks = [new SavedTrack(DtrRig.Dtr, day, week, 75, [DtrRig.Inbox, DtrRig.Coffee, DtrRig.TimeIn], [25, 50], 0, new SavedMissedDay(day - 1, 25, [25]), pending)],
    };

    [Fact]
    public void A_saved_track_comes_back_as_it_was_through_the_stores_document()
    {
        var rig = new DtrRig(Tuesday);
        var saved = SavedOnTuesday(rig.GameDay, rig.GameWeek, new SavedTrackClaim(9, false, 75));

        // Through the quests column as the database stores it, and through the loader.
        var document = PostgresCharacterStore.ReadQuests(PostgresCharacterStore.WriteQuests(saved));
        var loaded = new CharacterLoader(TestGrids.SampleContent, NewId).Load(saved with { DailyQuestDay = document.Day, Tracks = document.Tracks! }, SavedAt);

        loaded.Notes.ShouldBeEmpty();
        var state = loaded.Progression;
        state.DailyQuestDay.ShouldBe(rig.GameDay);
        var track = state.Tracks[DtrRig.Dtr];
        (track.Day, track.Week, track.Points, track.Vouchers).ShouldBe((rig.GameDay, rig.GameWeek, 75, 0));
        track.Done.ShouldBe([DtrRig.Inbox, DtrRig.Coffee, DtrRig.TimeIn]);
        track.Claimed.ShouldBe([25, 50]);
        (track.Missed!.Day, track.Missed.Points).ShouldBe((rig.GameDay - 1, 25));
        track.Missed.Claimed.ShouldBe([25]);
        (track.Pending!.Token, track.Pending.Voucher, track.Pending.Points).ShouldBe((9, false, 75));
        state.HoldsTurnIn(9).ShouldBeTrue("the bag keeps the number of a claim being paid");
        state.HoldsTurnIn(4).ShouldBeTrue("and of an active quest's turn-in, as before");
        state.HoldsTurnIn(5).ShouldBeFalse();
    }

    [Fact]
    public void A_character_back_the_same_day_goes_on_where_it_was()
    {
        var rig = new DtrRig(Tuesday);
        var saved = SavedOnTuesday(rig.GameDay, rig.GameWeek);
        var loaded = new CharacterLoader(TestGrids.SampleContent, NewId).Load(saved, SavedAt);

        var player = rig.Arrive(loaded.Progression, loaded.Inventory);

        var track = rig.Track(player);
        (track.Points, track.Vouchers).ShouldBe((75, 0));
        track.Claimed.ShouldBe([25, 50]);
        rig.Play.Progress(player).CompletedQuests.ShouldContain(DtrRig.Coffee);
        rig.Play.Of<DailyQuestsReset>().ShouldBeEmpty();
        rig.Finish(player, DtrRig.Upgrade);
        rig.Track(player).Points.ShouldBe(85, "T-1020: the upgrade is worth 10 (15 since T-1019's Duo Check-In, 10 since the Dungeon Run took its share)");
        rig.Claim(player, 75);
        rig.Track(player).Claimed.ShouldBe([25, 50, 75]);
    }

    [Fact]
    public void A_character_away_for_days_and_over_a_week_boundary_comes_back_to_a_clean_day_a_missed_yesterday_and_new_vouchers()
    {
        var tuesday = new DtrRig(Tuesday);
        var saved = SavedOnTuesday(tuesday.GameDay, tuesday.GameWeek);
        var loaded = new CharacterLoader(TestGrids.SampleContent, NewId).Load(saved, SavedAt);
        var rig = new DtrRig(Cal.Mnl(2026, 12, 17, 9));   // nine days later, a Thursday morning: the game day is still Wednesday's, in the next game week

        var player = rig.Arrive(loaded.Progression, loaded.Inventory);

        var state = rig.Play.Progress(player);
        var reset = rig.Play.Of<DailyQuestsReset>().Single(e => e.Player == player);
        (reset.FromDay, reset.GameDay).ShouldBe((tuesday.GameDay, tuesday.GameDay + 8));
        reset.Dropped.ShouldBe([DtrRig.Upgrade]);
        state.CompletedQuests.ShouldBe(["quest.warden_trial"]);
        state.ActiveQuests.Keys.ToArray().ShouldBe(["quest.first_hunt"]);   // what is not daily is as it was
        var track = rig.Track(player);
        (track.Day, track.Week, track.Points, track.Vouchers).ShouldBe((tuesday.GameDay + 8, tuesday.GameWeek + 1, 0, 2));
        track.Done.ShouldBeEmpty();
        track.Claimed.ShouldBeEmpty();
        (track.Missed!.Day, track.Missed.Points).ShouldBe((tuesday.GameDay + 7, 0), "the most recent missed day is yesterday, not the Tuesday it last played");
        track.Missed.Claimed.ShouldBeEmpty();

        rig.UseVoucher(player);
        rig.Track(player).Vouchers.ShouldBe(1);
        rig.Play.Of<QuestRewarded>().Last(e => e.Player == player && e.QuestId == DtrRig.Dtr).BaseExp.ShouldBe(160);
    }

    [Fact]
    public void A_save_from_before_tracks_existed_loads_and_starts_its_first_day()
    {
        // The quests column exactly as a server before T-1016 wrote it: no day, no tracks.
        const string old = """{"active":[{"quest_id":"quest.first_hunt","step":0,"counters":[2,3,0],"token":4}],"done":["quest.warden_trial"],"unlocked":["job.warden"],"paid":[4,7],"owed":[]}""";
        var document = PostgresCharacterStore.ReadQuests(old);
        (document.Day, document.Tracks).ShouldBe((0, null));
        document.Active.Single().QuestId.ShouldBe("quest.first_hunt");
        var saved = SavedContent.Full(NewId, SavedAt) with { MapId = DtrRig.Floor, Cell = DtrRig.ByClock, SettledTurnIns = [], DailyQuestDay = document.Day, Tracks = [] };
        var loaded = new CharacterLoader(TestGrids.SampleContent, NewId).Load(saved, SavedAt);
        loaded.Notes.ShouldBeEmpty();
        loaded.Progression.Tracks.ShouldBeEmpty();
        var rig = new DtrRig(Tuesday);

        var player = rig.Arrive(loaded.Progression, loaded.Inventory);

        var state = rig.Play.Progress(player);
        state.DailyQuestDay.ShouldBe(rig.GameDay);
        state.CompletedQuests.ShouldBe(["quest.warden_trial"]);
        state.ActiveQuests.Keys.ToArray().ShouldBe(["quest.first_hunt"]);
        var track = rig.Track(player);
        (track.Day, track.Points, track.Vouchers, track.Missed).ShouldBe((rig.GameDay, 0, 2, null));
        rig.PunchIn(player);
        rig.Track(player).Points.ShouldBe(25);
    }

    [Fact]
    public void A_track_the_content_no_longer_has_is_kept_with_the_character()
    {
        var saved = SavedContent.Full(NewId, SavedAt) with { Tracks = [new SavedTrack("track.long_gone", 20_000, 2_900, 40, ["quest.long_gone"], [25], 1)] };
        var loaded = new CharacterLoader(TestGrids.SampleContent, NewId).Load(saved, SavedAt);
        var kept = loaded.Progression.Tracks["track.long_gone"];
        (kept.Day, kept.Points, kept.Vouchers).ShouldBe((20_000, 40, 1));
        kept.Done.ShouldBe(["quest.long_gone"]);
    }

    // ---- a claim across a lost answer (hard rule 10) -------------------------------------------------------------------------------------

    [Fact]
    public void A_claim_the_bag_paid_whose_answer_was_lost_is_marked_on_arrival_and_not_paid_again()
    {
        var first = new DtrRig(Tuesday);
        var player = first.Employee();
        first.PunchIn(player);
        var pesos = first.Play.Bag(player).Currency;
        first.Play.Send(new ClaimTrack(player, DtrRig.Dtr, 25, false));
        first.Play.Ticks(2);   // asked, and paid by the bag; the answer is not yet heard
        var state = first.Play.Progress(player);
        var bag = first.Play.Bag(player);
        var pending = state.Tracks[DtrRig.Dtr].Pending.ShouldNotBeNull();
        bag.SettledTurnIns.ShouldContain(pending.Token);
        bag.Currency.ShouldBe(pesos + 20);
        state.Tracks[DtrRig.Dtr].Claimed.ShouldBeEmpty();

        // The server stops here; the copy that was saved is loaded by another one.
        var second = new DtrRig(Tuesday);
        var back = second.Arrive(state, bag);

        var track = second.Track(back);
        track.Claimed.ShouldBe([25]);
        track.Pending.ShouldBeNull();
        bag.Currency.ShouldBe(pesos + 20, "paid once");
        second.Claim(back, 25);
        second.LastRefusal(back).ShouldBe(TrackReasons.AlreadyClaimed);
        bag.Currency.ShouldBe(pesos + 20);
    }

    [Fact]
    public void A_claim_that_was_asked_and_never_paid_is_forgotten_on_arrival_and_can_be_made_again()
    {
        var first = new DtrRig(Tuesday);
        var player = first.Employee();
        first.PunchIn(player);
        var pesos = first.Play.Bag(player).Currency;
        first.Play.Send(new ClaimTrack(player, DtrRig.Dtr, 25, false));
        first.Play.Ticks(1);   // asked; the bag has not paid
        var state = first.Play.Progress(player);
        var bag = first.Play.Bag(player);
        state.Tracks[DtrRig.Dtr].Pending.ShouldNotBeNull();
        bag.Currency.ShouldBe(pesos);

        var second = new DtrRig(Tuesday);
        var back = second.Arrive(state, bag);

        second.Track(back).Pending.ShouldBeNull();
        second.Track(back).Claimed.ShouldBeEmpty();
        bag.Currency.ShouldBe(pesos);
        second.Claim(back, 25);
        second.Track(back).Claimed.ShouldBe([25]);
        bag.Currency.ShouldBe(pesos + 20);
    }

    [Fact]
    public void A_quest_turn_in_settled_in_the_same_bag_does_not_forget_a_claim_being_paid()
    {
        var rig = new DtrRig(Tuesday);
        var player = rig.Employee();
        rig.PunchIn(player);
        var state = rig.Play.Progress(player);
        var bag = rig.Play.Bag(player);
        var bus = rig.Play.InstanceOf(player).Events;
        // Another turn-in of the same character is asked one tick after the claim, so the bag pays it in the tick the claim's answer is heard in. The inventory
        // runs first and forgets the paid numbers nothing waits on: the claim's must not be among them while the claim is pending (a copy made then would hold a
        // claim that looks unpaid, and pay it again after a crash).
        long claim = 0, other = 0;
        bool? kept = null;
        bus.Subscribe<QuestItemsRequested>(e =>
        {
            if (e.Player != player || claim != 0) return;
            claim = e.Token;
            other = ++state.TurnInSequence;
            bus.Publish(new QuestItemsRequested(player, other, [], [], 5));
        });
        var changes = 0;
        bus.Subscribe<InventoryChanged>(e =>
        {
            if (e.Player == player && e.Cause == InventoryChanges.Quest && ++changes == 2) kept = bag.SettledTurnIns.Contains(claim);
        });

        rig.Play.Send(new ClaimTrack(player, DtrRig.Dtr, 25, false));
        rig.Play.Ticks(5);

        changes.ShouldBe(2);
        bag.SettledTurnIns.ShouldContain(other);
        kept.ShouldBe(true);
        rig.Track(player).Claimed.ShouldBe([25]);
    }

    // ---- the refine objective on the pipeline ------------------------------------------------------------------------------------------

    [Fact]
    public void A_real_refine_try_counts_for_the_upgrade_task_whether_it_takes_or_not()
    {
        var rig = new DtrRig(Tuesday);
        var player = rig.Play.Join();   // on the plaza, beside the IT asset desk
        rig.Play.Ticks(3);
        rig.Play.InstanceOf(player).Events.Publish(new QuestStartRequested(player, DtrRig.Upgrade, "npc.timekeeper"));
        rig.Play.Ticks(3);
        rig.Play.Progress(player).ActiveQuests.ShouldContainKey(DtrRig.Upgrade);
        var cap = rig.Play.Put(player, "item.padded_vest");
        rig.Play.Put(player, "item.temper_shard", 1);
        rig.Play.Send(new RefineItem(player, cap));
        rig.Play.Ticks(4);
        rig.Play.Of<ItemRefined>().ShouldBeEmpty("refused without the service: a refused try counts nothing");
        rig.Play.Progress(player).ActiveQuests.ShouldContainKey(DtrRig.Upgrade);

        rig.Play.Talk(player, "npc.smith");
        rig.Play.Choose(player, "Refine my equipment");
        rig.Play.Send(new RefineItem(player, cap));
        rig.Play.TickUntil(() => rig.Play.Of<ItemRefined>().Any(e => e.Player == player), 10, "the refine");
        rig.Play.Ticks(4);

        rig.Play.Progress(player).CompletedQuests.ShouldContain(DtrRig.Upgrade);
        rig.Track(player).Done.ShouldBe([DtrRig.Upgrade]);
        rig.Track(player).Points.ShouldBe(10);   // T-1019: 15 since the Duo Check-In joined; T-1020: 10 since the Dungeon Run did
    }
}
