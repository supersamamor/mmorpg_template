using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Game.Content.Maps;
using Game.Content.Registry;
using Game.Server.Events;
using Game.Server.World;
using Game.Server.World.Autopilot;
using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Server.World.Inventory;
using Game.Server.World.Monsters;
using Game.Server.World.Quests;
using Game.Shared.Autopilot;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Progression;
using Game.Shared.Protocol;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Autopilot;
using Game.Tests.Server;
using Game.Tests.World;

namespace Game.Tests.Content;

/// <summary>
/// The places of the Sinag Skywalk (T-1033) that the tests walk to. The cells are the ones the map's plan marks (<c>tools/mapgen/skywalk.py</c>, which writes
/// <c>themes/default/maps/skywalk.authoring.tscn</c>), and the one new warp in each of the two older hunting maps' authoring scenes.
/// </summary>
internal static class Skywalk
{
    public const string Map = "map.skywalk";
    public const string Plaza = "map.starter_meadow";
    public const string Basement = "map.thistle_hollow";

    /// <summary>The plaza's stairs up: a warp on its west edge beside the tower's annex, south of the lift, where no monster spawns and no test or scripted run walks.</summary>
    public static readonly GridCell PlazaStairs = new(1, 19);
    public static readonly GridCell PlazaArrival = new(3, 19);

    /// <summary>The basement's stairwell: a warp in its west wall, four cells south of the ramp to the plaza.</summary>
    public static readonly GridCell BasementStairs = new(1, 11);
    public static readonly GridCell BasementArrival = new(3, 11);

    /// <summary>The stair head south of each landing (the warp), and where each stair lets a character out, two cells north of it on the landing.</summary>
    public static readonly GridCell WestStairs = new(2, 15), WestArrival = new(2, 13);
    public static readonly GridCell EastStairs = new(61, 15), EastArrival = new(61, 13);

    /// <summary>Where the map sends a character back to: the middle of the west landing.</summary>
    public static readonly GridCell Respawn = new(4, 11);

    public const string Umbrella = "monster.stray_umbrella", Pigeon = "monster.rush_pigeon", Sign = "monster.wet_floor_sign", Cloud = "monster.exhaust_cloud",
        Trolley = "monster.runaway_trolley", Cables = "monster.cable_tangle", Turnstile = "monster.broken_turnstile", Escalator = "monster.stuck_escalator";

    public static readonly string[] Monsters = [Umbrella, Pigeon, Sign, Cloud, Trolley, Cables, Turnstile, Escalator];
}

/// <summary>
/// T-1033: the Sinag Skywalk (<c>map.skywalk</c>) as the real content has it. First the map: it loads, its stairs join Sinag Plaza and Basement Parking both
/// ways, its landings are safe, every spawn area can be walked to and lies outside them, its lanes are as wide as planned, its look is two meshes. Then its
/// eight monsters on the server, each with the job tool it gives a use: the slow, the burn, the root and the bleed are cleansed, the charge is interrupted,
/// the turnstile is not pulled, the escalator's shield is stripped. Then that the server can play there for a player: the route the autopilot plans from the
/// plaza, and auto-battle on the map.
/// </summary>
public class SkywalkMapTests
{
    private static ContentDatabase Db => TestGrids.SampleContent;

    private static MapGrid Grid => Db.GetGrid(Skywalk.Map);

    private static readonly Lazy<TravelMap> Travel = new(() => new TravelMap(Db.Grids.Values));

    private static bool InZone(MapGrid grid, GridCell cell, string kind) => grid.Zones.Any(z => z.Kind == kind && z.Area.Contains(cell.X, cell.Y));

    private static IEnumerable<GridCell> Walkable(MapGrid grid, GridRect area)
    {
        for (var y = area.Y; y < area.Y + area.H; y++)
        for (var x = area.X; x < area.X + area.W; x++)
            if (grid.IsWalkable(x, y)) yield return new GridCell(x, y);
    }

    // ---- the map ----

    [Fact]
    public void The_skywalk_loads_with_its_name_its_size_and_a_respawn_cell_on_the_safe_west_landing()
    {
        var map = Db.Maps.Get(Skywalk.Map);
        map.Name.ShouldBe("Sinag Skywalk");
        map.Name.Length.ShouldBeLessThanOrEqualTo(24);
        (Grid.Width, Grid.Height).ShouldBe((64, 22));   // T-1018 grew it to 31 rows for the bosses' loading bay; T-1020 moved the bosses into the dungeons and took the bay away again
        (Grid.Width * Grid.Height).ShouldBeLessThanOrEqualTo(Db.Balance.Movement.MaxNodesExpanded, "no path search on the map is cut off (balance.yaml movement)");
        new GridCell(map.Respawn!.X, map.Respawn.Y).ShouldBe(Skywalk.Respawn);
        InZone(Grid, Skywalk.Respawn, ZoneKinds.Safe).ShouldBeTrue();
        Grid.Npcs.ShouldBeEmpty();
        // It shares the plaza's ambience (the theme's sound budget has no room for another loop); its music is the commute track of the track list (T-1049),
        // so the stairs from the plaza crossfade the music only.
        map.AmbienceAssetKey.ShouldBe(Db.Maps.Get(Skywalk.Plaza).AmbienceAssetKey);
        map.MusicAssetKey.ShouldBe("music.map.commute");
    }

