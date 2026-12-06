using System.Collections.Generic;
using Game.Shared.Definitions;

namespace Game.Shared.Formulas
{
    /// <summary>One formula string inside a definition.</summary>
    /// <param name="Path">YAML path inside the definition's file, in the loader's format (<c>effects[0].multiplier</c>).</param>
    /// <param name="Text">The formula source.</param>
    /// <param name="Symbols">Narrower variable set this field must compile with, or null for the default whitelist.</param>
    public sealed record FormulaSource(string Path, string Text, FormulaSymbols? Symbols = null);

    /// <summary>
    /// Lists every formula string in a definition, with its YAML path, so validation and engine code can compile
    /// them without knowing where formulas live. Explicit (no reflection) to stay trim/AOT-safe: when a definition
    /// or effect type gains a formula field, add it here. Effect formulas and the combat formulas use the whole whitelist; formulas evaluated
    /// outside a fight (derived stats, costs, timings, modifiers) are checked against <see cref="FormulaSymbols.Standing"/>, so a situation
    /// variable there (<c>hp_percent</c>, <c>distance</c>, ...) is a load error instead of a silent 0 (T-1001). The trigger variables
    /// (<c>event_amount</c>, <c>event_sp_cost</c>; T-1006) are allowed in a trigger's <c>chance</c> and effects only: every other formula of a
    /// fight is checked against <see cref="FormulaSymbols.Fighting"/>.
    /// </summary>
    public static class FormulaSources
    {
        /// <summary>Formulas in <c>content/formulas.yaml</c>.</summary>
        /// <param name="set">The formula set.</param>
        public static IReadOnlyList<FormulaSource> Of(FormulaSetDef set)
        {
            var list = new List<FormulaSource>();
            foreach (var pair in set.Derived) list.Add(new FormulaSource("derived." + pair.Key, pair.Value, FormulaSymbols.Standing));
            list.Add(new FormulaSource("physical_damage", set.PhysicalDamage, FormulaSymbols.Fighting));
            list.Add(new FormulaSource("magic_damage", set.MagicDamage, FormulaSymbols.Fighting));
            list.Add(new FormulaSource("hit_chance", set.HitChance, FormulaSymbols.Fighting));
            list.Add(new FormulaSource("crit_chance", set.CritChance, FormulaSymbols.Fighting));
            list.Add(new FormulaSource("party_exp", set.PartyExp, FormulaSymbols.PartyShare));
            return list;
        }

        /// <summary>Formulas in <c>content/balance.yaml</c>, each limited to the one variable that makes sense for it.</summary>
        /// <param name="balance">The balance set.</param>
        public static IReadOnlyList<FormulaSource> Of(BalanceDef balance)
        {
            var p = balance.Progression;
            return new[]
            {
                new FormulaSource("progression.stat_points_per_base_level", p.StatPointsPerBaseLevel, FormulaSymbols.BaseLevelOnly),
                new FormulaSource("progression.skill_points_per_job_level", p.SkillPointsPerJobLevel, FormulaSymbols.JobLevelOnly),
                new FormulaSource("progression.stat_point_cost", p.StatPointCost, FormulaSymbols.StatValueOnly),
                new FormulaSource("combat.crit_multiplier", balance.Combat.CritMultiplier, FormulaSymbols.Fighting),
            };
        }

        /// <summary>Formulas in a skill: costs, timings, effects and passive modifiers.</summary>
        /// <param name="skill">The skill.</param>
        public static IReadOnlyList<FormulaSource> Of(SkillDef skill)
        {
            var list = new List<FormulaSource>
            {
                new FormulaSource("sp_cost", skill.SpCost, FormulaSymbols.Standing),
                new FormulaSource("currency_cost", skill.CurrencyCost, FormulaSymbols.Standing),
                new FormulaSource("cast_time_ms", skill.CastTimeMs, FormulaSymbols.Standing),
                new FormulaSource("cooldown_ms", skill.CooldownMs, FormulaSymbols.Standing),
            };
            AddEffects(list, "effects", skill.Effects);
            AddModifiers(list, "passive_modifiers", skill.PassiveModifiers);
            AddTriggers(list, skill.Triggers);
            return list;
        }

        /// <summary>Formulas in an item: consumable effects, equipment and card modifiers.</summary>
        /// <param name="item">The item.</param>
        public static IReadOnlyList<FormulaSource> Of(ItemDef item)
        {
            var list = new List<FormulaSource>();
            if (item.Consumable != null) AddEffects(list, "consumable.effects", item.Consumable.Effects);
            if (item.Equip != null) AddModifiers(list, "equip.modifiers", item.Equip.Modifiers);
            if (item.Card != null) AddModifiers(list, "card.modifiers", item.Card.Modifiers);
            return list;
        }

        /// <summary>Formulas in a job: stat bonuses.</summary>
        /// <param name="job">The job.</param>
        public static IReadOnlyList<FormulaSource> Of(JobDef job)
        {
            var list = new List<FormulaSource>();
            AddModifiers(list, "stat_bonuses", job.StatBonuses);
            return list;
        }

