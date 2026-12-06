namespace Game.Shared.Vocabulary
{
    /// <summary>
    /// Why a status ended before its time (<c>StatusRemoved</c>); a status that runs out raises <c>StatusExpired</c> instead.
    /// VOCABULARY.md: "Status end reasons".
    /// </summary>
    public static class StatusEndReasons
    {
        /// <summary><c>removed</c>: a <c>remove_status</c> effect cleansed it (by id or tag).</summary>
        public const string Removed = "removed";

        /// <summary><c>died</c>: its bearer died; every status ends on death.</summary>
        public const string Died = "died";

        /// <summary><c>warped</c>: its bearer moved to another map (statuses keep only within one map instance, whose tick clock times them).</summary>
        public const string Warped = "warped";

        /// <summary><c>depleted</c>: a hit emptied its <c>absorb</c> pool (T-1002).</summary>
        public const string Depleted = "depleted";

        /// <summary><c>broken</c>: its bearer lost HP and the status has <c>breaks_on_damage</c> (T-1003).</summary>
        public const string Broken = "broken";

        /// <summary><c>aura_ended</c>: an aura held it and no longer covers its bearer (T-1007).</summary>
        public const string AuraEnded = "aura_ended";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(
            Removed,
            Died,
            Warped,
            Depleted,
            Broken,
            AuraEnded);
    }
}
