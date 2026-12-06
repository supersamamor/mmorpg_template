using System;
using Game.Shared.Formulas;
using Game.Shared.Random;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;

namespace Game.Shared.Effects
{
    /// <summary>
    /// Whether a trigger fires (T-1006, ARCHITECTURE §6.3): its <c>chance</c> with the numbers of the moment, and the roll. Pure: the caller (the
    /// world's trigger system) supplies the sheets, the stacks and the random source, and keeps the internal cooldowns and the caps.
    /// </summary>
    public static class TriggerRules
    {
        private static readonly int LevelSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.SkillLevel);
        private static readonly int HpPercentSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.HpPercent);
        private static readonly int TargetHpPercentSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.TargetHpPercent);
        private static readonly int StacksSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.Stacks);
        private static readonly int TargetStacksSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.TargetStacks);
        private static readonly int EventAmountSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.EventAmount);
        private static readonly int EventSpCostSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.EventSpCost);

        /// <summary>
        /// The value of the trigger's <c>chance</c>: the owner as caster variables, <paramref name="other"/> (the event's other party, if it
        /// is there) as <c>t_</c> variables, <c>level</c>, the two HP percents, the stacks of the trigger's <c>stacks_of</c> and the event's
        /// numbers. <paramref name="scratch"/> (on <see cref="FormulaSymbols.Default"/>) is overwritten. Allocates nothing.
        /// </summary>
        public static double Chance(CompiledTrigger trigger, FormulaContext scratch, StatSheet owner, StatSheet? other, int level, double ownerHpPercent,
            double otherHpPercent, int stacks, int otherStacks, double eventAmount, double eventSpCost)
        {
            if (trigger == null) throw new ArgumentNullException(nameof(trigger));
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            scratch.Clear();
            owner.WriteTo(scratch, asTarget: false);
            if (other != null)
            {
                other.WriteTo(scratch, asTarget: true);
                scratch[TargetHpPercentSlot] = otherHpPercent;
            }
            scratch[LevelSlot] = level;
            scratch[HpPercentSlot] = ownerHpPercent;
            scratch[StacksSlot] = stacks;
            scratch[TargetStacksSlot] = otherStacks;
            scratch[EventAmountSlot] = eventAmount;
            scratch[EventSpCostSlot] = eventSpCost;
            return trigger.Chance.Evaluate(scratch);
        }

        /// <summary>
        /// The roll, as <c>apply_status</c> does it: 0 or less never fires, 1 or more always, and only a chance strictly between draws from
        /// <paramref name="random"/> (it fires when the roll is below the chance).
        /// </summary>
        public static bool Fires(double chance, IRandom random)
        {
            if (random == null) throw new ArgumentNullException(nameof(random));
            if (!(chance > 0)) return false;
            return chance >= 1 || random.NextDouble() < chance;
        }
    }
}
