using Game.Content.Loading;
using Game.Shared.Definitions;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Content.Validation.Rules;

/// <summary>
/// Checks every map's logic grid against the rest of the content (ARCHITECTURE §5.1): referenced monsters, NPCs and
/// target maps exist, warps/targets/NPCs stand on walkable cells, spawn and zone rectangles fit the grid, and the
/// vocabulary terms are known. Issues name the grid file and a path like <c>warps[2].target_cell</c>.
/// </summary>
public sealed class MapGridRule : IValidationRule
{
    /// <inheritdoc />
    public string Name => "map-grid";

    /// <inheritdoc />
    public void Validate(ValidationContext context)
    {
        var db = context.Database;
        foreach (var map in db.Maps.All)
        {
            var file = ContentLayout.GridPath(map.GridFile);
            if (!db.Grids.TryGetValue(map.Id, out var grid))
            {
                context.Error(map.Id, "grid_file", ValidationCodes.RefMissing, $"{map.Id} has no loaded logic grid ('{map.GridFile}')");
                continue;
            }
            if (map.Respawn is { } respawn)
                RequireWalkable(grid, new GridCell(respawn.X, respawn.Y), "respawn", "respawn", (path, code, message) => context.Error(map.Id, path, code, message));
            CheckSafeZoneRule(context, map, grid);
            CheckInstanceRule(context, db, map, grid);
            CheckChannels(context, map);
            CheckHostility(context, map, grid);
            Check(context, db, file, grid);
        }

        // An unknown map is ReferenceRule's error; here only the cell on a map that has a grid.
        foreach (var quest in db.Quests.All)
        {
            for (var s = 0; s < quest.Steps.Count; s++)
            {
                for (var o = 0; o < quest.Steps[s].Objectives.Count; o++)
                {
                    if (quest.Steps[s].Objectives[o] is not ReachObjective reach || !db.Grids.TryGetValue(reach.MapId, out var reachGrid)) continue;
                    RequireWalkable(reachGrid, new GridCell(reach.X, reach.Y), $"steps[{s}].objectives[{o}]", "reach objective",
                        (path, code, message) => context.Error(quest.Id, path, code, message));
                }
            }
        }
    }

    /// <summary>
    /// T-1017, <c>safe_zone_monsters</c>: a known term; with <c>slay</c> no spawn area may overlap a safe zone (its monsters would die as they appear) and the
    /// map needs a safe zone for the rule to mean anything; a <c>safe_zone_guard_npc_id</c> needs <c>slay</c> and an NPC of that id placed on the map (that the
    /// id names an NPC at all is the reference rule's).
    /// </summary>
    private static void CheckSafeZoneRule(ValidationContext context, MapDef map, MapGrid grid)
    {
        if (!SafeZoneMonsterRules.All.Contains(map.SafeZoneMonsters))
        {
            context.Error(map.Id, "safe_zone_monsters", ValidationCodes.VocabUnknown,
                $"'{map.SafeZoneMonsters}' is not a safe zone monster rule ({string.Join(", ", SafeZoneMonsterRules.All)})");
            return;
        }
        var slay = map.SafeZoneMonsters == SafeZoneMonsterRules.Slay;
        if (!string.IsNullOrEmpty(map.SafeZoneGuardNpcId))
        {
            if (!slay)
                context.Error(map.Id, "safe_zone_guard_npc_id", ValidationCodes.MapRuleInvalid, $"safe_zone_guard_npc_id needs safe_zone_monsters: {SafeZoneMonsterRules.Slay}");
            else if (!grid.Npcs.Any(n => string.Equals(n.NpcId, map.SafeZoneGuardNpcId, StringComparison.Ordinal)))
                context.Error(map.Id, "safe_zone_guard_npc_id", ValidationCodes.MapRuleInvalid, $"'{map.SafeZoneGuardNpcId}' is not placed on {map.Id}: the guard of a map's safe zones stands on that map");
        }
        if (!slay) return;
        var safe = grid.Zones.Where(z => z.Kind == ZoneKinds.Safe).ToList();
        if (safe.Count == 0)
            context.Error(map.Id, "safe_zone_monsters", ValidationCodes.MapRuleInvalid, $"{map.Id} has no safe zone, so safe_zone_monsters: {SafeZoneMonsterRules.Slay} does nothing");
        for (var i = 0; i < grid.Spawns.Count; i++)
            if (safe.Any(z => Overlap(z.Area, grid.Spawns[i].Area)))
                context.Error(map.Id, "safe_zone_monsters", ValidationCodes.MapRuleInvalid,
                    $"spawns[{i}] ({grid.Spawns[i].MonsterId}, {grid.Spawns[i].Area}) overlaps a safe zone of {map.Id}: with safe_zone_monsters: {SafeZoneMonsterRules.Slay} its monsters would die as they appear");
    }

