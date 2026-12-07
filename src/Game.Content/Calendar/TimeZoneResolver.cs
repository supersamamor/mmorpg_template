using System.Collections.Concurrent;
using Game.Shared.Calendar;

namespace Game.Content.Calendar;

/// <summary>
/// Turns the <c>calendar.timezone</c> of <c>balance.yaml</c> into a <see cref="TimeZoneTable"/> (T-1014), once at load, from the platform's time zone data
/// (<see cref="TimeZoneInfo"/>: tzdata on Linux, ICU over the registry on Windows). Only <c>UTC</c> and IANA ids in their own spelling are taken, so the same
/// content loads on both: a Windows-only name (<c>Singapore Standard Time</c>) and a misspelt case (<c>asia/manila</c>, which Windows alone would accept) are
/// refused. The table holds every change of offset from 1970 to <see cref="LastYear"/>, each found to the millisecond; after that the last offset stays.
/// </summary>
public static class TimeZoneResolver
{
    /// <summary>The id that needs no time zone data.</summary>
    public const string Utc = "UTC";

    /// <summary>The table holds the transitions before January 1 of this year.</summary>
    public const int LastYear = 2200;

    private static readonly ConcurrentDictionary<string, TimeZoneTable> Cache = new(StringComparer.Ordinal);

    /// <summary>Resolves <paramref name="id"/>; on failure <paramref name="error"/> says why, for whoever edits the content.</summary>
    public static bool TryResolve(string? id, out TimeZoneTable table, out string error)
    {
        table = TimeZoneTable.Utc;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(id))
        {
            error = $"give a time zone: an IANA id such as Asia/Manila, or {Utc}";
            return false;
        }
        if (id == Utc) return true;
        if (Cache.TryGetValue(id, out var cached))
        {
            table = cached;
            return true;
        }

        if (!TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone))
        {
            error = $"'{id}' is not a time zone this machine knows; write an IANA id such as Asia/Manila, or {Utc}";
            return false;
        }
        if (!zone.HasIanaId)
        {
            error = $"'{id}' is not an IANA time zone id (it is a name only some systems know); write an IANA id such as Asia/Manila, or {Utc}";
            return false;
        }
        if (!string.Equals(zone.Id, id, StringComparison.Ordinal))
        {
            error = $"'{id}' must be written as '{zone.Id}' (time zone ids are case-sensitive on Linux)";
            return false;
        }
        table = Cache.GetOrAdd(id, _ => Build(id, zone));
        return true;
    }

    /// <summary>Samples the zone's offset a day apart and narrows each change down to its millisecond.</summary>
    private static TimeZoneTable Build(string id, TimeZoneInfo zone)
    {
        var end = new DateTimeOffset(LastYear, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var transitions = new List<long>();
        var offsets = new List<int>();
        var baseOffset = OffsetAt(zone, 0);
        var last = baseOffset;
        for (long at = CalendarMath.MsPerDay; at <= end; at += CalendarMath.MsPerDay)
        {
            var offset = OffsetAt(zone, at);
            if (offset == last) continue;
            long low = at - CalendarMath.MsPerDay, high = at;   // the offset at low is the old one, at high the new one
            while (high - low > 1)
            {
                var mid = low + (high - low) / 2;
                if (OffsetAt(zone, mid) == last) low = mid;
                else high = mid;
            }
            transitions.Add(high);
            offsets.Add(OffsetAt(zone, high));
            last = offset;
        }
        return new TimeZoneTable(id, baseOffset, transitions.ToArray(), offsets.ToArray());
    }

    private static int OffsetAt(TimeZoneInfo zone, long utcMs) => (int)zone.GetUtcOffset(DateTimeOffset.FromUnixTimeMilliseconds(utcMs)).TotalMilliseconds;
}
