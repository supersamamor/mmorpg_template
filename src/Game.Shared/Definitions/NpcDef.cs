using Game.Shared.Vocabulary;

namespace Game.Shared.Definitions
{
    /// <summary>A non-player character. Placement and facing come from the map's logic grid.</summary>
    public sealed record NpcDef : IDefinition
    {
        /// <summary>Id namespace for NPCs.</summary>
        public const string IdPrefix = IdPrefixes.Npc;

        /// <summary>NPC id, e.g. <c>npc.guide</c>.</summary>
        public string Id { get; init; } = string.Empty;

        /// <summary>Display name.</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>Display title shown under the name, e.g. "Guide".</summary>
        public string? Title { get; init; }

        /// <summary>Dialogue started when a player talks to the NPC (<c>dialogue.*</c>).</summary>
        public string? DialogueId { get; init; }

        /// <summary>
        /// The schedule the NPC keeps (<c>schedule.*</c>, T-1017): it stands on its map only while the schedule is active on the server's calendar (ARCHITECTURE §6.12), and
        /// is gone otherwise, with whatever dialogue or shop a player had open with it. Null (default): always there.
        /// </summary>
        public string? ScheduleId { get; init; }

        /// <summary>3D model (<c>model.*</c>).</summary>
        public string? ModelAssetKey { get; init; }

        /// <summary>Default dialogue portrait (<c>portrait.*</c>).</summary>
        public string? PortraitAssetKey { get; init; }
    }
}
