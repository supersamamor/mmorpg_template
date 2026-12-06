namespace Game.Shared.Vocabulary
{
    /// <summary>
    /// The <c>mode</c> of a <c>teleport</c> effect (T-1005): a blink relative to the skill's target instead of a destination. Without a mode a
    /// teleport goes to its save point, a cell or a random cell, as before. VOCABULARY.md: "Teleport modes".
    /// </summary>
    public static class TeleportModes
    {
        /// <summary><c>behind_target</c>: the caster arrives on the cell behind the skill's target, seen from where it stands.</summary>
        public const string BehindTarget = "behind_target";

        /// <summary><c>away</c>: the caster moves <c>cells</c> cells straight away from the skill's target (without one: opposite to its facing).</summary>
        public const string Away = "away";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(
            BehindTarget,
            Away);
    }
}
