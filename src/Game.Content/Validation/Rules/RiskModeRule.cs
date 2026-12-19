using Game.Shared.RiskModes;

namespace Game.Content.Validation.Rules;

/// <summary>
/// Risk modes (T-1023): every mode has its name and texts, bonuses of a kind a mode can give with a percent in range and no kind twice, an interval when it names a
/// status, and a pouch size and a cooldown in range. What is checked is <see cref="RiskRules"/>'. A <c>status_id</c> that names no status is the reference rule's;
/// the cap (<c>events.max_bonus_percent</c>) is the balance rule's.
/// </summary>
public sealed class RiskModeRule : IValidationRule
{
    /// <inheritdoc />
    public string Name => "risk_modes";

    /// <inheritdoc />
    public void Validate(ValidationContext context)
    {
        foreach (var mode in context.Database.RiskModes.All)
            foreach (var problem in RiskRules.Problems(mode))
                context.Error(mode.Id, problem.Path, ValidationCodes.RiskModeInvalid, $"{mode.Id}: {problem.Message}");
    }
}
