namespace Game.Shared.Vocabulary
{
    /// <summary>Why a monster gained or lost a target (<c>AggroGained</c>, <c>AggroLost</c>). VOCABULARY.md: "Aggro reasons".</summary>
    public static class AggroReasons
    {
        /// <summary><c>sighted</c>: gained: an aggressive monster saw a player within its aggro range.</summary>
        public const string Sighted = "sighted";

        /// <summary><c>attacked</c>: gained: the monster was damaged by the target.</summary>
        public const string Attacked = "attacked";

        /// <summary><c>taunted</c>: gained: a <c>taunt</c> effect of the target landed on the monster (T-1004).</summary>
        public const string Taunted = "taunted";

        /// <summary><c>threat</c>: gained: the target's threat on the monster grew above that of the one it was fighting (T-1004).</summary>
        public const string Threat = "threat";

        /// <summary><c>taunt_ended</c>: gained: a taunt ended and the monster went back to the target it had before it (T-1004).</summary>
        public const string TauntEnded = "taunt_ended";

        /// <summary><c>target_gone</c>: lost: the target left the map, died or was despawned.</summary>
        public const string TargetGone = "target_gone";

        /// <summary><c>leash</c>: lost: the monster got farther from home than its chase range.</summary>
        public const string Leash = "leash";

        /// <summary><c>unreachable</c>: lost: no path leads to the target (path search refused the chase).</summary>
        public const string Unreachable = "unreachable";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(
            Sighted,
            Attacked,
            Taunted,
            Threat,
            TauntEnded,
            TargetGone,
            Leash,
            Unreachable);
    }
}
