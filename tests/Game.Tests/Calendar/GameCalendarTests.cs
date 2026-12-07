using Game.Shared.Calendar;
using Game.Shared.Definitions;
using Game.Shared.Vocabulary;

namespace Game.Tests.Calendar;

/// <summary>
/// The pure calendar (T-1014): schedules, their next change, the game day and the game week, over hand-written instants. Manila (no daylight saving) is the
/// owner's zone; a Berlin-like table covers the skipped and the repeated local hour.
/// </summary>
public class GameCalendarTests
{
    // ---- local time -------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_local_date_and_time_are_the_zones()
    {
        var calendar = Cal.One(Cal.Window("22:00", "06:00"));

        var local = calendar.LocalAt(Cal.Utc(2026, 12, 31, 16, 5, 6, 7));   // 00:05:06.007 on New Year's Day in Manila

        (local.Year, local.Month, local.Day, local.Hour, local.Minute, local.Second, local.Millisecond).ShouldBe((2027, 1, 1, 0, 5, 6, 7));
        local.Weekday.ShouldBe(Weekdays.IndexOf(Weekdays.Fri));
        local.DayNumber.ShouldBe(CalendarMath.DayNumber(2027, 1, 1));
    }

    // ---- time windows -----------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_window_past_midnight_is_on_from_its_start_to_just_before_its_end()
    {
        var night = Cal.One(Cal.Window("22:00", "06:00"));

        night.On(Cal.Mnl(2026, 12, 7, 21, 59, 59, 999)).ShouldBeFalse();
        night.On(Cal.Mnl(2026, 12, 7, 22)).ShouldBeTrue();                    // from is included
        night.On(Cal.Mnl(2026, 12, 7, 23, 59, 59, 999)).ShouldBeTrue();
        night.On(Cal.Mnl(2026, 12, 8, 0)).ShouldBeTrue();
        night.On(Cal.Mnl(2026, 12, 8, 5, 59, 59, 999)).ShouldBeTrue();
        night.On(Cal.Mnl(2026, 12, 8, 6)).ShouldBeFalse();                    // to is not
        night.On(Cal.Mnl(2026, 12, 8, 12)).ShouldBeFalse();
    }

    [Fact]
    public void A_window_within_a_day_is_on_between_its_bounds()
    {
        var lunch = Cal.One(Cal.Window("12:00", "13:00"));

        lunch.On(Cal.Mnl(2026, 12, 7, 11, 59, 59, 999)).ShouldBeFalse();
        lunch.On(Cal.Mnl(2026, 12, 7, 12)).ShouldBeTrue();
        lunch.On(Cal.Mnl(2026, 12, 7, 12, 59, 59, 999)).ShouldBeTrue();
        lunch.On(Cal.Mnl(2026, 12, 7, 13)).ShouldBeFalse();
    }

    [Fact]
    public void The_next_change_is_the_start_when_off_and_the_end_when_on_to_the_millisecond()
    {
        var night = Cal.One(Cal.Window("22:00", "06:00"));
        var x = night.X();

        night.NextChange(x, Cal.Mnl(2026, 12, 7, 12)).ShouldBe(Cal.Mnl(2026, 12, 7, 22));
        night.NextChange(x, Cal.Mnl(2026, 12, 7, 21, 59, 59, 999)).ShouldBe(Cal.Mnl(2026, 12, 7, 22));
        night.NextChange(x, Cal.Mnl(2026, 12, 7, 22)).ShouldBe(Cal.Mnl(2026, 12, 8, 6));        // midnight in between changes nothing
        night.NextChange(x, Cal.Mnl(2026, 12, 8, 5, 59, 59, 999)).ShouldBe(Cal.Mnl(2026, 12, 8, 6));
        night.NextChange(x, Cal.Mnl(2026, 12, 8, 6)).ShouldBe(Cal.Mnl(2026, 12, 8, 22));
        night.NextChange("schedule.x", Cal.Mnl(2026, 12, 8, 6)).ShouldBe(Cal.Mnl(2026, 12, 8, 22));
        night.NextChange("schedule.unknown", 0).ShouldBe(GameCalendar.Never);
        night.IsActive("schedule.unknown", Cal.Mnl(2026, 12, 7, 23)).ShouldBeFalse();
    }