    /// <summary>
    /// T-1025, <c>channels</c>: only on a map with <c>instance: shared</c> (a private map is one instance per group already), with the numbers in the ranges of
    /// <see cref="Game.Shared.World.ChannelRules"/>.
    /// </summary>
    private static void CheckChannels(ValidationContext context, MapDef map)
    {
        if (map.Channels is not { } channels) return;
        if (MapInstanceModes.All.Contains(map.Instance) && map.Instance != MapInstanceModes.Shared)
            context.Error(map.Id, "channels", ValidationCodes.MapRuleInvalid,
                $"channels needs instance: {MapInstanceModes.Shared}: a map with instance: {map.Instance} is one instance per group already");
        foreach (var problem in Game.Shared.World.ChannelRules.Problems(channels))
            context.Error(map.Id, problem.Path, ValidationCodes.MapRuleInvalid, $"{problem.Path} {problem.Message}");
    }

    /// <summary>
    /// T-1020, <c>instance</c>: a known term. On a private map (<c>party</c>, and T-1021's <c>duo</c>, which must hold exactly two; a <c>clear_reward</c> of 1 or
    /// more with something to clear; a <c>queue</c> as <see cref="Game.Shared.DungeonQueue.QueueRules"/> says, on a <c>party</c> map only): the numbers in range, an <c>exit</c> on a walkable cell of a shared map, a <c>respawn</c> cell
    /// (a wipe comes back inside), every monster of <c>clear_monster_ids</c> placed on the map, a known <c>lockout</c>, no NPC placed. An <c>exit</c> or
    /// a <c>clear_monster_ids</c> on a shared map is refused too (it would silently do nothing).
    /// </summary>
    private static void CheckInstanceRule(ValidationContext context, Registry.ContentDatabase db, MapDef map, MapGrid grid)
    {
        void Error(string path, string message) => context.Error(map.Id, path, ValidationCodes.MapRuleInvalid, message);
        if (!MapInstanceModes.All.Contains(map.Instance))
        {
            context.Error(map.Id, "instance", ValidationCodes.VocabUnknown, $"'{map.Instance}' is not a map instance mode ({string.Join(", ", MapInstanceModes.All)})");
            return;
        }
        if (map.Instance == MapInstanceModes.Shared)
        {
            if (map.Exit is not null) Error("exit", $"exit needs instance: {MapInstanceModes.Party}");
            if (map.ClearMonsterIds.Count > 0) Error("clear_monster_ids", $"clear_monster_ids needs instance: {MapInstanceModes.Party}");
            if (map.ClearReward is not null) Error("clear_reward", $"clear_reward needs instance: {MapInstanceModes.Party} or {MapInstanceModes.Duo}");
            if (map.Queue is not null) Error("queue", $"queue needs instance: {MapInstanceModes.Party}");
            return;
        }
        // T-1021: a duo's map holds the two of a bond; a queue forms parties, so it is a party map's; a clear reward needs something to clear.
        if (map.Instance == MapInstanceModes.Duo)
        {
            if (map.MaxPlayers != 2) Error("max_players", $"a map with instance: {MapInstanceModes.Duo} holds the two of a bond: max_players must be 2 (got {map.MaxPlayers})");
            if (map.Queue is not null) Error("queue", $"queue needs instance: {MapInstanceModes.Party}: a duo walks in together");
        }
        if (map.ClearReward is { } reward)
        {
            if (reward.Currency < 1) Error("clear_reward.currency", $"clear_reward.currency must be 1 or more (got {reward.Currency})");
            if (map.ClearMonsterIds.Count == 0) Error("clear_reward", "clear_reward needs clear_monster_ids: a map that is never cleared never pays it");
        }
        if (map.Queue is { } queue && map.Instance == MapInstanceModes.Party)
            foreach (var problem in Game.Shared.DungeonQueue.QueueRules.Problems(queue, map.MaxPlayers))
            {
                if (problem.Path.EndsWith(".role", StringComparison.Ordinal) && problem.Message.Contains("is not a queue slot role", StringComparison.Ordinal))
                    context.Error(map.Id, problem.Path, ValidationCodes.VocabUnknown, problem.Message);
                else Error(problem.Path, problem.Message);
            }
        if (map.MaxPlayers < 1 || map.MaxPlayers > 50) Error("max_players", $"max_players must be from 1 to 50 (got {map.MaxPlayers})");
        if (map.LifetimeSeconds < 60) Error("lifetime_seconds", $"lifetime_seconds must be 60 or more (got {map.LifetimeSeconds})");
        if (map.EmptyGraceSeconds < 0) Error("empty_grace_seconds", $"empty_grace_seconds must be 0 or more (got {map.EmptyGraceSeconds})");
        if (map.ClearedGraceSeconds < 0) Error("cleared_grace_seconds", $"cleared_grace_seconds must be 0 or more (got {map.ClearedGraceSeconds})");
        if (!InstanceLockouts.All.Contains(map.Lockout))
            context.Error(map.Id, "lockout", ValidationCodes.VocabUnknown, $"'{map.Lockout}' is not an instance lockout ({string.Join(", ", InstanceLockouts.All)})");
        if (map.Respawn is null) Error("respawn", $"a map with instance: {MapInstanceModes.Party} needs a respawn cell: a player who dies inside comes back inside");
        if (map.Exit is not { } exit) Error("exit", $"a map with instance: {MapInstanceModes.Party} needs an exit: where its players stand when the instance closes");
        else if (db.Maps.TryGet(exit.MapId, out var outside))
        {
            if (outside.Instance != MapInstanceModes.Shared) Error("exit.map_id", $"{exit.MapId} is not a shared map: an exit leads out of every instance");
            else if (db.Grids.TryGetValue(exit.MapId, out var outsideGrid))
                RequireWalkable(outsideGrid, new GridCell(exit.X, exit.Y), "exit", "exit", (path, code, message) => context.Error(map.Id, path, code, message));
        }
        for (var i = 0; i < map.ClearMonsterIds.Count; i++)
            if (!grid.Spawns.Any(s => string.Equals(s.MonsterId, map.ClearMonsterIds[i], StringComparison.Ordinal)))
                Error($"clear_monster_ids[{i}]", $"'{map.ClearMonsterIds[i]}' is not placed on {map.Id}, so the map could never be cleared");
        if (grid.Npcs.Count > 0) Error("instance", $"{map.Id} places NPCs: a map with instance: {MapInstanceModes.Party} has none (a save point or a shop inside an instance is not supported)");
    }

