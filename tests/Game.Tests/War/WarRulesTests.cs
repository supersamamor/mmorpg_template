using Game.Content.Validation;
using Game.Shared.Definitions;
using Game.Shared.Vocabulary;
using Game.Shared.War;
using Game.Tests.Guards;

namespace Game.Tests.War;

/// <summary>
/// The pure rules of guild wars (T-1026, ADR-007): what a definition must hold, the crowd cap against the team size, pairing, who holds a point, the end of a
/// match, what a reward is cut to and the PvP damage scale. And what the load checks refuse of a war, its map and the <c>war</c> section.
/// </summary>
public sealed class WarRulesTests
{
    private static WarDef Good => new()
    {
        Id = "war.t", Name = "Test War", Description = "Two guilds.", ScheduleId = "schedule.t", MapId = "map.t", TeamSize = 20, MinFighters = 5, SignupSeconds = 600,
        MatchSeconds = 900, ScoreToWin = 1200, CaptureScorePerSecond = 1, RespawnSeconds = 8, RespawnProtectionSeconds = 4, ProtectionStatusId = "status.t",
        Rewards = new WarRewardsDef { Winner = [new CurrencyReward { Amount = 400 }, new ItemReward { ItemId = "item.t", Count = 3 }], Loser = [new CurrencyReward { Amount = 120 }] },
    };

    [Fact]
    public void A_complete_definition_has_no_problem() => WarRules.Problems(Good).ShouldBeEmpty();

    public static TheoryData<string, Func<WarDef, WarDef>, string> BadDefs => new()
    {
        { "no name", d => d with { Name = " " }, "name" },
        { "no description", d => d with { Description = "" }, "description" },
        { "no schedule", d => d with { ScheduleId = "" }, "schedule_id" },
        { "no map", d => d with { MapId = "" }, "map_id" },
        { "an empty team", d => d with { TeamSize = 0 }, "team_size" },
        { "more fighters needed than a team has", d => d with { MinFighters = 21 }, "min_fighters" },
        { "no fighter needed", d => d with { MinFighters = 0 }, "min_fighters" },
        { "a turnout percent over 100", d => d with { LowTurnoutRewardPercent = 101 }, "low_turnout_reward_percent" },
        { "a sign-up nobody can tap in", d => d with { SignupSeconds = 5 }, "signup_seconds" },
        { "a match too short", d => d with { MatchSeconds = 10 }, "match_seconds" },
        { "no score to reach", d => d with { ScoreToWin = 0 }, "score_to_win" },
        { "a point that scores nothing", d => d with { CaptureScorePerSecond = 0 }, "capture_score_per_second" },
        { "a respawn that takes too long", d => d with { RespawnSeconds = 301 }, "respawn_seconds" },
        { "a protection long enough to capture under", d => d with { RespawnProtectionSeconds = 31 }, "respawn_protection_seconds" },
        { "a protection with no status", d => d with { ProtectionStatusId = null }, "protection_status_id" },
        { "a status that is never held", d => d with { RespawnProtectionSeconds = 0 }, "protection_status_id" },
        { "a reward of nothing", d => d with { Rewards = d.Rewards with { Winner = [new CurrencyReward { Amount = 0 }] } }, "rewards.winner[0].amount" },
        { "a reward the bag does not pay", d => d with { Rewards = d.Rewards with { Loser = [new ExpReward { Base = 10 }] } }, "rewards.loser[0].type" },
        { "no items of an item", d => d with { Rewards = d.Rewards with { Winner = [new ItemReward { ItemId = "item.t", Count = 0 }] } }, "rewards.winner[0].count" },
    };