    // ---- "the night of the 12th" ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_night_on_a_day_of_the_month_is_the_night_that_begins_on_it()
    {
        var night = Cal.One(Cal.Window("22:00", "06:00", days: [12]));
        var x = night.X();

        night.On(Cal.Mnl(2026, 12, 12, 2)).ShouldBeFalse();        // the small hours of the 12th belong to the night of the 11th
        night.On(Cal.Mnl(2026, 12, 12, 21, 59)).ShouldBeFalse();
        night.On(Cal.Mnl(2026, 12, 12, 22)).ShouldBeTrue();
        night.On(Cal.Mnl(2026, 12, 13, 2)).ShouldBeTrue();         // still the night of the 12th
        night.On(Cal.Mnl(2026, 12, 13, 5, 59, 59, 999)).ShouldBeTrue();
        night.On(Cal.Mnl(2026, 12, 13, 6)).ShouldBeFalse();
        night.On(Cal.Mnl(2026, 12, 13, 22)).ShouldBeFalse();       // the night of the 13th is not listed
        night.NextChange(x, Cal.Mnl(2026, 12, 12, 23)).ShouldBe(Cal.Mnl(2026, 12, 13, 6));
        night.NextChange(x, Cal.Mnl(2026, 12, 13, 6)).ShouldBe(Cal.Mnl(2027, 1, 12, 22));
    }

    [Fact]
    public void A_night_on_a_weekday_month_or_date_range_follows_the_same_rule()
    {
        // January 1, 2027 is a Friday.
        var friday = Cal.One(Cal.Window("22:00", "06:00", weekdays: [Weekdays.Fri]));
        friday.On(Cal.Mnl(2027, 1, 1, 2)).ShouldBeFalse();     // Friday's small hours: Thursday's night
        friday.On(Cal.Mnl(2027, 1, 1, 23)).ShouldBeTrue();
        friday.On(Cal.Mnl(2027, 1, 2, 2)).ShouldBeTrue();      // Saturday's small hours: Friday's night

        var december = Cal.One(Cal.Window("22:00", "06:00", months: [12]));
        december.On(Cal.Mnl(2026, 12, 1, 2)).ShouldBeFalse();  // November's last night
        december.On(Cal.Mnl(2027, 1, 1, 2)).ShouldBeTrue();    // December's last night runs into January

        var lastDay = Cal.One(Cal.Window("22:00", "06:00", dateFrom: "12-31", dateTo: "12-31"));
        lastDay.On(Cal.Mnl(2026, 12, 31, 2)).ShouldBeFalse();
        lastDay.On(Cal.Mnl(2027, 1, 1, 5, 59)).ShouldBeTrue();

        // Without a time the date parts are a calendar day, midnight to midnight.
        var twelfth = Cal.One(Cal.Window(days: [12]));
        twelfth.On(Cal.Mnl(2026, 12, 11, 23, 59, 59, 999)).ShouldBeFalse();
        twelfth.On(Cal.Mnl(2026, 12, 12)).ShouldBeTrue();
        twelfth.On(Cal.Mnl(2026, 12, 12, 23, 59, 59, 999)).ShouldBeTrue();
        twelfth.On(Cal.Mnl(2026, 12, 13)).ShouldBeFalse();
    }

    // ---- days of the month --------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_day_the_month_lacks_is_its_last_day()
    {
        var payday = Cal.One(Cal.Window(days: [15, 30]));
        var x = payday.X();

        payday.On(Cal.Mnl(2026, 1, 15, 9)).ShouldBeTrue();
        payday.On(Cal.Mnl(2026, 1, 30, 9)).ShouldBeTrue();
        payday.On(Cal.Mnl(2026, 1, 31, 9)).ShouldBeFalse();     // January has a 30th, so its last day is not one
        payday.On(Cal.Mnl(2026, 2, 27, 9)).ShouldBeFalse();
        payday.On(Cal.Mnl(2026, 2, 28, 9)).ShouldBeTrue();      // February 2026 ends on the 28th
        payday.On(Cal.Mnl(2028, 2, 28, 9)).ShouldBeFalse();     // a leap year: the 29th is the last day
        payday.On(Cal.Mnl(2028, 2, 29, 9)).ShouldBeTrue();
        payday.On(Cal.Mnl(2100, 2, 28, 9)).ShouldBeTrue();      // 2100 is no leap year
        payday.On(Cal.Mnl(2026, 4, 30, 9)).ShouldBeTrue();
        payday.NextChange(x, Cal.Mnl(2026, 2, 16)).ShouldBe(Cal.Mnl(2026, 2, 28));
        payday.NextChange(x, Cal.Mnl(2026, 2, 28)).ShouldBe(Cal.Mnl(2026, 3, 1));
    }

