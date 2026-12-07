using System;
using System.Collections.Generic;
using Game.Shared.Definitions;
using Game.Shared.Vocabulary;

namespace Game.Shared.Calendar
{
    /// <summary>
    /// The game's calendar (T-1014, ARCHITECTURE §6.12): the calendar settings and every schedule, compiled once at load. Given an instant (milliseconds since the
    /// Unix epoch, from an injected <see cref="Time.IWallClock"/>) it answers the local date and time, whether a schedule is active and when that next changes, and
    /// the game day and game week with their next resets. Pure: no clock, no I/O, no state; immutable and thread-safe; no query allocates.
    /// </summary>
    /// <remarks>
    /// <para><b>Game day.</b> Game day <c>n</c> begins at the first instant the local clock reads <c>daily_reset</c> or later on local date <c>n</c> (its day number:
    /// days since 1970-01-01) and lasts until the next one begins. So a reset time the clocks skip happens at the jump, one they show twice happens the first time,
    /// and the game day never goes back. <b>Game week</b> <c>w</c> begins with the game day whose date is the <c>week_starts</c> weekday.</para>
    /// <para><b>Schedules.</b> See <see cref="ScheduleWindowDef"/> for what a window matches. A schedule's state can change only when the local clock passes
    /// midnight or one of its time bounds, or at a time zone transition; <see cref="NextChange(int, long)"/> walks those.</para>
    /// </remarks>
    public sealed class GameCalendar
    {
        /// <summary>The answer of <see cref="NextChange(int, long)"/> when the schedule does not change within <see cref="SearchHorizonDays"/>.</summary>
        public const long Never = long.MaxValue;

        /// <summary>How far ahead <see cref="NextChange(int, long)"/> looks: nine years, so a window on February 29 alone is always found.</summary>
        public const int SearchHorizonDays = 366 * 9;

        private readonly string[] _ids;
        private readonly Dictionary<string, int> _byId;
        private readonly Window[][] _windows;
        private readonly int[][] _bounds;   // per schedule: the local milliseconds of day at which its state may change, ascending, 0 first
        private readonly long _resetMs;
        private readonly int _weekStarts;

        private GameCalendar(TimeZoneTable zone, int resetMinute, int weekStarts, string[] ids, Window[][] windows, int[][] bounds)
        {
            Zone = zone;
            DailyResetMinute = resetMinute;
            _resetMs = (long)resetMinute * CalendarMath.MsPerMinute;
            _weekStarts = weekStarts;
            _ids = ids;
            _windows = windows;
            _bounds = bounds;
            _byId = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < ids.Length; i++) _byId.Add(ids[i], i);
        }

        /// <summary>A calendar with the neutral settings (UTC, midnight, Monday) and no schedule.</summary>
        public static GameCalendar Empty { get; } = Create(new CalendarBalanceDef(), TimeZoneTable.Utc, Array.Empty<ScheduleDef>());

        /// <summary>
        /// Compiles the settings and the schedules. <paramref name="zone"/> is the resolved <c>calendar.timezone</c>. Schedules are kept in id order (ordinal).
        /// Throws <see cref="ArgumentException"/> for anything <see cref="CalendarRules"/> reports, or for two schedules with one id.
        /// </summary>
        public static GameCalendar Create(CalendarBalanceDef settings, TimeZoneTable zone, IEnumerable<ScheduleDef> schedules)
        {
            if (settings is null) throw new ArgumentNullException(nameof(settings));
            if (zone is null) throw new ArgumentNullException(nameof(zone));
            if (schedules is null) throw new ArgumentNullException(nameof(schedules));
            foreach (var problem in CalendarRules.Problems(settings))
                throw new ArgumentException($"calendar.{problem.Path}: {problem.Message}", nameof(settings));
            CalendarMath.TryParseTimeOfDay(settings.DailyReset, out var resetMinute);

            var sorted = new List<ScheduleDef>(schedules);
            sorted.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            var ids = new string[sorted.Count];
            var windows = new Window[sorted.Count][];
            var bounds = new int[sorted.Count][];
            for (var s = 0; s < sorted.Count; s++)
            {
                var schedule = sorted[s];
                if (s > 0 && string.Equals(sorted[s - 1].Id, schedule.Id, StringComparison.Ordinal)) throw new ArgumentException($"Two schedules are '{schedule.Id}'.", nameof(schedules));
                foreach (var problem in CalendarRules.Problems(schedule))
                    throw new ArgumentException($"{schedule.Id} {problem.Path}: {problem.Message}", nameof(schedules));
                ids[s] = schedule.Id;
                windows[s] = new Window[schedule.Windows.Count];
                var marks = new SortedSet<int> { 0 };
                for (var w = 0; w < schedule.Windows.Count; w++)
                {
                    var compiled = new Window(schedule.Windows[w]);
                    windows[s][w] = compiled;
                    if (!compiled.HasTime) continue;
                    marks.Add(compiled.FromMinute * CalendarMath.MsPerMinute);
                    marks.Add(compiled.ToMinute * CalendarMath.MsPerMinute);
                }
                bounds[s] = new int[marks.Count];
                marks.CopyTo(bounds[s]);
            }
            return new GameCalendar(zone, resetMinute, Weekdays.IndexOf(settings.WeekStarts), ids, windows, bounds);
        }

