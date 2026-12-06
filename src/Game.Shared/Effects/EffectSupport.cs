using System;
using System.Collections.Generic;
using System.Globalization;
using Game.Shared.Definitions;
using Game.Shared.Formulas;
using Game.Shared.Vocabulary;

namespace Game.Shared.Effects
{
    /// <summary>Where an effect list runs, for <see cref="EffectSupport"/>.</summary>
    public enum EffectSite
    {
        /// <summary>A skill aimed at an entity (<c>target.range</c> above 0, not ground).</summary>
        EntitySkill,

        /// <summary>A skill on the caster itself (<c>target.range</c> 0, not ground).</summary>
        SelfSkill,

        /// <summary>A skill aimed at a ground cell (<c>target.ground</c>).</summary>
        GroundSkill,

        /// <summary>A consumable: the user is caster and target.</summary>
        Item,

        /// <summary>A dialogue <c>run_effects</c> action (an NPC service): the talking player is caster and target, as for a consumable.</summary>
        Service,

        /// <summary>A status's <c>on_apply</c>: its applier is the caster, its bearer the target.</summary>
        StatusOnApply,

        /// <summary>A status's <c>on_tick</c>: its applier is the caster, its bearer the target.</summary>
        StatusOnTick,

        /// <summary>A status's <c>on_lethal</c> (T-1002): its bearer is caster and target.</summary>
        StatusOnLethal,

        /// <summary>A status's <c>on_struck</c> (T-1002): its bearer is the caster, the attacker the target.</summary>
        StatusOnStruck,
    }

