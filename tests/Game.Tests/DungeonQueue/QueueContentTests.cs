using Game.Content.Validation;
using Game.Server.World.DungeonQueue;
using Game.Server.World.Instances;
using Game.Shared.DungeonQueue;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Guards;
using Game.Tests.World;

namespace Game.Tests.DungeonQueue;

/// <summary>
/// T-1021 in the sample content: every job's role (the table of ADR-005), the two dungeons' queues and clear rewards, Hazard Pay's numbers, the duo trial
/// as a map of its own behind the pantry's service door; and what the load checks refuse of a role, a queue, a clear reward and a duo's map.
/// </summary>
public sealed class QueueContentTests
{
    private const string AfterHours = "maps/after_hours_floor.yaml", CoffeeBreak = "maps/coffee_break.yaml", Balance = "balance.yaml";

    [Fact]
    public void Every_job_has_the_role_its_skills_give_it()
    {
        TestGrids.SampleContent.Jobs.All.ToDictionary(j => j.Id, j => j.Role).ShouldBe(new Dictionary<string, string>
        {
            ["job.warden"] = JobRoles.Tank,                    // Customer Service: taunts, guards, thick skin
            ["job.company_nurse"] = JobRoles.Healer,           // heals, the tether, the revive
            ["job.project_accountant"] = JobRoles.Support,     // wards on the party
            ["job.project_manager"] = JobRoles.Support,        // the tempo banner, the bottleneck
            ["job.human_resources"] = JobRoles.Support,        // debuffs and the compliance aura
            ["job.business_analyst"] = JobRoles.Support,       // marks where the team should hit
            ["job.sales_marketing"] = JobRoles.Damage,
            ["job.billing_collection"] = JobRoles.Damage,
            ["job.accounts_payable"] = JobRoles.Damage,
            ["job.quality_assurance"] = JobRoles.Damage,
            ["job.procurement"] = JobRoles.Damage,
            ["job.spellbinder"] = JobRoles.Damage,
            ["job.network_engineer"] = JobRoles.Damage,
            ["job.wanderer"] = JobRoles.Damage,                // the Trainee, before a first job
        }, ignoreOrder: true);
    }

    [Fact]
    public void The_two_dungeons_have_a_queue_for_a_tank_a_healer_and_three_of_any_role_and_pay_for_a_clear()
    {
        var content = QueueContent.From(TestGrids.SampleContent);
        content.Dungeons.Select(d => d.MapId).ShouldBe(["map.after_hours_floor", "map.dagsa_underpass"], "in id order; the duo trial has no queue");
        foreach (var dungeon in content.Dungeons)
        {
            dungeon.Queue.Composition.Select(s => (s.Role, s.Count)).ShouldBe([(JobRoles.Tank, 1), (JobRoles.Healer, 1), (QueueSlotRoles.Any, 3)]);
            (dungeon.Size, dungeon.Queue.MinLevel, dungeon.Queue.MaxLevel).ShouldBe((5, 10, 0));
            var map = TestGrids.SampleContent.Maps.Get(dungeon.MapId);
            dungeon.Arrival.ShouldBe(new GridCell(map.Respawn!.X, map.Respawn.Y), "a group arrives where a wipe comes back: the entry room");
            dungeon.Size.ShouldBeLessThanOrEqualTo(map.MaxPlayers);
            dungeon.Size.ShouldBeLessThanOrEqualTo(TestGrids.SampleContent.Balance.Party.MaxMembers, "a group becomes one party");
        }
        TestGrids.SampleContent.Maps.Get("map.after_hours_floor").ClearReward!.Currency.ShouldBe(80);
        TestGrids.SampleContent.Maps.Get("map.dagsa_underpass").ClearReward!.Currency.ShouldBe(100);
        (content.RoleOf("job.warden"), content.RoleOf("job.company_nurse"), content.RoleOf("job.nobody"), content.RoleOf(null)).ShouldBe((JobRoles.Tank, JobRoles.Healer, JobRoles.Damage, JobRoles.Damage));
    }

