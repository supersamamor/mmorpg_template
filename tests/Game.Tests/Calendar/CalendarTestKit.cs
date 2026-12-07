using Game.Shared.Calendar;
using Game.Shared.Definitions;
using Game.Shared.Time;
using Game.Shared.Vocabulary;

namespace Game.Tests.Calendar;

/// <summary>Instants, zones and schedules for the calendar tests (T-1014): nothing here reads a clock or the machine's time zone data.</summary>
internal static class Cal
{
    public const long Minute = CalendarMath.MsPerMinute;
    public const long Hour = CalendarMath.MsPerHour;
    public const long Day = CalendarMath.MsPerDay;

    /// <summary>Manila as plain data: eight hours ahead of UTC, no daylight saving.</summary>
    public static readonly TimeZoneTable Manila = TimeZoneTable.Fixed("Asia/Manila", (int)(8 * Hour));

    public static readonly long SpringJump = Utc(2026, 3, 29, 1);
    public static readonly long AutumnFall = Utc(2026, 10, 25, 1);

    /// <summary>
    /// A zone with daylight saving, written out by hand as Berlin's 2026: +1, then +2 from March 29 01:00 UTC (the local clock jumps from 02:00 to 03:00),
    /// then +1 again from October 25 01:00 UTC (the local clock goes from 03:00 back to 02:00).
    /// </summary>
    public static readonly TimeZoneTable Berlin = new("Europe/Berlin", (int)Hour, [SpringJump, AutumnFall], [(int)(2 * Hour), (int)Hour]);

    public static long Utc(int year, int month, int day, int hour = 0, int minute = 0, int second = 0, int ms = 0) =>
        CalendarMath.DayNumber(year, month, day) * Day + hour * Hour + minute * Minute + second * 1000L + ms;

    /// <summary>The instant a Manila wall clock reads this.</summary>
    public static long Mnl(int year, int month, int day, int hour = 0, int minute = 0, int second = 0, int ms = 0) =>
        Utc(year, month, day, hour, minute, second, ms) - 8 * Hour;

    public static ScheduleWindowDef Window(string? from = null, string? to = null, string[]? weekdays = null, int[]? days = null, int[]? months = null,
        string? dateFrom = null, string? dateTo = null) => new()
        {
            Time = from is null ? null : new ScheduleTimeDef { From = from, To = to! },
            Weekdays = weekdays ?? [],
            DaysOfMonth = days ?? [],
            Months = months ?? [],
            Dates = dateFrom is null ? null : new ScheduleDatesDef { From = dateFrom, To = dateTo! },
        };

    public static ScheduleDef Schedule(string id, params ScheduleWindowDef[] windows) => new() { Id = id, Windows = windows };

    public static CalendarBalanceDef Settings(string reset = "12:00", string weekStarts = Weekdays.Mon) =>
        new() { Timezone = "Asia/Manila", DailyReset = reset, WeekStarts = weekStarts };

    /// <summary>A Manila calendar, reset at noon, weeks from Monday, with one schedule <c>schedule.x</c> made of <paramref name="windows"/>.</summary>
    public static GameCalendar One(params ScheduleWindowDef[] windows) => GameCalendar.Create(Settings(), Manila, [Schedule("schedule.x", windows)]);

    public static bool On(this GameCalendar calendar, long utcMs) => calendar.IsActive("schedule.x", utcMs);

    /// <summary>The index of <c>schedule.x</c>.</summary>
    public static int X(this GameCalendar calendar) => calendar.TryFind("schedule.x", out var index) ? index : throw new InvalidOperationException("no schedule.x");
}

/// <summary>A wall clock the test sets (T-1014).</summary>
public sealed class FakeWallClock : IWallClock
{
    public long UtcNowMilliseconds { get; set; }

    public void Advance(long ms) => UtcNowMilliseconds += ms;
}
