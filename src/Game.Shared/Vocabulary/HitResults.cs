namespace Game.Shared.Vocabulary
{
    /// <summary>How one resolved attack landed (<c>DamageDealt</c> <c>Result</c>). VOCABULARY.md: "Hit results".</summary>
    public static class HitResults
    {
        /// <summary><c>hit</c>: the attack landed.</summary>
        public const string Hit = "hit";

        /// <summary><c>crit</c>: the attack landed as a critical hit.</summary>
        public const string Crit = "crit";

        /// <summary><c>miss</c>: the attack missed; the amount is 0.</summary>
        public const string Miss = "miss";

        /// <summary><c>status</c>: damage from a status's <c>on_tick</c> (poison): not an attack, so no swing is shown; it always lands (T-501).</summary>
        public const string Status = "status";

        /// <summary><c>immune</c>: the hit landed on a target with an <c>immune</c> status; the amount is 0 (T-1002).</summary>
        public const string Immune = "immune";

        /// <summary>
        /// <c>absorbed</c>: the hit landed and the target's statuses took all of its damage (an <c>absorb</c> pool, or a <c>redirect</c> of all of
        /// it); the amount is 0 (T-1002). A hit only partly soaked keeps its own result with the amount that got through.
        /// </summary>
        public const string Absorbed = "absorbed";

        /// <summary>
        /// <c>redirected</c>: the share of a hit on someone else that a <c>redirect</c> status sent to this target (T-1002): not an attack on it, so no
        /// swing; its source is the original attacker.
        /// </summary>
        public const string Redirected = "redirected";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(
            Hit,
            Crit,
            Miss,
            Status,
            Immune,
            Absorbed,
            Redirected);
    }
}
