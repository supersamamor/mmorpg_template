using Game.Shared.Calendar;
using Game.Shared.Definitions;
using Game.Shared.Vocabulary;

namespace Game.Tests.Calendar;

/// <summary>The calendar's arithmetic, its two text forms, the time zone table and the load rules (T-1014).</summary>
public class CalendarMathTests
{
    [Fact]
    public void Day_numbers_and_dates_agree_with_the_framework_over_three_centuries()
    {
        var epoch = new DateTime(1970, 1, 1);
        for (var date = new DateTime(1899, 12, 25); date.Year < 2201; date = date.AddDays(7))
        {
            var number = (long)(date - epoch).TotalDays;
            CalendarMath.DayNumber(date.Year, date.Month, date.Day).ShouldBe(number);
            CalendarMath.Date(number, out var year, out var month, out var day);
            (year, month, day).ShouldBe((date.Year, date.Month, date.Day));
            CalendarMath.Weekday(number).ShouldBe(((int)date.DayOfWeek + 6) % 7, date.ToString("yyyy-MM-dd"));
            CalendarMath.DaysInMonth(date.Year, date.Month).ShouldBe(DateTime.DaysInMonth(date.Year, date.Month));
        }
    }

    [Fact]
    public void Leap_years_follow_the_Gregorian_rule()
    {
        (CalendarMath.IsLeapYear(2024), CalendarMath.IsLeapYear(2026), CalendarMath.IsLeapYear(2100), CalendarMath.IsLeapYear(2000)).ShouldBe((true, false, false, true));
        (CalendarMath.DaysInMonth(2028, 2), CalendarMath.DaysInMonth(2026, 2), CalendarMath.DaysInMonth(2100, 2)).ShouldBe((29, 28, 28));
    }

    [Theory]
    [InlineData("00:00", 0)]
    [InlineData("12:00", 720)]
    [InlineData("22:05", 1325)]
    [InlineData("23:59", 1439)]
    public void A_time_of_day_is_two_digits_a_colon_and_two_digits(string text, int minute)
    {
        CalendarMath.TryParseTimeOfDay(text, out var parsed).ShouldBeTrue();
        parsed.ShouldBe(minute);
    }

    [Theory]
    [InlineData("24:00")]
    [InlineData("12:60")]
    [InlineData("9:00")]
    [InlineData("09:0")]
    [InlineData("0900")]
    [InlineData("09-00")]
    [InlineData("10 PM")]
    [InlineData("-1:00")]
    [InlineData("12:00:00")]
    [InlineData(" 12:00")]
    [InlineData("")]
    [InlineData(null)]
    public void Anything_else_is_not_a_time_of_day(string? text) => CalendarMath.TryParseTimeOfDay(text, out _).ShouldBeFalse();

    [Theory]
    [InlineData("01-01", 1, 1)]
    [InlineData("02-29", 2, 29)]
    [InlineData("12-31", 12, 31)]
    public void A_day_of_the_year_is_month_and_day(string text, int month, int day)
    {
        CalendarMath.TryParseMonthDay(text, out var m, out var d).ShouldBeTrue();
        (m, d).ShouldBe((month, day));
    }

    [Theory]
    [InlineData("02-30")]
    [InlineData("04-31")]
    [InlineData("13-01")]
    [InlineData("00-10")]
    [InlineData("12-00")]
    [InlineData("12/01")]
    [InlineData("1-1")]
    [InlineData("2026-12-01")]
    [InlineData(null)]
    public void Anything_else_is_not_a_day_of_the_year(string? text) => CalendarMath.TryParseMonthDay(text, out _, out _).ShouldBeFalse();
}

public class TimeZoneTableTests
{
    [Fact]
    public void The_offset_changes_exactly_at_a_transition()
    {
        Cal.Berlin.OffsetAt(Cal.SpringJump - 1).ShouldBe((int)Cal.Hour);
        Cal.Berlin.OffsetAt(Cal.SpringJump).ShouldBe((int)(2 * Cal.Hour));
        Cal.Berlin.OffsetAt(Cal.AutumnFall - 1).ShouldBe((int)(2 * Cal.Hour));
        Cal.Berlin.OffsetAt(Cal.AutumnFall).ShouldBe((int)Cal.Hour);
        Cal.Berlin.OffsetAt(0).ShouldBe((int)Cal.Hour);                        // before the first transition: the base offset
        Cal.Berlin.OffsetAt(Cal.Utc(2150, 7, 1)).ShouldBe((int)Cal.Hour);      // after the last: its offset for ever
        TimeZoneTable.Utc.OffsetAt(Cal.Utc(2026, 7, 1)).ShouldBe(0);
        (Cal.Berlin.TransitionCount, Cal.Berlin.TransitionAt(0), Cal.Berlin.BaseOffsetMs).ShouldBe((2, Cal.SpringJump, (int)Cal.Hour));
    }

