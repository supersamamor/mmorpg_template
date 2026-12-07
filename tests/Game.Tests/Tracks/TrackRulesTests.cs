using Game.Shared.Definitions;
using Game.Shared.Progression;
using Game.Shared.Tracks;
using Game.Shared.Vocabulary;

namespace Game.Tests.Tracks;

/// <summary>T-1016: the pure rules of a daily track: the day's roll-over, points, claims, the missed day and the vouchers, and what a definition must hold.</summary>
public class TrackRulesTests
{
    private const long Monday = 20_800;   // any game day; the rules are told the week
    private const long Week = 2_971;

    private static TrackDef Track(TrackCatchUpDef? catchUp = null, params (string Quest, int Points)[] entries) => new()
    {
        Id = "track.test",
        Name = "Test",
        PointsName = "Points",
        Entries = (entries.Length == 0 ? [("quest.a", 25), ("quest.b", 25), ("quest.c", 25), ("quest.d", 25)] : entries)
            .Select(e => new TrackEntryDef { QuestId = e.Quest, Points = e.Points }).ToList(),
        Milestones =
        [
            new TrackMilestoneDef { Points = 25, Name = "One", Rewards = [new ItemReward { ItemId = "item.x", Count = 1 }, new CurrencyReward { Amount = 10 }] },
            new TrackMilestoneDef { Points = 50, Rewards = [new CurrencyReward { Amount = 20 }] },
            new TrackMilestoneDef { Points = 75, Rewards = [new ItemReward { ItemId = "item.x", Count = 2 }, new ExpReward { Base = 30, Job = 10 }] },
            new TrackMilestoneDef { Points = 100, Rewards = [new ItemReward { ItemId = "item.y", Count = 1 }, new ExpReward { Base = 50, Job = 20 }] },
        ],
        CatchUp = catchUp,
    };

    private static readonly TrackCatchUpDef TwoAWeek = new() { VoucherName = "Voucher", VouchersPerWeek = 2, MaxVouchers = 2 };

    private static (TrackRules Rules, TrackDef Def, TrackProgress Progress) Start(TrackCatchUpDef? catchUp = null)
    {
        var def = Track(catchUp ?? TwoAWeek);
        var rules = new TrackRules([def]);
        var progress = TrackRules.Of(new ProgressionState(), def);
        rules.Roll(progress, def, Monday, Week).ShouldBeTrue();
        return (rules, def, progress);
    }

    // ---- points ----

    [Fact]
    public void An_entry_counts_once_a_day_and_the_points_never_pass_the_maximum()
    {
        var (rules, def, p) = Start();
        rules.Credit(p, def, "quest.a").ShouldBeTrue();
        rules.Credit(p, def, "quest.a").ShouldBeFalse("once a day");
        rules.Credit(p, def, "quest.other").ShouldBeFalse("not an entry");
        p.Points.ShouldBe(25);
        foreach (var quest in new[] { "quest.b", "quest.c", "quest.d" }) rules.Credit(p, def, quest).ShouldBeTrue();
        p.Points.ShouldBe(100);
        TrackRules.MaxPoints(def).ShouldBe(100);
        p.Done.ShouldBe(["quest.a", "quest.b", "quest.c", "quest.d"]);
    }

    [Fact]
    public void A_new_day_empties_points_entries_and_claims()
    {
        var (rules, def, p) = Start();
        rules.Credit(p, def, "quest.a");
        rules.Settle(p, voucher: false, 25);
        rules.Roll(p, def, Monday, Week).ShouldBeFalse("the same day and week: nothing to do");

        rules.Roll(p, def, Monday + 1, Week).ShouldBeTrue();

        (p.Day, p.Points, p.Done.Count, p.Claimed.Count).ShouldBe((Monday + 1, 0, 0, 0));
        rules.Credit(p, def, "quest.a").ShouldBeTrue("the entry counts again on the new day");
    }

    // ---- claims ----

