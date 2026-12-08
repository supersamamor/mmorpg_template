using System.Globalization;
using Game.Content.Loading;
using Game.Shared.Definitions;
using Game.Shared.Formulas;
using Game.Shared.Items;
using Game.Shared.Vocabulary;

namespace Game.Content.Validation.Rules;

/// <summary>
/// Checks <c>refine.yaml</c> (ARCHITECTURE §6.8): <c>max_level</c> is 0 to <see cref="MaxLevelCap"/> and there is exactly one step per level, in order;
/// each step has a success chance of 1–100 percent, a material quantity of at least 1, a <c>failure</c> that is a "Refine failures" term, and a
/// material that exists (a missing id is <c>ref.missing</c>) and is a <c>material</c> item.
/// <para><b>The skill bonus</b> (T-1022). <c>skill_bonus_cap</c> is 0 to 100. And nothing in the content grants more <c>refine_bonus</c> than it: a flat modifier on that
/// stat whose value is a plain number, or on a skill a formula of <c>level</c> only (read at the skill's <c>max_level</c>), must not be above the cap, since the rest
/// would never count and a description that promises it would be wrong. A value that depends on anything else is not read here; the server counts the stat within the cap whatever it is.</para>
/// </summary>
public sealed class RefineRule : IValidationRule
{
    /// <summary>The highest <c>max_level</c> the rule accepts (a sanity bound, not a design limit).</summary>
    public const int MaxLevelCap = 100;

    private const string File = ContentLayout.RefineFile;

    /// <inheritdoc />
    public string Name => "refine";

    /// <inheritdoc />
    public void Validate(ValidationContext context)
    {
        var refine = context.Database.Refine;
        if (refine.MaxLevel < 0 || refine.MaxLevel > MaxLevelCap)
            Range(context, "max_level", $"must be from 0 to {MaxLevelCap}.");
        if (refine.Levels.Count != Math.Max(0, refine.MaxLevel))
            Range(context, "levels", $"must have one step per level from 1 to max_level ({refine.MaxLevel}), but has {refine.Levels.Count}.");

        if (refine.SkillBonusCap < 0 || refine.SkillBonusCap > InventoryRules.MaxPercent)
            Range(context, "skill_bonus_cap", $"must be from 0 to {InventoryRules.MaxPercent}: it is percentage points added to a chance.");
        CheckBonuses(context, refine.SkillBonusCap);

        for (var i = 0; i < refine.Levels.Count; i++)
        {
            var step = refine.Levels[i];
            var at = "levels[" + i.ToString(CultureInfo.InvariantCulture) + "]";
            if (step.Level != i + 1)
                Range(context, at + ".level", $"must be {i + 1}: the steps are levels 1, 2, 3, ... in order.");
            if (step.SuccessPercent < 1 || step.SuccessPercent > 100)
                Range(context, at + ".success_percent", "must be from 1 to 100.");
            if (step.MaterialQuantity < 1)
                Range(context, at + ".material_quantity", "must be at least 1.");
            if (!RefineFailures.All.Contains(step.Failure))
                Range(context, at + ".failure", $"must be one of {string.Join(", ", RefineFailures.All.Ordered)}.");
            if (!context.Database.Items.TryGet(step.MaterialItemId, out var material))
                context.ErrorInFile(File, at + ".material_item_id", ValidationCodes.RefMissing,
                    $"{File} refers to unknown item '{step.MaterialItemId}'.");
            else if (material.Kind != ItemKind.Material)
                Range(context, at + ".material_item_id", $"'{step.MaterialItemId}' must be a material item, not {material.Kind.ToString().ToLowerInvariant()}.");
        }
    }

    /// <summary>Every flat <c>refine_bonus</c> modifier whose highest value can be read (class remarks) against <paramref name="cap"/>.</summary>
    private static void CheckBonuses(ValidationContext context, int cap)
    {
        var db = context.Database;
        var scratch = new FormulaContext();
        foreach (var m in ContentWalker.Modifiers(db))
        {
            if (m.Modifier.Stat != DerivedStats.RefineBonus || m.Modifier.Op != ModifierOp.Flat) continue;
            if (Formula.Parse(m.Modifier.Value).Formula is not { } formula) continue;   // a bad formula is the formula rule's error
            double value;
            var at = string.Empty;
            if (formula.TryGetConstant(out var constant)) value = constant;
            else if (db.Skills.TryGet(m.Owner, out var skill) && formula.Variables.IsSubsetOf(FormulaVariables.Skill))
            {
                scratch.Clear();
                scratch[FormulaVariables.SkillLevel] = skill.MaxLevel;
                value = formula.Evaluate(scratch);
                at = " at level " + skill.MaxLevel.ToString(CultureInfo.InvariantCulture);
            }
            else continue;
            if (value > cap)
                context.Error(m.Owner, m.Path + ".value", ValidationCodes.RefineRange,
                    $"grants {value.ToString("0.##", CultureInfo.InvariantCulture)} {DerivedStats.RefineBonus}{at}, above {File} skill_bonus_cap ({cap}): the rest would never count.");
        }
    }

    private static void Range(ValidationContext context, string path, string message) =>
        context.ErrorInFile(File, path, ValidationCodes.RefineRange, $"{File} {path} {message}");
}