    [Fact]
    public void Its_stairs_join_the_plaza_and_the_basement_both_ways_on_walkable_cells_that_are_no_warp()
    {
        var plaza = Db.GetGrid(Skywalk.Plaza);
        var basement = Db.GetGrid(Skywalk.Basement);
        (GridWarp Warp, MapGrid From, MapGrid To)[] pairs =
        [
            (new GridWarp { Cell = Skywalk.PlazaStairs, TargetMapId = Skywalk.Map, TargetCell = Skywalk.WestArrival }, plaza, Grid),
            (new GridWarp { Cell = Skywalk.WestStairs, TargetMapId = Skywalk.Plaza, TargetCell = Skywalk.PlazaArrival }, Grid, plaza),
            (new GridWarp { Cell = Skywalk.BasementStairs, TargetMapId = Skywalk.Map, TargetCell = Skywalk.EastArrival }, basement, Grid),
            (new GridWarp { Cell = Skywalk.EastStairs, TargetMapId = Skywalk.Basement, TargetCell = Skywalk.BasementArrival }, Grid, basement),
        ];
        foreach (var (warp, from, to) in pairs)
        {
            from.Warps.ShouldContain(warp, $"{from.MapId} {warp.Cell}");
            from.IsWalkable(warp.Cell.X, warp.Cell.Y).ShouldBeTrue();
            to.IsWalkable(warp.TargetCell.X, warp.TargetCell.Y).ShouldBeTrue();
            to.Warps.ShouldNotContain(w => w.Cell.Equals(warp.TargetCell), "an arrival on a warp would send the character straight back");
            from.Spawns.ShouldNotContain(s => s.Area.Contains(warp.Cell.X, warp.Cell.Y), "nothing spawns on a warp");
            to.Spawns.ShouldNotContain(s => s.Area.Contains(warp.TargetCell.X, warp.TargetCell.Y), "nothing spawns where a character arrives");
        }
        Grid.Warps.Count.ShouldBe(4);   // T-1020: and the stair head to the Dagsa Underpass, off the east landing (DungeonContentTests); T-1069: the far door to Central Station (StationMapTests)

        // The older maps keep the warps they had, at the same places in their lists (tests and scripted runs name them by position): the new one sorts last.
        plaza.Warps.Select(w => (w.Cell, w.TargetMapId)).ToList()
            .ShouldBe([(new GridCell(1, 10), "map.office_floor"), (new GridCell(46, 16), Skywalk.Basement), (Skywalk.PlazaStairs, Skywalk.Map)]);
        basement.Warps.Select(w => (w.Cell, w.TargetMapId)).ToList().ShouldBe([(new GridCell(1, 7), Skywalk.Plaza), (Skywalk.BasementStairs, Skywalk.Map)]);

        // What the scripted client runs choose by distance stays what it was: from the start cell the lift is the nearest warp and the basement's ramp the
        // farthest (run-e2e -Run office, -Run warp), and from where the ramp lets out in the basement the ramp is still the nearest.
        static long Squared(GridCell a, GridCell b) => (long)(a.X - b.X) * (a.X - b.X) + (long)(a.Y - b.Y) * (a.Y - b.Y);
        var start = new GridCell(Db.Balance.NewCharacter.StartX, Db.Balance.NewCharacter.StartY);
        plaza.Warps.MinBy(w => Squared(w.Cell, start))!.TargetMapId.ShouldBe("map.office_floor");
        plaza.Warps.MaxBy(w => Squared(w.Cell, start))!.TargetMapId.ShouldBe(Skywalk.Basement);
        basement.Warps.MinBy(w => Squared(w.Cell, new GridCell(2, 7)))!.TargetMapId.ShouldBe(Skywalk.Plaza);
        // A stair head is one step off its landing, so nobody takes it in passing: beside it and south of it is open air.
        foreach (var head in new[] { Skywalk.WestStairs, Skywalk.EastStairs })
            for (var dx = -1; dx <= 1; dx++)
            {
                Grid.IsWalkable(head.X + dx, head.Y + 1).ShouldBeFalse();
                if (dx != 0) Grid.IsWalkable(head.X + dx, head.Y).ShouldBeFalse();
            }
    }

    [Fact]
    public void Both_landings_are_safe_zones_and_nothing_else_is_and_there_is_no_pvp_zone()
    {
        Grid.Zones.Select(z => (z.Kind, z.Area)).ToList().ShouldBe([(ZoneKinds.Safe, new GridRect(1, 9, 6, 6)), (ZoneKinds.Safe, new GridRect(57, 9, 6, 6))], ignoreOrder: true);
        foreach (var cell in new[] { Skywalk.WestArrival, Skywalk.EastArrival, Skywalk.Respawn }) InZone(Grid, cell, ZoneKinds.Safe).ShouldBeTrue(cell.ToString());
        foreach (var zone in Grid.Zones) Walkable(Grid, zone.Area).Count().ShouldBe(36, "a landing is 6 x 6 cells of deck");
    }

    [Fact]
    public void Every_spawn_area_is_walked_to_from_the_respawn_cell_lies_outside_the_safe_zones_and_has_room()
    {
        var total = 0;
        // T-1018: the boss roster's spawns (the loading bay, the December horde's annex) have rules of their own, in BossRosterTests; these are the map's eight.
        var spawns = Grid.Spawns.Where(s => !Db.Monsters.Get(s.MonsterId).Boss).ToList();
        foreach (var spawn in spawns)
        {
            var monster = Db.Monsters.Get(spawn.MonsterId);
            var free = Walkable(Grid, spawn.Area).ToList();
            free.Count.ShouldBeGreaterThanOrEqualTo(spawn.Count * 4, monster.Id + ": at least four cells of deck a monster");
            foreach (var cell in free)
            {
                Travel.Value.Connected(Skywalk.Map, Skywalk.Respawn, cell).ShouldBeTrue($"{monster.Id} at {cell}");
                InZone(Grid, cell, ZoneKinds.Safe).ShouldBeFalse($"{monster.Id} at {cell}");
                // A monster that attacks on sight cannot see a character who has just arrived: every spawn cell is beyond its aggro range of both arrivals.
                if (monster.Ai.Aggressive)
                    foreach (var arrival in new[] { Skywalk.WestArrival, Skywalk.EastArrival })
                        GridDistance.Chebyshev(cell, arrival).ShouldBeGreaterThan(monster.Ai.AggroRange, $"{monster.Id} at {cell}");
            }
            spawn.RespawnSeconds.ShouldBeInRange(10, 120);
            total += spawn.Count;
        }
        spawns.Select(s => s.MonsterId).Distinct().ShouldBe(Skywalk.Monsters, ignoreOrder: true);
        // Room for five to ten hunters: 41 monsters on 633 cells of deck is one per 15 cells; the plaza has 26 on 1,312 (one per 50), the basement 10 on 206.
        total.ShouldBe(41);
        // T-1018 added the station annex (12 x 5) where none of the eight spawns, and a loading bay that T-1020 took away again with the bosses; T-1020 added one
        // cell, the stair head to the Dagsa Underpass; T-1069 one more, the door to Central Station in the east wall.
        Enumerable.Range(0, Grid.Width * Grid.Height).Count(i => Grid.IsWalkable(i % Grid.Width, i / Grid.Width)).ShouldBe(633 + 60 + 1 + 1);
        // The pack: six pigeons share one stretch of the lane; the elite is alone and slow to come back.
        Grid.Spawns.Single(s => s.MonsterId == Skywalk.Pigeon).Count.ShouldBe(6);
        var elite = Grid.Spawns.Single(s => s.MonsterId == Skywalk.Escalator);
        (elite.Count, elite.RespawnSeconds).ShouldBe((1, 120));
    }