    [Fact]
    public void Thirty_one_is_the_last_day_of_every_month_and_listed_days_are_not_doubled()
    {
        var monthEnd = Cal.One(Cal.Window(days: [31]));
        monthEnd.On(Cal.Mnl(2026, 4, 30)).ShouldBeTrue();
        monthEnd.On(Cal.Mnl(2026, 4, 29)).ShouldBeFalse();
        monthEnd.On(Cal.Mnl(2026, 5, 30)).ShouldBeFalse();
        monthEnd.On(Cal.Mnl(2026, 5, 31)).ShouldBeTrue();
        monthEnd.On(Cal.Mnl(2026, 2, 28)).ShouldBeTrue();

        // The owner's lean days: in a February of 28 days the 29th adds nothing (the 28th is listed), and the 26th stays off.
        var lean = Cal.One(Cal.Window(days: [12, 13, 14, 27, 28, 29]));
        Enumerable.Range(1, 28).Where(d => lean.On(Cal.Mnl(2026, 2, d, 12))).ShouldBe([12, 13, 14, 27, 28]);
        Enumerable.Range(1, 29).Where(d => lean.On(Cal.Mnl(2028, 2, d, 12))).ShouldBe([12, 13, 14, 27, 28, 29]);
        Enumerable.Range(1, 31).Where(d => lean.On(Cal.Mnl(2026, 12, d, 12))).ShouldBe([12, 13, 14, 27, 28, 29]);
    }

    // ---- months, dates, weekdays ----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_month_is_on_from_its_first_midnight_to_its_last_millisecond()
    {
        var december = Cal.One(Cal.Window(months: [12]));
        var x = december.X();

        december.On(Cal.Mnl(2026, 11, 30, 23, 59, 59, 999)).ShouldBeFalse();
        december.On(Cal.Mnl(2026, 12, 1)).ShouldBeTrue();
        december.On(Cal.Mnl(2026, 12, 31, 23, 59, 59, 999)).ShouldBeTrue();
        december.On(Cal.Mnl(2027, 1, 1)).ShouldBeFalse();
        december.NextChange(x, Cal.Mnl(2026, 1, 15, 8)).ShouldBe(Cal.Mnl(2026, 12, 1));
        december.NextChange(x, Cal.Mnl(2026, 12, 7)).ShouldBe(Cal.Mnl(2027, 1, 1));
    }

    [Fact]
    public void A_range_of_dates_includes_both_ends_and_may_run_past_the_year()
    {
        var holidays = Cal.One(Cal.Window(dateFrom: "12-16", dateTo: "01-06"));
        holidays.On(Cal.Mnl(2026, 12, 15, 23, 59)).ShouldBeFalse();
        holidays.On(Cal.Mnl(2026, 12, 16)).ShouldBeTrue();
        holidays.On(Cal.Mnl(2026, 12, 31, 23, 59)).ShouldBeTrue();
        holidays.On(Cal.Mnl(2027, 1, 1)).ShouldBeTrue();
        holidays.On(Cal.Mnl(2027, 1, 6, 23, 59, 59, 999)).ShouldBeTrue();
        holidays.On(Cal.Mnl(2027, 1, 7)).ShouldBeFalse();
        holidays.On(Cal.Mnl(2026, 7, 1)).ShouldBeFalse();
        holidays.NextChange(holidays.X(), Cal.Mnl(2026, 12, 20)).ShouldBe(Cal.Mnl(2027, 1, 7));

        var summer = Cal.One(Cal.Window(dateFrom: "03-15", dateTo: "05-31"));
        summer.On(Cal.Mnl(2026, 3, 14)).ShouldBeFalse();
        summer.On(Cal.Mnl(2026, 3, 15)).ShouldBeTrue();
        summer.On(Cal.Mnl(2026, 5, 31)).ShouldBeTrue();
        summer.On(Cal.Mnl(2026, 6, 1)).ShouldBeFalse();
    }