    /// <summary>
    /// What the <see cref="EffectRunner"/> can run where (T-501). Content validation calls <see cref="Check"/> for every effect, so an effect the
    /// runner could not run is a load error, never a runtime refusal. It also refuses a <c>damage</c> option out of range (T-1001), a status
    /// whose damage-intake fields cannot work (<see cref="CheckIntake"/>, T-1002), and the status rules of T-1003 where they cannot work: an
    /// <c>interrupt</c> or a leech aimed at the caster itself, a negative leech, a <c>max_count</c> below 1, and <c>stacks_of</c> without a formula
    /// that reads <c>stacks</c> / <c>t_stacks</c> (or such a formula without <c>stacks_of</c>). A <c>taunt</c> (T-1004) is refused where it can
    /// never have a monster of the other side as its target: on the caster itself, in a friendly skill or a friendly <c>area</c>, and with a constant
    /// <c>duration_ms</c> below 1. Forced moves (T-1005): a <c>pull</c> of the caster itself or of less than 1 cell, and a <c>teleport</c>
    /// whose <c>mode</c> cannot work where it stands (<c>behind_target</c> without an entity target, <c>away</c> without <c>cells</c>, a mode
    /// beside a destination).
    /// </summary>
    public static class EffectSupport
    {
        /// <summary>
        /// Null when <paramref name="effect"/> can run at <paramref name="site"/> (<paramref name="inArea"/>: inside an <c>area</c>), else why not.
        /// <paramref name="ownerStatusId"/> is the status the list belongs to (status sites); <paramref name="skillFriendly"/> the owning skill's
        /// <c>target.friendly</c> (skill sites); <paramref name="areaFriendly"/> the <c>friendly</c> of the <c>area</c> the effect stands in
        /// (<paramref name="inArea"/> only).
        /// </summary>
        public static string? Check(EffectDef effect, EffectSite site, bool inArea, string? ownerStatusId = null, bool? skillFriendly = null,
            bool? areaFriendly = null)
        {
            var status = site == EffectSite.StatusOnApply || site == EffectSite.StatusOnTick || site == EffectSite.StatusOnLethal ||
                site == EffectSite.StatusOnStruck;
            // Outside an area these sites aim at the caster itself: a consumable's user, a self skill's caster, the bearer of an on_lethal.
            var onSelf = !inArea && (site == EffectSite.Item || site == EffectSite.Service || site == EffectSite.SelfSkill ||
                site == EffectSite.StatusOnLethal);
            switch (effect)
            {
                case ModifyStatEffect _:
                    return site == EffectSite.StatusOnApply && !inArea
                        ? null
                        : "modify_stat lasts as long as a status: it is allowed only directly in a status's on_apply";
                case AreaEffect area:
                    if (inArea) return "an area inside an area is not supported";
                    if (skillFriendly.HasValue && area.Friendly != skillFriendly.Value)
                        return "the area's friendly (" + Bool(area.Friendly) + ") must match the skill's target.friendly (" + Bool(skillFriendly.Value) + ")";
                    if (area.Radius < 0) return "radius must not be negative";
                    return null;
                case TeleportEffect teleport:
                    if (status || inArea) return "teleport moves its caster: it is allowed only directly in a skill or a consumable";
                    if (!string.IsNullOrEmpty(teleport.Mode)) return Blink(teleport, site);
                    if (teleport.Cells != 0) return "cells is how far a teleport with mode: away goes: it has no meaning without that mode";
                    if (teleport.ToSavePoint) return null;
                    if (teleport.X.HasValue != teleport.Y.HasValue) return "give both x and y, or neither";
                    if (!string.IsNullOrEmpty(teleport.MapId) && !teleport.X.HasValue) return "a teleport to another map needs x and y";
                    return null;
                case SummonEffect summon:
                    if (status || inArea) return "summon is allowed only directly in a skill or a consumable";
                    if (summon.Count < 1) return "count must be at least 1";
                    if (summon.DurationMs.HasValue && summon.DurationMs.Value <= 0) return "duration_ms must be above 0 when given";
                    return null;
                case ResetStatsEffect _:
                case ResetSkillsEffect _:
                    return (site == EffectSite.Item || site == EffectSite.Service) && !inArea
                        ? null
                        : effect.Type + " changes its user's points for good: it is allowed only directly in a consumable (or a service), never in a skill, a status or an area";
                case KnockbackEffect knockback:
                    if (onSelf) return "knockback pushes its target away from the caster: the target here is the caster itself";
                    if (knockback.Cells < 1) return "cells must be at least 1";
                    break;
                case PullEffect pull:
                    if (onSelf) return "pull draws its target toward the caster: the target here is the caster itself";
                    if (pull.Cells < 1) return "cells must be at least 1";
                    break;
                case ApplyStatusEffect apply:
                    if (status && apply.StatusId == ownerStatusId) return "a status may not apply itself";
                    break;
                case DamageEffect damage:
                    if (damage.Hits < 1) return "hits must be at least 1";
                    if (ConstantOutside(damage.IgnoreDef, 0, 1, out var share))
                        return "ignore_def is the share of the target's defence ignored: it must be from 0 to 1, not " +
                            share.ToString("R", CultureInfo.InvariantCulture);
                    if (Leech("leech_hp", damage.LeechHp, onSelf) is { } leechHp) return leechHp;
                    if (Leech("leech_sp", damage.LeechSp, onSelf) is { } leechSp) return leechSp;
                    if (Stacks(damage.StacksOf, damage.Multiplier, damage.IgnoreDef, damage.LeechHp, damage.LeechSp) is { } damageStacks) return damageStacks;
                    break;
                case HealEffect heal:
                    if (Stacks(heal.StacksOf, heal.Amount) is { } healStacks) return healStacks;
                    break;
                case RestoreSpEffect restore:
                    if (Stacks(restore.StacksOf, restore.Amount) is { } restoreStacks) return restoreStacks;
                    break;
                case RemoveStatusEffect remove:
                    if (remove.MaxCount.HasValue && remove.MaxCount.Value < 1) return "max_count must be at least 1 when given";
                    break;
                case InterruptEffect _:
                    if (onSelf) return "interrupt ends its target's cast: the target here is the caster itself";
                    break;
                case TauntEffect taunt:
                    if (onSelf) return "taunt makes its target fight the caster: the target here is the caster itself";
                    if (inArea ? areaFriendly == true : skillFriendly == true)
                        return "taunt makes an enemy monster fight the caster: the targets here are the caster's own side";
                    if (ConstantOutside(taunt.DurationMs, 1, double.MaxValue, out var ms))
                        return "duration_ms is how long the taunt holds: it must be at least 1, not " + ms.ToString("R", CultureInfo.InvariantCulture);
                    break;
                default:
                    return "effect type '" + effect.Type + "' has no runner";
            }
            // Everything that reaches here acts on an entity.
            if (site == EffectSite.GroundSkill && !inArea)
                return effect.Type + " needs an entity, but a ground skill's own effects aim at a cell: put it inside an area";
            return null;
        }