    /// <summary>
    /// T-1026, <c>hostility</c>: a known term. <c>teams</c> only on a private map, which then has no <c>safe</c> and no <c>stall</c> zone (nobody is out of
    /// reach on a map made for fighting, and no stall stands in a fight). A map with <c>instance: war</c> has <c>hostility: teams</c>, one <c>team_base</c>
    /// zone for each of the two teams and at least one <c>capture</c> zone, each with a cell to stand on, and nothing to clear or queue for. A
    /// <c>capture</c> or <c>team_base</c> zone on any other map is refused: nothing would read it.
    /// </summary>
    private static void CheckHostility(ValidationContext context, MapDef map, MapGrid grid)
    {
        void Error(string path, string message) => context.Error(map.Id, path, ValidationCodes.MapRuleInvalid, message);
        if (!MapHostility.All.Contains(map.Hostility))
        {
            context.Error(map.Id, "hostility", ValidationCodes.VocabUnknown, $"'{map.Hostility}' is not a map hostility ({string.Join(", ", MapHostility.All)})");
            return;
        }
        var war = map.Instance == MapInstanceModes.War;
        if (map.Hostility == MapHostility.Teams)
        {
            if (map.Instance == MapInstanceModes.Shared)
                Error("hostility", $"hostility: {MapHostility.Teams} needs a private map: on a map with instance: {MapInstanceModes.Shared} bystanders would stand in the fight");
            foreach (var kind in new[] { ZoneKinds.Safe, ZoneKinds.Stall })
                if (grid.Zones.Any(z => z.Kind == kind))
                    Error("hostility", $"{map.Id} has a {kind} zone: a map with hostility: {MapHostility.Teams} has none");
        }
        if (!war)
        {
            foreach (var kind in new[] { ZoneKinds.Capture, ZoneKinds.TeamBase })
                if (grid.Zones.Any(z => z.Kind == kind))
                    Error("instance", $"{map.Id} has a {kind} zone: only a map with instance: {MapInstanceModes.War} has them");
            return;
        }
        if (map.Hostility != MapHostility.Teams) Error("hostility", $"a map with instance: {MapInstanceModes.War} needs hostility: {MapHostility.Teams}");
        if (map.ClearMonsterIds.Count > 0) Error("clear_monster_ids", $"a map with instance: {MapInstanceModes.War} has nothing to clear: its match ends it");
        if (map.ClearReward is not null) Error("clear_reward", $"a map with instance: {MapInstanceModes.War} pays what its war says, not a clear_reward");
        if (map.Queue is not null) Error("queue", $"queue needs instance: {MapInstanceModes.Party}");
        foreach (var team in new[] { WarTeams.First, WarTeams.Second })
        {
            var bases = grid.Zones.Count(z => z.Kind == ZoneKinds.TeamBase && z.Team == team);
            if (bases != 1) Error("instance", $"{map.Id} has {bases} {ZoneKinds.TeamBase} zones of team {team}: a map with instance: {MapInstanceModes.War} has exactly one for each team");
        }
        if (!grid.Zones.Any(z => z.Kind == ZoneKinds.Capture)) Error("instance", $"{map.Id} has no {ZoneKinds.Capture} zone: a war is won by holding them");
    }