    [Fact]
    public void February_29_as_a_bound_works_in_years_without_it()
    {
        var until = Cal.One(Cal.Window(dateFrom: "02-01", dateTo: "02-29"));
        until.On(Cal.Mnl(2026, 2, 28)).ShouldBeTrue();
        until.On(Cal.Mnl(2026, 3, 1)).ShouldBeFalse();
        until.On(Cal.Mnl(2028, 2, 29)).ShouldBeTrue();

        var from = Cal.One(Cal.Window(dateFrom: "02-29", dateTo: "03-02"));
        from.On(Cal.Mnl(2026, 2, 28)).ShouldBeFalse();
        from.On(Cal.Mnl(2026, 3, 1)).ShouldBeTrue();
        from.On(Cal.Mnl(2028, 2, 29)).ShouldBeTrue();
    }

    [Fact]
    public void A_leap_day_alone_is_found_eight_years_ahead_and_what_never_changes_says_never()
    {
        var leapDay = Cal.One(Cal.Window(dateFrom: "02-29", dateTo: "02-29"));
        leapDay.NextChange(leapDay.X(), Cal.Mnl(2096, 3, 1)).ShouldBe(Cal.Mnl(2104, 2, 29));   // 2100 has no February 29

        var always = Cal.One(Cal.Window(weekdays: [Weekdays.Mon, Weekdays.Tue, Weekdays.Wed, Weekdays.Thu, Weekdays.Fri, Weekdays.Sat, Weekdays.Sun]));
        always.On(Cal.Mnl(2026, 12, 7)).ShouldBeTrue();
        always.NextChange(always.X(), Cal.Mnl(2026, 12, 7)).ShouldBe(GameCalendar.Never);
    }

    [Fact]
    public void Weekdays_are_the_local_ones()
    {
        var weekend = Cal.One(Cal.Window(weekdays: [Weekdays.Sat, Weekdays.Sun]));

        // December 5, 2026 is a Saturday. 16:00 UTC on Friday is already Saturday in Manila.
        weekend.On(Cal.Utc(2026, 12, 4, 15, 59, 59, 999)).ShouldBeFalse();
        weekend.On(Cal.Utc(2026, 12, 4, 16)).ShouldBeTrue();
        weekend.On(Cal.Mnl(2026, 12, 6, 23, 59, 59, 999)).ShouldBeTrue();
        weekend.On(Cal.Mnl(2026, 12, 7)).ShouldBeFalse();
    }

    [Fact]
    public void Every_part_of_a_window_must_match_and_any_window_is_enough()
    {
        var calendar = Cal.One(
            Cal.Window("09:00", "10:00", weekdays: [Weekdays.Mon], months: [12]),
            Cal.Window(days: [25], months: [12]));

        calendar.On(Cal.Mnl(2026, 12, 7, 9, 30)).ShouldBeTrue();       // a Monday in December, at 9:30
        calendar.On(Cal.Mnl(2026, 12, 7, 10)).ShouldBeFalse();         // the time is over
        calendar.On(Cal.Mnl(2026, 12, 8, 9, 30)).ShouldBeFalse();      // a Tuesday
        calendar.On(Cal.Mnl(2026, 11, 30, 9, 30)).ShouldBeFalse();     // a Monday in November
        calendar.On(Cal.Mnl(2026, 12, 25, 18)).ShouldBeTrue();         // the second window
        calendar.On(Cal.Mnl(2026, 11, 25, 18)).ShouldBeFalse();
    }

    // ---- game day and game week ----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_game_day_changes_at_the_reset_to_the_millisecond()
    {
        var calendar = Cal.One(Cal.Window("22:00", "06:00"));
        var dec7 = CalendarMath.DayNumber(2026, 12, 7);
        var noon = Cal.Utc(2026, 12, 7, 4);   // noon in Manila

        calendar.DailyResetMinute.ShouldBe(720);
        calendar.GameDay(noon - 1).ShouldBe(dec7 - 1);
        calendar.GameDay(noon).ShouldBe(dec7);
        calendar.GameDay(noon + Cal.Day - 1).ShouldBe(dec7);
        calendar.GameDay(noon + Cal.Day).ShouldBe(dec7 + 1);
        calendar.GameDay(Cal.Mnl(2026, 12, 8, 2)).ShouldBe(dec7);            // 2 AM on the 8th is still the game day of the 7th
        calendar.DayStart(dec7).ShouldBe(noon);
        calendar.NextDailyReset(noon - 1).ShouldBe(noon);
        calendar.NextDailyReset(noon).ShouldBe(noon + Cal.Day);
        calendar.NextDailyReset(noon + 5 * Cal.Hour).ShouldBe(noon + Cal.Day);
    }

