using System.Diagnostics;
using Game.Content.Validation;
using Game.Server.Persistence;
using Game.Server.World;
using Game.Server.World.Saving;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Guards;
using Game.Tests.Saving;
using Game.Tests.World;
using Xunit.Abstractions;

namespace Game.Tests.Instances;

/// <summary>
/// T-1020 around the instances: what the load checks refuse of a private map and of a <c>clear_dungeon</c> objective, the lockout's days through the save
/// document and the loader, where the loader puts a character saved on a map that has since become private, and what making an instance of a real dungeon costs.
/// </summary>
[Collection(TimingCollection.Name)]
public sealed class InstanceContentRuleTests(ITestOutputHelper output)
{
    private const string AfterHours = "maps/after_hours_floor.yaml";

    public static TheoryData<string, string, string, string, string, string> BadContent => new()
    {
        { "an unknown instance mode", AfterHours, "instance: party", "instance: guild", ValidationCodes.VocabUnknown, "instance" },
        { "an unknown lockout", AfterHours, "lockout: daily", "lockout: weekly", ValidationCodes.VocabUnknown, "lockout" },
        { "no room for anybody", AfterHours, "max_players: 5", "max_players: 0", ValidationCodes.MapRuleInvalid, "max_players" },
        { "a lifetime too short to walk in", AfterHours, "lifetime_seconds: 1800", "lifetime_seconds: 30", ValidationCodes.MapRuleInvalid, "lifetime_seconds" },
        { "a negative grace", AfterHours, "empty_grace_seconds: 120", "empty_grace_seconds: -1", ValidationCodes.MapRuleInvalid, "empty_grace_seconds" },
        { "a negative cleared grace", AfterHours, "cleared_grace_seconds: 60", "cleared_grace_seconds: -5", ValidationCodes.MapRuleInvalid, "cleared_grace_seconds" },
        { "a clear rule about a monster the map does not place", AfterHours, "clear_monster_ids: [monster.per_my_last_email]", "clear_monster_ids: [monster.tax_season_dragon]", ValidationCodes.MapRuleInvalid, "clear_monster_ids[0]" },
        { "a clear rule about an unknown monster", AfterHours, "clear_monster_ids: [monster.per_my_last_email]", "clear_monster_ids: [monster.nobody]", ValidationCodes.RefMissing, "clear_monster_ids[0]" },
        { "an exit on an unknown map", AfterHours, "map_id: map.office_floor", "map_id: map.nowhere", ValidationCodes.RefMissing, "exit.map_id" },
        { "an exit into another private map", AfterHours, "map_id: map.office_floor", "map_id: map.dagsa_underpass", ValidationCodes.MapRuleInvalid, "exit.map_id" },
        { "an exit in a wall", AfterHours, "  x: 30\n  y: 5", "  x: 0\n  y: 0", ValidationCodes.GridCellBlocked, "exit" },
        { "no exit", AfterHours, "exit:\n  map_id: map.office_floor\n  x: 30\n  y: 5\n", "", ValidationCodes.MapRuleInvalid, "exit" },
        { "no respawn cell inside", AfterHours, "respawn:\n  x: 3\n  y: 2\n", "", ValidationCodes.MapRuleInvalid, "respawn" },
        { "an exit on a shared map", "maps/thistle_hollow.yaml", "respawn:", "exit:\n  map_id: map.starter_meadow\n  x: 12\n  y: 12\nrespawn:", ValidationCodes.MapRuleInvalid, "exit" },
        { "a clear rule on a shared map", "maps/skywalk.yaml", "respawn:", "clear_monster_ids: [monster.rush_pigeon]\nrespawn:", ValidationCodes.MapRuleInvalid, "clear_monster_ids" },
        { "an objective about a map that is never cleared", "quests/dtr_dungeon_run.yaml", "{ type: clear_dungeon, count: 1 }", "{ type: clear_dungeon, map_id: map.skywalk, count: 1 }", ValidationCodes.QuestUnreachable, "steps[0].objectives[0].map_id" },
        { "an objective about an unknown map", "quests/dtr_dungeon_run.yaml", "{ type: clear_dungeon, count: 1 }", "{ type: clear_dungeon, map_id: map.nowhere, count: 1 }", ValidationCodes.RefMissing, "steps[0].objectives[0].map_id" },
        { "an objective that counts nothing", "quests/dtr_dungeon_run.yaml", "{ type: clear_dungeon, count: 1 }", "{ type: clear_dungeon, count: 0 }", ValidationCodes.QuestInvalid, "steps[0].objectives[0].count" },
    };

    [Theory]
    [MemberData(nameof(BadContent))]
    public void What_a_private_map_or_its_objective_gets_wrong_is_an_error_at_load_with_its_file_and_path(string what, string file, string from, string to, string code, string path)
    {
        using var temp = new GuardTempContent();
        temp.Edit(file, from, to);
        var issue = temp.Validate().Issues.Where(i => i.Severity == ValidationSeverity.Error && i.Code == code && i.Path == path).ToList();
        issue.Count.ShouldBe(1, what);
        issue[0].File.ShouldBe(file, what);
    }