        /// <summary>
        /// The damage-intake fields of a status (T-1002) that cannot work as written, as (YAML path, why not) pairs; empty when all is well. The
        /// effects inside <c>on_lethal</c> and <c>on_struck</c> go through <see cref="Check"/> like every list.
        /// </summary>
        public static IReadOnlyList<KeyValuePair<string, string>> CheckIntake(StatusDef status)
        {
            if (status == null) throw new ArgumentNullException(nameof(status));
            List<KeyValuePair<string, string>>? problems = null;
            void Add(string path, string problem) =>
                (problems ??= new List<KeyValuePair<string, string>>()).Add(new KeyValuePair<string, string>(path, problem));

            if (status.Absorb != null && ConstantOutside(status.Absorb, 1, double.MaxValue, out var pool))
                Add("absorb", "absorb is the damage the shield soaks: it must be at least 1, not " + pool.ToString("R", CultureInfo.InvariantCulture));
            if (status.Redirect != null)
            {
                if (ConstantOutside(status.Redirect, 0, 1, out var share))
                    Add("redirect", "redirect is the share of the bearer's damage sent to the applier: it must be from 0 to 1, not " +
                        share.ToString("R", CultureInfo.InvariantCulture));
                if (status.RedirectRange < 1) Add("redirect_range", "redirect needs a redirect_range of at least 1 cell");
            }
            else if (status.RedirectRange != 0)
            {
                Add("redirect_range", "redirect_range has no meaning without redirect");
            }
            if (status.OnLethal.Count > 0)
            {
                if (status.LethalCooldownMs < 0) Add("lethal_cooldown_ms", "lethal_cooldown_ms must not be negative");
            }
            else if (status.LethalCooldownMs != 0)
            {
                Add("lethal_cooldown_ms", "lethal_cooldown_ms has no meaning without on_lethal");
            }
            if (status.OnStruck.Count > 0)
            {
                if (status.StruckRange < 1) Add("struck_range", "struck_range must be at least 1 cell");
            }
            else if (status.StruckRange != StatusDef.DefaultStruckRange)
            {
                Add("struck_range", "struck_range has no meaning without on_struck");
            }
            if (status.Immune && status.BreaksOnDamage)
                Add("breaks_on_damage", "an immune status takes no damage: its breaks_on_damage would never end it");
            if (status.Immune)
            {
                // The intake order is immune, redirect, absorb, lethal: behind immune the others would never act.
                if (status.Absorb != null) Add("absorb", "an immune status takes no damage: its absorb would never soak any");
                if (status.Redirect != null) Add("redirect", "an immune status takes no damage: its redirect would never send any");
                if (status.OnLethal.Count > 0) Add("on_lethal", "an immune status takes no damage: its on_lethal would never run");
            }
            return problems ?? (IReadOnlyList<KeyValuePair<string, string>>)Array.Empty<KeyValuePair<string, string>>();
        }

        private static string Bool(bool value) => value ? "true" : "false";

