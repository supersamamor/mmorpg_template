using System.Text.Json;
using Game.Content.Loading;
using Game.Content.Validation;
using Game.Shared.Formulas;

namespace Game.Tests.Validation;

/// <summary>
/// One test per rule. Each copies the sample content to a temp folder, breaks exactly one thing with a text edit,
/// and expects the matching issue (code, file, YAML path). The base content is the T-004 sample set.
/// </summary>
public class ValidatorTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "validate_" + Guid.NewGuid().ToString("N"));

    public ValidatorTests() => CopyDir(Path.Combine(RepoRoot(), "content"), _temp);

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

    private static IReadOnlySet<string> RealAssetKeys() =>
        AssetManifest.LoadKeys(AssetManifest.PathFor(Path.Combine(RepoRoot(), "themes"), "default"));

    /// <summary>Replaces <paramref name="from"/> with <paramref name="to"/> once in a content file (line endings normalised); fails if absent.</summary>
    private void Edit(string relativeFile, string from, string to)
    {
        var path = Path.Combine(_temp, relativeFile);
        var text = File.ReadAllText(path).Replace("\r\n", "\n");
        text.ShouldContain(from, customMessage: $"test setup: '{from}' not found in {relativeFile}");
        var index = text.IndexOf(from, StringComparison.Ordinal);
        File.WriteAllText(path, text[..index] + to + text[(index + from.Length)..]);
    }

    private ValidationReport Validate(IReadOnlySet<string>? assetKeys = null, IEnumerable<IValidationRule>? rules = null)
    {
        var load = ContentLoader.Load(_temp);
        load.Errors.ShouldBeEmpty("test setup: the edit must still load: " + string.Join("\n", load.Errors));
        return ContentValidator.Validate(load.Database!, _temp, assetKeys ?? RealAssetKeys(), rules ?? ContentValidator.DefaultRules);
    }

    private static ValidationIssue Single(ValidationReport report, string code)
    {
        var hits = report.Issues.Where(i => i.Code == code).ToList();
        hits.Count.ShouldBe(1, string.Join("\n", report.Issues));
        return hits[0];
    }

    private static void ShouldBe(ValidationIssue issue, string file, string path, ValidationSeverity severity = ValidationSeverity.Error)
    {
        issue.File.ShouldBe(file);
        issue.Path.ShouldBe(path);
        issue.Severity.ShouldBe(severity);
        issue.Line.ShouldBeGreaterThan(0);
        issue.Column.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void Sample_content_has_no_errors()
    {
        var report = Validate();

        report.IsValid.ShouldBeTrue(string.Join("\n", report.Errors));
    }

    // ---- references --------------------------------------------------------------------------------------------

    [Fact]
    public void Renamed_item_in_quest_reward_is_an_error_naming_file_line_and_path()
    {
        Edit("quests/first_hunt.yaml", "item_id: item.healing_draught", "item_id: item.healing_draugth");

        var issue = Single(Validate(), ValidationCodes.RefMissing);

        ShouldBe(issue, "quests/first_hunt.yaml", "rewards[1].item_id");
        issue.Line.ShouldBe(19);
        issue.Message.ShouldContain("did you mean 'item.healing_draught'");
        issue.ToString().ShouldStartWith("quests/first_hunt.yaml:19:");
    }

    [Theory]
    [InlineData("jobs/wanderer.yaml", "skill_id: skill.second_wind", "skill_id: skill.nope", "skills[0].skill_id")]
    [InlineData("jobs/warden.yaml", "quest_ids: [quest.warden_trial]", "quest_ids: [quest.nope]", "requirements.quest_ids[0]")]
    [InlineData("jobs/wanderer.yaml", "job_exp_table_id: exp.job_wanderer", "job_exp_table_id: exp.nope", "job_exp_table_id")]
    [InlineData("jobs/spellbinder.yaml", "parent_job_id: job.wanderer", "parent_job_id: job.nope", "parent_job_id")]
    [InlineData("drops/gel_slime.yaml", "item.gel_glob", "item.nope", "entries[0].item_id")]
    [InlineData("npcs/guide.yaml", "dialogue_id: dialogue.guide_intro", "dialogue_id: dialogue.nope", "dialogue_id")]
    [InlineData("skills/call_seedling.yaml", "monster_id: monster.mossling", "monster_id: monster.nope", "effects[0].monster_id")]
    [InlineData("quests/warden_trial.yaml", "job_ids: [job.wanderer]", "job_ids: [job.nope]", "prerequisites.job_ids[0]")]
    [InlineData("quests/first_hunt.yaml", "monster_id: monster.gel_slime", "monster_id: monster.nope", "steps[0].objectives[0].monster_id")]
    [InlineData("quests/first_hunt.yaml", "giver_npc_id: npc.guide", "giver_npc_id: npc.nope", "giver_npc_id")]
    [InlineData("quests/gear_up.yaml", "map_id: map.starter_meadow", "map_id: map.nope", "steps[2].objectives[0].map_id")]
    [InlineData("quests/gear_up.yaml", "status_id: status.swift", "status_id: status.nope", "rewards[3].status_id")]
    [InlineData("items/iron_blade.yaml", "job_ids: [job.warden]", "job_ids: [job.nope]", "equip.job_ids[0]")]
    [InlineData("monsters/gel_slime.yaml", "drop.tier1_supplies", "drop.nope", "drop_table_ids[1]")]
    [InlineData("dialogue/guide_intro.yaml", "quest_id: quest.first_hunt", "quest_id: quest.nope", "nodes.greet.choices[0].conditions[0].quest_id")]
    public void Dangling_reference_is_reported(string file, string from, string to, string path)
    {
        Edit(file, from, to);

        var issue = Validate().Issues.Single(i => i.Code == ValidationCodes.RefMissing);

        ShouldBe(issue, file, path);
    }

    [Fact]
    public void Monster_ai_skill_must_exist()
    {
        Edit("monsters/gel_slime.yaml", "chase_range: 8", "chase_range: 8\n  skills:\n    - { skill_id: skill.nope, level: 1, chance: 0.1 }");

        ShouldBe(Single(Validate(), ValidationCodes.RefMissing), "monsters/gel_slime.yaml", "ai.skills[0].skill_id");
    }

    [Fact]
    public void Reference_to_an_id_of_another_type_says_so()
    {
        Edit("drops/gel_slime.yaml", "item.gel_glob", "monster.gel_slime");

        Single(Validate(), ValidationCodes.RefMissing).Message.ShouldContain("exists, but is not a item");
    }

    // ---- vocabulary --------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("monsters/gel_slime.yaml", "element: water", "element: aqua", "element")]
    [InlineData("monsters/gel_slime.yaml", "race: formless", "race: blobby", "race")]
    [InlineData("monsters/gel_slime.yaml", "size: small", "size: tiny", "size")]
    [InlineData("monsters/gel_slime.yaml", "luk: 1,", "lucky: 1,", "stats.lucky")]
    [InlineData("items/iron_blade.yaml", "weapon_type: sword_1h", "weapon_type: swordish", "equip.weapon_type")]
    [InlineData("items/iron_blade.yaml", "slots: [weapon]", "slots: [hand]", "equip.slots[0]")]
    [InlineData("items/iron_blade.yaml", "stat: str", "stat: strength", "equip.modifiers[0].stat")]
    [InlineData("skills/call_seedling.yaml", "animation_id: cast", "animation_id: zap", "animation_id")]
    [InlineData("jobs/wanderer.yaml", "weapon_types: [unarmed, dagger]", "weapon_types: [unarmed, lance]", "weapon_types[1]")]
    [InlineData("jobs/spellbinder.yaml", "stat: max_sp", "stat: mana", "stat_bonuses[0].stat")]
    public void Value_outside_the_vocabulary_is_reported(string file, string from, string to, string path)
    {
        Edit(file, from, to);

        var issue = Validate().Issues.Single(i => i.Code == ValidationCodes.VocabUnknown);

        ShouldBe(issue, file, path);
    }

    [Fact]
    public void Unknown_element_in_the_element_table_is_reported_in_that_file()
    {
        Edit("elements.yaml", "\n  fire:\n    neutral: 1", "\n  flame:\n    neutral: 1");

        var issue = Single(Validate(), ValidationCodes.VocabUnknown);

        issue.File.ShouldBe("elements.yaml");
        issue.Path.ShouldBe("multipliers.flame");
        issue.Line.ShouldBeGreaterThan(0);
    }

    // ---- item kind ---------------------------------------------------------------------------------------------

    [Fact]
    public void Item_with_block_for_another_kind_is_reported()
    {
        Edit("items/iron_blade.yaml", "kind: equip", "kind: material");

        ShouldBe(Single(Validate(), ValidationCodes.ItemKindBlock), "items/iron_blade.yaml", "equip");
    }

    [Fact]
    public void Item_missing_the_block_for_its_kind_is_reported()
    {
        Edit("items/healing_draught.yaml", "kind: consumable", "kind: card");

        var issues = Validate().Issues.Where(i => i.Code == ValidationCodes.ItemKindBlock).ToList();

        issues.Select(i => i.Path).OrderBy(p => p).ShouldBe(new[] { "consumable", "kind" });
    }

    // ---- assets ------------------------------------------------------------------------------------------------

    [Fact]
    public void Asset_key_missing_from_the_manifest_is_reported()
    {
        Edit("items/iron_blade.yaml", "icon_asset_key: icon.item.iron_blade", "icon_asset_key: icon.item.nope");

        var issue = Single(Validate(), ValidationCodes.AssetMissing);

        ShouldBe(issue, "items/iron_blade.yaml", "icon_asset_key");
        issue.Message.ShouldContain("icon.item.nope");
    }

    [Fact]
    public void Asset_keys_are_checked_against_the_given_manifest()
    {
        var keys = RealAssetKeys().Where(k => k != "scene.map.starter_meadow").ToHashSet();

        ShouldBe(Single(Validate(keys), ValidationCodes.AssetMissing), "maps/starter_meadow.yaml", "scene_asset_key");
    }

    [Fact]
    public void Empty_required_asset_key_is_reported()
    {
        Edit("maps/starter_meadow.yaml", "scene_asset_key: scene.map.starter_meadow", "scene_asset_key: \"\"");

        ShouldBe(Single(Validate(), ValidationCodes.AssetEmpty), "maps/starter_meadow.yaml", "scene_asset_key");
    }

    [Fact]
    public void Manifest_loading_fails_readably()
    {
        Should.Throw<InvalidDataException>(() => AssetManifest.LoadKeys(Path.Combine(_temp, "nope.json")))
            .Message.ShouldContain("not found");
        var bad = Path.Combine(_temp, "bad.json");
        File.WriteAllText(bad, "{ not json");
        Should.Throw<InvalidDataException>(() => AssetManifest.LoadKeys(bad)).Message.ShouldContain("invalid JSON");
    }

    // ---- skill tree / job chain --------------------------------------------------------------------------------

    [Fact]
    public void Skill_prerequisite_cycle_is_reported()
    {
        Edit("jobs/spellbinder.yaml", "  - skill_id: skill.ember_bolt\n    max_level: 10",
            "  - skill_id: skill.ember_bolt\n    max_level: 10\n    requires:\n      - { skill_id: skill.mana_font, level: 1 }");

        var issue = Single(Validate(), ValidationCodes.SkillCycle);

        ShouldBe(issue, "jobs/spellbinder.yaml", "skills[0]");
        issue.Message.ShouldContain("skill.ember_bolt -> skill.mana_font -> skill.ember_bolt");
    }

    [Fact]
    public void Skill_requiring_itself_is_a_cycle()
    {
        Edit("jobs/warden.yaml", "  - skill_id: skill.iron_guard\n    max_level: 3",
            "  - skill_id: skill.iron_guard\n    max_level: 3\n    requires:\n      - { skill_id: skill.iron_guard, level: 1 }");

        Single(Validate(), ValidationCodes.SkillCycle).Message.ShouldContain("skill.iron_guard -> skill.iron_guard");
    }

    [Fact]
    public void Skill_prerequisite_from_another_jobs_tree_is_reported()
    {
        Edit("jobs/spellbinder.yaml", "skill_id: skill.ember_bolt\n        level: 2", "skill_id: skill.twin_strike\n        level: 2");

        ShouldBe(Single(Validate(), ValidationCodes.SkillPrereqNotInTree), "jobs/spellbinder.yaml", "skills[1].requires[0].skill_id");
    }

    [Fact]
    public void Skill_prerequisite_above_max_level_is_reported()
    {
        Edit("jobs/warden.yaml", "skill_id: skill.twin_strike\n        level: 3", "skill_id: skill.twin_strike\n        level: 9");

        ShouldBe(Single(Validate(), ValidationCodes.SkillPrereqLevel), "jobs/warden.yaml", "skills[1].requires[0].level");
    }

    [Fact]
    public void Job_parent_loop_is_reported()
    {
        Edit("jobs/wanderer.yaml", "parent_job_id: null", "parent_job_id: job.warden");

        var issues = Validate().Issues.Where(i => i.Code == ValidationCodes.JobCycle).ToList();

        issues.Select(i => i.File).OrderBy(f => f).ShouldBe(new[] { "jobs/wanderer.yaml", "jobs/warden.yaml" });
    }

    // ---- dialogue ----------------------------------------------------------------------------------------------

    [Fact]
    public void Dangling_dialogue_choice_target_is_reported()
    {
        Edit("dialogue/guide_intro.yaml", "next: accepted", "next: nowhere");

        ShouldBe(Single(Validate(), ValidationCodes.DialogueDangling), "dialogue/guide_intro.yaml", "nodes.offer_hunt.choices[0].next");
    }

    // ---- shops (T-603) ----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("  - item_id: item.healing_draught\n", "  - item_id: item.healing_draught\n    price: 0\n", "stock[0].price")]
    [InlineData("  - item_id: item.healing_draught\n", "  - item_id: item.healing_draught\n    price: -5\n", "stock[0].price")]
    [InlineData("  - item_id: item.healing_draught\n", "  - item_id: item.healing_draught\n    price: 1000000001\n", "stock[0].price")]
    [InlineData("  - item_id: item.antidote\n", "  - item_id: item.healing_draught\n", "stock[1].item_id")]   // a second Healing Draught row
    [InlineData("  - item_id: item.antidote\n", "  - item_id: item.gel_glob\n", "stock[1].price")]   // a material has no buy_price and the row gives none
    public void A_shop_with_a_bad_price_a_repeated_item_or_an_unpriced_item_is_an_error(string from, string to, string path)
    {
        Edit("shops/meadow_goods.yaml", from, to);

        var issue = Validate().Issues.First(i => i.Code == ValidationCodes.ShopInvalid);

        ShouldBe(issue, "shops/meadow_goods.yaml", path);
    }

    [Fact]
    public void A_shop_that_sells_nothing_or_an_unknown_item_is_an_error()
    {
        File.WriteAllText(Path.Combine(_temp, "shops", "empty.yaml"), "id: shop.empty\nname: Empty\nstock: []\n");
        ShouldBe(Single(Validate(), ValidationCodes.ShopInvalid), "shops/empty.yaml", "stock");

        File.Delete(Path.Combine(_temp, "shops", "empty.yaml"));
        Edit("shops/meadow_goods.yaml", "item.antidote", "item.antidot");
        ShouldBe(Single(Validate(), ValidationCodes.RefMissing), "shops/meadow_goods.yaml", "stock[1].item_id");
    }

    [Fact]
    public void The_shop_service_needs_a_real_shop_and_no_other_service_takes_one()
    {
        Edit("dialogue/merchant_intro.yaml", "shop_id: shop.meadow_goods", "shop_id: shop.nowhere");
        var missing = Single(Validate(), ValidationCodes.RefMissing);
        ShouldBe(missing, "dialogue/merchant_intro.yaml", "nodes.greet.choices[0].actions[0].shop_id");

        Edit("dialogue/merchant_intro.yaml", "            shop_id: shop.nowhere\n", "");
        ShouldBe(Single(Validate(), ValidationCodes.DialogueInvalid), "dialogue/merchant_intro.yaml", "nodes.greet.choices[0].actions[0].shop_id");
    }

    [Fact]
    public void A_refine_service_with_a_shop_id_is_an_error()
    {
        Edit("dialogue/smith_intro.yaml", "service: refine", "service: refine\n            shop_id: shop.meadow_goods");

        ShouldBe(Single(Validate(), ValidationCodes.DialogueInvalid), "dialogue/smith_intro.yaml", "nodes.greet.choices[0].actions[0].shop_id");
    }

    [Fact]
    public void A_buy_limit_below_one_is_an_error()
    {
        Edit("balance.yaml", "max_buy_quantity: 99", "max_buy_quantity: 0");

        Validate().Issues.ShouldContain(i => i.Path == "shop.max_buy_quantity" && i.Severity == ValidationSeverity.Error);
    }

    // ---- quests (T-602) ---------------------------------------------------------------------------------------------

    [Fact]
    public void A_quest_whose_giver_has_no_start_quest_for_it_is_unreachable()
    {
        // Odalys' only start_quest for First Hunt now starts a quest she does not give: First Hunt can no longer be accepted from her.
        Edit("dialogue/guide_intro.yaml", "- type: start_quest\n            quest_id: quest.first_hunt", "- type: start_quest\n            quest_id: quest.warden_trial");

        var issues = Validate().Issues.Where(i => i.Code == ValidationCodes.QuestUnreachable).ToList();

        issues.ShouldContain(i => i.Path == "giver_npc_id" && i.Message.Contains("npc.guide has no dialogue choice"));   // First Hunt
        issues.ShouldContain(i => i.Path == "giver_npc_id" && i.Message.Contains("npc.guide's dialogue starts quest.warden_trial"));   // the Trial, offered by the wrong NPC
    }

    [Fact]
    public void A_turn_in_npc_that_is_not_placed_is_unreachable()
    {
        Edit("quests/warden_trial.yaml", "{ type: talk, npc_id: npc.trainer }", "{ type: talk, npc_id: npc.nobody_placed }");
        File.WriteAllText(Path.Combine(_temp, "npcs", "nobody_placed.yaml"),
            "id: npc.nobody_placed\nname: Nobody\ndialogue_id: dialogue.smith_intro\nmodel_asset_key: model.npc.guide\n");

        var issue = Validate().Issues.Single(i => i.Code == ValidationCodes.QuestUnreachable);

        ShouldBe(issue, "quests/warden_trial.yaml", "steps[2].objectives[0].npc_id");
    }

    [Theory]
    [InlineData("{ type: kill, monster_id: monster.sting_wasp, count: 3 }", "{ type: kill, monster_id: monster.sting_wasp, count: 0 }", "steps[1].objectives[0].count")]
    [InlineData("{ type: level, base_level: 10 }", "{ type: level, base_level: 0 }", "steps[0].objectives[0].base_level")]
    [InlineData("{ type: exp, base: 300, job: 150 }", "{ type: exp, base: -1, job: 150 }", "rewards[0]")]
    [InlineData("prerequisites:\n  min_base_level: 5", "prerequisites:\n  quest_ids: [quest.warden_oath]\n  min_base_level: 5", "prerequisites.quest_ids")]
    public void Quest_values_out_of_range_are_errors(string from, string to, string path)
    {
        Edit("quests/warden_trial.yaml", from, to);

        ShouldBe(Validate().Issues.First(i => i.Code == ValidationCodes.QuestInvalid && i.File == "quests/warden_trial.yaml"), "quests/warden_trial.yaml", path);
    }

    [Fact]
    public void Quest_conditions_are_checked_at_load()
    {
        Edit("dialogue/trainer_intro.yaml", "state: available\n        actions:\n          - type: start_quest\n            quest_id: quest.warden_trial",
            "state: underway\n        actions:\n          - type: start_quest\n            quest_id: quest.warden_trial");
        Edit("dialogue/trainer_intro.yaml", "      - text: Maybe later.", "      - text: Step five.\n        next: null\n        conditions:\n          - { type: quest_step, quest_id: quest.warden_trial, step: 5 }\n      - text: Maybe later.");

        var report = Validate();

        ShouldBe(Single(report, ValidationCodes.VocabUnknown), "dialogue/trainer_intro.yaml", "nodes.greet.choices[0].conditions[0].state");
        ShouldBe(Single(report, ValidationCodes.DialogueInvalid), "dialogue/trainer_intro.yaml", "nodes.greet.choices[5].conditions[0].step");
    }

    [Fact]
    public void Max_active_quests_must_be_at_least_one()
    {
        Edit("balance.yaml", "max_active: 10", "max_active: 0");

        Single(Validate(), ValidationCodes.BalanceRange).Message.ShouldContain("quests.max_active");
    }

    [Fact]
    public void Dangling_dialogue_start_is_reported()
    {
        Edit("dialogue/guide_intro.yaml", "start: greet", "start: hello");

        ShouldBe(Single(Validate(), ValidationCodes.DialogueDangling), "dialogue/guide_intro.yaml", "start");
    }

    [Fact]
    public void Unreachable_dialogue_node_is_a_warning()
    {
        File.AppendAllText(Path.Combine(_temp, "dialogue", "guide_intro.yaml"), "  orphan:\n    text: Nobody gets here.\n    next: null\n");

        var report = Validate();

        ShouldBe(Single(report, ValidationCodes.WarnDialogueUnreachable), "dialogue/guide_intro.yaml", "nodes.orphan", ValidationSeverity.Warning);
        report.IsValid.ShouldBeTrue();
    }

    // ---- dialogue conditions and actions (T-601) -------------------------------------------------------------------------------------

    private void AddChoice(string choiceYaml) =>
        File.AppendAllText(Path.Combine(_temp, "dialogue", "guide_intro.yaml"), "  extra:\n    text: More.\n    choices:\n      - text: Pick\n        next: null\n" + choiceYaml);

    [Theory]
    [InlineData("        conditions:\n          - type: has_item\n            item_id: item.nope\n", "conditions[0].item_id")]
    [InlineData("        conditions:\n          - type: job_is\n            job_id: job.nope\n", "conditions[0].job_id")]
    [InlineData("        conditions:\n          - type: job_is_not\n            job_id: job.nope\n", "conditions[0].job_id")]
    [InlineData("        conditions:\n          - type: has_status\n            status_id: status.nope\n", "conditions[0].status_id")]
    [InlineData("        actions:\n          - type: take_item\n            item_id: item.nope\n", "actions[0].item_id")]
    [InlineData("        actions:\n          - type: give_item\n            item_id: item.nope\n", "actions[0].item_id")]
    [InlineData("        actions:\n          - type: start_quest\n            quest_id: quest.nope\n", "actions[0].quest_id")]
    public void A_dialogue_condition_or_action_naming_something_missing_is_reported(string yaml, string path)
    {
        AddChoice(yaml);

        ShouldBe(Single(Validate(), ValidationCodes.RefMissing), "dialogue/guide_intro.yaml", "nodes.extra.choices[0]." + path);
    }

    [Theory]
    [InlineData("        conditions:\n          - type: base_level\n", "conditions[0]")]
    [InlineData("        conditions:\n          - type: job_level\n            min: 5\n            max: 2\n", "conditions[0]")]
    [InlineData("        conditions:\n          - type: has_item\n            item_id: item.gel_glob\n            quantity: 0\n", "conditions[0].quantity")]
    [InlineData("        actions:\n          - type: give_item\n            item_id: item.gel_glob\n            quantity: 0\n", "actions[0].quantity")]
    [InlineData("        actions:\n          - type: take_item\n            item_id: item.gel_glob\n            quantity: -2\n", "actions[0].quantity")]
    [InlineData("        actions:\n          - type: set_save_point\n            x: 999\n            y: 0\n", "actions[0]")]
    public void Unusable_dialogue_values_are_reported(string yaml, string path)
    {
        AddChoice(yaml);

        ShouldBe(Single(Validate(), ValidationCodes.DialogueInvalid), "dialogue/guide_intro.yaml", "nodes.extra.choices[0]." + path);
    }

    [Fact]
    public void An_unknown_service_is_reported()
    {
        AddChoice("        actions:\n          - type: open_service\n            service: bank\n");

        ShouldBe(Single(Validate(), ValidationCodes.VocabUnknown), "dialogue/guide_intro.yaml", "nodes.extra.choices[0].actions[0].service");
    }

    [Fact]
    public void A_save_point_needs_an_npc_with_the_dialogue_on_a_map()
    {
        AddChoice("        actions:\n          - type: set_save_point\n            x: 12\n            y: 12\n");
        File.WriteAllText(Path.Combine(_temp, "dialogue", "lonely.yaml"),
            "id: dialogue.lonely\nname: Lonely\nstart: a\nnodes:\n  a:\n    text: Hi.\n    choices:\n      - text: Home\n        next: null\n        actions:\n          - type: set_save_point\n            x: 12\n            y: 12\n");

        var issue = Single(Validate(), ValidationCodes.DialogueInvalid);

        issue.File.ShouldBe("dialogue/lonely.yaml");
        issue.Message.ShouldContain("NPC");
    }

    [Fact]
    public void A_dialogue_effect_the_runner_cannot_run_there_is_reported()
    {
        AddChoice("        actions:\n          - type: run_effects\n            effects:\n              - type: knockback\n");

        ShouldBe(Single(Validate(), ValidationCodes.EffectUnsupported), "dialogue/guide_intro.yaml", "nodes.extra.choices[0].actions[0].effects[0]");
    }

    [Fact]
    public void Resets_are_allowed_in_a_service_but_still_not_in_a_skill()
    {
        Validate().Issues.ShouldBeEmpty("the guide's reset choices are services: " + string.Join("\n", Validate().Issues));
        Edit("skills/second_wind.yaml", "effects:\n", "effects:\n  - type: reset_stats\n");

        Validate().Issues.Count(i => i.Code == ValidationCodes.EffectUnsupported).ShouldBe(1);
    }

    [Fact]
    public void The_talk_range_must_be_at_least_one_in_the_balance()
    {
        Edit("balance.yaml", "talk_range: 2", "talk_range: 0");

        ShouldBe(Single(Validate(), ValidationCodes.BalanceRange), "balance.yaml", "dialogue.talk_range");
    }

    // ---- formulas ----------------------------------------------------------------------------------------------

    [Fact]
    public void Unknown_variable_in_item_modifier_is_an_error()
    {
        Edit("items/iron_blade.yaml", "value: \"1\"", "value: \"foo + 1\"");

        var issue = Single(Validate(), FormulaErrorCodes.UnknownVariable);

        ShouldBe(issue, "items/iron_blade.yaml", "equip.modifiers[0].value");
        issue.Message.ShouldContain("foo");
    }

    [Fact]
    public void Syntax_error_in_formulas_yaml_is_reported_on_that_file()
    {
        Edit("formulas.yaml", "physical_damage: max(1,", "physical_damage: max(1,,");

        var issue = Validate().Errors.First(i => i.Path == "physical_damage");

        issue.File.ShouldBe("formulas.yaml");
        issue.Code.ShouldStartWith("formula.");
    }

    // ---- warnings ----------------------------------------------------------------------------------------------

    [Fact]
    public void File_name_that_differs_from_the_id_is_a_warning()
    {
        File.Move(Path.Combine(_temp, "items", "antidote.yaml"), Path.Combine(_temp, "items", "remedy.yaml"));

        var report = Validate();

        ShouldBe(Single(report, ValidationCodes.WarnFileName), "items/remedy.yaml", "id", ValidationSeverity.Warning);
        report.IsValid.ShouldBeTrue();
    }

    [Fact]
    public void Unused_item_is_a_warning()
    {
        Edit("drops/sting_wasp.yaml", "  - { item_id: item.wasp_stinger, chance: 0.45 }\n", "");
        var issue = Single(Validate(), ValidationCodes.WarnUnusedItem);

        issue.Severity.ShouldBe(ValidationSeverity.Warning);
        issue.Message.ShouldContain("item.wasp_stinger");
    }

    [Fact]
    public void Unused_status_is_a_warning()
    {
        Edit("quests/gear_up.yaml", "status_id: status.swift", "status_id: status.poison");
        Edit("items/swift_elixir.yaml", "status.swift", "status.poison");

        Validate().Issues.ShouldContain(i => i.Code == ValidationCodes.WarnUnusedStatus && i.Message.Contains("status.swift"));
    }

    [Fact]
    public void Skill_used_only_by_a_monster_does_not_warn()
    {
        Validate().Issues.ShouldNotContain(i => i.Code == ValidationCodes.WarnSkillNoJob);
    }

    [Fact]
    public void Skill_in_no_job_tree_and_no_monster_is_a_warning()
    {
        Edit("monsters/sting_wasp.yaml", "  skills:\n    - skill_id: skill.venom_sting\n      level: 1\n      chance: 0.25\n", "  skills: []\n");

        var issue = Single(Validate(), ValidationCodes.WarnSkillNoJob);

        issue.Severity.ShouldBe(ValidationSeverity.Warning);
        issue.Message.ShouldContain("skill.venom_sting");
    }

    [Fact]
    public void Monster_no_grid_spawns_is_a_warning()
    {
        foreach (var grid in Directory.GetFiles(Path.Combine(_temp, "maps"), "*.grid.json"))
            File.WriteAllText(grid, File.ReadAllText(grid).Replace("\"monster_id\": \"monster.gel_slime\"", "\"monster_id\": \"monster.mossling\""));

        var issue = Single(Validate(), ValidationCodes.WarnMonsterNotSpawned);

        issue.Severity.ShouldBe(ValidationSeverity.Warning);
        issue.Message.ShouldContain("monster.gel_slime");
    }

    [Fact]
    public void Npc_no_grid_places_is_a_warning()
    {
        foreach (var grid in Directory.GetFiles(Path.Combine(_temp, "maps"), "*.grid.json"))
            File.WriteAllText(grid, File.ReadAllText(grid).Replace("\"npc_id\": \"npc.trainer\"", "\"npc_id\": \"npc.guide\""));

        var issue = Single(Validate(), ValidationCodes.WarnNpcNotPlaced);

        issue.Severity.ShouldBe(ValidationSeverity.Warning);
        issue.Message.ShouldContain("npc.trainer");
    }

    [Theory]
    [InlineData("-100", true)]
    [InlineData("-250", true)]
    [InlineData("-99", false)]
    [InlineData("level * -100", false)]
    public void Percent_modifier_of_minus_100_or_less_is_a_warning(string value, bool warns)
    {
        Edit("items/bone_dirk.yaml", "op: percent, value: \"5\"", $"op: percent, value: \"{value}\"");

        var issues = Validate().Issues.Where(i => i.Code == ValidationCodes.WarnModifierPercentFloor).ToList();

        issues.Count.ShouldBe(warns ? 1 : 0, string.Join("\n", issues));
        if (warns) ShouldBe(issues[0], "items/bone_dirk.yaml", "equip.modifiers[0].value", ValidationSeverity.Warning);
    }

    // ---- plumbing ----------------------------------------------------------------------------------------------

    private sealed class CustomRule : IValidationRule
    {
        public string Name => "custom";

        public void Validate(ValidationContext context) =>
            context.Error("item.antidote", "name", "custom.code", "plugged in");
    }

    private sealed class CrashingRule : IValidationRule
    {
        public string Name => "crashing";

        public void Validate(ValidationContext context) => throw new InvalidOperationException("boom");
    }

    [Fact]
    public void Extra_rules_plug_in_and_report_with_location()
    {
        var report = Validate(rules: ContentValidator.DefaultRules.Append(new CustomRule()));

        var issue = Single(report, "custom.code");
        ShouldBe(issue, "items/antidote.yaml", "name");
        issue.Line.ShouldBe(3);
    }

    // ---- combat stats and damage options (T-1001) ----------------------------------------------------------------

    private const string TwinStrikeMultiplier = "    multiplier: 0.9 + level * 0.1\n";

    [Fact]
    public void The_damage_options_bonus_stats_and_situation_variables_validate()
    {
        Edit("skills/twin_strike.yaml", TwinStrikeMultiplier,
            "    multiplier: (0.9 + level * 0.1) * (1 + clamp(ceil(20 - t_hp_percent), 0, 1)) + distance * 0.1 + carried_weight / 1000 + hp_percent / 1000\n" +
            "    ignore_def: level * 0.1\n    always_crit: true\n    true_damage: false\n");
        Edit("skills/second_wind.yaml", "amount: 20 + level * 15 + int", "amount: (20 + level * 15 + int) * (1 + 0.25 * clamp(ceil(40 - t_hp_percent), 0, 1)) + heal_power");
        Edit("jobs/warden.yaml", "  - stat: vit\n    op: flat\n    value: floor(job_level / 10)",
            "  - stat: vit\n    op: flat\n    value: floor(job_level / 10)\n  - stat: damage_dealt\n    op: flat\n    value: job_level * 0.2\n" +
            "  - stat: skill_range\n    op: flat\n    value: \"1\"");
        Edit("statuses/poison.yaml", "    modifier: { stat: def, op: percent, value: \"-25\" }",
            "    modifier: { stat: def, op: percent, value: \"-25\" }\n  - type: modify_stat\n    modifier: { stat: damage_taken, op: flat, value: \"12 + t_hp_percent * 0\" }");

        Validate().Errors.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("\"1.5\"")]
    [InlineData("\"-0.1\"")]
    [InlineData("2 - 0.5")]        // a constant expression is checked too
    public void A_constant_ignore_def_outside_0_to_1_is_an_error(string value)
    {
        Edit("skills/twin_strike.yaml", TwinStrikeMultiplier, TwinStrikeMultiplier + "    ignore_def: " + value + "\n");

        var issue = Single(Validate(), ValidationCodes.EffectUnsupported);

        ShouldBe(issue, "skills/twin_strike.yaml", "effects[0]");
        issue.Message.ShouldContain("ignore_def");
        issue.Message.ShouldContain("from 0 to 1");
    }

    [Theory]
    [InlineData("\"0\"")]
    [InlineData("\"1\"")]
    [InlineData("level * 5")]      // computed: clamped when it runs
    public void An_ignore_def_within_range_or_computed_is_accepted(string value)
    {
        Edit("skills/twin_strike.yaml", TwinStrikeMultiplier, TwinStrikeMultiplier + "    ignore_def: " + value + "\n");

        Validate().Errors.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("skills/twin_strike.yaml", TwinStrikeMultiplier, "    multiplier: 1 + hp_pct\n", "effects[0].multiplier", "hp_pct")]
    [InlineData("skills/twin_strike.yaml", TwinStrikeMultiplier, TwinStrikeMultiplier + "    ignore_def: pierce * 0.5\n", "effects[0].ignore_def", "pierce")]
    [InlineData("skills/twin_strike.yaml", TwinStrikeMultiplier, "    multiplier: 1 + t_distance\n", "effects[0].multiplier", "t_distance")]
    [InlineData("skills/second_wind.yaml", "amount: 20 + level * 15 + int", "amount: 20 + healing_power", "effects[0].amount", "healing_power")]
    public void An_unknown_name_in_an_effect_formula_is_an_error_with_file_and_path(string file, string from, string to, string path, string name)
    {
        Edit(file, from, to);

        var issue = Single(Validate(), FormulaErrorCodes.UnknownVariable);

        ShouldBe(issue, file, path);
        issue.Message.ShouldContain(name);
    }

    [Theory]
    [InlineData("skills/twin_strike.yaml", "sp_cost: 8 + level", "sp_cost: 8 + level + distance", "sp_cost", "distance")]
    [InlineData("skills/second_wind.yaml", "cooldown_ms: 8000 - level * 500", "cooldown_ms: 8000 - hp_percent", "cooldown_ms", "hp_percent")]
    [InlineData("skills/ember_bolt.yaml", "cast_time_ms: 800 + level * 100", "cast_time_ms: 800 + t_hp_percent", "cast_time_ms", "t_hp_percent")]
    [InlineData("jobs/warden.yaml", "value: floor(job_level / 10)", "value: floor(carried_weight / 10)", "stat_bonuses[1].value", "carried_weight")]
    [InlineData("items/iron_blade.yaml", "value: \"1\"", "value: \"hp_percent\"", "equip.modifiers[0].value", "hp_percent")]
    [InlineData("formulas.yaml", "  hit: base_level + dex + 10", "  hit: base_level + dex + 10 + distance", "derived.hit", "distance")]
    public void A_situation_variable_where_nothing_fills_it_is_an_error_with_file_and_path(string file, string from, string to, string path, string name)
    {
        Edit(file, from, to);

        var issue = Validate().Issues.First(i => i.Code == FormulaErrorCodes.UnknownVariable);

        issue.File.ShouldBe(file);
        issue.Path.ShouldBe(path);
        issue.Message.ShouldContain(name);
    }

    [Fact]
    public void An_unknown_bonus_stat_name_is_reported()
    {
        Edit("jobs/warden.yaml", "  - stat: vit\n", "  - stat: crit_dmg\n");

        ShouldBe(Single(Validate(), ValidationCodes.VocabUnknown), "jobs/warden.yaml", "stat_bonuses[1].stat");
    }

    [Theory]
    [InlineData("    always_crits: true\n", "effects[0].always_crits")]
    [InlineData("    ignore_defence: \"0.5\"\n", "effects[0].ignore_defence")]
    [InlineData("    truedamage: true\n", "effects[0].truedamage")]
    public void A_misspelt_damage_option_is_a_load_error_with_file_and_path(string line, string path)
    {
        Edit("skills/twin_strike.yaml", TwinStrikeMultiplier, TwinStrikeMultiplier + line);

        var error = ContentLoader.Load(_temp).Errors.Single();

        error.File.ShouldBe("skills/twin_strike.yaml");
        error.Path.ShouldBe(path);
        error.Code.ShouldBe(ContentErrorCodes.UnknownKey);
        error.Line.ShouldBeGreaterThan(0);
    }

    // ---- shields, immunity, redirect, cheat death, on_struck (T-1002) ----------------------------------------------

    private const string IronSkinTags = "tags: [buff]\non_apply:\n  - type: modify_stat\n    modifier: { stat: def, op: percent, value: \"30\" }\n";
    private const string SwiftStacks = "max_stacks: 1\n";

    [Fact]
    public void The_damage_intake_fields_of_a_status_validate()
    {
        Edit("statuses/iron_skin.yaml", IronSkinTags,
            "absorb: 200 + level * 80 + int * 2 + t_max_hp * 0.05\nredirect: 0.2 + level * 0.05\nredirect_range: 6\n" +
            "on_lethal:\n  - type: heal\n    amount: max_hp * 0.15\n  - type: remove_status\n    tags: [poison]\nlethal_cooldown_ms: 180000\n" +
            "on_struck:\n  - type: damage\n    magic: true\n    multiplier: 0.3 + level * 0.1\n  - type: apply_status\n    status_id: status.poison\n    duration_ms: \"3000\"\n" +
            "struck_range: 2\n" + IronSkinTags);
        Edit("statuses/swift.yaml", SwiftStacks, SwiftStacks + "immune: true\non_struck:\n  - type: knockback\n    cells: 1\n");

        Validate().Errors.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("absorb: \"0\"\n", "absorb", "at least 1")]
    [InlineData("absorb: 10 - 20\n", "absorb", "at least 1")]
    [InlineData("redirect: \"1.5\"\nredirect_range: 3\n", "redirect", "from 0 to 1")]
    [InlineData("redirect: \"0.5\"\nredirect_range: 0\n", "redirect_range", "at least 1")]
    [InlineData("redirect_range: 4\n", "redirect_range", "without redirect")]
    [InlineData("lethal_cooldown_ms: 180000\n", "lethal_cooldown_ms", "without on_lethal")]
    [InlineData("on_lethal:\n  - type: heal\n    amount: \"10\"\nlethal_cooldown_ms: -5\n", "lethal_cooldown_ms", "negative")]
    [InlineData("on_struck:\n  - type: damage\nstruck_range: 0\n", "struck_range", "at least 1")]
    [InlineData("struck_range: 3\n", "struck_range", "without on_struck")]
    [InlineData("immune: true\nabsorb: \"100\"\n", "absorb", "immune")]
    [InlineData("on_lethal:\n  - type: modify_stat\n    modifier: { stat: def, op: flat, value: \"1\" }\n", "on_lethal[0]", "modify_stat")]
    [InlineData("on_struck:\n  - type: teleport\n", "on_struck[0]", "teleport")]
    [InlineData("on_lethal:\n  - type: apply_status\n    status_id: status.iron_skin\n    duration_ms: \"1000\"\n", "on_lethal[0]", "apply itself")]
    [InlineData("on_struck:\n  - type: area\n    radius: 1\n    effects:\n      - type: apply_status\n        status_id: status.iron_skin\n        duration_ms: \"1000\"\n",
        "on_struck[0].effects[0]", "apply itself")]
    public void An_intake_field_that_cannot_work_is_an_error_with_file_and_path(string lines, string path, string says)
    {
        Edit("statuses/iron_skin.yaml", IronSkinTags, lines + IronSkinTags);

        var issue = Single(Validate(), ValidationCodes.EffectUnsupported);

        ShouldBe(issue, "statuses/iron_skin.yaml", path);
        issue.Message.ShouldContain(says);
    }

    [Fact]
    public void A_status_that_applies_itself_through_another_statuss_on_apply_is_an_error()
    {
        Edit("statuses/iron_skin.yaml", IronSkinTags,
            "on_struck:\n  - type: apply_status\n    status_id: status.swift\n    duration_ms: \"1000\"\n" + IronSkinTags);
        Edit("statuses/swift.yaml", "on_apply:\n", "on_apply:\n  - type: apply_status\n    status_id: status.iron_skin\n    duration_ms: \"1000\"\n");

        var issue = Single(Validate(), ValidationCodes.EffectUnsupported);

        ShouldBe(issue, "statuses/iron_skin.yaml", "on_struck[0].status_id");
        issue.Message.ShouldContain("status.swift");
    }

    [Theory]
    [InlineData("absorb: 100 + shield_power\n", "absorb", "shield_power")]
    [InlineData("redirect: share\nredirect_range: 2\n", "redirect", "share")]
    [InlineData("on_lethal:\n  - type: heal\n    amount: max_health * 0.15\n", "on_lethal[0].amount", "max_health")]
    [InlineData("on_struck:\n  - type: damage\n    multiplier: thorns\n", "on_struck[0].multiplier", "thorns")]
    public void An_unknown_name_in_an_intake_formula_is_an_error_with_file_and_path(string lines, string path, string name)
    {
        Edit("statuses/iron_skin.yaml", IronSkinTags, lines + IronSkinTags);

        var issue = Single(Validate(), FormulaErrorCodes.UnknownVariable);

        ShouldBe(issue, "statuses/iron_skin.yaml", path);
        issue.Message.ShouldContain(name);
    }

    [Fact]
    public void An_unknown_status_in_a_reaction_is_a_missing_reference()
    {
        Edit("statuses/iron_skin.yaml", IronSkinTags,
            "on_struck:\n  - type: apply_status\n    status_id: status.nope\n    duration_ms: \"1000\"\n" + IronSkinTags);

        ShouldBe(Single(Validate(), ValidationCodes.RefMissing), "statuses/iron_skin.yaml", "on_struck[0].status_id");
    }

    // ---- threat and taunt (T-1004): the taunt effect, ai.taunt_resist, the threat stat ---------------------------------

    private const string SlimeChase = "  chase_range: 8\n";
    private const string ShockwaveKnockback = "      - type: knockback\n        cells: 2\n";

    [Fact]
    public void A_taunt_a_taunt_resist_and_a_threat_modifier_validate()
    {
        Edit("skills/twin_strike.yaml", "    hits: 2\n", "    hits: 2\n  - type: taunt\n    duration_ms: 2000 + level * 500\n");
        Edit("skills/shockwave.yaml", ShockwaveKnockback, ShockwaveKnockback + "      - type: taunt\n        duration_ms: \"4000\"\n");   // an AoE taunt
        Edit("monsters/gel_slime.yaml", SlimeChase, SlimeChase + "  taunt_resist: 0.5\n");
        Edit("statuses/iron_skin.yaml", "    modifier: { stat: def, op: percent, value: \"30\" }\n",
            "    modifier: { stat: def, op: percent, value: \"30\" }\n  - type: modify_stat\n    modifier: { stat: threat, op: flat, value: 50 + level * 10 }\n");

        Validate().Errors.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("\"1.5\"")]
    [InlineData("-0.1")]
    public void A_taunt_resist_outside_0_to_1_is_an_error_with_file_and_path(string value)
    {
        Edit("monsters/gel_slime.yaml", SlimeChase, SlimeChase + "  taunt_resist: " + value + "\n");

        var issue = Single(Validate(), ValidationCodes.EffectUnsupported);

        ShouldBe(issue, "monsters/gel_slime.yaml", "ai.taunt_resist");
        issue.Message.ShouldContain("from 0 to 1");
    }

    [Theory]
    [InlineData("skills/second_wind.yaml", "    amount: 20 + level * 15 + int\n", "    amount: 20 + level * 15 + int\n  - type: taunt\n    duration_ms: \"3000\"\n", "effects[1]", "caster itself")]   // a self skill
    [InlineData("skills/cleanse.yaml", CleanseTags, CleanseTags + "  - type: taunt\n    duration_ms: \"3000\"\n", "effects[1]", "own side")]                                                     // a friendly skill
    [InlineData("skills/twin_strike.yaml", "    hits: 2\n", "    hits: 2\n  - type: taunt\n", "effects[1]", "duration_ms")]                                                                   // no duration
    [InlineData("skills/twin_strike.yaml", "    hits: 2\n", "    hits: 2\n  - type: taunt\n    duration_ms: \"0\"\n", "effects[1]", "at least 1")]
    public void A_taunt_that_can_never_work_is_an_error_with_file_and_path(string file, string from, string to, string path, string says)
    {
        Edit(file, from, to);

        var issue = Single(Validate(), ValidationCodes.EffectUnsupported);

        ShouldBe(issue, file, path);
        issue.Message.ShouldContain(says);
    }

    [Fact]
    public void An_unknown_variable_in_a_taunts_duration_is_a_formula_error()
    {
        Edit("skills/twin_strike.yaml", "    hits: 2\n", "    hits: 2\n  - type: taunt\n    duration_ms: 1000 * charisma\n");

        var issue = Validate().Issues.First(i => i.Code == FormulaErrorCodes.UnknownVariable);

        issue.File.ShouldBe("skills/twin_strike.yaml");
        issue.Path.ShouldBe("effects[1].duration_ms");
        issue.Message.ShouldContain("charisma");
    }

    [Theory]
    [InlineData("skills/twin_strike.yaml", "    hits: 2\n", "    hits: 2\n  - type: taunt\n    duration: \"3000\"\n", "effects[1].duration")]
    [InlineData("monsters/gel_slime.yaml", SlimeChase, SlimeChase + "  taunt_resistance: 0.5\n", "ai.taunt_resistance")]
    public void A_misspelt_T1004_field_is_a_load_error_with_file_and_path(string file, string from, string to, string path)
    {
        Edit(file, from, to);

        var error = ContentLoader.Load(_temp).Errors.Single();

        error.File.ShouldBe(file);
        error.Path.ShouldBe(path);
        error.Code.ShouldBe(ContentErrorCodes.UnknownKey);
    }

    // ---- forced movement (T-1005): pull, teleport modes, immovable ------------------------------------------------

    private const string TwinHits = "    hits: 2\n";
    private const string WindHeal = "    amount: 20 + level * 15 + int\n";
    private const string SlimeLevel = "level: 1\n";

    [Fact]
    public void A_pull_the_teleport_modes_and_an_immovable_monster_validate()
    {
        Edit("skills/twin_strike.yaml", TwinHits, TwinHits + "  - type: teleport\n    mode: behind_target\n  - type: pull\n    cells: 3\n");
        Edit("skills/shockwave.yaml", ShockwaveKnockback, "      - type: pull\n        cells: 4\n");                          // a vortex
        Edit("skills/second_wind.yaml", WindHeal, WindHeal + "  - type: teleport\n    mode: away\n    cells: 2\n");         // a backward blink
        Edit("skills/mana_font.yaml", "effects:\n", "effects:\n  - type: teleport\n    mode: away\n    cells: 1\n");      // away from the ground cell
        Edit("monsters/gel_slime.yaml", SlimeLevel, SlimeLevel + "immovable: true\n");

        Validate().Errors.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("skills/twin_strike.yaml", TwinHits, TwinHits + "  - type: pull\n    cells: 0\n", "effects[1]", "at least 1")]
    [InlineData("skills/second_wind.yaml", WindHeal, WindHeal + "  - type: pull\n    cells: 2\n", "effects[1]", "caster itself")]                         // a self skill
    [InlineData("skills/mana_font.yaml", "effects:\n", "effects:\n  - type: pull\n    cells: 2\n", "effects[0]", "inside an area")]                     // a ground skill, outside its area
    [InlineData("skills/second_wind.yaml", WindHeal, WindHeal + "  - type: teleport\n    mode: behind_target\n", "effects[1]", "needs an entity")]        // a self skill
    [InlineData("skills/mana_font.yaml", "effects:\n", "effects:\n  - type: teleport\n    mode: behind_target\n", "effects[0]", "aims at a cell")]      // a ground skill
    [InlineData("skills/twin_strike.yaml", TwinHits, TwinHits + "  - type: teleport\n    mode: behind_target\n    cells: 2\n", "effects[1]", "cells has no meaning")]
    [InlineData("skills/twin_strike.yaml", TwinHits, TwinHits + "  - type: teleport\n    mode: away\n", "effects[1]", "cells of at least 1")]
    [InlineData("skills/twin_strike.yaml", TwinHits, TwinHits + "  - type: teleport\n    mode: away\n    cells: -3\n", "effects[1]", "cells of at least 1")]
    [InlineData("skills/twin_strike.yaml", TwinHits, TwinHits + "  - type: teleport\n    mode: away\n    cells: 2\n    to_save_point: true\n", "effects[1]", "no meaning with it")]
    [InlineData("skills/twin_strike.yaml", TwinHits, TwinHits + "  - type: teleport\n    cells: 2\n", "effects[1]", "without that mode")]
    [InlineData("skills/shockwave.yaml", ShockwaveKnockback, ShockwaveKnockback + "      - type: teleport\n        mode: away\n        cells: 2\n", "effects[0].effects[2]", "only directly in a skill")]
    [InlineData("statuses/iron_skin.yaml", IronSkinTags, "on_struck:\n  - type: teleport\n    mode: away\n    cells: 2\n" + IronSkinTags, "on_struck[0]", "only directly in a skill")]
    public void A_forced_move_that_can_never_work_is_an_error_with_file_and_path(string file, string from, string to, string path, string says)
    {
        Edit(file, from, to);

        var issue = Single(Validate(), ValidationCodes.EffectUnsupported);

        ShouldBe(issue, file, path);
        issue.Message.ShouldContain(says);
    }

    [Fact]
    public void An_unknown_teleport_mode_is_a_vocabulary_error_with_file_and_path()
    {
        Edit("skills/twin_strike.yaml", TwinHits, TwinHits + "  - type: teleport\n    mode: sideways\n");

        var report = Validate();

        var issue = Single(report, ValidationCodes.VocabUnknown);
        ShouldBe(issue, "skills/twin_strike.yaml", "effects[1].mode");
        issue.Message.ShouldContain("behind_target, away");
        report.Issues.ShouldNotContain(i => i.Code == ValidationCodes.EffectUnsupported);   // reported once
    }

    [Theory]
    [InlineData("skills/twin_strike.yaml", TwinHits, TwinHits + "  - type: pull\n    distance: 3\n", "effects[1].distance")]
    [InlineData("skills/twin_strike.yaml", TwinHits, TwinHits + "  - type: teleport\n    modes: away\n", "effects[1].modes")]
    [InlineData("monsters/gel_slime.yaml", SlimeLevel, SlimeLevel + "immoveable: true\n", "immoveable")]
    [InlineData("monsters/gel_slime.yaml", SlimeChase, SlimeChase + "  immovable: true\n", "ai.immovable")]   // it is the monster's own field, not its AI's
    public void A_misspelt_or_misplaced_T1005_field_is_a_load_error_with_file_and_path(string file, string from, string to, string path)
    {
        Edit(file, from, to);

        var error = ContentLoader.Load(_temp).Errors.Single();

        error.File.ShouldBe(file);
        error.Path.ShouldBe(path);
        error.Code.ShouldBe(ContentErrorCodes.UnknownKey);
    }

    [Fact]
    public void Immovable_is_server_only_the_client_bundle_is_the_same_with_and_without_it()
    {
        var loaded = ContentLoader.Load(_temp).Database!;
        var immovable = loaded.Monsters.All.Count(m => m.Immovable);   // the content's own (T-1033: the skywalk's turnstile and escalator)
        var before = Game.Content.ClientExport.ClientBundleExporter.Export(loaded);
        Edit("monsters/gel_slime.yaml", SlimeLevel, SlimeLevel + "immovable: true\n");
        var load = ContentLoader.Load(_temp);
        load.Errors.ShouldBeEmpty();
        load.Database!.Monsters.Get("monster.gel_slime").Immovable.ShouldBeTrue();
        load.Database.Monsters.All.Count(m => m.Immovable).ShouldBe(immovable + 1, "the default is false");

        var after = Game.Content.ClientExport.ClientBundleExporter.Export(load.Database);

        after.Hash.ShouldBe(before.Hash);
        System.Text.Encoding.UTF8.GetString(after.FileBytes).ShouldNotContain("immovable");
    }

    // ---- triggers (T-1006): triggers, reduce_cooldown, damage amount, event variables, the two stats ---------------

    private const string ToughIcon = "icon_asset_key: icon.skill.tough_body\n";   // the last line of a passive skill
    private const string SkinIcon = "icon_asset_key: icon.status.iron_skin\n";    // and of a status
    private const string Heal = "    effects:\n      - type: heal\n        amount: \"5\"\n";

    [Fact]
    public void Triggers_reduce_cooldown_a_fixed_damage_and_the_event_variables_validate()
    {
        Edit("skills/tough_body.yaml", ToughIcon, ToughIcon +
            "triggers:\n" +
            "  - on: damaged\n    target: self\n    cooldown_ms: 500\n    stacks_of: status.iron_skin\n    chance: clamp(1 - stacks, 0, 1)\n" +
            "    effects:\n      - type: apply_status\n        status_id: status.iron_skin\n        duration_ms: \"5000\"\n" +
            "  - on: hit\n    target: other\n    effects:\n      - type: damage\n        amount: event_amount * 0.15\n" +
            "  - on: skill_used\n    target: party\n    chance: \"0.1\"\n    effects:\n      - type: restore_sp\n        amount: event_sp_cost\n      - type: reduce_cooldown\n        percent: 5 * level\n" +
            "  - on: kill\n    target: other\n    effects:\n      - type: area\n        radius: 2\n        effects:\n          - type: damage\n            magic: true\n" +
            "  - on: boss_phase\n    target: party\n    effects:\n      - type: heal\n        amount: t_max_hp * 0.08\n");
        Edit("statuses/iron_skin.yaml", SkinIcon, SkinIcon +
            "triggers:\n  - on: crit\n    effects:\n      - type: reduce_cooldown\n        skill_id: skill.twin_strike\n        ms: \"1000\"\n" +
            "  - on: hit\n    effects:\n      - type: apply_status\n        status_id: status.iron_skin\n        duration_ms: \"5000\"\n");   // it refreshes itself on a new hit: no loop
        Edit("skills/twin_strike.yaml", TwinHits, TwinHits + "  - type: reduce_cooldown\n    ms: 200 * level\n  - type: damage\n    amount: 10 + level\n    leech_hp: \"0.5\"\n");

        var report = Validate();

        report.Errors.ShouldBeEmpty(string.Join("\n", report.Issues));
        var skill = ContentLoader.Load(_temp).Database!.Skills.Get("skill.tough_body");
        skill.Triggers.Count.ShouldBe(5);
        skill.Triggers[0].ShouldBe(skill.Triggers[0] with { On = "damaged", Target = "self", CooldownMs = 500, StacksOf = "status.iron_skin", Chance = "clamp(1 - stacks, 0, 1)" });
        skill.Triggers[4].Chance.ShouldBe("1");   // the defaults: always, no cooldown, on the owner
        skill.Triggers[4].CooldownMs.ShouldBe(0);
        new Game.Shared.Definitions.TriggerDef().Target.ShouldBe("self");
    }

    [Theory]
    [InlineData("on: sneezed\n", "triggers[0].on", "hit, crit, kill, skill_used, status_tick, damaged, interrupted_other, weakness_hit, boss_phase")]
    [InlineData("on: hit\n    target: enemy\n", "triggers[0].target", "self, other, party")]
    public void An_unknown_trigger_event_or_target_is_a_vocabulary_error_with_file_and_path(string fields, string path, string known)
    {
        Edit("skills/tough_body.yaml", ToughIcon, ToughIcon + "triggers:\n  - " + fields + Heal);

        var report = Validate();

        var issue = Single(report, ValidationCodes.VocabUnknown);
        ShouldBe(issue, "skills/tough_body.yaml", path);
        issue.Message.ShouldContain(known);
        report.Issues.ShouldNotContain(i => i.Code == ValidationCodes.EffectUnsupported);   // reported once
    }

    [Theory]
    // the trigger's own fields
    [InlineData("on: hit\n    chance: \"1.5\"\n", null, "triggers[0].chance", "from 0 to 1")]
    [InlineData("on: hit\n    chance: \"0\"\n", null, "triggers[0].chance", "never fires")]
    [InlineData("on: hit\n    cooldown_ms: -1\n", null, "triggers[0].cooldown_ms", "must not be negative")]
    [InlineData("on: hit\n", "    effects: []\n", "triggers[0].effects", "at least one effect")]
    [InlineData("on: hit\n    chance: clamp(stacks, 0, 1)\n", null, "triggers[0].chance", "stacks_of")]
    [InlineData("on: hit\n    stacks_of: status.poison\n", null, "triggers[0].stacks_of", "reads neither")]
    [InlineData("on: kill\n    target: other\n", null, "triggers[0].effects[0]", "is dead")]
    // effects that may not stand in a trigger
    [InlineData("on: hit\n", "    effects:\n      - type: teleport\n", "triggers[0].effects[0]", "only directly in a skill")]
    [InlineData("on: hit\n", "    effects:\n      - type: summon\n        monster_id: monster.gel_slime\n", "triggers[0].effects[0]", "only directly in a skill")]
    [InlineData("on: hit\n", "    effects:\n      - type: modify_stat\n        modifier: { stat: def, op: flat, value: \"1\" }\n", "triggers[0].effects[0]", "only directly in a status's on_apply")]
    [InlineData("on: hit\n", "    effects:\n      - type: reset_skills\n", "triggers[0].effects[0]", "only directly in a consumable")]
    [InlineData("on: hit\n", "    effects:\n      - type: knockback\n        cells: 2\n", "triggers[0].effects[0]", "caster itself")]                    // target self
    [InlineData("on: hit\n    target: party\n", "    effects:\n      - type: pull\n        cells: 2\n", "triggers[0].effects[0]", "caster itself")]   // the owner's own side
    [InlineData("on: hit\n    target: other\n", "    effects:\n      - type: area\n        effects:\n          - type: teleport\n", "triggers[0].effects[0].effects[0]", "only directly in a skill")]
    // a trigger that would fire itself
    [InlineData("on: status_tick\n    target: other\n", "    effects:\n      - type: apply_status\n        status_id: status.poison\n        duration_ms: \"5000\"\n", "triggers[0].effects[0].status_id", "may not fire itself")]
    [InlineData("on: damaged\n", "    effects:\n      - type: apply_status\n        status_id: status.poison\n        duration_ms: \"5000\"\n", "triggers[0].effects[0].status_id", "may not fire itself")]
    [InlineData("on: damaged\n    target: party\n", "    effects:\n      - type: area\n        friendly: true\n        effects:\n          - type: apply_status\n            status_id: status.poison\n            duration_ms: \"5000\"\n", "triggers[0].effects[0].effects[0].status_id", "may not fire itself")]
    // reduce_cooldown and a fixed amount
    [InlineData("on: hit\n", "    effects:\n      - type: reduce_cooldown\n", "triggers[0].effects[0]", "needs ms or percent")]
    [InlineData("on: hit\n", "    effects:\n      - type: reduce_cooldown\n        percent: \"150\"\n", "triggers[0].effects[0]", "from 0 to 100")]
    [InlineData("on: hit\n", "    effects:\n      - type: reduce_cooldown\n        ms: \"-500\"\n", "triggers[0].effects[0]", "must not be below 0")]
    [InlineData("on: hit\n    target: other\n", "    effects:\n      - type: damage\n        amount: \"0\"\n", "triggers[0].effects[0]", "at least 1")]
    [InlineData("on: hit\n    target: other\n", "    effects:\n      - type: damage\n        amount: \"5\"\n        true_damage: true\n", "triggers[0].effects[0]", "true_damage has no meaning beside amount")]
    [InlineData("on: hit\n    target: other\n", "    effects:\n      - type: damage\n        amount: \"5\"\n        multiplier: \"2\"\n", "triggers[0].effects[0]", "multiplier has no meaning beside amount")]
    public void A_trigger_that_can_never_work_is_an_error_with_file_and_path(string fields, string? effects, string path, string says)
    {
        Edit("skills/tough_body.yaml", ToughIcon, ToughIcon + "triggers:\n  - " + fields + (effects ?? Heal));

        var issue = Single(Validate(), ValidationCodes.EffectUnsupported);

        ShouldBe(issue, "skills/tough_body.yaml", path);
        issue.Message.ShouldContain(says);
    }

    [Fact]
    public void A_damaged_trigger_may_put_a_ticking_status_on_the_attacker_and_a_statuss_trigger_is_checked_like_a_skills()
    {
        // The damage of that status is the attacker's problem: it does not come back to the owner.
        Edit("skills/tough_body.yaml", ToughIcon, ToughIcon + "triggers:\n  - on: damaged\n    target: other\n" +
            "    effects:\n      - type: apply_status\n        status_id: status.poison\n        duration_ms: \"5000\"\n");
        Validate().Errors.ShouldBeEmpty();

        Edit("statuses/iron_skin.yaml", SkinIcon, SkinIcon + "triggers:\n  - on: status_tick\n" +
            "    effects:\n      - type: apply_status\n        status_id: status.poison\n        duration_ms: \"5000\"\n");
        var issue = Single(Validate(), ValidationCodes.EffectUnsupported);
        ShouldBe(issue, "statuses/iron_skin.yaml", "triggers[0].effects[0].status_id");
        issue.Message.ShouldContain("status.poison deals damage in its on_tick");
    }

    [Fact]
    public void Triggers_on_a_skill_that_is_not_passive_are_an_error()
    {
        Edit("skills/twin_strike.yaml", "animation_id: attack\n", "animation_id: attack\ntriggers:\n  - on: hit\n" + Heal);

        var issue = Single(Validate(), ValidationCodes.EffectUnsupported);

        ShouldBe(issue, "skills/twin_strike.yaml", "triggers");
        issue.Message.ShouldContain("not passive");
    }

    [Theory]
    [InlineData("skills/twin_strike.yaml", "    multiplier: 0.9 + level * 0.1\n", "    multiplier: 0.9 + event_amount * 0.1\n", "effects[0].multiplier", "event_amount")]   // a skill's own effects
    [InlineData("skills/twin_strike.yaml", "sp_cost: 8 + level\n", "sp_cost: 8 + event_sp_cost\n", "sp_cost", "event_sp_cost")]
    [InlineData("statuses/poison.yaml", "    multiplier: \"0.15\"\n", "    multiplier: event_amount * 0.15\n", "on_tick[0].multiplier", "event_amount")]              // a status's own list
    [InlineData("statuses/iron_skin.yaml", "value: \"30\"", "value: 30 + event_amount", "on_apply[0].modifier.value", "event_amount")]              // also when a trigger applies that status
    [InlineData("formulas.yaml", "(100 + t_def * 3)", "(100 + event_amount * 3)", "physical_damage", "event_amount")]
    public void The_event_variables_are_refused_outside_a_trigger(string file, string from, string to, string path, string variable)
    {
        Edit(file, from, to);

        var issue = Validate().Issues.First(i => i.Code == FormulaErrorCodes.UnknownVariable);

        issue.File.ShouldBe(file);
        issue.Path.ShouldBe(path);
        issue.Message.ShouldContain(variable);
    }

    [Fact]
    public void An_unknown_variable_in_a_triggers_chance_is_a_formula_error_and_missing_ids_are_reference_errors()
    {
        Edit("skills/tough_body.yaml", ToughIcon, ToughIcon + "triggers:\n  - on: hit\n    chance: luck * 0.01\n    stacks_of: status.nope\n" +
            "    effects:\n      - type: reduce_cooldown\n        skill_id: skill.nope\n        ms: \"100\"\n");

        var report = Validate();

        var formula = report.Issues.Single(i => i.Code == FormulaErrorCodes.UnknownVariable);
        formula.Path.ShouldBe("triggers[0].chance");
        formula.Message.ShouldContain("luck");
        report.Issues.Where(i => i.Code == ValidationCodes.RefMissing).Select(i => i.Path).OrderBy(p => p, StringComparer.Ordinal)
            .ShouldBe(["triggers[0].effects[0].skill_id", "triggers[0].stacks_of"]);
    }

    [Theory]
    [InlineData("skills/tough_body.yaml", ToughIcon, ToughIcon + "trigger:\n  - on: hit\n", "trigger")]
    [InlineData("skills/tough_body.yaml", ToughIcon, ToughIcon + "triggers:\n  - when: hit\n", "triggers[0].when")]
    [InlineData("skills/tough_body.yaml", ToughIcon, ToughIcon + "triggers:\n  - on: hit\n    cooldown: 500\n", "triggers[0].cooldown")]
    [InlineData("skills/twin_strike.yaml", TwinHits, TwinHits + "  - type: reduce_cooldown\n    skill: skill.twin_strike\n", "effects[1].skill")]
    [InlineData("skills/twin_strike.yaml", TwinHits, TwinHits + "    fixed: \"5\"\n", "effects[0].fixed")]
    [InlineData("balance.yaml", "party_range: 12\n", "party_range: 12\n  max_per_tick: 3\n", "triggers.max_per_tick")]
    public void A_misspelt_T1006_field_is_a_load_error_with_file_and_path(string file, string from, string to, string path)
    {
        Edit(file, from, to);

        var error = ContentLoader.Load(_temp).Errors.Single();

        error.File.ShouldBe(file);
        error.Path.ShouldBe(path);
        error.Code.ShouldBe(ContentErrorCodes.UnknownKey);
    }

    [Theory]
    [InlineData("max_per_owner_per_tick: 8", "max_per_owner_per_tick: 0", "triggers.max_per_owner_per_tick")]
    [InlineData("max_per_instance_per_tick: 256", "max_per_instance_per_tick: 0", "triggers.max_per_instance_per_tick")]
    [InlineData("max_per_instance_per_tick: 256", "max_per_instance_per_tick: 7", "triggers.max_per_instance_per_tick")]   // below one owner's cap
    [InlineData("party_range: 12", "party_range: -1", "triggers.party_range")]
    [InlineData("cooldown_mod_min: -80", "cooldown_mod_min: -101", "skills.cooldown_mod_min")]   // a cooldown below 0
    [InlineData("cooldown_mod_min: -80", "cooldown_mod_min: 5", "skills.cooldown_mod_min")]
    [InlineData("cooldown_mod_max: 400", "cooldown_mod_max: -1", "skills.cooldown_mod_max")]
    [InlineData("sp_cost_mod_min: -80", "sp_cost_mod_min: -150", "skills.sp_cost_mod_min")]      // a cost below 0
    [InlineData("sp_cost_mod_max: 400", "sp_cost_mod_max: -20", "skills.sp_cost_mod_max")]
    public void The_trigger_caps_and_the_skill_stat_bounds_are_range_checked(string from, string to, string path)
    {
        Edit("balance.yaml", from, to);

        ShouldBe(Single(Validate(), ValidationCodes.BalanceRange), "balance.yaml", path);
    }

    [Fact]
    public void Triggers_are_server_only_the_client_bundle_is_the_same_with_and_without_them()
    {
        var before = Game.Content.ClientExport.ClientBundleExporter.Export(ContentLoader.Load(_temp).Database!);
        Edit("skills/tough_body.yaml", ToughIcon, ToughIcon + "triggers:\n  - on: damaged\n    chance: \"0.3\"\n" + Heal);
        Edit("statuses/iron_skin.yaml", SkinIcon, SkinIcon + "triggers:\n  - on: hit\n    target: other\n    effects:\n      - type: damage\n        amount: event_amount * 0.15\n");
        var load = ContentLoader.Load(_temp);
        load.Errors.ShouldBeEmpty();

        var after = Game.Content.ClientExport.ClientBundleExporter.Export(load.Database!);

        after.Hash.ShouldBe(before.Hash);
        var json = System.Text.Encoding.UTF8.GetString(after.FileBytes);
        json.ShouldNotContain("triggers");
        json.ShouldNotContain("event_amount");
    }

    // ---- auras (T-1007) ---------------------------------------------------------------------------------------------

    private const string StunIcon = "icon_asset_key: icon.status.stun\n";
    private const string PartyAura = "auras:\n  - side: party\n    radius: 6\n    status_id: status.iron_skin\n";

    [Fact]
    public void Auras_on_a_passive_skill_and_on_a_status_validate()
    {
        Edit("skills/tough_body.yaml", ToughIcon, ToughIcon + PartyAura + "  - side: enemies\n    radius: 4\n    status_id: status.poison\n    only_debuffed: true\n");
        Edit("statuses/stun.yaml", StunIcon, StunIcon + "auras:\n  - { side: enemies, radius: 1, status_id: status.poison }\n");   // a status may bear one (a ticking status may be held)

        var report = Validate();

        report.Errors.ShouldBeEmpty(string.Join("\n", report.Issues));
        var db = ContentLoader.Load(_temp).Database!;
        db.Skills.Get("skill.tough_body").Auras.ShouldBe([
            new Game.Shared.Definitions.AuraDef { Side = "party", Radius = 6, StatusId = "status.iron_skin" },
            new Game.Shared.Definitions.AuraDef { Side = "enemies", Radius = 4, StatusId = "status.poison", OnlyDebuffed = true }]);
        db.Statuses.Get("status.stun").Auras.Single().Radius.ShouldBe(1);
    }

    [Fact]
    public void An_unknown_aura_side_is_a_vocabulary_error_with_file_and_path()
    {
        Edit("skills/tough_body.yaml", ToughIcon, ToughIcon + "auras:\n  - side: allies\n    radius: 6\n    status_id: status.iron_skin\n");

        var report = Validate();

        var issue = Single(report, ValidationCodes.VocabUnknown);
        ShouldBe(issue, "skills/tough_body.yaml", "auras[0].side");
        issue.Message.ShouldContain("party, enemies");
        report.Issues.ShouldNotContain(i => i.Code == ValidationCodes.EffectUnsupported);   // reported once
    }

    [Theory]
    // the aura's own fields
    [InlineData("  - side: party\n    radius: 0\n    status_id: status.iron_skin\n", null, "auras[0].radius", "at least 1")]
    [InlineData("  - side: party\n    status_id: status.iron_skin\n", null, "auras[0].radius", "at least 1")]
    [InlineData("  - side: enemies\n    radius: 3\n", null, "auras[0].status_id", "needs a status_id")]
    [InlineData("  - side: party\n    radius: 3\n    status_id: status.iron_skin\n    only_debuffed: true\n", null, "auras[0].only_debuffed", "no meaning on side party")]
    // a status that cannot be held without a timer
    [InlineData("  - side: enemies\n    radius: 3\n    status_id: status.stun\n", "auras:\n  - { side: party, radius: 2, status_id: status.swift }\n", "auras[0].status_id", "may not carry auras itself")]
    [InlineData("  - side: party\n    radius: 3\n    status_id: status.stun\n", "absorb: \"50\"\n", "auras[0].status_id", "absorb pool of status.stun")]
    [InlineData("  - side: enemies\n    radius: 3\n    status_id: status.stun\n", "breaks_on_damage: true\n", "auras[0].status_id", "breaks_on_damage of status.stun")]
    [InlineData("  - side: enemies\n    radius: 3\n    status_id: status.stun\n", "max_stacks: 3\n", "auras[0].status_id", "never stacks")]
    [InlineData("  - side: party\n    radius: 3\n    status_id: status.iron_skin\n  - side: enemies\n    radius: -2\n    status_id: status.poison\n", null, "auras[1].radius", "at least 1")]
    public void An_aura_that_can_never_work_is_an_error_with_file_and_path(string aura, string? stun, string path, string says)
    {
        Edit("skills/tough_body.yaml", ToughIcon, ToughIcon + "auras:\n" + aura);
        if (stun is not null) Edit("statuses/stun.yaml", StunIcon, StunIcon + stun);

        var issue = Single(Validate(), ValidationCodes.EffectUnsupported);

        ShouldBe(issue, "skills/tough_body.yaml", path);
        issue.Message.ShouldContain(says);
    }

    [Fact]
    public void A_status_that_holds_itself_up_or_an_aura_on_a_skill_that_is_not_passive_is_an_error()
    {
        Edit("statuses/stun.yaml", StunIcon, StunIcon + "auras:\n  - { side: enemies, radius: 2, status_id: status.stun }\n");   // a chain of one
        var chain = Single(Validate(), ValidationCodes.EffectUnsupported);
        ShouldBe(chain, "statuses/stun.yaml", "auras[0].status_id");
        chain.Message.ShouldContain("may not carry auras itself");

        Edit("statuses/stun.yaml", "auras:\n  - { side: enemies, radius: 2, status_id: status.stun }\n", string.Empty);
        Edit("skills/twin_strike.yaml", "animation_id: attack\n", "animation_id: attack\n" + PartyAura);
        var active = Single(Validate(), ValidationCodes.EffectUnsupported);
        ShouldBe(active, "skills/twin_strike.yaml", "auras");
        active.Message.ShouldContain("not passive");
    }

    [Fact]
    public void An_unknown_aura_status_is_a_reference_error()
    {
        Edit("skills/tough_body.yaml", ToughIcon, ToughIcon + "auras:\n  - side: party\n    radius: 3\n    status_id: status.nope\n");

        var report = Validate();

        ShouldBe(Single(report, ValidationCodes.RefMissing), "skills/tough_body.yaml", "auras[0].status_id");
        report.Issues.ShouldNotContain(i => i.Code == ValidationCodes.EffectUnsupported);
    }

    [Theory]
    [InlineData("skills/tough_body.yaml", ToughIcon, ToughIcon + "aura:\n  - side: party\n", "aura")]
    [InlineData("skills/tough_body.yaml", ToughIcon, ToughIcon + "auras:\n  - side: party\n    range: 3\n", "auras[0].range")]
    [InlineData("statuses/stun.yaml", StunIcon, StunIcon + "auras:\n  - side: party\n    status: status.swift\n", "auras[0].status")]
    [InlineData("balance.yaml", "refresh_ticks: 5\n", "refresh_ticks: 5\n  refresh_ms: 500\n", "auras.refresh_ms")]
    public void A_misspelt_aura_field_is_a_load_error_with_file_and_path(string file, string from, string to, string path)
    {
        Edit(file, from, to);

        var error = ContentLoader.Load(_temp).Errors.Single();

        error.File.ShouldBe(file);
        error.Path.ShouldBe(path);
        error.Code.ShouldBe(ContentErrorCodes.UnknownKey);
    }

    [Theory]
    [InlineData("refresh_ticks: 5", "refresh_ticks: 0", "auras.refresh_ticks")]
    [InlineData("max_per_bearer: 4", "max_per_bearer: 0", "auras.max_per_bearer")]
    [InlineData("max_targets: 32", "max_targets: -1", "auras.max_targets")]
    public void The_aura_cadence_and_caps_are_range_checked(string from, string to, string path)
    {
        Edit("balance.yaml", from, to);

        ShouldBe(Single(Validate(), ValidationCodes.BalanceRange), "balance.yaml", path);
    }

    [Fact]
    public void Auras_are_server_only_the_client_bundle_gets_only_a_status_s_reach()
    {
        // T-1007 kept auras server only; T-1092 batch b (D-1091: an aura's ring is the server's real square) adds one number to the bearer's status, its reach, so
        // the client can draw the ring. Who it reaches, what it holds and its conditions stay on the server.
        var before = Game.Content.ClientExport.ClientBundleExporter.Export(ContentLoader.Load(_temp).Database!);
        Edit("skills/tough_body.yaml", ToughIcon, ToughIcon + PartyAura);
        Edit("statuses/stun.yaml", StunIcon, StunIcon + "auras:\n  - { side: enemies, radius: 2, status_id: status.poison, only_debuffed: true }\n");
        Edit("balance.yaml", "refresh_ticks: 5", "refresh_ticks: 3");
        var load = ContentLoader.Load(_temp);
        load.Errors.ShouldBeEmpty();
        ContentValidator.Validate(load.Database!, _temp, RealAssetKeys(), ContentValidator.DefaultRules).Errors.ShouldBeEmpty();

        var after = Game.Content.ClientExport.ClientBundleExporter.Export(load.Database!);

        var json = System.Text.Encoding.UTF8.GetString(after.FileBytes);
        const string Stun = "\"vfx\":\"vfx.status.control.stun\"";   // T-1092 batch c: the stun status shows the control family's stun look
        json.ShouldContain(Stun + ",\"aura_radius\":2", Case.Sensitive, "the stun status now holds an aura of radius 2");
        static string Body(string bundle) => bundle.Substring(bundle.IndexOf("\"currency_name\"", StringComparison.Ordinal));   // past the content hash
        Body(json.Replace(Stun + ",\"aura_radius\":2", Stun)).ShouldBe(Body(System.Text.Encoding.UTF8.GetString(before.FileBytes)), "nothing else of an aura reaches the client");
        json.ShouldNotContain("auras");
        json.ShouldNotContain("only_debuffed");
        json.ShouldNotContain("refresh_ticks");
    }

    // ---- ground zones, chains and random picks (T-1008) -----------------------------------------------------------------

    private const string Strike = "effects:\n  - type: damage\n    multiplier: 0.9 + level * 0.1\n    hits: 2\n";                                              // twin_strike: aimed at an enemy
    private const string Font = "effects:\n  - type: area\n    radius: 2\n    friendly: true\n    effects:\n      - type: restore_sp\n        amount: 10 + level * 5\n";   // mana_font: a friendly ground skill
    private const string Hit = "      - type: damage\n";
    private const string Trap = "  - type: zone\n    radius: 1\n    hidden: true\n    arm_delay_ms: 500\n    duration_ms: \"20000\"\n    max_triggers: 1\n    on_enter:\n" +
        "      - type: apply_status\n        status_id: status.stun\n        duration_ms: \"2000\"\n";
    private const string Crate = "  - type: zone\n    side: allies\n    radius: 2\n    duration_ms: 10000 + level * 1000\n    tick_interval_ms: 1000\n    vfx_asset_key: vfx.skill.buff\n" +
        "    on_tick:\n      - type: heal\n        amount: \"5\"\n    on_expire:\n      - type: restore_sp\n        amount: \"10\"\n";
    private const string Lightning = "  - type: chain\n    jumps: 6\n    range: 3\n    falloff: \"0.8\"\n    effects:\n" + Hit;
    private const string Flasks = "  - type: random\n    choices:\n      - weight: 3\n        effects:\n          - type: apply_status\n            status_id: status.poison\n" +
        "            duration_ms: \"5000\"\n      - weight: 1\n        effects:\n          - type: apply_status\n            status_id: status.stun\n            duration_ms: \"1000\"\n";

    [Fact]
    public void A_zone_a_chain_and_a_random_validate_and_load_as_written()
    {
        Edit("skills/twin_strike.yaml", Strike, "effects:\n" + Trap + Lightning + Flasks);
        Edit("skills/mana_font.yaml", Font, "effects:\n" + Crate);

        var report = Validate();

        report.Errors.ShouldBeEmpty(string.Join("\n", report.Issues));
        var db = ContentLoader.Load(_temp).Database!;
        var effects = db.Skills.Get("skill.twin_strike").Effects;
        var trap = effects[0].ShouldBeOfType<Game.Shared.Definitions.ZoneEffect>();
        (trap.Radius, trap.Side, trap.Hidden, trap.ArmDelayMs, trap.DurationMs, trap.MaxTriggers, trap.OnEnter.Count).ShouldBe((1, "enemies", true, 500, "20000", 1, 1));
        var chain = effects[1].ShouldBeOfType<Game.Shared.Definitions.ChainEffect>();
        (chain.Jumps, chain.Range, chain.Falloff, chain.Effects.Count).ShouldBe((6, 3, "0.8", 1));
        var random = effects[2].ShouldBeOfType<Game.Shared.Definitions.RandomEffect>();
        random.Choices.Select(c => (c.Weight, c.Effects.Count)).ShouldBe([(3, 1), (1, 1)]);
        var crate = db.Skills.Get("skill.mana_font").Effects.Single().ShouldBeOfType<Game.Shared.Definitions.ZoneEffect>();
        (crate.Side, crate.TickIntervalMs, crate.VfxAssetKey, crate.OnTick.Count, crate.OnExpire.Count).ShouldBe(("allies", 1000, "vfx.skill.buff", 1, 1));
    }

    [Fact]
    public void An_unknown_zone_side_is_a_vocabulary_error_with_file_and_path()
    {
        Edit("skills/twin_strike.yaml", Strike, "effects:\n" + Trap.Replace("    radius: 1\n", "    radius: 1\n    side: party\n"));

        var report = Validate();

        var issue = Single(report, ValidationCodes.VocabUnknown);
        ShouldBe(issue, "skills/twin_strike.yaml", "effects[0].side");
        issue.Message.ShouldContain("enemies, allies");
        report.Issues.ShouldNotContain(i => i.Code == ValidationCodes.EffectUnsupported);   // reported once
    }

    [Theory]
    // a zone's own fields and where it stands
    [InlineData("skills/twin_strike.yaml", "  - type: zone\n    side: allies\n    radius: 1\n    duration_ms: \"1000\"\n    on_enter:\n      - type: heal\n        amount: \"1\"\n", "effects[0]", "must match the skill's target.friendly (false)")]
    [InlineData("skills/mana_font.yaml", "  - type: zone\n    side: allies\n    radius: 7\n    duration_ms: \"1000\"\n    on_enter:\n      - type: heal\n        amount: \"1\"\n", "effects[0]", "radius 7 is above zones.max_radius (6)")]
    [InlineData("skills/mana_font.yaml", "  - type: zone\n    side: allies\n    radius: 1\n    duration_ms: \"60001\"\n    on_enter:\n      - type: heal\n        amount: \"1\"\n", "effects[0]", "duration_ms 60001 is above zones.max_duration_ms (60000)")]
    [InlineData("skills/mana_font.yaml", "  - type: zone\n    side: allies\n    radius: 1\n    arm_delay_ms: 70000\n    duration_ms: \"1000\"\n    on_enter:\n      - type: heal\n        amount: \"1\"\n", "effects[0]", "arm_delay_ms 70000 is above zones.max_duration_ms")]
    [InlineData("skills/mana_font.yaml", "  - type: zone\n    side: allies\n    radius: 1\n    duration_ms: \"1000\"\n    on_tick:\n      - type: heal\n        amount: \"1\"\n", "effects[0]", "on_tick needs a tick_interval_ms above 0")]
    [InlineData("skills/mana_font.yaml", "  - type: zone\n    side: allies\n    radius: 1\n    duration_ms: \"1000\"\n", "effects[0]", "needs on_enter, on_tick or on_expire")]
    [InlineData("skills/mana_font.yaml", "  - type: zone\n    side: allies\n    radius: 1\n    max_triggers: 0\n    duration_ms: \"1000\"\n    on_enter:\n      - type: heal\n        amount: \"1\"\n", "effects[0]", "max_triggers must be at least 1")]
    [InlineData("skills/mana_font.yaml", "  - type: area\n    radius: 2\n    friendly: true\n    effects:\n      - type: zone\n        side: allies\n        duration_ms: \"1000\"\n        on_enter:\n          - type: heal\n            amount: \"1\"\n", "effects[0].effects[0]", "only directly in a skill's effects")]
    // what a zone's lists may hold
    [InlineData("skills/mana_font.yaml", "  - type: zone\n    side: allies\n    radius: 1\n    duration_ms: \"1000\"\n    on_enter:\n      - type: teleport\n        to_save_point: true\n", "effects[0].on_enter[0]", "only directly in a skill or a consumable")]
    [InlineData("skills/mana_font.yaml", "  - type: zone\n    side: allies\n    radius: 1\n    duration_ms: \"1000\"\n    on_enter:\n      - type: area\n        radius: 1\n        effects:\n          - type: damage\n", "effects[0].on_enter[0]", "must match the zone's side (allies)")]
    [InlineData("skills/mana_font.yaml", "  - type: zone\n    side: allies\n    radius: 1\n    duration_ms: \"1000\"\n    tick_interval_ms: 500\n    on_tick:\n      - type: area\n        radius: 1\n        friendly: true\n        effects:\n          - type: heal\n            amount: \"1\"\n", "effects[0].on_tick[0]", "already run on several entities")]
    [InlineData("skills/mana_font.yaml", "  - type: zone\n    side: allies\n    radius: 1\n    duration_ms: \"1000\"\n    on_expire:\n      - type: chain\n        jumps: 2\n        range: 2\n        effects:\n          - type: heal\n            amount: \"1\"\n", "effects[0].on_expire[0]", "already run on several entities")]
    [InlineData("skills/mana_font.yaml", "  - type: zone\n    side: allies\n    radius: 1\n    duration_ms: \"1000\"\n    on_enter:\n      - type: zone\n        side: allies\n        duration_ms: \"1000\"\n        on_enter:\n          - type: heal\n            amount: \"1\"\n", "effects[0].on_enter[0]", "only directly in a skill's effects")]
    // a chain
    [InlineData("skills/twin_strike.yaml", "  - type: chain\n    jumps: 0\n    range: 3\n    effects:\n      - type: damage\n", "effects[0]", "jumps is how many times the chain jumps")]
    [InlineData("skills/twin_strike.yaml", "  - type: chain\n    jumps: 2\n    effects:\n      - type: damage\n", "effects[0]", "range is how many cells a jump reaches")]
    [InlineData("skills/twin_strike.yaml", "  - type: chain\n    jumps: 2\n    range: 3\n    falloff: \"-1\"\n    effects:\n      - type: damage\n", "effects[0]", "falloff")]
    [InlineData("skills/twin_strike.yaml", "  - type: chain\n    jumps: 2\n    range: 3\n", "effects[0]", "a chain needs at least one effect")]
    [InlineData("skills/twin_strike.yaml", "  - type: chain\n    jumps: 2\n    range: 3\n    effects:\n      - type: chain\n        jumps: 1\n        range: 1\n        effects:\n          - type: damage\n", "effects[0].effects[0]", "already run on several entities")]
    [InlineData("skills/twin_strike.yaml", "  - type: chain\n    jumps: 2\n    range: 3\n    effects:\n      - type: area\n        radius: 1\n        effects:\n          - type: damage\n", "effects[0].effects[0]", "already run on several entities")]
    [InlineData("skills/mana_font.yaml", "  - type: chain\n    jumps: 2\n    range: 3\n    effects:\n      - type: heal\n        amount: \"1\"\n", "effects[0]", "aim the skill at an entity")]
    [InlineData("skills/mana_font.yaml", "  - type: area\n    radius: 2\n    friendly: true\n    effects:\n      - type: chain\n        jumps: 2\n        range: 3\n        effects:\n          - type: heal\n            amount: \"1\"\n", "effects[0].effects[0]", "already run on several entities")]
    // a random
    [InlineData("skills/twin_strike.yaml", "  - type: random\n    choices:\n      - effects:\n          - type: damage\n", "effects[0]", "at least two")]
    [InlineData("skills/twin_strike.yaml", "  - type: random\n    choices:\n      - weight: 0\n        effects:\n          - type: damage\n      - weight: 1\n", "effects[0]", "choices[0].weight must be a whole number from 1 to 1000000, not 0")]
    [InlineData("skills/twin_strike.yaml", "  - type: random\n    choices:\n      - weight: 1\n      - weight: 2\n", "effects[0]", "an effect in at least one choice")]
    [InlineData("skills/twin_strike.yaml", "  - type: random\n    choices:\n      - weight: 1\n      - effects:\n          - type: random\n            choices:\n              - effects:\n                  - type: damage\n              - weight: 2\n", "effects[0].choices[1].effects[0]", "a random inside a random")]
    [InlineData("skills/mana_font.yaml", "  - type: random\n    choices:\n      - weight: 1\n      - effects:\n          - type: restore_sp\n            amount: \"5\"\n", "effects[0].choices[1].effects[0]", "put it inside an area")]
    public void A_zone_a_chain_or_a_random_that_can_never_work_is_an_error_with_file_and_path(string file, string effects, string path, string says)
    {
        Edit(file, file.EndsWith("mana_font.yaml", StringComparison.Ordinal) ? Font : Strike, "effects:\n" + effects);

        var issue = Single(Validate(), ValidationCodes.EffectUnsupported);

        ShouldBe(issue, file, path);
        issue.Message.ShouldContain(says);
    }

    [Fact]
    public void A_zone_in_a_status_is_an_error()
    {
        Edit("statuses/stun.yaml", StunIcon, StunIcon + "tick_interval_ms: 500\non_tick:\n  - type: zone\n    duration_ms: \"1000\"\n    on_enter:\n      - type: damage\n");

        var issue = Single(Validate(), ValidationCodes.EffectUnsupported);

        ShouldBe(issue, "statuses/stun.yaml", "on_tick[0]");
        issue.Message.ShouldContain("only directly in a skill's effects");
    }

    [Theory]
    [InlineData(Trap, "status.stun", "effects[0].on_enter[0].status_id")]
    [InlineData(Flasks, "status.poison", "effects[0].choices[0].effects[0].status_id")]
    [InlineData("  - type: chain\n    jumps: 2\n    range: 3\n    effects:\n      - type: apply_status\n        status_id: status.stun\n        duration_ms: \"1000\"\n", "status.stun", "effects[0].effects[0].status_id")]
    public void A_missing_id_inside_a_zone_a_chain_or_a_random_is_a_reference_error(string effects, string status, string path)
    {
        Edit("skills/twin_strike.yaml", Strike, "effects:\n" + effects.Replace(status, "status.nope"));

        var report = Validate();

        ShouldBe(Single(report, ValidationCodes.RefMissing), "skills/twin_strike.yaml", path);
        report.Issues.ShouldNotContain(i => i.Code == ValidationCodes.EffectUnsupported);
    }

    [Theory]
    [InlineData("  - type: chain\n    jumps: 2\n    range: 3\n    falloff: 1 - luck * 0.1\n    effects:\n      - type: damage\n", "effects[0].falloff", "luck")]
    [InlineData("  - type: chain\n    jumps: 2\n    range: 3\n    effects:\n      - type: damage\n        multiplier: 1 + event_amount\n", "effects[0].effects[0].multiplier", "event_amount")]
    [InlineData("  - type: zone\n    duration_ms: 1000 + hp_percent\n    on_expire:\n      - type: damage\n", "effects[0].duration_ms", "hp_percent")]   // placed without a target or a fight
    [InlineData("  - type: zone\n    duration_ms: \"1000\"\n    on_expire:\n      - type: damage\n        amount: 5 * nonsense\n", "effects[0].on_expire[0].amount", "nonsense")]
    [InlineData("  - type: zone\n    duration_ms: \"1000\"\n    tick_interval_ms: 500\n    on_tick:\n      - type: damage\n        multiplier: event_amount\n", "effects[0].on_tick[0].multiplier", "event_amount")]
    [InlineData("  - type: random\n    choices:\n      - weight: 1\n      - effects:\n          - type: damage\n            ignore_def: 0.1 * nope\n", "effects[0].choices[1].effects[0].ignore_def", "nope")]
    public void A_formula_inside_a_zone_a_chain_or_a_random_is_checked_like_any_effect_formula(string effects, string path, string variable)
    {
        Edit("skills/twin_strike.yaml", Strike, "effects:\n" + effects);

        var issue = Validate().Issues.First(i => i.Code == FormulaErrorCodes.UnknownVariable);

        issue.File.ShouldBe("skills/twin_strike.yaml");
        issue.Path.ShouldBe(path);
        issue.Message.ShouldContain(variable);
    }

    [Fact]
    public void A_zones_vfx_key_must_be_in_the_theme()
    {
        Edit("skills/mana_font.yaml", Font, "effects:\n" + Crate.Replace("vfx.skill.buff", "vfx.zone.nope"));

        ShouldBe(Single(Validate(), ValidationCodes.AssetMissing), "skills/mana_font.yaml", "effects[0].vfx_asset_key");
    }

    [Fact]
    public void A_trigger_that_feeds_itself_through_a_random_pick_is_still_an_error()
    {
        Edit("skills/tough_body.yaml", ToughIcon, ToughIcon + "triggers:\n  - on: status_tick\n    target: other\n    effects:\n      - type: random\n        choices:\n" +
            "          - weight: 1\n          - effects:\n              - type: apply_status\n                status_id: status.poison\n                duration_ms: \"5000\"\n");

        var issue = Single(Validate(), ValidationCodes.EffectUnsupported);

        ShouldBe(issue, "skills/tough_body.yaml", "triggers[0].effects[0].choices[1].effects[0].status_id");
        issue.Message.ShouldContain("a trigger may not fire itself");
    }

    [Theory]
    [InlineData("skills/twin_strike.yaml", Strike, "effects:\n  - type: zone\n    duration_ms: \"1000\"\n    on_leave:\n      - type: damage\n", "effects[0].on_leave")]
    [InlineData("skills/twin_strike.yaml", Strike, "effects:\n  - type: chain\n    jump: 3\n", "effects[0].jump")]
    [InlineData("skills/twin_strike.yaml", Strike, "effects:\n  - type: random\n    choices:\n      - chance: 0.5\n", "effects[0].choices[0].chance")]
    [InlineData("balance.yaml", "max_per_caster: 3\n", "max_per_caster: 3\n  max_zones: 9\n", "zones.max_zones")]
    public void A_misspelt_zone_chain_or_random_field_is_a_load_error_with_file_and_path(string file, string from, string to, string path)
    {
        Edit(file, from, to);

        var error = ContentLoader.Load(_temp).Errors.Single();

        error.File.ShouldBe(file);
        error.Path.ShouldBe(path);
        error.Code.ShouldBe(ContentErrorCodes.UnknownKey);
    }

    [Theory]
    [InlineData("max_per_caster: 3", "max_per_caster: 0", "zones.max_per_caster")]
    [InlineData("max_per_instance: 64", "max_per_instance: 0", "zones.max_per_instance")]
    [InlineData("max_radius: 6", "max_radius: -1", "zones.max_radius")]
    [InlineData("max_duration_ms: 60000", "max_duration_ms: 0", "zones.max_duration_ms")]
    public void The_zone_caps_are_range_checked(string from, string to, string path)
    {
        Edit("balance.yaml", from, to);

        ShouldBe(Single(Validate(), ValidationCodes.BalanceRange), "balance.yaml", path);
    }

    [Fact]
    public void Zones_chains_and_random_picks_are_server_only_the_client_bundle_is_the_same_with_and_without_them()
    {
        var before = Game.Content.ClientExport.ClientBundleExporter.Export(ContentLoader.Load(_temp).Database!);
        Edit("skills/twin_strike.yaml", Strike, Strike + Trap + Lightning + Flasks);   // added to what the skill does: the bundle tells of a skill's first area only
        Edit("skills/mana_font.yaml", Font, Font + Crate);
        Edit("balance.yaml", "max_per_caster: 3", "max_per_caster: 5");
        var load = ContentLoader.Load(_temp);
        load.Errors.ShouldBeEmpty();
        ContentValidator.Validate(load.Database!, _temp, RealAssetKeys(), ContentValidator.DefaultRules).Errors.ShouldBeEmpty();

        var after = Game.Content.ClientExport.ClientBundleExporter.Export(load.Database!);

        after.Hash.ShouldBe(before.Hash);
        var json = System.Text.Encoding.UTF8.GetString(after.FileBytes);
        foreach (var secret in new[] { "on_enter", "on_tick", "on_expire", "max_triggers", "arm_delay", "falloff", "jumps", "max_per_caster" })
            json.ShouldNotContain(secret);
    }

    // ---- status rules (T-1003): breaks_on_damage, interrupt, max_count / debuff, stacks_of, leech -----------------

    private const string CleanseTags = "    tags: [poison]\n";

    [Fact]
    public void The_status_rules_of_T1003_validate()
    {
        Edit("skills/twin_strike.yaml", TwinStrikeMultiplier,
            "    multiplier: (0.9 + level * 0.1) * (1 + t_stacks * 0.5) + stacks * 0\n    stacks_of: status.poison\n" +
            "    leech_hp: 0.1 + level * 0.02\n    leech_sp: \"0.05\"\n");
        Edit("skills/twin_strike.yaml", "    hits: 2\n", "    hits: 2\n  - type: remove_status\n    status_ids: [status.poison]\n  - type: interrupt\n");
        Edit("skills/cleanse.yaml", CleanseTags, CleanseTags + "    debuff: true\n    max_count: 2\n");
        Edit("skills/second_wind.yaml", "amount: 20 + level * 15 + int", "amount: 20 + level * 15 + int + stacks * 10\n    stacks_of: status.swift");
        Edit("statuses/stun.yaml", "prevents_skills: true\n", "prevents_skills: true\nbreaks_on_damage: true\non_apply:\n  - type: interrupt\n");
        Edit("statuses/poison.yaml", "    element: poison\n", "    element: poison\n    leech_hp: \"0.5\"\n  - type: restore_sp\n    amount: 1 + t_stacks\n    stacks_of: status.poison\n");

        Validate().Errors.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("    leech_hp: \"-0.5\"\n", "leech_hp", "below 0")]
    [InlineData("    leech_sp: 1 - 2\n", "leech_sp", "below 0")]
    [InlineData("    stacks_of: status.poison\n", "stacks_of", "no formula")]
    [InlineData("    ignore_def: t_stacks * 0.1\n", "stacks_of", "always be 0")]
    public void A_damage_option_of_T1003_that_cannot_work_is_an_error_with_file_and_path(string line, string names, string says)
    {
        Edit("skills/twin_strike.yaml", TwinStrikeMultiplier, TwinStrikeMultiplier + line);

        var issue = Single(Validate(), ValidationCodes.EffectUnsupported);

        ShouldBe(issue, "skills/twin_strike.yaml", "effects[0]");
        issue.Message.ShouldContain(names);
        issue.Message.ShouldContain(says);
    }

    [Fact]
    public void An_unknown_status_in_stacks_of_is_a_missing_reference()
    {
        Edit("skills/twin_strike.yaml", TwinStrikeMultiplier, "    multiplier: 1 + t_stacks\n    stacks_of: status.nope\n");

        ShouldBe(Single(Validate(), ValidationCodes.RefMissing), "skills/twin_strike.yaml", "effects[0].stacks_of");
    }

    [Fact]
    public void A_max_count_below_1_is_an_error_with_file_and_path()
    {
        Edit("skills/cleanse.yaml", CleanseTags, CleanseTags + "    max_count: 0\n");

        var issue = Single(Validate(), ValidationCodes.EffectUnsupported);

        ShouldBe(issue, "skills/cleanse.yaml", "effects[0]");
        issue.Message.ShouldContain("max_count");
    }

    [Theory]
    [InlineData("  - type: interrupt\n", "effects[1]", "interrupt")]                                   // a self skill: it would interrupt its own caster
    [InlineData("  - type: damage\n    leech_hp: \"0.5\"\n", "effects[1]", "leech_hp")]               // and leech from itself
    public void A_T1003_effect_aimed_at_its_own_caster_is_an_error_with_file_and_path(string effect, string path, string says)
    {
        Edit("skills/second_wind.yaml", "    amount: 20 + level * 15 + int\n", "    amount: 20 + level * 15 + int\n" + effect);

        var issue = Single(Validate(), ValidationCodes.EffectUnsupported);

        ShouldBe(issue, "skills/second_wind.yaml", path);
        issue.Message.ShouldContain(says);
        issue.Message.ShouldContain("caster itself");
    }

    [Fact]
    public void An_immune_status_that_breaks_on_damage_is_an_error_with_file_and_path()
    {
        Edit("statuses/iron_skin.yaml", IronSkinTags, "immune: true\nbreaks_on_damage: true\n" + IronSkinTags);

        var issue = Single(Validate(), ValidationCodes.EffectUnsupported);

        ShouldBe(issue, "statuses/iron_skin.yaml", "breaks_on_damage");
    }

    [Theory]
    [InlineData("skills/twin_strike.yaml", "sp_cost: 8 + level", "sp_cost: 8 + level + t_stacks", "sp_cost", "t_stacks")]
    [InlineData("skills/twin_strike.yaml", "cooldown_ms: \"1500\"", "cooldown_ms: 1500 - stacks", "cooldown_ms", "stacks")]
    [InlineData("skills/twin_strike.yaml", TwinStrikeMultiplier, TwinStrikeMultiplier + "    leech_hp: lifesteal\n", "effects[0].leech_hp", "lifesteal")]
    public void A_stack_variable_where_nothing_fills_it_or_an_unknown_name_in_a_leech_is_a_formula_error(string file, string from, string to, string path, string name)
    {
        Edit(file, from, to);

        var issue = Validate().Issues.First(i => i.Code == FormulaErrorCodes.UnknownVariable);

        issue.File.ShouldBe(file);
        issue.Path.ShouldBe(path);
        issue.Message.ShouldContain(name);
    }

    [Theory]
    [InlineData("skills/twin_strike.yaml", "    hits: 2\n", "    hits: 2\n    leech: \"0.5\"\n", "effects[0].leech")]
    [InlineData("skills/cleanse.yaml", CleanseTags, CleanseTags + "    max: 1\n", "effects[0].max")]
    [InlineData("statuses/iron_skin.yaml", IronSkinTags, "break_on_damage: true\n" + IronSkinTags, "break_on_damage")]
    public void A_misspelt_T1003_field_is_a_load_error_with_file_and_path(string file, string from, string to, string path)
    {
        Edit(file, from, to);

        var error = ContentLoader.Load(_temp).Errors.Single();

        error.File.ShouldBe(file);
        error.Path.ShouldBe(path);
        error.Code.ShouldBe(ContentErrorCodes.UnknownKey);
    }

    [Theory]
    [InlineData("absorbs: \"100\"\n", "absorbs")]
    [InlineData("on_lethal_hit:\n  - type: heal\n", "on_lethal_hit")]
    [InlineData("imune: true\n", "imune")]
    public void A_misspelt_intake_field_is_a_load_error_with_file_and_path(string line, string path)
    {
        Edit("statuses/iron_skin.yaml", IronSkinTags, line + IronSkinTags);

        var error = ContentLoader.Load(_temp).Errors.Single();

        error.File.ShouldBe("statuses/iron_skin.yaml");
        error.Path.ShouldBe(path);
        error.Code.ShouldBe(ContentErrorCodes.UnknownKey);
    }

    [Fact]
    public void Crashing_rule_becomes_an_error_and_does_not_stop_the_others()
    {
        var report = Validate(rules: new IValidationRule[] { new CrashingRule(), new CustomRule() });

        Single(report, ValidationCodes.RuleCrashed).Message.ShouldContain("crashing");
        Single(report, "custom.code");
    }

    [Fact]
    public void Text_output_groups_by_file_and_json_is_parseable()
    {
        Edit("quests/first_hunt.yaml", "item_id: item.healing_draught", "item_id: item.nope");
        var report = Validate();

        var text = ValidationReportFormatter.ToText(report.Issues);
        text.ShouldContain("quests/first_hunt.yaml:19:");
        text.ShouldContain("FAILED: 1 error(s)");
        text.Split('\n').Count(l => l.TrimEnd() == "quests/first_hunt.yaml").ShouldBe(1);

        using var json = JsonDocument.Parse(ValidationReportFormatter.ToJson(report.Issues));
        json.RootElement.GetProperty("valid").GetBoolean().ShouldBeFalse();
        json.RootElement.GetProperty("errors").GetInt32().ShouldBe(1);
        json.RootElement.GetProperty("issues").EnumerateArray()
            .ShouldContain(i => i.GetProperty("code").GetString() == "ref.missing" && i.GetProperty("line").GetInt32() == 19);
    }

    // ---- skill currency cost, shop price and item-effect stats (T-1009) -------------------------------------------------

    private const string WindCost = "sp_cost: 6 + level * 2\n";
    private const string DraughtRow = "  - item_id: item.healing_draught\n";

    [Fact]
    public void A_currency_cost_is_a_formula_of_level_and_the_casters_numbers_and_one_that_reads_the_caster_is_never_in_the_client_bundle()
    {
        // T-1046: a cost that depends on the level alone is display data now (whole numbers by level in the bundle). One that reads the caster, as here,
        // is still left out, so the bundle does not change, and no formula ever goes out.
        var before = Game.Content.ClientExport.ClientBundleExporter.Export(ContentLoader.Load(_temp).Database!);
        Edit("skills/second_wind.yaml", WindCost, WindCost + "currency_cost: 10 * level + luk\n");

        Validate().Issues.ShouldBeEmpty();

        var after = Game.Content.ClientExport.ClientBundleExporter.Export(ContentLoader.Load(_temp).Database!);
        after.Hash.ShouldBe(before.Hash);
        System.Text.Encoding.UTF8.GetString(after.FileBytes).ShouldNotContain("10 * level + luk");
    }

    [Theory]
    [InlineData("currency_cost: 10 * nope\n")]     // a name no formula knows
    [InlineData("currency_cost: 10 * (level\n")]   // not an expression
    public void A_bad_currency_cost_is_an_error_with_file_and_path(string line)
    {
        Edit("skills/second_wind.yaml", WindCost, WindCost + line);

        var issue = Validate().Issues.ShouldHaveSingleItem();

        issue.Code.ShouldStartWith("formula.");
        ShouldBe(issue, "skills/second_wind.yaml", "currency_cost");
    }

    [Theory]
    [InlineData("skills/second_wind.yaml", WindCost, WindCost + "currency_costs: \"5\"\n", "currency_costs")]
    [InlineData("balance.yaml", "max_buy_quantity: 99\n", "max_buy_quantity: 99\n  buy_mod_lowest: -10\n", "shop.buy_mod_lowest")]
    [InlineData("balance.yaml", "pickup_range: 1\n", "pickup_range: 1\n  item_cooldown_min: -10\n", "inventory.item_cooldown_min")]
    public void A_misspelt_T1009_field_is_a_load_error_with_file_and_path(string file, string from, string to, string path)
    {
        Edit(file, from, to);

        var error = ContentLoader.Load(_temp).Errors.Single();

        error.File.ShouldBe(file);
        error.Path.ShouldBe(path);
        error.Code.ShouldBe(ContentErrorCodes.UnknownKey);
    }

    [Theory]
    [InlineData("buy_mod_min: -50", "buy_mod_min: -100", "shop.buy_mod_min")]       // a price of 0
    [InlineData("buy_mod_min: -50", "buy_mod_min: 5", "shop.buy_mod_min")]
    [InlineData("buy_mod_max: 100", "buy_mod_max: -1", "shop.buy_mod_max")]
    [InlineData("buy_mod_max: 100", "buy_mod_max: 901", "shop.buy_mod_max")]
    [InlineData("sell_mod_min: -50", "sell_mod_min: -100", "shop.sell_mod_min")]
    [InlineData("sell_mod_min: -50", "sell_mod_min: 1", "shop.sell_mod_min")]
    [InlineData("sell_mod_max: 50", "sell_mod_max: -5", "shop.sell_mod_max")]
    [InlineData("sell_mod_max: 50", "sell_mod_max: 901", "shop.sell_mod_max")]
    [InlineData("item_cooldown_mod_min: -75", "item_cooldown_mod_min: -101", "inventory.item_cooldown_mod_min")]   // a cooldown below 0
    [InlineData("item_cooldown_mod_min: -75", "item_cooldown_mod_min: 5", "inventory.item_cooldown_mod_min")]
    [InlineData("item_cooldown_mod_max: 300", "item_cooldown_mod_max: -1", "inventory.item_cooldown_mod_max")]
    public void The_shop_price_and_item_cooldown_stat_bounds_are_range_checked(string from, string to, string path)
    {
        Edit("balance.yaml", from, to);

        var report = Validate();

        ShouldBe(Single(report, ValidationCodes.BalanceRange), "balance.yaml", path);
        report.Issues.ShouldNotContain(i => i.Code == ValidationCodes.ShopInvalid);   // one mistake, one error: nothing is priced with bounds that are refused
    }

    [Fact]
    public void A_shop_price_the_strongest_discount_puts_below_the_best_sell_price_is_a_load_error_naming_the_item_and_the_shop()
    {
        Edit("shops/meadow_goods.yaml", DraughtRow, DraughtRow + "    price: 30\n");   // 15 at -50%; a shop pays 12 × 1.5 = 18 for it

        var issue = Single(Validate(), ValidationCodes.ShopInvalid);

        ShouldBe(issue, "shops/meadow_goods.yaml", "stock[0].price");
        issue.Message.ShouldContain("item.healing_draught");
        issue.Message.ShouldContain("shop.meadow_goods");
        issue.Message.ShouldContain("15");
        issue.Message.ShouldContain("18");
    }

    [Fact]
    public void The_arbitrage_guard_passes_a_price_whose_lowest_equals_the_highest_sell_price()
    {
        Edit("shops/meadow_goods.yaml", DraughtRow, DraughtRow + "    price: 36\n");   // 18 against 18: nothing to gain

        Validate().Issues.ShouldBeEmpty();
    }

    [Fact]
    public void An_items_own_prices_are_held_to_the_arbitrage_guard_on_the_stock_row_that_sells_it()
    {
        Edit("items/antidote.yaml", "sell_price: 9", "sell_price: 11");   // bought for 30 → 15 at the bound, sold for 11 → 16

        var issue = Single(Validate(), ValidationCodes.ShopInvalid);

        ShouldBe(issue, "shops/meadow_goods.yaml", "stock[1].item_id");
        issue.Message.ShouldContain("item.antidote");
        issue.Message.ShouldContain("shop.meadow_goods");
    }

    [Fact]
    public void Bounds_too_wide_for_the_content_are_reported_on_every_row_they_break()
    {
        Edit("balance.yaml", "sell_mod_max: 50", "sell_mod_max: 70");   // every item sells for 30% of its price: 51% of it is above the 50% it can be bought for

        var issues = Validate().Issues;

        issues.ShouldNotBeEmpty();
        // T-1071: the Procurement Catalogue's rows too: its gear sells back at 30% like every other piece.
        issues.ShouldAllBe(i => i.Code == ValidationCodes.ShopInvalid
            && (i.File == "shops/meadow_goods.yaml" && i.Message.Contains("shop.meadow_goods") || i.File == "shops/procurement_catalog.yaml" && i.Message.Contains("shop.procurement_catalog")));
        issues.ShouldContain(i => i.File == "shops/meadow_goods.yaml");
        var meadow = issues.Where(i => i.File == "shops/meadow_goods.yaml").ToList();
        meadow.Select(i => i.Path).ShouldContain("stock[3].item_id");       // 120 → 60 to buy, 36 → 61.2 → 61 to sell
        meadow.Select(i => i.Path).ShouldNotContain("stock[0].item_id");    // 40 → 20 to buy, 12 → 20.4 → 20 to sell: the rounding keeps this one even
        issues.ShouldNotContain(i => i.Message.Contains("item.realign_tonic"));   // sell_price 0: a shop does not take it back, so there is nothing to gain
    }

    [Fact]
    public void Without_the_stats_the_guard_is_the_plain_rule_that_a_shop_does_not_sell_below_the_sell_price()
    {
        Edit("balance.yaml", "buy_mod_min: -50", "buy_mod_min: 0");
        Edit("balance.yaml", "sell_mod_max: 50", "sell_mod_max: 0");
        Edit("shops/meadow_goods.yaml", DraughtRow, DraughtRow + "    price: 12\n");

        Validate().Issues.ShouldBeEmpty();   // 12 against 12

        Edit("shops/meadow_goods.yaml", "    price: 12\n", "    price: 11\n");
        ShouldBe(Single(Validate(), ValidationCodes.ShopInvalid), "shops/meadow_goods.yaml", "stock[0].price");
    }

    // ---- phases (T-1018): MonsterDef.phases, ai.skills[].from_phase, MonsterDef.schedule_id ------------------------

    private const string SlimeModel = "model_asset_key: model.monster.gel_slime\n";

    private static string Phases(params string[] entries) => "phases:\n" + string.Concat(entries) + SlimeModel;

    private static string Phase(int at, string skill = "skill.second_wind", int level = 1) =>
        $"  - at_hp_percent: {at}\n    skills:\n      - {{ skill_id: {skill}, level: {level} }}\n";

    [Fact]
    public void Phases_a_from_phase_and_a_schedule_on_a_monster_validate()
    {
        Edit("monsters/gel_slime.yaml", SlimeModel, "schedule_id: schedule.december\n" + Phases(Phase(75), Phase(40, level: 3), "  - at_hp_percent: 10\n"));
        Edit("monsters/sting_wasp.yaml", "      chance: 0.25\n", "      chance: 0.25\n      from_phase: 1\n");
        Edit("monsters/sting_wasp.yaml", "model_asset_key:", "phases:\n  - at_hp_percent: 50\nmodel_asset_key:");

        Validate().Errors.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(0, "from 1 to 99")]
    [InlineData(100, "from 1 to 99")]
    [InlineData(-5, "from 1 to 99")]
    public void A_phase_threshold_outside_1_to_99_is_an_error_with_file_and_path(int at, string says)
    {
        Edit("monsters/gel_slime.yaml", SlimeModel, Phases(Phase(at)));

        var issue = Single(Validate(), ValidationCodes.EffectUnsupported);

        ShouldBe(issue, "monsters/gel_slime.yaml", "phases[0].at_hp_percent");
        issue.Message.ShouldContain(says);
    }

    [Theory]
    [InlineData(50, 50)]
    [InlineData(40, 60)]
    public void Phase_thresholds_that_do_not_descend_are_an_error_on_the_phase_out_of_order(int first, int second)
    {
        Edit("monsters/gel_slime.yaml", SlimeModel, Phases(Phase(first), Phase(second), Phase(10)));

        var issue = Single(Validate(), ValidationCodes.EffectUnsupported);

        ShouldBe(issue, "monsters/gel_slime.yaml", "phases[1].at_hp_percent");
        issue.Message.ShouldContain("highest at_hp_percent to the lowest");
    }

    [Theory]
    [InlineData("skill.twin_strike", 1, "phases[0].skills[0].skill_id", "on its caster")]     // aimed at an entity: a phase has no target to give it
    [InlineData("skill.call_seedling", 1, "phases[0].skills[0].skill_id", "on its caster")]   // a ground skill
    [InlineData("skill.tough_body", 1, "phases[0].skills[0].skill_id", "passive")]
    [InlineData("skill.second_wind", 0, "phases[0].skills[0].level", "max_level")]
    [InlineData("skill.second_wind", 99, "phases[0].skills[0].level", "max_level")]
    public void A_phase_skill_that_cannot_be_used_on_the_monster_itself_is_an_error_with_file_and_path(string skill, int level, string path, string says)
    {
        Edit("monsters/gel_slime.yaml", SlimeModel, Phases(Phase(50, skill, level)));

        var issue = Single(Validate(), ValidationCodes.EffectUnsupported);

        ShouldBe(issue, "monsters/gel_slime.yaml", path);
        issue.Message.ShouldContain(says);
    }

    [Fact]
    public void A_phase_skill_or_a_monster_schedule_that_does_not_exist_is_a_missing_reference()
    {
        Edit("monsters/gel_slime.yaml", SlimeModel, "schedule_id: schedule.never\n" + Phases(Phase(50, "skill.no_such_skill")));

        var issues = Validate().Errors.ToList();

        issues.Select(i => (i.Code, i.Path)).ShouldBe([(ValidationCodes.RefMissing, "phases[0].skills[0].skill_id"), (ValidationCodes.RefMissing, "schedule_id")], ignoreOrder: true);
        issues.ShouldAllBe(i => i.File == "monsters/gel_slime.yaml");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]   // the wasp gets one phase here
    public void A_from_phase_outside_the_monsters_phases_is_an_error_with_file_and_path(int from)
    {
        Edit("monsters/sting_wasp.yaml", "      chance: 0.25\n", $"      chance: 0.25\n      from_phase: {from}\n");
        Edit("monsters/sting_wasp.yaml", "model_asset_key:", "phases:\n  - at_hp_percent: 50\nmodel_asset_key:");

        var issue = Single(Validate(), ValidationCodes.EffectUnsupported);

        ShouldBe(issue, "monsters/sting_wasp.yaml", "ai.skills[0].from_phase");
        issue.Message.ShouldContain("1 phase(s)");
    }

    [Theory]
    [InlineData("monsters/gel_slime.yaml", SlimeModel, "phases:\n  - at_percent: 50\n" + SlimeModel, "phases[0].at_percent")]
    [InlineData("monsters/gel_slime.yaml", SlimeModel, "phases:\n  - at_hp_percent: 50\n    effects: []\n" + SlimeModel, "phases[0].effects")]
    [InlineData("monsters/gel_slime.yaml", SlimeModel, "schedule: schedule.december\n" + SlimeModel, "schedule")]
    public void A_misspelt_T1018_field_is_a_load_error_with_file_and_path(string file, string from, string to, string path)
    {
        Edit(file, from, to);

        var error = ContentLoader.Load(_temp).Errors.Single();

        error.File.ShouldBe(file);
        error.Path.ShouldBe(path);
        error.Code.ShouldBe(ContentErrorCodes.UnknownKey);
    }
}
