namespace Game.Shared.Calendar
{
    /// <summary>
    /// The proleptic Gregorian calendar as integer arithmetic (T-1014): day numbers (days since 1970-01-01) to dates and back, and the two text forms schedules
    /// use. Pure and allocation-free; no <c>System.DateTime</c>, so it runs the same on every target.
    /// </summary>
    public static class CalendarMath
    {
        /// <summary>Milliseconds in a minute.</summary>
        public const int MsPerMinute = 60_000;

        /// <summary>Milliseconds in an hour.</summary>
        public const int MsPerHour = 3_600_000;

        /// <summary>Milliseconds in a day of 24 hours.</summary>
        public const long MsPerDay = 86_400_000L;

        /// <summary>Minutes in a day.</summary>
        public const int MinutesPerDay = 1_440;

        /// <summary>Division rounding toward negative infinity.</summary>
        public static long FloorDiv(long value, long divisor)
        {
            var quotient = value / divisor;
            return (value % divisor != 0 && (value < 0) != (divisor < 0)) ? quotient - 1 : quotient;
        }

        /// <summary>The remainder of <see cref="FloorDiv"/>: never negative for a positive divisor.</summary>
        public static long FloorMod(long value, long divisor) => value - FloorDiv(value, divisor) * divisor;

        /// <summary>The day number (days since 1970-01-01) of a date.</summary>
        public static long DayNumber(int year, int month, int day)
        {
            long y = month <= 2 ? year - 1 : year;
            var era = FloorDiv(y, 400);
            var yearOfEra = y - era * 400;
            var dayOfYear = (153 * (month + (month > 2 ? -3 : 9)) + 2) / 5 + day - 1;
            var dayOfEra = yearOfEra * 365 + yearOfEra / 4 - yearOfEra / 100 + dayOfYear;
            return era * 146_097 + dayOfEra - 719_468;
        }

        /// <summary>The date of a day number.</summary>
        public static void Date(long dayNumber, out int year, out int month, out int day)
        {
            var z = dayNumber + 719_468;
            var era = FloorDiv(z, 146_097);
            var dayOfEra = z - era * 146_097;
            var yearOfEra = (dayOfEra - dayOfEra / 1_460 + dayOfEra / 36_524 - dayOfEra / 146_096) / 365;
            var dayOfYear = dayOfEra - (365 * yearOfEra + yearOfEra / 4 - yearOfEra / 100);
            var mp = (5 * dayOfYear + 2) / 153;
            day = (int)(dayOfYear - (153 * mp + 2) / 5 + 1);
            month = (int)(mp < 10 ? mp + 3 : mp - 9);
            year = (int)(yearOfEra + era * 400 + (month <= 2 ? 1 : 0));
        }

        /// <summary>The weekday of a day number: 0 for Monday to 6 for Sunday (the order of the "Weekdays" terms).</summary>
        public static int Weekday(long dayNumber) => (int)FloorMod(dayNumber + 3, 7);   // 1970-01-01 was a Thursday

        /// <summary>True for a leap year.</summary>
        public static bool IsLeapYear(int year) => year % 4 == 0 && (year % 100 != 0 || year % 400 == 0);

        /// <summary>How many days a month has.</summary>
        public static int DaysInMonth(int year, int month) =>
            month == 2 ? (IsLeapYear(year) ? 29 : 28) : (month == 4 || month == 6 || month == 9 || month == 11) ? 30 : 31;

        /// <summary>Reads a time of day, exactly <c>HH:MM</c> from <c>00:00</c> to <c>23:59</c>, as minutes since midnight.</summary>
        public static bool TryParseTimeOfDay(string? text, out int minuteOfDay)
        {
            minuteOfDay = 0;
            if (!TwoPairs(text, ':', out var hour, out var minute) || hour > 23 || minute > 59) return false;
            minuteOfDay = hour * 60 + minute;
            return true;
        }

        /// <summary>Reads a day of the year, exactly <c>MM-DD</c>; the day must exist in a leap year (<c>02-29</c> does, <c>02-30</c> and <c>04-31</c> do not).</summary>
        public static bool TryParseMonthDay(string? text, out int month, out int day)
        {
            if (!TwoPairs(text, '-', out month, out day)) return false;
            return month >= 1 && month <= 12 && day >= 1 && day <= DaysInMonth(2000, month);
        }

        private static bool TwoPairs(string? text, char separator, out int first, out int second)
        {
            first = second = 0;
            if (text is null || text.Length != 5 || text[2] != separator) return false;
            for (var i = 0; i < 5; i++)
                if (i != 2 && (text[i] < '0' || text[i] > '9')) return false;
            first = (text[0] - '0') * 10 + (text[1] - '0');
            second = (text[3] - '0') * 10 + (text[4] - '0');
            return true;
        }
    }

    /// <summary>A local date and time of the calendar's time zone (T-1014). A value, never allocated on the heap.</summary>
    public readonly struct LocalDateTime
    {
        /// <summary>Creates a local date and time from a day number and the milliseconds since that day's midnight.</summary>
        public LocalDateTime(long dayNumber, int millisecondOfDay)
        {
            DayNumber = dayNumber;
            MillisecondOfDay = millisecondOfDay;
            CalendarMath.Date(dayNumber, out var year, out var month, out var day);
            Year = year;
            Month = month;
            Day = day;
        }

        /// <summary>Days since 1970-01-01 of the local date.</summary>
        public long DayNumber { get; }

        /// <summary>Milliseconds since local midnight, 0 to 86,399,999.</summary>
        public int MillisecondOfDay { get; }

        /// <summary>The year.</summary>
        public int Year { get; }

        /// <summary>The month, 1 to 12.</summary>
        public int Month { get; }

        /// <summary>The day of the month, from 1.</summary>
        public int Day { get; }

        /// <summary>The weekday, 0 for Monday to 6 for Sunday (the order of the "Weekdays" terms).</summary>
        public int Weekday => CalendarMath.Weekday(DayNumber);

        /// <summary>The hour, 0 to 23.</summary>
        public int Hour => MillisecondOfDay / CalendarMath.MsPerHour;

        /// <summary>The minute of the hour.</summary>
        public int Minute => MillisecondOfDay / CalendarMath.MsPerMinute % 60;

        /// <summary>The second of the minute.</summary>
        public int Second => MillisecondOfDay / 1_000 % 60;

        /// <summary>The millisecond of the second.</summary>
        public int Millisecond => MillisecondOfDay % 1_000;
    }
}
