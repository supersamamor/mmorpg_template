using System;

namespace Game.Shared.Calendar
{
    /// <summary>
    /// A time zone as plain data (T-1014): the offset from UTC in effect from each transition instant on. Built once at load from the platform's time zone
    /// data (<c>Game.Content</c>'s <c>TimeZoneResolver</c>; <c>Game.Shared</c> reads no system data), then only read: immutable, thread-safe, no allocation per query.
    /// Before the first transition <see cref="BaseOffsetMs"/> holds; after the last one its offset holds for ever.
    /// </summary>
    public sealed class TimeZoneTable
    {
        /// <summary>The largest offset from UTC a zone may have, either way: 18 hours (the widest real ones are -12 and +14).</summary>
        public const int MaxOffsetMs = 18 * CalendarMath.MsPerHour;

        private readonly long[] _transitions;
        private readonly int[] _offsets;

        /// <summary>
        /// Creates a table. <paramref name="transitionsUtcMs"/> are instants in milliseconds since the Unix epoch, strictly ascending;
        /// <paramref name="offsetsMs"/>[i] is the offset (local minus UTC) from transition i on. Throws <see cref="ArgumentException"/> otherwise.
        /// </summary>
        public TimeZoneTable(string id, int baseOffsetMs, long[] transitionsUtcMs, int[] offsetsMs)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            if (transitionsUtcMs is null) throw new ArgumentNullException(nameof(transitionsUtcMs));
            if (offsetsMs is null) throw new ArgumentNullException(nameof(offsetsMs));
            if (transitionsUtcMs.Length != offsetsMs.Length) throw new ArgumentException("One offset per transition.", nameof(offsetsMs));
            CheckOffset(baseOffsetMs);
            for (var i = 0; i < transitionsUtcMs.Length; i++)
            {
                CheckOffset(offsetsMs[i]);
                if (i > 0 && transitionsUtcMs[i] <= transitionsUtcMs[i - 1]) throw new ArgumentException("Transitions must be strictly ascending.", nameof(transitionsUtcMs));
            }
            BaseOffsetMs = baseOffsetMs;
            _transitions = (long[])transitionsUtcMs.Clone();
            _offsets = (int[])offsetsMs.Clone();
        }

        /// <summary>UTC: offset 0, no transition.</summary>
        public static TimeZoneTable Utc { get; } = Fixed("UTC", 0);

        /// <summary>A zone with one offset for ever.</summary>
        public static TimeZoneTable Fixed(string id, int offsetMs) => new TimeZoneTable(id, offsetMs, Array.Empty<long>(), Array.Empty<int>());

        /// <summary>The zone's id as the content names it.</summary>
        public string Id { get; }

        /// <summary>The offset before the first transition.</summary>
        public int BaseOffsetMs { get; }

        /// <summary>How many transitions the table holds.</summary>
        public int TransitionCount => _transitions.Length;

        /// <summary>The instant of transition <paramref name="index"/>.</summary>
        public long TransitionAt(int index) => _transitions[index];

        /// <summary>Local time minus UTC at <paramref name="utcMs"/>, in milliseconds.</summary>
        public int OffsetAt(long utcMs) => OffsetOf(PeriodAt(utcMs));

        /// <summary>The period <paramref name="utcMs"/> lies in: -1 before the first transition, else the index of the last transition at or before it.</summary>
        internal int PeriodAt(long utcMs)
        {
            int low = 0, high = _transitions.Length - 1, found = -1;
            while (low <= high)
            {
                var mid = (low + high) >> 1;
                if (_transitions[mid] <= utcMs)
                {
                    found = mid;
                    low = mid + 1;
                }
                else high = mid - 1;
            }
            return found;
        }

        /// <summary>The offset during <paramref name="period"/> (see <see cref="PeriodAt"/>).</summary>
        internal int OffsetOf(int period) => period < 0 ? BaseOffsetMs : _offsets[period];

        /// <summary>The instant <paramref name="period"/> ends at (the next transition), or <see cref="long.MaxValue"/> for the last one.</summary>
        internal long EndOf(int period) => period + 1 < _transitions.Length ? _transitions[period + 1] : long.MaxValue;

        /// <summary>
        /// The first instant at which the local clock reads <paramref name="localMs"/> or later (<paramref name="localMs"/> is a local date and time written as
        /// if it were UTC milliseconds). A local time the clocks skip (a daylight-saving gap) is reached at the instant they jump; one they show twice (an
        /// overlap) is reached the first time. So the answer never decreases as <paramref name="localMs"/> grows.
        /// </summary>
        public long FirstInstantAtOrAfterLocal(long localMs)
        {
            var period = PeriodAt(localMs - MaxOffsetMs);   // no later than the answer's period: the answer is at least localMs - MaxOffsetMs
            while (true)
            {
                var instant = localMs - OffsetOf(period);
                if (instant < EndOf(period))
                    return period >= 0 && _transitions[period] > instant ? _transitions[period] : instant;
                period++;
            }
        }

        private static void CheckOffset(int offsetMs)
        {
            if (offsetMs < -MaxOffsetMs || offsetMs > MaxOffsetMs) throw new ArgumentException("An offset is at most 18 hours either way.");
        }
    }
}