    /// <summary>A way is a rectangle of deck exactly as wide as planned: open air (not walkable, and no wall: it does not block the line of sight) along both sides of it.</summary>
    [Theory]
    [InlineData("the west lane", 7, 9, 17, 6, false, 11)]
    [InlineData("the east lane", 40, 9, 17, 6, false, 11)]
    [InlineData("the link between the platforms", 33, 3, 4, 3, false, 0)]
    [InlineData("the catwalk", 23, 18, 18, 2, false, 0)]
    [InlineData("the catwalk's west ramp", 21, 15, 2, 3, true, 0)]
    [InlineData("the catwalk's east ramp", 41, 15, 2, 3, true, 0)]
    public void The_lanes_and_the_narrow_ways_are_as_wide_as_planned(string way, int x, int y, int w, int h, bool northSouth, int doorways)
    {
        for (var cy = y; cy < y + h; cy++)
        for (var cx = x; cx < x + w; cx++)
            Grid.IsWalkable(cx, cy).ShouldBeTrue($"{way}: ({cx}, {cy})");
        var sides = (northSouth
            ? Enumerable.Range(y, h).SelectMany(cy => new[] { new GridCell(x - 1, cy), new GridCell(x + w, cy) })
            : Enumerable.Range(x, w).SelectMany(cx => new[] { new GridCell(cx, y - 1), new GridCell(cx, y + h) })).ToList();
        var open = sides.Where(c => !Grid.IsWalkable(c.X, c.Y)).ToList();
        // A lane has doorways along its sides (to a platform, to a stall, to the catwalk's ramp: at most eleven cells of them); a narrow way has none.
        open.Count.ShouldBeGreaterThanOrEqualTo(sides.Count - doorways, way);
        open.ShouldAllBe(c => !Grid.BlocksLos(c.X, c.Y), way + ": a railing stops nobody's look or shot across the gap");
    }

    [Fact]
    public void The_two_platforms_are_wide_and_the_walls_are_only_on_the_north_side_the_ends_the_stalls_and_four_pillars()
    {
        foreach (var platform in new[] { new GridRect(13, 1, 20, 7), new GridRect(37, 1, 19, 7) })
            Walkable(Grid, platform).Count().ShouldBeGreaterThanOrEqualTo(platform.W * platform.H - 6, "a platform is open floor but for a booth, two pillars and a bench or two planters");
        // The camera looks north (ARCHITECTURE §7.2): what blocks the line of sight stands on the north rows, the two end columns, the stalls' row and four pillars.
        for (var y = 0; y < Grid.Height; y++)
        for (var x = 0; x < Grid.Width; x++)
            if (Grid.BlocksLos(x, y)) (y <= 1 || x is 0 or 63 || y == 6 || (y == 4 && x is 17 or 28 or 42 or 50)).ShouldBeTrue($"a wall at ({x}, {y})");
    }

