using Game.Server.Events;
using Game.Shared.Vocabulary;

namespace Game.Server.World.Calendar;

/// <summary><c>ScheduleStarted</c> (T-1014): the schedule became active on this instance's calendar view. An edge: a schedule already active when the instance first looks raises none.</summary>
public sealed record ScheduleStarted(string ScheduleId) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.ScheduleStarted;
}

/// <summary><c>ScheduleEnded</c> (T-1014): the schedule stopped being active on this instance's calendar view.</summary>
public sealed record ScheduleEnded(string ScheduleId) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.ScheduleEnded;
}

/// <summary><c>DailyReset</c> (T-1014): game day <paramref name="GameDay"/> began. One event even when several days passed since the last look: it carries the newest.</summary>
public sealed record DailyReset(long GameDay) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.DailyReset;
}

/// <summary><c>WeeklyReset</c> (T-1014): game week <paramref name="GameWeek"/> began. Raised right after the <see cref="DailyReset"/> that began it.</summary>
public sealed record WeeklyReset(long GameWeek) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.WeeklyReset;
}
