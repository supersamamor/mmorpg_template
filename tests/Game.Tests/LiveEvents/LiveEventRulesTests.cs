using Game.Client.Core.Events;
using Game.Shared.Definitions;
using Game.Shared.LiveEvents;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Tests.LiveEvents;

/// <summary>The pure rules of live events (T-1015): the bonus arithmetic, how bonuses add up to the cap, and what a definition must hold.</summary>
public class LiveEventRulesTests
{
    public static LiveEventDef Event(string id, string schedule, params (string Kind, int Percent)[] bonuses) => new()
    {
        Id = id, ScheduleId = schedule, Name = id, Bonuses = bonuses.Select(b => new LiveEventBonusDef { Kind = b.Kind, Percent = b.Percent }).ToArray(),
    };

    [Theory]
    [InlineData(100, 20, 120)]
    [InlineData(7, 20, 8)]          // 8.4, rounded down
    [InlineData(4, 20, 4)]          // 4.8: less than one more
    [InlineData(5, 20, 6)]
    [InlineData(40, 20, 48)]
    [InlineData(25, 20, 30)]
    [InlineData(150, 20, 180)]
    [InlineData(1, 100, 2)]
    [InlineData(10, 1000, 110)]
    [InlineData(0, 20, 0)]
    [InlineData(-5, 20, -5)]        // nothing to raise
    [InlineData(123456789, 0, 123456789)]
    [InlineData(123456789, -10, 123456789)]   // a bonus never lowers
    public void A_bonus_adds_its_percent_rounded_down_and_nothing_at_zero(long amount, int percent, long expected) =>
        LiveEventRules.Apply(amount, percent).ShouldBe(expected);

    [Fact]
    public void A_bonus_on_a_huge_amount_stops_at_the_largest_number_instead_of_wrapping()
    {
        LiveEventRules.Apply(long.MaxValue, 20).ShouldBe(long.MaxValue);
        LiveEventRules.Apply(long.MaxValue / 2, LiveEventRules.MaxPercent).ShouldBe(long.MaxValue);
        LiveEventRules.Apply(long.MaxValue - 10, 1).ShouldBe(long.MaxValue);
        LiveEventRules.Apply(1_000_000_000_000_000_000, 20).ShouldBe(1_200_000_000_000_000_000);
    }

    [Fact]
    public void A_drop_chance_is_raised_by_its_percent_never_above_one_and_untouched_at_zero()
    {
        LiveEventRules.ApplyChance(0.5, 20).ShouldBe(0.6, 1e-12);
        LiveEventRules.ApplyChance(0.5, 100).ShouldBe(1.0);
        LiveEventRules.ApplyChance(0.9, 50).ShouldBe(1.0);
        LiveEventRules.ApplyChance(0, 1000).ShouldBe(0);
        foreach (var chance in new[] { 0.0, 0.01, 1.0 / 3, 0.45, 0.999999, 1.0 })
            BitConverter.DoubleToInt64Bits(LiveEventRules.ApplyChance(chance, 0)).ShouldBe(BitConverter.DoubleToInt64Bits(chance));   // the same bits: the same rolls as before
    }

    [Fact]
    public void Bonuses_of_the_events_that_are_on_add_up_per_kind_and_are_cut_at_the_cap()
    {
        var night = Event("event.a", "schedule.a", (BonusKinds.Exp, 20), (BonusKinds.Currency, 20));
        var surge = Event("event.b", "schedule.b", (BonusKinds.Exp, 50), (BonusKinds.DropRate, 30));
        var third = Event("event.c", "schedule.c", (BonusKinds.Exp, 70));
        int[] Sum(int cap, params LiveEventDef[] events)
        {
            var sums = new int[BonusKinds.All.Count];
            foreach (var e in events) LiveEventRules.Add(e, sums, cap);
            return sums;
        }

        // exp, job_exp, currency, drop_rate, affinity
        Sum(100, night).ShouldBe([20, 0, 20, 0, 0]);
        Sum(100, night, surge).ShouldBe([70, 0, 20, 30, 0]);
        Sum(100, night, surge, third).ShouldBe([100, 0, 20, 30, 0]);       // 140, cut
        Sum(100, third, surge, night).ShouldBe([100, 0, 20, 30, 0]);       // in any order
        Sum(200, night, surge, third).ShouldBe([140, 0, 20, 30, 0]);
        Sum(25, night, surge).ShouldBe([25, 0, 20, 25, 0]);
        Sum(0, night, surge).ShouldBe([0, 0, 0, 0, 0]);                    // the C# default: no bonus counts
        Sum(100).ShouldBe([0, 0, 0, 0, 0]);
    }

    [Fact]
    public void Bonus_kinds_have_a_place_each_and_an_unknown_one_none()
    {
        BonusKinds.All.Ordered.Select(BonusKinds.IndexOf).ShouldBe([0, 1, 2, 3, 4]);
        BonusKinds.IndexOf("gold").ShouldBe(-1);
    }

