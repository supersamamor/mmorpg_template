using System.Collections.Generic;

namespace Game.Shared.Vocabulary
{
    /// <summary>Variables formulas may read (whitelist). VOCABULARY.md: "Formula variables (whitelist)".</summary>
    public static class FormulaVariables
    {
        /// <summary><c>base_level</c>: caster base level.</summary>
        public const string BaseLevel = "base_level";

        /// <summary><c>job_level</c>: caster job level.</summary>
        public const string JobLevel = "job_level";

        /// <summary><c>weapon_atk</c>: attack of the caster's equipped weapon.</summary>
        public const string WeaponAtk = "weapon_atk";

        /// <summary><c>refine</c>: refine level of the relevant equipment.</summary>
        public const string Refine = "refine";

        /// <summary><c>level</c>: skill level.</summary>
        public const string SkillLevel = "level";

        /// <summary>
        /// <c>stat_value</c>: current value of the primary stat being raised. Only valid in the stat point cost
        /// formula (<see cref="Game.Shared.Definitions.ProgressionBalanceDef.StatPointCost"/>), so it is not in <see cref="All"/>.
        /// </summary>
        public const string StatValue = "stat_value";

        /// <summary><c>exp</c>: the party's part of a kill's base or job EXP (T-902). Only valid in <c>party_exp</c>, so it is not in <see cref="All"/>.</summary>
        public const string Exp = "exp";

        /// <summary><c>share_count</c>: how many members share the kill (T-902). Only valid in <c>party_exp</c>.</summary>
        public const string ShareCount = "share_count";

        /// <summary><c>level_spread</c>: the highest base level of those members minus the lowest (T-902). Only valid in <c>party_exp</c>.</summary>
        public const string LevelSpread = "level_spread";

        /// <summary>The party EXP share's variables (T-902).</summary>
        public static readonly VocabularySet PartyShare = new VocabularySet(Exp, ShareCount, LevelSpread);

        /// <summary><c>t_</c>: prefix that turns a caster variable into the target's (<c>t_def</c>, <c>t_vit</c>).</summary>
        public const string TargetPrefix = "t_";

        /// <summary><c>t_level</c>: target base level (documented example of a target variable).</summary>
        public const string TargetLevel = "t_level";

        /// <summary>Caster variables: levels, every stat id, <c>weapon_atk</c>, <c>refine</c>.</summary>
        public static readonly VocabularySet Caster = VocabularySet.Union(
            new VocabularySet(BaseLevel, JobLevel),
            Stats.All,
            new VocabularySet(WeaponAtk, Refine));

        /// <summary>Target variables: <see cref="TargetPrefix"/> + each caster variable, plus <c>t_level</c>.</summary>
        public static readonly VocabularySet Target = BuildTarget();

        /// <summary>Skill variables.</summary>
        public static readonly VocabularySet Skill = new VocabularySet(SkillLevel);

        /// <summary><c>hp_percent</c>: the caster's HP as a percent of its maximum, 0 to 100 (T-1001).</summary>
        public const string HpPercent = "hp_percent";

        /// <summary><c>t_hp_percent</c>: the target's HP as a percent of its maximum, 0 to 100 (T-1001).</summary>
        public const string TargetHpPercent = "t_hp_percent";

        /// <summary><c>distance</c>: cells between caster and target (Chebyshev), 0 on the same cell (T-1001).</summary>
        public const string Distance = "distance";

        /// <summary><c>carried_weight</c>: the weight the caster carries (a player's inventory weight; 0 for everything else) (T-1001).</summary>
        public const string CarriedWeight = "carried_weight";

        /// <summary>
        /// <c>stacks</c>: how many stacks the caster has of the status the effect names with <c>stacks_of</c> (T-1003); 0 when it has none, and
        /// for an effect without <c>stacks_of</c>.
        /// </summary>
        public const string Stacks = "stacks";

        /// <summary><c>t_stacks</c>: how many stacks the target has of the status the effect names with <c>stacks_of</c> (T-1003); 0 as for <see cref="Stacks"/>.</summary>
        public const string TargetStacks = "t_stacks";

        /// <summary>
        /// Situation variables (T-1001): what the fight looks like at the moment an effect or an attack resolves. Supplied to effect formulas and
        /// the combat formulas only, so they are refused where nothing fills them (costs, timings, modifiers, derived stats).
        /// </summary>
        public static readonly VocabularySet Situation = new VocabularySet(HpPercent, TargetHpPercent, Distance, CarriedWeight, Stacks, TargetStacks);

        /// <summary>Caster, target and skill variables: what a formula outside a fight may use (<see cref="All"/> without <see cref="Situation"/>).</summary>
        public static readonly VocabularySet Standing = VocabularySet.Union(Caster, Target, Skill);

        /// <summary>
        /// <c>event_amount</c>: in a trigger (T-1006), the damage of the event that fired it (the HP the hit took); 0 for an event without damage
        /// and outside a trigger.
        /// </summary>
        public const string EventAmount = "event_amount";

        /// <summary><c>event_sp_cost</c>: in a trigger (T-1006), the SP the skill of a <c>skill_used</c> event cost its caster; 0 otherwise.</summary>
        public const string EventSpCost = "event_sp_cost";

        /// <summary>
        /// Trigger variables (T-1006): what the event that fired a trigger carried. Supplied to a trigger's <c>chance</c> and to the formulas of
        /// its effects only, so they are refused everywhere else.
        /// </summary>
        public static readonly VocabularySet TriggerEvent = new VocabularySet(EventAmount, EventSpCost);

        /// <summary>Standing and situation variables: what a formula of a fight outside a trigger may use (<see cref="All"/> without <see cref="TriggerEvent"/>).</summary>
        public static readonly VocabularySet Fighting = VocabularySet.Union(Standing, Situation);

        /// <summary>Every variable a formula may use: caster, target, skill, situation, then trigger.</summary>
        public static readonly VocabularySet All = VocabularySet.Union(Fighting, TriggerEvent);

        private static VocabularySet BuildTarget()
        {
            var names = new List<string>();
            foreach (var name in Caster) names.Add(TargetPrefix + name);
            names.Add(TargetLevel);
            return new VocabularySet(names.ToArray());
        }
    }
}
