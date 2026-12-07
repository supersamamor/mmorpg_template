using System.Collections.Generic;
using Game.Shared.Formulas;
using Game.Shared.Vocabulary;

namespace Game.Shared.Definitions
{
    /// <summary>
    /// A buff or debuff. Duration and chance come from the <c>apply_status</c> effect that applies it.
    /// <c>immune</c>, <c>redirect</c>, <c>absorb</c> and <c>on_lethal</c> act, in that order, in the damage intake
    /// (T-1002, ARCHITECTURE §6.3): the one stage between a resolved hit and the bearer's HP. <c>on_struck</c> answers the attacker afterwards.
    /// </summary>
    public sealed record StatusDef : IDefinition
    {
        /// <summary>Id namespace for statuses.</summary>
        public const string IdPrefix = IdPrefixes.Status;

        /// <summary>Status id, e.g. <c>status.stun</c>.</summary>
        public string Id { get; init; } = string.Empty;

        /// <summary>Display name.</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>Display description.</summary>
        public string? Description { get; init; }

        /// <summary>True for a debuff (harmful), false for a buff.</summary>
        public bool Debuff { get; init; }

        /// <summary>Free-form tags for group cleansing via <see cref="RemoveStatusEffect.Tags"/>.</summary>
        public IReadOnlyList<string> Tags { get; init; } = Empty.List<string>();

        /// <summary>Maximum simultaneous stacks. Default 1 (re-applying refreshes).</summary>
        public int MaxStacks { get; init; } = 1;

        /// <summary>Effects applied once when the status starts; <c>modify_stat</c> effects last until it ends.</summary>
        public IReadOnlyList<EffectDef> OnApply { get; init; } = Empty.List<EffectDef>();

        /// <summary>Interval in milliseconds for <see cref="OnTick"/>. 0 means no ticking.</summary>
        public int TickIntervalMs { get; init; }

        /// <summary>Effects applied every <see cref="TickIntervalMs"/> while active (e.g. poison damage).</summary>
        public IReadOnlyList<EffectDef> OnTick { get; init; } = Empty.List<EffectDef>();

        /// <summary>True if the affected entity cannot move.</summary>
        public bool PreventsMove { get; init; }

        /// <summary>True if the affected entity cannot auto-attack.</summary>
        public bool PreventsAttack { get; init; }

        /// <summary>True if the affected entity cannot use skills.</summary>
        public bool PreventsSkills { get; init; }

        /// <summary>
        /// True (T-1003, a sleep): the status ends (<c>broken</c>) when its bearer loses HP to anything but this status's own effects. Damage that
        /// takes no HP (a miss, damage an <c>absorb</c> pool or <c>immune</c> took, a fully redirected hit) does not break it. Default false.
        /// </summary>
        public bool BreaksOnDamage { get; init; }

        /// <summary>
        /// A shield (T-1002): a pool of damage the status soaks before the bearer's HP, as a formula evaluated when the status is applied (the applier as
        /// caster, the bearer as <c>t_</c> target, <c>level</c>); floored, never below 0. A new stack adds its value to the pool; a refresh at
        /// <c>max_stacks</c> raises the pool to the new value if that is higher. The status ends (<c>depleted</c>) when a hit leaves the pool empty,
        /// or when its time is up. Null (default): no shield.
        /// </summary>
        [Formula]
        public string? Absorb { get; init; }

        /// <summary>True (T-1002): the bearer takes no damage while the status lasts (hits, skills and status ticks alike). Default false.</summary>
        public bool Immune { get; init; }

        /// <summary>
        /// A share from 0 to 1 of the bearer's damage that goes to the status's applier instead (T-1002), as a formula evaluated when the status is
        /// applied (clamped to 0–1; a constant outside it is a load error). Only while the applier is alive, on the same map instance and within
        /// <c>redirect_range</c> cells; the share is floored. Redirected damage is never redirected again and triggers no
        /// <c>on_struck</c>. Null (default): none.
        /// </summary>
        [Formula]
        public string? Redirect { get; init; }

        /// <summary>How far the applier may stand from the bearer for <c>redirect</c>, in cells (Chebyshev); at least 1 when it is set.</summary>
        public int RedirectRange { get; init; }

        /// <summary>
        /// Effects run on the bearer when damage would kill it (T-1002): it stays at 1 HP instead, then these run with the bearer as caster and target
        /// (for example a <c>heal</c>), and <c>lethal_cooldown_ms</c> starts. Nothing happens while the cooldown runs: the bearer dies.
        /// </summary>
        public IReadOnlyList<EffectDef> OnLethal { get; init; } = Empty.List<EffectDef>();

        /// <summary>
        /// Milliseconds before <c>on_lethal</c> can save the same bearer again. The cooldown belongs to the bearer and the status id, not to
        /// the active status: expiry, removal, re-application, death and a warp keep it. 0: no cooldown.
        /// </summary>
        public int LethalCooldownMs { get; init; }

        /// <summary>
        /// Effects run on an attacker whose hit landed on the bearer from within <c>struck_range</c> cells (T-1002), with the bearer as caster.
        /// They count as status damage (<c>status</c>: always lands, never crits, no swing). Not for status ticks, redirected damage or
        /// <c>on_struck</c> damage itself, and not for the hit that kills the bearer.
        /// </summary>
        public IReadOnlyList<EffectDef> OnStruck { get; init; } = Empty.List<EffectDef>();

        /// <summary>How far the attacker may stand for <c>on_struck</c>, in cells (Chebyshev). Default 1 (melee).</summary>
        public int StruckRange { get; init; } = DefaultStruckRange;

        /// <summary>The default <c>struck_range</c>: an adjacent attacker.</summary>
        public const int DefaultStruckRange = 1;

        /// <summary>
        /// Triggers (T-1006): active while the status lasts, with its bearer as owner and the level the status was applied with. Server only:
        /// never in the client bundle.
        /// </summary>
        public IReadOnlyList<TriggerDef> Triggers { get; init; } = Empty.List<TriggerDef>();

        /// <summary>
        /// Auras (T-1007): active while the status lasts, with its bearer as the aura's bearer and the level the status was applied with: how a
        /// monster, or a buffed player, gets an aura. A status an aura holds may not carry auras itself (no chains). Server only.
        /// </summary>
        public IReadOnlyList<AuraDef> Auras { get; init; } = Empty.List<AuraDef>();

        /// <summary>
        /// An outfit drawn on the bearer while the status lasts (<c>outfit.*</c>, T-1017): in the slots it covers it shows in place of the bearer's own choice, whether or not
        /// the bearer owns it and even while its outfits are hidden. <b>Looks only</b>, through the wardrobe's shown rule (ARCHITECTURE §7.5.2): the wardrobe itself is not
        /// changed, so the look is gone with the status. On players only; of two such statuses the one applied later shows. Null (default): none.
        /// </summary>
        public string? ShownOutfit { get; init; }

        /// <summary>UI icon (<c>icon.*</c>).</summary>
        public string? IconAssetKey { get; init; }

        /// <summary>Looping visual on the affected entity (<c>vfx.*</c>).</summary>
        public string? VfxAssetKey { get; init; }
    }
}