    [Fact]
    public void The_look_is_the_street_and_one_mesh_and_the_scenes_follow_the_map_rules()
    {
        var maps = Path.Combine(RepoRoot(), "themes", "default", "maps");
        var look = File.ReadAllText(Path.Combine(maps, "skywalk.tscn"));
        // A mesh node is a draw call (ARCHITECTURE §9): the tiled plane (the street below) and everything else, the deck included, as one mesh with its colours in the vertices.
        Regex.Matches(look, "type=\"MeshInstance3D\"").Count.ShouldBe(2);
        look.ShouldContain("[node name=\"Mesh\" type=\"MeshInstance3D\" parent=\"Ground\"]");
        look.ShouldContain("[node name=\"Look\" type=\"MeshInstance3D\" parent=\"Decoration\"]");
        look.ShouldContain("vertex_color_use_as_albedo = true");
        Regex.Matches(look, "type=\"StandardMaterial3D\"").Count.ShouldBe(1, "one material for the whole look: a second one is a second draw call");
        look.ShouldNotContain("Marker3D", customMessage: "the look scene ships in the app: markers belong to the authoring scene (hard rule 11)");
        look.ShouldNotContain("monster.", customMessage: "nothing about what spawns here is in the scene that ships");
        look.ShouldNotContain("ext_resource", customMessage: "no file beside the scene: no texture, no binary art");
        look.ShouldNotContain("Light3D");
        look.ShouldNotContain("WorldEnvironment");
        new FileInfo(Path.Combine(maps, "skywalk.tscn")).Length.ShouldBeLessThan(110_000, "the scene is text in a pack with a size budget: visible faces only, compressed attributes");

        var authoringText = File.ReadAllText(Path.Combine(maps, "skywalk" + MapSceneHash.AuthoringSuffix));
        Regex.Matches(authoringText, "map_marker = \"spawn\"").Count.ShouldBe(Grid.Spawns.Count);
        Regex.Matches(authoringText, "map_marker = \"warp\"").Count.ShouldBe(4);   // T-1020: the underpass's stair head; T-1069: the station's door
        var presets = File.ReadAllText(Path.Combine(RepoRoot(), "client", "export_presets.cfg"));
        foreach (Match filter in Regex.Matches(presets, "^exclude_filter=\"(.*)\"$", RegexOptions.Multiline))
            filter.Groups[1].Value.Split(',').ShouldContain("themes/*/maps/*.authoring.tscn", "every export preset leaves the authoring scene, with its spawns, out of the app");

        // The committed grid is the export of these scenes (validate checks the same; here without the tool).
        var themes = Path.Combine(RepoRoot(), "themes");
        var hash = MapSceneHash.Compute(authoringText, resource =>
        {
            var file = Path.Combine(themes, resource["res://themes/".Length..].Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(file) ? File.ReadAllBytes(file) : null;
        });
        hash.Problems.ShouldBeEmpty();
        using var grid = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "content", "maps", "skywalk.grid.json")));
        hash.Hash.ShouldBe(grid.RootElement.GetProperty("source_scene_hash").GetString());
    }

    [Fact]
    public void The_monsters_are_things_and_pests_drawn_by_variants_of_the_placeholder_rigs_and_their_texts_fit()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "themes", "default", "asset-manifest.json")));
        foreach (var id in Skywalk.Monsters)
        {
            var monster = Db.Monsters.Get(id);
            monster.Race.ShouldBeOneOf(MonsterRaces.Formless, MonsterRaces.Beast, MonsterRaces.Insect);   // ADR-005: never a kind of person
            monster.Level.ShouldBeInRange(12, 22);
            monster.Boss.ShouldBeFalse();
            monster.Name.Length.ShouldBeLessThanOrEqualTo(24, monster.Name);
            monster.Name.Split(' ', '-').ShouldAllBe(word => word.Length <= 15, monster.Name);
            // No new model file: the key draws an existing model, recoloured and scaled (THEMES.md §2).
            var entry = manifest.RootElement.GetProperty(monster.ModelAssetKey!);
            entry.TryGetProperty("variant_of", out var of).ShouldBeTrue(monster.ModelAssetKey);
            manifest.RootElement.GetProperty(of.GetString()!).TryGetProperty("file", out _).ShouldBeTrue();
            entry.TryGetProperty("file", out _).ShouldBeFalse();

            foreach (var cast in monster.Ai.Skills)
            {
                var skill = Db.Skills.Get(cast.SkillId);
                skill.Name.Length.ShouldBeLessThanOrEqualTo(14, skill.Name);
                skill.Name.Split(' ').ShouldAllBe(word => word.Length <= 9, skill.Name);
                skill.Description!.Length.ShouldBeLessThanOrEqualTo(85, skill.Description);
                cast.Level.ShouldBeLessThanOrEqualTo(skill.MaxLevel);
            }
            foreach (var drop in Db.Drops.Get(monster.DropTableIds[0]).Entries)
            {
                var item = Db.Items.Get(drop.ItemId);
                item.Name.Length.ShouldBeLessThanOrEqualTo(24, item.Name);
                item.Description!.Length.ShouldBeLessThanOrEqualTo(147, item.Description);
            }
        }
        Db.Monsters.All.Select(m => m.Name).ShouldBeUnique();
        var cover = Db.Statuses.Get("status.safety_cover");
        (cover.Name.Length <= 24, cover.Description!.Length <= 68, cover.Debuff).ShouldBe((true, true, false));
    }

    /// <summary>
    /// A skill a player should answer leaves the time to: at least 800 ms from the cast bar to the hit, as that monster casts it (the skill's cast time x the
    /// monster's <c>cast_time_mod</c>). The escalator's shield is the one skill not answered during its cast (it is stripped afterwards).
    /// </summary>
    [Fact]
    public void Every_monster_skill_to_react_to_takes_at_least_800_ms_to_cast()
    {
        var sim = new Game.Content.Simulation.BalanceSimulator(Db);
        double CastMs(string monster, string skill) =>
            int.Parse(Db.Skills.Get(skill).CastTimeMs, CultureInfo.InvariantCulture) * sim.Monster(Db.Monsters.Get(monster)).Get(DerivedStats.CastTimeMod);
        var seen = new List<string>();
        foreach (var id in Skywalk.Monsters)
            foreach (var entry in Db.Monsters.Get(id).Ai.Skills.Where(s => s.SkillId != "skill.safety_cover"))
            {
                CastMs(id, entry.SkillId).ShouldBeGreaterThanOrEqualTo(800, $"{id} {entry.SkillId}");
                seen.Add(entry.SkillId);
            }
        seen.ShouldBe(["skill.wet_floor_splash", "skill.smog_puff", "skill.trolley_charge", "skill.cable_snag", "skill.turnstile_spin", "skill.step_slam"]);
        CastMs(Skywalk.Escalator, "skill.step_slam").ShouldBe(1600, 1, "the longest wind-up on the map");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Game.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Game.sln not found above " + AppContext.BaseDirectory);
    }

    // ---- on the server: the walk up and back ----

    [Fact]
    public void A_character_walks_up_the_plaza_s_stairs_is_safe_on_the_landing_and_walks_down_again_and_the_same_from_the_basement()
    {
        var rig = new QuestRig();
        var player = rig.Join();
        rig.Boost(player);   // the basement's rats attack on sight
        rig.TakeWarp(player, Skywalk.PlazaStairs, Skywalk.Map);
        rig.Get(player).Cell.ShouldBe(Skywalk.WestArrival);
        var monsters = rig.World.GetInstance(Skywalk.Map).Entities.Where(e => e.Kind == EntityKind.Monster).ToList();
        monsters.Count.ShouldBe(41, "T-1020: the nine bosses left for the dungeons; the December horde is not there without a calendar");
        monsters.Where(e => !Db.Monsters.Get(e.DefinitionId!).Boss).Select(e => e.DefinitionId).Distinct().ShouldBe(Skywalk.Monsters, ignoreOrder: true);
        monsters.ShouldAllBe(e => Grid.IsWalkable(e.Cell.X, e.Cell.Y) && !InZone(Grid, e.Cell, ZoneKinds.Safe));

        rig.TakeWarp(player, Skywalk.WestStairs, Skywalk.Plaza);
        rig.Get(player).Cell.ShouldBe(Skywalk.PlazaArrival);

        rig.World.Warp(player, Skywalk.Basement, new GridCell(2, 7));   // as the plaza's ramp lets a character out
        rig.Ticks(2);
        rig.TakeWarp(player, Skywalk.BasementStairs, Skywalk.Map);
        rig.Get(player).Cell.ShouldBe(Skywalk.EastArrival);
        rig.TakeWarp(player, Skywalk.EastStairs, Skywalk.Basement);
        rig.Get(player).Cell.ShouldBe(Skywalk.BasementArrival);
        rig.Of<EntityEnteredMap>().Count(e => e.Entity == player && e.Reason == MapChangeReason.Warp).ShouldBe(5, "four stairs walked, and the test's own hop to the basement");
        rig.Log.Lines.ShouldNotContain(l => l.StartsWith("ERROR", StringComparison.Ordinal));
    }

    // ---- on the server: each monster's mechanic, and the job tool that answers it ----

    private const string Trainee = "job.wanderer";
    private const int MaxHp = 1000, MaxSp = 200;

    private static readonly Lazy<EffectLibrary> Library = new(() => new EffectLibrary(Db.Skills.All, Db.Items.All, Db.Statuses.All, Db.Dialogue.All, Db.Quests.All));

    /// <summary>An open field with the real monsters, skills and statuses on the real combat pipeline; <paramref name="ai"/> lets the monsters think.</summary>
    private static CombatRig Rig(bool ai = false, ulong seed = 1) =>
        new(TestCombat.Open(40, 12), Skywalk.Monsters.Select(Db.Monsters.Get), TestCombat.Balance(), ai: ai, seed: seed, effects: Library.Value, triggers: true, content: Db, auras: true, zones: true);

    /// <summary>A player of <paramref name="job"/> with 1000 HP, 200 SP and no regeneration, that has learned <paramref name="skills"/> before it enters.</summary>
    private static EntityId Player(CombatRig rig, int x, int y, string job = Trainee, params (string Skill, int Level)[] skills)
    {
        var id = rig.AddPlayer(new GridCell(x, y), TestCombat.PlayerSheet(aspd: null, speed: null, maxHp: MaxHp, hpRegen: 0, spRegen: 0, maxSp: MaxSp));
        var state = rig.Progressions.GetOrCreate(id, () => new ProgressionRules(rig.Content.Balance, rig.Content.Progression).NewCharacter(rig.Content.Balance.NewCharacter.StartJobId));
        state.JobId = job;
        foreach (var (skill, level) in skills) state.Skills[skill] = level;
        return id;
    }

    /// <summary>A player's own order, through the intent queue. Runs until the skill resolved.</summary>
    private static void Use(CombatRig rig, EntityId player, string skill, EntityId? target = null)
    {
        var used = rig.Of<SkillUsed>().Count(u => u.Caster == player && u.SkillId == skill);
        rig.Send(new UseSkill(player, skill, 0, target, null));
        rig.TickUntil(() => rig.Of<SkillUsed>().Count(u => u.Caster == player && u.SkillId == skill) > used, 60, skill + " resolved");
        rig.Ticks(2);
        rig.Of<SkillRefused>().ShouldBeEmpty();
    }

    /// <summary>
    /// The monster's own skill on <paramref name="target"/>, at the level its <c>ai.skills</c> casts it, as combat is asked for it when the cast ends; asked
    /// again until every one of <paramref name="statuses"/> is on the target (a status has a chance, and the blow can miss).
    /// </summary>
    private static void Afflict(CombatRig rig, EntityId monster, string skill, EntityId target, params string[] statuses)
    {
        var level = Db.Monsters.Get(rig.Get(monster).DefinitionId!).Ai.Skills.Single(s => s.SkillId == skill).Level;
        for (var attempt = 0; attempt < 40 && !statuses.All(s => Has(rig, target, s)); attempt++)
        {
            rig.Instance.Events.Publish(new SkillRequested(monster, skill, level, target, null, rig.Now));
            rig.Ticks(3);
        }
        rig.Of<SkillRefused>().ShouldBeEmpty();
        foreach (var status in statuses) Has(rig, target, status).ShouldBeTrue(status);
    }

    private static ActiveStatus? Status(CombatRig rig, EntityId id, string status) => rig.Get(id).Statuses?.Find(status);

    private static bool Has(CombatRig rig, EntityId id, string status) => Status(rig, id, status) is not null;

    private static double Stat(CombatRig rig, EntityId id, string stat) => rig.Get(id).Stats!.Get(stat);

    private static List<DamageDealt> StatusTicks(CombatRig rig, EntityId target, int from) =>
        rig.Events.Skip(from).Select(e => e.Event).OfType<DamageDealt>().Where(d => d.Target == target && d.Result == HitResults.Status).ToList();

    /// <summary>A monster the AI knows of: <c>AddMonster</c> has no spawner to announce it.</summary>
    private static EntityId Brained(CombatRig rig, string monster, GridCell cell)
    {
        var id = rig.AddMonster(Db.Monsters.Get(monster), cell);
        rig.Ticks();
        rig.Instance.Events.Publish(new EntitySpawned(id, EntityKind.Monster, monster, cell, -1));
        rig.Ticks();
        return id;
    }

    [Fact]
    public void The_wet_floor_sign_s_splash_slows_a_player_and_the_manager_s_clear_blocker_takes_the_slow_off()
    {
        var rig = Rig();
        var manager = Player(rig, 4, 4, "job.project_manager", ("skill.clear_the_bottleneck", 1));
        var victim = Player(rig, 6, 4);
        var sign = rig.AddMonster(Db.Monsters.Get(Skywalk.Sign), new GridCell(7, 4));
        rig.Ticks();
        var speed = Stat(rig, victim, DerivedStats.MoveSpeed);

        Afflict(rig, sign, "skill.wet_floor_splash", victim, "status.sticky_floor");
        var slow = Status(rig, victim, "status.sticky_floor")!;
        (slow.EndsAtMs - slow.StartedAtMs).ShouldBe(6000);
        Db.Statuses.Get("status.sticky_floor").Tags.ShouldContain("slow");
        Stat(rig, victim, DerivedStats.MoveSpeed).ShouldBe(speed * 0.70, 1e-6, "30% slower at the level the sign casts it (15 + 3 x 5)");
        rig.Of<DamageDealt>().ShouldContain(d => d.Source == sign && d.Target == victim && d.Amount > 0, "the splash itself hurts");

        Use(rig, manager, "skill.clear_the_bottleneck");
        Has(rig, victim, "status.sticky_floor").ShouldBeFalse();
        Stat(rig, victim, DerivedStats.MoveSpeed).ShouldBeGreaterThanOrEqualTo(speed, "free again (and faster for a while: Fast Lane)");
    }

    [Fact]
    public void The_exhaust_cloud_s_puff_reaches_three_cells_and_burns_every_second_until_the_nurse_s_gamot_bless_cures_it()
    {
        var rig = Rig();
        var nurse = Player(rig, 4, 5, "job.company_nurse", ("skill.gamot_bless", 1));
        var victim = Player(rig, 5, 4);
        var cloud = rig.AddMonster(Db.Monsters.Get(Skywalk.Cloud), new GridCell(8, 4));   // three cells away: its attack range, inside the puff's four
        rig.Ticks();
        (Db.Monsters.Get(Skywalk.Cloud).AttackRange, Db.Skills.Get("skill.smog_puff").Target.Range, Db.Monsters.Get(Skywalk.Cloud).Element).ShouldBe((3, 4, Elements.Fire));
        Db.Elements.Multipliers[Elements.Water][Elements.Fire].ShouldBeGreaterThan(1, "hot air: water hurts it most");

        Afflict(rig, cloud, "skill.smog_puff", victim, "status.scalded");
        Db.Statuses.Get("status.scalded").Tags.ShouldContain("burn");
        var from = rig.Events.Count;
        rig.Ticks(31);
        var burns = StatusTicks(rig, victim, from);
        burns.Count.ShouldBeInRange(2, 4, "once a second");
        burns.Sum(d => d.Amount).ShouldBeGreaterThan(0, "the burn hurts");

        Use(rig, nurse, "skill.gamot_bless");
        Has(rig, victim, "status.scalded").ShouldBeFalse();
        from = rig.Events.Count;
        rig.Ticks(30);
        StatusTicks(rig, victim, from).ShouldBeEmpty("cured");
    }

    [Fact]
    public void The_cable_tangle_s_snag_roots_and_scratches_and_the_manager_frees_the_root_and_the_nurse_stops_the_bleed()
    {
        var rig = Rig();
        var manager = Player(rig, 4, 4, "job.project_manager", ("skill.clear_the_bottleneck", 1));
        var nurse = Player(rig, 4, 5, "job.company_nurse", ("skill.gamot_bless", 1));
        var victim = Player(rig, 6, 4);
        var cables = rig.AddMonster(Db.Monsters.Get(Skywalk.Cables), new GridCell(8, 4));   // the snag reaches two cells
        rig.Ticks();

        Afflict(rig, cables, "skill.cable_snag", victim, "status.packet_loss", "status.paper_cut");
        Db.Statuses.Get("status.packet_loss").Tags.ShouldContain("root");
        Db.Statuses.Get("status.paper_cut").Tags.ShouldContain("bleed");
        var root = Status(rig, victim, "status.packet_loss")!;
        (root.EndsAtMs - root.StartedAtMs).ShouldBe(2500);
        rig.Get(victim).CannotMove.ShouldBeTrue();
        var held = rig.Get(victim).Cell;
        rig.Send(new MoveTo(victim, new GridCell(6, 9)));
        rig.Ticks(8);
        rig.Get(victim).Cell.ShouldBe(held, "rooted: the order to walk away does nothing");

        Use(rig, manager, "skill.clear_the_bottleneck");
        Has(rig, victim, "status.packet_loss").ShouldBeFalse();
        rig.Get(victim).CannotMove.ShouldBeFalse();
        Has(rig, victim, "status.paper_cut").ShouldBeTrue("a bleed is the Nurse's to cure, not the Manager's");
        var from = rig.Events.Count;
        rig.Ticks(21);
        StatusTicks(rig, victim, from).Sum(d => d.Amount).ShouldBeGreaterThan(0, "the scratch bleeds");

        Use(rig, nurse, "skill.gamot_bless");
        Has(rig, victim, "status.paper_cut").ShouldBeFalse();
    }

    [Fact]
    public void The_trolley_s_charge_is_stopped_by_hr_s_notice_to_explain_and_throws_its_target_back_when_nobody_stops_it()
    {
        var rig = Rig(ai: true);
        var hr = Player(rig, 6, 4, "job.human_resources", ("skill.notice_to_explain", 5));
        var tank = Player(rig, 10, 4);
        rig.Ticks();
        var trolley = Brained(rig, Skywalk.Trolley, new GridCell(11, 4));

        // It attacks on sight, and sooner or later winds up its charge: over a second on the cast bar.
        rig.TickUntil(() => rig.Of<SkillCastStarted>().Any(c => c.Caster == trolley), 600, "the wind-up");
        var cast = rig.Of<SkillCastStarted>().Single(c => c.Caster == trolley);
        (cast.SkillId, cast.Target).ShouldBe(("skill.trolley_charge", tank));
        cast.CastMs.ShouldBeGreaterThanOrEqualTo(800);

        rig.Send(new UseSkill(hr, "skill.notice_to_explain", 0, trolley, null));
        rig.TickUntil(() => rig.Of<SkillInterrupted>().Count > 0, 8, "the interrupt");
        rig.Ticks(cast.CastMs / 100 + 2);
        rig.Of<SkillCastEnded>().Single(e => e.Caster == trolley).ShouldBe(new SkillCastEnded(trolley, "skill.trolley_charge", CastResults.Interrupted));
        rig.Of<SkillInterrupted>().Single().ShouldBe(new SkillInterrupted(hr, trolley, "skill.trolley_charge"));
        rig.Of<KnockedBack>().ShouldBeEmpty("the charge never came");
        rig.Of<SkillUsed>().ShouldNotContain(u => u.Caster == trolley);

        // Left alone it charges again once the notice has run out, and this time it lands: three cells back, away from the trolley.
        rig.TickUntil(() => rig.Of<KnockedBack>().Count > 0, 1500, "a charge that lands");
        var thrown = rig.Of<KnockedBack>().First();
        (thrown.Source, thrown.Target).ShouldBe((trolley, tank));
        GridDistance.Chebyshev(thrown.From, thrown.To).ShouldBe(3);
        GridDistance.Chebyshev(thrown.To, rig.Get(trolley).Cell).ShouldBeGreaterThan(GridDistance.Chebyshev(thrown.From, rig.Get(trolley).Cell), "away from the trolley");
    }

    [Fact]
    public void The_turnstile_and_the_escalator_cannot_be_pulled_and_a_trolley_can()
    {
        (Db.Monsters.Get(Skywalk.Turnstile).Immovable, Db.Monsters.Get(Skywalk.Escalator).Immovable, Db.Monsters.Get(Skywalk.Trolley).Immovable).ShouldBe((true, true, false));
        Db.Monsters.Get(Skywalk.Turnstile).Stats["def"].ShouldBeGreaterThanOrEqualTo(1.8 * Skywalk.Monsters.Where(m => m != Skywalk.Turnstile).Max(m => Db.Monsters.Get(m).Stats["def"]),
            "the armoured one: about twice the DEF of anything else here, so a shred or a hit that ignores DEF is worth casting");
        var rig = Rig();
        const string whip = "skill.cat6_whip_lash";
        var first = Player(rig, 4, 2, "job.network_engineer", (whip, 5));
        var second = Player(rig, 4, 6, "job.network_engineer", (whip, 5));
        var third = Player(rig, 4, 10, "job.network_engineer", (whip, 5));
        var turnstile = rig.AddMonster(Db.Monsters.Get(Skywalk.Turnstile), new GridCell(9, 2));
        var escalator = rig.AddMonster(Db.Monsters.Get(Skywalk.Escalator), new GridCell(9, 6));
        var trolley = rig.AddMonster(Db.Monsters.Get(Skywalk.Trolley), new GridCell(9, 10));
        rig.Ticks();
        foreach (var id in new[] { first, second, third }) rig.Get(id).Weapon = new EquippedWeapon("item.cat6_whip", WeaponTypes.Spear, 0, 0, 2, null);

        Use(rig, first, whip, turnstile);
        Use(rig, second, whip, escalator);
        Use(rig, third, whip, trolley);
        rig.Ticks(2);

        rig.Get(turnstile).Cell.ShouldBe(new GridCell(9, 2), "bolted to the floor");
        rig.Get(escalator).Cell.ShouldBe(new GridCell(9, 6));
        rig.Get(trolley).Cell.ShouldBe(new GridCell(5, 10), "four cells toward the caster: next to it");
        rig.Of<Pulled>().Single().Target.ShouldBe(trolley);
        foreach (var monster in new[] { turnstile, escalator, trolley }) Has(rig, monster, "status.stun").ShouldBeTrue("the rest of the skill still runs");
    }

    [Fact]
    public void The_escalator_shuts_its_safety_cover_first_which_soaks_hits_until_the_analyst_s_req_gathering_strips_it()
    {
        var def = Db.Monsters.Get(Skywalk.Escalator);
        def.Ai.TauntResist.ShouldBe(0.2, "low: a tank's taunt holds it four times in five");
        def.Ai.Skills.Select(s => (s.SkillId, s.Chance)).ToList().ShouldBe([("skill.safety_cover", 1.0), ("skill.step_slam", 0.5)]);

        var rig = Rig(ai: true);
        var analyst = Player(rig, 6, 4, "job.business_analyst", ("skill.requirement_gathering", 1));
        var tank = Player(rig, 10, 4);
        rig.Ticks();
        var escalator = Brained(rig, Skywalk.Escalator, new GridCell(11, 4));

        // The first thing it does in a fight is its shield: an eighth of its HP as a pool.
        rig.TickUntil(() => Has(rig, escalator, "status.safety_cover"), 100, "the shield");
        rig.Of<SkillCastStarted>().First(c => c.Caster == escalator).SkillId.ShouldBe("skill.safety_cover");
        var cover = Status(rig, escalator, "status.safety_cover")!;
        var maxHp = rig.Get(escalator).Vitals!.MaxHp;
        maxHp.ShouldBe(900);
        cover.AbsorbLeft.ShouldBe(maxHp * 12L / 100);
        (cover.EndsAtMs - cover.StartedAtMs).ShouldBe(10000);

        // A hit goes into the pool, not into its HP.
        rig.Send(new AttackTarget(tank, escalator));
        rig.TickUntil(() => rig.Of<DamageAbsorbed>().Any(a => a.Target == escalator), 100, "a soaked hit");
        rig.Hp(escalator).ShouldBe(maxHp);
        Has(rig, escalator, "status.safety_cover").ShouldBeTrue();

        // The strip takes the newest buff, which is the cover; the next hit lands.
        Use(rig, analyst, "skill.requirement_gathering", escalator);
        Has(rig, escalator, "status.safety_cover").ShouldBeFalse();
        rig.Of<StatusRemoved>().ShouldContain(r => r.Target == escalator && r.StatusId == "status.safety_cover");
        rig.TickUntil(() => rig.Hp(escalator) < maxHp, 100, "a hit on its HP");

        // Its slam is the long wind-up: 1.6 seconds on the cast bar, around itself.
        rig.TickUntil(() => rig.Of<SkillCastStarted>().Any(c => c.Caster == escalator && c.SkillId == "skill.step_slam"), 1500, "the slam's wind-up");
        rig.Of<SkillCastStarted>().First(c => c.Caster == escalator && c.SkillId == "skill.step_slam").CastMs.ShouldBe(1600);
    }

    // ---- the server playing for the player ----

    [Fact]
    public void The_autopilot_s_route_from_the_plaza_to_the_skywalk_is_one_warp_and_the_old_routes_are_unchanged()
    {
        var travel = new TravelMap(Db.Grids.Values);
        var start = new GridCell(Db.Balance.NewCharacter.StartX, Db.Balance.NewCharacter.StartY);
        foreach (var spawn in Grid.Spawns)
        {
            // Wherever a quest sends a character on this map, the journey from the plaza's start cell is planned (ARCHITECTURE §6.4.2), with one warp: the stairs.
            var target = travel.AddTarget(Skywalk.Map, Walkable(Grid, spawn.Area));
            var route = travel.Plan(Skywalk.Plaza, start, target);
            (route.Cost.Reachable, route.Cost.Warps, route.ToWarp).ShouldBe((true, 1, true), spawn.MonsterId);
            travel.Plan(Skywalk.Basement, new GridCell(2, 7), target).Cost.Warps.ShouldBe(1, "and from the basement: its stairwell");
        }
        // The plaza's two older journeys take the warp they always took: one warp each, not a detour over the skywalk.
        var basement = Db.GetGrid(Skywalk.Basement);
        travel.Plan(Skywalk.Plaza, start, travel.AddTarget(Skywalk.Basement, Walkable(basement, basement.Spawns[0].Area))).Cost.Warps.ShouldBe(1);
        travel.Plan(Skywalk.Plaza, start, travel.AddTarget("map.office_floor", [new GridCell(24, 31)])).Cost.Warps.ShouldBe(1);
        // And the walk to the stairs itself, by the server's own path limits, is a short one that steps on no other warp.
        var plaza = Db.GetGrid(Skywalk.Plaza);
        var path = new List<GridCell>();
        new Pathfinder().FindPath(plaza, start, Skywalk.PlazaStairs, new PathLimits(Db.Balance.Movement.MaxPathLength, Db.Balance.Movement.MaxNodesExpanded), path).ShouldBe(PathStatus.Found);
        path.Take(path.Count - 1).ShouldNotContain(c => plaza.Warps.Any(w => w.Cell.Equals(c)));
        path.Count.ShouldBeLessThanOrEqualTo(20);
    }

    [Fact]
    public void A_level_15_character_auto_battles_on_the_west_lane_and_leaves_the_elite_alone_until_it_is_within_five_levels()
    {
        var rig = new AutopilotRig(Db);
        var anchor = new GridCell(15, 11);   // the west lane: umbrellas (12) and pigeons (13)
        var player = rig.Join(anchor, Skywalk.Map);
        rig.Progress(player).BaseLevel = 15;
        rig.Battle(player);
        rig.TickUntil(() => rig.Of<MonsterKilled>().Count(k => k.Credited.Contains(player)) >= 3, 1500, "three kills");
        rig.Of<MonsterKilled>().Where(k => k.Credited.Contains(player)).Select(k => k.MonsterId).ShouldAllBe(m => m == Skywalk.Umbrella || m == Skywalk.Pigeon);
        GridDistance.Chebyshev(rig.Get(player).Cell, anchor).ShouldBeLessThanOrEqualTo(Db.Balance.AutoBattle.RadiusCells + Db.Balance.AutoBattle.RetaliateExtraCells + 1);
        rig.Get(player).MapId.ShouldBe(Skywalk.Map);
        rig.Status(player).Mode.ShouldBe(AutopilotModes.Running);

        // Beside the elite: at level 15 the Stuck Escalator (22) is more than five levels above and is left alone while the Cable Tangles (19) are fought;
        // from level 17 on it is fought like anything else, because it is no boss.
        var mall = new AutopilotRig(Db);
        var second = mall.Join(new GridCell(48, 3), Skywalk.Map);
        mall.Progress(second).BaseLevel = 15;
        var elites = mall.World.GetInstance(Skywalk.Map).Entities.Where(e => e.DefinitionId == Skywalk.Escalator).Select(e => e.Id).ToList();
        elites.Count.ShouldBe(1);
        mall.Battle(second);
        mall.TickUntil(() => mall.Of<MonsterKilled>().Count(k => k.Credited.Contains(second)) >= 2, 2500, "two kills by the mall");
        mall.Of<AttackStarted>().Where(a => a.Attacker == second).Select(a => a.Target).ShouldNotContain(elites[0]);
        mall.Of<MonsterKilled>().Select(k => k.MonsterId).ShouldNotContain(Skywalk.Escalator);
        var elite = Db.Monsters.Get(Skywalk.Escalator);
        AutopilotRules.Fights(Db.Balance.AutoBattle, AutoBattleFilters.Nearby, 15, elite.Level, elite.Boss, false).ShouldBeFalse();
        AutopilotRules.Fights(Db.Balance.AutoBattle, AutoBattleFilters.Nearby, 17, elite.Level, elite.Boss, false).ShouldBeTrue();
        mall.Log.Lines.ShouldNotContain(l => l.StartsWith("ERROR", StringComparison.Ordinal));
    }
}
