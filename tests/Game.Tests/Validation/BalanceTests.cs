using Game.Content.Loading;
using Game.Content.Validation;
using Game.Shared.Formulas;
using Game.Shared.Vocabulary;

namespace Game.Tests.Validation;

/// <summary>T-109: <c>balance.yaml</c> loads into <c>BalanceDef</c>, bad ranges and formulas are reported against that file.</summary>
public class BalanceTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "balance_" + Guid.NewGuid().ToString("N"));

    public BalanceTests() => CopyDir(Path.Combine(RepoRoot(), "content"), _temp);

    public void Dispose()
    {
        if (Directory.Exists(_temp)) Directory.Delete(_temp, recursive: true);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Game.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Game.sln not found above " + AppContext.BaseDirectory);
    }

    private static void CopyDir(string from, string to)
    {
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    private void Edit(string from, string to)
    {
        var path = Path.Combine(_temp, "balance.yaml");
        var text = File.ReadAllText(path).Replace("\r\n", "\n");
        text.ShouldContain(from, customMessage: "test setup: '" + from + "' not found");
        File.WriteAllText(path, text.Replace(from, to));
    }

    private ValidationReport Validate()
    {
        var load = ContentLoader.Load(_temp);
        load.Errors.ShouldBeEmpty(string.Join("\n", load.Errors));
        var keys = AssetManifest.LoadKeys(AssetManifest.PathFor(Path.Combine(RepoRoot(), "themes"), "default"));
        return ContentValidator.Validate(load.Database!, _temp, keys);
    }

    [Fact]
    public void Sample_balance_loads_with_expected_values()
    {
        var load = ContentLoader.Load(Path.Combine(RepoRoot(), "content"));
        load.Errors.ShouldBeEmpty();
        var balance = load.Database!.Balance;

        balance.Progression.BaseExpTableId.ShouldBe("exp.base");
        balance.Progression.StartingStatPoints.ShouldBe(10);
        balance.Progression.StartingStatValue.ShouldBe(1);
        balance.Progression.MaxStatValue.ShouldBe(99);
        balance.Combat.MinDamage.ShouldBe(1);
        balance.Combat.MaxDamage.ShouldBe(999999);
        balance.Combat.MinHitChance.ShouldBe(0.05);
        balance.Combat.MaxHitChance.ShouldBe(0.95);
        balance.Combat.MinCritChance.ShouldBe(0);
        balance.Combat.MaxCritChance.ShouldBe(0.5);
        Formula.Compile(balance.Combat.CritMultiplier).TryGetConstant(out var critMultiplier).ShouldBeTrue();
        critMultiplier.ShouldBe(1.5);
        balance.Movement.MaxPathLength.ShouldBe(64);
        balance.Movement.MaxNodesExpanded.ShouldBe(2048);
        balance.Aoi.BucketSize.ShouldBe(6);
        balance.Aoi.ViewRadius.ShouldBe(2);
        balance.Aoi.MaxVisible.ShouldBe(50);
        balance.Aoi.CapHysteresis.ShouldBe(5);
        balance.Aoi.CapReservedMonsters.ShouldBe(15);
        balance.Aoi.CapReservedNpcs.ShouldBe(4);
        balance.Aoi.CapReservedItems.ShouldBe(6);
        balance.Aoi.CapReservedMargin.ShouldBe(2);
        balance.Aoi.CapPinnedChasers.ShouldBe(10);
        balance.Ai.ThinkIntervalMs.ShouldBe(300);
        balance.Ai.WanderPauseMinMs.ShouldBe(4000);
        balance.Ai.WanderPauseMaxMs.ShouldBe(10000);
        balance.Ai.WanderRadius.ShouldBe(4);
        balance.Ai.RepathIntervalMs.ShouldBe(500);
        balance.Ai.ReturnTimeoutMs.ShouldBe(15000);
        balance.Combat.PlayerAttackRange.ShouldBe(1);
        balance.Combat.PlayerRepathIntervalMs.ShouldBe(500);
        balance.Death.RespawnHpPercent.ShouldBe(50);
        balance.Death.ExpPenaltyPercent.ShouldBe(1);
        balance.Loot.PriorityMs.ShouldBe(3000);
        balance.Loot.LifetimeMs.ShouldBe(60000);
        balance.Loot.SpreadRadius.ShouldBe(1);
        balance.Autopilot.ShouldBe(new Game.Shared.Definitions.AutopilotBalanceDef
        {
            Enabled = true, MaxQuests = 10, MaxSkills = 12, DailyLimitMinutes = 0, NoProgressMs = 120000, DecideIntervalMs = 300, SearchesPerTick = 4, LegCells = 24, GatherRange = 12,
            SupportBelowPercent = 60, RetaliateMs = 3000, AvoidMs = 10000,
        });

        var points = Formula.Compile(balance.Progression.StatPointsPerBaseLevel, FormulaSymbols.BaseLevelOnly);
        var ctx = new FormulaContext(FormulaSymbols.BaseLevelOnly);
        ctx[0] = 2;
        points.Evaluate(ctx).ShouldBe(3);
        ctx[0] = 99;
        points.Evaluate(ctx).ShouldBe(12);

        var cost = Formula.Compile(balance.Progression.StatPointCost, FormulaSymbols.StatValueOnly);
        var costCtx = new FormulaContext(FormulaSymbols.StatValueOnly);
        costCtx[0] = 1;
        cost.Evaluate(costCtx).ShouldBe(2);
        costCtx[0] = 11;
        cost.Evaluate(costCtx).ShouldBe(3);
        costCtx[0] = 98;
        cost.Evaluate(costCtx).ShouldBe(11);
    }

    [Fact]
    public void Sample_balance_has_no_validation_errors()
    {
        Validate().Issues.Where(i => i.Severity == ValidationSeverity.Error).ShouldBeEmpty();
    }

    [Fact]
    public void Chances_match_the_clamps_in_formulas_yaml()
    {
        // The hit/crit formulas return 0-1 and clamp themselves; balance must agree with them.
        var load = ContentLoader.Load(Path.Combine(RepoRoot(), "content"));
        var c = load.Database!.Balance.Combat;
        load.Database.Formulas.HitChance.ShouldContain($"{c.MinHitChance}, {c.MaxHitChance}");
        load.Database.Formulas.CritChance.ShouldContain($"{c.MinCritChance}, {c.MaxCritChance}");
    }

    [Theory]
    [InlineData("max_quests: 10", "max_quests: 0", "autopilot.max_quests")]
    [InlineData("max_skills: 12", "max_skills: -1", "autopilot.max_skills")]
    [InlineData("daily_limit_minutes: 0", "daily_limit_minutes: -1", "autopilot.daily_limit_minutes")]
    [InlineData("daily_limit_minutes: 0", "daily_limit_minutes: 1441", "autopilot.daily_limit_minutes")]
    [InlineData("no_progress_ms: 120000", "no_progress_ms: 0", "autopilot.no_progress_ms")]
    [InlineData("decide_interval_ms: 300\n  # Path searches", "decide_interval_ms: 0\n  # Path searches", "autopilot.decide_interval_ms")]   // T-1097: support has one too
    [InlineData("searches_per_tick: 4", "searches_per_tick: 0", "autopilot.searches_per_tick")]
    [InlineData("leg_cells: 24", "leg_cells: 0", "autopilot.leg_cells")]
    [InlineData("leg_cells: 24", "leg_cells: 65", "autopilot.leg_cells")]
    [InlineData("gather_range: 12", "gather_range: -1", "autopilot.gather_range")]
    [InlineData("gather_range: 12", "gather_range: 13", "autopilot.gather_range")]
    [InlineData("support_below_percent: 60", "support_below_percent: 101", "autopilot.support_below_percent")]
    [InlineData("retaliate_ms: 3000", "retaliate_ms: -1", "autopilot.retaliate_ms")]
    [InlineData("avoid_ms: 10000", "avoid_ms: -1", "autopilot.avoid_ms")]
    [InlineData("party_range_cells: 12", "party_range_cells: 0", "auto_battle.party_range_cells")]   // T-817
    [InlineData("party_range_cells: 12", "party_range_cells: 13", "auto_battle.party_range_cells")]  // beyond party.exp_range
    [InlineData("follow_distance_cells: 3", "follow_distance_cells: 0", "support.follow_distance_cells")]   // T-1097
    [InlineData("follow_distance_cells: 3", "follow_distance_cells: 13", "support.follow_distance_cells")]  // beyond sight
    [InlineData("heal_below_percent: 70", "heal_below_percent: 5", "support.heal_below_percent")]           // below heal_below_min_percent
    [InlineData("heal_below_max_percent: 95", "heal_below_max_percent: 101", "support.heal_below_max_percent")]
    [InlineData("buff_refresh_ms: 3000", "buff_refresh_ms: -1", "support.buff_refresh_ms")]
    [InlineData("share_window_ms: 30000", "share_window_ms: 0", "support.share_window_ms")]
    [InlineData("daily_limit_minutes: 240", "daily_limit_minutes: 1441", "support.daily_limit_minutes")]
    public void Autopilot_numbers_out_of_range_are_errors(string from, string to, string path)
    {
        Edit(from, to);
        var issue = Validate().Issues.Single(i => i.Code == ValidationCodes.BalanceRange);
        (issue.File, issue.Path).ShouldBe(("balance.yaml", path));
        issue.Line.ShouldBeGreaterThan(0);
    }

    [Theory]
    [InlineData("  range: 4\n", "  range: 0\n", "trade.range")]
    [InlineData("ask_timeout_ms: 20000", "ask_timeout_ms: 0", "trade.ask_timeout_ms")]
    [InlineData("  max_entries: 10\n", "  max_entries: 0\n", "trade.max_entries")]
    public void Trade_numbers_out_of_range_are_errors(string from, string to, string path)
    {
        Edit(from, to);
        var issue = Validate().Issues.Single(i => i.Code == ValidationCodes.BalanceRange);
        (issue.File, issue.Path).ShouldBe(("balance.yaml", path));
        issue.Line.ShouldBeGreaterThan(0);
    }

    [Theory]   // T-1024
    [InlineData("min_base_level: 10", "min_base_level: 0", "vending.min_base_level")]
    [InlineData("max_listings: 12", "max_listings: 0", "vending.max_listings")]
    [InlineData("max_unit_price: 1000000", "max_unit_price: 0", "vending.max_unit_price")]
    [InlineData("max_unit_price: 1000000", "max_unit_price: 1000000001", "vending.max_unit_price")]
    [InlineData("max_stall_value: 5000000", "max_stall_value: 999999", "vending.max_stall_value")]      // below one unit's highest price
    [InlineData("max_stall_value: 5000000", "max_stall_value: 1000000001", "vending.max_stall_value")]
    [InlineData("open_fee: 100", "open_fee: -1", "vending.open_fee")]
    [InlineData("tax_percent: 5", "tax_percent: -1", "vending.tax_percent")]
    [InlineData("tax_percent: 5", "tax_percent: 101", "vending.tax_percent")]
    [InlineData("  range: 3\n", "  range: 0\n", "vending.range")]
    [InlineData("offline_limit_seconds: 28800", "offline_limit_seconds: 0", "vending.offline_limit_seconds")]
    public void Vending_numbers_out_of_range_are_errors(string from, string to, string path)
    {
        Edit(from, to);
        var issue = Validate().Issues.Single(i => i.Code == ValidationCodes.BalanceRange);
        (issue.File, issue.Path).ShouldBe(("balance.yaml", path));
        issue.Line.ShouldBeGreaterThan(0);
    }

    [Theory]
    [InlineData("busy_percent: 75", "busy_percent: 0", "worlds.busy_percent")]          // T-819
    [InlineData("busy_percent: 75", "busy_percent: 100", "worlds.busy_percent")]
    [InlineData("offline_after_ms: 15000", "offline_after_ms: 1000", "worlds.offline_after_ms")]
    [InlineData("offline_after_ms: 15000", "offline_after_ms: 600001", "worlds.offline_after_ms")]
    [InlineData("default_name: Sinag Central", "default_name: A name far too long to show", "worlds.default_name")]
    [InlineData("default_name: Sinag Central", "default_name: \" Sinag Central\"", "worlds.default_name")]
    public void World_list_numbers_out_of_range_are_errors(string from, string to, string path)
    {
        Edit(from, to);
        var issue = Validate().Issues.Single(i => i.Code == ValidationCodes.BalanceRange);
        (issue.File, issue.Path).ShouldBe(("balance.yaml", path));
        issue.Line.ShouldBeGreaterThan(0);
    }

    [Theory]
    [InlineData("  max_ranks: 6\n", "  max_ranks: 1\n", "guild.max_ranks")]
    [InlineData("rank_name_max_length: 16", "rank_name_max_length: 40", "guild.rank_name_max_length")]
    [InlineData("  name_max_length: 20\n", "  name_max_length: 33\n", "guild.name_min_length")]
    [InlineData("  max_members: 30\n", "  max_members: 1\n", "guild.max_members")]
    [InlineData("name_separators: [\" \"]", "name_separators: [\"--\"]", "guild.name_separators")]
    public void Guild_numbers_out_of_range_are_errors(string from, string to, string path)
    {
        Edit(from, to);
        var issue = Validate().Issues.First(i => i.Code == ValidationCodes.BalanceRange);
        (issue.File, issue.Path).ShouldBe(("balance.yaml", path));
        issue.Line.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void Guild_emblems_are_keys_of_the_theme_and_the_bundle_lists_them()
    {
        var content = Game.Tests.World.TestGrids.SampleContent;
        content.Balance.Guild.Emblems.ShouldNotBeEmpty();
        Game.Content.ClientExport.ClientBundleBuilder.Build(content).GuildEmblems.ShouldBe(content.Balance.Guild.Emblems);
        Edit("emblems: [icon.emblem.oak,", "emblems: [icon.emblem.uploaded,");
        var issue = Validate().Issues.Single(i => i.Code == ValidationCodes.AssetMissing);
        issue.Path.ShouldBe("guild.emblems[0]");
    }

    [Fact]
    public void A_guild_rank_permission_that_is_not_a_term_is_an_error()
    {
        Edit("      permissions: [storage_deposit]", "      permissions: [ban]");
        Validate().Issues.ShouldContain(i => i.Code == ValidationCodes.RefMissing && i.Path == "guild.default_ranks");
    }

    [Fact]
    public void Items_are_tradeable_unless_content_says_not_and_the_bundle_says_which()
    {
        var content = Game.Tests.World.TestGrids.SampleContent;
        content.Items.Get("item.warden_token").Tradeable.ShouldBeFalse();
        content.Items.All.Count(i => !i.Tradeable).ShouldBe(1, "only the trial's proof, so far");
        var bundle = Game.Content.ClientExport.ClientBundleBuilder.Build(content);
        bundle.Items.Single(i => i.Id == "item.warden_token").Tradeable.ShouldBeFalse();
        bundle.Items.Single(i => i.Id == "item.healing_draught").Tradeable.ShouldBeTrue();
    }

    [Fact]
    public void Min_above_max_damage_is_an_error_in_balance_yaml()
    {
        Edit("min_damage: 1\n", "min_damage: 5000000\n");
        var issue = Validate().Issues.Single(i => i.Code == ValidationCodes.BalanceRange);
        issue.File.ShouldBe("balance.yaml");
        issue.Path.ShouldBe("combat.max_damage");
        issue.Line.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void Max_stat_below_starting_value_is_an_error()
    {
        Edit("max_stat_value: 99", "max_stat_value: 0");
        var issue = Validate().Issues.Single(i => i.Code == ValidationCodes.BalanceRange);
        issue.File.ShouldBe("balance.yaml");
        issue.Path.ShouldBe("progression.max_stat_value");
    }

    [Fact]
    public void Chance_outside_zero_to_one_is_an_error()
    {
        Edit("max_hit_chance: 0.95", "max_hit_chance: 95");
        var issue = Validate().Issues.Single(i => i.Code == ValidationCodes.BalanceRange);
        issue.File.ShouldBe("balance.yaml");
        issue.Path.ShouldBe("combat.max_hit_chance");
    }

    [Theory]
    [InlineData("max_path_length: 64", "max_path_length: 0", "movement.max_path_length")]
    [InlineData("max_nodes_expanded: 2048", "max_nodes_expanded: -5", "movement.max_nodes_expanded")]
    public void Movement_limits_must_be_above_zero(string from, string to, string path)
    {
        Edit(from, to);
        var issue = Validate().Issues.Single(i => i.Code == ValidationCodes.BalanceRange);
        issue.File.ShouldBe("balance.yaml");
        issue.Path.ShouldBe(path);
        issue.Line.ShouldBeGreaterThan(0);
    }

    [Theory]
    [InlineData("max_slots: 3", "max_slots: 0", "characters.max_slots")]
    [InlineData("part.\n  name_min_length: 3", "part.\n  name_min_length: 0", "characters.name_min_length")]   // the guild section has the same keys (T-904)
    [InlineData("name_max_length: 16\n  # Latin", "name_max_length: 2\n  # Latin", "characters.name_max_length")]
    [InlineData("name_max_length: 16\n  # Latin", "name_max_length: 33\n  # Latin", "characters.name_max_length")]
    [InlineData("name_letters: [a-z, A-Z, 0-9]", "name_letters: []", "characters.name_letters")]
    [InlineData("name_letters: [a-z, A-Z, 0-9]", "name_letters: [z-a]", "characters.name_letters")]
    [InlineData("name_letters: [a-z, A-Z, 0-9]", "name_letters: [abc]", "characters.name_letters")]
    [InlineData("name_separators: [\"-\", \"'\", \"_\"]", "name_separators: [\"--\"]", "characters.name_separators")]
    public void Character_slots_and_name_rules_must_be_usable(string from, string to, string path)
    {
        Edit(from, to);
        var issue = Validate().Issues.Single(i => i.Code == ValidationCodes.BalanceRange);
        issue.File.ShouldBe("balance.yaml");
        issue.Path.ShouldBe(path);
        issue.Line.ShouldBeGreaterThan(0);
    }

    [Theory]
    [InlineData("bucket_size: 6", "bucket_size: 0", "aoi.bucket_size")]
    [InlineData("view_radius: 2", "view_radius: -1", "aoi.view_radius")]
    [InlineData("max_visible: 50", "max_visible: 0", "aoi.max_visible")]
    [InlineData("cap_hysteresis: 5", "cap_hysteresis: -1", "aoi.cap_hysteresis")]
    [InlineData("cap_hysteresis: 5", "cap_hysteresis: 50", "aoi.cap_hysteresis")]
    [InlineData("cap_reserved_monsters: ", "cap_reserved_monsters: -", "aoi.cap_reserved_monsters")]
    [InlineData("cap_reserved_monsters: ", "cap_reserved_monsters: 4", "aoi.cap_reserved_monsters")]   // a digit in front: the shares no longer fit
    [InlineData("cap_reserved_npcs: ", "cap_reserved_npcs: -", "aoi.cap_reserved_npcs")]
    [InlineData("cap_reserved_items: ", "cap_reserved_items: -", "aoi.cap_reserved_items")]
    [InlineData("cap_reserved_margin: ", "cap_reserved_margin: -", "aoi.cap_reserved_margin")]
    [InlineData("cap_pinned_chasers: ", "cap_pinned_chasers: -", "aoi.cap_pinned_chasers")]
    [InlineData("cap_pinned_chasers: ", "cap_pinned_chasers: 9", "aoi.cap_pinned_chasers")]    // a digit in front: past the cap
    public void Aoi_numbers_must_be_in_range(string from, string to, string path)
    {
        Edit(from, to);
        var issue = Validate().Issues.Single(i => i.Code == ValidationCodes.BalanceRange);
        issue.File.ShouldBe("balance.yaml");
        issue.Path.ShouldBe(path);
        issue.Line.ShouldBeGreaterThan(0);
    }

    [Theory]
    [InlineData("think_interval_ms: 300", "think_interval_ms: 0", "ai.think_interval_ms")]
    [InlineData("wander_pause_min_ms: 4000", "wander_pause_min_ms: -1", "ai.wander_pause_min_ms")]
    [InlineData("wander_pause_max_ms: 10000", "wander_pause_max_ms: 0", "ai.wander_pause_max_ms")]
    [InlineData("wander_pause_max_ms: 10000", "wander_pause_max_ms: 3000", "ai.wander_pause_max_ms")] // below the min
    [InlineData("wander_radius: 4", "wander_radius: 0", "ai.wander_radius")]
    [InlineData(" repath_interval_ms: 500", " repath_interval_ms: 0", "ai.repath_interval_ms")]   // the space keeps player_repath_interval_ms out
    [InlineData("return_timeout_ms: 15000", "return_timeout_ms: -5", "ai.return_timeout_ms")]
    public void Ai_timings_must_be_above_zero_and_ordered(string from, string to, string path)
    {
        Edit(from, to);
        var issue = Validate().Issues.Single(i => i.Code == ValidationCodes.BalanceRange);
        issue.File.ShouldBe("balance.yaml");
        issue.Path.ShouldBe(path);
        issue.Line.ShouldBeGreaterThan(0);
    }

    [Theory]
    [InlineData("player_attack_range: 1", "player_attack_range: 0", "combat.player_attack_range")]
    [InlineData("player_repath_interval_ms: 500", "player_repath_interval_ms: 0", "combat.player_repath_interval_ms")]
    [InlineData("respawn_hp_percent: 50", "respawn_hp_percent: 0", "death.respawn_hp_percent")]
    [InlineData("respawn_hp_percent: 50", "respawn_hp_percent: 101", "death.respawn_hp_percent")]
    [InlineData("exp_penalty_percent: 1", "exp_penalty_percent: -1", "death.exp_penalty_percent")]
    [InlineData("exp_penalty_percent: 1", "exp_penalty_percent: 150", "death.exp_penalty_percent")]
    [InlineData("priority_ms: 3000", "priority_ms: -1", "loot.priority_ms")]
    [InlineData("lifetime_ms: 60000", "lifetime_ms: 0", "loot.lifetime_ms")]
    [InlineData("spread_radius: 1", "spread_radius: -2", "loot.spread_radius")]
    public void Combat_loop_numbers_are_range_checked(string from, string to, string path)
    {
        Edit(from, to);
        var issue = Validate().Issues.Single(i => i.Code == ValidationCodes.BalanceRange);
        issue.File.ShouldBe("balance.yaml");
        issue.Path.ShouldBe(path);
        issue.Line.ShouldBeGreaterThan(0);
    }

    [Theory]
    [InlineData("exp_penalty_percent: 1", "exp_penalty_percent: 0")]
    [InlineData("priority_ms: 3000", "priority_ms: 0")]
    [InlineData("spread_radius: 1", "spread_radius: 0")]
    public void Zero_penalty_priority_and_spread_are_allowed(string from, string to)
    {
        Edit(from, to);
        Validate().Issues.ShouldNotContain(i => i.Code == ValidationCodes.BalanceRange);
    }

    [Fact]
    public void Sample_new_character_starts_on_a_walkable_cell_of_the_start_map()
    {
        var load = ContentLoader.Load(Path.Combine(RepoRoot(), "content"));
        var start = load.Database!.Balance.NewCharacter;
        start.StartMapId.ShouldBe("map.starter_meadow");
        start.StartJobId.ShouldBe("job.wanderer");
        start.StartFacing.ShouldBe(Directions.N);
        load.Database.GetGrid(start.StartMapId).IsWalkable(start.StartX, start.StartY).ShouldBeTrue();
    }

    [Theory]
    [InlineData("start_map_id: map.starter_meadow", "start_map_id: map.nowhere", ValidationCodes.RefMissing, "new_character.start_map_id")]
    [InlineData("start_job_id: job.wanderer", "start_job_id: job.nope", ValidationCodes.RefMissing, "new_character.start_job_id")]
    [InlineData("start_job_id: job.wanderer", "start_job_id: job.warden", ValidationCodes.BalanceRange, "new_character.start_job_id")] // has a parent job
    [InlineData("start_facing: n", "start_facing: up", ValidationCodes.VocabUnknown, "new_character.start_facing")]
    [InlineData("start_x: 12", "start_x: 0", ValidationCodes.GridCellBlocked, "new_character.start_x")]   // the border wall
    [InlineData("start_x: 12", "start_x: 480", ValidationCodes.GridCellBlocked, "new_character.start_x")] // off the grid
    public void New_character_start_is_checked_at_load(string from, string to, string code, string path)
    {
        Edit(from, to);
        var issue = Validate().Issues.Single(i => i.File == "balance.yaml" && i.Severity == ValidationSeverity.Error);
        issue.Code.ShouldBe(code);
        issue.Path.ShouldBe(path);
        issue.Line.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void Crit_multiplier_below_one_is_an_error()
    {
        Edit("crit_multiplier: \"1.5\"", "crit_multiplier: \"0.8\"");
        var issue = Validate().Issues.Single(i => i.Code == ValidationCodes.BalanceRange);
        issue.File.ShouldBe("balance.yaml");
        issue.Path.ShouldBe("combat.crit_multiplier");
    }

    [Fact]
    public void Unknown_variable_in_crit_multiplier_is_an_error()
    {
        Edit("crit_multiplier: \"1.5\"", "crit_multiplier: \"1.5 + nope\"");
        var issue = Validate().Issues.Single(i => i.Code == FormulaErrorCodes.UnknownVariable);
        issue.File.ShouldBe("balance.yaml");
        issue.Path.ShouldBe("combat.crit_multiplier");
    }

    [Fact]
    public void Negative_starting_points_is_an_error()
    {
        Edit("starting_stat_points: 10", "starting_stat_points: -1");
        var issue = Validate().Issues.Single(i => i.Code == ValidationCodes.BalanceRange);
        issue.Path.ShouldBe("progression.starting_stat_points");
    }

    [Fact]
    public void Unknown_exp_table_is_an_error()
    {
        Edit("exp.base", "exp.nope");
        var issue = Validate().Issues.Single(i => i.Code == ValidationCodes.RefMissing && i.File == "balance.yaml");
        issue.Path.ShouldBe("progression.base_exp_table_id");
    }

    [Fact]
    public void Unknown_variable_in_a_balance_formula_is_an_error()
    {
        Edit("floor((stat_value - 1) / 10) + 2", "floor((vit - 1) / 10) + 2");
        var issue = Validate().Issues.Single(i => i.File == "balance.yaml");
        issue.Path.ShouldBe("progression.stat_point_cost");
        issue.Severity.ShouldBe(ValidationSeverity.Error);
    }

    [Fact]
    public void Stat_value_is_not_allowed_outside_the_cost_formula()
    {
        Edit("floor(base_level / 10) + 3", "stat_value");
        var issue = Validate().Issues.Single(i => i.File == "balance.yaml");
        issue.Path.ShouldBe("progression.stat_points_per_base_level");
        FormulaVariables.All.Contains(FormulaVariables.StatValue).ShouldBeFalse();
    }

    [Fact]
    public void Missing_balance_file_is_a_load_error()
    {
        File.Delete(Path.Combine(_temp, "balance.yaml"));
        var load = ContentLoader.Load(_temp);
        load.Errors.ShouldContain(e => e.File == "balance.yaml" && e.Code == ContentErrorCodes.FileMissing);
    }
}
