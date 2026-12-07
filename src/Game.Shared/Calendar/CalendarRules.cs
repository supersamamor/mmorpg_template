using System.Collections.Generic;
using Game.Shared.Definitions;
using Game.Shared.Vocabulary;

namespace Game.Shared.Calendar
{
    /// <summary>One thing wrong with a schedule or with the calendar settings: where (a path in YAML key naming) and what.</summary>
    public readonly struct CalendarProblem
    {
        /// <summary>Creates a problem.</summary>
        public CalendarProblem(string path, string message)
        {
            Path = path;
            Message = message;
        }

        /// <summary>The path inside the definition, e.g. <c>windows[0].time.from</c>.</summary>
        public string Path { get; }

        /// <summary>What is wrong, for whoever edits the content.</summary>
        public string Message { get; }
    }

    /// <summary>
    /// What a schedule and the calendar settings must look like (T-1014). The content validator reports these at load with file and path, and
    /// <see cref="GameCalendar.Create"/> refuses anything that has one, so a calendar that exists is always usable.
    /// </summary>
    public static class CalendarRules
    {
        /// <summary>The fewest milliseconds between two looks at the wall clock (<c>calendar.check_interval_ms</c>).</summary>
        public const int MinCheckIntervalMs = 100;

        /// <summary>The most milliseconds between two looks at the wall clock.</summary>
        public const int MaxCheckIntervalMs = 60_000;

        /// <summary>Everything wrong with the <c>calendar</c> section, except its time zone id (the platform's data decides that: <c>Game.Content</c> checks it).</summary>
        public static List<CalendarProblem> Problems(CalendarBalanceDef settings)
        {
            var problems = new List<CalendarProblem>();
            if (string.IsNullOrWhiteSpace(settings.Timezone)) problems.Add(new CalendarProblem("timezone", "give a time zone: an IANA id such as Asia/Manila, or UTC"));
            if (!CalendarMath.TryParseTimeOfDay(settings.DailyReset, out _))
                problems.Add(new CalendarProblem("daily_reset", $"'{settings.DailyReset}' is not a time of day; write \"HH:MM\" from \"00:00\" to \"23:59\""));
            if (Weekdays.IndexOf(settings.WeekStarts) < 0)
                problems.Add(new CalendarProblem("week_starts", $"'{settings.WeekStarts}' is not a weekday ({string.Join(", ", Weekdays.All.Ordered)})"));
            if (settings.CheckIntervalMs < MinCheckIntervalMs || settings.CheckIntervalMs > MaxCheckIntervalMs)
                problems.Add(new CalendarProblem("check_interval_ms", $"must be from {MinCheckIntervalMs} to {MaxCheckIntervalMs}"));
            return problems;
        }

        /// <summary>Everything wrong with a schedule's windows.</summary>
        public static List<CalendarProblem> Problems(ScheduleDef schedule)
        {
            var problems = new List<CalendarProblem>();
            if (schedule.Windows.Count == 0) problems.Add(new CalendarProblem("windows", "a schedule needs at least one window, or it is never active"));
            for (var i = 0; i < schedule.Windows.Count; i++)
            {
                var window = schedule.Windows[i];
                var path = "windows[" + i + "]";
                if (window is null)
                {
                    problems.Add(new CalendarProblem(path, "the window is empty"));
                    continue;
                }
                if (window.Time is null && window.Dates is null && window.Weekdays.Count == 0 && window.DaysOfMonth.Count == 0 && window.Months.Count == 0)
                    problems.Add(new CalendarProblem(path, "a window needs at least one of time, weekdays, days_of_month, months and dates (one with none would always be on)"));

                if (window.Time is { } time)
                {
                    var from = CalendarMath.TryParseTimeOfDay(time.From, out var fromMinute);
                    var to = CalendarMath.TryParseTimeOfDay(time.To, out var toMinute);
                    if (!from) problems.Add(new CalendarProblem(path + ".time.from", $"'{time.From}' is not a time of day; write \"HH:MM\" from \"00:00\" to \"23:59\""));
                    if (!to) problems.Add(new CalendarProblem(path + ".time.to", $"'{time.To}' is not a time of day; write \"HH:MM\" from \"00:00\" to \"23:59\""));
                    if (from && to && fromMinute == toMinute)
                        problems.Add(new CalendarProblem(path + ".time", "from and to are the same, so the range is empty; for the whole day leave time out"));
                }

                if (window.Dates is { } dates)
                {
                    if (!CalendarMath.TryParseMonthDay(dates.From, out _, out _))
                        problems.Add(new CalendarProblem(path + ".dates.from", $"'{dates.From}' is not a day of the year; write \"MM-DD\", such as \"12-01\""));
                    if (!CalendarMath.TryParseMonthDay(dates.To, out _, out _))
                        problems.Add(new CalendarProblem(path + ".dates.to", $"'{dates.To}' is not a day of the year; write \"MM-DD\", such as \"12-31\""));
                }

                Distinct(problems, path + ".weekdays", window.Weekdays, w => Weekdays.IndexOf(w) >= 0, $"is not a weekday ({string.Join(", ", Weekdays.All.Ordered)})");
                Distinct(problems, path + ".days_of_month", window.DaysOfMonth, d => d >= 1 && d <= 31, "is not a day of the month (1 to 31)");
                Distinct(problems, path + ".months", window.Months, m => m >= 1 && m <= 12, "is not a month (1 to 12)");
            }
            return problems;
        }

        private static void Distinct<T>(List<CalendarProblem> problems, string path, IReadOnlyList<T> values, System.Func<T, bool> valid, string invalid)
        {
            var seen = new HashSet<T>();
            for (var i = 0; i < values.Count; i++)
            {
                if (!valid(values[i])) problems.Add(new CalendarProblem(path + "[" + i + "]", $"'{values[i]}' {invalid}"));
                else if (!seen.Add(values[i])) problems.Add(new CalendarProblem(path + "[" + i + "]", $"'{values[i]}' is listed twice"));
            }
        }
    }
}