    [Fact]
    public void A_milestone_is_claimed_once_a_day_and_only_when_the_points_reach_it()
    {
        var (rules, def, p) = Start();
        rules.CheckClaim(p, def, 25).ShouldBe(TrackReasons.NotEnoughPoints);
        rules.CheckClaim(p, def, 30).ShouldBe(TrackReasons.UnknownMilestone);
        rules.Credit(p, def, "quest.a");
        rules.CheckClaim(p, def, 25).ShouldBeNull();
        rules.CheckClaim(p, def, 50).ShouldBe(TrackReasons.NotEnoughPoints);

        p.Pending = new TrackPending(7, voucher: false, 25);
        rules.CheckClaim(p, def, 25).ShouldBe(TrackReasons.Busy, "one claim at a time");
        rules.CheckVoucher(p, def).ShouldBe(TrackReasons.Busy);
        rules.Settle(p, voucher: false, 25);

        p.Pending.ShouldBeNull();
        rules.CheckClaim(p, def, 25).ShouldBe(TrackReasons.AlreadyClaimed);
        rules.Roll(p, def, Monday + 1, Week);
        rules.CheckClaim(p, def, 25).ShouldBe(TrackReasons.NotEnoughPoints, "a new day: not claimed, and no points yet");
    }

    [Fact]
    public void A_claim_pays_the_milestones_rewards_split_by_who_pays_them()
    {
        var (rules, def, _) = Start();
        var first = rules.ClaimRewards(def, 25);
        first.Items.ShouldBe([new("item.x", 1)]);
        (first.Currency, first.BaseExp, first.JobExp).ShouldBe((10, 0, 0));
        var third = rules.ClaimRewards(def, 75);
        third.Items.ShouldBe([new("item.x", 2)]);
        (third.Currency, third.BaseExp, third.JobExp).ShouldBe((0, 30, 10));
        rules.ClaimRewards(def, 26).Items.ShouldBeEmpty();
    }

    // ---- the missed day and the vouchers ----

    [Fact]
    public void The_first_day_has_no_past_so_nothing_is_missed()
    {
        var (rules, def, p) = Start();
        p.Missed.ShouldBeNull();
        p.Vouchers.ShouldBe(2, "the first week seen grants");
        rules.CheckVoucher(p, def).ShouldBe(TrackReasons.NoMissedDay, "today is never the missed day, however few points it has");
    }

    [Fact]
    public void A_day_that_ends_with_a_milestone_unclaimed_is_the_missed_day_with_what_it_had()
    {
        var (rules, def, p) = Start();
        rules.Credit(p, def, "quest.a");
        rules.Credit(p, def, "quest.b");
        rules.Settle(p, voucher: false, 25);   // 50 points, the first chest claimed, the second reached and left

        rules.Roll(p, def, Monday + 1, Week);

        (p.Missed!.Day, p.Missed.Points).ShouldBe((Monday, 50));
        p.Missed.Claimed.ShouldBe([25]);
        rules.CheckVoucher(p, def).ShouldBeNull();
    }

    [Fact]
    public void A_finished_day_is_not_missed_and_leaves_an_older_missed_day_standing()
    {
        var (rules, def, p) = Start();
        rules.Roll(p, def, Monday + 1, Week);   // Monday: nothing done
        p.Missed!.Day.ShouldBe(Monday);
        foreach (var quest in new[] { "quest.a", "quest.b", "quest.c", "quest.d" }) rules.Credit(p, def, quest);
        foreach (var points in new[] { 25, 50, 75, 100 }) rules.Settle(p, voucher: false, points);

        rules.Roll(p, def, Monday + 2, Week);   // Tuesday was finished

        p.Missed!.Day.ShouldBe(Monday, "the most recent missed day is still Monday");
    }

    [Fact]
    public void After_several_days_away_the_missed_day_is_yesterday_with_no_points()
    {
        var (rules, def, p) = Start();
        rules.Credit(p, def, "quest.a");
        rules.Settle(p, voucher: false, 25);

        rules.Roll(p, def, Monday + 4, Week);

        (p.Missed!.Day, p.Missed.Points).ShouldBe((Monday + 3, 0));
        p.Missed.Claimed.ShouldBeEmpty();
    }

