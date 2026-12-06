using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Vocabulary;

namespace Game.Content.Validation.Rules;

/// <summary>
/// Every effect must be one the effect runner can run where it stands (<see cref="EffectSupport"/>, T-501): a skill's effects by its target kind,
/// a consumable's, a status's <c>on_apply</c> and <c>on_tick</c>, and an area's children. Anything else is a load error, not a runtime refusal.
/// A status with <c>on_tick</c> needs a <c>tick_interval_ms</c> above 0, and <c>max_stacks</c> is at least 1. A status's damage-intake fields
/// (T-1002: <c>absorb</c>, <c>immune</c>, <c>redirect</c>, <c>on_lethal</c>, <c>on_struck</c>) must be able to work
/// (<see cref="EffectSupport.CheckIntake"/>), and its <c>on_lethal</c> / <c>on_struck</c> may not come back to the status itself through the
/// <c>on_apply</c> of the statuses they apply. A monster's <c>ai.taunt_resist</c> (T-1004) is a chance: from 0 to 1.
/// The forced moves of T-1005 (<c>pull</c>, a <c>teleport</c> with a <c>mode</c>) are checked by <see cref="EffectSupport"/> like every effect.
/// Triggers (T-1006): only a passive skill has them; each one's fields (<see cref="EffectSupport.CheckTrigger"/>) and effects (by its
/// <c>target</c>) must be able to work; and a trigger may not feed itself (<see cref="CheckTriggers"/>).
/// Auras (T-1007, <see cref="CheckAuras"/>): only a passive skill has them; each one's fields (<see cref="EffectSupport.CheckAura"/>); and the
/// status it holds must be one that can be held without a timer (<see cref="EffectSupport.CheckHeld"/>: no auras of its own, no <c>absorb</c>,
/// no <c>breaks_on_damage</c>, no stacks).
/// Ground zones, chains and random picks (T-1008): the lists inside them are walked too, each at its own site (the children of a <c>chain</c> as
/// an area's; a <c>random</c>'s where it stands; a <c>zone</c>'s lists with the zone's caster as caster), and a zone is held to the caps of
/// <c>balance.yaml</c> <c>zones</c> (<see cref="EffectSupport.CheckZoneCaps"/>).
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
            CheckTriggers(context, db, skill.Id, skill.Triggers, null);
            if (!skill.Passive && skill.Triggers.Count > 0)
                context.Error(skill.Id, "triggers", ValidationCodes.EffectUnsupported,
                    "triggers are active while a passive skill is learned: this skill is not passive (give a status the trigger, or make it a passive skill)");
            CheckAuras(context, db, skill.Id, skill.Auras);
            if (!skill.Passive && skill.Auras.Count > 0)
                context.Error(skill.Id, "auras", ValidationCodes.EffectUnsupported,
                    "auras are active while a passive skill is learned: this skill is not passive (give a status the aura, or make it a passive skill)");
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
            CheckTriggers(context, db, status.Id, status.Triggers, status);
            CheckAuras(context, db, status.Id, status.Auras);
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
    /// The auras of a passive skill or a status (T-1007): each one's own fields, then the status it holds (when it exists: a missing one is the
    /// reference rule's error), which must be able to last without a timer and may not carry auras itself.
    /// </summary>
    private static void CheckAuras(ValidationContext context, Registry.ContentDatabase db, string owner, IReadOnlyList<AuraDef> auras)
    {
        for (var i = 0; i < auras.Count; i++)
        {
            var aura = auras[i];
            var path = $"auras[{i}]";
            foreach (var problem in EffectSupport.CheckAura(aura))
                context.Error(owner, path + "." + problem.Key, ValidationCodes.EffectUnsupported, problem.Value);
            if (string.IsNullOrEmpty(aura.StatusId) || !db.Statuses.TryGet(aura.StatusId, out var held) || held is null) continue;
            if (EffectSupport.CheckHeld(held) is { } why)
                context.Error(owner, path + ".status_id", ValidationCodes.EffectUnsupported, why);
        }
    }

    /// <summary>
    /// The triggers of a passive skill or a status (T-1006). Each one's own fields, then its effects at the site its <c>target</c> gives. Then the
    /// loops. Effects a trigger runs never fire a trigger themselves, so the only way a trigger can fire itself is over time, through a status it
    /// applies whose ticks raise the trigger's own event: (1) a <c>status_tick</c> trigger that applies a status whose <c>on_tick</c> deals
    /// damage (its owner is that status's applier, so every tick would fire it again); (2) a <c>damaged</c> trigger on its owner's own side
    /// (<c>self</c> or <c>party</c>) that applies such a status (every tick would damage the owner and fire it again). Statuses are followed
    /// through <c>on_apply</c> and <c>on_tick</c> within the runner's nesting limit. A trigger that needs a new outside event each time (a
    /// status that refreshes itself whenever its bearer lands a hit) is not a loop.
    /// </summary>
    private static void CheckTriggers(ValidationContext context, Registry.ContentDatabase db, string owner, IReadOnlyList<TriggerDef> triggers, StatusDef? status)
    {
        for (var i = 0; i < triggers.Count; i++)
        {
            var trigger = triggers[i];
            var path = $"triggers[{i}]";
            foreach (var problem in EffectSupport.CheckTrigger(trigger))
                context.Error(owner, path + "." + problem.Key, ValidationCodes.EffectUnsupported, problem.Value);
            if (EffectSupport.SiteOf(trigger) is { } site)
                Check(context, owner, path + ".effects", trigger.Effects, site, status?.Id, null);

            var feeds = trigger.On == Game.Shared.Vocabulary.TriggerEvents.StatusTick
                ? "fires on every damaging tick of a status its owner applied"
                : trigger.On == Game.Shared.Vocabulary.TriggerEvents.Damaged && trigger.Target != Game.Shared.Vocabulary.TriggerTargets.Other
                    ? "fires whenever its owner loses HP, and here the status is put on the owner's own side"
                    : null;
            if (feeds is null) continue;
            for (var e = 0; e < trigger.Effects.Count; e++)
                foreach (var (at, apply) in Applies($"{path}.effects[{e}]", trigger.Effects[e]))
                    if (TicksDamage(db, apply.StatusId, 1, []) is { } ticking)
                        context.Error(owner, at + ".status_id", ValidationCodes.EffectUnsupported,
                            $"a trigger may not fire itself: on {trigger.On} {feeds}, and {ticking} deals damage in its on_tick" +
                            (ticking == apply.StatusId ? string.Empty : $" (applied through {apply.StatusId})"));
        }
    }

    /// <summary>The status with a damaging <c>on_tick</c> reached from <paramref name="statusId"/> (itself, or one its <c>on_apply</c> / <c>on_tick</c> applies), or null.</summary>
    private static string? TicksDamage(Registry.ContentDatabase db, string statusId, int depth, HashSet<string> seen)
    {
        if (depth > EffectRunner.MaxDepth || !seen.Add(statusId) || !db.Statuses.TryGet(statusId, out var status) || status is null) return null;
        if (status.TickIntervalMs > 0 && status.OnTick.Any(Damages)) return statusId;
        foreach (var effect in status.OnApply.Concat(status.OnTick))
            foreach (var (_, apply) in Applies(string.Empty, effect))
                if (TicksDamage(db, apply.StatusId, depth + 1, seen) is { } via) return via;
        return null;
    }

    private static bool Damages(EffectDef effect) =>
        effect is DamageEffect || ContentWalker.Children(string.Empty, effect).Any(list => list.Effects.Any(Damages));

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
        foreach (var (at, children) in ContentWalker.Children(path, effect))   // an area, and since T-1008 a chain, a random and a zone
            for (var i = 0; i < children.Count; i++)
                foreach (var nested in Applies($"{at}[{i}]", children[i])) yield return nested;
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
        bool? friendly, bool inArea = false, bool? areaFriendly = null, string? parent = null)
    {
        for (var i = 0; i < effects.Count; i++)
        {
            var p = $"{path}[{i}]";
            var problem = EffectSupport.Check(effects[i], site, inArea, statusId, friendly, areaFriendly, parent);
            if (problem is not null) context.Error(owner, p, ValidationCodes.EffectUnsupported, problem);
            switch (effects[i])
            {
                case AreaEffect area when !inArea:
                    Check(context, owner, p + ".effects", area.Effects, site, statusId, friendly, inArea: true, areaFriendly: area.Friendly, parent: EffectTypes.Area);
                    break;
                // T-1008. A chain's children run on several entities, as an area's do; its side is its first target's, which a skill's target.friendly says.
                case ChainEffect chain when !inArea:
                    Check(context, owner, p + ".effects", chain.Effects, site, statusId, friendly, inArea: true, areaFriendly: friendly, parent: EffectTypes.Chain);
                    break;
                // A random's children stand where it stands (a random inside one is refused, and not walked).
                case RandomEffect random when parent != EffectTypes.Random:
                    for (var c = 0; c < random.Choices.Count; c++)
                        if (random.Choices[c] is { } choice)
                            Check(context, owner, $"{p}.choices[{c}].effects", choice.Effects, site, statusId, friendly, inArea, areaFriendly, EffectTypes.Random);
                    break;
                // A zone's lists run later with its caster as caster: on one entity (on_enter), or on everybody inside (on_tick, on_expire).
                case ZoneEffect zone when problem is null:
                    if (EffectSupport.CheckZoneCaps(zone, context.Database.Balance.Zones) is { } over)
                        context.Error(owner, p, ValidationCodes.EffectUnsupported, over);
                    var allies = zone.Side == GroundZoneSides.Allies;
                    var zoneSite = allies ? EffectSite.ZoneAllies : EffectSite.ZoneEnemies;
                    Check(context, owner, p + ".on_enter", zone.OnEnter, zoneSite, null, allies, inArea: false, areaFriendly: allies, parent: EffectTypes.Zone);
                    Check(context, owner, p + ".on_tick", zone.OnTick, zoneSite, null, allies, inArea: true, areaFriendly: allies, parent: EffectTypes.Zone);
                    Check(context, owner, p + ".on_expire", zone.OnExpire, zoneSite, null, allies, inArea: true, areaFriendly: allies, parent: EffectTypes.Zone);
                    break;
            }
        }
    }
}
