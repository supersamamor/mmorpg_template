using Game.Content.Loading;
using Game.Content.Themes;
using Game.Content.Validation;
using Game.Server.World.Duo;
using Game.Server.World.Saving;
using Game.Server.Persistence;
using Game.Shared.Definitions;
using Game.Shared.Duo;
using Game.Shared.Effects;
using Game.Shared.Quests;
using Game.Shared.Vocabulary;
using Game.Tests.Saving;
using Game.Tests.World;

namespace Game.Tests.Duo;

/// <summary>
/// T-1019's content and what is saved for it: the sample's <c>duo</c> section as the brief asks (a closed card, levels that unlock the status, the teleport and the
/// revive, nothing shared), the load checks of the section with file and path, where the <c>revive</c> effect may stand, the <c>duo_check_in</c> objective, and the
/// maps a character has reached through a save and from a save that never had them.
/// </summary>
public sealed class DuoContentTests : IDisposable
{
    private const string Balance = "balance.yaml";

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "duo_" + Guid.NewGuid().ToString("N"));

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

    /// <summary>The issues of the sample content with <paramref name="from"/> replaced by <paramref name="to"/> once in <paramref name="file"/>.</summary>
    private List<ValidationIssue> Errors(string file, string from, string to)
    {
        var content = Path.Combine(RepoRoot(), "content");
        foreach (var source in Directory.GetFiles(content, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(_temp, Path.GetRelativePath(content, source));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, overwrite: true);
        }
        var path = Path.Combine(_temp, file);
        var text = File.ReadAllText(path).Replace("\r\n", "\n");
        text.ShouldContain(from, customMessage: $"test setup: '{from}' not found in {file}");
        var index = text.IndexOf(from, StringComparison.Ordinal);
        File.WriteAllText(path, text[..index] + to + text[(index + from.Length)..]);
        var load = ContentLoader.Load(_temp);
        load.Errors.ShouldBeEmpty("test setup: the edit must still load: " + string.Join("\n", load.Errors));
        var keys = AssetManifest.LoadKeys(AssetManifest.PathFor(Path.Combine(RepoRoot(), "themes"), "default"));
        return ContentValidator.Validate(load.Database!, _temp, keys, ContentValidator.DefaultRules).Issues.Where(i => i.Severity == ValidationSeverity.Error).ToList();
    }

    // ---- the sample ----

    [Fact]
    public void The_sample_duo_is_a_closed_card_four_levels_and_three_unlocks()
    {
        var content = TestGrids.SampleContent;
        var duo = content.Balance.Duo;
        DuoRules.Problems(duo).ShouldBeEmpty();
        (duo.Playstyles.Count, duo.Shifts.Count, duo.Voices.Count, duo.Tags.Count, duo.MaxTags).ShouldBe((5, 5, 3, 9, 3));
        duo.Voices.Select(v => v.Id).ShouldBe(["voice.yes", "voice.sometimes", "voice.no"], "the brief: yes, no, sometimes");
        duo.Levels.Select(l => (l.Affinity, l.Name)).ShouldBe([(0L, "Seatmates"), (200L, "Lunch Buddies"), (600L, "Carpool Crew"), (1400L, "Work Besties")]);
        (duo.Affinity.PerKill, duo.Affinity.CheckIn, duo.Affinity.DailyCap).ShouldBe((2, 40, 120));
        (duo.Range, duo.AskTimeoutMs, duo.RebondCooldownMs, duo.DiscoverPageSize).ShouldBe((12, 30_000, 3_600_000L, 6));
        (duo.ExpStatus!.Level, duo.ExpStatus.StatusId).ShouldBe((2, "status.duo_tandem"));
        (duo.Teleport!.Level, duo.Teleport.Name, duo.Teleport.CooldownMs).ShouldBe((3, "Sabay Uwi", 600_000L));
        (duo.Revive!.Level, duo.Revive.SkillId, duo.Revive.CooldownMs).ShouldBe((4, "skill.duo_revive", 900_000L));

        // Golden: the shared-EXP status is small (5% through exp_gain) and the revive leaves its target at 30% HP from 3 cells.
        var tandem = content.Statuses.Get("status.duo_tandem");
        var modifier = tandem.OnApply.OfType<ModifyStatEffect>().ShouldHaveSingleItem().Modifier;
        (modifier.Stat, modifier.Op, modifier.Value, tandem.Debuff).ShouldBe((DerivedStats.ExpGain, ModifierOp.Flat, "5", false));
        EffectSupport.CheckHeld(tandem).ShouldBeNull();
        var revive = content.Skills.Get("skill.duo_revive");
        (revive.Target.Range, revive.Target.Friendly, revive.Target.Ground, revive.Passive).ShouldBe((3, true, false, false));
        revive.Effects.OfType<ReviveEffect>().ShouldHaveSingleItem().HpPercent.ShouldBe(30);
        content.Jobs.All.SelectMany(j => j.Skills).ShouldNotContain(s => s.SkillId == revive.Id, "nobody learns it: only a bond's level gives it");

        var built = DuoContent.From(content);
        (built.ExpStatusName, built.ReviveName, built.ReviveRange).ShouldBe(("Tandem", "Duo Revive", 3));
        DuoContent.None.Balance.Levels.ShouldBeEmpty();
    }

    [Fact]
    public void A_full_day_at_the_cap_is_half_as_much_again_during_the_side_hustle_surge()
    {
        var content = TestGrids.SampleContent;
        var bonus = content.LiveEvents.Get("event.side_hustle_surge").Bonuses.Single(b => b.Kind == BonusKinds.Affinity).Percent;
        bonus.ShouldBe(50);
        var state = new DuoAffinity();
        DuoRules.CheckIn(content.Balance.Duo, state, 1, bonus, out var checkIn).ShouldBeTrue();
        checkIn.ShouldBe(60);
        long kills = 0;
        for (var i = 0; i < 100; i++) kills += DuoRules.Earn(content.Balance.Duo, state, 1, content.Balance.Duo.Affinity.PerKill, bonus);
        (state.DayPoints, state.Affinity, kills).ShouldBe((120, 180L, 120L), "forty kills of 2 + 1 count under the cap of 120 points: 180 with the bonus, 120 without");
        var plain = new DuoAffinity();
        DuoRules.CheckIn(content.Balance.Duo, plain, 1, 0, out _);
        for (var i = 0; i < 100; i++) DuoRules.Earn(content.Balance.Duo, plain, 1, content.Balance.Duo.Affinity.PerKill, 0);
        plain.Affinity.ShouldBe(120);
    }

    // ---- load checks ----

    [Theory]
    [InlineData("max_tags: 3", "max_tags: 99", "duo.max_tags")]
    [InlineData("ask_timeout_ms: 30000\n  # Break Bond", "ask_timeout_ms: 0\n  # Break Bond", "duo.ask_timeout_ms")]
    [InlineData("rebond_cooldown_ms: 3600000", "rebond_cooldown_ms: -1", "duo.rebond_cooldown_ms")]
    [InlineData("discover_page_size: 6", "discover_page_size: 0", "duo.discover_page_size")]
    [InlineData("daily_cap: 120", "daily_cap: 0", "duo.affinity.daily_cap")]
    [InlineData("check_in: 40", "check_in: -1", "duo.affinity.check_in")]
    [InlineData("{ affinity: 0, name: Seatmates }", "{ affinity: 5, name: Seatmates }", "duo.levels[0].affinity")]
    [InlineData("{ affinity: 600, name: Carpool Crew }", "{ affinity: 200, name: Carpool Crew }", "duo.levels[2].affinity")]
    [InlineData("{ id: playstyle.grind, name: Grind mode }", "{ id: playstyle.chill, name: Grind mode }", "duo.playstyles[1].id")]
    [InlineData("{ id: voice.no, name: \"No\" }", "{ id: no, name: \"No\" }", "duo.voices[2].id")]
    [InlineData("{ id: dept.hr, name: HR }", "{ id: dept.hr, name: \"\" }", "duo.tags[8].name")]
    [InlineData("teleport: { level: 3,", "teleport: { level: 5,", "duo.teleport.level")]
    [InlineData("name: Sabay Uwi, cooldown_ms: 600000", "name: Sabay Uwi, cooldown_ms: -5", "duo.teleport.cooldown_ms")]
    [InlineData("revive: { level: 4,", "revive: { level: 0,", "duo.revive.level")]
    [InlineData("exp_status: { level: 2,", "exp_status: { level: 9,", "duo.exp_status.level")]
    public void A_duo_section_that_cannot_run_is_refused_at_its_path(string from, string to, string path)
    {
        var error = Errors(Balance, from, to).ShouldHaveSingleItem();
        (error.Code, error.File, error.Path).ShouldBe((ValidationCodes.BalanceRange, Balance, path));
        error.Line.ShouldBeGreaterThan(0);
    }

    [Theory]
    [InlineData("status_id: status.duo_tandem", "status_id: status.duo_tandm", "duo.exp_status.status_id", "status.duo_tandm")]
    [InlineData("skill_id: skill.duo_revive", "skill_id: skill.duo_revve", "duo.revive.skill_id", "skill.duo_revve")]
    public void An_unknown_status_or_skill_is_a_missing_reference(string from, string to, string path, string id)
    {
        var errors = Errors(Balance, from, to);
        var error = errors.Single(e => e.Code == ValidationCodes.RefMissing);
        (error.File, error.Path).ShouldBe((Balance, path));
        error.Message.ShouldContain(id);
    }

    [Theory]
    [InlineData("status_id: status.duo_tandem", "status_id: status.stun", "duo.exp_status.status_id")]   // a status with stacks or a timer's rules cannot be held
    [InlineData("skill_id: skill.duo_revive", "skill_id: skill.second_wind", "duo.revive.skill_id")]     // a skill on its caster: there is no partner in it
    [InlineData("skill_id: skill.duo_revive", "skill_id: skill.ember_bolt", "duo.revive.skill_id")]      // a hostile skill
    public void A_status_that_cannot_be_held_and_a_skill_not_aimed_at_a_friend_are_refused(string from, string to, string path)
    {
        var errors = Errors(Balance, from, to).Where(e => e.Path == path).ToList();
        if (to.EndsWith("status.stun", StringComparison.Ordinal) && EffectSupport.CheckHeld(TestGrids.SampleContent.Statuses.Get("status.stun")) is null) return;   // the sample's stun can be held: nothing to refuse
        errors.ShouldHaveSingleItem().Code.ShouldBe(ValidationCodes.BalanceRange);
    }

    [Fact]
    public void A_misspelt_key_of_the_section_is_the_loaders_error()
    {
        var content = Path.Combine(RepoRoot(), "content");
        foreach (var source in Directory.GetFiles(content, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(_temp, Path.GetRelativePath(content, source));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, overwrite: true);
        }
        var path = Path.Combine(_temp, Balance);
        File.WriteAllText(path, File.ReadAllText(path).Replace("rebond_cooldown_ms:", "rebond_cooldwn_ms:"));
        var error = ContentLoader.Load(_temp).Errors.ShouldHaveSingleItem();
        (error.File, error.Code).ShouldBe((Balance, ContentErrorCodes.UnknownKey));
    }

    // ---- the revive effect, where it may stand ----

    [Fact]
    public void Revive_stands_only_directly_in_a_skill_aimed_at_a_friendly_entity()
    {
        var revive = new ReviveEffect { HpPercent = 30 };
        EffectSupport.Check(revive, EffectSite.EntitySkill, false, skillFriendly: true).ShouldBeNull();
        EffectSupport.Check(revive, EffectSite.EntitySkill, false, skillFriendly: false).ShouldNotBeNull("a hostile skill");
        EffectSupport.Check(revive, EffectSite.EntitySkill, true, skillFriendly: true, areaFriendly: true, parent: EffectTypes.Area).ShouldNotBeNull("in an area");
        foreach (var site in new[] { EffectSite.SelfSkill, EffectSite.GroundSkill, EffectSite.Item, EffectSite.Service, EffectSite.StatusOnApply, EffectSite.StatusOnTick, EffectSite.TriggerOther })
            EffectSupport.Check(revive, site, false, skillFriendly: true).ShouldNotBeNull(site.ToString());
        EffectSupport.Check(new ReviveEffect { HpPercent = 0 }, EffectSite.EntitySkill, false, skillFriendly: true).ShouldNotBeNull();
        EffectSupport.Check(new ReviveEffect { HpPercent = 101 }, EffectSite.EntitySkill, false, skillFriendly: true).ShouldNotBeNull();
        Errors("skills/duo_revive.yaml", "hp_percent: 30", "hp_percent: 0").ShouldHaveSingleItem().Code.ShouldBe(ValidationCodes.EffectUnsupported);
    }

    // ---- the duo_check_in objective ----

    [Fact]
    public void The_duo_check_in_is_a_daily_task_of_one_objective_handed_out_at_the_clock()
    {
        var quest = TestGrids.SampleContent.Quests.Get("quest.dtr_duo_check_in");
        (quest.Reset, quest.GiverNpcId).ShouldBe((QuestResets.Daily, "npc.timekeeper"));
        var objective = quest.Steps.ShouldHaveSingleItem().Objectives.ShouldHaveSingleItem().ShouldBeOfType<DuoCheckInObjective>();
        (QuestRules.Need(objective), QuestRules.TargetOf(objective), objective.Type).ShouldBe((1, null, QuestObjectiveTypes.DuoCheckIn));

        TestGrids.SampleContent.Dialogue.Get("dialogue.timekeeper_intro").Nodes["greet"].Choices[0].Actions.OfType<StartQuestAction>().Select(a => a.QuestId)
            .ShouldContain(quest.Id, "punching in hands it out with the day's other tasks");
    }

    // ---- reached maps in what is saved ----

    [Fact]
    public void The_maps_a_character_reached_go_through_the_save_document_and_an_old_document_has_none()
    {
        long made = 500;
        var saved = SavedContent.Full(() => ++made, new DateTime(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc)) with { ReachedMaps = ["map.office_floor", "map.starter_meadow"] };
        var json = PostgresCharacterStore.WriteQuests(saved);
        json.ShouldContain("\"maps\":[\"map.office_floor\",\"map.starter_meadow\"]");
        PostgresCharacterStore.ReadQuests(json).Maps.ShouldBe(["map.office_floor", "map.starter_meadow"]);

        PostgresCharacterStore.WriteQuests(saved with { ReachedMaps = [] }).ShouldContain("\"maps\":null", Case.Sensitive, "no list is written for none");
        const string old = """{"active":[],"done":["quest.first_hunt"],"unlocked":[],"paid":[],"owed":[]}""";   // as T-702 wrote it
        var read = PostgresCharacterStore.ReadQuests(old);
        (read.Maps, read.Day, read.Tracks).ShouldBe((null, 0L, null));

        long item = 9_000;
        var loader = new CharacterLoader(TestGrids.SampleContent, () => ++item);
        var loaded = loader.Load(saved, saved.TakenAt);
        loaded.Progression.ReachedMaps.ShouldBe(["map.office_floor", "map.starter_meadow"], ignoreOrder: true);
        loader.Load(saved with { ReachedMaps = [] }, saved.TakenAt).Progression.ReachedMaps.ShouldBeEmpty("an old save: the maps it visits from now on are added");
    }
}