    [Fact]
    public void A_voucher_pays_every_milestone_the_missed_day_had_not_claimed_and_no_other()
    {
        var (rules, def, p) = Start();
        rules.Credit(p, def, "quest.a");
        rules.Settle(p, voucher: false, 25);
        rules.Roll(p, def, Monday + 1, Week);

        var rewards = rules.VoucherRewards(p, def);

        // 50, 75 and 100, never the 25 that day had claimed: the day is filled to its maximum and not beyond.
        rewards.Items.ShouldBe([new("item.x", 2), new("item.y", 1)]);
        (rewards.Currency, rewards.BaseExp, rewards.JobExp).ShouldBe((20, 80, 30));
    }

    [Fact]
    public void A_voucher_is_spent_once_per_missed_day()
    {
        var (rules, def, p) = Start();
        rules.Roll(p, def, Monday + 1, Week);
        rules.CheckVoucher(p, def).ShouldBeNull();

        rules.Settle(p, voucher: true, 0);

        p.Vouchers.ShouldBe(1);
        p.Missed.ShouldBeNull();
        rules.CheckVoucher(p, def).ShouldBe(TrackReasons.NoMissedDay, "the day is made up for: a second voucher has nothing to pay");
        rules.VoucherRewards(p, def).Items.ShouldBeEmpty();
        p.Points.ShouldBe(0, "today is not touched");
        p.Claimed.ShouldBeEmpty();
    }

    [Fact]
    public void Without_a_voucher_or_without_catch_up_a_missed_day_cannot_be_made_up()
    {
        var (rules, def, p) = Start();
        rules.Roll(p, def, Monday + 1, Week);
        p.Vouchers = 0;
        rules.CheckVoucher(p, def).ShouldBe(TrackReasons.NoVoucher);

        var plain = Track(catchUp: null);
        var none = TrackRules.Of(new ProgressionState(), plain);
        var plainRules = new TrackRules([plain]);
        plainRules.Roll(none, plain, Monday, Week);
        plainRules.Roll(none, plain, Monday + 1, Week + 1);
        none.Vouchers.ShouldBe(0);
        none.Missed.ShouldBeNull("a track without vouchers remembers no missed day");
        plainRules.CheckVoucher(none, plain).ShouldBe(TrackReasons.NoVoucher);
    }

    [Fact]
    public void A_new_week_grants_up_to_the_cap_once_however_many_weeks_passed()
    {
        var (rules, def, p) = Start(new TrackCatchUpDef { VoucherName = "V", VouchersPerWeek = 2, MaxVouchers = 3 });
        p.Vouchers.ShouldBe(2);
        rules.Roll(p, def, Monday + 1, Week).ShouldBeTrue();
        p.Vouchers.ShouldBe(2, "the same week grants nothing");

        rules.Roll(p, def, Monday + 7, Week + 1);
        p.Vouchers.ShouldBe(3, "2 + 2, cut at the cap of 3");

        p.Vouchers = 0;
        rules.Roll(p, def, Monday + 28, Week + 4);
        p.Vouchers.ShouldBe(2, "three weeks away grant once");
        p.Week.ShouldBe(Week + 4);
    }

    [Fact]
    public void A_day_that_went_backwards_starts_clean()
    {
        var (rules, def, p) = Start();
        rules.Credit(p, def, "quest.a");
        rules.Roll(p, def, Monday - 2, Week);
        (p.Day, p.Points).ShouldBe((Monday - 2, 0));
        p.Missed.ShouldBeNull();
    }

    // ---- what the owner sees ----

