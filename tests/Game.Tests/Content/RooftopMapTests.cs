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
using Game.Server.World.GroundZones;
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
/// The places of Sinag Tower Rooftop (T-1065) that the tests walk to. The cells are the ones the map's plan marks (<c>tools/mapgen/rooftop.py</c>, which writes
/// <c>themes/default/maps/tower_rooftop.authoring.tscn</c>), and the one new warp of the office floor (<c>tools/mapgen/office_floor.py</c>).
/// </summary>
internal static class Rooftop
{
    public const string Map = "map.tower_rooftop";
    public const string Office = "map.office_floor";
    public const string Plaza = "map.starter_meadow";

    /// <summary>The office floor's fire door, in the server corner's north-east nook, and where the stairs down let a character out, two steps from it.</summary>
    public static readonly GridCell OfficeDoor = new(46, 1), OfficeArrival = new(45, 3);

    /// <summary>The hatch in the roof's south parapet (the warp), and where the stairs up let a character out, two cells north of it on the landing.</summary>
    public static readonly GridCell Hatch = new(3, 28), Arrival = new(3, 26);

    /// <summary>Where the map sends a character back to: the middle of the landing.</summary>
    public static readonly GridCell Respawn = new(4, 24);

    public static readonly GridRect Landing = new(1, 22, 6, 6);

    public const string Crow = "monster.rooftop_crow", Drip = "monster.drip_tray", Dish = "monster.satellite_dish", Compressor = "monster.aircon_compressor",
        Tank = "monster.tank_overflow", Cable = "monster.feral_lan_cable", Rack = "monster.server_rack", Queue = "monster.ticket_queue", Bot = "monster.blue_screen_bot",
        Ups = "monster.ups_battery", Mainframe = "monster.legacy_mainframe";

    public static readonly string[] Monsters = [Crow, Drip, Dish, Compressor, Tank, Cable, Rack, Queue, Bot, Ups, Mainframe];
}

/// <summary>
/// T-1065: Sinag Tower Rooftop (<c>map.tower_rooftop</c>) as the real content has it. First the map: it loads, its stairs join the office floor both ways, its
/// landing is safe, every spawn area is walked to and lies outside it, its look is two meshes, it is reached from the plaza by the lift and the stairs. Then its
/// eleven monsters on the real combat pipeline, each with the mechanic it was given and what answers it: the crow's blink, the puddle, the chain, the charge,
/// the aura that soaks, the lasso, the rack's burn that stacks, the queue's stacking slow, the stun that the next hit breaks, the bank's shield that recharges
/// unless it is hit without pause and its blast, the mainframe's pull, its debt and the death it cheats once. Then auto-battle on the roof.
/// </summary>
public class RooftopMapTests
{
    private static ContentDatabase Db => TestGrids.SampleContent;

    private static MapGrid Grid => Db.GetGrid(Rooftop.Map);

    private static readonly Lazy<TravelMap> Travel = new(() => new TravelMap(Db.Grids.Values));

    private static bool InZone(MapGrid grid, GridCell cell, string kind) => grid.Zones.Any(z => z.Kind == kind && z.Area.Contains(cell.X, cell.Y));

    private static IEnumerable<GridCell> Walkable(MapGrid grid, GridRect area)
    {
        for (var y = area.Y; y < area.Y + area.H; y++)
        for (var x = area.X; x < area.X + area.W; x++)
            if (grid.IsWalkable(x, y)) yield return new GridCell(x, y);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Game.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Game.sln not found above " + AppContext.BaseDirectory);
    }

    // ---- the map ----

    [Fact]
    public void The_rooftop_loads_with_its_name_its_size_its_music_and_a_respawn_cell_on_the_safe_landing()
    {
        var map = Db.Maps.Get(Rooftop.Map);
        map.Name.ShouldBe("Sinag Tower Rooftop");
        map.Name.Length.ShouldBeLessThanOrEqualTo(24);
        (Grid.Width, Grid.Height).ShouldBe((44, 29));
        (Grid.Width * Grid.Height).ShouldBeLessThanOrEqualTo(Db.Balance.Movement.MaxNodesExpanded, "no path search on the map is cut off (balance.yaml movement)");
        new GridCell(map.Respawn!.X, map.Respawn.Y).ShouldBe(Rooftop.Respawn);
        InZone(Grid, Rooftop.Respawn, ZoneKinds.Safe).ShouldBeTrue();
        Grid.Npcs.ShouldBeEmpty();
        map.Instance.ShouldBe(MapInstanceModes.Shared);
        map.Channels.ShouldBeNull("a hunting map: its crowd is bounded by its spawns (MAP_AUTHORING \"A hub with channels\")");
        // An existing track by map kind (T-1049): a hunting ground's. The ambience is the plaza's outdoor one, as on the skywalk.
        map.MusicAssetKey.ShouldBe("music.map.field");
        map.AmbienceAssetKey.ShouldBe(Db.Maps.Get(Rooftop.Plaza).AmbienceAssetKey);
    }