    private static bool Overlap(GridRect a, GridRect b) => a.X < b.X + b.W && b.X < a.X + a.W && a.Y < b.Y + b.H && b.Y < a.Y + a.H;

    private static void Check(ValidationContext context, Registry.ContentDatabase db, string file, MapGrid grid)
    {
        void Error(string path, string code, string message) => context.ErrorInFile(file, path, code, message);

        if (grid.UnknownFlagCells > 0)
            Error("cells", ValidationCodes.GridUnknownFlags,
                $"{grid.UnknownFlagCells} cell(s) have bits outside CellFlags ({string.Join(", ", CellFlags.All)}); first at {grid.FirstUnknownFlagCell}");

        for (var i = 0; i < grid.Spawns.Count; i++)
        {
            var s = grid.Spawns[i];
            var p = $"spawns[{i}]";
            if (!db.Monsters.Contains(s.MonsterId))
                Error(p + ".monster_id", ValidationCodes.RefMissing, $"{grid.MapId} spawns unknown monster '{s.MonsterId}'");
            if (!RectInBounds(grid, s.Area))
                Error(p + ".area", ValidationCodes.GridRect, $"spawn area {s.Area} is empty or outside the {grid.Width}x{grid.Height} grid");
            else if (!AnyWalkable(grid, s.Area))
                Error(p + ".area", ValidationCodes.GridRect, $"spawn area {s.Area} has no walkable cell");
            if (s.Count < 1)
                Error(p + ".count", ValidationCodes.GridValueRange, $"spawn count must be at least 1 (got {s.Count})");
            if (!(s.RespawnSeconds >= 0))
                Error(p + ".respawn_seconds", ValidationCodes.GridValueRange, $"respawn_seconds must be 0 or more (got {s.RespawnSeconds})");
        }

        var warpCells = new Dictionary<(int, int), int>();
        for (var i = 0; i < grid.Warps.Count; i++)
        {
            var w = grid.Warps[i];
            var p = $"warps[{i}]";
            RequireWalkable(grid, w.Cell, p + ".cell", "warp", Error);
            if (warpCells.TryGetValue((w.Cell.X, w.Cell.Y), out var first))
                Error(p + ".cell", ValidationCodes.GridWarpDuplicate, $"warps[{first}] is already on cell {w.Cell}");
            else
                warpCells.Add((w.Cell.X, w.Cell.Y), i);

            if (!db.Maps.Contains(w.TargetMapId))
            {
                Error(p + ".target_map_id", ValidationCodes.RefMissing, $"warp targets unknown map '{w.TargetMapId}'");
            }
            else if (db.Grids.TryGetValue(w.TargetMapId, out var target))
            {
                RequireWalkable(target, w.TargetCell, p + ".target_cell", $"warp target on {w.TargetMapId}", Error);
            }
        }

        for (var i = 0; i < grid.Npcs.Count; i++)
        {
            var n = grid.Npcs[i];
            var p = $"npcs[{i}]";
            if (!db.Npcs.Contains(n.NpcId))
                Error(p + ".npc_id", ValidationCodes.RefMissing, $"{grid.MapId} places unknown npc '{n.NpcId}'");
            RequireWalkable(grid, n.Cell, p + ".cell", "npc", Error);
            if (!Directions.All.Contains(n.Facing))
                Error(p + ".facing", ValidationCodes.VocabUnknown, $"facing '{n.Facing}' is not a direction ({string.Join(", ", Directions.All)})");
        }

        for (var i = 0; i < grid.Zones.Count; i++)
        {
            var z = grid.Zones[i];
            var p = $"zones[{i}]";
            if (!ZoneKinds.All.Contains(z.Kind))
                Error(p + ".kind", ValidationCodes.VocabUnknown, $"zone kind '{z.Kind}' is not one of {string.Join(", ", ZoneKinds.All)}");
            if (!RectInBounds(grid, z.Area))
                Error(p + ".area", ValidationCodes.GridRect, $"zone area {z.Area} is empty or outside the {grid.Width}x{grid.Height} grid");
            CheckCheckpoint(db, grid, z, p, Error);
            CheckCamera(db, grid, i, p, Error);
            // T-1026: a team base says whose it is, and no other kind of zone carries a team; a base and a capture point have a cell to stand on.
            if (z.Kind == ZoneKinds.TeamBase)
            {
                if (z.Team is not { } team || !WarTeams.IsTeam(team))
                    Error(p + ".team", ValidationCodes.GridZoneInvalid, $"a {ZoneKinds.TeamBase} zone needs a team: {WarTeams.First} or {WarTeams.Second}");
            }
            else if (z.Team is not null)
            {
                Error(p + ".team", ValidationCodes.GridZoneInvalid, $"only a {ZoneKinds.TeamBase} zone takes a team (this one is '{z.Kind}')");
            }
            if ((z.Kind == ZoneKinds.TeamBase || z.Kind == ZoneKinds.Capture) && RectInBounds(grid, z.Area) && !AnyWalkable(grid, z.Area))
                Error(p + ".area", ValidationCodes.GridZoneInvalid, $"the {z.Kind} zone {z.Area} on {grid.MapId} has no walkable cell");
            // T-1024: a stall zone lies inside one safe zone, so a stall cannot be attacked, and has a cell to stand on.
            if (z.Kind == ZoneKinds.Stall && RectInBounds(grid, z.Area))
            {
                if (!grid.Zones.Any(s => s.Kind == ZoneKinds.Safe && s.Area.X <= z.Area.X && s.Area.Y <= z.Area.Y
                                         && s.Area.X + s.Area.W >= z.Area.X + z.Area.W && s.Area.Y + s.Area.H >= z.Area.Y + z.Area.H))
                    Error(p + ".area", ValidationCodes.GridZoneInvalid, $"a {ZoneKinds.Stall} zone lies inside a {ZoneKinds.Safe} zone of its map: {z.Area} on {grid.MapId} does not");
                if (!AnyWalkable(grid, z.Area))
                    Error(p + ".area", ValidationCodes.GridZoneInvalid, $"the {ZoneKinds.Stall} zone {z.Area} on {grid.MapId} has no walkable cell");
            }
        }
    }