    [Fact]
    public void Hazard_pay_is_thirty_percent_more_currency_and_drops_under_the_events_cap()
    {
        var balance = TestGrids.SampleContent.Balance;
        var bonus = balance.Queue.ShortRoleBonus!;
        (bonus.Name, bonus.Description).ShouldBe(("Hazard Pay", "Urgent hiring: +30% pay and loot on this run."));
        bonus.Bonuses.Select(b => (b.Kind, b.Percent)).ShouldBe([(BonusKinds.Currency, 30), (BonusKinds.DropRate, 30)]);
        (balance.Queue.ConfirmTimeoutMs, balance.Queue.EnterTimeoutMs).ShouldBe((30_000, 60_000));
        var content = QueueContent.From(TestGrids.SampleContent);
        content.MaxBonusPercent.ShouldBe(balance.Events.MaxBonusPercent);
        content.NewBonus("map.after_hours_floor")!.Cap.ShouldBe(100);
        QueueContent.None.NewBonus("map.x").ShouldBeNull();
    }

    [Fact]
    public void The_duo_trial_is_a_ten_minute_map_of_its_own_behind_the_pantrys_service_door()
    {
        var sample = TestGrids.SampleContent;
        var trial = sample.Maps.Get("map.coffee_break");
        (trial.Instance, trial.MaxPlayers, trial.LifetimeSeconds, trial.Lockout).ShouldBe((MapInstanceModes.Duo, 2, 600, InstanceLockouts.Daily));
        trial.ClearMonsterIds.ShouldBe(["monster.runaway_trolley"]);
        trial.ClearReward!.Currency.ShouldBe(30);
        trial.Queue.ShouldBeNull("a duo walks in together");
        (trial.SceneAssetKey, trial.Name).ShouldBe(("scene.map.coffee_break", "Coffee Break"));
        var rules = InstanceRules.From(trial);
        (rules.ForDuo, rules.ClearCurrency, rules.LifetimeTicks).ShouldBe((true, 30L, 6000L));

        // The door: a warp on the office floor that arrives on the trial's respawn cell; the way out arrives at the trial's exit, in the pantry.
        var door = sample.Grids["map.office_floor"].Warps.Single(w => w.TargetMapId == trial.Id);
        door.TargetCell.ShouldBe(new GridCell(trial.Respawn!.X, trial.Respawn.Y));
        var grid = sample.Grids[trial.Id];
        (grid.Width, grid.Height).ShouldBe((16, 12));
        var wayOut = grid.Warps.ShouldHaveSingleItem();
        (wayOut.TargetMapId, wayOut.TargetCell).ShouldBe((trial.Exit!.MapId, new GridCell(trial.Exit.X, trial.Exit.Y)));
        trial.Exit.MapId.ShouldBe("map.office_floor");
        grid.Spawns.Count(s => s.MonsterId == "monster.runaway_trolley").ShouldBe(1);
        grid.Spawns.Single(s => s.MonsterId == "monster.runaway_trolley").RespawnSeconds.ShouldBeGreaterThan(trial.LifetimeSeconds, "caught once per trial");
        // The daily check-in's entry on the track is the same quest as before: the trial raises what its objective listens to.
        sample.Quests.Get("quest.dtr_duo_check_in").Steps.Single().Description!.ShouldContain("Coffee Break");
    }