    [Fact]
    public void A_midnight_reset_in_UTC_makes_the_game_day_the_date()
    {
        var calendar = GameCalendar.Create(new CalendarBalanceDef(), TimeZoneTable.Utc, []);

        calendar.GameDay(Cal.Utc(2026, 12, 7) - 1).ShouldBe(CalendarMath.DayNumber(2026, 12, 6));
        calendar.GameDay(Cal.Utc(2026, 12, 7)).ShouldBe(CalendarMath.DayNumber(2026, 12, 7));
        calendar.GameDay(0).ShouldBe(0);
        calendar.ScheduleCount.ShouldBe(0);
    }

    [Fact]
    public void The_game_week_changes_with_the_first_reset_of_the_week_start()
    {
        var calendar = Cal.One(Cal.Window("22:00", "06:00"));
        var mondayNoon = Cal.Mnl(2026, 12, 7, 12);   // December 7, 2026 is a Monday
        var week = calendar.GameWeek(mondayNoon);

        calendar.WeekStartsWeekday.ShouldBe(0);
        calendar.GameWeek(mondayNoon - 1).ShouldBe(week - 1);                // Monday morning is still last week
        calendar.GameWeek(Cal.Mnl(2026, 12, 7, 0)).ShouldBe(week - 1);
        calendar.GameWeek(mondayNoon + 7 * Cal.Day - 1).ShouldBe(week);
        calendar.GameWeek(mondayNoon + 7 * Cal.Day).ShouldBe(week + 1);
        calendar.NextWeeklyReset(mondayNoon - 1).ShouldBe(mondayNoon);
        calendar.NextWeeklyReset(mondayNoon).ShouldBe(mondayNoon + 7 * Cal.Day);
        calendar.NextWeeklyReset(Cal.Mnl(2026, 12, 10, 15)).ShouldBe(mondayNoon + 7 * Cal.Day);
        calendar.WeekOf(calendar.GameDay(mondayNoon)).ShouldBe(week);
    }

    [Theory]
    [InlineData(Weekdays.Sun, 2026, 12, 6)]
    [InlineData(Weekdays.Wed, 2026, 12, 9)]
    [InlineData(Weekdays.Sat, 2026, 12, 12)]
    public void Any_weekday_may_start_the_week(string weekStarts, int year, int month, int day)
    {
        var calendar = GameCalendar.Create(Cal.Settings("05:30", weekStarts), Cal.Manila, []);
        var start = Cal.Mnl(year, month, day, 5, 30);

        calendar.GameWeek(start).ShouldBe(calendar.GameWeek(start - 1) + 1);
        for (var d = 1; d < 7; d++) calendar.GameWeek(start + d * Cal.Day).ShouldBe(calendar.GameWeek(start), $"day {d} of the week");
        calendar.GameWeek(start + 7 * Cal.Day).ShouldBe(calendar.GameWeek(start) + 1);
        calendar.NextWeeklyReset(start + 3 * Cal.Day).ShouldBe(start + 7 * Cal.Day);
    }

    // ---- a zone with daylight saving ---------------------------------------------------------------------------------------------------------------

    private static GameCalendar InBerlin(string reset, params ScheduleWindowDef[] windows) =>
        GameCalendar.Create(new CalendarBalanceDef { Timezone = "Europe/Berlin", DailyReset = reset }, Cal.Berlin, [Cal.Schedule("schedule.x", windows)]);

