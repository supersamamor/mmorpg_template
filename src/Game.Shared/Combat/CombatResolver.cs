using System;
using Game.Shared.Formulas;
using Game.Shared.Random;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;

namespace Game.Shared.Combat
{
    /// <summary>
    /// Resolves one attack (auto-attack or skill damage effect) into hit/miss, crit, element and final damage, using only
    /// content formulas and tables (<see cref="CombatRules"/>) and the injected <see cref="IRandom"/>. Deterministic:
    /// the same rules, inputs and random sequence always give the same results. One resolver per simulation thread; it
    /// owns a reusable <see cref="FormulaContext"/> and allocates nothing per call. Not thread-safe.
    /// </summary>
    /// <remarks>
    /// <para><b>Pipeline</b> (<see cref="BreakdownSteps"/> names in brackets):</para>
    /// <list type="number">
    /// <item>Fill the formula context: attacker as caster variables, defender as <c>t_</c> variables, then
    /// <c>weapon_atk</c>, <c>refine</c> and <c>level</c> (skill level) from the <see cref="AttackContext"/>.</item>
    /// <item>Physical attacks only: hit chance = <c>hit_chance</c> clamped to
    /// [<c>min_hit_chance</c>, <c>max_hit_chance</c>] [hit_chance]; draw one <see cref="IRandom.NextDouble"/> [hit_roll];
    /// the attack lands when roll &lt; chance. A miss ends here with damage 0 and draws nothing else.</item>
    /// <item>Physical hits only: crit chance = <c>crit_chance</c> clamped to [<c>min_crit_chance</c>,
    /// <c>max_crit_chance</c>] [crit_chance]; draw one more roll [crit_roll]; critical when roll &lt; chance.</item>
    /// <item>Magic attacks (a damage effect with <c>magic: true</c>) always land and never crit, and draw no rolls:
    /// <c>hit</c>/<c>flee</c>/<c>crit</c> are physical stats in the vocabulary.</item>
    /// <item>Damage with <see cref="AttackContext.AlwaysHits"/> (a status tick, T-501) is not an attack either: it lands, never crits and draws
    /// no rolls, physical or magic.</item>
    /// <item>Damage = <c>physical_damage</c> or <c>magic_damage</c> [defense] × skill multiplier [skill_multiplier] ×
    /// element multiplier [element_multiplier] × each <see cref="IDamageModifier"/> [its name] × the attacker's <c>damage_dealt</c> and the
    /// defender's <c>damage_taken</c> (each (100 + stat) / 100, never below 0) × crit multiplier [crit_multiplier] = [raw]. When recording,
    /// [base] is the damage formula with <c>t_def</c> and <c>t_mdef</c> set to 0, so base → defense shows the defense reduction.</item>
    /// <item>Damage options of the effect (T-1001). <c>ignore_def</c>: the damage formula alone sees <c>t_def</c> and <c>t_mdef</c> scaled by
    /// 1 − its value (clamped to 0–1; defence below 0 is left as it is); every other formula sees the real ones. <c>true_damage</c>: as
    /// <c>ignore_def</c> 1, and the element multiplier is 1 whatever the table says. <c>always_crit</c>: a hit that lands is critical and the
    /// crit roll is not drawn (magic and status damage included; the hit roll of a physical attack is still drawn).</item>
    /// <item>Crit multiplier: <c>crit_multiplier</c> + the attacker's <c>crit_damage</c> / 100, never below 0.</item>
    /// <item>The situation variables <c>hp_percent</c>, <c>t_hp_percent</c>, <c>distance</c> and <c>carried_weight</c> come from the
    /// <see cref="AttackContext"/> and are there for every formula of the attack.</item>
    /// <item>A fixed <c>amount</c> (T-1006) replaces all of the above: the hit lands for exactly that many HP (floored, at most
    /// <c>max_damage</c>, 0 or less is 0), is never critical, draws no roll and has an element multiplier of 1.</item>
    /// <item>The trigger variables <c>event_amount</c> and <c>event_sp_cost</c> come from the <see cref="AttackContext"/> too (0 outside a trigger).</item>
    /// <item>Final [final]: element multiplier 0 → 0 (immune). Otherwise |raw| is floored (with a 1e-9 tolerance for binary
    /// fractions such as 1.05) and clamped to [<c>min_damage</c>, <c>max_damage</c>]; a negative raw value (negative element
    /// multiplier) keeps its sign and heals. So <c>min_damage</c> applies to landed, non-immune hits only; a miss is 0.</item>
    /// </list>
    /// </remarks>
    public sealed class CombatResolver
    {
        private const double FloorTolerance = 1e-9;