        /// <summary>The time zone everything is read in.</summary>
        public TimeZoneTable Zone { get; }

        /// <summary>The local minute of the day at which a game day begins.</summary>
        public int DailyResetMinute { get; }

        /// <summary>The weekday a game week begins on: 0 for Monday to 6 for Sunday.</summary>
        public int WeekStartsWeekday => _weekStarts;

        /// <summary>How many schedules there are.</summary>
        public int ScheduleCount => _ids.Length;

        /// <summary>The id of schedule <paramref name="index"/>; schedules are in id order (ordinal).</summary>
        public string ScheduleId(int index) => _ids[index];

        /// <summary>Finds a schedule's index by its id.</summary>
        public bool TryFind(string scheduleId, out int index)
        {
            if (scheduleId is null)
            {
                index = -1;
                return false;
            }
            return _byId.TryGetValue(scheduleId, out index);
        }

        /// <summary>The local date and time at an instant.</summary>
        public LocalDateTime LocalAt(long utcMs)
        {
            var local = utcMs + Zone.OffsetAt(utcMs);
            var day = CalendarMath.FloorDiv(local, CalendarMath.MsPerDay);
            return new LocalDateTime(day, (int)(local - day * CalendarMath.MsPerDay));
        }

        /// <summary>True when schedule <paramref name="scheduleId"/> is active at <paramref name="utcMs"/>; false for an id the calendar does not have.</summary>
        public bool IsActive(string scheduleId, long utcMs) => TryFind(scheduleId, out var index) && IsActive(index, utcMs);

        /// <summary>True when schedule <paramref name="index"/> is active at <paramref name="utcMs"/>: any of its windows matches the local date and time.</summary>
        public bool IsActive(int index, long utcMs) => IsActiveLocal(index, utcMs + Zone.OffsetAt(utcMs));

        /// <summary>
        /// The next instant after <paramref name="utcMs"/> at which schedule <paramref name="index"/> changes state (the start if it is off now, the end if it is
        /// on), to the millisecond; <see cref="Never"/> when it does not change within <see cref="SearchHorizonDays"/>.
        /// </summary>
        public long NextChange(int index, long utcMs)
        {
            var zone = Zone;
            var bounds = _bounds[index];
            var period = zone.PeriodAt(utcMs);
            var state = IsActiveLocal(index, utcMs + zone.OffsetOf(period));
            var limit = utcMs + SearchHorizonDays * CalendarMath.MsPerDay;
            var at = utcMs;
            while (true)
            {
                // Within one period the local clock runs evenly, so the next local bound is a plain difference away; a transition before it comes first.
                var local = at + zone.OffsetOf(period);
                var day = CalendarMath.FloorDiv(local, CalendarMath.MsPerDay);
                var ofDay = local - day * CalendarMath.MsPerDay;
                var next = CalendarMath.MsPerDay;
                for (var i = 0; i < bounds.Length; i++)
                {
                    if (bounds[i] <= ofDay) continue;
                    next = bounds[i];
                    break;
                }
                var candidate = at + (next - ofDay);
                var end = zone.EndOf(period);
                if (end <= candidate)
                {
                    candidate = end;
                    period++;
                }
                if (candidate > limit) return Never;
                if (IsActiveLocal(index, candidate + zone.OffsetOf(period)) != state) return candidate;
                at = candidate;
            }
        }

        /// <summary><see cref="NextChange(int, long)"/> by id; <see cref="Never"/> for an id the calendar does not have.</summary>
        public long NextChange(string scheduleId, long utcMs) => TryFind(scheduleId, out var index) ? NextChange(index, utcMs) : Never;

        /// <summary>The game day at an instant: the day number (days since 1970-01-01) of the local date whose daily reset began it.</summary>
        public long GameDay(long utcMs)
        {
            var local = utcMs + Zone.OffsetAt(utcMs);
            var day = CalendarMath.FloorDiv(local, CalendarMath.MsPerDay);
            // The local date is the game day or the one after it; where the clocks went back over midnight it can be the one before.
            if (utcMs >= DayStart(day + 1)) return day + 1;
            return utcMs >= DayStart(day) ? day : day - 1;
        }

        /// <summary>The instant game day <paramref name="gameDay"/> begins: its daily reset.</summary>
        public long DayStart(long gameDay) => Zone.FirstInstantAtOrAfterLocal(gameDay * CalendarMath.MsPerDay + _resetMs);