    [Fact]
    public void A_skipped_hour_does_not_happen_and_a_night_over_it_is_an_hour_shorter()
    {
        var skipped = InBerlin("00:00", Cal.Window("02:00", "03:00"));
        var x = skipped.X();
        // March 28: 02:00 to 03:00 local is 01:00 to 02:00 UTC. March 29: the clock jumps from 02:00 to 03:00, so the hour is never shown.
        skipped.On(Cal.Utc(2026, 3, 28, 1, 30)).ShouldBeTrue();
        for (var at = Cal.Utc(2026, 3, 29); at < Cal.Utc(2026, 3, 29, 12); at += Cal.Minute) skipped.On(at).ShouldBeFalse();
        skipped.NextChange(x, Cal.Utc(2026, 3, 28, 2)).ShouldBe(Cal.Utc(2026, 3, 30, 0));   // next on March 30 at 02:00 summer time
        skipped.LocalAt(Cal.SpringJump - 1).Hour.ShouldBe(1);
        skipped.LocalAt(Cal.SpringJump).Hour.ShouldBe(3);

        var night = InBerlin("00:00", Cal.Window("22:00", "06:00"));
        var start = Cal.Utc(2026, 3, 28, 21);                                    // 22:00 winter time
        night.NextChange(x, start - 1).ShouldBe(start);
        night.NextChange(x, start).ShouldBe(Cal.Utc(2026, 3, 29, 4));            // 06:00 summer time: seven hours later
        night.On(Cal.SpringJump).ShouldBeTrue();
    }

    [Fact]
    public void A_repeated_hour_counts_both_times_and_a_night_over_it_is_an_hour_longer()
    {
        var repeated = InBerlin("00:00", Cal.Window("02:00", "03:00"));
        var x = repeated.X();
        // October 25: 02:00 to 03:00 is shown twice, from 00:00 to 02:00 UTC.
        repeated.On(Cal.Utc(2026, 10, 24, 23, 59, 59, 999)).ShouldBeFalse();
        repeated.On(Cal.Utc(2026, 10, 25, 0)).ShouldBeTrue();
        repeated.On(Cal.AutumnFall - 1).ShouldBeTrue();
        repeated.On(Cal.AutumnFall).ShouldBeTrue();                               // 02:00 again
        repeated.On(Cal.Utc(2026, 10, 25, 1, 59, 59, 999)).ShouldBeTrue();
        repeated.On(Cal.Utc(2026, 10, 25, 2)).ShouldBeFalse();
        repeated.NextChange(x, Cal.Utc(2026, 10, 24, 12)).ShouldBe(Cal.Utc(2026, 10, 25, 0));
        repeated.NextChange(x, Cal.Utc(2026, 10, 25, 0)).ShouldBe(Cal.Utc(2026, 10, 25, 2));   // two hours on

        // 02:30 to 02:45 is on twice, with a gap between: every edge is found.
        var slice = InBerlin("00:00", Cal.Window("02:30", "02:45"));
        slice.NextChange(x, Cal.Utc(2026, 10, 25, 0)).ShouldBe(Cal.Utc(2026, 10, 25, 0, 30));
        slice.NextChange(x, Cal.Utc(2026, 10, 25, 0, 30)).ShouldBe(Cal.Utc(2026, 10, 25, 0, 45));
        slice.NextChange(x, Cal.Utc(2026, 10, 25, 0, 45)).ShouldBe(Cal.Utc(2026, 10, 25, 1, 30));
        slice.NextChange(x, Cal.Utc(2026, 10, 25, 1, 30)).ShouldBe(Cal.Utc(2026, 10, 25, 1, 45));

        var night = InBerlin("00:00", Cal.Window("22:00", "06:00"));
        night.NextChange(x, Cal.Utc(2026, 10, 24, 20)).ShouldBe(Cal.Utc(2026, 10, 25, 5));     // 22:00 summer time to 06:00 winter time: nine hours
    }

    [Fact]
    public void A_window_that_ends_in_the_repeated_hour_ends_and_comes_back_with_the_clock()
    {
        // 01:00 to 02:30: on from 23:00 UTC to 00:30 UTC, then the clock goes back to 02:00 at 01:00 UTC and it is on again until 02:30 the second time.
        var calendar = InBerlin("00:00", Cal.Window("01:00", "02:30"));
        var x = calendar.X();

        calendar.NextChange(x, Cal.Utc(2026, 10, 24, 23)).ShouldBe(Cal.Utc(2026, 10, 25, 0, 30));
        calendar.NextChange(x, Cal.Utc(2026, 10, 25, 0, 30)).ShouldBe(Cal.AutumnFall);            // a change at the transition itself
        calendar.NextChange(x, Cal.AutumnFall).ShouldBe(Cal.Utc(2026, 10, 25, 1, 30));
    }

