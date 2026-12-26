using System.Collections.Generic;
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

        /// <summary>3D model (<c>model.*</c>). With a <see cref="Look"/> it is only drawn where the look cannot be (a theme without the character bodies).</summary>
        public string? ModelAssetKey { get; init; }

        /// <summary>
        /// The NPC as a person on the player kit (T-1100, D-1093 option A, ARCHITECTURE §7.5.1): drawn like a player's character, one surface. Null (default): drawn by
        /// <see cref="ModelAssetKey"/>. Display only: nothing here changes a rule.
        /// </summary>
        public NpcLookDef? Look { get; init; }

        /// <summary>Default dialogue portrait (<c>portrait.*</c>).</summary>
        public string? PortraitAssetKey { get; init; }
    }

    /// <summary>
    /// An NPC's look (T-1100): the same ids as a player's appearance (<c>appearance.yaml</c>), the colour of the body's cloth, and pieces merged into the body like a
    /// job's. Cosmetic only.
    /// </summary>
    public sealed record NpcLookDef
    {
        /// <summary>A <see cref="Vocabulary.Genders"/> term.</summary>
        public string Gender { get; init; } = string.Empty;

        /// <summary>Skin tone (<c>skin.*</c>).</summary>
        public string Skin { get; init; } = string.Empty;

        /// <summary>Face of the gender (<c>face.*</c>).</summary>
        public string Face { get; init; } = string.Empty;

        /// <summary>Hairstyle of the gender (<c>hair.*</c>).</summary>
        public string Hair { get; init; } = string.Empty;

        /// <summary>Hair colour (<c>haircolor.*</c>).</summary>
        public string HairColor { get; init; } = string.Empty;

        /// <summary>A job (<c>job.*</c>) whose cloth colour the NPC wears (a lead in its job's uniform). Not its pieces: those are listed in <see cref="Pieces"/>.</summary>
        public string? JobId { get; init; }

        /// <summary>Colour of the body's cloth as <c>#RRGGBB</c>, for an NPC that wears no job's colour. Not with <see cref="JobId"/>. Neither: the cloth as painted.</summary>
        public string? ClothColor { get; init; }

        /// <summary>Pieces merged into the body (held props, headgear, a job's head piece), always drawn.</summary>
        public IReadOnlyList<NpcPieceDef> Pieces { get; init; } = Empty.List<NpcPieceDef>();
    }

    /// <summary>One piece of an NPC's look.</summary>
    public sealed record NpcPieceDef
    {
        /// <summary>Piece model (<c>model.*</c>): <c>attach</c> or <c>skinned</c> in the theme manifest, like worn equipment.</summary>
        public string ModelAssetKey { get; init; } = string.Empty;
    }
}
