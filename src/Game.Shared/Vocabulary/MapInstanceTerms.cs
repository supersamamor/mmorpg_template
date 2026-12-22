namespace Game.Shared.Vocabulary
{
    /// <summary>How a map's instances are shared (T-1020, <c>MapDef.instance</c>). VOCABULARY.md: "Map instance modes".</summary>
    public static class MapInstanceModes
    {
        /// <summary><c>shared</c>: one instance for everyone on the world (the default).</summary>
        public const string Shared = "shared";

        /// <summary><c>party</c>: a private instance per party (a player in no party is a party of one), made when its first member walks in.</summary>
        public const string Party = "party";

        /// <summary><c>duo</c>: a private instance per duo bond (T-1021): only two bonded characters who both play now may enter, whatever party they are in.</summary>
        public const string Duo = "duo";

        /// <summary><c>war</c>: a private instance per match of a guild war (T-1026): only the fighters the war gave a place may enter, each at its team's base.</summary>
        public const string War = "war";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(Shared, Party, Duo, War);
    }

    /// <summary>When a character that cleared a private map may start it again (T-1020, <c>MapDef.lockout</c>). VOCABULARY.md: "Instance lockouts".</summary>
    public static class InstanceLockouts
    {
        /// <summary><c>none</c>: at once.</summary>
        public const string None = "none";

        /// <summary><c>daily</c>: from the next game day (the calendar's daily reset).</summary>
        public const string Daily = "daily";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(None, Daily);
    }

    /// <summary>Why a warp into a private map was refused (T-1020): the <c>Reason</c> of a <c>WarpRejected</c>, sent to the owner as a <c>rejected</c> <c>move</c>. VOCABULARY.md: "Instance reasons".</summary>
    public static class InstanceReasons
    {
        /// <summary><c>party_too_large</c>: the character's party has more members than the map's <c>max_players</c>.</summary>
        public const string PartyTooLarge = "party_too_large";

        /// <summary><c>instance_full</c>: the party's instance already holds <c>max_players</c> characters.</summary>
        public const string InstanceFull = "instance_full";

        /// <summary><c>locked_out</c>: the character has cleared this map since the last daily reset and is not part of the instance it would enter.</summary>
        public const string LockedOut = "locked_out";

        /// <summary><c>in_combat</c>: the character dealt or took damage too recently.</summary>
        public const string InCombat = "in_combat";

        /// <summary><c>instances_busy</c>: the world runs as many private instances as it may; try again later.</summary>
        public const string InstancesBusy = "instances_busy";

        /// <summary><c>no_bond</c>: the map is a duo's (<c>instance: duo</c>, T-1021) and the character has no duo bond.</summary>
        public const string NoBond = "no_bond";

        /// <summary><c>partner_away</c>: the map is a duo's and the character's partner does not play now.</summary>
        public const string PartnerAway = "partner_away";

        /// <summary><c>no_match</c>: the map is a guild war's (<c>instance: war</c>, T-1026) and the character has no place in a match on it.</summary>
        public const string NoMatch = "no_match";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(PartyTooLarge, InstanceFull, LockedOut, InCombat, InstancesBusy, NoBond, PartnerAway, NoMatch);
    }

    /// <summary>Why a private instance closes (T-1020): the <c>Reason</c> of an <c>InstanceClosing</c>. VOCABULARY.md: "Instance close reasons".</summary>
    public static class InstanceCloseReasons
    {
        /// <summary><c>expired</c>: its <c>lifetime_seconds</c> are over.</summary>
        public const string Expired = "expired";

        /// <summary><c>empty</c>: nobody was inside for <c>empty_grace_seconds</c>.</summary>
        public const string Empty = "empty";

        /// <summary><c>cleared</c>: it was cleared <c>cleared_grace_seconds</c> ago.</summary>
        public const string Cleared = "cleared";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(Expired, Empty, Cleared);
    }
}
