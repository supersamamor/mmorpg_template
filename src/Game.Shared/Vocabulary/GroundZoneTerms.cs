namespace Game.Shared.Vocabulary
{
    /// <summary>
    /// Whom a ground zone acts on (T-1008): the <c>side</c> of a <see cref="Game.Shared.Definitions.ZoneEffect"/>, relative to the side of the
    /// zone's caster. VOCABULARY.md: "Ground zone sides". A ground zone is the area a <c>zone</c> effect leaves on the map; it has nothing to do
    /// with a map zone (<see cref="ZoneKinds"/>).
    /// </summary>
    public static class GroundZoneSides
    {
        /// <summary><c>enemies</c>: the living entities of the other side than the caster's; never a player standing in a safe zone.</summary>
        public const string Enemies = "enemies";

        /// <summary><c>allies</c>: the living entities of the caster's own side, the caster included.</summary>
        public const string Allies = "allies";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(
            Enemies,
            Allies);
    }

    /// <summary>When a ground zone acts (T-1008): which of its effect lists a <c>ZoneTriggered</c> event runs. VOCABULARY.md: "Ground zone phases".</summary>
    public static class GroundZonePhases
    {
        /// <summary><c>enter</c>: <c>on_enter</c>, on one entity that entered the armed zone (or was inside when it armed).</summary>
        public const string Enter = "enter";

        /// <summary><c>tick</c>: <c>on_tick</c>, on one entity inside the zone at an interval.</summary>
        public const string Tick = "tick";

        /// <summary><c>expire</c>: <c>on_expire</c>, once, on everybody inside when the zone's time is up.</summary>
        public const string Expire = "expire";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(
            Enter,
            Tick,
            Expire);
    }

    /// <summary>Why a ground zone ended (T-1008): the reason of a <c>ZoneEnded</c> event. VOCABULARY.md: "Ground zone end reasons".</summary>
    public static class GroundZoneEndReasons
    {
        /// <summary><c>expired</c>: its <c>duration_ms</c> is over (its <c>on_expire</c> ran).</summary>
        public const string Expired = "expired";

        /// <summary><c>spent</c>: its <c>on_enter</c> fired <c>max_triggers</c> times.</summary>
        public const string Spent = "spent";

        /// <summary><c>replaced</c>: a newer zone took its place under a cap (<c>zones.max_per_caster</c>, <c>zones.max_per_instance</c>).</summary>
        public const string Replaced = "replaced";

        /// <summary><c>caster_gone</c>: its caster left the map instance (a warp to another map, a logout, a despawn).</summary>
        public const string CasterGone = "caster_gone";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(
            Expired,
            Spent,
            Replaced,
            CasterGone);
    }
}