    [Fact]
    public void A_reset_in_a_skipped_hour_happens_at_the_jump_and_one_in_a_repeated_hour_happens_once()
    {
        var calendar = InBerlin("02:30", Cal.Window(months: [1]));
        var mar29 = CalendarMath.DayNumber(2026, 3, 29);
        var oct25 = CalendarMath.DayNumber(2026, 10, 25);

        // Spring: 02:30 is never shown, so the day begins when the clock jumps to 03:00.
        calendar.DayStart(mar29).ShouldBe(Cal.SpringJump);
        calendar.GameDay(Cal.SpringJump - 1).ShouldBe(mar29 - 1);
        calendar.GameDay(Cal.SpringJump).ShouldBe(mar29);
        calendar.NextDailyReset(Cal.SpringJump - 1).ShouldBe(Cal.SpringJump);
        calendar.NextDailyReset(Cal.SpringJump).ShouldBe(Cal.Utc(2026, 3, 30, 0, 30));                   // 02:30 summer time
        (calendar.DayStart(mar29) - calendar.DayStart(mar29 - 1)).ShouldBe(Cal.Day - 30 * Cal.Minute);   // that game day lost half an hour

        // Autumn: 02:30 is shown twice; the day begins the first time and does not begin again, nor go back, the second time.
        var first = Cal.Utc(2026, 10, 25, 0, 30);
        calendar.DayStart(oct25).ShouldBe(first);
        calendar.GameDay(first - 1).ShouldBe(oct25 - 1);
        calendar.GameDay(first).ShouldBe(oct25);
        calendar.GameDay(Cal.AutumnFall).ShouldBe(oct25);            // the clock reads 02:00 again: still the new day
        calendar.GameDay(Cal.AutumnFall + 30 * Cal.Minute).ShouldBe(oct25);
        calendar.NextDailyReset(first).ShouldBe(Cal.Utc(2026, 10, 26, 1, 30));
        var last = long.MinValue;
        for (var at = Cal.Utc(2026, 10, 24); at < Cal.Utc(2026, 10, 27); at += Cal.Minute)
        {
            var day = calendar.GameDay(at);
            day.ShouldBeGreaterThanOrEqualTo(last);
            last = day;
        }
    }

    [Fact]
    public void A_midnight_reset_where_the_clock_falls_back_over_midnight_keeps_the_new_day()
    {
        // A zone that goes from +1 to 0 at 23:30 UTC: the local clock reads 00:30 on the 2nd, then 23:30 on the 1st again.
        var fall = Cal.Utc(2026, 5, 1, 23, 30);
        var zone = new TimeZoneTable("Test/Midnight", (int)Cal.Hour, [fall], [0]);
        var calendar = GameCalendar.Create(new CalendarBalanceDef(), zone, []);
        var may2 = CalendarMath.DayNumber(2026, 5, 2);
        var midnight = Cal.Utc(2026, 5, 1, 23);                      // local midnight, the first time

        calendar.GameDay(midnight - 1).ShouldBe(may2 - 1);
        calendar.GameDay(midnight).ShouldBe(may2);
        calendar.LocalAt(fall).Day.ShouldBe(1);                      // the clock is back on the 1st
        calendar.GameDay(fall).ShouldBe(may2);                       // the game day is not
        calendar.GameDay(fall + 29 * Cal.Minute).ShouldBe(may2);
        calendar.NextDailyReset(fall).ShouldBe(Cal.Utc(2026, 5, 3));
    }

