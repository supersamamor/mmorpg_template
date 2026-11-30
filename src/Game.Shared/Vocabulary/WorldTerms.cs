namespace Game.Shared.Vocabulary
{
    /// <summary>
    /// A world's status on the server select (ADR-004, T-819): the <c>status</c> of each world in <c>GET /account/worlds</c>. VOCABULARY.md "World statuses". The thresholds are content
    /// (<c>balance.yaml</c> <c>worlds</c>); exact player counts are never sent.
    /// </summary>
    public static class WorldStatuses
    {
        /// <summary><c>normal</c>: open, with room.</summary>
        public const string Normal = "normal";

        /// <summary><c>busy</c>: open, with players at or above <c>worlds.busy_percent</c> of its player limit.</summary>
        public const string Busy = "busy";

        /// <summary><c>full</c>: players at or above its player limit; a new login gets <c>server_full</c> until someone leaves.</summary>
        public const string Full = "full";

        /// <summary><c>closed</c>: running, but closed to new logins (maintenance); a resume still gets back in.</summary>
        public const string Closed = "closed";

        /// <summary><c>offline</c>: stopped, or not heard from within <c>worlds.offline_after_ms</c>.</summary>
        public const string Offline = "offline";

        /// <summary>Every world status.</summary>
        public static readonly VocabularySet All = new VocabularySet(Normal, Busy, Full, Closed, Offline);
    }

    /// <summary>World ids the engine itself names, and the shape of one (ADR-004 point 1). A world id is operations configuration (<c>--world-id</c>), not a namespaced content id.</summary>
    public static class WorldIds
    {
        /// <summary><c>main</c>: the world of a process started without <c>--world-id</c>, and the world every character, guild and storage from before T-819 was put in.</summary>
        public const string Main = "main";

        /// <summary>The longest world id: a slug of <c>[a-z0-9-]</c>.</summary>
        public const int MaxLength = 24;

        /// <summary>The longest world name players see.</summary>
        public const int MaxNameLength = 20;

        /// <summary>True for 1 to <see cref="MaxLength"/> characters of <c>a-z</c>, <c>0-9</c> and <c>-</c>, with no <c>-</c> first or last.</summary>
        public static bool IsValid(string? id)
        {
            if (id is null || id.Length < 1 || id.Length > MaxLength || id[0] == '-' || id[id.Length - 1] == '-') return false;
            foreach (var c in id)
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-')) return false;
            return true;
        }
    }
}
