using Game.Content.Registry;
using Game.Shared.Calendar;

namespace Game.Content.Calendar;

/// <summary>Builds the <see cref="GameCalendar"/> of a validated content set (T-1014): the <c>calendar</c> section of <c>balance.yaml</c> and every schedule.</summary>
public static class CalendarCompiler
{
    /// <summary>
    /// Compiles the calendar. Throws <see cref="ArgumentException"/> for a time zone, a setting or a schedule the validator would have reported
    /// (<see cref="Validation.Rules.CalendarRule"/>), so content that skipped validation still cannot run with a broken calendar.
    /// </summary>
    public static GameCalendar Compile(ContentDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        var settings = database.Balance.Calendar;
        if (!TimeZoneResolver.TryResolve(settings.Timezone, out var zone, out var error))
            throw new ArgumentException($"balance.yaml calendar.timezone: {error}", nameof(database));
        return GameCalendar.Create(settings, zone, database.Schedules.All);
    }
}