        /// <summary>
        /// Why a <c>teleport</c> with a <c>mode</c> cannot work (T-1005): a destination beside the mode, <c>behind_target</c> where the skill has
        /// no entity target, <c>cells</c> missing for <c>away</c> or given for <c>behind_target</c>. An unknown mode is the vocabulary rule's error.
        /// </summary>
        private static string? Blink(TeleportEffect teleport, EffectSite site)
        {
            if (!TeleportModes.All.Contains(teleport.Mode!)) return null;
            if (teleport.ToSavePoint || teleport.X.HasValue || teleport.Y.HasValue || !string.IsNullOrEmpty(teleport.MapId))
                return "a teleport with a mode moves its caster relative to the skill's target: to_save_point, map_id, x and y have no meaning with it";
            if (teleport.Mode == TeleportModes.BehindTarget)
            {
                if (site != EffectSite.EntitySkill)
                    return "mode " + TeleportModes.BehindTarget + " needs an entity as the skill's target: " +
                        (site == EffectSite.GroundSkill ? "a ground skill aims at a cell" : "the target here is the caster itself");
                if (teleport.Cells != 0) return "cells has no meaning with mode " + TeleportModes.BehindTarget + ": the caster arrives next to the target";
                return null;
            }
            return teleport.Cells < 1 ? "mode " + TeleportModes.Away + " needs cells of at least 1" : null;
        }

        /// <summary>Why a <c>leech_hp</c> / <c>leech_sp</c> cannot work (T-1003): a constant below 0, or a leech where the target is the caster itself.</summary>
        private static string? Leech(string name, string text, bool onSelf)
        {
            if (ConstantOutside(text, 0, double.MaxValue, out var share))
                return name + " is the share of the damage restored to the caster: it must not be below 0, not " +
                    share.ToString("R", CultureInfo.InvariantCulture);
            var parsed = Formula.Parse(text, FormulaSymbols.Default);
            var leeches = parsed.Success && (parsed.Formula!.Variables.Count != 0 || parsed.Formula.Evaluate(new FormulaContext(FormulaSymbols.Default)) > 0);
            return leeches && onSelf ? name + " restores to the caster a share of the damage it dealt to someone else: the target here is the caster itself" : null;
        }

        /// <summary>
        /// Why <c>stacks_of</c> and the formulas of its effect disagree (T-1003): a formula reads <c>stacks</c> or <c>t_stacks</c> but no status is
        /// named (it would always be 0), or a status is named and no formula reads its stacks.
        /// </summary>
        private static string? Stacks(string? stacksOf, params string[] formulas)
        {
            var reads = false;
            for (var i = 0; i < formulas.Length && !reads; i++)
            {
                var parsed = Formula.Parse(formulas[i], FormulaSymbols.Default);
                if (!parsed.Success) continue;   // the formula rule's error
                reads = parsed.Formula!.Variables.Contains(FormulaVariables.Stacks) || parsed.Formula.Variables.Contains(FormulaVariables.TargetStacks);
            }
            var named = !string.IsNullOrEmpty(stacksOf);
            if (reads && !named) return "stacks and t_stacks count the stacks of the status named by stacks_of: this effect has none, so they would always be 0";
            if (named && !reads) return "stacks_of names a status, but no formula of this effect reads stacks or t_stacks";
            return null;
        }

        /// <summary>
        /// True when <paramref name="text"/> is a formula without variables whose value is outside <paramref name="min"/>..<paramref name="max"/>.
        /// A formula with variables is clamped when it runs; one that does not parse is the formula rule's error, not this one's.
        /// </summary>
        private static bool ConstantOutside(string text, double min, double max, out double value)
        {
            value = 0;
            var parsed = Formula.Parse(text, FormulaSymbols.Default);
            if (!parsed.Success || parsed.Formula!.Variables.Count != 0) return false;
            value = parsed.Formula.Evaluate(new FormulaContext(FormulaSymbols.Default));
            return double.IsNaN(value) || value < min || value > max;
        }
    }
}
