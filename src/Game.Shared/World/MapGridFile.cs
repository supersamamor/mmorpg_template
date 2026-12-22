using System;
using System.Collections.Generic;

namespace Game.Shared.World
{
    /// <summary>
    /// The on-disk logic grid of one map: <c>content/maps/&lt;name&gt;.grid.json</c> (ARCHITECTURE §5.3).
    /// Written by the Godot exporter (T-208) or the <c>grid from-ascii</c> tool; read by the content loader and
    /// turned into a <see cref="MapGrid"/>. JSON keys are the <c>snake_case</c> names of these members.
    /// </summary>
    public sealed record MapGridFile
    {
        /// <summary>The only <see cref="FormatVersion"/> this build reads.</summary>
        public const int CurrentFormatVersion = 1;

        /// <summary>Largest accepted <see cref="Width"/> or <see cref="Height"/>, in cells.</summary>
        public const int MaxSize = 4096;

        /// <summary>Format version; starts at 1. The loader rejects any version it does not know.</summary>
        public int FormatVersion { get; init; } = CurrentFormatVersion;

        /// <summary>Id of the map this grid belongs to (<c>map.*</c>); must equal the id of the <c>MapDef</c> that names the file.</summary>
        public string MapId { get; init; } = string.Empty;

        /// <summary>Columns, 1 to 4096.</summary>
        public int Width { get; init; }

        /// <summary>Rows, 1 to 4096.</summary>
        public int Height { get; init; }

        /// <summary>
        /// Base64 of one byte per cell, row-major (<c>index = y * width + x</c>). Bit <c>i</c> is the <c>i</c>-th term of
        /// <c>CellFlags.All</c> (bit 0 <c>walkable</c>, bit 1 <c>blocks_los</c>); other bits must be 0.
        /// </summary>
        public string Cells { get; init; } = string.Empty;

        /// <summary>Hash of the Godot scene the grid was exported from. Compared with the scene file's hash by <c>validate</c> and by the exporter's <c>-Check</c>, so a scene edited without re-exporting is reported; empty only for grids not exported from a scene.</summary>
        public string SourceSceneHash { get; init; } = string.Empty;

        /// <summary>Monster spawn areas (map object type <c>spawn</c>).</summary>
        public IReadOnlyList<GridSpawn> Spawns { get; init; } = Array.Empty<GridSpawn>();

        /// <summary>Warps (map object type <c>warp</c>).</summary>
        public IReadOnlyList<GridWarp> Warps { get; init; } = Array.Empty<GridWarp>();

        /// <summary>NPC placements (map object type <c>npc</c>).</summary>
        public IReadOnlyList<GridNpc> Npcs { get; init; } = Array.Empty<GridNpc>();

        /// <summary>Rule zones (map object type <c>zone</c>).</summary>
        public IReadOnlyList<GridZone> Zones { get; init; } = Array.Empty<GridZone>();
    }

    /// <summary>A monster spawn area: <see cref="Count"/> monsters kept alive inside <see cref="Area"/>.</summary>
    public sealed record GridSpawn
    {
        /// <summary>Monster to spawn (<c>monster.*</c>).</summary>
        public string MonsterId { get; init; } = string.Empty;

        /// <summary>Cells monsters may spawn on (only walkable ones are used).</summary>
        public GridRect Area { get; init; }

        /// <summary>How many monsters the area holds; at least 1.</summary>
        public int Count { get; init; }

        /// <summary>Seconds before a killed monster is replaced; 0 or more.</summary>
        public double RespawnSeconds { get; init; }
    }

    /// <summary>A warp from <see cref="Cell"/> on this map to <see cref="TargetCell"/> on <see cref="TargetMapId"/> (which may be this map).</summary>
    public sealed record GridWarp
    {
        /// <summary>Cell that triggers the warp; must be walkable. At most one warp per cell.</summary>
        public GridCell Cell { get; init; }

        /// <summary>Destination map (<c>map.*</c>).</summary>
        public string TargetMapId { get; init; } = string.Empty;

        /// <summary>Arrival cell on the destination map; must be walkable there.</summary>
        public GridCell TargetCell { get; init; }
    }

