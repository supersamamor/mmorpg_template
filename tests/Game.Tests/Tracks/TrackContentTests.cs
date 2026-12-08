using Game.Content.Loading;
using Game.Content.Validation;
using Game.Content.Validation.Rules;
using Game.Server.World.Tracks;
using Game.Shared.Definitions;
using Game.Shared.Tracks;
using Game.Shared.Vocabulary;
using Game.Tests.World;

namespace Game.Tests.Tracks;

/// <summary>The sample content's DTR track and its daily quests, and what the loader and the validator refuse of a track or a daily quest (T-1016).</summary>
public sealed class TrackContentTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "t1016_" + Guid.NewGuid().ToString("N"));
    private static readonly IValidationRule[] Rules = [new TrackRule(), new QuestRule(), new ReferenceRule()];
    private const string Dtr = "tracks/dtr.yaml";

    public void Dispose()
    {
        if (Directory.Exists(_temp)) Directory.Delete(_temp, recursive: true);
    }

    private void CopyContent()
    {
        var from = Path.Combine(TestGrids.RepoRoot(), "content");
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(_temp, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    private void Edit(string relativeFile, string from, string to)
    {
        var path = Path.Combine(_temp, relativeFile);
        var text = File.ReadAllText(path).Replace("\r\n", "\n");
        text.ShouldContain(from, customMessage: $"test setup: '{from}' not found in {relativeFile}");
        var index = text.IndexOf(from, StringComparison.Ordinal);
        File.WriteAllText(path, text[..index] + to + text[(index + from.Length)..]);
    }

    private List<ValidationIssue> Errors()
    {
        var load = ContentLoader.Load(_temp);
        load.Errors.ShouldBeEmpty("test setup: the edit must still load: " + string.Join("\n", load.Errors));
        return ContentValidator.Validate(load.Database!, _temp, new HashSet<string>(), Rules).Issues.Where(i => i.Severity == ValidationSeverity.Error).ToList();
    }

    // ---- the sample content ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_dtr_has_six_daily_tasks_that_add_up_to_100_and_chests_at_25_50_75_and_100()
    {
        var content = TestGrids.SampleContent;
        var dtr = content.Tracks.All.ShouldHaveSingleItem();

        (dtr.Id, dtr.Name, dtr.PointsName).ShouldBe(("track.dtr", "DTR", "KPI Points"));
        dtr.Entries.Select(e => (e.QuestId, e.Points)).ShouldBe([("quest.dtr_time_in", 25), ("quest.dtr_coffee_run", 25), ("quest.dtr_clear_inbox", 25), ("quest.dtr_upgrade", 10),
            ("quest.dtr_duo_check_in", 5), ("quest.dtr_dungeon_run", 10)]);   // T-1019: the Duo Check-In joined and the upgrade's 25 points were divided; T-1020: the Dungeon Run joined, and they were divided in three
        dtr.Milestones.Select(m => m.Points).ShouldBe([25, 50, 75, 100]);
        TrackRules.MaxPoints(dtr).ShouldBe(100, "every chest is reachable from the six entries");
        dtr.Milestones.ShouldAllBe(m => !string.IsNullOrWhiteSpace(m.Name));
        (dtr.CatchUp!.VoucherName, dtr.CatchUp.VouchersPerWeek, dtr.CatchUp.MaxVouchers).ShouldBe(("PTO Voucher", 2, 2));
        TrackRules.Problems(dtr).ShouldBeEmpty();
        TrackContent.From(content).Rules.All.Select(t => t.Id).ShouldBe(["track.dtr"]);
        foreach (var entry in dtr.Entries)
        {
            var quest = content.Quests.Get(entry.QuestId);
            quest.Reset.ShouldBe(QuestResets.Daily, quest.Id);
            quest.Repeatable.ShouldBeFalse(quest.Id);
            quest.GiverNpcId.ShouldBe("npc.timekeeper", quest.Id);
            quest.Prerequisites.MinBaseLevel.ShouldBe(1, quest.Id + ": a new character can do the whole checklist");
        }
    }

    [Fact]
    public void The_chests_are_modest_and_the_last_one_gives_the_refine_material()
    {
        var content = TestGrids.SampleContent;
        var dtr = content.Tracks.Get("track.dtr");
        var refineMaterial = content.Refine.Levels[0].MaterialItemId;

        dtr.Milestones.Single(m => m.Points == 100).Rewards.OfType<ItemReward>().Select(r => (r.ItemId, r.Count)).ShouldBe([(refineMaterial, 1)]);
        dtr.Milestones.Where(m => m.Points < 100).SelectMany(m => m.Rewards.OfType<ItemReward>()).ShouldAllBe(r => content.Items.Get(r.ItemId).Kind == ItemKind.Consumable);
        dtr.Milestones.Sum(m => m.Rewards.OfType<CurrencyReward>().Sum(r => r.Amount)).ShouldBeLessThanOrEqualTo(150);
        dtr.Milestones.Sum(m => m.Rewards.OfType<ExpReward>().Sum(r => r.Base)).ShouldBeLessThanOrEqualTo(content.Quests.Get("quest.hr_regularization").Rewards.OfType<ExpReward>().Sum(r => r.Base),
            "a day of chests is worth less EXP than one regularization quest");
        dtr.Milestones.SelectMany(m => m.Rewards).ShouldAllBe(r => r is ItemReward || r is CurrencyReward || r is ExpReward);
    }

    [Fact]
    public void The_time_clock_stands_on_the_cell_kept_for_it_and_starts_the_four_tasks_in_one_choice()
    {
        var content = TestGrids.SampleContent;
        var floor = content.Grids["map.office_floor"];
        var clock = floor.Npcs.Single(n => n.NpcId == "npc.timekeeper");

        (clock.Cell.X, clock.Cell.Y, clock.Facing).ShouldBe((21, 29, Directions.S));
        var punch = content.Dialogue.Get(content.Npcs.Get("npc.timekeeper").DialogueId!).Nodes["greet"].Choices
            .Single(c => c.Actions.OfType<StartQuestAction>().Count() > 1);
        punch.Actions.OfType<StartQuestAction>().Select(a => a.QuestId).ShouldBe(content.Tracks.Get("track.dtr").Entries.Select(e => e.QuestId));
        var gate = punch.Conditions.OfType<QuestStateCondition>().ShouldHaveSingleItem();
        (gate.QuestId, gate.State).ShouldBe(("quest.dtr_time_in", QuestStates.Available));
        var reach = content.Quests.Get("quest.dtr_time_in").Steps.Single().Objectives.OfType<ReachObjective>().ShouldHaveSingleItem();
        (reach.MapId, reach.X, reach.Y).ShouldBe(("map.office_floor", 21, 29));
        reach.Radius.ShouldBeGreaterThanOrEqualTo(content.Balance.Dialogue.TalkRange, "wherever the player talks to him from, the punch counts on the spot");
    }

    [Fact]
    public void The_new_texts_fit_the_limits_of_adr_005()
    {
        var content = TestGrids.SampleContent;
        var dtr = content.Tracks.Get("track.dtr");
        foreach (var name in new[] { dtr.Name, dtr.PointsName, dtr.CatchUp!.VoucherName }.Concat(dtr.Milestones.Select(m => m.Name!))
                     .Concat(dtr.Entries.Select(e => content.Quests.Get(e.QuestId).Name)).Append(content.Npcs.Get("npc.timekeeper").Name))
        {
            name.Length.ShouldBeLessThanOrEqualTo(24, name);
            name.Split(' ').ShouldAllBe(word => word.Length <= 15, name);
        }
        foreach (var entry in dtr.Entries)
        {
            var quest = content.Quests.Get(entry.QuestId);
            quest.Description!.Length.ShouldBeLessThanOrEqualTo(66, quest.Id);
            quest.Steps.ShouldAllBe(s => s.Description!.Length <= 65, quest.Id);
        }
        foreach (var node in content.Dialogue.Get("dialogue.timekeeper_intro").Nodes.Values)
        {
            node.Text.Length.ShouldBeLessThanOrEqualTo(158, node.Text);
            node.Choices.ShouldAllBe(c => c.Text.Length <= 39, node.Text);
        }
    }

    // ---- what the loader and the validator refuse ---------------------------------------------------------------------------------------------

    [Fact]
    public void A_track_that_names_an_unknown_quest_is_a_load_error_with_file_and_path()
    {
        CopyContent();
        Edit(Dtr, "quest_id: quest.dtr_coffee_run", "quest_id: quest.dtr_cofee_run");

        var error = Errors().ShouldHaveSingleItem();

        (error.Code, error.Path).ShouldBe((ValidationCodes.RefMissing, "entries[1].quest_id"));
        error.File!.Replace('\\', '/').ShouldEndWith(Dtr);
        error.Message.ShouldContain("quest.dtr_cofee_run");
    }

    [Fact]
    public void A_milestone_that_pays_an_unknown_item_is_a_load_error()
    {
        CopyContent();
        Edit(Dtr, "item_id: item.temper_shard", "item_id: item.temper_shards");

        var error = Errors().ShouldHaveSingleItem();

        (error.Code, error.Path).ShouldBe((ValidationCodes.RefMissing, "milestones[3].rewards[0].item_id"));
    }

    [Fact]
    public void An_entry_whose_quest_does_not_come_back_daily_is_refused()
    {
        CopyContent();
        Edit(Dtr, "quest_id: quest.dtr_upgrade", "quest_id: quest.first_hunt");

        var error = Errors().ShouldHaveSingleItem();

        (error.Code, error.Path).ShouldBe((ValidationCodes.TrackInvalid, "entries[3].quest_id"));
        error.Message.ShouldContain("quest.first_hunt");
        error.File!.Replace('\\', '/').ShouldEndWith(Dtr);
    }

    [Theory]
    [InlineData("- { quest_id: quest.dtr_upgrade, points: 10 }", "- { quest_id: quest.dtr_upgrade, points: 9 }", "milestones[3].points")]   // 99 a day: the chest at 100 is out of reach
    [InlineData("- { quest_id: quest.dtr_upgrade, points: 10 }", "- { quest_id: quest.dtr_upgrade, points: 0 }", "entries[3].points")]
    [InlineData("- { quest_id: quest.dtr_upgrade, points: 10 }", "- { quest_id: quest.dtr_time_in, points: 10 }", "entries[3].quest_id")]
    [InlineData("  - points: 50\n", "  - points: 25\n", "milestones[1].points")]
    [InlineData("vouchers_per_week: 2", "vouchers_per_week: 0", "catch_up.vouchers_per_week")]
    [InlineData("max_vouchers: 2", "max_vouchers: 1", "catch_up.max_vouchers")]
    [InlineData("voucher_name: PTO Voucher", "voucher_name: \"\"", "catch_up.voucher_name")]
    [InlineData("points_name: KPI Points", "points_name: \"\"", "points_name")]
    [InlineData("- { type: currency, amount: 60 }", "- { type: status, status_id: status.busog, duration_ms: 1000 }", "milestones[3].rewards[1].type")]
    public void A_track_that_cannot_be_played_is_refused_at_its_path(string from, string to, string path)
    {
        CopyContent();
        Edit(Dtr, from, to);

        var errors = Errors();

        errors.ShouldContain(e => e.Code == ValidationCodes.TrackInvalid && e.Path == path, string.Join("\n", errors.Select(e => e.Code + " " + e.Path + " " + e.Message)));
        errors.ShouldAllBe(e => e.File!.Replace('\\', '/').EndsWith(Dtr));
    }

    [Fact]
    public void A_misspelt_field_of_a_track_is_the_loaders_error()
    {
        CopyContent();
        Edit(Dtr, "points_name: KPI Points", "point_name: KPI Points");

        var load = ContentLoader.Load(_temp);

        load.Errors.ShouldContain(e => e.Code == "yaml.unknown_key" && e.File.Replace('\\', '/').EndsWith(Dtr));
    }

    [Theory]
    [InlineData("reset: daily", "reset: weekly", "reset")]                       // not a term
    [InlineData("reset: daily", "reset: daily\nrepeatable: true", "reset")]     // either, not both
    public void A_quest_reset_that_makes_no_sense_is_refused(string from, string to, string path)
    {
        CopyContent();
        Edit("quests/dtr_upgrade.yaml", from, to);

        var errors = Errors();

        errors.ShouldContain(e => e.Code == ValidationCodes.QuestInvalid && e.Path == path && e.File!.Replace('\\', '/').EndsWith("quests/dtr_upgrade.yaml"),
            string.Join("\n", errors.Select(e => e.Code + " " + e.Path + " " + e.Message)));
    }

    [Fact]
    public void Nothing_may_wait_on_a_quest_whose_completed_mark_does_not_last()
    {
        CopyContent();
        Edit("quests/gear_up.yaml", "quest_ids: [quest.first_hunt]", "quest_ids: [quest.first_hunt, quest.dtr_time_in]");
        Edit("jobs/human_resources.yaml", "quest_ids: [quest.hr_regularization]", "quest_ids: [quest.hr_regularization, quest.dtr_time_in]");

        var errors = Errors();

        errors.ShouldContain(e => e.Code == ValidationCodes.QuestInvalid && e.Path == "prerequisites.quest_ids[1]" && e.Message.Contains("quest.dtr_time_in"));
        errors.ShouldContain(e => e.Code == ValidationCodes.QuestInvalid && e.Path == "requirements.quest_ids[1]" && e.File!.Replace('\\', '/').EndsWith("jobs/human_resources.yaml"));
    }

    [Fact]
    public void A_refine_objective_needs_a_count_of_at_least_one()
    {
        CopyContent();
        Edit("quests/dtr_upgrade.yaml", "{ type: refine, count: 1 }", "{ type: refine, count: 0 }");

        Errors().ShouldContain(e => e.Code == ValidationCodes.QuestInvalid && e.Path == "steps[0].objectives[0].count");
    }

    [Fact]
    public void The_track_schema_is_generated_from_the_definition()
    {
        var schema = File.ReadAllText(Path.Combine(TestGrids.RepoRoot(), "schemas", "track.schema.json"));
        foreach (var field in new[] { "points_name", "entries", "quest_id", "milestones", "rewards", "catch_up", "voucher_name", "vouchers_per_week", "max_vouchers" })
            schema.ShouldContain("\"" + field + "\"");
        File.ReadAllText(Path.Combine(TestGrids.RepoRoot(), "schemas", "quest.schema.json")).ShouldContain("\"reset\"");
    }
}