    [Fact]
    public void The_record_carries_names_marks_vouchers_and_the_missed_days_points()
    {
        var (rules, def, p) = Start();
        rules.Credit(p, def, "quest.b");
        rules.Settle(p, voucher: false, 25);
        var today = rules.Record(p, def, 123);
        (today.Id, today.Name, today.PointsName, today.Points, today.Max, today.VoucherName, today.Vouchers, today.Missed, today.ResetsAt)
            .ShouldBe(("track.test", "Test", "Points", 25, 100, "Voucher", 2, null, 123));
        today.Entries.Select(e => (e.Quest, e.Points, e.Done)).ShouldBe([("quest.a", 25, false), ("quest.b", 25, true), ("quest.c", 25, false), ("quest.d", 25, false)]);
        today.Milestones.Select(m => (m.Points, m.Name, m.Claimed)).ShouldBe([(25, "One", true), (50, null, false), (75, null, false), (100, null, false)]);

        rules.Roll(p, def, Monday + 1, Week);
        rules.Record(p, def, null).Missed.ShouldBe(25);
    }

    // ---- definitions ----

    [Fact]
    public void A_sound_definition_has_no_problem()
    {
        TrackRules.Problems(Track(TwoAWeek)).ShouldBeEmpty();
        TrackRules.Problems(Track()).ShouldBeEmpty();
    }

    public static TheoryData<string, TrackDef, string> Broken => new()
    {
        { "no name", Track() with { Name = " " }, "name" },
        { "no points name", Track() with { PointsName = "" }, "points_name" },
        { "no entries", Track() with { Entries = [], Milestones = [] }, "entries" },
        { "an entry worth nothing", Track(null, ("quest.a", 0), ("quest.b", 100)), "entries[0].points" },
        { "an entry twice", Track(null, ("quest.a", 50), ("quest.a", 50)), "entries[1].quest_id" },
        { "a milestone out of reach", Track(null, ("quest.a", 25), ("quest.b", 25), ("quest.c", 25)), "milestones[3].points" },
        { "a milestone at nothing", Track() with { Milestones = [new TrackMilestoneDef { Points = 0, Rewards = [new CurrencyReward { Amount = 1 }] }] }, "milestones[0].points" },
        { "two milestones at the same points", Track() with { Milestones = [new TrackMilestoneDef { Points = 25, Rewards = [new CurrencyReward { Amount = 1 }] },
            new TrackMilestoneDef { Points = 25, Rewards = [new CurrencyReward { Amount = 1 }] }] }, "milestones[1].points" },
        { "a milestone that pays nothing", Track() with { Milestones = [new TrackMilestoneDef { Points = 25 }] }, "milestones[0].rewards" },
        { "a status reward", Track() with { Milestones = [new TrackMilestoneDef { Points = 25, Rewards = [new StatusReward { StatusId = "status.x", DurationMs = 1000 }] }] }, "milestones[0].rewards[0].type" },
        { "an item count of zero", Track() with { Milestones = [new TrackMilestoneDef { Points = 25, Rewards = [new ItemReward { ItemId = "item.x", Count = 0 }] }] }, "milestones[0].rewards[0].count" },
        { "a currency amount of zero", Track() with { Milestones = [new TrackMilestoneDef { Points = 25, Rewards = [new CurrencyReward()] }] }, "milestones[0].rewards[0].amount" },
        { "a voucher without a name", Track(new TrackCatchUpDef { VouchersPerWeek = 1, MaxVouchers = 1 }), "catch_up.voucher_name" },
        { "no voucher a week", Track(new TrackCatchUpDef { VoucherName = "V", VouchersPerWeek = 0, MaxVouchers = 1 }), "catch_up.vouchers_per_week" },
        { "a cap below the grant", Track(new TrackCatchUpDef { VoucherName = "V", VouchersPerWeek = 2, MaxVouchers = 1 }), "catch_up.max_vouchers" },
        { "catch-up with nothing to catch up", Track(TwoAWeek) with { Milestones = [] }, "catch_up" },
    };

    [Theory]
    [MemberData(nameof(Broken))]
    public void A_broken_definition_is_reported_at_its_path(string what, TrackDef def, string path)
    {
        TrackRules.Problems(def).Select(p => p.Path).ShouldContain(path, what);
    }
}
