using Game.Content.Calendar;
using Game.Content.Loading;
using Game.Shared.Calendar;

namespace Game.Content.Validation.Rules;

/// <summary>
/// The calendar (T-1014): the <c>calendar</c> section of <c>balance.yaml</c> (a time zone the machine's data knows, written as an IANA id or <c>UTC</c>; a
/// <c>daily_reset</c> that is a time of day; a <c>week_starts</c> that is a weekday; the check interval in range) and every schedule's windows (at least one
/// window, each with at least one part; times, day-of-year ranges, weekdays, days of the month and months that exist, none listed twice). What is checked is
/// <see cref="CalendarRules"/>'s, so the server's calendar refuses exactly what is reported here. A <c>schedule_id</c> that names no schedule is the reference rule's.
/// </summary>
public sealed class CalendarRule : IValidationRule
{
    /// <inheritdoc />
    public string Name => "calendar";

    /// <inheritdoc />
    public void Validate(ValidationContext context)
    {
        var db = context.Database;
        var settings = db.Balance.Calendar;
        foreach (var problem in CalendarRules.Problems(settings))
            context.ErrorInFile(ContentLayout.BalanceFile, "calendar." + problem.Path, ValidationCodes.CalendarInvalid, problem.Message);
        if (!string.IsNullOrWhiteSpace(settings.Timezone) && !TimeZoneResolver.TryResolve(settings.Timezone, out _, out var error))
            context.ErrorInFile(ContentLayout.BalanceFile, "calendar.timezone", ValidationCodes.CalendarInvalid, error);

        foreach (var schedule in db.Schedules.All)
            foreach (var problem in CalendarRules.Problems(schedule))
                context.Error(schedule.Id, problem.Path, ValidationCodes.ScheduleInvalid, $"{schedule.Id}: {problem.Message}");
    }
}
