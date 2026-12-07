using Game.Shared.Calendar;

namespace Game.Server.World.Calendar;

/// <summary>
/// Keeps one instance's calendar view (T-1014, ARCHITECTURE §6.12). It is the <b>first</b> system of the tick: it takes the world's wall time
/// (<see cref="WorldTime"/>, which the calendar service refreshes every <c>calendar.check_interval_ms</c>) and, when that moved, works out the game day, the game
/// week and every schedule's state on the instance's own content and publishes the edges (<see cref="InstanceCalendar.Advance"/>). So within a tick every system
/// reads one unchanging view (<see cref="TickContext.Calendar"/>), the edges are delivered in phase 4 of the tick the view changed in, and what a system does about
/// them happens from the next tick on. Instances see the same wall times, at most one tick apart. A tick without a new wall time costs one comparison.
/// It draws no random number and owns no intent.
/// </summary>
public sealed class CalendarSystem : ITickSystem, Reload.IContentReloadable
{
    private readonly WorldTime _time;
    private GameCalendar _calendar;

    /// <summary>Creates the system for one instance over the content's <paramref name="calendar"/> and the world's <paramref name="time"/>.</summary>
    public CalendarSystem(GameCalendar calendar, WorldTime time)
    {
        _calendar = calendar ?? throw new ArgumentNullException(nameof(calendar));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    /// <inheritdoc />
    public string Name => "calendar";

    /// <inheritdoc />
    public IReadOnlyCollection<Type> IntentTypes => [];

    /// <summary>T-801: the reloaded schedules. The next tick compares the new calendar with the old view by schedule id, so a changed schedule ends or starts once.</summary>
    public void Reload(Reload.ServerContent next) => _calendar = next.Calendar;

    /// <inheritdoc />
    public void Tick(TickContext context)
    {
        if (!_time.TryGet(out var now)) return;
        var view = context.Instance.CalendarState;
        if (view.Known && view.UtcNowMs == now && ReferenceEquals(view.Calendar, _calendar)) return;
        view.Advance(_calendar, now, context);
    }
}