    /// <summary>An NPC placement.</summary>
    public sealed record GridNpc
    {
        /// <summary>NPC definition (<c>npc.*</c>).</summary>
        public string NpcId { get; init; } = string.Empty;

        /// <summary>Cell the NPC stands on; must be walkable.</summary>
        public GridCell Cell { get; init; }

        /// <summary>Direction the NPC faces (a <c>Directions</c> term).</summary>
        public string Facing { get; init; } = string.Empty;
    }

    /// <summary>A rule zone.</summary>
    public sealed record GridZone
    {
        /// <summary>Zone kind (a <c>ZoneKinds</c> term).</summary>
        public string Kind { get; init; } = string.Empty;

        /// <summary>Cells covered.</summary>
        public GridRect Area { get; init; }

        /// <summary>
        /// A <c>checkpoint</c> zone's dialogue (<c>dialogue.*</c>, T-1017): it opens for a player who walks into the zone from outside it, once per entry. Required for a
        /// checkpoint, not allowed on another kind; left out of the file when null.
        /// </summary>
        public string? DialogueId { get; init; }

        /// <summary>
        /// A <c>checkpoint</c> zone's NPC (<c>npc.*</c>, T-1017): who speaks. The dialogue is held with the nearest NPC of this id standing on the map, and does not open
        /// while none does. Required for a checkpoint, not allowed on another kind; left out of the file when null.
        /// </summary>
        public string? NpcId { get; init; }

        /// <summary>
        /// A <c>camera</c> zone's distance (T-1043): what the client multiplies its camera distance by while the player's own character stands in the
        /// zone, <see cref="CameraZoneRules.MinScale"/> to <see cref="CameraZoneRules.MaxScale"/> (1 is the usual distance, 1.8 is 1.8 times as
        /// far). The pitch never changes (ADR-001). Required for a camera zone, not allowed on another kind; left out of the file when null.
        /// </summary>
        public double? CameraDistanceScale { get; init; }

        /// <summary>
        /// A <c>team_base</c> zone's team (T-1026): 1 or 2. Required for a team base, not allowed on another kind; left out of the file when null.
        /// </summary>
        public int? Team { get; init; }
    }

    /// <summary>The limits of a <c>camera</c> zone (T-1043, ARCHITECTURE §7.2 "Camera zones"). Contract numbers of the format, not game content.</summary>
    public static class CameraZoneRules
    {
        /// <summary>The smallest <see cref="GridZone.CameraDistanceScale"/>: the usual distance. A camera zone never moves the camera closer.</summary>
        public const double MinScale = 1.0;

        /// <summary>The largest <see cref="GridZone.CameraDistanceScale"/>: past this a character is too small to read on a phone.</summary>
        public const double MaxScale = 2.5;

        /// <summary>True for a scale a camera zone may carry.</summary>
        public static bool IsValidScale(double scale) => scale >= MinScale && scale <= MaxScale;

        /// <summary>
        /// The widest and deepest a camera zone may be for an AOI that always sends <paramref name="alwaysSeenCells"/> cells around an observer: wherever a
        /// player stands in the zone, every cell of it is within that many cells, so nothing in the room pops in when the camera shows more ground.
        /// </summary>
        public static int MaxSide(int alwaysSeenCells) => alwaysSeenCells + 1;

        /// <summary>
        /// The scale of the first <c>camera</c> zone of <paramref name="zones"/> holding the cell, or 1 outside every one. Camera zones of a valid
        /// map never overlap, so "the first" is "the" one.
        /// </summary>
        public static double ScaleAt(IReadOnlyList<GridZone> zones, int x, int y)
        {
            if (zones == null) return MinScale;
            for (var i = 0; i < zones.Count; i++)
            {
                var z = zones[i];
                if (z.CameraDistanceScale is { } scale && string.Equals(z.Kind, Vocabulary.ZoneKinds.Camera, StringComparison.Ordinal)
                    && x >= z.Area.X && y >= z.Area.Y && x < z.Area.X + z.Area.W && y < z.Area.Y + z.Area.H)
                    return scale;
            }
            return MinScale;
        }
    }
}