    [Fact]
    public void Its_stairs_join_the_office_floor_both_ways_on_walkable_cells_that_are_no_warp()
    {
        var office = Db.GetGrid(Rooftop.Office);
        (GridWarp Warp, MapGrid From, MapGrid To)[] pairs =
        [
            (new GridWarp { Cell = Rooftop.OfficeDoor, TargetMapId = Rooftop.Map, TargetCell = Rooftop.Arrival }, office, Grid),
            (new GridWarp { Cell = Rooftop.Hatch, TargetMapId = Rooftop.Office, TargetCell = Rooftop.OfficeArrival }, Grid, office),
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
        Grid.Warps.Count.ShouldBe(1);

        // The office floor keeps its four warps in the order they had (by row): the fire door is the second, after the After-Hours door in the same row.
        office.Warps.Select(w => (w.Cell, w.TargetMapId)).ToList().ShouldBe([
            (new GridCell(30, 1), "map.after_hours_floor"), (Rooftop.OfficeDoor, Rooftop.Map), (new GridCell(46, 32), "map.coffee_break"),
            (new GridCell(23, 34), Rooftop.Plaza), (new GridCell(24, 34), Rooftop.Plaza)]);
        // From where the lift lets a character out, the lift is still the nearest warp (run-e2e -Run office takes the nearest).
        static long Squared(GridCell a, GridCell b) => (long)(a.X - b.X) * (a.X - b.X) + (long)(a.Y - b.Y) * (a.Y - b.Y);
        office.Warps.MinBy(w => Squared(w.Cell, new GridCell(24, 31)))!.TargetMapId.ShouldBe(Rooftop.Plaza);
        // A door nobody takes in passing: the fire door is a nook, walled on three sides, its only floor neighbours to the south.
        foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (-1, -1), (1, -1) })
            office.IsWalkable(Rooftop.OfficeDoor.X + dx, Rooftop.OfficeDoor.Y + dy).ShouldBeFalse($"beside the fire door: {dx}, {dy}");
        // And the hatch is one step off the landing, in the parapet's row: beside it and south of it nothing can be walked.
        foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, 1), (-1, 1), (1, 1) })
            Grid.IsWalkable(Rooftop.Hatch.X + dx, Rooftop.Hatch.Y + dy).ShouldBeFalse($"beside the hatch: {dx}, {dy}");
        InZone(Grid, Rooftop.Hatch, ZoneKinds.Safe).ShouldBeFalse();
    }

    [Fact]
    public void The_landing_is_the_one_safe_zone_and_there_is_no_pvp_zone()
    {
        Grid.Zones.Select(z => (z.Kind, z.Area)).ToList().ShouldBe([(ZoneKinds.Safe, Rooftop.Landing)]);
        foreach (var cell in new[] { Rooftop.Arrival, Rooftop.Respawn }) InZone(Grid, cell, ZoneKinds.Safe).ShouldBeTrue(cell.ToString());
        Walkable(Grid, Rooftop.Landing).Count().ShouldBe(36, "a landing of 6 x 6 cells of roof");
    }

    [Fact]
    public void Every_spawn_area_is_walked_to_from_the_respawn_cell_lies_outside_the_landing_and_has_room()
    {
        var total = 0;
        foreach (var spawn in Grid.Spawns)
        {
            var monster = Db.Monsters.Get(spawn.MonsterId);
            var free = Walkable(Grid, spawn.Area).ToList();
            free.Count.ShouldBeGreaterThanOrEqualTo(spawn.Count * 4, monster.Id + ": at least four cells of floor a monster");
            foreach (var cell in free)
            {
                Travel.Value.Connected(Rooftop.Map, Rooftop.Respawn, cell).ShouldBeTrue($"{monster.Id} at {cell}");
                InZone(Grid, cell, ZoneKinds.Safe).ShouldBeFalse($"{monster.Id} at {cell}");
                // A monster that attacks on sight cannot see a character who has just come up the stairs.
                if (monster.Ai.Aggressive) GridDistance.Chebyshev(cell, Rooftop.Arrival).ShouldBeGreaterThan(monster.Ai.AggroRange, $"{monster.Id} at {cell}");
            }
            total += spawn.Count;
        }
        Grid.Spawns.Select(s => s.MonsterId).Distinct().ShouldBe(Rooftop.Monsters, ignoreOrder: true);
        total.ShouldBe(43);
        // Packs of two or three crows on and around the helipad.
        Grid.Spawns.Where(s => s.MonsterId == Rooftop.Crow).Select(s => s.Count).ShouldAllBe(c => c >= 2 && c <= 3);
        Grid.Spawns.Where(s => !Db.Monsters.Get(s.MonsterId).Boss && s.MonsterId is not (Rooftop.Ups or Rooftop.Mainframe)).ShouldAllBe(s => s.RespawnSeconds >= 15 && s.RespawnSeconds <= 20);
        // The two elites are rare: one each, ten and fifteen minutes to come back.
        Grid.Spawns.Where(s => s.MonsterId is Rooftop.Ups or Rooftop.Mainframe).Select(s => (s.MonsterId, s.Count, s.RespawnSeconds)).ToList()
            .ShouldBe([(Rooftop.Mainframe, 1, 900.0), (Rooftop.Ups, 1, 600.0)], ignoreOrder: true);
        // The roof's monsters stand on the roof (x below 24), the server room's in the wing.
        foreach (var spawn in Grid.Spawns)
        {
            var inWing = spawn.MonsterId is Rooftop.Cable or Rooftop.Rack or Rooftop.Queue or Rooftop.Bot or Rooftop.Ups or Rooftop.Mainframe;
            (spawn.Area.X >= 24).ShouldBe(inWing, spawn.MonsterId);
        }
    }

    /// <summary>The narrow ways where a pull, a chain and an aura decide a fight: the wing's one door, its cable corridor and the cold aisles between the racks.</summary>
    [Fact]
    public void The_wing_is_entered_by_one_door_and_its_aisles_are_two_cells_wide_between_racks_that_block_the_line_of_sight()
    {
        // The wing (x 24 and up) is walled; its one way in from the roof is the two-cell door at x 24.
        var ways = Enumerable.Range(0, Grid.Height).Where(y => Grid.IsWalkable(24, y)).ToList();
        ways.ShouldBe([12, 13]);
        // The cable corridor: four wide, walls north and south.
        for (var x = 25; x <= 30; x++)
        {
            for (var y = 11; y <= 14; y++) Grid.IsWalkable(x, y).ShouldBeTrue($"the corridor at ({x}, {y})");
            Grid.BlocksLos(x, 10).ShouldBeTrue();
            Grid.BlocksLos(x, 15).ShouldBeTrue();
        }
        // The cold aisles: two cells of floor between two racks, the racks block the line of sight (a chain does not jump through them).
        foreach (var (x0, y0, y1) in new[] { (33, 1, 9), (36, 1, 9), (33, 17, 26) })
            for (var y = y0; y <= y1; y++)
            {
                (Grid.IsWalkable(x0, y) && Grid.IsWalkable(x0 + 1, y)).ShouldBeTrue($"the aisle at ({x0}, {y})");
                Grid.BlocksLos(x0 - 1, y).ShouldBeTrue($"the rack west of ({x0}, {y})");
                Grid.BlocksLos(x0 + 2, y).ShouldBeTrue($"the rack east of ({x0 + 1}, {y})");
            }
        // An aura of two cells covers an aisle from wall to wall: whoever walks past a rack stands in its Hot Aisle.
        Db.Statuses.Get("status.overheating").Auras.ShouldHaveSingleItem().Radius.ShouldBe(2);
        // On the roof, nothing blocks the line of sight but the two water tanks: the open ground of the dish's chain.
        for (var y = 0; y < Grid.Height; y++)
        for (var x = 0; x < 24; x++)
            if (Grid.BlocksLos(x, y)) (y <= 2 && x >= 14 && x <= 20).ShouldBeTrue($"a wall on the roof at ({x}, {y})");
    }

    [Fact]
    public void The_look_is_the_city_below_and_one_mesh_and_the_scenes_follow_the_map_rules()
    {
        var maps = Path.Combine(RepoRoot(), "themes", "default", "maps");
        var look = File.ReadAllText(Path.Combine(maps, "tower_rooftop.tscn"));
        Regex.Matches(look, "type=\"MeshInstance3D\"").Count.ShouldBe(2, "the city plane and one mesh: two draw calls (ARCHITECTURE §9)");
        look.ShouldContain("vertex_color_use_as_albedo = true");
        look.ShouldContain("toon_light.gdshaderinc");
        Regex.Matches(look, "type=\"StandardMaterial3D\"").Count.ShouldBe(1, "one material for the whole look: a second one is a second draw call");
        look.ShouldNotContain("Marker3D", customMessage: "the look scene ships in the app: markers belong to the authoring scene (hard rule 11)");
        look.ShouldNotContain("monster.", customMessage: "nothing about what spawns here is in the scene that ships");
        look.ShouldNotContain("ext_resource", customMessage: "no file beside the scene: no texture, no binary art");
        look.ShouldNotContain("Light3D");
        new FileInfo(Path.Combine(maps, "tower_rooftop.tscn")).Length.ShouldBeLessThan(45_000, "the scene is text in a pack with a size budget: visible faces only, compressed attributes");

        var authoringText = File.ReadAllText(Path.Combine(maps, "tower_rooftop" + MapSceneHash.AuthoringSuffix));
        Regex.Matches(authoringText, "map_marker = \"spawn\"").Count.ShouldBe(Grid.Spawns.Count);
        Regex.Matches(authoringText, "map_marker = \"warp\"").Count.ShouldBe(1);
        var themes = Path.Combine(RepoRoot(), "themes");
        foreach (var name in new[] { "tower_rooftop", "office_floor" })
        {
            var hash = MapSceneHash.Compute(File.ReadAllText(Path.Combine(maps, name + MapSceneHash.AuthoringSuffix)), resource =>
            {
                var file = Path.Combine(themes, resource["res://themes/".Length..].Replace('/', Path.DirectorySeparatorChar));
                return File.Exists(file) ? File.ReadAllBytes(file) : null;
            });
            hash.Problems.ShouldBeEmpty();
            using var grid = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "content", "maps", name + ".grid.json")));
            hash.Hash.ShouldBe(grid.RootElement.GetProperty("source_scene_hash").GetString(), name + ": the committed grid is the export of these scenes");
        }
    }

    [Fact]
    public void The_monsters_are_things_and_pests_drawn_by_variants_of_the_placeholder_rigs_and_their_texts_fit()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "themes", "default", "asset-manifest.json")));
        foreach (var id in Rooftop.Monsters)
        {
            var monster = Db.Monsters.Get(id);
            monster.Race.ShouldBeOneOf(MonsterRaces.Formless, MonsterRaces.Beast, MonsterRaces.Insect);   // ADR-005: never a kind of person
            monster.Level.ShouldBeInRange(22, 35);
            monster.Boss.ShouldBeFalse("no field boss on this map: the elites are rare monsters, and auto-battle treats them by level");
            monster.Name.Length.ShouldBeLessThanOrEqualTo(24, monster.Name);
            monster.Name.Split(' ', '-').ShouldAllBe(word => word.Length <= 15, monster.Name);
            var entry = manifest.RootElement.GetProperty(monster.ModelAssetKey!);
            entry.TryGetProperty("variant_of", out var of).ShouldBeTrue(monster.ModelAssetKey);
            manifest.RootElement.GetProperty(of.GetString()!).TryGetProperty("file", out _).ShouldBeTrue();
            entry.TryGetProperty("file", out _).ShouldBeFalse("no new model file: a recoloured, rescaled existing rig (THEMES.md §2)");
            foreach (var cast in monster.Ai.Skills)
            {
                var skill = Db.Skills.Get(cast.SkillId);
                skill.Name.Length.ShouldBeLessThanOrEqualTo(14, skill.Name);
                skill.Name.Split(' ').ShouldAllBe(word => word.Length <= 9, skill.Name);
                skill.Description!.Length.ShouldBeLessThanOrEqualTo(85, skill.Description);
                cast.Level.ShouldBeLessThanOrEqualTo(skill.MaxLevel);
                skill.IconAssetKey.ShouldBeNull("a monster skill has no icon (D-1047)");
            }
        }
        foreach (var status in new[] { "cold_draft", "overflowing", "soaked", "overheating", "hot_aisle", "thermal_buildup", "ticket_intake", "not_responding",
                     "ups_recharging", "ups_charge", "ups_failsafe", "technical_debt", "backup_tape" }.Select(s => Db.Statuses.Get("status." + s)))
        {
            status.Name.Length.ShouldBeLessThanOrEqualTo(24, status.Name);
            status.Description!.Length.ShouldBeLessThanOrEqualTo(68, status.Description);
            // Each borrows the picture of an existing status of the same kind (buff or debuff frame): no new icon, no new byte in the theme.
            var owner = Db.Statuses.All.First(s => s.IconAssetKey == status.IconAssetKey && s.Id != status.Id);
            owner.Debuff.ShouldBe(status.Debuff, status.Id + " shares " + owner.Id + "'s picture");
        }
        Db.Monsters.All.Select(m => m.Name).ShouldBeUnique();
    }

    // ---- on the server: the walk up and back ----

    [Fact]
    public void A_character_takes_the_lift_and_the_fire_stairs_up_from_the_plaza_is_safe_on_the_landing_and_walks_down_again()
    {
        var rig = new QuestRig();
        var player = rig.Join();
        rig.TakeWarp(player, new GridCell(1, 10), Rooftop.Office);
        rig.Get(player).Cell.ShouldBe(new GridCell(24, 31));
        rig.TakeWarp(player, Rooftop.OfficeDoor, Rooftop.Map);
        rig.Get(player).Cell.ShouldBe(Rooftop.Arrival);
        var monsters = rig.World.GetInstance(Rooftop.Map).Entities.Where(e => e.Kind == EntityKind.Monster).ToList();
        monsters.Count.ShouldBe(43);
        monsters.Select(e => e.DefinitionId).Distinct().ShouldBe(Rooftop.Monsters, ignoreOrder: true);
        monsters.ShouldAllBe(e => Grid.IsWalkable(e.Cell.X, e.Cell.Y) && !InZone(Grid, e.Cell, ZoneKinds.Safe));
        rig.Ticks(30);
        rig.Of<DamageDealt>().ShouldNotContain(d => d.Target == player, "nothing reaches a character on the landing");

        rig.TakeWarp(player, Rooftop.Hatch, Rooftop.Office);
        rig.Get(player).Cell.ShouldBe(Rooftop.OfficeArrival);
        rig.Log.Lines.ShouldNotContain(l => l.StartsWith("ERROR", StringComparison.Ordinal));
    }

    // ---- on the server: each monster's mechanic, and what answers it ----

    private const string Trainee = "job.wanderer";
    private const int MaxHp = 1000, MaxSp = 200;

    private static readonly Lazy<EffectLibrary> Library = new(() => new EffectLibrary(Db.Skills.All, Db.Items.All, Db.Statuses.All, Db.Dialogue.All, Db.Quests.All));

    /// <summary>An open field with the real monsters, skills and statuses on the real combat pipeline, triggers, auras and ground zones included.</summary>
    private static CombatRig Rig(bool ai = false, ulong seed = 1) =>
        new(TestCombat.Open(40, 12), Rooftop.Monsters.Select(Db.Monsters.Get), TestCombat.Balance(), ai: ai, seed: seed, effects: Library.Value, triggers: true, content: Db, auras: true, zones: true);

    private static EntityId Player(CombatRig rig, int x, int y, string job = Trainee, params (string Skill, int Level)[] skills)
    {
        var id = rig.AddPlayer(new GridCell(x, y), TestCombat.PlayerSheet(aspd: null, speed: null, maxHp: MaxHp, hpRegen: 0, spRegen: 0, maxSp: MaxSp));
        var state = rig.Progressions.GetOrCreate(id, () => new ProgressionRules(rig.Content.Balance, rig.Content.Progression).NewCharacter(rig.Content.Balance.NewCharacter.StartJobId));
        state.JobId = job;
        foreach (var (skill, level) in skills) state.Skills[skill] = level;
        return id;
    }

    private static void Use(CombatRig rig, EntityId player, string skill, EntityId? target = null)
    {
        var used = rig.Of<SkillUsed>().Count(u => u.Caster == player && u.SkillId == skill);
        rig.Send(new UseSkill(player, skill, 0, target, null));
        rig.TickUntil(() => rig.Of<SkillUsed>().Count(u => u.Caster == player && u.SkillId == skill) > used, 60, skill + " resolved");
        rig.Ticks(2);
        rig.Of<SkillRefused>().ShouldBeEmpty();
    }

    private static EntityId Monster(CombatRig rig, string monster, int x, int y)
    {
        var id = rig.AddMonster(Db.Monsters.Get(monster), new GridCell(x, y));
        rig.Ticks();
        return id;
    }

    /// <summary>The monster's own skill, at the level its <c>ai.skills</c> casts it, as combat is asked for it when the cast ends.</summary>
    private static void Cast(CombatRig rig, EntityId monster, string skill, EntityId? target, int ticks = 3)
    {
        var level = Db.Monsters.Get(rig.Get(monster).DefinitionId!).Ai.Skills.Single(s => s.SkillId == skill).Level;
        rig.Instance.Events.Publish(new SkillRequested(monster, skill, level, target, null, rig.Now));
        rig.Ticks(ticks);
        rig.Of<SkillRefused>().ShouldBeEmpty();
    }

    /// <summary>Cast again until every one of <paramref name="statuses"/> is on the target (a status has a chance, and the blow can miss).</summary>
    private static void Afflict(CombatRig rig, EntityId monster, string skill, EntityId target, params string[] statuses)
    {
        for (var attempt = 0; attempt < 40 && !statuses.All(s => Has(rig, target, s)); attempt++) Cast(rig, monster, skill, target);
        foreach (var status in statuses) Has(rig, target, status).ShouldBeTrue(status);
    }

    private static ActiveStatus? Status(CombatRig rig, EntityId id, string status) => rig.Get(id).Statuses?.Find(status);

    private static bool Has(CombatRig rig, EntityId id, string status) => Status(rig, id, status) is not null;

    private static double Stat(CombatRig rig, EntityId id, string stat) => rig.Get(id).Stats!.Get(stat);

    private static List<DamageDealt> StatusTicks(CombatRig rig, EntityId target, int from) =>
        rig.Events.Skip(from).Select(e => e.Event).OfType<DamageDealt>().Where(d => d.Target == target && d.Result == HitResults.Status).ToList();

    [Fact]
    public void The_crow_s_swoop_blinks_it_behind_its_target()
    {
        var rig = Rig();
        var victim = Player(rig, 6, 4);
        var crow = Monster(rig, Rooftop.Crow, 9, 4);   // three cells east, inside the swoop's four
        Cast(rig, crow, "skill.crow_swoop", victim);
        rig.Of<Teleported>().ShouldContain(t => t.Entity == crow);
        rig.Get(crow).Cell.ShouldBe(new GridCell(5, 4), "the cell behind the target, seen from where the crow was");
        rig.Get(victim).Cell.ShouldBe(new GridCell(6, 4));
        Db.Monsters.Get(Rooftop.Crow).Ai.Aggressive.ShouldBeTrue("a pack that attacks on sight");
    }

    [Fact]
    public void The_drip_tray_s_puddle_slows_and_stings_whoever_stands_in_it_and_stepping_out_ends_it()
    {
        var rig = Rig();
        var victim = Player(rig, 6, 4);
        var tray = Monster(rig, Rooftop.Drip, 8, 4);
        var speed = Stat(rig, victim, DerivedStats.MoveSpeed);
        Cast(rig, tray, "skill.drip_puddle", victim);
        var placed = rig.Of<ZonePlaced>().ShouldHaveSingleItem();
        (placed.Caster, placed.Center, placed.Radius).ShouldBe((tray, new GridCell(6, 4), 1));
        var from = rig.Events.Count;
        rig.TickUntil(() => Has(rig, victim, "status.sticky_floor"), 20, "the puddle arms");
        Stat(rig, victim, DerivedStats.MoveSpeed).ShouldBeLessThan(speed);
        rig.Ticks(21);
        StatusTicks(rig, victim, from).Count.ShouldBeGreaterThanOrEqualTo(2, "a sting a second");

        rig.Send(new MoveTo(victim, new GridCell(6, 10)));
        rig.TickUntil(() => rig.Get(victim).Cell.Y >= 8, 100, "out of the puddle");
        rig.TickUntil(() => !Has(rig, victim, "status.sticky_floor"), 30, "the slow wears off soon after leaving");
    }

    [Fact]
    public void The_satellite_dish_s_beam_chains_to_two_more_players_close_together_and_not_to_one_farther_off()
    {
        var rig = Rig();
        var first = Player(rig, 6, 4);
        var second = Player(rig, 6, 6);
        var third = Player(rig, 4, 7);
        var apart = Player(rig, 6, 11);      // four cells from the nearest: out of the jump's three
        var dish = Monster(rig, Rooftop.Dish, 10, 4);
        (Db.Monsters.Get(Rooftop.Dish).AttackRange, Db.Monsters.Get(Rooftop.Dish).Ai.Aggressive).ShouldBe((4, true));
        for (var attempt = 0; attempt < 20 && rig.Of<DamageDealt>().Where(d => d.Source == dish && d.Amount > 0).Select(d => d.Target).Distinct().Count() < 3; attempt++)
            Cast(rig, dish, "skill.signal_beam", first, 72);   // its cooldown is not the AI's here: one cast at a time, a beam that misses no one is the test
        var hit = rig.Of<DamageDealt>().Where(d => d.Source == dish).Select(d => d.Target).Distinct().ToList();
        hit.ShouldBe([first, second, third], ignoreOrder: true);
        hit.ShouldNotContain(apart);
    }

    [Fact]
    public void The_compressor_s_cold_surge_crosses_to_the_far_side_rams_its_target_on_and_chills_it_until_clear_blocker()
    {
        var rig = Rig();
        var manager = Player(rig, 4, 9, "job.project_manager", ("skill.clear_the_bottleneck", 1));
        var victim = Player(rig, 7, 4);
        var compressor = Monster(rig, Rooftop.Compressor, 10, 4);
        var aspd = Stat(rig, victim, DerivedStats.Aspd);
        Cast(rig, compressor, "skill.compressor_surge", victim);
        rig.Get(compressor).Cell.ShouldBe(new GridCell(6, 4), "blinked to the target's far side");
        var thrown = rig.Of<KnockedBack>().ShouldHaveSingleItem();
        (thrown.Source, thrown.Target, thrown.From, thrown.To).ShouldBe((compressor, victim, new GridCell(7, 4), new GridCell(5, 4)), "two cells on, along the line it came");
        Has(rig, victim, "status.cold_draft").ShouldBeTrue();
        Db.Statuses.Get("status.cold_draft").Tags.ShouldContain("slow");
        Stat(rig, victim, DerivedStats.Aspd).ShouldBe(aspd * 0.85, 1e-6, "15% slower attacks at level 1");

        Use(rig, manager, "skill.clear_the_bottleneck");
        Has(rig, victim, "status.cold_draft").ShouldBeFalse();
    }

    [Fact]
    public void The_water_tank_s_overflow_soaks_everyone_within_two_cells_who_then_take_more_damage_and_dries_off_out_of_it()
    {
        var rig = Rig();
        var near = Player(rig, 6, 4);
        var far = Player(rig, 5, 8);
        var tank = Monster(rig, Rooftop.Tank, 8, 4);
        var taken = Stat(rig, near, DerivedStats.DamageTaken);
        Cast(rig, tank, "skill.overflow", null);
        Has(rig, tank, "status.overflowing").ShouldBeTrue();
        rig.TickUntil(() => Has(rig, near, "status.soaked"), 20, "the aura covers the near one");
        Has(rig, far, "status.soaked").ShouldBeFalse("four cells off: dry");
        Stat(rig, near, DerivedStats.DamageTaken).ShouldBe(taken + 15, 1e-6, "+15% damage taken at level 1");

        rig.Send(new MoveTo(near, new GridCell(3, 4)));
        rig.TickUntil(() => !Has(rig, near, "status.soaked"), 60, "out of the puddle");
        rig.Of<StatusRemoved>().ShouldContain(r => r.Target == near && r.StatusId == "status.soaked" && r.Reason == StatusEndReasons.AuraEnded);
    }

    [Fact]
    public void The_lan_cable_s_lasso_pulls_its_target_in_from_across_the_room_roots_and_scratches_it()
    {
        var rig = Rig();
        var victim = Player(rig, 5, 4);
        var cable = Monster(rig, Rooftop.Cable, 10, 4);   // five cells: the lasso's reach
        Afflict(rig, cable, "skill.cable_lasso", victim, "status.packet_loss", "status.paper_cut");
        var pulled = rig.Of<Pulled>().First();
        (pulled.Source, pulled.Target, pulled.From, pulled.To).ShouldBe((cable, victim, new GridCell(5, 4), new GridCell(9, 4)));
        rig.Get(victim).CannotMove.ShouldBeTrue("rooted beside it");
        Db.Statuses.Get("status.packet_loss").Tags.ShouldContain("root");
        Db.Statuses.Get("status.paper_cut").Tags.ShouldContain("bleed");
    }

    [Fact]
    public void The_server_rack_cannot_be_moved_and_its_hot_aisle_burns_more_every_second_one_stays_until_gamot_bless()
    {
        var rack = Db.Monsters.Get(Rooftop.Rack);
        rack.Immovable.ShouldBeTrue();
        var rig = Rig();
        var nurse = Player(rig, 4, 6, "job.company_nurse", ("skill.gamot_bless", 1));   // two cells from the victim (its area is three), three from the rack (out of its aura)
        var victim = Player(rig, 6, 4);
        var id = Monster(rig, Rooftop.Rack, 7, 4);
        Cast(rig, id, "skill.thermal_runaway", null);
        rig.TickUntil(() => Has(rig, victim, "status.hot_aisle"), 20, "the hot aisle");
        Has(rig, nurse, "status.hot_aisle").ShouldBeFalse("three cells off");
        var stacks = new List<int>();
        for (var second = 0; second < 7; second++)
        {
            rig.Ticks(10);
            stacks.Add(Status(rig, victim, "status.thermal_buildup")?.Stacks ?? 0);
        }
        stacks.ShouldBeInOrder(SortDirection.Ascending, "the longer one stays, the more stacks");
        stacks[^1].ShouldBe(Db.Statuses.Get("status.thermal_buildup").MaxStacks);
        var from = rig.Events.Count;
        rig.Ticks(10);
        StatusTicks(rig, victim, from).Sum(d => d.Amount).ShouldBeGreaterThanOrEqualTo(5, "five stacks burn five a second");

        Use(rig, nurse, "skill.gamot_bless");
        rig.Of<StatusRemoved>().ShouldContain(r => r.Target == victim && r.StatusId == "status.thermal_buildup" && r.Reason == StatusEndReasons.Removed,
            "a burn: the Nurse cures it");
        (Status(rig, victim, "status.thermal_buildup")?.Stacks ?? 0).ShouldBeLessThanOrEqualTo(2, "and it builds again from one while one stays");
    }

    [Fact]
    public void Each_hit_of_the_ticket_queue_files_a_stack_of_micromanaged_and_clear_blocker_clears_them()
    {
        var rig = Rig();
        var manager = Player(rig, 2, 9, "job.project_manager", ("skill.clear_the_bottleneck", 1));
        var victim = Player(rig, 6, 4);
        var queue = Monster(rig, Rooftop.Queue, 7, 4);
        var aspd = Stat(rig, victim, DerivedStats.Aspd);
        Cast(rig, queue, "skill.auto_assign", null);
        Has(rig, queue, "status.ticket_intake").ShouldBeTrue();
        for (var i = 0; i < 40 && (Status(rig, victim, "status.micromanaged")?.Stacks ?? 0) < 3; i++)
        {
            rig.Request(queue, victim);
            rig.Ticks(12);
        }
        Status(rig, victim, "status.micromanaged")!.Stacks.ShouldBeGreaterThanOrEqualTo(3, "a stack a landed hit");
        Stat(rig, victim, DerivedStats.Aspd).ShouldBeLessThan(aspd);
        var hits = rig.Of<DamageDealt>().Count(d => d.Source == queue && d.Target == victim && d.Amount > 0 && d.Result != HitResults.Status);
        Status(rig, victim, "status.micromanaged")!.Stacks.ShouldBeLessThanOrEqualTo(hits);

        Use(rig, manager, "skill.clear_the_bottleneck");
        Has(rig, victim, "status.micromanaged").ShouldBeFalse();
    }

    [Fact]
    public void The_blue_screen_bot_freezes_its_target_until_the_next_hit_that_lands_wakes_it()
    {
        var rig = Rig();
        var victim = Player(rig, 6, 4);
        var bot = Monster(rig, Rooftop.Bot, 7, 4);   // beside it: inside Fatal Error's three and its own reach
        Afflict(rig, bot, "skill.fatal_exception", victim, "status.not_responding");
        (rig.Get(victim).CannotMove, rig.Get(victim).CannotAttack, rig.Get(victim).CannotUseSkills).ShouldBe((true, true, true));
        Db.Statuses.Get("status.not_responding").BreaksOnDamage.ShouldBeTrue();
        Db.Statuses.Get("status.blue_screen").BreaksOnDamage.ShouldBeFalse("the Software Developer's own stun is left as it was");

        var hp = rig.Hp(victim);
        for (var i = 0; i < 40 && rig.Hp(victim) == hp; i++)
        {
            rig.Request(bot, victim);
            rig.Ticks(12);
        }
        rig.Hp(victim).ShouldBeLessThan(hp, "a hit that lands");
        Has(rig, victim, "status.not_responding").ShouldBeFalse();
        rig.Of<StatusRemoved>().ShouldContain(r => r.Target == victim && r.StatusId == "status.not_responding" && r.Reason == StatusEndReasons.Broken);
    }

    [Fact]
    public void The_ups_bank_s_charge_is_topped_up_while_it_recharges_a_hit_on_its_hp_breaks_the_recharge_and_its_last_cell_blasts_who_is_near()
    {
        var rig = Rig();
        var near = Player(rig, 7, 4);
        var away = Player(rig, 5, 7);    // three cells off: out of the blast's two
        var bank = Monster(rig, Rooftop.Ups, 8, 4);
        Db.Monsters.Get(Rooftop.Ups).Immovable.ShouldBeTrue();
        var maxHp = rig.Get(bank).Vitals!.MaxHp;

        // Left alone, the recharge fills the charge to a tenth of its HP every 2.5 seconds.
        Cast(rig, bank, "skill.trickle_charge", null);
        rig.TickUntil(() => Has(rig, bank, "status.ups_charge"), 40, "the first top-up");
        Status(rig, bank, "status.ups_charge")!.AbsorbLeft.ShouldBe(maxHp / 10);
        rig.Send(new AttackTarget(near, bank));
        rig.TickUntil(() => rig.Of<DamageAbsorbed>().Any(a => a.Target == bank), 60, "a soaked hit");
        rig.Send(new StopAttack(near));
        rig.Hp(bank).ShouldBe(maxHp);
        Has(rig, bank, "status.ups_recharging").ShouldBeTrue("a hit the pool soaks does not break the recharge");
        rig.TickUntil(() => Status(rig, bank, "status.ups_charge")!.AbsorbLeft == maxHp / 10, 40, "topped up again");

        // A party's blow empties the pool and goes on into its HP, which breaks the recharge: no more top-ups until it is cast again.
        rig.Get(near).Stats!.Modifiers.Add("test:party", DerivedStats.Atk, ModifierOp.Flat, 2000);
        rig.Get(near).Stats!.Modifiers.Add("test:party", DerivedStats.Hit, ModifierOp.Flat, 1000);
        rig.Send(new AttackTarget(near, bank));
        rig.TickUntil(() => rig.Hp(bank) < maxHp, 60, "a hit on its HP");
        rig.Send(new StopAttack(near));
        rig.Ticks(1);
        rig.Of<StatusRemoved>().ShouldContain(r => r.Target == bank && r.StatusId == "status.ups_charge" && r.Reason == StatusEndReasons.Depleted);
        rig.Of<StatusRemoved>().ShouldContain(r => r.Target == bank && r.StatusId == "status.ups_recharging" && r.Reason == StatusEndReasons.Broken);
        rig.Ticks(30);
        Has(rig, bank, "status.ups_charge").ShouldBeFalse("nothing recharges it now");

        // Its failsafe: the blow that would take its last HP leaves it on 1 and blasts everyone within two cells; the next blow finishes it.
        Cast(rig, bank, "skill.failsafe_arm", null);
        Has(rig, bank, "status.ups_failsafe").ShouldBeTrue();
        rig.Get(bank).Vitals!.Hp = 1;
        var from = rig.Events.Count;
        rig.Send(new AttackTarget(near, bank));
        rig.TickUntil(() => rig.Of<DeathPrevented>().Any(d => d.Entity == bank), 60, "the last cell");
        rig.Ticks(3);
        rig.Has(bank).ShouldBeTrue();
        var blast = StatusTicks(rig, near, from);
        blast.ShouldNotBeEmpty("the one beside it is caught in the blast");
        blast.Sum(d => d.Amount).ShouldBe(80, "60 + 20 x level 1");
        StatusTicks(rig, away, from).ShouldBeEmpty("three cells off: out of it");
        rig.TickUntil(() => rig.Of<MonsterKilled>().Any(k => k.Monster == bank), 60, "the next blow finishes it");
    }

    [Fact]
    public void The_mainframe_pulls_whoever_it_fights_adds_technical_debt_and_cheats_death_once()
    {
        var def = Db.Monsters.Get(Rooftop.Mainframe);
        def.Ai.TauntResist.ShouldBe(0.5, "a taunt holds it one time in two: the one it fights is not always the tank");
        var rig = Rig();
        var tank = Player(rig, 4, 4);
        var mainframe = Monster(rig, Rooftop.Mainframe, 8, 4);   // four cells: inside Lock-In's five
        var taken = Stat(rig, tank, DerivedStats.DamageTaken);

        Afflict(rig, mainframe, "skill.legacy_lock_in", tank, "status.technical_debt");
        var pulled = rig.Of<Pulled>().First();
        (pulled.Target, pulled.To).ShouldBe((tank, new GridCell(7, 4)), "dragged to its side");
        for (var attempt = 0; attempt < 40 && Status(rig, tank, "status.technical_debt")!.Stacks < 3; attempt++) Cast(rig, mainframe, "skill.legacy_lock_in", tank);
        Stat(rig, tank, DerivedStats.DamageTaken).ShouldBe(taken + 3 * 8, 1e-6, "+8% damage taken a stack");
        Db.Statuses.Get("status.technical_debt").MaxStacks.ShouldBe(5);

        // Its backup: the blow that would finish it leaves 1 HP and restores a tenth of its HP; the second such blow kills it.
        Cast(rig, mainframe, "skill.restore_from_backup", null);
        Has(rig, mainframe, "status.backup_tape").ShouldBeTrue();
        var maxHp = rig.Get(mainframe).Vitals!.MaxHp;
        rig.Get(mainframe).Vitals!.Hp = 1;
        rig.Send(new AttackTarget(tank, mainframe));
        rig.TickUntil(() => rig.Of<DeathPrevented>().Any(d => d.Entity == mainframe), 60, "the death it cheats");
        rig.Send(new StopAttack(tank));
        rig.Ticks(3);
        rig.Hp(mainframe).ShouldBe(1 + maxHp / 10, "1 HP, then a tenth of its HP back");
        rig.Get(mainframe).Vitals!.Hp = 1;
        rig.Send(new AttackTarget(tank, mainframe));
        rig.TickUntil(() => rig.Of<MonsterKilled>().Any(k => k.Monster == mainframe), 60, "once only");
        rig.Of<DeathPrevented>().Count(d => d.Entity == mainframe).ShouldBe(1);
    }

    // ---- the server playing for the player ----

    [Fact]
    public void The_autopilot_s_route_from_the_plaza_is_the_lift_and_the_fire_stairs()
    {
        var travel = Travel.Value;
        var start = new GridCell(Db.Balance.NewCharacter.StartX, Db.Balance.NewCharacter.StartY);
        foreach (var spawn in Grid.Spawns)
        {
            var target = travel.AddTarget(Rooftop.Map, Walkable(Grid, spawn.Area));
            var route = travel.Plan(Rooftop.Plaza, start, target);
            (route.Cost.Reachable, route.Cost.Warps, route.ToWarp).ShouldBe((true, 2, true), spawn.MonsterId);
            travel.Plan(Rooftop.Office, new GridCell(24, 31), target).Cost.Warps.ShouldBe(1, "and from the office floor: its fire stairs");
        }
        // The walk across the office floor to the fire door, by the server's own path limits, steps on no other warp.
        var office = Db.GetGrid(Rooftop.Office);
        var path = new List<GridCell>();
        new Pathfinder().FindPath(office, new GridCell(24, 31), Rooftop.OfficeDoor, new PathLimits(Db.Balance.Movement.MaxPathLength, Db.Balance.Movement.MaxNodesExpanded), path)
            .ShouldBe(PathStatus.Found);
        path.Take(path.Count - 1).ShouldNotContain(c => office.Warps.Any(w => w.Cell.Equals(c)));
    }

    [Fact]
    public void A_level_25_character_auto_battles_among_the_aircon_units_and_leaves_the_elites_to_parties_of_their_level()
    {
        var rig = new AutopilotRig(Db);
        var anchor = new GridCell(6, 6);   // the lanes between the condensers: drip trays (24) and compressors (27)
        var player = rig.Join(anchor, Rooftop.Map);
        rig.Progress(player).BaseLevel = 25;
        rig.Battle(player);
        rig.TickUntil(() => rig.Of<MonsterKilled>().Count(k => k.Credited.Contains(player)) >= 3, 2500, "three kills");
        rig.Of<MonsterKilled>().Where(k => k.Credited.Contains(player)).Select(k => k.MonsterId).ShouldAllBe(m => m == Rooftop.Drip || m == Rooftop.Compressor || m == Rooftop.Crow);
        rig.Get(player).MapId.ShouldBe(Rooftop.Map);
        rig.Status(player).Mode.ShouldBe(AutopilotModes.Running);
        rig.Log.Lines.ShouldNotContain(l => l.StartsWith("ERROR", StringComparison.Ordinal));

        // The elites are no bosses: auto-battle takes them by level, like anything else (an L33 bank from L28, the L35 mainframe from L30).
        foreach (var id in new[] { Rooftop.Ups, Rooftop.Mainframe })
        {
            var elite = Db.Monsters.Get(id);
            AutopilotRules.Fights(Db.Balance.AutoBattle, AutoBattleFilters.Nearby, 25, elite.Level, elite.Boss, false).ShouldBeFalse(id);
            AutopilotRules.Fights(Db.Balance.AutoBattle, AutoBattleFilters.Nearby, elite.Level, elite.Level, elite.Boss, false).ShouldBeTrue(id);
        }
    }
}