        /// <summary>The next daily reset after <paramref name="utcMs"/>: the instant the next game day begins.</summary>
        public long NextDailyReset(long utcMs) => DayStart(GameDay(utcMs) + 1);

        /// <summary>The game week at an instant: a number that goes up by one with the first daily reset of each <c>week_starts</c> weekday.</summary>
        public long GameWeek(long utcMs) => WeekOf(GameDay(utcMs));

        /// <summary>The game week game day <paramref name="gameDay"/> belongs to.</summary>
        public long WeekOf(long gameDay) => CalendarMath.FloorDiv(gameDay + 3 - _weekStarts, 7);

        /// <summary>The next weekly reset after <paramref name="utcMs"/>: the instant the next game week begins.</summary>
        public long NextWeeklyReset(long utcMs)
        {
            var day = GameDay(utcMs);
            var ahead = (int)CalendarMath.FloorMod(_weekStarts - CalendarMath.Weekday(day), 7);
            return DayStart(day + (ahead == 0 ? 7 : ahead));
        }

        private bool IsActiveLocal(int index, long localMs)
        {
            var day = CalendarMath.FloorDiv(localMs, CalendarMath.MsPerDay);
            var minute = (int)((localMs - day * CalendarMath.MsPerDay) / CalendarMath.MsPerMinute);
            var windows = _windows[index];
            for (var i = 0; i < windows.Length; i++)
                if (windows[i].Matches(day, minute)) return true;
            return false;
        }

        /// <summary>One compiled window: bit sets and numbers only.</summary>
        private readonly struct Window
        {
            private readonly int _weekdays;     // bit 0 Monday .. bit 6 Sunday; 0 = any
            private readonly long _daysOfMonth; // bit d = day d; 0 = any
            private readonly int _months;       // bit m = month m; 0 = any
            private readonly int _dateFrom;     // month * 100 + day; 0 = no range
            private readonly int _dateTo;

            public Window(ScheduleWindowDef def)
            {
                HasTime = def.Time != null;
                FromMinute = ToMinute = 0;
                if (def.Time != null)
                {
                    CalendarMath.TryParseTimeOfDay(def.Time.From, out var from);
                    CalendarMath.TryParseTimeOfDay(def.Time.To, out var to);
                    FromMinute = from;
                    ToMinute = to;
                }
                _weekdays = 0;
                for (var i = 0; i < def.Weekdays.Count; i++) _weekdays |= 1 << Weekdays.IndexOf(def.Weekdays[i]);
                _daysOfMonth = 0;
                for (var i = 0; i < def.DaysOfMonth.Count; i++) _daysOfMonth |= 1L << def.DaysOfMonth[i];
                _months = 0;
                for (var i = 0; i < def.Months.Count; i++) _months |= 1 << def.Months[i];
                _dateFrom = _dateTo = 0;
                if (def.Dates != null)
                {
                    CalendarMath.TryParseMonthDay(def.Dates.From, out var fromMonth, out var fromDay);
                    CalendarMath.TryParseMonthDay(def.Dates.To, out var toMonth, out var toDay);
                    _dateFrom = fromMonth * 100 + fromDay;
                    _dateTo = toMonth * 100 + toDay;
                }
            }

            public bool HasTime { get; }

            public int FromMinute { get; }

            public int ToMinute { get; }

            public bool Matches(long day, int minute)
            {
                if (HasTime)
                {
                    if (FromMinute < ToMinute)
                    {
                        if (minute < FromMinute || minute >= ToMinute) return false;
                    }
                    else if (minute < FromMinute)
                    {
                        if (minute >= ToMinute) return false;
                        day--;   // past midnight: this is still the night of the day the range began on
                    }
                }
                if (_weekdays != 0 && (_weekdays & (1 << CalendarMath.Weekday(day))) == 0) return false;
                if (_daysOfMonth == 0 && _months == 0 && _dateFrom == 0) return true;

                CalendarMath.Date(day, out var year, out var month, out var dayOfMonth);
                if (_months != 0 && (_months & (1 << month)) == 0) return false;
                if (_daysOfMonth != 0 && (_daysOfMonth & (1L << dayOfMonth)) == 0)
                {
                    // A listed day the month does not have means its last day.
                    if (dayOfMonth != CalendarMath.DaysInMonth(year, month) || (_daysOfMonth >> (dayOfMonth + 1)) == 0) return false;
                }
                if (_dateFrom != 0)
                {
                    var monthDay = month * 100 + dayOfMonth;
                    if (_dateFrom <= _dateTo ? (monthDay < _dateFrom || monthDay > _dateTo) : (monthDay < _dateFrom && monthDay > _dateTo)) return false;
                }
                return true;
            }
        }
    }
}
