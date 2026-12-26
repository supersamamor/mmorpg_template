using System.Text.Json;
using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Content.ClientExport;
using Game.Content.Registry;
using Game.Content.Themes;
using Game.Shared.Definitions;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.World;

namespace Game.Tests.Content;

/// <summary>
/// T-1043: the bosses at the sizes of the approved design D-1042 ("the size ladder"), as the real content, maps and placeholder theme have them. A boss's body in
/// the rules (<c>hit_radius</c>), its room (at least 11 x 9 cells, the boss against the north wall, a camera zone), how far the camera moves back there and
/// whether that shows the whole boss, and the placeholder models' sizes. The numbers below are the design's: a change to one is a design change.
/// </summary>
public sealed class BossSizeTests
{
    /// <summary>
    /// The ladder: each boss's height in cells (the design's "in units" column, without what it holds up), its body's radius in the rules and the camera scale of
    /// its room. Radius: the five people are tall and narrow at the feet (0); the four things are wide at the ground (3 x 3 is 1, the Dragon's 5 x 5 is 2; the
    /// Leviathan's 7 x 3 is 1, its depth: a radius is a square, see ARCHITECTURE §4 "Hit radius").
    /// </summary>
    private static readonly (string Id, double Height, int Radius, double Camera)[] Ladder =
    [
        (Bosses.Trainee, 4.4, 0, 1.8),
        (Bosses.Marites, 4.6, 0, 1.8),
        (Bosses.Micromanager, 4.9, 0, 1.8),
        (Bosses.Karen, 4.9, 0, 1.8),
        (Bosses.Email, 5.3, 0, 2.0),
        (Bosses.Revision, 4.2, 1, 1.8),
        (Bosses.Leviathan, 5.0, 1, 1.8),
        (Bosses.ScopeCreep, 5.7, 1, 2.0),   // grown, at three stacks; it starts at 3.0
        (Bosses.Dragon, 5.7, 2, 2.0),
    ];

    /// <summary>The smallest room a boss stands in (the design: "boss rooms at least 11 x 9 cells").</summary>
    private const int RoomWidth = 11, RoomDepth = 9;

    /// <summary>How far south of a boss's cell a player still sees all of it: a party spread over the room's middle.</summary>
    private const int SeenFrom = 5;

    private static ContentDatabase Db => TestGrids.SampleContent;

    private static readonly string Root = TestGrids.RepoRoot();

    public static IEnumerable<object[]> Ids => Ladder.Select(r => new object[] { r.Id });

    private static ClientConfig ShippedConfig()
    {
        var config = new ClientConfig();
        config.ApplyJson(File.ReadAllBytes(Path.Combine(Root, "client", "client_settings.json")));
        return config;
    }

    private static (MapGrid Grid, GridSpawn Spawn, GridZone Zone) Room(string id)
    {
        var row = Bosses.Roster.Single(r => r.Id == id);
        var grid = Db.GetGrid(row.Map);
        var spawn = grid.Spawns.Single(s => s.MonsterId == id);
        var zone = grid.Zones.Single(z => z.Kind == ZoneKinds.Camera && z.Area.Contains(spawn.Area.X, spawn.Area.Y));
        return (grid, spawn, zone);
    }

    // ---- the body in the rules ----

    [Fact]
    public void Every_boss_of_the_roster_is_on_the_ladder_with_its_hit_radius_and_no_other_monster_has_one()
    {
        Ladder.Select(r => r.Id).ShouldBe(Bosses.Roster.Select(r => r.Id), ignoreOrder: true);
        foreach (var (id, _, radius, _) in Ladder) Db.Monsters.Get(id).HitRadius.ShouldBe(radius, id);
        // T-1069: and one elite that is no boss, the station's Derailed Coach Car (a coach car about five long: StationMapTests, StationBalanceTests).
        Db.Monsters.All.Where(m => m.HitRadius != 0).Select(m => m.Id).ShouldBe(Ladder.Where(r => r.Radius != 0).Select(r => r.Id).Append("monster.derailed_coach"), ignoreOrder: true,
            "the summons, the December horde and every ordinary monster stand on one cell, as before");
        Db.Monsters.All.ShouldAllBe(m => m.HitRadius >= 0 && m.HitRadius <= MonsterDef.MaxHitRadius);
    }

    // ---- the room ----