        private static readonly int WeaponAtkSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.WeaponAtk);
        private static readonly int RefineSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.Refine);
        private static readonly int SkillLevelSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.SkillLevel);
        private static readonly int TargetDefSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.TargetPrefix + DerivedStats.Def);
        private static readonly int TargetMdefSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.TargetPrefix + DerivedStats.Mdef);
        private static readonly int HpPercentSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.HpPercent);
        private static readonly int TargetHpPercentSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.TargetHpPercent);
        private static readonly int DistanceSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.Distance);
        private static readonly int CarriedWeightSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.CarriedWeight);
        private static readonly int StacksSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.Stacks);
        private static readonly int TargetStacksSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.TargetStacks);
        private static readonly int EventAmountSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.EventAmount);
        private static readonly int EventSpCostSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.EventSpCost);
        private static readonly int CritDamageStat = StatIndex.IndexOf(DerivedStats.CritDamage);
        private static readonly int DamageDealtStat = StatIndex.IndexOf(DerivedStats.DamageDealt);
        private static readonly int DamageTakenStat = StatIndex.IndexOf(DerivedStats.DamageTaken);

        private readonly CombatRules _rules;
        private readonly IRandom _random;
        private readonly FormulaContext _formulaContext = new FormulaContext(FormulaSymbols.Default);

        /// <summary>Creates a resolver.</summary>
        /// <param name="rules">Compiled combat content.</param>
        /// <param name="random">Random source for hit and crit rolls.</param>
        public CombatResolver(CombatRules rules, IRandom random)
        {
            _rules = rules ?? throw new ArgumentNullException(nameof(rules));
            _random = random ?? throw new ArgumentNullException(nameof(random));
        }

        /// <summary>Resolves one attack. See the class remarks for the exact steps and roll order.</summary>
        /// <param name="context">The attack. Its sheets must be set; it is not modified (except its <see cref="AttackContext.Breakdown"/>).</param>
        public AttackResult Resolve(AttackContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (context.Attacker == null || context.Defender == null)
                throw new ArgumentException("Attacker and Defender sheets are required.", nameof(context));

            var balance = _rules.Balance;
            var record = context.Breakdown;
            record?.Clear();

            var f = _formulaContext;
            f.Clear();
            context.Attacker.WriteTo(f, asTarget: false);
            context.Defender.WriteTo(f, asTarget: true);
            f[WeaponAtkSlot] = context.WeaponAtk;
            f[RefineSlot] = context.Refine;
            f[SkillLevelSlot] = context.SkillLevel;
            f[HpPercentSlot] = context.AttackerHpPercent;
            f[TargetHpPercentSlot] = context.DefenderHpPercent;
            f[DistanceSlot] = context.Distance;
            f[CarriedWeightSlot] = context.CarriedWeight;
            f[StacksSlot] = context.AttackerStacks;
            f[TargetStacksSlot] = context.DefenderStacks;
            f[EventAmountSlot] = context.EventAmount;
            f[EventSpCostSlot] = context.EventSpCost;

            var effect = context.Effect;
            if (effect != null && effect.Amount != null)
            {
                // A fixed amount (T-1006): no roll, no damage formula, no element table, no multipliers. 0 or less is no damage at all.
                var amount = effect.Amount.Evaluate(f) * ScaleOf(context);
                var exact = double.IsNaN(amount) || amount <= 0 ? 0 : (int)Math.Min(Math.Floor(amount + FloorTolerance), Math.Max(0, balance.MaxDamage));
                record?.Add(BreakdownSteps.Final, exact);
                return new AttackResult(true, false, context.Element, 1, exact, record);
            }

            var trueDamage = effect != null && effect.TrueDamage;
            var alwaysCrit = effect != null && effect.AlwaysCrit;
            var element = context.Element;
            var elementMultiplier = trueDamage ? 1 : _rules.ElementMultiplier(element, context.DefendingElement);
            var magic = context.IsMagic;
            var crit = alwaysCrit;

            if (!magic && !context.AlwaysHits)
            {
                var hitChance = Clamp(_rules.HitChance.Evaluate(f), balance.MinHitChance, balance.MaxHitChance);
                var hitRoll = _random.NextDouble();
                record?.Add(BreakdownSteps.HitChance, hitChance);
                record?.Add(BreakdownSteps.HitRoll, hitRoll);
                if (hitRoll >= hitChance)
                {
                    record?.Add(BreakdownSteps.Final, 0);
                    return new AttackResult(false, false, element, elementMultiplier, 0, record);
                }

                if (!alwaysCrit)
                {
                    var critChance = Clamp(_rules.CritChance.Evaluate(f), balance.MinCritChance, balance.MaxCritChance);
                    var critRoll = _random.NextDouble();
                    record?.Add(BreakdownSteps.CritChance, critChance);
                    record?.Add(BreakdownSteps.CritRoll, critRoll);
                    crit = critRoll < critChance;
                }
            }

            // Pierce (T-1001): only the damage formula sees the scaled defence, so formulas.yaml needs no pierce variable.
            var formula = magic ? _rules.MagicDamage : _rules.PhysicalDamage;
            var def = f[TargetDefSlot];
            var mdef = f[TargetMdefSlot];
            var ignored = trueDamage ? 1 : effect == null ? 0 : Share(effect.IgnoreDef.Evaluate(f));
            if (ignored > 0)
            {
                if (def > 0) f[TargetDefSlot] = def * (1 - ignored);
                if (mdef > 0) f[TargetMdefSlot] = mdef * (1 - ignored);
            }
            var afterDefense = formula.Evaluate(f);
            if (record != null)
            {
                f[TargetDefSlot] = 0;
                f[TargetMdefSlot] = 0;
                record.Add(BreakdownSteps.Base, formula.Evaluate(f));
                record.Add(BreakdownSteps.Defense, afterDefense);
            }
            f[TargetDefSlot] = def;
            f[TargetMdefSlot] = mdef;

            var skillMultiplier = effect == null ? 1 : effect.Multiplier.Evaluate(f);
            record?.Add(BreakdownSteps.Skill, skillMultiplier);
            record?.Add(BreakdownSteps.Element, elementMultiplier);
            var raw = afterDefense * skillMultiplier * elementMultiplier;

            var modifiers = context.Modifiers;
            for (var i = 0; i < modifiers.Count; i++)
            {
                var m = modifiers[i].GetMultiplier(context);
                if (double.IsNaN(m) || double.IsInfinity(m)) m = 1;
                record?.Add(modifiers[i].Name, m);
                raw *= m;
            }

            var dealt = context.Attacker.GetMultiplier(DamageDealtStat);
            if (dealt != 1)
            {
                record?.Add(BreakdownSteps.DamageDealt, dealt);
                raw *= dealt;
            }
            var taken = context.Defender.GetMultiplier(DamageTakenStat);
            if (taken != 1)
            {
                record?.Add(BreakdownSteps.DamageTaken, taken);
                raw *= taken;
            }

            var scale = ScaleOf(context);
            if (scale != 1)
            {
                record?.Add(BreakdownSteps.ChainFalloff, scale);
                raw *= scale;
            }

            var critMultiplier = 1.0;
            if (crit)
            {
                critMultiplier = _rules.CritMultiplier.Evaluate(f);
                var critDamage = context.Attacker.Get(CritDamageStat);
                if (critDamage != 0) critMultiplier = Math.Max(0, critMultiplier + critDamage / StatSheet.PercentScale);
            }
            record?.Add(BreakdownSteps.Crit, critMultiplier);
            raw *= critMultiplier;
            record?.Add(BreakdownSteps.Raw, raw);

            var damage = FinalDamage(raw, elementMultiplier, balance.MinDamage, balance.MaxDamage);
            record?.Add(BreakdownSteps.Final, damage);
            return new AttackResult(true, crit, element, elementMultiplier, damage, record);
        }

        /// <summary>The context's <see cref="AttackContext.Scale"/> as a multiplier that cannot turn damage into healing: not a number or below 0 is 0.</summary>
        private static double ScaleOf(AttackContext context)
        {
            var scale = context.Scale;
            return scale == 1 ? 1 : double.IsNaN(scale) || scale < 0 ? 0 : scale;
        }

        private static int FinalDamage(double raw, double elementMultiplier, int minDamage, int maxDamage)
        {
            if (elementMultiplier == 0) return 0;
            var magnitude = Clamp(Math.Floor(Math.Abs(raw) + FloorTolerance), minDamage, maxDamage);
            var value = (int)magnitude;
            return raw < 0 ? -value : value;
        }

        private static double Clamp(double value, double min, double max) => Math.Min(Math.Max(value, min), max);

        /// <summary>A share from 0 to 1; anything that is not a number counts as 0.</summary>
        private static double Share(double value) => double.IsNaN(value) ? 0 : Clamp(value, 0, 1);
    }
}