    [Fact]
    public void A_good_definition_has_no_problem()
    {
        var def = Event("event.ok", "schedule.x", (BonusKinds.Exp, 1), (BonusKinds.Affinity, LiveEventRules.MaxPercent)) with
        {
            StartAnnouncement = new string('a', LiveEventRules.MaxAnnouncementLength), EndAnnouncement = "Over.",
        };

        LiveEventRules.Problems(def).ShouldBeEmpty();
        LiveEventRules.Problems(Event("event.none", "schedule.x")).ShouldBeEmpty("an event may give no bonus: it may only open quests and shops");
    }

    [Fact]
    public void Every_mistake_in_a_definition_is_named_with_its_path()
    {
        var def = new LiveEventDef
        {
            Id = "event.bad", ScheduleId = "schedule.x", Name = " ",
            Bonuses =
            [
                new() { Kind = BonusKinds.Exp, Percent = 20 }, new() { Kind = BonusKinds.Exp, Percent = 10 }, new() { Kind = "gold", Percent = 5 },
                new() { Kind = BonusKinds.Currency, Percent = 0 }, new() { Kind = BonusKinds.DropRate, Percent = LiveEventRules.MaxPercent + 1 },
            ],
            StartAnnouncement = new string('a', LiveEventRules.MaxAnnouncementLength + 1), EndAnnouncement = "two\nlines",
        };

        LiveEventRules.Problems(def).Select(p => p.Path).ShouldBe(
            ["name", "bonuses[1].kind", "bonuses[2].kind", "bonuses[3].percent", "bonuses[4].percent", "start_announcement", "end_announcement"]);
        LiveEventRules.Problems(def with { Name = "x", Bonuses = [], StartAnnouncement = "", EndAnnouncement = null }).Select(p => p.Path).ShouldBe(["start_announcement"]);
    }

    // ---- the client's side: it shows, it computes nothing ----------------------------------------------------------------------------------------

    [Fact]
    public void The_clients_book_keeps_the_servers_list_and_names_only_the_events_that_were_on_at_login()
    {
        var book = new EventBook();
        var found = new List<ActiveEventRecord>();
        var night = new ActiveEventRecord("event.night", "Night Differential", "More EXP.", 1_000_000);
        var surge = new ActiveEventRecord("event.surge", "Side-Hustle Surge", null, null);
        book.Known.ShouldBeFalse();

        book.Apply(new EventsMessage([night]), found);
        found.ShouldBe([night]);                       // on before the login: nobody announced it to this player
        book.Active.ShouldBe([night]);
        var version = book.Version;

        book.Apply(new EventsMessage([night]), found); // the same list again (a warp's fresh view)
        found.ShouldBeEmpty();
        book.Version.ShouldBe(version, "nothing to redraw");

        book.Apply(new EventsMessage([night, surge]), found);
        found.ShouldBeEmpty("the server announces a start itself");
        book.Active.ShouldBe([night, surge]);
        book.Version.ShouldBeGreaterThan(version);

        book.Apply(new EventsMessage([]), found);
        book.Active.ShouldBeEmpty();
        book.Known.ShouldBeTrue();

        // The time left is the server's: its end less its own time, less what passed here since the list came. The device's date is never read.
        book.Apply(new EventsMessage([night, surge], 400_000), found, wallNow: 5_000);
        book.SecondsLeft(night, 5_000).ShouldBe(600);          // (1,000,000 - 400,000) ms
        book.SecondsLeft(night, 5_090).ShouldBe(510);          // ninety seconds later on this device
        book.SecondsLeft(night, 4_000).ShouldBe(600, "a clock that went back counts nothing");
        book.SecondsLeft(surge, 5_000).ShouldBeNull("no end known");
        book.Apply(new EventsMessage([night, surge]), found, wallNow: 6_000);   // a server that sends no time
        book.SecondsLeft(night, 6_000).ShouldBeNull();

        book.Reset();                                  // a new login
        book.Known.ShouldBeFalse();
        book.Apply(new EventsMessage([]), found);
        found.ShouldBeEmpty();
        book.Known.ShouldBeTrue();
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData(0.0, "")]
    [InlineData(-5.0, "")]
    [InlineData(1.0, "1m")]
    [InlineData(60.0, "1m")]
    [InlineData(61.0, "2m")]
    [InlineData(3599.0, "60m")]
    [InlineData(3600.0, "1h")]
    [InlineData(3601.0, "2h")]
    [InlineData(28800.0, "8h")]
    [InlineData(86400.0, "1d")]
    [InlineData(86401.0, "2d")]
    [InlineData(2592000.0, "30d")]
    public void The_time_an_event_has_left_is_its_largest_whole_unit_rounded_up(double? seconds, string text) =>
        Game.Client.Core.UiText.EventLeft(seconds).ShouldBe(text);

    [Fact]
    public void The_log_line_of_an_event_that_was_on_at_login_names_it_and_says_what_it_gives()
    {
        Game.Client.Core.UiText.EventOn("Night Differential", "More EXP.").ShouldBe("Event on now: Night Differential. More EXP.");
        Game.Client.Core.UiText.EventOn("Plain", null).ShouldBe("Event on now: Plain");
    }
}
