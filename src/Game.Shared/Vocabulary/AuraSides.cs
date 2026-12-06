namespace Game.Shared.Vocabulary
{
    /// <summary>
    /// Whom an aura covers (T-1007): the <c>side</c> of an <see cref="Game.Shared.Definitions.AuraDef"/>. VOCABULARY.md: "Aura sides".
    /// </summary>
    public static class AuraSides
    {
        /// <summary><c>party</c>: the bearer and the living members of its party on the same map instance within the aura's radius.</summary>
        public const string Party = "party";

        /// <summary><c>enemies</c>: the living entities of the other side within the aura's radius; never a player standing in a safe zone.</summary>
        public const string Enemies = "enemies";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(
            Party,
            Enemies);
    }
}
