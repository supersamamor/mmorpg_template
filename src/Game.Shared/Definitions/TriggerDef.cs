using System.Collections.Generic;
using Game.Shared.Formulas;
using Game.Shared.Vocabulary;

namespace Game.Shared.Definitions
{
    /// <summary>
    /// A trigger (a "proc", T-1006, ARCHITECTURE §6.3): "when <see cref="On"/> happens to its owner, run <see cref="Effects"/>". A passive skill's
    /// triggers are active while the skill is learned, at its learned level, with the player as owner; a status's while the status lasts, at the
    /// level it was applied with, with its bearer as owner. The owner is the caster of the effects. They run a moment after the event (the trigger
    /// system hears it on the event bus), as status effects: their damage always lands and is <c>status</c> damage, and nothing they do fires a
    /// trigger in turn.
    /// </summary>
    public sealed record TriggerDef
    {
        /// <summary>What it listens to: a <see cref="TriggerEvents"/> term.</summary>
        public string On { get; init; } = string.Empty;

        /// <summary>
        /// Probability 0–1 that it fires when its event comes, as a formula. Default <c>"1"</c>. A roll is drawn only when the value is strictly
        /// between 0 and 1, so 0 and 1 are exact conditions. It sees the owner as caster variables, the event's other party as <c>t_</c>
        /// variables, <c>level</c>, <c>hp_percent</c> / <c>t_hp_percent</c>, <c>event_amount</c>, <c>event_sp_cost</c> and, with
        /// <see cref="StacksOf"/>, <c>stacks</c> / <c>t_stacks</c>.
        /// </summary>
        [Formula]
        public string Chance { get; init; } = "1";

        /// <summary>
        /// Internal cooldown in milliseconds of simulated time: after it fired, this trigger of this owner does not fire again for that long.
        /// 0 (default): none. Kept per map instance: it starts over when the owner changes map and is not saved.
        /// </summary>
        public int CooldownMs { get; init; }

        /// <summary>Whom the effects run on: a <see cref="TriggerTargets"/> term. Default <c>self</c>.</summary>
        public string Target { get; init; } = TriggerTargets.Self;

        /// <summary>
        /// A status id: <see cref="Chance"/> then sees how many stacks of it the owner has as <c>stacks</c> and the event's other party as
        /// <c>t_stacks</c> (0 when absent), read when the trigger system decides. Null (default): both are 0.
        /// </summary>
        public string? StacksOf { get; init; }

        /// <summary>
        /// The effects, run by the effect runner with the owner as caster, once per target. Their formulas may read <c>event_amount</c> and
        /// <c>event_sp_cost</c>. Not allowed here: <c>teleport</c>, <c>summon</c>, <c>modify_stat</c> and the resets.
        /// </summary>
        public IReadOnlyList<EffectDef> Effects { get; init; } = Empty.List<EffectDef>();
    }
}
