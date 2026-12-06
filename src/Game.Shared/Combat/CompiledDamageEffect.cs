using System;
using Game.Shared.Definitions;
using Game.Shared.Formulas;

namespace Game.Shared.Combat
{
    /// <summary>
    /// A <see cref="DamageEffect"/> with its multiplier formula compiled. Compile once at load (per skill effect) and keep it;
    /// <see cref="AttackContext.Effect"/> points at it for skill hits.
    /// </summary>
    public sealed class CompiledDamageEffect
    {
        private CompiledDamageEffect(DamageEffect source, Formula multiplier, Formula ignoreDef, Formula? leechHp, Formula? leechSp, Formula? amount)
        {
            Amount = amount;
            Source = source;
            Multiplier = multiplier;
            IgnoreDef = ignoreDef;
            LeechHp = leechHp;
            LeechSp = leechSp;
        }

        /// <summary>The content record.</summary>
        public DamageEffect Source { get; }

        /// <summary>True to use the magic damage formula.</summary>
        public bool Magic => Source.Magic;

        /// <summary>Element override, or null to use the attacker's element.</summary>
        public string? Element => Source.Element;

        /// <summary>Multiplier formula; variable <c>level</c> is the skill level.</summary>
        public Formula Multiplier { get; }

        /// <summary>Share of the target's defence ignored, 0 to 1 (the resolver clamps it).</summary>
        public Formula IgnoreDef { get; }

        /// <summary>Share of the HP the hit took that goes to the caster's HP (T-1003); null when the effect leeches none (a constant 0 or less).</summary>
        public Formula? LeechHp { get; }

        /// <summary>Share of the HP the hit took that goes to the caster's SP (T-1003); null when the effect leeches none.</summary>
        public Formula? LeechSp { get; }

        /// <summary>The fixed amount the hit deals instead of the damage formula (T-1006); null for a hit that goes through the formula.</summary>
        public Formula? Amount { get; }

        /// <summary>True when a landed hit is always critical.</summary>
        public bool AlwaysCrit => Source.AlwaysCrit;

        /// <summary>True for true damage: no defence, no element table.</summary>
        public bool TrueDamage => Source.TrueDamage;

        /// <summary>Compiles <paramref name="effect"/>. Throws <see cref="FormulaException"/> for an invalid formula (validated content never has one).</summary>
        /// <param name="effect">The damage effect.</param>
        public static CompiledDamageEffect Compile(DamageEffect effect)
        {
            if (effect == null) throw new ArgumentNullException(nameof(effect));
            return new CompiledDamageEffect(effect, Formula.Compile(effect.Multiplier), Formula.Compile(effect.IgnoreDef), Leech(effect.LeechHp),
                Leech(effect.LeechSp), effect.Amount == null ? null : Formula.Compile(effect.Amount));
        }

        /// <summary>The leech formula, or null for one that can never give anything (no variables and a value of 0 or less): most effects.</summary>
        private static Formula? Leech(string text)
        {
            var formula = Formula.Compile(text);
            if (formula.Variables.Count != 0) return formula;
            return formula.Evaluate(new FormulaContext(FormulaSymbols.Default)) > 0 ? formula : null;
        }
    }
}