    [Theory]
    [MemberData(nameof(BadDefs))]
    public void What_a_definition_gets_wrong_is_reported_at_its_path(string what, Func<WarDef, WarDef> change, string path) =>
        WarRules.Problems(change(Good)).Select(p => p.Path).ShouldContain(path, what);

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(101, 0, true)]
    [InlineData(40, -1, true)]
    [InlineData(40, 101, true)]
    [InlineData(1, 0, false)]
    [InlineData(100, 100, false)]
    public void The_war_section_keeps_its_two_percents_in_range(int pvp, int rematch, bool bad) =>
        WarRules.Problems(new WarBalanceDef { PvpDamagePercent = pvp, RematchRewardPercent = rematch }).Any().ShouldBe(bad);

    // ---- the crowd cap ----

    [Fact]
    public void Twenty_a_side_fits_a_cap_of_fifty_and_thirty_a_side_does_not_and_says_why()
    {
        WarRules.CrowdProblem(20, 50).ShouldBeNull("40 fighters fit what a phone is sent");
        WarRules.CrowdProblem(25, 50).ShouldBeNull("exactly the cap");
        var problem = WarRules.CrowdProblem(30, 50);
        problem.ShouldNotBeNull();
        problem.ShouldContain("60 fighters");
        problem.ShouldContain("at most 50");
        problem.ShouldContain("aoi.max_visible");
        problem.ShouldContain("the largest team is 25");
        problem.ShouldContain("device measurements");
    }

    // ---- pairing ----

    private static string Pairs(long[] guilds, out long bye, params (long, long)[] met) =>
        string.Join(" ", WarRules.Pair(guilds, (a, b) => met.Contains((Math.Min(a, b), Math.Max(a, b))), out bye).Select(p => $"{p.First}-{p.Second}{(p.Rematch ? "!" : "")}"));

    [Fact]
    public void Guilds_are_paired_in_sign_up_order_and_an_odd_one_is_left_over()
    {
        Pairs([7, 3, 9, 1], out var bye).ShouldBe("7-3 9-1");
        bye.ShouldBe(0);
        Pairs([7, 3, 9], out bye).ShouldBe("7-3");
        bye.ShouldBe(9, "the last to sign up of an odd number has no match");
        Pairs([7], out bye).ShouldBe("");
        bye.ShouldBe(7);
        Pairs([], out bye).ShouldBe("");
        bye.ShouldBe(0);
    }

    [Fact]
    public void Two_guilds_that_met_today_are_paired_only_when_no_other_pairing_is_left()
    {
        Pairs([1, 2, 3, 4], out _, (1, 2)).ShouldBe("1-3 2-4", "1 passes over 2, which it met, and takes the next");
        Pairs([1, 2, 3, 4], out _, (1, 2), (1, 3), (1, 4)).ShouldBe("1-2! 3-4", "1 met them all: the first again, marked a rematch");
        Pairs([1, 2], out var bye, (1, 2)).ShouldBe("1-2!", "no other pairing exists");
        bye.ShouldBe(0);
        Pairs([1, 2, 3], out bye, (1, 2)).ShouldBe("1-3");
        bye.ShouldBe(2);
    }

    // ---- capture, the end, the outcome ----

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 0, 1)]
    [InlineData(0, 3, 2)]
    [InlineData(2, 2, 0)]
    [InlineData(3, 2, 1)]
    public void A_point_is_held_by_the_team_with_more_living_fighters_in_it(int first, int second, int holder) => WarRules.Holder(first, second).ShouldBe(holder);

    [Theory]
    [InlineData(10, 5, 20, false, false, 1)]    // nobody has the score, time is left: not over (the leader is known all the same)
    [InlineData(20, 5, 20, false, true, 1)]     // by score
    [InlineData(5, 21, 20, false, true, 2)]
    [InlineData(20, 20, 20, false, true, 0)]    // both in the same second: a tie
    [InlineData(22, 20, 20, false, true, 1)]    // both past it: the higher
    [InlineData(10, 5, 20, true, true, 1)]      // by time: the higher
    [InlineData(7, 7, 20, true, true, 0)]       // by time, equal: a tie
    [InlineData(0, 0, 20, true, true, 0)]       // nobody came
    public void A_match_ends_by_score_or_by_time_and_equal_scores_are_a_tie(long first, long second, int target, bool timeOver, bool over, int winner)
    {
        WarRules.IsOver(first, second, target, timeOver, out var won).ShouldBe(over);
        won.ShouldBe(winner);
    }

    [Fact]
    public void An_outcome_is_a_win_a_loss_or_a_tie_for_a_team()
    {
        WarRules.OutcomeFor(1, 1).ShouldBe(WarOutcomes.Win);
        WarRules.OutcomeFor(2, 1).ShouldBe(WarOutcomes.Loss);
        WarRules.OutcomeFor(1, 0).ShouldBe(WarOutcomes.Tie);
        WarRules.OutcomeFor(2, 0).ShouldBe(WarOutcomes.Tie);
    }

    // ---- rewards and damage ----

    [Theory]
    [InlineData(5, 5, 5, 0, false, 0, 100)]     // both sides turned out
    [InlineData(5, 4, 9, 0, false, 0, 0)]       // one side too few: withheld
    [InlineData(5, 9, 4, 25, false, 0, 25)]     // or reduced
    [InlineData(5, 5, 5, 25, true, 10, 10)]     // a rematch
    [InlineData(5, 1, 5, 25, true, 50, 25)]     // both cuts: the lower
    [InlineData(1, 1, 1, 0, false, 0, 100)]
    public void A_match_with_too_few_fighters_or_between_guilds_that_met_pays_less(int min, int first, int second, int lowPercent, bool rematch, int rematchPercent, int expected) =>
        WarRules.RewardPercent(min, first, second, lowPercent, rematch, rematchPercent).ShouldBe(expected);

    [Theory]
    [InlineData(400, 100, 400)]
    [InlineData(400, 25, 100)]
    [InlineData(3, 50, 1)]       // rounded down
    [InlineData(1, 50, 0)]
    [InlineData(400, 0, 0)]
    [InlineData(long.MaxValue, 100, long.MaxValue)]   // no overflow
    public void A_reward_is_scaled_down_and_rounded_down(long amount, int percent, long expected) => WarRules.Scale(amount, percent).ShouldBe(expected);

    [Theory]
    [InlineData(100, 40, 40)]
    [InlineData(100, 100, 100)]
    [InlineData(1, 40, 1)]       // a hit that dealt damage deals at least 1
    [InlineData(2, 40, 1)]
    [InlineData(0, 40, 0)]       // a miss stays a miss
    [InlineData(99, 50, 49)]     // rounded down
    [InlineData(int.MaxValue, 50, int.MaxValue / 2)]
    public void Damage_between_players_is_scaled_and_never_below_one_for_a_hit(int damage, int percent, int expected) => WarRules.PvpDamage(damage, percent).ShouldBe(expected);

    // ---- what the load checks refuse (the sample content, edited) ----

    private const string War = "wars/hostile_takeover.yaml", Map = "maps/boardroom_floor.yaml", Grid = "maps/boardroom_floor.grid.json";

    [Fact]
    public void The_sample_content_has_one_war_of_twenty_a_side_that_fits_the_cap()
    {
        var db = Game.Tests.World.TestGrids.SampleContent;
        var war = db.Wars.All.ShouldHaveSingleItem();
        war.Id.ShouldBe("war.hostile_takeover");
        war.TeamSize.ShouldBe(20);
        (2 * war.TeamSize).ShouldBeLessThanOrEqualTo(db.Balance.Aoi.MaxVisible);
        db.Balance.Aoi.MaxVisible.ShouldBe(50, "T-1026 does not raise the crowd cap");
        var map = db.Maps.Get(war.MapId);
        (map.Instance, map.Hostility, map.MaxPlayers).ShouldBe((MapInstanceModes.War, MapHostility.Teams, 40));
        var grid = db.Grids[war.MapId];
        grid.Zones.Count(z => z.Kind == ZoneKinds.Capture).ShouldBe(3);
        grid.Zones.Where(z => z.Kind == ZoneKinds.TeamBase).Select(z => z.Team).ShouldBe([1, 2]);
        foreach (var zone in grid.Zones.Where(z => z.Kind == ZoneKinds.TeamBase))
            Enumerable.Range(0, zone.Area.W * zone.Area.H).Count(i => grid.IsWalkable(zone.Area.X + i % zone.Area.W, zone.Area.Y + i / zone.Area.W))
                .ShouldBeGreaterThanOrEqualTo(war.TeamSize, "a base holds a full team, a cell each");
        db.Maps.All.Where(m => m.Hostility == MapHostility.Teams).ShouldHaveSingleItem().Id.ShouldBe(war.MapId, "players fight players on the war's map and nowhere else");
    }

    [Fact]
    public void Thirty_a_side_is_a_load_error_that_says_why()
    {
        using var temp = new GuardTempContent();
        temp.Edit(War, "team_size: 20", "team_size: 30");
        var issues = temp.Validate().Issues.Where(i => i.Severity == ValidationSeverity.Error && i.Code == ValidationCodes.WarInvalid && i.Path == "team_size").ToList();
        issues.ShouldContain(i => i.Message.Contains("60 fighters") && i.Message.Contains("at most 50") && i.Message.Contains("aoi.max_visible"), "the crowd cap");
        issues.ShouldContain(i => i.Message.Contains("max_players is 40"), "and the map");
        issues.ShouldAllBe(i => i.File == War);
    }

    public static TheoryData<string, string, string, string, string, string> BadContent => new()
    {
        { "a team too large for the map alone", War, "team_size: 20", "team_size: 21", ValidationCodes.WarInvalid, "team_size" },
        { "a war on a map that is no war's", War, "map_id: map.boardroom_floor", "map_id: map.after_hours_floor", ValidationCodes.WarInvalid, "map_id" },
        { "a war on an unknown map", War, "map_id: map.boardroom_floor", "map_id: map.nowhere", ValidationCodes.RefMissing, "map_id" },
        { "a war on an unknown schedule", War, "schedule_id: schedule.takeover_bid", "schedule_id: schedule.never", ValidationCodes.RefMissing, "schedule_id" },
        { "a protection by an unknown status", War, "protection_status_id: status.gardening_leave", "protection_status_id: status.nothing", ValidationCodes.RefMissing, "protection_status_id" },
        { "a reward of an unknown item", War, "item_id: item.healing_draught", "item_id: item.nothing", ValidationCodes.RefMissing, "rewards.winner[1].item_id" },
        { "a match that outlives its instance", War, "match_seconds: 900", "match_seconds: 1500", ValidationCodes.WarInvalid, "match_seconds" },
        { "a sign-up too short", War, "signup_seconds: 600", "signup_seconds: 3", ValidationCodes.WarInvalid, "signup_seconds" },
        { "an unknown hostility", Map, "hostility: teams", "hostility: everyone", ValidationCodes.VocabUnknown, "hostility" },
        { "a war map without hostility", Map, "hostility: teams\n", "", ValidationCodes.MapRuleInvalid, "hostility" },
        { "teams on a shared map", "maps/skywalk.yaml", "respawn:", "hostility: teams\nrespawn:", ValidationCodes.MapRuleInvalid, "hostility" },
        { "a war map with something to clear", Map, "lockout: none", "lockout: none\nclear_monster_ids: [monster.gel_slime]", ValidationCodes.MapRuleInvalid, "clear_monster_ids" },
        { "a base of no team", Grid, "      \"team\": 2\n", "      \"team\": 3\n", ValidationCodes.GridZoneInvalid, "zones[4].team" },
        { "a capture point that says whose it is", Grid, "        \"h\": 4\n      }\n    },\n    {\n      \"kind\": \"capture\",\n      \"area\": {\n        \"x\": 16,\n        \"y\": 9,", "        \"h\": 4\n      },\n      \"team\": 1\n    },\n    {\n      \"kind\": \"capture\",\n      \"area\": {\n        \"x\": 16,\n        \"y\": 9,", ValidationCodes.GridZoneInvalid, "zones[0].team" },
        { "a damage scale of nothing", "balance.yaml", "pvp_damage_percent: 40", "pvp_damage_percent: 0", ValidationCodes.BalanceRange, "war.pvp_damage_percent" },
    };

    [Theory]
    [MemberData(nameof(BadContent))]
    public void What_a_war_or_its_map_gets_wrong_is_an_error_at_load_with_its_file_and_path(string what, string file, string from, string to, string code, string path)
    {
        using var temp = new GuardTempContent();
        temp.Edit(file, from, to);
        var issues = temp.Validate().Issues.Where(i => i.Severity == ValidationSeverity.Error && i.Code == code && i.Path == path).ToList();
        issues.Count.ShouldBeGreaterThanOrEqualTo(1, what);
        issues[0].File.ShouldBe(file, what);
    }

    [Theory]
    [InlineData("two bases of one team", "      \"team\": 2\n", "      \"team\": 1\n", "team_base zones of team")]
    [InlineData("a safe zone where teams fight", "\"kind\": \"capture\",\n      \"area\": {\n        \"x\": 16,\n        \"y\": 2,", "\"kind\": \"safe\",\n      \"area\": {\n        \"x\": 16,\n        \"y\": 2,", "has a safe zone")]
    public void What_a_war_maps_zones_get_wrong_is_an_error_on_the_map(string what, string from, string to, string says)
    {
        using var temp = new GuardTempContent();
        temp.Edit(Grid, from, to);
        temp.Validate().Issues.Where(i => i.Severity == ValidationSeverity.Error && i.Code == ValidationCodes.MapRuleInvalid).ShouldContain(i => i.Message.Contains(says), what);
    }

    [Fact]
    public void A_capture_point_on_a_map_that_is_no_wars_is_refused()
    {
        using var temp = new GuardTempContent();
        temp.Edit(Map, "instance: war", "instance: party");
        temp.Edit(Map, "hostility: teams\n", "");
        temp.Validate().Issues.Where(i => i.Severity == ValidationSeverity.Error && i.Code == ValidationCodes.MapRuleInvalid && i.Path == "instance")
            .ShouldContain(i => i.Message.Contains("capture zone"));
    }
}