    // ---- the next change against a plain scan --------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_next_change_agrees_with_a_minute_by_minute_scan_across_both_transitions()
    {
        ScheduleWindowDef[][] cases =
        [
            [Cal.Window("22:00", "06:00")],
            [Cal.Window("01:30", "02:15")],
            [Cal.Window("02:15", "03:20"), Cal.Window("23:30", "00:10", weekdays: [Weekdays.Sat])],
            [Cal.Window(days: [29, 30]), Cal.Window("02:00", "02:30", months: [10])],
            [Cal.Window("00:00", "02:00", dateFrom: "03-29", dateTo: "03-29"), Cal.Window("03:00", "04:00", weekdays: [Weekdays.Sun])],
        ];
        foreach (var (from, to) in new[] { (Cal.Utc(2026, 3, 27), Cal.Utc(2026, 3, 31)), (Cal.Utc(2026, 10, 23), Cal.Utc(2026, 10, 27)) })
            foreach (var windows in cases)
            {
                var calendar = InBerlin("00:00", windows);
                var x = calendar.X();
                var expected = new List<long>();
                for (var at = from + Cal.Minute; at <= to; at += Cal.Minute)
                    if (calendar.IsActive(x, at) != calendar.IsActive(x, at - Cal.Minute)) expected.Add(at);

                var found = new List<long>();
                for (var at = calendar.NextChange(x, from); at <= to; at = calendar.NextChange(x, at)) found.Add(at);

                found.ShouldBe(expected);
                foreach (var edge in found) calendar.IsActive(x, edge).ShouldNotBe(calendar.IsActive(x, edge - 1));   // each is exact to the millisecond
            }
    }

    // ---- cost and construction ------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void No_query_allocates()
    {
        var calendar = GameCalendar.Create(new CalendarBalanceDef { Timezone = "Europe/Berlin", DailyReset = "02:30" }, Cal.Berlin,
        [
            Cal.Schedule("schedule.x", Cal.Window("22:00", "06:00", days: [12, 30]), Cal.Window(months: [12], weekdays: [Weekdays.Mon])),
            Cal.Schedule("schedule.y", Cal.Window(dateFrom: "12-16", dateTo: "01-06")),
        ]);
        var at = Cal.Utc(2026, 3, 28, 22);
        long sink = 0;

        var bytes = AllocationProbe.MinAllocatedBytes(() =>
        {
            for (var i = 0; i < 200; i++)
            {
                var now = at + i * 7 * Cal.Minute;
                var local = calendar.LocalAt(now);
                sink += local.Day + local.Weekday + calendar.GameDay(now) + calendar.GameWeek(now) + calendar.NextDailyReset(now) + calendar.NextWeeklyReset(now);
                if (calendar.IsActive("schedule.x", now) || calendar.IsActive(1, now)) sink++;
                sink += calendar.NextChange(0, now) + calendar.NextChange("schedule.y", now);
            }
        });

        bytes.ShouldBe(0);
        sink.ShouldNotBe(0);
    }

    [Fact]
    public void Schedules_are_kept_in_id_order_and_found_by_id()
    {
        var calendar = GameCalendar.Create(Cal.Settings(), Cal.Manila,
            [Cal.Schedule("schedule.night", Cal.Window("22:00", "06:00")), Cal.Schedule("schedule.december", Cal.Window(months: [12]))]);

        calendar.ScheduleCount.ShouldBe(2);
        (calendar.ScheduleId(0), calendar.ScheduleId(1)).ShouldBe(("schedule.december", "schedule.night"));
        calendar.TryFind("schedule.night", out var index).ShouldBeTrue();
        index.ShouldBe(1);
        calendar.TryFind("schedule.none", out _).ShouldBeFalse();
        calendar.TryFind(null!, out _).ShouldBeFalse();
        calendar.Zone.Id.ShouldBe("Asia/Manila");
        GameCalendar.Empty.ScheduleCount.ShouldBe(0);
    }

    [Fact]
    public void A_calendar_is_not_made_from_settings_or_schedules_with_a_problem()
    {
        Should.Throw<ArgumentException>(() => GameCalendar.Create(Cal.Settings(reset: "noon"), Cal.Manila, [])).Message.ShouldContain("calendar.daily_reset");
        Should.Throw<ArgumentException>(() => GameCalendar.Create(Cal.Settings(weekStarts: "monday"), Cal.Manila, [])).Message.ShouldContain("calendar.week_starts");
        Should.Throw<ArgumentException>(() => Cal.One()).Message.ShouldContain("schedule.x windows");
        Should.Throw<ArgumentException>(() => Cal.One(Cal.Window("22:00", "22:00"))).Message.ShouldContain("windows[0].time");
        Should.Throw<ArgumentException>(() => GameCalendar.Create(Cal.Settings(), Cal.Manila,
            [Cal.Schedule("schedule.a", Cal.Window(months: [1])), Cal.Schedule("schedule.a", Cal.Window(months: [2]))])).Message.ShouldContain("schedule.a");
    }
}
