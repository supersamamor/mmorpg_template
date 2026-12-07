namespace Game.Shared.Time
{
    /// <summary>
    /// Injected wall clock (CLAUDE.md rule 8, T-1014): what time it is in the real world, for the calendar (<see cref="Calendar.GameCalendar"/>) only.
    /// Unlike <see cref="IClock"/> it has a fixed epoch and may jump (an operator or a time service sets it), so never measure a duration with it.
    /// <c>Game.Shared</c> never reads the system clock: the server gives the calendar its instants.
    /// </summary>
    public interface IWallClock
    {
        /// <summary>The current instant: milliseconds since 1970-01-01T00:00:00Z (the Unix epoch), leap seconds not counted.</summary>
        long UtcNowMilliseconds { get; }
    }
}