    public static TheoryData<string, string, string, string, string, string> BadContent => new()
    {
        { "an unknown job role", "jobs/warden.yaml", "role: tank", "role: carry", ValidationCodes.VocabUnknown, "role" },
        { "an unknown slot role", AfterHours, "{ role: tank, count: 1 }", "{ role: carry, count: 1 }", ValidationCodes.VocabUnknown, "queue.composition[0].role" },
        { "a role listed twice", AfterHours, "{ role: healer, count: 1 }", "{ role: tank, count: 1 }", ValidationCodes.MapRuleInvalid, "queue.composition[1].role" },
        { "a slot for nobody", AfterHours, "{ role: healer, count: 1 }", "{ role: healer, count: 0 }", ValidationCodes.MapRuleInvalid, "queue.composition[1].count" },
        { "a group larger than the map holds", AfterHours, "{ role: any, count: 3 }", "{ role: any, count: 4 }", ValidationCodes.MapRuleInvalid, "queue.composition" },
        { "a level below the first", AfterHours, "min_level: 10", "min_level: 0", ValidationCodes.MapRuleInvalid, "queue.min_level" },
        { "an upper level below the lower", AfterHours, "min_level: 10", "min_level: 10\n  max_level: 5", ValidationCodes.MapRuleInvalid, "queue.max_level" },
        { "a queue on a shared map", "maps/skywalk.yaml", "respawn:", "queue:\n  composition:\n    - { role: any, count: 2 }\nrespawn:", ValidationCodes.MapRuleInvalid, "queue" },
        { "a clear reward on a shared map", "maps/skywalk.yaml", "respawn:", "clear_reward:\n  currency: 5\nrespawn:", ValidationCodes.MapRuleInvalid, "clear_reward" },
        { "a clear reward of nothing", AfterHours, "currency: 80", "currency: 0", ValidationCodes.MapRuleInvalid, "clear_reward.currency" },
        { "a clear reward with nothing to clear", CoffeeBreak, "clear_monster_ids: [monster.runaway_trolley]\n", "", ValidationCodes.MapRuleInvalid, "clear_reward" },
        { "a duo's map for three", CoffeeBreak, "max_players: 2", "max_players: 3", ValidationCodes.MapRuleInvalid, "max_players" },
        { "a queue on a duo's map", CoffeeBreak, "lockout: daily", "lockout: daily\nqueue:\n  composition:\n    - { role: any, count: 2 }", ValidationCodes.MapRuleInvalid, "queue" },
        { "a confirm time too short to read", Balance, "confirm_timeout_ms: 30000", "confirm_timeout_ms: 10", ValidationCodes.BalanceRange, "queue.confirm_timeout_ms" },
        { "an enter time out of range", Balance, "enter_timeout_ms: 60000", "enter_timeout_ms: 1", ValidationCodes.BalanceRange, "queue.enter_timeout_ms" },
        { "a bonus on something a run does not pay", Balance, "- { kind: drop_rate, percent: 30 }", "- { kind: exp, percent: 30 }", ValidationCodes.BalanceRange, "queue.short_role_bonus.bonuses[1].kind" },
        { "a bonus of nothing", Balance, "- { kind: drop_rate, percent: 30 }", "- { kind: drop_rate, percent: 0 }", ValidationCodes.BalanceRange, "queue.short_role_bonus.bonuses[1].percent" },
        { "a bonus without a name", Balance, "    name: Hazard Pay\n", "    name: \"\"\n", ValidationCodes.BalanceRange, "queue.short_role_bonus.name" },
    };

    [Theory]
    [MemberData(nameof(BadContent))]
    public void What_a_role_a_queue_a_reward_or_a_duos_map_gets_wrong_is_an_error_at_load_with_its_file_and_path(string what, string file, string from, string to, string code, string path)
    {
        using var temp = new GuardTempContent();
        temp.Edit(file, from, to);
        var issue = temp.Validate().Issues.Where(i => i.Severity == ValidationSeverity.Error && i.Code == code && i.Path == path).ToList();
        issue.Count.ShouldBe(1, what);
        issue[0].File.ShouldBe(file, what);
    }

    [Fact]
    public void A_job_without_a_role_is_a_damage_dealer_and_the_sample_content_has_no_issue()
    {
        using var temp = new GuardTempContent();
        temp.Edit("jobs/wanderer.yaml", "role: damage\n", "");
        var result = temp.Validate();
        result.Issues.Where(i => i.Severity == ValidationSeverity.Error).ShouldBeEmpty();
        new Game.Shared.Definitions.JobDef().Role.ShouldBe(JobRoles.Damage);
        QueueRules.ShortRoleBonusKinds.Ordered.ShouldBe([BonusKinds.Currency, BonusKinds.DropRate]);
    }
}
