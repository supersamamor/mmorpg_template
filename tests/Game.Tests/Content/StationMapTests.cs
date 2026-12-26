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
/// The places of Sinag Central Station and Train Depot (T-1069) that the tests walk to. The cells are the ones the map's plan marks
/// (<c>tools/mapgen/station.py</c>, which writes <c>themes/default/maps/central_station.authoring.tscn</c>), and the skywalk's new door (<c>tools/mapgen/skywalk.py</c>).
/// </summary>
internal static class Station
{
    public const string Map = "map.central_station";

    /// <summary>The skywalk's door at its far (east) end, and where the walk back from the station lets a character out, two cells west of it.</summary>
    public static readonly GridCell SkywalkDoor = new(63, 11), SkywalkArrival = new(61, 11);

    /// <summary>The station's door to the skywalk in its west wall (the warp), and where a character comes in, two cells east of it on the landing.</summary>
    public static readonly GridCell Door = new(0, 25), Arrival = new(2, 25);

    /// <summary>Where the map sends a character back to: the middle of the landing.</summary>
    public static readonly GridCell Respawn = new(3, 24);

    public static readonly GridRect Landing = new(1, 22, 6, 6);

    public const string Pass = "monster.demagnetized_pass", Machine = "monster.ticket_machine", Door_ = "monster.closing_door", Backpack = "monster.overstuffed_backpack",
        Rat = "monster.platform_rat", Cart = "monster.maintenance_cart", Spark = "monster.third_rail_spark", Signal = "monster.signal_light",
        Switch = "monster.track_switch", Coach = "monster.derailed_coach", LastTrip = "monster.last_trip";

    public static readonly string[] Monsters = [Pass, Machine, Door_, Backpack, Rat, Cart, Spark, Signal, Switch, Coach, LastTrip];
}

/// <summary>
/// T-1069: Sinag Central Station (<c>map.central_station</c>) as the real content has it. First the map: it loads, its door joins the skywalk's far end both
/// ways, its landing is safe, every spawn area is walked to and lies outside it, its look is two meshes in the default theme and the office diorama with five
/// hero props in the office theme. Then its eleven monsters on the real combat pipeline, each with the mechanic it was given: the pass's blink and its SP drain,
/// the machine's chained coin spray, the door's line knock-back and its pinch that the next hit breaks, the backpack's pull and claim, the rats' bleed, the cart's
/// charge and winch, the spark's chain and burn, the signal light's two states, the switch's swap and live rails, the coach's recharging buffer and the death it
/// cheats, the last trip's charge and the debt on the one it fights. Then auto-battle on the platforms.
/// </summary>
public class StationMapTests
{
    private static ContentDatabase Db => TestGrids.SampleContent;

    private static MapGrid Grid => Db.GetGrid(Station.Map);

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
    public void The_station_loads_with_its_name_its_size_its_music_and_a_respawn_cell_on_the_safe_landing()
    {
        var map = Db.Maps.Get(Station.Map);
        map.Name.ShouldBe("Sinag Central Station");
        map.Name.Length.ShouldBeLessThanOrEqualTo(24);
        (Grid.Width, Grid.Height).ShouldBe((48, 30));
        (Grid.Width * Grid.Height).ShouldBeLessThanOrEqualTo(Db.Balance.Movement.MaxNodesExpanded, "no path search on the map is cut off (balance.yaml movement)");
        new GridCell(map.Respawn!.X, map.Respawn.Y).ShouldBe(Station.Respawn);
        InZone(Grid, Station.Respawn, ZoneKinds.Safe).ShouldBeTrue();
        Grid.Npcs.ShouldBeEmpty();
        map.Instance.ShouldBe(MapInstanceModes.Shared);
        map.Channels.ShouldBeNull("a hunting map: its crowd is bounded by its spawns");
        // An existing track by map kind (T-1049): a hunting ground's. The ambience is the plaza's outdoor one, as on the skywalk and the rooftop.
        map.MusicAssetKey.ShouldBe("music.map.field");
        map.AmbienceAssetKey.ShouldBe(Db.Maps.Get(Skywalk.Plaza).AmbienceAssetKey);
    }

