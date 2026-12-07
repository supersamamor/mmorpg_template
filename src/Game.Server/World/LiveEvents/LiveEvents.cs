using Game.Content.Registry;
using Game.Server.Events;
using Game.Server.World.Calendar;
using Game.Shared.Calendar;
using Game.Shared.Definitions;
using Game.Shared.LiveEvents;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Server.World.LiveEvents;

/// <summary><c>LiveEventStarted</c> (T-1015): the live event became active on this instance. An edge: an event already on when the instance first looks raises none.</summary>
/// <param name="EventId">The event (<c>event.*</c>).</param>
/// <param name="Announcement">The event's <c>start_announcement</c>, or null.</param>
public sealed record LiveEventStarted(string EventId, string? Announcement) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.LiveEventStarted;
}

/// <summary><c>LiveEventEnded</c> (T-1015): the live event stopped being active on this instance.</summary>
/// <param name="EventId">The event (<c>event.*</c>).</param>
/// <param name="Announcement">The event's <c>end_announcement</c>, or null.</param>
public sealed record LiveEventEnded(string EventId, string? Announcement) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.LiveEventEnded;
}

/// <summary>The live events and their cap as the tick reads them (T-1015). Immutable, so shared by every instance.</summary>
public sealed class LiveEventContent
{
    /// <summary>Creates the content: the events in id order and <c>events.max_bonus_percent</c>. Throws for a definition <see cref="LiveEventRules.Problems"/> reports.</summary>
    public LiveEventContent(IEnumerable<LiveEventDef> events, LiveEventBalanceDef balance)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(balance);
        Events = events.OrderBy(e => e.Id, StringComparer.Ordinal).ToList();
        foreach (var liveEvent in Events)
            foreach (var problem in LiveEventRules.Problems(liveEvent))
                throw new ArgumentException($"{liveEvent.Id} {problem.Path}: {problem.Message}", nameof(events));
        if (balance.MaxBonusPercent is < 0 or > LiveEventRules.MaxPercent)
            throw new ArgumentOutOfRangeException(nameof(balance), $"events.max_bonus_percent must be from 0 to {LiveEventRules.MaxPercent}.");
        MaxBonusPercent = balance.MaxBonusPercent;
    }

    /// <summary>The loaded database's events.</summary>
    public static LiveEventContent From(ContentDatabase content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return new LiveEventContent(content.LiveEvents.All, content.Balance.Events);
    }

    /// <summary>No event at all.</summary>
    public static LiveEventContent None { get; } = new([], new LiveEventBalanceDef());

    /// <summary>Every event, in id order.</summary>
    public IReadOnlyList<LiveEventDef> Events { get; }

    /// <summary><c>events.max_bonus_percent</c>: what the bonuses of one kind add up to at most.</summary>
    public int MaxBonusPercent { get; }
}

/// <summary>
/// The bonuses of the live events that are on (T-1015, ARCHITECTURE §6.13), as a tick system reads them through <see cref="TickContext.Bonuses"/>: read-only and the
/// same for every system of a tick. Combat reads the EXP, job EXP and drop bonuses, the quest system the EXP, job EXP and currency ones; no system asks another.
/// With no event on, every percent is 0 and every number is what it was without events.
/// </summary>
public interface IActiveBonuses
{
    /// <summary>Percent points added to what <paramref name="kind"/> (a "Bonus kinds" term) names: the active events' bonuses added up and cut at the cap. 0 for an unknown kind.</summary>
    int Percent(string kind);

    /// <summary><see cref="Percent"/> of <c>exp</c>.</summary>
    int Exp { get; }

    /// <summary><see cref="Percent"/> of <c>job_exp</c>.</summary>
    int JobExp { get; }

    /// <summary><see cref="Percent"/> of <c>currency</c>.</summary>
    int Currency { get; }

    /// <summary><see cref="Percent"/> of <c>drop_rate</c>.</summary>
    int DropRate { get; }

    /// <summary>The events that are on, in id order.</summary>
    IReadOnlyList<LiveEventDef> Active { get; }
}

/// <summary>
/// One instance's active events and their bonuses (T-1015). The instance's <see cref="LiveEventSystem"/> sets it; everything else reads it. Without that system
/// in the pipeline nothing is ever on. Touched only on the instance's tick thread.
/// </summary>
public sealed class InstanceBonuses : IActiveBonuses
{
    private static readonly int ExpIndex = BonusKinds.IndexOf(BonusKinds.Exp);
    private static readonly int JobExpIndex = BonusKinds.IndexOf(BonusKinds.JobExp);
    private static readonly int CurrencyIndex = BonusKinds.IndexOf(BonusKinds.Currency);
    private static readonly int DropRateIndex = BonusKinds.IndexOf(BonusKinds.DropRate);
    private readonly int[] _percent = new int[BonusKinds.All.Count];
    private LiveEventDef[] _active = [];

    /// <summary>True once the system has looked at a known calendar: from then on a change is an edge.</summary>
    internal bool Known { get; private set; }

