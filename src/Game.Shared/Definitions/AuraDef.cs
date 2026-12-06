using Game.Shared.Vocabulary;

namespace Game.Shared.Definitions
{
    /// <summary>
    /// An aura (T-1007, ARCHITECTURE §6.3): its bearer keeps the status <see cref="StatusId"/> on those of <see cref="Side"/> who stand within
    /// <see cref="Radius"/> cells of it, for as long as they do. A passive skill's auras are active while the skill is learned, at its learned
    /// level, with the player as bearer; a status's while the status lasts, at the level it was applied with, with the status's bearer as the
    /// aura's bearer. The status is <em>held</em>: it has no timer, the aura's bearer is its applier, and it ends (<c>aura_ended</c>) when its
    /// entity is no longer covered. Server only: never in the client bundle.
    /// </summary>
    public sealed record AuraDef
    {
        /// <summary>Whom it covers: an <see cref="AuraSides"/> term.</summary>
        public string Side { get; init; } = string.Empty;

        /// <summary>How far it reaches from its bearer, in cells (Chebyshev). At least 1.</summary>
        public int Radius { get; init; }

        /// <summary>The status held on those it covers.</summary>
        public string StatusId { get; init; } = string.Empty;

        /// <summary>
        /// True (only with <c>side: enemies</c>): the status is held only on an enemy that has at least one debuff no aura holds. Default false.
        /// </summary>
        public bool OnlyDebuffed { get; init; }
    }
}
