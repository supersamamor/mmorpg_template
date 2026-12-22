namespace Game.Shared.Vocabulary
{
    /// <summary>Kinds of map zones (map object type <c>zone</c>). VOCABULARY.md: "Map object types — zone kinds".</summary>
    public static class ZoneKinds
    {
        /// <summary><c>safe</c>: No combat.</summary>
        public const string Safe = "safe";

        /// <summary><c>pvp</c>: Player-versus-player allowed.</summary>
        public const string Pvp = "pvp";

        /// <summary><c>checkpoint</c> (T-1017): a dialogue opens for a player who walks into it.</summary>
        public const string Checkpoint = "checkpoint";

        /// <summary><c>stall</c> (T-1024): players may open a vending stall on its cells; it lies inside a <c>safe</c> zone.</summary>
        public const string Stall = "stall";

        /// <summary>
        /// <c>camera</c> (T-1043): while the player's own character stands in it, the client's camera is farther away, by the zone's
        /// <c>camera_distance_scale</c>. Display only: the server does nothing with it.
        /// </summary>
        public const string Camera = "camera";

        /// <summary>
        /// <c>capture</c> (T-1026): a capture point of a guild war: held by the team with more living fighters standing in it; a held point scores for its
        /// holder every second. Read only on a map a war is fought on.
        /// </summary>
        public const string Capture = "capture";

        /// <summary><c>team_base</c> (T-1026): where the fighters of one team (the zone's <c>team</c>, 1 or 2) arrive and respawn in a guild war.</summary>
        public const string TeamBase = "team_base";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(
            Safe,
            Pvp,
            Checkpoint,
            Stall,
            Camera,
            Capture,
            TeamBase);
    }

    /// <summary>What a map does with a monster that enters one of its <c>safe</c> zones (<c>MapDef.safe_zone_monsters</c>, T-1017). VOCABULARY.md: "Safe zone monster rules".</summary>
    public static class SafeZoneMonsterRules
    {
        /// <summary><c>ignore</c>: nothing (the default): the monster stands there and can neither hit a player in the zone nor be hit from it.</summary>
        public const string Ignore = "ignore";

        /// <summary><c>slay</c>: the monster dies at once, credited to no one: no EXP, no drops, no quest credit.</summary>
        public const string Slay = "slay";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(Ignore, Slay);
    }
}