        /// <summary>Formulas in a status: its effect lists, and <c>absorb</c> and <c>redirect</c> (T-1002).</summary>
        /// <param name="status">The status.</param>
        public static IReadOnlyList<FormulaSource> Of(StatusDef status)
        {
            var list = new List<FormulaSource>();
            AddEffects(list, "on_apply", status.OnApply);
            AddEffects(list, "on_tick", status.OnTick);
            AddEffects(list, "on_lethal", status.OnLethal);
            AddEffects(list, "on_struck", status.OnStruck);
            // Evaluated when the status is applied, by the effect runner: the applier, the bearer as target, level and the situation.
            if (status.Absorb != null) list.Add(new FormulaSource("absorb", status.Absorb, FormulaSymbols.Fighting));
            if (status.Redirect != null) list.Add(new FormulaSource("redirect", status.Redirect, FormulaSymbols.Fighting));
            AddTriggers(list, status.Triggers);
            return list;
        }

        private static void AddModifiers(List<FormulaSource> list, string path, IReadOnlyList<ModifierDef> modifiers)
        {
            for (var i = 0; i < modifiers.Count; i++) list.Add(new FormulaSource(path + "[" + i + "].value", modifiers[i].Value, FormulaSymbols.Standing));
        }

        /// <summary>A trigger's <c>chance</c> and effects (T-1006): the whole whitelist, the trigger variables included.</summary>
        private static void AddTriggers(List<FormulaSource> list, IReadOnlyList<TriggerDef> triggers)
        {
            for (var i = 0; i < triggers.Count; i++)
            {
                list.Add(new FormulaSource("triggers[" + i + "].chance", triggers[i].Chance));
                AddEffects(list, "triggers[" + i + "].effects", triggers[i].Effects, null);
            }
        }

        private static void AddEffects(List<FormulaSource> list, string path, IReadOnlyList<EffectDef> effects) =>
            AddEffects(list, path, effects, FormulaSymbols.Fighting);

        private static void AddEffects(List<FormulaSource> list, string path, IReadOnlyList<EffectDef> effects, FormulaSymbols? symbols)
        {
            for (var i = 0; i < effects.Count; i++)
            {
                var at = path + "[" + i + "].";
                switch (effects[i])
                {
                    case DamageEffect damage:
                        list.Add(new FormulaSource(at + "multiplier", damage.Multiplier, symbols));
                        list.Add(new FormulaSource(at + "ignore_def", damage.IgnoreDef, symbols));
                        list.Add(new FormulaSource(at + "leech_hp", damage.LeechHp, symbols));
                        list.Add(new FormulaSource(at + "leech_sp", damage.LeechSp, symbols));
                        if (damage.Amount != null) list.Add(new FormulaSource(at + "amount", damage.Amount, symbols));
                        break;
                    case HealEffect heal:
                        list.Add(new FormulaSource(at + "amount", heal.Amount, symbols));
                        break;
                    case RestoreSpEffect restore:
                        list.Add(new FormulaSource(at + "amount", restore.Amount, symbols));
                        break;
                    case ApplyStatusEffect apply:
                        list.Add(new FormulaSource(at + "chance", apply.Chance, symbols));
                        list.Add(new FormulaSource(at + "duration_ms", apply.DurationMs, symbols));
                        break;
                    case TauntEffect taunt:
                        list.Add(new FormulaSource(at + "duration_ms", taunt.DurationMs, symbols));
                        break;
                    case ReduceCooldownEffect reduce:
                        list.Add(new FormulaSource(at + "ms", reduce.Ms, symbols));
                        list.Add(new FormulaSource(at + "percent", reduce.Percent, symbols));
                        break;
                    case ModifyStatEffect modify:
                        list.Add(new FormulaSource(at + "modifier.value", modify.Modifier.Value, symbols));
                        break;
                    case AreaEffect area:
                        AddEffects(list, at + "effects", area.Effects, symbols);
                        break;
                    case ChainEffect chain:   // T-1008
                        list.Add(new FormulaSource(at + "falloff", chain.Falloff, symbols));
                        AddEffects(list, at + "effects", chain.Effects, symbols);
                        break;
                    case RandomEffect random:
                        for (var c = 0; c < random.Choices.Count; c++)
                            if (random.Choices[c] != null) AddEffects(list, at + "choices[" + c + "].effects", random.Choices[c].Effects, symbols);
                        break;
                    case ZoneEffect zone:
                        // Evaluated when the zone is placed, with its caster and the skill level only: no target, no situation.
                        list.Add(new FormulaSource(at + "duration_ms", zone.DurationMs, FormulaSymbols.Standing));
                        AddEffects(list, at + "on_enter", zone.OnEnter, symbols);
                        AddEffects(list, at + "on_tick", zone.OnTick, symbols);
                        AddEffects(list, at + "on_expire", zone.OnExpire, symbols);
                        break;
                }
            }
        }
    }
}
