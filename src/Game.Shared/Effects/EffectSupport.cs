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

        /// <summary>A trigger with <c>target: self</c> (T-1006): its owner is caster and target.</summary>
        TriggerSelf,

        /// <summary>A trigger with <c>target: other</c> (T-1006): its owner is the caster, the event's other party the target.</summary>
        TriggerOther,

        /// <summary>A trigger with <c>target: party</c> (T-1006): its owner is the caster; the targets are the owner and its party members.</summary>
        TriggerParty,

        /// <summary>A list of a ground zone with <c>side: enemies</c> (T-1008): the zone's caster is the caster, an entity of the other side the target.</summary>
        ZoneEnemies,

        /// <summary>A list of a ground zone with <c>side: allies</c> (T-1008): the zone's caster is the caster; the targets are its own side, itself included.</summary>
        ZoneAllies,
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
    /// beside a destination). Triggers (T-1006, <see cref="CheckTrigger"/>): a trigger's own fields, and in its effects no <c>teleport</c>,
    /// <c>summon</c>, <c>modify_stat</c> or reset; a <c>reduce_cooldown</c> that takes nothing off or a constant amount out of range; a
    /// <c>damage</c> with <c>amount</c> beside an option the amount switches off. Auras (T-1007, <see cref="CheckAura"/> and
    /// <see cref="CheckHeld"/>): an aura's own fields, and a status that cannot be held without a timer. Ground zones, chains and random picks
    /// (T-1008): a <c>zone</c> anywhere but directly in a skill's effects, on the wrong side for its skill or with fields that cannot work
    /// (and over the caps of <c>balance.yaml</c> <c>zones</c>: <see cref="CheckZoneCaps"/>); a <c>chain</c> inside an <c>area</c>, a
    /// <c>chain</c> or a zone list that already runs on several entities, without an entity to start from, or with <c>jumps</c> / <c>range</c>
    /// below 1 or a constant <c>falloff</c> below 0; a <c>random</c> inside a <c>random</c>, with fewer than two choices, a weight out of
    /// range or nothing in any choice; and <c>modify_stat</c> or a reset inside any of them.
    /// </summary>
    public static class EffectSupport
    {
        /// <summary>
        /// Null when <paramref name="effect"/> can run at <paramref name="site"/> (<paramref name="inArea"/>: inside an <c>area</c>), else why not.
        /// <paramref name="ownerStatusId"/> is the status the list belongs to (status sites); <paramref name="skillFriendly"/> the owning skill's
        /// <c>target.friendly</c> (skill sites); <paramref name="areaFriendly"/> the <c>friendly</c> of the <c>area</c> the effect stands in
        /// (<paramref name="inArea"/> only).
        /// </summary>
        /// <remarks>
        /// T-1008. <paramref name="inArea"/> also stands for the children of a <c>chain</c> and for a ground zone's <c>on_tick</c> and
        /// <c>on_expire</c>: every list that runs on several entities. <paramref name="parent"/> is the effect type the effect stands directly
        /// in (<c>area</c>, <c>chain</c>, <c>random</c>, or <c>zone</c> for a zone's three lists); null when it stands directly in the
        /// list of its site. The children of a <c>random</c> are checked where the <c>random</c> stands. For a zone's lists
        /// <paramref name="skillFriendly"/> and <paramref name="areaFriendly"/> are "the zone's side is <c>allies</c>".
        /// </remarks>
        public static string? Check(EffectDef effect, EffectSite site, bool inArea, string? ownerStatusId = null, bool? skillFriendly = null,
            bool? areaFriendly = null, string? parent = null)
        {
            var zoneList = site == EffectSite.ZoneEnemies || site == EffectSite.ZoneAllies;
            var status = site == EffectSite.StatusOnApply || site == EffectSite.StatusOnTick || site == EffectSite.StatusOnLethal ||
                site == EffectSite.StatusOnStruck;
            // Outside an area these sites aim at the caster itself: a consumable's user, a self skill's caster, the bearer of an on_lethal.
            var trigger = site == EffectSite.TriggerSelf || site == EffectSite.TriggerOther || site == EffectSite.TriggerParty;
            // A party trigger's targets are the owner and its own side: for what must aim at somebody else, they count as the caster itself.
            var onSelf = !inArea && (site == EffectSite.Item || site == EffectSite.Service || site == EffectSite.SelfSkill ||
                site == EffectSite.StatusOnLethal || site == EffectSite.TriggerSelf || site == EffectSite.TriggerParty || site == EffectSite.ZoneAllies);
            switch (effect)
            {
                case ModifyStatEffect _:
                    return site == EffectSite.StatusOnApply && !inArea && parent == null
                        ? null
                        : "modify_stat lasts as long as a status: it is allowed only directly in a status's on_apply";
                case AreaEffect area:
                    if (inArea)
                        return parent == null || parent == EffectTypes.Area
                            ? "an area inside an area is not supported"
                            : "an area is not supported here: it stands in a chain, or in a zone's on_tick or on_expire, which already run on several entities";
                    if (skillFriendly.HasValue && area.Friendly != skillFriendly.Value)
                        return zoneList
                            ? "the area's friendly (" + Bool(area.Friendly) + ") must match the zone's side (" + Side(skillFriendly.Value) + ")"
                            : "the area's friendly (" + Bool(area.Friendly) + ") must match the skill's target.friendly (" + Bool(skillFriendly.Value) + ")";
                    if (area.Radius < 0) return "radius must not be negative";
                    return null;
                case ZoneEffect zone:
                    return Zone(zone, site, inArea, skillFriendly, parent);
                case ChainEffect chain:
                    if (inArea)
                        return "a chain is not supported here: it stands in an area, in another chain, or in a zone's on_tick or on_expire, which already run on several entities";
                    if (site == EffectSite.GroundSkill)
                        return "a chain starts from an entity, but a ground skill's own effects aim at a cell: aim the skill at an entity";
                    if (chain.Jumps < 1) return "jumps is how many times the chain jumps after its first target: it must be at least 1";
                    if (chain.Range < 1) return "range is how many cells a jump reaches: it must be at least 1";
                    if (ConstantOutside(chain.Falloff, 0, double.MaxValue, out var falloff))
                        return "falloff is what each jump multiplies the chain's damage by: it must not be below 0, not " +
                            falloff.ToString("R", CultureInfo.InvariantCulture);
                    if (chain.Effects.Count == 0) return "a chain needs at least one effect";
                    return null;
                case RandomEffect random:
                    return Random(random, parent);
                case TeleportEffect teleport:
                    if (status || trigger || zoneList || inArea) return "teleport moves its caster: it is allowed only directly in a skill or a consumable";
                    if (!string.IsNullOrEmpty(teleport.Mode)) return Blink(teleport, site);
                    if (teleport.Cells != 0) return "cells is how far a teleport with mode: away goes: it has no meaning without that mode";
                    if (teleport.ToSavePoint) return null;
                    if (teleport.X.HasValue != teleport.Y.HasValue) return "give both x and y, or neither";
                    if (!string.IsNullOrEmpty(teleport.MapId) && !teleport.X.HasValue) return "a teleport to another map needs x and y";
                    return null;
                case SummonEffect summon:
                    if (status || trigger || zoneList || inArea) return "summon is allowed only directly in a skill or a consumable";
                    if (summon.Count < 1) return "count must be at least 1";
                    if (summon.DurationMs.HasValue && summon.DurationMs.Value <= 0) return "duration_ms must be above 0 when given";
                    return null;
                case OpenServiceEffect open:
                    if (site != EffectSite.SelfSkill || inArea || parent != null)
                        return "open_service opens a panel for its caster: it is allowed only directly in a skill the caster uses on itself (target.range 0, not ground)";
                    // An unknown service is the vocabulary rule's error (vocab.unknown); a known one must be one a skill can open.
                    if (ServiceIds.All.Contains(open.Service) && !ServiceIds.BySkill.Contains(open.Service))
                        return "the service '" + open.Service + "' needs its NPC: a skill can open only " + string.Join(", ", ServiceIds.BySkill.Ordered);
                    return null;
                case ResetStatsEffect _:
                case ResetSkillsEffect _:
                    return (site == EffectSite.Item || site == EffectSite.Service) && !inArea && parent == null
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
                    if (damage.Amount != null && FixedAmount(damage) is { } fixedAmount) return fixedAmount;
                    if (ConstantOutside(damage.IgnoreDef, 0, 1, out var share))
                        return "ignore_def is the share of the target's defence ignored: it must be from 0 to 1, not " +
                            share.ToString("R", CultureInfo.InvariantCulture);
                    if (Leech("leech_hp", damage.LeechHp, onSelf) is { } leechHp) return leechHp;
                    if (Leech("leech_sp", damage.LeechSp, onSelf) is { } leechSp) return leechSp;
                    if (Stacks(damage.StacksOf, damage.Multiplier, damage.IgnoreDef, damage.LeechHp, damage.LeechSp, damage.Amount ?? "0") is { } damageStacks) return damageStacks;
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
                case ReduceCooldownEffect reduce:
                    if (ConstantOutside(reduce.Ms, 0, double.MaxValue, out var cut))
                        return "ms is the time taken off a cooldown: it must not be below 0, not " + cut.ToString("R", CultureInfo.InvariantCulture);
                    if (ConstantOutside(reduce.Percent, 0, 100, out var percent))
                        return "percent is the share of the time left taken off a cooldown: it must be from 0 to 100, not " +
                            percent.ToString("R", CultureInfo.InvariantCulture);
                    if (ConstantZero(reduce.Ms) && ConstantZero(reduce.Percent)) return "reduce_cooldown needs ms or percent above 0: it takes nothing off as it is";
                    break;
                case ReviveEffect revive:
                    if (site != EffectSite.EntitySkill || inArea || parent != null || skillFriendly != true)
                        return "revive brings a dead player of the caster's side back: it is allowed only directly in a skill aimed at an entity with target.friendly";
                    if (revive.HpPercent < 1 || revive.HpPercent > 100) return "hp_percent is the share of max HP the target comes back with: it must be from 1 to 100";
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

        /// <summary>
        /// The fields of one trigger (T-1006) that cannot work as written, as (path inside the trigger, why not) pairs; empty when all is well.
        /// An unknown <c>on</c> or <c>target</c> is the vocabulary rule's error and a bad formula the formula rule's; the effects go through
        /// <see cref="Check"/> with the site <see cref="SiteOf"/> gives.
        /// </summary>
        public static IReadOnlyList<KeyValuePair<string, string>> CheckTrigger(TriggerDef trigger)
        {
            if (trigger == null) throw new ArgumentNullException(nameof(trigger));
            List<KeyValuePair<string, string>>? problems = null;
            void Add(string path, string problem) =>
                (problems ??= new List<KeyValuePair<string, string>>()).Add(new KeyValuePair<string, string>(path, problem));

            if (ConstantOutside(trigger.Chance, 0, 1, out var chance))
                Add("chance", "chance is the probability that the trigger fires: it must be from 0 to 1, not " + chance.ToString("R", CultureInfo.InvariantCulture));
            else if (ConstantZero(trigger.Chance))
                Add("chance", "a chance of 0 never fires: the trigger does nothing as it is");
            if (trigger.CooldownMs < 0) Add("cooldown_ms", "cooldown_ms must not be negative");
            if (trigger.Effects.Count == 0) Add("effects", "a trigger needs at least one effect");
            var reads = ReadsStacks(trigger.Chance);
            var named = !string.IsNullOrEmpty(trigger.StacksOf);
            if (reads && !named) Add("chance", "stacks and t_stacks count the stacks of the status named by stacks_of: this trigger has none, so they would always be 0");
            if (named && !reads) Add("stacks_of", "stacks_of names a status, but the trigger's chance reads neither stacks nor t_stacks");
            if (trigger.On == TriggerEvents.Kill && trigger.Target == TriggerTargets.Other)
            {
                // The other party of a kill is dead: only an area, which takes the place it died on as its center, can do anything there.
                for (var i = 0; i < trigger.Effects.Count; i++)
                    if (!(trigger.Effects[i] is AreaEffect))
                        Add("effects[" + i + "]", trigger.Effects[i].Type + " needs a living target, but the other party of a kill is dead: use target self or party, or an area around the place it died");
            }
            return problems ?? (IReadOnlyList<KeyValuePair<string, string>>)Array.Empty<KeyValuePair<string, string>>();
        }

        /// <summary>
        /// The fields of one aura (T-1007) that cannot work as written, as (path inside the aura, why not) pairs; empty when all is well. An
        /// unknown <c>side</c> is the vocabulary rule's error and an unknown <c>status_id</c> a missing reference; what the status itself must
        /// be is <see cref="CheckHeld"/>.
        /// </summary>
        public static IReadOnlyList<KeyValuePair<string, string>> CheckAura(AuraDef aura)
        {
            if (aura == null) throw new ArgumentNullException(nameof(aura));
            List<KeyValuePair<string, string>>? problems = null;
            void Add(string path, string problem) =>
                (problems ??= new List<KeyValuePair<string, string>>()).Add(new KeyValuePair<string, string>(path, problem));

            if (aura.Radius < 1) Add("radius", "radius is how many cells the aura reaches from its bearer: it must be at least 1");
            if (string.IsNullOrEmpty(aura.StatusId)) Add("status_id", "an aura needs a status_id: the status it holds on those it covers");
            if (aura.OnlyDebuffed && aura.Side == AuraSides.Party)
                Add("only_debuffed", "only_debuffed picks the enemies that have a debuff: it has no meaning on side party");
            return problems ?? (IReadOnlyList<KeyValuePair<string, string>>)Array.Empty<KeyValuePair<string, string>>();
        }

        /// <summary>
        /// Why an aura cannot hold <paramref name="status"/> (T-1007), or null when it can. A held status has no timer and comes back as long as
        /// its bearer is covered, so what ends a status early, or counts its applications, cannot work on it: <c>auras</c> of its own (an aura
        /// would hold up an aura: no chains), an <c>absorb</c> pool (emptied, it would be refilled at the next refresh: a shield without end),
        /// <c>breaks_on_damage</c> (broken, it would be back a moment later) and <c>max_stacks</c> above 1 (it is held once and never stacks).
        /// </summary>
        public static string? CheckHeld(StatusDef status)
        {
            if (status == null) throw new ArgumentNullException(nameof(status));
            if (status.Auras.Count > 0)
                return "an aura's status may not carry auras itself (" + status.Id + " has auras): an aura does not hold up another aura";
            if (status.Absorb != null)
                return "an aura's status has no timer and is held again as long as its bearer is covered: the absorb pool of " + status.Id +
                    " would be refilled each time it is emptied";
            if (status.BreaksOnDamage)
                return "an aura's status has no timer and is held again as long as its bearer is covered: breaks_on_damage of " + status.Id +
                    " would end it only until the next refresh";
            if (status.MaxStacks > 1)
                return "an aura's status is held once and never stacks: max_stacks of " + status.Id + " is " +
                    status.MaxStacks.ToString(CultureInfo.InvariantCulture);
            return null;
        }

        /// <summary>The site a trigger's effects run at, by its <c>target</c>; null for a target that is no <see cref="TriggerTargets"/> term.</summary>
        public static EffectSite? SiteOf(TriggerDef trigger)
        {
            if (trigger == null) throw new ArgumentNullException(nameof(trigger));
            switch (trigger.Target)
            {
                case TriggerTargets.Self: return EffectSite.TriggerSelf;
                case TriggerTargets.Other: return EffectSite.TriggerOther;
                case TriggerTargets.Party: return EffectSite.TriggerParty;
                default: return null;
            }
        }

        private static string Bool(bool value) => value ? "true" : "false";

        private static string Side(bool allies) => allies ? GroundZoneSides.Allies : GroundZoneSides.Enemies;

        /// <summary>The most a choice of a <c>random</c> may weigh (T-1008): the sum of a list's weights then stays far below what one draw covers.</summary>
        public const int MaxRandomWeight = 1000000;

        /// <summary>
        /// Why a <c>zone</c> cannot work (T-1008): anywhere but directly in a skill's effects; on the other side than its skill aims at; a
        /// field out of range; a field without the list it belongs to; no list at all. An unknown <c>side</c> is the vocabulary rule's error
        /// and the caps of <c>balance.yaml</c> are <see cref="CheckZoneCaps"/>.
        /// </summary>
        private static string? Zone(ZoneEffect zone, EffectSite site, bool inArea, bool? skillFriendly, string? parent)
        {
            var inSkill = site == EffectSite.EntitySkill || site == EffectSite.SelfSkill || site == EffectSite.GroundSkill;
            if (!inSkill || inArea || parent != null)
                return "zone leaves an area on the ground when a skill resolves: it is allowed only directly in a skill's effects";
            if (GroundZoneSides.All.Contains(zone.Side) && skillFriendly.HasValue && (zone.Side == GroundZoneSides.Allies) != skillFriendly.Value)
                return "the zone's side (" + zone.Side + ") must match the skill's target.friendly (" + Bool(skillFriendly.Value) + "): " +
                    GroundZoneSides.Allies + " with true, " + GroundZoneSides.Enemies + " with false";
            if (zone.Radius < 0) return "radius must not be negative";
            if (zone.ArmDelayMs < 0) return "arm_delay_ms must not be negative";
            if (ConstantOutside(zone.DurationMs, 1, double.MaxValue, out var duration))
                return "duration_ms is how long the zone stays once armed: it must be at least 1, not " + duration.ToString("R", CultureInfo.InvariantCulture);
            if (zone.OnEnter.Count == 0 && zone.OnTick.Count == 0 && zone.OnExpire.Count == 0)
                return "a zone needs on_enter, on_tick or on_expire: it does nothing as it is";
            if (zone.OnTick.Count > 0 && zone.TickIntervalMs <= 0) return "on_tick needs a tick_interval_ms above 0";
            if (zone.OnTick.Count == 0 && zone.TickIntervalMs != 0) return "tick_interval_ms has no meaning without on_tick";
            if (zone.MaxTriggers.HasValue)
            {
                if (zone.MaxTriggers.Value < 1) return "max_triggers must be at least 1 when given";
                if (zone.OnEnter.Count == 0) return "max_triggers counts how often on_enter fires: it has no meaning without on_enter";
            }
            if ((zone.OnlyMoving || zone.OnlyCasting) && zone.OnEnter.Count == 0 && zone.OnTick.Count == 0)
                return (zone.OnlyMoving ? "only_moving" : "only_casting") + " picks whom on_enter and on_tick take: it has no meaning with on_expire alone";
            return null;
        }

        /// <summary>
        /// Why a <c>zone</c> is over the limits of <c>balance.yaml</c> <c>zones</c> (T-1008), or null: a <c>radius</c> above
        /// <c>max_radius</c>, an <c>arm_delay_ms</c> or a constant <c>duration_ms</c> above <c>max_duration_ms</c>. A computed duration is
        /// clamped when the zone is placed.
        /// </summary>
        public static string? CheckZoneCaps(ZoneEffect zone, ZoneBalanceDef caps)
        {
            if (zone == null) throw new ArgumentNullException(nameof(zone));
            if (caps == null) throw new ArgumentNullException(nameof(caps));
            if (zone.Radius > caps.MaxRadius)
                return "radius " + zone.Radius.ToString(CultureInfo.InvariantCulture) + " is above zones.max_radius (" +
                    caps.MaxRadius.ToString(CultureInfo.InvariantCulture) + ") of balance.yaml";
            if (zone.ArmDelayMs > caps.MaxDurationMs)
                return "arm_delay_ms " + zone.ArmDelayMs.ToString(CultureInfo.InvariantCulture) + " is above zones.max_duration_ms (" +
                    caps.MaxDurationMs.ToString(CultureInfo.InvariantCulture) + ") of balance.yaml";
            if (ConstantOutside(zone.DurationMs, double.MinValue, caps.MaxDurationMs, out var duration) && !double.IsNaN(duration))
                return "duration_ms " + duration.ToString("R", CultureInfo.InvariantCulture) + " is above zones.max_duration_ms (" +
                    caps.MaxDurationMs.ToString(CultureInfo.InvariantCulture) + ") of balance.yaml";
            return null;
        }

        /// <summary>
        /// Why a <c>random</c> cannot work (T-1008): inside another <c>random</c>, fewer than two choices, a weight outside 1 to
        /// <see cref="MaxRandomWeight"/>, or no effect in any choice. Its children are checked where it stands.
        /// </summary>
        private static string? Random(RandomEffect random, string? parent)
        {
            if (parent == EffectTypes.Random) return "a random inside a random is not supported: give the outer one more choices";
            if (random.Choices.Count < 2) return "a random picks one of its choices: it needs at least two";
            var any = false;
            for (var i = 0; i < random.Choices.Count; i++)
            {
                var choice = random.Choices[i];
                if (choice == null) return "choices[" + i.ToString(CultureInfo.InvariantCulture) + "] is empty: a choice is a map with weight and effects";
                if (choice.Weight < 1 || choice.Weight > MaxRandomWeight)
                    return "choices[" + i.ToString(CultureInfo.InvariantCulture) + "].weight must be a whole number from 1 to " +
                        MaxRandomWeight.ToString(CultureInfo.InvariantCulture) + ", not " + choice.Weight.ToString(CultureInfo.InvariantCulture);
                any |= choice.Effects.Count > 0;
            }
            return any ? null : "a random needs an effect in at least one choice: it does nothing as it is";
        }

        /// <summary>
        /// Why a <c>damage</c> with <c>amount</c> cannot work (T-1006): the amount replaces the damage formula, so an option that shapes that
        /// formula's result beside it would silently do nothing. A constant amount below 1 deals nothing.
        /// </summary>
        private static string? FixedAmount(DamageEffect damage)
        {
            if (ConstantOutside(damage.Amount!, 1, double.MaxValue, out var amount))
                return "amount is the damage dealt: it must be at least 1, not " + amount.ToString("R", CultureInfo.InvariantCulture);
            string? beside = damage.Magic ? "magic"
                : damage.TrueDamage ? "true_damage"
                : damage.AlwaysCrit ? "always_crit"
                : damage.Element != null ? "element"
                : damage.Hits != 1 ? "hits"
                : !ConstantIs(damage.Multiplier, 1) ? "multiplier"
                : !ConstantZero(damage.IgnoreDef) ? "ignore_def"
                : null;
            return beside == null ? null
                : beside + " has no meaning beside amount: a fixed amount is dealt as it is, without the damage formula, the element table or a critical hit";
        }

        /// <summary>True when <paramref name="text"/> is a formula without variables whose value is 0.</summary>
        private static bool ConstantZero(string text) => ConstantIs(text, 0);

        private static bool ConstantIs(string text, double expected)
        {
            var parsed = Formula.Parse(text, FormulaSymbols.Default);
            return parsed.Success && parsed.Formula!.Variables.Count == 0 && parsed.Formula.Evaluate(new FormulaContext(FormulaSymbols.Default)) == expected;
        }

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
            for (var i = 0; i < formulas.Length && !reads; i++) reads = ReadsStacks(formulas[i]);
            var named = !string.IsNullOrEmpty(stacksOf);
            if (reads && !named) return "stacks and t_stacks count the stacks of the status named by stacks_of: this effect has none, so they would always be 0";
            if (named && !reads) return "stacks_of names a status, but no formula of this effect reads stacks or t_stacks";
            return null;
        }

        /// <summary>True when the formula <paramref name="text"/> reads <c>stacks</c> or <c>t_stacks</c>; one that does not parse is the formula rule's error.</summary>
        private static bool ReadsStacks(string text)
        {
            var parsed = Formula.Parse(text, FormulaSymbols.Default);
            return parsed.Success && (parsed.Formula!.Variables.Contains(FormulaVariables.Stacks) || parsed.Formula.Variables.Contains(FormulaVariables.TargetStacks));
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
