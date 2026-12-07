using Game.Shared.Calendar;

namespace Game.Server.World.Calendar;

/// <summary>
/// The wall time the whole world process agrees on (T-1014): the last instant the calendar service read, in milliseconds since the Unix epoch. Plain shared
/// data, like the party roster: the service writes it off the tick threads, every instance's calendar system reads it at the start of its tick. It never goes
/// back: a clock set backwards holds the calendar still until real time has caught up, so no schedule "un-starts" and no game day is lived twice.
/// </summary>
public sealed class WorldTime
{
    private const long NotSet = long.MinValue;
    private long _utcMs = NotSet;

    /// <summary>The last instant read; false until the first one.</summary>
    public bool TryGet(out long utcMs)
    {
        utcMs = Interlocked.Read(ref _utcMs);
        return utcMs != NotSet;
    }

    /// <summary>Takes a newer instant (an older one is ignored) and returns the one in effect. Thread-safe.</summary>
    public long Advance(long utcMs)
    {
        while (true)
        {
            var seen = Interlocked.Read(ref _utcMs);
            if (seen != NotSet && seen >= utcMs) return seen;
            if (Interlocked.CompareExchange(ref _utcMs, utcMs, seen) == seen) return utcMs;
        }
    }
}

/// <summary>
/// What a tick system may ask the calendar (T-1014, ARCHITECTURE §6.12), through <see cref="TickContext.Calendar"/>: read-only, the same for every system
/// during one tick, and the truth about "now" (the events <c>ScheduleStarted</c>, <c>ScheduleEnded</c>, <c>DailyReset</c> and <c>WeeklyReset</c> are only its
/// edges). A system that starts late, or missed an event, reads this.
/// </summary>
public interface ICalendarView
{
    /// <summary>False until this instance has seen a wall time: then nothing is active and the game day and week are 0.</summary>
    bool Known { get; }

    /// <summary>The wall time this instance is at: milliseconds since the Unix epoch, as of the calendar service's last look before this tick.</summary>
    long UtcNowMs { get; }

    /// <summary>The game day (it changes at <c>calendar.daily_reset</c>): the key of what resets daily.</summary>
    long GameDay { get; }

    /// <summary>The game week (it changes at the first daily reset of <c>calendar.week_starts</c>).</summary>
    long GameWeek { get; }

    /// <summary>True while the schedule is active; false for an id the content does not have.</summary>
    bool IsActive(string scheduleId);

    /// <summary>The compiled calendar, for questions about other instants (the next change of a schedule, the next reset, the local time).</summary>
    GameCalendar Calendar { get; }
}

/// <summary>
/// One instance's calendar view (T-1014). The instance's <see cref="CalendarSystem"/> moves it forward at the start of a tick and raises the edges; everything
/// else only reads it. Without that system in the pipeline it stays unknown. Touched only on the instance's tick thread.
/// </summary>
public sealed class InstanceCalendar : ICalendarView
{
    private bool[] _active = [];

    /// <inheritdoc />
    public bool Known { get; private set; }

    /// <inheritdoc />
    public long UtcNowMs { get; private set; }

    /// <inheritdoc />
    public long GameDay { get; private set; }

    /// <inheritdoc />
    public long GameWeek { get; private set; }

    /// <inheritdoc />
    public GameCalendar Calendar { get; private set; } = GameCalendar.Empty;

    /// <inheritdoc />
    public bool IsActive(string scheduleId) => Known && Calendar.TryFind(scheduleId, out var index) && _active[index];

    /// <summary>
    /// Moves the view to <paramref name="utcMs"/> on <paramref name="calendar"/> and publishes what changed since the last look, in this order: <c>DailyReset</c>,
    /// <c>WeeklyReset</c>, every <c>ScheduleEnded</c> in schedule id order, every <c>ScheduleStarted</c> in schedule id order. The first look publishes nothing:
    /// it only takes the state. A new calendar (a hot reload) is compared by schedule id: a schedule that is gone and was active ends, a new one that is active starts.
    /// </summary>
    internal void Advance(GameCalendar calendar, long utcMs, TickContext context)
    {
        var day = calendar.GameDay(utcMs);
        var week = calendar.WeekOf(day);
        if (Known)
        {
            if (day > GameDay) context.Publish(new DailyReset(day));
            if (week > GameWeek) context.Publish(new WeeklyReset(week));
        }

        if (ReferenceEquals(calendar, Calendar))
        {
            // Two passes over the same answers: the ends go out before the starts, and the states are stored by the second.
            for (var i = 0; i < _active.Length; i++)
                if (_active[i] && !calendar.IsActive(i, utcMs)) context.Publish(new ScheduleEnded(calendar.ScheduleId(i)));
            for (var i = 0; i < _active.Length; i++)
            {
                var now = calendar.IsActive(i, utcMs);
                if (now && !_active[i]) context.Publish(new ScheduleStarted(calendar.ScheduleId(i)));
                _active[i] = now;
            }
        }
        else
        {
            var before = Calendar;
            var was = _active;
            var next = new bool[calendar.ScheduleCount];
            for (var i = 0; i < next.Length; i++) next[i] = calendar.IsActive(i, utcMs);
            if (Known)
            {
                for (var i = 0; i < was.Length; i++)
                    if (was[i] && !(calendar.TryFind(before.ScheduleId(i), out var index) && next[index])) context.Publish(new ScheduleEnded(before.ScheduleId(i)));
                for (var i = 0; i < next.Length; i++)
                    if (next[i] && !(before.TryFind(calendar.ScheduleId(i), out var index) && was[index])) context.Publish(new ScheduleStarted(calendar.ScheduleId(i)));
            }
            Calendar = calendar;
            _active = next;
        }

        UtcNowMs = utcMs;
        GameDay = day;
        GameWeek = week;
        Known = true;
    }
}