    /// <inheritdoc />
    public int Percent(string kind) => BonusKinds.IndexOf(kind) is >= 0 and var index ? _percent[index] : 0;

    /// <inheritdoc />
    public int Exp => _percent[ExpIndex];

    /// <inheritdoc />
    public int JobExp => _percent[JobExpIndex];

    /// <inheritdoc />
    public int Currency => _percent[CurrencyIndex];

    /// <inheritdoc />
    public int DropRate => _percent[DropRateIndex];

    /// <inheritdoc />
    public IReadOnlyList<LiveEventDef> Active => _active;

    /// <summary>
    /// The list a client is shown (T-1015): each active event's id, name and description, and when its schedule next changes by <paramref name="calendar"/>
    /// (null when unknown), with the calendar's own time, so the client counts the time left without trusting the device's date. No bonus number: the client only shows it.
    /// </summary>
    public EventsMessage ToMessage(ICalendarView calendar)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        var records = new ActiveEventRecord[_active.Length];
        for (var i = 0; i < records.Length; i++)
        {
            var def = _active[i];
            var ends = calendar.Known ? calendar.Calendar.NextChange(def.ScheduleId, calendar.UtcNowMs) : GameCalendar.Never;
            records[i] = new ActiveEventRecord(def.Id, def.Name, def.Description, ends == GameCalendar.Never ? null : ends);
        }
        return new EventsMessage(records, calendar.Known ? calendar.UtcNowMs : 0);
    }

    /// <summary>Takes the events that are on now and adds their bonuses up.</summary>
    internal void Set(LiveEventDef[] active, int maxPercent)
    {
        _active = active;
        Array.Clear(_percent);
        foreach (var def in active) LiveEventRules.Add(def, _percent, maxPercent);
        Known = true;
    }
}

/// <summary>
/// Keeps one instance's live events (T-1015, ARCHITECTURE §6.13). It runs right after the calendar system and is fed by the calendar over the event bus
/// (<see cref="ScheduleStarted"/>, <see cref="ScheduleEnded"/>): an edge delivered at the end of tick N is acted on at the start of tick N + 1, when it reads the
/// calendar view for every event's schedule, sets the instance's bonuses (<see cref="TickContext.Bonuses"/>) and raises <see cref="LiveEventEnded"/> then
/// <see cref="LiveEventStarted"/>, each in event id order. Its first look at a known calendar only takes the state (a server that boots at night raises no start: the view is the
/// truth). A tick with nothing new costs two comparisons. It draws no random number and owns no intent.
/// </summary>
public sealed class LiveEventSystem : ITickSystem, Reload.IContentReloadable
{
    private LiveEventContent _content;
    private MapInstance? _instance;
    private bool _dirty = true;

    /// <summary>Creates the system for one instance over the content's events.</summary>
    public LiveEventSystem(LiveEventContent content) => _content = content ?? throw new ArgumentNullException(nameof(content));

    /// <inheritdoc />
    public string Name => "live_events";

    /// <inheritdoc />
    public IReadOnlyCollection<Type> IntentTypes => [];

    /// <summary>T-801: the reloaded events and cap. The next tick compares by event id, so an event that is gone ends and a new one that is on starts.</summary>
    public void Reload(Reload.ServerContent next)
    {
        _content = next.LiveEvents;
        _dirty = true;
    }

    /// <inheritdoc />
    public void Tick(TickContext context)
    {
        if (!ReferenceEquals(_instance, context.Instance))
        {
            _instance = context.Instance;
            _instance.Events.Subscribe<ScheduleStarted>(_ => _dirty = true);
            _instance.Events.Subscribe<ScheduleEnded>(_ => _dirty = true);
        }
        if (!_dirty) return;
        var calendar = context.Calendar;
        if (!calendar.Known) return;   // no wall time yet: nothing is on, and the first known look is not an edge
        _dirty = false;

        var state = context.Instance.BonusState;
        var before = state.Active;
        var events = _content.Events;
        var count = 0;
        for (var i = 0; i < events.Count; i++)
            if (calendar.IsActive(events[i].ScheduleId)) count++;
        var now = count == 0 ? [] : new LiveEventDef[count];
        for (int i = 0, at = 0; i < events.Count; i++)
            if (calendar.IsActive(events[i].ScheduleId)) now[at++] = events[i];

        if (state.Known)
        {
            for (var i = 0; i < before.Count; i++)
                if (!Holds(now, before[i].Id)) context.Publish(new LiveEventEnded(before[i].Id, before[i].EndAnnouncement));
            for (var i = 0; i < now.Length; i++)
                if (!Holds(before, now[i].Id)) context.Publish(new LiveEventStarted(now[i].Id, now[i].StartAnnouncement));
        }
        state.Set(now, _content.MaxBonusPercent);
    }

    private static bool Holds(IReadOnlyList<LiveEventDef> list, string id)
    {
        for (var i = 0; i < list.Count; i++)
            if (string.Equals(list[i].Id, id, StringComparison.Ordinal)) return true;
        return false;
    }
}