    [Fact]
    public void A_local_time_is_first_reached_at_the_jump_when_skipped_and_the_first_time_when_repeated()
    {
        // An ordinary local time: one instant.
        Cal.Berlin.FirstInstantAtOrAfterLocal(Cal.Utc(2026, 6, 1, 12)).ShouldBe(Cal.Utc(2026, 6, 1, 10));
        Cal.Berlin.FirstInstantAtOrAfterLocal(Cal.Utc(2026, 1, 1, 12)).ShouldBe(Cal.Utc(2026, 1, 1, 11));
        // 02:30 on March 29 is never shown: the clock first reads 02:30 or later at the jump (when it reads 03:00).
        Cal.Berlin.FirstInstantAtOrAfterLocal(Cal.Utc(2026, 3, 29, 2, 30)).ShouldBe(Cal.SpringJump);
        Cal.Berlin.FirstInstantAtOrAfterLocal(Cal.Utc(2026, 3, 29, 1, 59, 59, 999)).ShouldBe(Cal.SpringJump - 1);
        Cal.Berlin.FirstInstantAtOrAfterLocal(Cal.Utc(2026, 3, 29, 3)).ShouldBe(Cal.SpringJump);
        // 02:30 on October 25 is shown twice: the first time counts (still on summer time).
        Cal.Berlin.FirstInstantAtOrAfterLocal(Cal.Utc(2026, 10, 25, 2, 30)).ShouldBe(Cal.Utc(2026, 10, 25, 0, 30));
        Cal.Berlin.FirstInstantAtOrAfterLocal(Cal.Utc(2026, 10, 25, 3)).ShouldBe(Cal.Utc(2026, 10, 25, 2));
    }

    [Fact]
    public void A_table_out_of_order_or_with_an_impossible_offset_is_refused()
    {
        Should.Throw<ArgumentException>(() => new TimeZoneTable("x", 0, [10, 10], [0, 0]));
        Should.Throw<ArgumentException>(() => new TimeZoneTable("x", 0, [10, 5], [0, 0]));
        Should.Throw<ArgumentException>(() => new TimeZoneTable("x", 0, [10], [0, 0]));
        Should.Throw<ArgumentException>(() => TimeZoneTable.Fixed("x", TimeZoneTable.MaxOffsetMs + 1));
    }
}

public class CalendarRulesTests
{
    private static string[] Paths(ScheduleDef schedule) => CalendarRules.Problems(schedule).Select(p => p.Path).ToArray();

    [Fact]
    public void A_good_schedule_and_the_neutral_settings_have_no_problem()
    {
        CalendarRules.Problems(Cal.Schedule("schedule.x", Cal.Window("22:00", "06:00", [Weekdays.Fri], [1, 31], [1, 12], "02-29", "12-31"))).ShouldBeEmpty();
        var neutral = new CalendarBalanceDef();
        CalendarRules.Problems(neutral).ShouldBeEmpty();
        (neutral.Timezone, neutral.DailyReset, neutral.WeekStarts, neutral.CheckIntervalMs).ShouldBe(("UTC", "00:00", "mon", 1000));
    }

    [Fact]
    public void Each_bad_part_of_a_schedule_is_reported_at_its_path()
    {
        Paths(Cal.Schedule("schedule.x")).ShouldBe(["windows"]);
        Paths(Cal.Schedule("schedule.x", Cal.Window())).ShouldBe(["windows[0]"]);
        Paths(Cal.Schedule("schedule.x", Cal.Window(months: [12]), Cal.Window("25:00", "6am"))).ShouldBe(["windows[1].time.from", "windows[1].time.to"]);
        Paths(Cal.Schedule("schedule.x", Cal.Window("06:00", "06:00"))).ShouldBe(["windows[0].time"]);
        Paths(Cal.Schedule("schedule.x", Cal.Window(dateFrom: "02-30", dateTo: "13-01"))).ShouldBe(["windows[0].dates.from", "windows[0].dates.to"]);
        Paths(Cal.Schedule("schedule.x", Cal.Window(weekdays: [Weekdays.Mon, "monday", Weekdays.Mon]))).ShouldBe(["windows[0].weekdays[1]", "windows[0].weekdays[2]"]);
        Paths(Cal.Schedule("schedule.x", Cal.Window(days: [0, 15, 32, 15]))).ShouldBe(["windows[0].days_of_month[0]", "windows[0].days_of_month[2]", "windows[0].days_of_month[3]"]);
        Paths(Cal.Schedule("schedule.x", Cal.Window(months: [0, 13, 12, 12]))).ShouldBe(["windows[0].months[0]", "windows[0].months[1]", "windows[0].months[3]"]);
    }

    [Fact]
    public void Each_bad_calendar_setting_is_reported_at_its_path()
    {
        var problems = CalendarRules.Problems(new CalendarBalanceDef { Timezone = " ", DailyReset = "12", WeekStarts = "Mon", CheckIntervalMs = 99 });

        problems.Select(p => p.Path).ShouldBe(["timezone", "daily_reset", "week_starts", "check_interval_ms"]);
        CalendarRules.Problems(new CalendarBalanceDef { CheckIntervalMs = 60_001 }).Select(p => p.Path).ShouldBe(["check_interval_ms"]);
        CalendarRules.Problems(new CalendarBalanceDef { CheckIntervalMs = 100 }).ShouldBeEmpty();
        CalendarRules.Problems(new CalendarBalanceDef { CheckIntervalMs = 60_000 }).ShouldBeEmpty();
    }

    [Fact]
    public void Weekdays_are_indexed_from_monday()
    {
        Weekdays.All.Ordered.Select(Weekdays.IndexOf).ShouldBe([0, 1, 2, 3, 4, 5, 6]);
        Weekdays.IndexOf("Mon").ShouldBe(-1);
    }
}