    [Fact]
    public void A_dungeon_that_names_an_objective_of_its_own_is_fine_and_the_sample_content_has_no_issue()
    {
        using var temp = new GuardTempContent();
        temp.Edit("quests/dtr_dungeon_run.yaml", "{ type: clear_dungeon, count: 1 }", "{ type: clear_dungeon, map_id: map.dagsa_underpass, count: 2 }");
        temp.Validate().Issues.Where(i => i.Severity == ValidationSeverity.Error).ShouldBeEmpty();
    }

    [Fact]
    public void The_days_of_a_characters_clears_go_through_the_save_document_and_an_old_document_has_none()
    {
        long made = 500;
        var saved = SavedContent.Full(() => ++made, new DateTime(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc)) with
        {
            DungeonClears = new Dictionary<string, long> { ["map.after_hours_floor"] = 20_800, ["map.long_gone"] = 20_799 },
        };
        var json = PostgresCharacterStore.WriteQuests(saved);
        json.ShouldContain("\"dungeons\":{\"map.after_hours_floor\":20800,\"map.long_gone\":20799}", Case.Sensitive, "map ids are written as they are, not renamed by the naming policy");
        PostgresCharacterStore.ReadQuests(json).Dungeons.ShouldBe(saved.DungeonClears);

        PostgresCharacterStore.WriteQuests(saved with { DungeonClears = new Dictionary<string, long>() }).ShouldContain("\"dungeons\":null", Case.Sensitive, "nothing is written for none");
        const string old = """{"active":[],"done":["quest.first_hunt"],"unlocked":[],"paid":[],"owed":[],"day":20800,"maps":["map.office_floor"]}""";   // as T-1019 wrote it
        PostgresCharacterStore.ReadQuests(old).Dungeons.ShouldBeNull();

        long item = 9_000;
        var loader = new CharacterLoader(TestGrids.SampleContent, () => ++item);
        loader.Load(saved, saved.TakenAt).Progression.DungeonClears.ShouldBe(saved.DungeonClears, "as they were; a map the content has lost locks nothing out");
        loader.Load(saved with { DungeonClears = new Dictionary<string, long>() }, saved.TakenAt).Progression.DungeonClears.ShouldBeEmpty("an old save: no lockout");
    }

    [Fact]
    public void A_character_saved_on_a_map_that_is_private_now_is_loaded_at_that_maps_exit()
    {
        long made = 500, item = 9_000;
        var saved = SavedContent.Full(() => ++made, new DateTime(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc)) with { MapId = "map.after_hours_floor", Cell = new GridCell(10, 4) };

        var loaded = new CharacterLoader(TestGrids.SampleContent, () => ++item).Load(saved, saved.TakenAt);

        (loaded.MapId, loaded.Cell).ShouldBe(("map.office_floor", new GridCell(30, 5)));
        loaded.Notes.ShouldContain(n => n.Contains("private instances"));
    }

    /// <summary>
    /// What making an instance costs: the pipeline's systems built once more, the grid shared, and the first ticks that fill its spawns. Logged; the bound is
    /// loose on purpose (a slow machine under a full test run), it only catches a cost of another order.
    /// </summary>
    [Theory]
    [InlineData("map.after_hours_floor", "map.office_floor", 30, 5, 3, 2)]
    [InlineData("map.dagsa_underpass", "map.skywalk", 58, 13, 28, 2)]
    public void Making_an_instance_of_a_real_dungeon_is_cheap(string map, string from, int x, int y, int toX, int toY)
    {
        var rig = new InstanceRig(TestGrids.SampleContent);
        var players = Enumerable.Range(0, 21).Select(_ => rig.Join(new GridCell(x, y), from)).ToList();
        var costs = new List<double>();
        foreach (var player in players)
        {
            var start = Stopwatch.GetTimestamp();
            rig.World.Warp(player, map, new GridCell(toX, toY)).ShouldBeTrue();
            rig.World.GetInstance(from).Tick();                      // the warp is applied: the instance is made here
            var instance = rig.InstanceOf(player);
            instance.Tick();                                         // the arrival, and the spawner's first fill
            instance.Tick();
            costs.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            instance.Private.ShouldNotBeNull();
            instance.Entities.Count(e => e.Kind == EntityKind.Monster).ShouldBeGreaterThanOrEqualTo(15);
        }
        costs.RemoveAt(0);   // the first one pays for the JIT
        costs.Sort();
        output.WriteLine($"{map}: making an instance and its first two ticks: median {costs[costs.Count / 2]:0.00} ms, max {costs[^1]:0.00} ms over {costs.Count}; {rig.World.PrivateInstances} open");
        rig.World.PrivateInstances.ShouldBe(21);
        costs[costs.Count / 2].ShouldBeLessThan(50, "an instance is a few systems and a spawn fill, not a content load");
    }
}