    [Fact]
    public void Its_door_joins_the_skywalk_s_far_end_both_ways_on_walkable_cells_that_are_no_warp()
    {
        var skywalk = Db.GetGrid(Skywalk.Map);
        (GridWarp Warp, MapGrid From, MapGrid To)[] pairs =
        [
            (new GridWarp { Cell = Station.SkywalkDoor, TargetMapId = Station.Map, TargetCell = Station.Arrival }, skywalk, Grid),
            (new GridWarp { Cell = Station.Door, TargetMapId = Skywalk.Map, TargetCell = Station.SkywalkArrival }, Grid, skywalk),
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
        // The skywalk's door is the far end of the walk: the east wall, farther from its west stairs than any other of its warps.
        static long Squared(GridCell a, GridCell b) => (long)(a.X - b.X) * (a.X - b.X) + (long)(a.Y - b.Y) * (a.Y - b.Y);
        skywalk.Warps.MaxBy(w => Squared(w.Cell, Skywalk.WestArrival))!.TargetMapId.ShouldBe(Station.Map);
        Station.SkywalkDoor.X.ShouldBe(skywalk.Width - 1);
        // And the station's door is one step off the landing, in its west wall: beside it and west of it nothing can be walked.
        foreach (var (dx, dy) in new[] { (0, -1), (0, 1) })
            Grid.IsWalkable(Station.Door.X + dx, Station.Door.Y + dy).ShouldBeFalse($"beside the door: {dx}, {dy}");
        InZone(Grid, Station.Door, ZoneKinds.Safe).ShouldBeFalse();
    }

    [Fact]
    public void The_landing_is_the_one_safe_zone_and_there_is_no_pvp_zone()
    {
        Grid.Zones.Select(z => (z.Kind, z.Area)).ToList().ShouldBe([(ZoneKinds.Safe, Station.Landing)]);
        foreach (var cell in new[] { Station.Arrival, Station.Respawn }) InZone(Grid, cell, ZoneKinds.Safe).ShouldBeTrue(cell.ToString());
        Walkable(Grid, Station.Landing).Count().ShouldBe(36, "a landing of 6 x 6 cells of concourse");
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
                Travel.Value.Connected(Station.Map, Station.Respawn, cell).ShouldBeTrue($"{monster.Id} at {cell}");
                InZone(Grid, cell, ZoneKinds.Safe).ShouldBeFalse($"{monster.Id} at {cell}");
                if (monster.Ai.Aggressive) GridDistance.Chebyshev(cell, Station.Arrival).ShouldBeGreaterThan(monster.Ai.AggroRange, $"{monster.Id} at {cell}");
            }
            total += spawn.Count;
        }
        Grid.Spawns.Select(s => s.MonsterId).Distinct().ShouldBe(Station.Monsters, ignoreOrder: true);
        total.ShouldBe(42);
        // The rats come in packs of three or four: one model, several at a time.
        Grid.Spawns.Where(s => s.MonsterId == Station.Rat).Select(s => s.Count).ShouldAllBe(c => c >= 3 && c <= 4);
        Grid.Spawns.Where(s => s.MonsterId is not (Station.Coach or Station.LastTrip)).ShouldAllBe(s => s.RespawnSeconds >= 15 && s.RespawnSeconds <= 20);
        // The two elites are rare: one each, ten and fifteen minutes to come back.
        Grid.Spawns.Where(s => s.MonsterId is Station.Coach or Station.LastTrip).Select(s => (s.MonsterId, s.Count, s.RespawnSeconds)).ToList()
            .ShouldBe([(Station.Coach, 1, 600.0), (Station.LastTrip, 1, 900.0)], ignoreOrder: true);
        // The concourse's monsters stand west of the gates (x below 13), the platforms' between the gates and the depot fence (x 14 to 30), the depot's east of it.
        foreach (var spawn in Grid.Spawns)
        {
            var side = spawn.Area.X + spawn.Area.W <= 13 ? 0 : spawn.Area.X + spawn.Area.W <= 31 ? 1 : 2;
            var expected = spawn.MonsterId switch
            {
                Station.Pass or Station.Machine => 0,
                Station.Door_ or Station.Backpack or Station.Rat or Station.LastTrip => 1,
                _ => 2,
            };
            side.ShouldBe(expected, spawn.MonsterId);
        }
    }

    /// <summary>The ways where the station's mechanics decide a fight: the ticket gates' gaps, the tracks a character crosses only at a crossing, the depot fence's gaps.</summary>
    [Fact]
    public void The_gates_the_tracks_and_the_depot_fence_are_crossed_only_at_their_gaps()
    {
        Enumerable.Range(0, Grid.Height).Where(y => Grid.IsWalkable(13, y)).ShouldBe([11, 12, 17, 23, 24, 25], "the ticket gates' three gaps");
        Enumerable.Range(0, Grid.Height).Where(y => Grid.IsWalkable(31, y)).ShouldBe([5, 11, 12, 17, 24, 25], "the depot fence's gaps");
        // The tracks are low: they block walking, not the line of sight (a coin spray and a spark's chain cross them).
        foreach (var y in new[] { 1, 2, 8, 9, 14, 15 })
            for (var x = 14; x <= 30; x++)
            {
                Grid.IsWalkable(x, y).ShouldBeFalse($"the track at ({x}, {y})");
                Grid.BlocksLos(x, y).ShouldBeFalse($"the track at ({x}, {y})");
            }
        // In the depot the two inner lines are crossed at the crossing (x 40 and 41).
        foreach (var y in new[] { 8, 9, 14, 15 })
        {
            Enumerable.Range(32, 15).Where(x => Grid.IsWalkable(x, y)).ShouldBe([40, 41], $"the crossing in row {y}");
        }
    }

    [Fact]
    public void The_look_is_two_meshes_in_the_default_theme_and_the_office_diorama_places_five_hero_props_that_resolve()
    {
        var maps = Path.Combine(RepoRoot(), "themes", "default", "maps");
        var look = File.ReadAllText(Path.Combine(maps, "central_station.tscn"));
        Regex.Matches(look, "type=\"MeshInstance3D\"").Count.ShouldBe(2, "a backdrop plane and one mesh: two draw calls (ARCHITECTURE §9)");
        Regex.Matches(look, "type=\"StandardMaterial3D\"").Count.ShouldBe(1);
        look.ShouldNotContain("Marker3D", customMessage: "markers belong to the authoring scene (hard rule 11)");
        look.ShouldNotContain("monster.");
        look.ShouldNotContain("ext_resource");
        new FileInfo(Path.Combine(maps, "central_station.tscn")).Length.ShouldBeLessThan(60_000);

        var authoringText = File.ReadAllText(Path.Combine(maps, "central_station" + MapSceneHash.AuthoringSuffix));
        Regex.Matches(authoringText, "map_marker = \"spawn\"").Count.ShouldBe(Grid.Spawns.Count);
        Regex.Matches(authoringText, "map_marker = \"warp\"").Count.ShouldBe(1);
        var themes = Path.Combine(RepoRoot(), "themes");
        foreach (var name in new[] { "central_station", "skywalk" })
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

        // The office theme's scene: the diorama, still two meshes, and the five hero props as markers that name keys, never files.
        var office = File.ReadAllText(Path.Combine(themes, "office", "maps", "central_station.tscn"));
        Regex.Matches(office, "type=\"MeshInstance3D\"").Count.ShouldBe(2);
        office.ShouldNotContain(".glb");
        MapProps.Read(office).Select(p => p.Key).ShouldBe(["model.prop.departures_board", "model.prop.ticket_booth", "model.prop.parked_train_car",
            "model.prop.signal_gantry", "model.prop.depot_crane"]);
        MapProps.Check(themes, "office").ShouldBeEmpty();
        MapProps.Read(look).ShouldBeEmpty("the default theme keeps its placeholder look: no hero prop there");
    }

    [Fact]
    public void The_monsters_are_things_and_pests_drawn_by_variants_of_the_placeholder_rigs_and_their_texts_fit()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "themes", "default", "asset-manifest.json")));
        foreach (var id in Station.Monsters)
        {
            var monster = Db.Monsters.Get(id);
            monster.Race.ShouldBeOneOf(MonsterRaces.Formless, MonsterRaces.Beast, MonsterRaces.Insect);   // ADR-005: never a kind of person
            monster.Level.ShouldBeInRange(36, 50);
            monster.Boss.ShouldBeFalse("no field boss on this map: the elites are rare monsters, and auto-battle treats them by level");
            monster.Name.Length.ShouldBeLessThanOrEqualTo(24, monster.Name);
            monster.Name.Split(' ', '-').ShouldAllBe(word => word.Length <= 15, monster.Name);
            var entry = manifest.RootElement.GetProperty(monster.ModelAssetKey!);
            entry.TryGetProperty("variant_of", out var of).ShouldBeTrue(monster.ModelAssetKey);
            manifest.RootElement.GetProperty(of.GetString()!).TryGetProperty("file", out _).ShouldBeTrue();
            entry.TryGetProperty("file", out _).ShouldBeFalse("the default theme: a recoloured, rescaled existing rig (THEMES.md §2)");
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
        foreach (var status in new[] { "demagnetized", "pinched", "lost_property", "gnawed", "scorched", "signal_proceed", "green_signal", "signal_stop", "red_signal",
                     "buffer_charge", "buffering", "rerailed", "fare_evasion" }.Select(s => Db.Statuses.Get("status." + s)))
        {
            status.Name.Length.ShouldBeLessThanOrEqualTo(24, status.Name);
            status.Description!.Length.ShouldBeLessThanOrEqualTo(68, status.Description);
            var owner = Db.Statuses.All.First(s => s.IconAssetKey == status.IconAssetKey && s.Id != status.Id);
            owner.Debuff.ShouldBe(status.Debuff, status.Id + " shares " + owner.Id + "'s picture");
        }
        Db.Monsters.All.Select(m => m.Name).ShouldBeUnique();
        // The office theme draws every one with its own generated model (T-1068's Meshy rows, wired here).
        using var office = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "themes", "office", "asset-manifest.json")));
        foreach (var id in Station.Monsters)
            office.RootElement.GetProperty(Db.Monsters.Get(id).ModelAssetKey!).TryGetProperty("file", out _).ShouldBeTrue(id);
    }

    // ---- on the server: the walk in and back ----

    [Fact]
    public void A_character_walks_the_skywalk_to_its_far_end_is_safe_on_the_station_s_landing_and_walks_back()
    {
        var rig = new QuestRig();
        var player = rig.Join();
        rig.TakeWarp(player, Skywalk.PlazaStairs, Skywalk.Map);
        rig.World.Warp(player, Skywalk.Map, Station.SkywalkArrival);   // the length of the skywalk is SkywalkMapTests' walk: this one starts at its far end
        rig.Ticks(2);
        rig.TakeWarp(player, Station.SkywalkDoor, Station.Map);
        rig.Get(player).Cell.ShouldBe(Station.Arrival);
        var monsters = rig.World.GetInstance(Station.Map).Entities.Where(e => e.Kind == EntityKind.Monster).ToList();
        monsters.Count.ShouldBe(42);
        monsters.Select(e => e.DefinitionId).Distinct().ShouldBe(Station.Monsters, ignoreOrder: true);
        monsters.ShouldAllBe(e => Grid.IsWalkable(e.Cell.X, e.Cell.Y) && !InZone(Grid, e.Cell, ZoneKinds.Safe));
        var from = rig.Events.Count;
        rig.Ticks(30);
        rig.Events.Skip(from).Select(e => e.Event).OfType<DamageDealt>().ShouldNotContain(d => d.Target == player, "nothing reaches a character on the landing");

        rig.TakeWarp(player, Station.Door, Skywalk.Map);
        rig.Get(player).Cell.ShouldBe(Station.SkywalkArrival);
        rig.Log.Lines.ShouldNotContain(l => l.StartsWith("ERROR", StringComparison.Ordinal));
    }

    // ---- on the server: each monster's mechanic ----

    private const string Trainee = "job.wanderer";
    private const int MaxHp = 5000, MaxSp = 300;

    private static readonly Lazy<EffectLibrary> Library = new(() => new EffectLibrary(Db.Skills.All, Db.Items.All, Db.Statuses.All, Db.Dialogue.All, Db.Quests.All));

    private static CombatRig Rig(bool ai = false, ulong seed = 1) =>
        new(TestCombat.Open(40, 14), Station.Monsters.Select(Db.Monsters.Get), TestCombat.Balance(), ai: ai, seed: seed, effects: Library.Value, triggers: true, content: Db, auras: true, zones: true);

    private static EntityId Player(CombatRig rig, int x, int y)
    {
        var id = rig.AddPlayer(new GridCell(x, y), TestCombat.PlayerSheet(aspd: null, speed: null, maxHp: MaxHp, hpRegen: 0, spRegen: 0, maxSp: MaxSp));
        var state = rig.Progressions.GetOrCreate(id, () => new ProgressionRules(rig.Content.Balance, rig.Content.Progression).NewCharacter(rig.Content.Balance.NewCharacter.StartJobId));
        state.JobId = Trainee;
        return id;
    }

    private static EntityId Monster(CombatRig rig, string monster, int x, int y)
    {
        var id = rig.AddMonster(Db.Monsters.Get(monster), new GridCell(x, y));
        rig.Ticks();
        return id;
    }

    private static void Cast(CombatRig rig, EntityId monster, string skill, EntityId? target, int ticks = 3)
    {
        var level = Db.Monsters.Get(rig.Get(monster).DefinitionId!).Ai.Skills.Single(s => s.SkillId == skill).Level;
        rig.Instance.Events.Publish(new SkillRequested(monster, skill, level, target, null, rig.Now));
        rig.Ticks(ticks);
        rig.Of<SkillRefused>().ShouldBeEmpty();
    }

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
    public void The_pass_taps_through_behind_its_target_and_its_low_balance_drains_the_sp_pool()
    {
        var rig = Rig();
        var victim = Player(rig, 6, 4);
        var pass = Monster(rig, Station.Pass, 9, 4);
        Cast(rig, pass, "skill.tap_through", victim);
        rig.Get(pass).Cell.ShouldBe(new GridCell(5, 4), "the cell behind the target, seen from where it was");
        Afflict(rig, pass, "skill.insufficient_balance", victim, "status.demagnetized");
        Db.Statuses.Get("status.demagnetized").OnApply.OfType<ModifyStatEffect>().Select(e => (e.Modifier.Stat, e.Modifier.Op, e.Modifier.Value)).ShouldBe(
            [(DerivedStats.MaxSp, ModifierOp.Percent, "-33"), (DerivedStats.SpRegen, ModifierOp.Percent, "-50")], "a third of the pool and half its regeneration");
        Db.Statuses.Get("status.demagnetized").Tags.ShouldContain("drain");
    }

    [Fact]
    public void The_ticket_machine_cannot_be_moved_and_its_coin_spray_chains_to_two_more_players_close_together()
    {
        Db.Monsters.Get(Station.Machine).Immovable.ShouldBeTrue();
        Db.Monsters.Get(Station.Machine).AttackRange.ShouldBe(4);
        var rig = Rig();
        var first = Player(rig, 6, 4);
        var second = Player(rig, 6, 6);
        var third = Player(rig, 4, 7);
        var apart = Player(rig, 6, 12);
        var machine = Monster(rig, Station.Machine, 10, 4);
        for (var attempt = 0; attempt < 20 && rig.Of<DamageDealt>().Where(d => d.Source == machine && d.Amount > 0).Select(d => d.Target).Distinct().Count() < 3; attempt++)
            Cast(rig, machine, "skill.coin_spray", first, 72);
        var hit = rig.Of<DamageDealt>().Where(d => d.Source == machine).Select(d => d.Target).Distinct().ToList();
        hit.ShouldBe([first, second, third], ignoreOrder: true);
        hit.ShouldNotContain(apart);
    }

    [Fact]
    public void The_closing_door_slams_a_line_back_two_cells_and_its_pinch_holds_until_a_hit_lands()
    {
        var rig = Rig();
        var victim = Player(rig, 6, 4);
        var door = Monster(rig, Station.Door_, 7, 4);
        for (var attempt = 0; attempt < 20 && !rig.Of<KnockedBack>().Any(k => k.Target == victim); attempt++) Cast(rig, door, "skill.door_slam", victim);
        var thrown = rig.Of<KnockedBack>().First(k => k.Target == victim);
        (thrown.Source, thrown.From, thrown.To).ShouldBe((door, new GridCell(6, 4), new GridCell(4, 4)));

        var pinched = Player(rig, 8, 5);
        rig.Instance.Events.Publish(new SkillRequested(door, "skill.pinch", 1, pinched, null, rig.Now));
        rig.TickUntil(() => Has(rig, pinched, "status.pinched"), 60, "the pinch");
        (rig.Get(pinched).CannotMove, rig.Get(pinched).CannotAttack).ShouldBe((true, true));
        Db.Statuses.Get("status.pinched").BreaksOnDamage.ShouldBeTrue();
        var hp = rig.Hp(pinched);
        for (var i = 0; i < 40 && rig.Hp(pinched) == hp; i++)
        {
            rig.Request(door, pinched);
            rig.Ticks(12);
        }
        rig.Of<StatusRemoved>().ShouldContain(r => r.Target == pinched && r.StatusId == "status.pinched" && r.Reason == StatusEndReasons.Broken);
    }

    [Fact]
    public void The_backpack_draws_in_who_is_near_and_claims_them_with_threat()
    {
        var rig = Rig();
        var near = Player(rig, 5, 4);
        var far = Player(rig, 2, 10);
        var pack = Monster(rig, Station.Backpack, 8, 4);
        var threat = Stat(rig, near, "threat");
        Cast(rig, pack, "skill.lost_property", null);
        rig.Of<Pulled>().ShouldContain(p => p.Target == near && p.To.Equals(new GridCell(7, 4)));
        Has(rig, near, "status.lost_property").ShouldBeTrue();
        Has(rig, far, "status.lost_property").ShouldBeFalse("six cells off: out of its four");
        Stat(rig, near, "threat").ShouldBe(threat + 150, 1e-6);
        Db.Monsters.Get(Station.Backpack).Ai.Aggressive.ShouldBeFalse("a tank that waits");
    }

    [Fact]
    public void The_rats_gnaw_a_bleed_that_ticks_and_the_spark_chains_and_scorches_a_burn()
    {
        var rig = Rig();
        var victim = Player(rig, 6, 4);
        var rat = Monster(rig, Station.Rat, 7, 4);
        Afflict(rig, rat, "skill.gnaw", victim, "status.gnawed");
        Db.Statuses.Get("status.gnawed").Tags.ShouldContain("bleed");
        var from = rig.Events.Count;
        rig.Ticks(25);
        StatusTicks(rig, victim, from).ShouldNotBeEmpty("the bleed ticks");

        var first = Player(rig, 20, 4);
        var second = Player(rig, 20, 6);
        var spark = Monster(rig, Station.Spark, 24, 4);
        for (var attempt = 0; attempt < 20 && rig.Of<DamageDealt>().Where(d => d.Source == spark && d.Amount > 0).Select(d => d.Target).Distinct().Count() < 2; attempt++)
            Cast(rig, spark, "skill.arc_jump", first, 72);
        rig.Of<DamageDealt>().Where(d => d.Source == spark && d.Amount > 0).Select(d => d.Target).Distinct().ShouldBe([first, second], ignoreOrder: true);
        Afflict(rig, spark, "skill.scorch", first, "status.scorched");
        Db.Statuses.Get("status.scorched").Tags.ShouldContain("burn");
    }

    [Fact]
    public void The_cart_charges_through_to_the_far_side_and_its_winch_pulls_its_target_in()
    {
        var rig = Rig();
        var victim = Player(rig, 6, 4);
        var cart = Monster(rig, Station.Cart, 9, 4);
        Cast(rig, cart, "skill.runaway", victim);
        rig.Get(cart).Cell.ShouldBe(new GridCell(5, 4));
        rig.Of<KnockedBack>().ShouldContain(k => k.Source == cart && k.Target == victim);

        var far = Player(rig, 20, 4);
        var winch = Monster(rig, Station.Cart, 25, 4);
        Cast(rig, winch, "skill.winch", far);
        var pulled = rig.Of<Pulled>().Single(p => p.Target == far);
        (pulled.From, pulled.To).ShouldBe((new GridCell(20, 4), new GridCell(24, 4)));
    }

    [Fact]
    public void The_signal_light_hastens_its_neighbours_on_green_and_a_hit_throws_it_to_red_which_weakens_the_players_near_it()
    {
        var rig = Rig();
        var light = Monster(rig, Station.Signal, 10, 4);
        var neighbour = Monster(rig, Station.Rat, 12, 4);
        var aspd = Stat(rig, neighbour, DerivedStats.Aspd);
        Cast(rig, light, "skill.signal_proceed", null);
        Has(rig, light, "status.signal_proceed").ShouldBeTrue();
        Has(rig, neighbour, "status.green_signal").ShouldBeTrue("green: the monsters beside it go faster");
        Stat(rig, neighbour, DerivedStats.Aspd).ShouldBe(aspd * 1.2, 1e-6);

        var near = Player(rig, 9, 4);
        var away = Player(rig, 3, 10);
        rig.Ticks();
        var dealt = Stat(rig, near, DerivedStats.DamageDealt);
        rig.Get(near).Stats!.Modifiers.Add("test:hits", DerivedStats.Hit, ModifierOp.Flat, 1000);
        rig.Send(new AttackTarget(near, light));
        rig.TickUntil(() => Has(rig, light, "status.signal_stop"), 60, "a hit throws it to red");
        rig.Send(new StopAttack(near));
        Has(rig, light, "status.signal_proceed").ShouldBeFalse();
        rig.TickUntil(() => Has(rig, near, "status.red_signal"), 20, "red: the aura reaches the one beside it");
        Stat(rig, near, DerivedStats.DamageDealt).ShouldBe(dealt - 20, 1e-6);
        Has(rig, away, "status.red_signal").ShouldBeFalse();
        // Its next Proceed turns it back to green.
        Cast(rig, light, "skill.signal_proceed", null);
        Has(rig, light, "status.signal_stop").ShouldBeFalse();
    }

    [Fact]
    public void The_track_switch_trades_places_with_its_target_and_lays_live_rails_that_burn_who_stands_on_them()
    {
        var rig = Rig();
        var victim = Player(rig, 6, 4);
        var track = Monster(rig, Station.Switch, 9, 4);
        Cast(rig, track, "skill.points_change", victim);
        rig.Get(victim).Cell.X.ShouldBeGreaterThan(6, "drawn towards where the switch stood");
        rig.Get(track).Cell.X.ShouldBeLessThan(rig.Get(victim).Cell.X, "and the switch now on the side the target came from: the two traded sides");

        var stander = Player(rig, 20, 8);
        var rails = Monster(rig, Station.Switch, 23, 8);
        Cast(rig, rails, "skill.live_rails", stander);
        rig.Of<ZonePlaced>().ShouldContain(z => z.Caster == rails && z.Center.Equals(new GridCell(20, 8)));
        var from = rig.Events.Count;
        rig.TickUntil(() => Has(rig, stander, "status.scorched"), 20, "the rails arm");
        rig.Ticks(21);
        rig.Events.Skip(from).Select(e => e.Event).OfType<DamageDealt>().Count(d => d.Target == stander && d.Source == rails).ShouldBeGreaterThanOrEqualTo(2);
    }

    [Fact]
    public void The_coach_recharges_a_buffer_while_left_alone_and_gets_back_on_the_rails_once()
    {
        var def = Db.Monsters.Get(Station.Coach);
        (def.Immovable, def.HitRadius).ShouldBe((true, 1));
        var rig = Rig();
        var tank = Player(rig, 6, 6);
        var coach = Monster(rig, Station.Coach, 8, 6);
        var maxHp = rig.Get(coach).Vitals!.MaxHp;
        Cast(rig, coach, "skill.buffer_recharge", null);
        rig.TickUntil(() => Has(rig, coach, "status.buffer_charge"), 40, "the first top-up");
        Status(rig, coach, "status.buffer_charge")!.AbsorbLeft.ShouldBe(maxHp / 10);

        Cast(rig, coach, "skill.rerail", null);
        Has(rig, coach, "status.rerailed").ShouldBeTrue();
        rig.Get(tank).Stats!.Modifiers.Add("test:party", DerivedStats.Atk, ModifierOp.Flat, 2000);
        rig.Get(tank).Stats!.Modifiers.Add("test:party", DerivedStats.Hit, ModifierOp.Flat, 1000);
        rig.Get(coach).Vitals!.Hp = 1;
        rig.Send(new AttackTarget(tank, coach));
        rig.TickUntil(() => rig.Of<DeathPrevented>().Any(d => d.Entity == coach), 60, "the death it cheats");
        rig.Send(new StopAttack(tank));
        rig.Ticks(3);
        rig.Has(coach).ShouldBeTrue();
        rig.Hp(coach).ShouldBeGreaterThan(maxHp / 10, "back on the rails with a fifth of its HP");
        rig.Get(coach).Vitals!.Hp = 1;
        rig.Send(new AttackTarget(tank, coach));
        rig.TickUntil(() => rig.Of<MonsterKilled>().Any(k => k.Monster == coach), 60, "once only");
        rig.Of<DeathPrevented>().Count(d => d.Entity == coach).ShouldBe(1);
    }

    [Fact]
    public void The_last_trip_charges_across_and_stacks_fare_evasion_on_the_one_it_fights()
    {
        Db.Monsters.Get(Station.LastTrip).Ai.TauntResist.ShouldBe(0.5);
        var rig = Rig();
        var victim = Player(rig, 6, 4);
        var trip = Monster(rig, Station.LastTrip, 10, 4);
        Cast(rig, trip, "skill.last_call", victim);
        rig.Get(trip).Cell.X.ShouldBeLessThan(6, "through to the far side");
        rig.Of<KnockedBack>().ShouldContain(k => k.Source == trip && k.Target == victim);

        var held = Player(rig, 20, 4);
        var other = Monster(rig, Station.LastTrip, 21, 4);
        var taken = Stat(rig, held, DerivedStats.DamageTaken);
        Afflict(rig, other, "skill.fare_evader", held, "status.fare_evasion");
        for (var attempt = 0; attempt < 40 && Status(rig, held, "status.fare_evasion")!.Stacks < 3; attempt++) Cast(rig, other, "skill.fare_evader", held);
        Stat(rig, held, DerivedStats.DamageTaken).ShouldBe(taken + 3 * 8, 1e-6, "+8% damage taken a stack");
        Db.Statuses.Get("status.fare_evasion").MaxStacks.ShouldBe(5);
    }

    // ---- the server playing for the player ----

    [Fact]
    public void The_autopilot_s_route_from_the_plaza_is_the_skywalk_and_its_far_door()
    {
        var travel = Travel.Value;
        var start = new GridCell(Db.Balance.NewCharacter.StartX, Db.Balance.NewCharacter.StartY);
        foreach (var spawn in Grid.Spawns)
        {
            var target = travel.AddTarget(Station.Map, Walkable(Grid, spawn.Area));
            var route = travel.Plan(Skywalk.Plaza, start, target);
            (route.Cost.Reachable, route.Cost.Warps, route.ToWarp).ShouldBe((true, 2, true), spawn.MonsterId);
            travel.Plan(Skywalk.Map, Skywalk.WestArrival, target).Cost.Warps.ShouldBe(1, "and from the skywalk: its far door");
        }
    }

    [Fact]
    public void A_level_38_character_auto_battles_on_the_concourse_and_leaves_the_elites_to_parties_of_their_level()
    {
        var rig = new AutopilotRig(Db);
        var anchor = new GridCell(6, 12);   // the concourse: passes (36) and, by the booth, ticket machines (37)
        var player = rig.Join(anchor, Station.Map);
        rig.Progress(player).BaseLevel = 38;
        rig.Battle(player);
        rig.TickUntil(() => rig.Of<MonsterKilled>().Count(k => k.Credited.Contains(player)) >= 2, 3000, "two kills");
        rig.Of<MonsterKilled>().Where(k => k.Credited.Contains(player)).Select(k => k.MonsterId).ShouldAllBe(m => m == Station.Pass || m == Station.Machine);
        rig.Get(player).MapId.ShouldBe(Station.Map);
        rig.Status(player).Mode.ShouldBe(AutopilotModes.Running);
        rig.Log.Lines.ShouldNotContain(l => l.StartsWith("ERROR", StringComparison.Ordinal));

        foreach (var id in new[] { Station.Coach, Station.LastTrip })
        {
            var elite = Db.Monsters.Get(id);
            AutopilotRules.Fights(Db.Balance.AutoBattle, AutoBattleFilters.Nearby, 38, elite.Level, elite.Boss, false).ShouldBeFalse(id);
            AutopilotRules.Fights(Db.Balance.AutoBattle, AutoBattleFilters.Nearby, elite.Level, elite.Level, elite.Boss, false).ShouldBeTrue(id);
        }
    }
}