    /// <summary>
    /// T-1017: a <c>checkpoint</c> zone names a dialogue that exists and an NPC that exists and is placed on this map; no other kind of zone carries either.
    /// </summary>
    private static void CheckCheckpoint(Registry.ContentDatabase db, MapGrid grid, GridZone z, string p, Action<string, string, string> error)
    {
        if (z.Kind != ZoneKinds.Checkpoint)
        {
            if (!string.IsNullOrEmpty(z.DialogueId)) error(p + ".dialogue_id", ValidationCodes.GridZoneInvalid, $"only a {ZoneKinds.Checkpoint} zone takes a dialogue_id (this one is '{z.Kind}')");
            if (!string.IsNullOrEmpty(z.NpcId)) error(p + ".npc_id", ValidationCodes.GridZoneInvalid, $"only a {ZoneKinds.Checkpoint} zone takes an npc_id (this one is '{z.Kind}')");
            return;
        }
        if (string.IsNullOrEmpty(z.DialogueId))
            error(p + ".dialogue_id", ValidationCodes.GridZoneInvalid, "a checkpoint zone needs a dialogue_id: the dialogue that opens for a player who walks in");
        else if (!db.Dialogue.Contains(z.DialogueId!))
            error(p + ".dialogue_id", ValidationCodes.RefMissing, $"{grid.MapId} has a checkpoint with unknown dialogue '{z.DialogueId}'");
        if (string.IsNullOrEmpty(z.NpcId))
            error(p + ".npc_id", ValidationCodes.GridZoneInvalid, "a checkpoint zone needs an npc_id: the NPC of this map who speaks");
        else if (!db.Npcs.Contains(z.NpcId!))
            error(p + ".npc_id", ValidationCodes.RefMissing, $"{grid.MapId} has a checkpoint with unknown npc '{z.NpcId}'");
        else if (!grid.Npcs.Any(n => string.Equals(n.NpcId, z.NpcId, StringComparison.Ordinal)))
            error(p + ".npc_id", ValidationCodes.GridZoneInvalid, $"'{z.NpcId}' is not placed on {grid.MapId}: a checkpoint's NPC stands on its map");
    }

