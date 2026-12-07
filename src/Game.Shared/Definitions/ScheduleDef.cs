using System.Collections.Generic;
using Game.Shared.Vocabulary;

namespace Game.Shared.Definitions
{
    /// <summary>
    /// A schedule (T-1014, ARCHITECTURE §6.12): a named set of times by the server's calendar (<c>balance.yaml</c> <c>calendar</c>: its time zone). It is <b>active</b>
    /// while "now" in that time zone matches any of its <see cref="Windows"/>. Content refers to it by id (a dialogue's <c>schedule_active</c> condition; later bonuses,
    /// events and night-only NPCs), so no hour or date of a game event is written in code. Server only: nothing of a schedule is in the client's display bundle.
    /// </summary>
    public sealed record ScheduleDef : IDefinition
    {
        /// <summary>Id namespace for schedules.</summary>
        public const string IdPrefix = IdPrefixes.Schedule;

        /// <summary>Schedule id, e.g. <c>schedule.night_shift</c>.</summary>
        public string Id { get; init; } = string.Empty;

        /// <summary>Optional display name, for the client later (not in the display bundle yet) and for whoever edits the content.</summary>
        public string? Name { get; init; }

        /// <summary>When the schedule is active: any one window matching is enough. At least one.</summary>
        public IReadOnlyList<ScheduleWindowDef> Windows { get; init; } = Empty.List<ScheduleWindowDef>();
    }

    /// <summary>
    /// One window of a schedule: a combination of optional parts that must <b>all</b> match the local date and time (a part left out always matches). At least one part.
    /// The date parts (<see cref="Weekdays"/>, <see cref="DaysOfMonth"/>, <see cref="Months"/>, <see cref="Dates"/>) are about a local calendar day, midnight to midnight.
    /// With a <see cref="Time"/> that runs past midnight they are about the day the time range <b>began</b> on: "22:00 to 06:00 on the 12th" is the night of the 12th,
    /// so it includes 02:00 on the 13th and not 02:00 on the 12th.
    /// </summary>
    public sealed record ScheduleWindowDef
    {
        /// <summary>A daily range of local time; left out, the whole day.</summary>
        public ScheduleTimeDef? Time { get; init; }

        /// <summary>The days of the week it is on ("Weekdays" terms); empty, every day.</summary>
        public IReadOnlyList<string> Weekdays { get; init; } = Empty.List<string>();

        /// <summary>
        /// The days of the month it is on, each 1 to 31; empty, every day. A day the month does not have means the month's last day: <c>30</c> is the 28th
        /// (or 29th) in February, and <c>31</c> is the last day of every month.
        /// </summary>
        public IReadOnlyList<int> DaysOfMonth { get; init; } = Empty.List<int>();

        /// <summary>The months it is on, each 1 (January) to 12; empty, every month.</summary>
        public IReadOnlyList<int> Months { get; init; } = Empty.List<int>();

        /// <summary>A range of days of the year; left out, the whole year.</summary>
        public ScheduleDatesDef? Dates { get; init; }
    }

    /// <summary>
    /// A daily range of local time of a schedule window: from <see cref="From"/> (included) to <see cref="To"/> (not included), each <c>"HH:MM"</c> on the 24-hour clock
    /// (<c>"00:00"</c> to <c>"23:59"</c>). A <see cref="To"/> earlier than <see cref="From"/> runs past midnight (<c>"22:00"</c> to <c>"06:00"</c>). The two must differ:
    /// for the whole day leave <c>time</c> out. The local clock decides: an hour that daylight saving skips does not happen that day, and one it repeats counts both times.
    /// </summary>
    public sealed record ScheduleTimeDef
    {
        /// <summary>The first minute of the range, <c>"HH:MM"</c>.</summary>
        public string From { get; init; } = string.Empty;

        /// <summary>The minute the range ends before, <c>"HH:MM"</c>.</summary>
        public string To { get; init; } = string.Empty;
    }

    /// <summary>
    /// A range of days of the year of a schedule window: from <see cref="From"/> to <see cref="To"/>, <b>both included</b>, each <c>"MM-DD"</c> (<c>"12-01"</c>).
    /// A <see cref="To"/> earlier than <see cref="From"/> runs past the year's end (<c>"12-16"</c> to <c>"01-06"</c>). <c>"02-29"</c> is allowed: in a year without
    /// it a range that ends there ends on the 28th, and one that begins there begins on March 1.
    /// </summary>
    public sealed record ScheduleDatesDef
    {
        /// <summary>The first day of the range, <c>"MM-DD"</c>.</summary>
        public string From { get; init; } = string.Empty;

        /// <summary>The last day of the range, <c>"MM-DD"</c>.</summary>
        public string To { get; init; } = string.Empty;
    }

    /// <summary>
    /// The <c>calendar</c> section of <c>balance.yaml</c> (T-1014, ARCHITECTURE §6.12). The defaults are neutral (UTC, midnight, Monday); a game sets its own.
    /// </summary>
    public sealed record CalendarBalanceDef
    {
        /// <summary>
        /// The time zone every schedule and reset is read in: an IANA id (<c>Asia/Manila</c>, <c>Europe/Berlin</c>) or <c>UTC</c>. An id the server's time zone data
        /// does not know is a load error, and so is a Windows-only name: the same content must load on Windows and Linux.
        /// </summary>
        public string Timezone { get; init; } = "UTC";

        /// <summary>The local time of day at which a new <b>game day</b> begins, <c>"HH:MM"</c>. What resets daily resets then.</summary>
        public string DailyReset { get; init; } = "00:00";

        /// <summary>The weekday (a "Weekdays" term) whose daily reset begins a new <b>game week</b>.</summary>
        public string WeekStarts { get; init; } = Vocabulary.Weekdays.Mon;

        /// <summary>
        /// How often the server looks at the wall clock for schedules and resets, in milliseconds: 100 to 60,000. A schedule's start and end and a reset
        /// are noticed at most this much (plus one tick) late.
        /// </summary>
        public int CheckIntervalMs { get; init; } = 1_000;
    }
}
