using Game.Shared.Definitions;
using Game.Shared.Effects;

namespace Game.Content.Validation.Rules;

/// <summary>
/// Every effect must be one the effect runner can run where it stands (<see cref="EffectSupport"/>, T-501): a skill's effects by its target kind,
/// a consumable's, a status's <c>on_apply</c> and <c>on_tick</c>, and an area's children. Anything else is a load error, not a runtime refusal.
/// A status with <c>on_tick</c> needs a <c>tick_interval_ms</c> above 0, and <c>max_stacks</c> is at least 1. A status's damage-intake fields
/// (T-1002: <c>absorb</c>, <c>immune</c>, <c>redirect</c>, <c>on_lethal</c>, <c>on_struck</c>) must be able to work
/// (<see cref="EffectSupport.CheckIntake"/>), and its <c>on_lethal</c> / <c>on_struck</c> may not come back to the status itself through the
/// <c>on_apply</c> of the statuses they apply. A monster's <c>ai.taunt_resist</c> (T-1004) is a chance: from 0 to 1.
/// The forced moves of T-1005 (<c>pull</c>, a <c>teleport</c> with a <c>mode</c>) are checked by <see cref="EffectSupport"/> like every effect.
/// </summary>
public sealed class EffectRule : IValidationRule
{
    /// <inheritdoc />
    public string Name => "effect";

    /// <inheritdoc />
    public void Validate(ValidationContext context)
    {
        var db = context.Database;
        foreach (var skill in db.Skills.All)
        {
            if (skill.Passive) continue;
            var site = skill.Target.Ground ? EffectSite.GroundSkill : skill.Target.Range <= 0 ? EffectSite.SelfSkill : EffectSite.EntitySkill;
            Check(context, skill.Id, "effects", skill.Effects, site, null, skill.Target.Friendly);
        }
        foreach (var item in db.Items.All)
            if (item.Consumable is { } consumable) Check(context, item.Id, "consumable.effects", consumable.Effects, EffectSite.Item, null, null);
        foreach (var status in db.Statuses.All)
        {
            Check(context, status.Id, "on_apply", status.OnApply, EffectSite.StatusOnApply, status.Id, null);
            Check(context, status.Id, "on_tick", status.OnTick, EffectSite.StatusOnTick, status.Id, null);
            if (status.OnTick.Count > 0 && status.TickIntervalMs <= 0)
                context.Error(status.Id, "tick_interval_ms", ValidationCodes.EffectUnsupported, "on_tick needs a tick_interval_ms above 0");
            if (status.MaxStacks < 1)
                context.Error(status.Id, "max_stacks", ValidationCodes.EffectUnsupported, "max_stacks must be at least 1");
            Check(context, status.Id, "on_lethal", status.OnLethal, EffectSite.StatusOnLethal, status.Id, null);
            Check(context, status.Id, "on_struck", status.OnStruck, EffectSite.StatusOnStruck, status.Id, null);
            foreach (var problem in EffectSupport.CheckIntake(status))
                context.Error(status.Id, problem.Key, ValidationCodes.EffectUnsupported, problem.Value);
            CheckLoop(context, db, status, "on_lethal", status.OnLethal);
            CheckLoop(context, db, status, "on_struck", status.OnStruck);
        }
        foreach (var monster in db.Monsters.All)
            if (!(monster.Ai.TauntResist >= 0 && monster.Ai.TauntResist <= 1))
                context.Error(monster.Id, "ai.taunt_resist", ValidationCodes.EffectUnsupported,
                    "taunt_resist is the chance a taunt does nothing to the monster: it must be from 0 to 1, not " +
                    monster.Ai.TauntResist.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        foreach (var dialogue in db.Dialogue.All)
            foreach (var (key, node) in dialogue.Nodes.OrderBy(n => n.Key, StringComparer.Ordinal))
                for (var c = 0; c < node.Choices.Count; c++)
                    for (var a = 0; a < node.Choices[c].Actions.Count; a++)
                        if (node.Choices[c].Actions[a] is RunEffectsAction run)
                            Check(context, dialogue.Id, $"nodes.{key}.choices[{c}].actions[{a}].effects", run.Effects, EffectSite.Service, null, null);
    }

    /// <summary>
    /// A reaction list (<c>on_lethal</c>, <c>on_struck</c>) that applies a status whose <c>on_apply</c> leads back to the owner, within the
    /// runner's nesting limit (<see cref="EffectRunner.MaxDepth"/>): the status would apply itself by a detour. A direct self-application is
    /// <see cref="EffectSupport.Check"/>'s error.
    /// </summary>
    private static void CheckLoop(ValidationContext context, Registry.ContentDatabase db, StatusDef owner, string path, IReadOnlyList<EffectDef> effects)
    {
        for (var i = 0; i < effects.Count; i++)
            foreach (var (at, apply) in Applies($"{path}[{i}]", effects[i]))
                if (apply.StatusId != owner.Id && LeadsTo(db, apply.StatusId, owner.Id, 1) is { } via)
                    context.Error(owner.Id, at + ".status_id", ValidationCodes.EffectUnsupported,
                        $"a status may not apply itself: {apply.StatusId} applies {owner.Id} again{(via == apply.StatusId ? string.Empty : " (through " + via + ")")}");
    }

    private static IEnumerable<(string Path, ApplyStatusEffect Apply)> Applies(string path, EffectDef effect)
    {
        if (effect is ApplyStatusEffect apply) yield return (path, apply);
        if (effect is not AreaEffect area) yield break;
        for (var i = 0; i < area.Effects.Count; i++)
            foreach (var nested in Applies($"{path}.effects[{i}]", area.Effects[i])) yield return nested;
    }

    /// <summary>The status whose <c>on_apply</c> applies <paramref name="target"/>, reached from <paramref name="from"/>; null when none does within the nesting limit.</summary>
    private static string? LeadsTo(Registry.ContentDatabase db, string from, string target, int depth)
    {
        if (depth > EffectRunner.MaxDepth || !db.Statuses.TryGet(from, out var status) || status is null) return null;
        for (var i = 0; i < status.OnApply.Count; i++)
            foreach (var (_, apply) in Applies(string.Empty, status.OnApply[i]))
            {
                if (apply.StatusId == target) return from;
                if (apply.StatusId != from && LeadsTo(db, apply.StatusId, target, depth + 1) is { } via) return via;
            }
        return null;
    }

    private static void Check(ValidationContext context, string owner, string path, IReadOnlyList<EffectDef> effects, EffectSite site, string? statusId,
        bool? friendly, bool inArea = false, bool? areaFriendly = null)
    {
        for (var i = 0; i < effects.Count; i++)
        {
            var p = $"{path}[{i}]";
            var problem = EffectSupport.Check(effects[i], site, inArea, statusId, friendly, areaFriendly);
            if (problem is not null) context.Error(owner, p, ValidationCodes.EffectUnsupported, problem);
            if (effects[i] is AreaEffect area && !inArea)
                Check(context, owner, p + ".effects", area.Effects, site, statusId, friendly, inArea: true, areaFriendly: area.Friendly);
        }
    }
}
