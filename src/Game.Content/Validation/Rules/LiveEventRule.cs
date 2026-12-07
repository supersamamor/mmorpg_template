using Game.Shared.LiveEvents;

namespace Game.Content.Validation.Rules;

/// <summary>
/// Live events (T-1015): every event has a name, bonuses of a known kind with a percent in range and no kind twice, and announcements of one line that fit the
/// announcement line. What is checked is <see cref="LiveEventRules"/>'. A <c>schedule_id</c> that names no schedule is the reference rule's; the cap
/// (<c>events.max_bonus_percent</c>) is the balance rule's.
/// </summary>
public sealed class LiveEventRule : IValidationRule
{
    /// <inheritdoc />
    public string Name => "events";

    /// <inheritdoc />
    public void Validate(ValidationContext context)
    {
        foreach (var liveEvent in context.Database.LiveEvents.All)
            foreach (var problem in LiveEventRules.Problems(liveEvent))
                context.Error(liveEvent.Id, problem.Path, ValidationCodes.EventInvalid, $"{liveEvent.Id}: {problem.Message}");
    }
}