    [Theory]
    [MemberData(nameof(Ids))]
    public void A_boss_stands_against_the_north_wall_of_a_room_of_at_least_11_by_9_that_is_a_camera_zone(string id)
    {
        var (grid, spawn, zone) = Room(id);
        var radius = Db.Monsters.Get(id).HitRadius;
        zone.Area.W.ShouldBeGreaterThanOrEqualTo(RoomWidth, id);
        zone.Area.H.ShouldBeGreaterThanOrEqualTo(RoomDepth, id);
        // The whole 2 x 2 spawn area is in the zone, and the room is floor (or a piece of furniture) from wall to wall.
        zone.Area.Contains(spawn.Area.X + spawn.Area.W - 1, spawn.Area.Y + spawn.Area.H - 1).ShouldBeTrue(id);
        // Against the north wall: the row just beyond the body's north edge is wall, above every column of the spawn area, and it is the zone's own north edge.
        var beyond = spawn.Area.Y - radius - 1;
        beyond.ShouldBe(zone.Area.Y - 1, id + ": the body's north edge is the room's north row");
        for (var x = spawn.Area.X; x < spawn.Area.X + spawn.Area.W; x++) grid.IsWalkable(x, beyond).ShouldBeFalse($"{id}: ({x}, {beyond}) is wall, so nobody stands behind the boss");
        // The body fits the room wherever in its 2 x 2 area the boss spawns, and there is room to stand apart south of it.
        (spawn.Area.X - radius).ShouldBeGreaterThanOrEqualTo(zone.Area.X, id);
        (spawn.Area.X + spawn.Area.W - 1 + radius).ShouldBeLessThan(zone.Area.X + zone.Area.W, id);
        (zone.Area.Y + zone.Area.H - (spawn.Area.Y + spawn.Area.H + radius)).ShouldBeGreaterThanOrEqualTo(3, id + ": free rows south of the body (three under the Dragon's 5 x 5, seven under a person)");
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void An_idle_boss_strolls_inside_its_room_and_never_the_long_way_round_into_the_next(string id)
    {
        // An idle monster walks to any walkable cell within ai.wander_radius of its spawn cell (ARCHITECTURE §6.6). Through a wall one cell thick that cell may be
        // in the next room, reached by the doors: a boss three players tall then leaves its room and its camera zone. So every such cell is a short walk away
        // (at most twice the radius, by the 8-direction steps the pathfinder takes), and it is in the boss's own room or a step or two into a doorway.
        var (grid, spawn, zone) = Room(id);
        var radius = Db.Balance.Ai.WanderRadius;
        radius.ShouldBe(4);
        var steps = new Dictionary<GridCell, int>();
        var queue = new Queue<GridCell>();
        for (var y = spawn.Area.Y; y < spawn.Area.Y + spawn.Area.H; y++)
        for (var x = spawn.Area.X; x < spawn.Area.X + spawn.Area.W; x++)
        {
            grid.IsWalkable(x, y).ShouldBeTrue();
            steps[new GridCell(x, y)] = 0;
            queue.Enqueue(new GridCell(x, y));
        }
        while (queue.Count > 0)
        {
            var at = queue.Dequeue();
            for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
            {
                var next = new GridCell(at.X + dx, at.Y + dy);
                if (steps.ContainsKey(next) || !grid.IsWalkable(next.X, next.Y)) continue;
                if (dx != 0 && dy != 0 && !(grid.IsWalkable(at.X + dx, at.Y) && grid.IsWalkable(at.X, at.Y + dy))) continue;   // no corner cutting (§4)
                steps[next] = steps[at] + 1;
                queue.Enqueue(next);
            }
        }
        for (var y = spawn.Area.Y - radius; y < spawn.Area.Y + spawn.Area.H + radius; y++)
        for (var x = spawn.Area.X - radius; x < spawn.Area.X + spawn.Area.W + radius; x++)
        {
            if (!grid.IsWalkable(x, y)) continue;
            steps[new GridCell(x, y)].ShouldBeLessThanOrEqualTo(2 * radius, $"{id}: a stroll to ({x}, {y})");
            var outside = Math.Max(Math.Max(zone.Area.X - x, x - (zone.Area.X + zone.Area.W - 1)), Math.Max(zone.Area.Y - y, y - (zone.Area.Y + zone.Area.H - 1)));
            outside.ShouldBeLessThanOrEqualTo(4, $"{id}: ({x}, {y}) is in its room, or in the doorway or the corridor that opens into it");
        }
    }

    [Fact]
    public void Camera_zones_are_only_the_boss_rooms_each_with_its_scale_and_small_enough_for_the_aoi()
    {
        var aoi = Db.Balance.Aoi;
        var side = CameraZoneRules.MaxSide(aoi.ViewRadius * aoi.BucketSize);
        side.ShouldBe(13);
        var zones = Db.Grids.Values.SelectMany(g => g.Zones.Where(z => z.Kind == ZoneKinds.Camera).Select(z => (g.MapId, Zone: z))).ToList();
        zones.Count.ShouldBe(Ladder.Length, "one room a boss; a room without a boss, a corridor and every shared map keep the usual camera");
        zones.Select(z => z.MapId).Distinct().ShouldBe([Bosses.AfterHours, Bosses.Underpass], ignoreOrder: true);
        foreach (var (id, _, _, camera) in Ladder)
        {
            var zone = Room(id).Zone;
            zone.CameraDistanceScale.ShouldBe(camera, id);
            CameraZoneRules.IsValidScale(camera).ShouldBeTrue();
            Math.Max(zone.Area.W, zone.Area.H).ShouldBeLessThanOrEqualTo(side, id + ": wherever a player stands in the room, the server sends all of it");
        }
        // Everything that is no camera zone carries no scale, and a cell outside every zone is at the usual distance.
        Db.Grids.Values.SelectMany(g => g.Zones).Where(z => z.Kind != ZoneKinds.Camera).ShouldAllBe(z => z.CameraDistanceScale == null);
        CameraZoneRules.ScaleAt(Db.GetGrid(Bosses.AfterHours).Zones, 3, 2).ShouldBe(1, "the entry room");
        CameraZoneRules.ScaleAt(Db.GetGrid("map.starter_meadow").Zones, 10, 10).ShouldBe(1);
    }

    // ---- the camera: the value reaches the client, and it shows the boss ----

    [Theory]
    [MemberData(nameof(Ids))]
    public void The_client_bundle_carries_the_rooms_camera_scale_and_nothing_of_the_body(string id)
    {
        var file = ClientBundleExporter.Export(Db);
        DisplayBundle.TryRead(file.FileBytes, out var bundle, out _).ShouldBe(BundleStatus.Ok);
        var (_, spawn, zone) = Room(id);
        bundle!.TryGetMap(Bosses.Roster.Single(r => r.Id == id).Map, out var map).ShouldBeTrue();
        map!.CameraScaleAt(spawn.Area.X, spawn.Area.Y).ShouldBe(zone.CameraDistanceScale!.Value, id);
        map.CameraScaleAt(zone.Area.X, zone.Area.Y + zone.Area.H - 1).ShouldBe(zone.CameraDistanceScale.Value, "the room's far corner");
        map.CameraScaleAt(zone.Area.X, zone.Area.Y - 1).ShouldBe(1, "the wall north of the room");
        map.CameraScaleAt(-1, -1).ShouldBe(1);
        // Hard rule 11: the hit radius is the server's. The bundle's text has no trace of it.
        System.Text.Encoding.UTF8.GetString(file.FileBytes).ShouldNotContain("hit_radius");
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void The_rooms_camera_shows_the_whole_boss_at_its_ladder_height_to_a_melee_player_and_from_five_cells_south(string id)
    {
        var config = ShippedConfig();
        var row = Ladder.Single(r => r.Id == id);
        double Visible(double scale, int north) => CameraMath.VisibleHeight(config.CameraPitchDegrees, config.CameraFovDegrees, config.CameraDistance * scale, north);

        // At the edge of its body (one cell from it) and from the middle of the room.
        Visible(row.Camera, row.Radius + 1).ShouldBeGreaterThanOrEqualTo(row.Height, id + ": a melee player");
        Visible(row.Camera, SeenFrom).ShouldBeGreaterThanOrEqualTo(row.Height, $"{id}: from {SeenFrom} cells south");
        // Why the room needs it: at the usual distance the same boss is cut off even three cells away (the design's measurement: about 2.5 cells of height).
        Visible(1, 3).ShouldBeLessThan(row.Height, id);
        Visible(1, 3).ShouldBe(2.64, 0.05);
        // And the scale is no more than it has to be: one step (0.2) less would cut the boss off from the middle of the room.
        Visible(row.Camera - 0.2, SeenFrom + 1).ShouldBeLessThan(row.Height, id + ": not farther than needed");
    }

    [Fact]
    public void A_pulled_back_camera_still_shows_the_player_and_the_ground_behind()
    {
        var config = ShippedConfig();
        foreach (var scale in Ladder.Select(r => r.Camera).Distinct())
        {
            var view = CameraMath.Visible(config.CameraPitchDegrees, config.CameraFovDegrees, config.CameraDistance * scale, 16.0 / 9);
            view.Near.ShouldBeGreaterThan(RoomDepth / 2.0, "the party south of the player is on screen");
            view.MiddleHalfWidth.ShouldBeGreaterThan(RoomWidth / 2.0, "and the room from side to side");
            // The pitch is fixed (ADR-001, amended by T-1043): only the distance moved, so the view is the usual one scaled.
            var usual = CameraMath.Visible(config.CameraPitchDegrees, config.CameraFovDegrees, config.CameraDistance, 16.0 / 9);
            (view.Far / usual.Far).ShouldBe(scale, 1e-9);
            (view.Near / usual.Near).ShouldBe(scale, 1e-9);
        }
    }

    // ---- the placeholder models ----

    private static (double Scale, string Base) Variant(JsonElement manifest, string key)
    {
        var entry = manifest.GetProperty(key);
        return (entry.GetProperty("scale").GetDouble(), entry.GetProperty("variant_of").GetString()!);
    }

    private static MeshFacts Body(JsonElement manifest, string key)
    {
        var file = Path.Combine(Root, "themes", "default", manifest.GetProperty(key).GetProperty("file").GetString()!);
        return ModelFacts.Of(GltfFile.Load(file)).Body0!;
    }

    [Fact]
    public void The_placeholder_models_stand_at_their_ladder_sizes_as_far_as_their_shapes_allow()
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Root, "themes", "default", "asset-manifest.json")));
        var manifest = document.RootElement;
        (double Height, double Width, double Scale) Size(string id)
        {
            var (scale, from) = Variant(manifest, Db.Monsters.Get(id).ModelAssetKey!);
            var body = Body(manifest, from);
            return (body.Max.Y * scale, Math.Max(body.Max.X - body.Min.X, body.Max.Z - body.Min.Z) * scale, scale);
        }

        foreach (var (id, height, radius, _) in Ladder)
        {
            var size = Size(id);
            size.Scale.ShouldBeLessThanOrEqualTo(4, id + ": a variant's scale (THEMES §2)");
            if (radius == 0)
            {
                // The five people: a person's placeholder scales to the ladder height exactly (within a twentieth of a cell).
                size.Height.ShouldBe(height, 0.05, id);
                continue;
            }
            // The four things: the placeholder is a blob, a sprout, a boar and a moth, each wider than it is tall, so it is scaled until it fills the body's
            // footprint (or to the variant limit of 4) and stands lower than the ladder says. The real models (T-1036) are built to the ladder.
            size.Height.ShouldBeLessThanOrEqualTo(height, id);
            size.Height.ShouldBeGreaterThan(2.0, id + ": still taller than a player with headgear (2.0)");
        }
        // Each thing against its footprint, the longest ground axis of the placeholder: 3 x 3, 3 x 3, 7 x 3 and 5 x 5 cells.
        Size(Bosses.Revision).Width.ShouldBe(3.4, 0.1);
        Size(Bosses.ScopeCreep).Width.ShouldBeLessThanOrEqualTo(3.0);
        Size(Bosses.ScopeCreep).Height.ShouldBe(3.0, 0.05, "the ladder's starting size (1.7 player-heights); growing with its stacks is not built");
        Size(Bosses.Leviathan).Width.ShouldBe(6.6, 0.1, "the 7 of 7 x 3");
        Size(Bosses.Dragon).Width.ShouldBe(5.1, 0.1, "the 5 of 5 x 5");

        // The summons and the exception: the Manager on Duty at 2.0 player-heights (3.5 cells), the Rumor and the Change Request small, the Inaanak unchanged.
        Size(Bosses.Manager).Height.ShouldBe(3.5, 0.05);
        Size(Bosses.Rumor).Height.ShouldBe(0.8, 0.05);
        Size(Bosses.ChangeRequest).Height.ShouldBe(1.0, 0.05);
        Size(Bosses.Inaanak).Scale.ShouldBe(0.6, "the only boss that stays small: it frightens by number");
        Db.Monsters.Get(Bosses.Inaanak).HitRadius.ShouldBe(0);
    }
}