    /// <summary>
    /// T-1043: a <c>camera</c> zone carries a distance scale within <see cref="CameraZoneRules"/>, is no wider or deeper than the AOI always covers from any
    /// of its cells, and overlaps no other camera zone (the client applies one); no other kind of zone carries a scale.
    /// </summary>
    private static void CheckCamera(Registry.ContentDatabase db, MapGrid grid, int index, string p, Action<string, string, string> error)
    {
        var z = grid.Zones[index];
        if (z.Kind != ZoneKinds.Camera)
        {
            if (z.CameraDistanceScale is not null)
                error(p + ".camera_distance_scale", ValidationCodes.GridZoneInvalid, $"only a {ZoneKinds.Camera} zone takes a camera_distance_scale (this one is '{z.Kind}')");
            return;
        }
        if (z.CameraDistanceScale is not { } scale)
            error(p + ".camera_distance_scale", ValidationCodes.GridZoneInvalid, "a camera zone needs a camera_distance_scale: what the camera's distance is multiplied by inside it");
        else if (!CameraZoneRules.IsValidScale(scale))
            error(p + ".camera_distance_scale", ValidationCodes.GridZoneInvalid,
                FormattableString.Invariant($"camera_distance_scale must be from {CameraZoneRules.MinScale} to {CameraZoneRules.MaxScale}, not {scale}"));
        var aoi = db.Balance.Aoi;
        var side = CameraZoneRules.MaxSide(aoi.ViewRadius * aoi.BucketSize);
        if (z.Area.W > side || z.Area.H > side)
            error(p + ".area", ValidationCodes.GridZoneInvalid,
                $"the {ZoneKinds.Camera} zone {z.Area} on {grid.MapId} is larger than {side} x {side} cells: the server always sends {side - 1} cells around a player (aoi.view_radius x aoi.bucket_size), so part of a larger zone would pop in on a pulled-back camera");
        for (var j = 0; j < index; j++)
            if (grid.Zones[j].Kind == ZoneKinds.Camera && Overlap(grid.Zones[j].Area, z.Area))
                error(p + ".area", ValidationCodes.GridZoneInvalid, $"the {ZoneKinds.Camera} zones {grid.Zones[j].Area} and {z.Area} on {grid.MapId} overlap: a cell has one camera distance");
    }

    private static void RequireWalkable(MapGrid grid, GridCell cell, string path, string what, Action<string, string, string> error)
    {
        if (!grid.InBounds(cell.X, cell.Y))
            error(path, ValidationCodes.GridCellBlocked, $"{what} cell {cell} is outside the {grid.Width}x{grid.Height} grid of {grid.MapId}");
        else if (!grid.IsWalkable(cell.X, cell.Y))
            error(path, ValidationCodes.GridCellBlocked, $"{what} cell {cell} is not walkable on {grid.MapId}");
    }

    private static bool RectInBounds(MapGrid grid, GridRect r) =>
        r.W >= 1 && r.H >= 1 && grid.InBounds(r.X, r.Y) && grid.InBounds(r.X + r.W - 1, r.Y + r.H - 1);

    private static bool AnyWalkable(MapGrid grid, GridRect r)
    {
        for (var y = r.Y; y < r.Y + r.H; y++)
            for (var x = r.X; x < r.X + r.W; x++)
                if (grid.IsWalkable(x, y)) return true;
        return false;
    }
}
