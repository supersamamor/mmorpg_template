using Game.Content.Loading;
using Game.Content.Registry;
using Game.Content.Themes;
using Game.Content.Validation;
using Game.MeshGen;
using Game.Shared.Definitions;
using Game.Shared.Vocabulary;
using Game.Tools.Validation;

namespace Game.Tests.Tools;

/// <summary>
/// The asset plan of the game's theme (T-1085, docs/THEMES.md §8): <c>themes/office/asset-plan.yaml</c> has a row for every model, scene, animation clip, effect,
/// sound and music key the content uses, and the suite fails on a new key without one, on a skill clip a rig lacks unless the row records the gap, on rows nothing
/// uses, on shared keys whose users are not accounted for, and on statuses the theme contradicts. Also the report, the schema and the tie to <c>tools/meshgen</c>.
/// </summary>
public sealed class AssetPlanTests : IDisposable
{
    private const string Theme = "office";
    private static readonly string Repo = Game.Tests.World.TestGrids.RepoRoot();
    private static readonly string Themes = Path.Combine(Repo, "themes");
    private static readonly string PlanPath = AssetPlan.PathFor(Themes, Theme);
    private static readonly string PlanFile = AssetPlanCheck.DisplayPath(Theme);
    private static readonly Lazy<ContentDatabase> Db = new(() => ContentLoader.Load(Path.Combine(Repo, "content")).Database!);
    private static readonly Lazy<ThemeChain> Chain = new(() => ThemeChain.Load(Themes, Theme));
    private static readonly Lazy<IReadOnlyList<AssetUse>> Uses = new(() => AssetPlan.Uses(Db.Value, Chain.Value));
    private static readonly Lazy<IReadOnlyDictionary<string, string>> Sounds = new(() => AssetPlan.SoundLines(Themes, Theme));

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "assetplan-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_temp)) Directory.Delete(_temp, true); } catch (IOException) { }
    }

    private static AssetPlanDef Plan() => AssetPlan.Load(PlanPath);

    private static IReadOnlyList<AssetPlanFinding> Check(AssetPlanDef plan, IReadOnlyList<AssetUse>? uses = null) =>
        AssetPlanCheck.Check(plan, uses ?? Uses.Value, Chain.Value, Sounds.Value, PlanFile);

    private static AssetPlanDef With(AssetPlanDef plan, params AssetPlanRowDef[] rows) => plan with { Assets = plan.Assets.Concat(rows).ToList() };

    private static AssetPlanDef Replace(AssetPlanDef plan, string key, Func<AssetPlanRowDef, AssetPlanRowDef> change) =>
        plan with { Assets = plan.Assets.Select(r => r.Key == key ? change(r) : r).ToList() };

    private static AssetPlanDef Without(AssetPlanDef plan, string key) => plan with { Assets = plan.Assets.Where(r => r.Key != key).ToList() };

    private static string Describe(IEnumerable<AssetPlanFinding> findings) => string.Join("\n", findings.Select(f => $"{f.Code}: {f.Message}"));

    // ---- the real plan ----

    [Fact]
    public void The_game_theme_plan_has_a_row_for_every_tracked_key_and_no_finding()
    {
        var findings = Check(Plan());
        findings.ShouldBeEmpty(Describe(findings));
    }

    [Fact]
    public void The_plan_matches_its_generated_schema()
    {
        var issues = SchemaCheck.CheckFile(PlanPath, PlanFile, Path.Combine(Repo, "schemas", "asset_plan.schema.json"));
        issues.ShouldBeEmpty(string.Join("\n", issues));
    }

    [Fact]
    public void Validate_of_the_game_theme_reports_no_plan_finding()
    {
        var issues = AssetPlanCheck.Validate(Db.Value, Themes, Theme);
        issues.ShouldBeEmpty(string.Join("\n", issues));
        AssetPlanCheck.Validate(Db.Value, Themes, AssetPlan.DefaultTheme).ShouldBeEmpty("the template's placeholder theme has no plan");
    }

    [Fact]
    public void The_uses_cover_every_tracked_field_of_the_content()
    {
        var keys = Uses.Value.Select(u => u.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var m in Db.Value.Monsters.All.Where(m => m.ModelAssetKey is not null)) keys.ShouldContain(m.ModelAssetKey!);
        foreach (var s in Db.Value.Skills.All.Where(s => s.VfxAssetKey is not null)) keys.ShouldContain(s.VfxAssetKey!);
        foreach (var s in Db.Value.Skills.All.Where(s => s.SfxAssetKey is not null)) keys.ShouldContain(s.SfxAssetKey!);
        foreach (var i in Db.Value.Items.All.Where(i => i.Equip?.VisualAssetKey is not null)) keys.ShouldContain(i.Equip!.VisualAssetKey!);
        foreach (var i in Db.Value.Items.All.Where(i => i.EquipSfx is not null)) keys.ShouldContain(i.EquipSfx!);
        foreach (var m in Db.Value.Maps.All.Where(m => m.MusicAssetKey is not null)) keys.ShouldContain(m.MusicAssetKey!);
        foreach (var m in Db.Value.Maps.All) keys.ShouldContain(m.SceneAssetKey);
        foreach (var g in Db.Value.Appearance.Genders.Values)
        {
            keys.ShouldContain(g.BodyModelAssetKey);
            foreach (var h in g.Hairstyles) keys.ShouldContain(h.ModelAssetKey);
        }
        keys.ShouldNotContain(k => k.StartsWith(AssetKeyPrefixes.Icon, StringComparison.Ordinal), "icons are T-1061's (themegen --icons-complete)");
        keys.ShouldContain("anim.humanoid.cast", "a job's cast skill needs the clip on the players' rig");
        keys.ShouldContain("anim.sprout.cast", "the satellite dish (a sprout rig) casts Signal Beam");
    }

    [Fact]
    public void The_seeded_rows_are_honest_about_the_game_theme()
    {
        var rows = Plan().Assets.ToDictionary(r => r.Key);
        rows["model.monster.exhaust_cloud"].Status.ShouldBe(AssetPlanStatuses.InGame, "the T-1036 pilot is in themes/office");
        rows["model.monster.exhaust_cloud"].Route.ShouldBe(AssetRoutes.Meshy);
        rows["music.map.boss_room"].Status.ShouldBe(AssetPlanStatuses.Designed, "the boss room alone still plays default's silence (T-1049)");
        rows.ShouldNotContainKey("vfx.skill.ember_bolt", "T-1092 batch b: Signal Beam shows a wind chain now, not a fire bolt for a wind beam (D-1066), and nothing borrows the placeholder");
        foreach (var placeholder in new[] { "vfx.skill.buff", "vfx.skill.heal", "vfx.skill.sting", "vfx.status.iron_skin", "vfx.status.stun", "vfx.status.swift" })
            rows.ShouldNotContainKey(placeholder, "T-1092 batch c: the last placeholder effect rows are retired; nothing uses their keys any more");
        rows["vfx.skill.chain.wind"].Route.ShouldBe(AssetRoutes.Code, "the wind chain is a recipe the client's effect batch plays (D-1091)");
        foreach (var clip in new[] { "anim.blob.cast", "anim.insect.cast", "anim.quadruped.cast", "anim.sprout.cast", "anim.humanoid.cast", "anim.humanoid.sit" })
            rows[clip].Status.ShouldBe(AssetPlanStatuses.InGame, $"{clip}: themegen makes the clip and the client plays it (T-1090)");
        foreach (var row in rows.Values.Where(r => r.Status == AssetPlanStatuses.InGame && r.Kind != AssetPlanKinds.Animation))
            Chain.Value.InGameTheme(row.Key).ShouldBeTrue($"{row.Key} says in_game; office must ship it");
    }

    // ---- a new key without a row ----

    public static TheoryData<string, string> NewKeys => new()
    {
        { "model.monster.brand_new", AssetPlanKinds.Model },
        { "scene.map.brand_new", AssetPlanKinds.Scene },
        { "anim.humanoid.pick_up", AssetPlanKinds.Animation },
        { "vfx.skill.brand_new", AssetPlanKinds.Vfx },
        { "sfx.skill.brand_new", AssetPlanKinds.Sfx },
        { "ambience.map.brand_new", AssetPlanKinds.Ambience },
        { "music.map.brand_new", AssetPlanKinds.Music },
    };

    [Theory]
    [MemberData(nameof(NewKeys))]
    public void A_new_key_of_each_kind_without_a_row_fails_naming_the_key_the_content_file_and_the_plan(string key, string kind)
    {
        var uses = Uses.Value.Append(new AssetUse(key, kind, "monster.brand_new", "model_asset_key", "monsters/brand_new.yaml")).ToList();
        var finding = Check(Plan(), uses).ShouldHaveSingleItem();
        finding.Code.ShouldBe(ValidationCodes.AssetPlanMissing);
        finding.Key.ShouldBe(key);
        finding.Message.ShouldContain(key);
        finding.Message.ShouldContain("content/monsters/brand_new.yaml");
        finding.Message.ShouldContain(PlanFile);
        Check(With(Plan(), new AssetPlanRowDef { Key = key, Kind = kind, Route = AssetRoutes.Meshy, Status = AssetPlanStatuses.NeedsDesign }), uses)
            .ShouldBeEmpty("a needs_design row is enough to pass");
    }

    [Fact]
    public void A_monster_added_to_the_content_with_a_new_model_and_sound_fails_until_the_plan_has_their_rows()
    {
        var content = Path.Combine(_temp, "content");
        CopyDirectory(Path.Combine(Repo, "content"), content);
        var file = Path.Combine(content, "monsters", "gel_slime.yaml");
        var yaml = File.ReadAllText(file);
        yaml.ShouldContain("model_asset_key: model.monster.gel_slime");
        File.WriteAllText(file, yaml.Replace("model_asset_key: model.monster.gel_slime", "model_asset_key: model.monster.coffee_spill_v2"));
        var db = ContentLoader.Load(content).Database!;

        var findings = AssetPlanCheck.Check(Plan(), AssetPlan.Uses(db, Chain.Value), Chain.Value, Sounds.Value, PlanFile);
        var missing = findings.Single(f => f.Code == ValidationCodes.AssetPlanMissing);
        missing.Key.ShouldBe("model.monster.coffee_spill_v2");
        missing.Message.ShouldContain("monster.gel_slime");
        missing.Message.ShouldContain("monsters/gel_slime.yaml");
        // T-1100: the rubber duck draws its own key now, so nothing else uses the old one: its row is reported as unused (before, its shared_with went stale).
        findings.ShouldContain(f => f.Code == ValidationCodes.AssetPlanUnused && f.Key == "model.monster.gel_slime",
            "the old key's row is used by no content once the monster moved to a new key");
    }

    [Fact]
    public void Validate_of_a_theme_whose_plan_is_empty_reports_every_key_on_the_plan_file()
    {
        foreach (var file in new[] { "office/asset-manifest.json", "default/asset-manifest.json", "default/audio/sounds.yaml" })
        {
            var to = Path.Combine(_temp, file);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(Path.Combine(Themes, file), to);
        }
        // T-1069: the map scenes' prop markers are uses too.
        Directory.CreateDirectory(Path.Combine(_temp, "office", "maps"));
        foreach (var scene in Directory.GetFiles(Path.Combine(Themes, "office", "maps"), "*.tscn"))
            File.Copy(scene, Path.Combine(_temp, "office", "maps", Path.GetFileName(scene)));
        File.WriteAllText(AssetPlan.PathFor(_temp, Theme), "version: 1\nassets: []\n");

        var issues = AssetPlanCheck.Validate(Db.Value, _temp, Theme);
        var expected = Uses.Value.Select(u => u.Key).Distinct().Count();
        issues.Count(i => i.Code == ValidationCodes.AssetPlanMissing).ShouldBe(expected);
        issues.ShouldAllBe(i => i.Severity == ValidationSeverity.Error && i.File == PlanFile);
    }

    // ---- map prop markers (T-1069) ----

    [Fact]
    public void A_map_scene_s_prop_markers_are_uses_of_their_keys_owned_by_the_scene()
    {
        var props = Uses.Value.Where(u => u.Owner == "themes/office/maps/central_station.tscn").ToList();
        props.Select(u => u.Key).ShouldBe(["model.prop.departures_board", "model.prop.ticket_booth", "model.prop.parked_train_car", "model.prop.signal_gantry",
            "model.prop.depot_crane"], ignoreOrder: true);
        props.ShouldAllBe(u => u.Kind == AssetPlanKinds.Model && u.Path.EndsWith("." + Game.Content.Maps.MapProps.MetaKey));
        Plan().Assets.Where(r => props.Any(u => u.Key == r.Key)).ShouldAllBe(r => r.Status == "in_game");
    }

    [Fact]
    public void Validate_refuses_a_prop_marker_that_names_no_prop_or_a_prop_without_a_model_file()
    {
        foreach (var file in new[] { "office/asset-manifest.json", "default/asset-manifest.json" })
        {
            var to = Path.Combine(_temp, file);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(Path.Combine(Themes, file), to);
        }
        const string scene = "[gd_scene format=3]\n\n[node name=\"Map\" type=\"Node3D\"]\n\n[node name=\"Props\" type=\"Node3D\" parent=\".\"]\n\n" +
            "[node name=\"a\" type=\"Node3D\" parent=\"Props\"]\nmetadata/prop_asset_key = \"model.monster.mossling\"\n\n" +
            "[node name=\"b\" type=\"Node3D\" parent=\"Props\"]\nmetadata/prop_asset_key = \"model.prop.nowhere\"\n";
        Game.Content.Maps.MapProps.Read(scene).Select(p => (p.Node, p.Key, p.Line)).ShouldBe([("a", "model.monster.mossling", 8), ("b", "model.prop.nowhere", 11)]);
        Directory.CreateDirectory(Path.Combine(_temp, "office", "maps"));
        // The real station scene's file stands in for a map scene of the manifest (scene.map.central_station names maps/central_station.tscn).
        File.WriteAllText(Path.Combine(_temp, "office", "maps", "central_station.tscn"), scene);
        var issues = Game.Content.Maps.MapProps.Check(_temp, Theme);
        issues.Select(i => (i.Code, i.Path)).ShouldBe([(ValidationCodes.MapProp, "a"), (ValidationCodes.MapProp, "b")]);
        issues[0].Message.ShouldContain("model.prop.");
        issues[1].Message.ShouldContain("no manifest");
        issues.ShouldAllBe(i => i.Severity == ValidationSeverity.Error && i.File == "themes/office/maps/central_station.tscn");
    }

    [Fact]
    public void A_plan_with_an_unknown_field_cannot_be_read()
    {
        Should.Throw<InvalidDataException>(() => AssetPlan.Parse("version: 1\nassets:\n  - key: model.x\n    colour: red\n", "test.yaml")).Message.ShouldContain("test.yaml");
    }

    // ---- animations ----

    [Fact]
    public void Every_animation_id_a_skill_uses_is_a_clip_of_each_rig_that_uses_the_skill()
    {
        // T-1090: strict for the game's content: no recorded gap is left, every rig that casts a skill has the skill's clip (cast on all five, sit on the humanoid).
        var clips = Uses.Value.Where(u => u.Kind == AssetPlanKinds.Animation).ToList();
        clips.ShouldNotBeEmpty();
        foreach (var use in clips)
        {
            var dot = use.Key.LastIndexOf('.');
            Chain.Value.ClipsOf(use.Key[..dot]).ShouldContain(use.Key[(dot + 1)..], $"{use.Key}: {use.Owner} asks for it ({use.Path})");
        }
        foreach (var library in new[] { "anim.blob", "anim.insect", "anim.quadruped", "anim.sprout", "anim.humanoid" })
            Chain.Value.ClipsOf(library).ShouldContain(AnimationIds.Cast, $"{library}: monster and job skills cast on it");
        Chain.Value.ClipsOf("anim.humanoid").ShouldContain(AnimationIds.Sit);
    }

    [Fact]
    public void A_skill_clip_a_rig_lacks_fails_when_its_row_says_in_game_and_passes_as_a_recorded_gap()
    {
        // No content skill asks a creature rig to sit, so a made-up use of one stands in for a clip a rig lacks.
        Chain.Value.ClipsOf("anim.sprout").ShouldNotContain(AnimationIds.Sit);
        var uses = Uses.Value.Append(new AssetUse("anim.sprout.sit", AssetPlanKinds.Animation, "skill.signal_beam", "animation_id (monster.test)", "content/skills/signal_beam.yaml")).ToList();
        var row = new AssetPlanRowDef { Key = "anim.sprout.sit", Kind = AssetPlanKinds.Animation, Route = AssetRoutes.Code, Status = AssetPlanStatuses.InGame, Source = "wishful" };
        var finding = Check(With(Plan(), row), uses).ShouldHaveSingleItem();
        finding.Code.ShouldBe(ValidationCodes.AssetPlanClip);
        finding.Message.ShouldContain("skill.signal_beam");

        Check(With(Plan(), row with { Status = AssetPlanStatuses.Designed, Route = AssetRoutes.Hand, Source = "a keyed sit clip" }), uses).ShouldBeEmpty();
    }

    [Fact]
    public void A_skill_that_asks_a_rig_for_a_clip_nobody_planned_fails()
    {
        var finding = Check(Without(Plan(), "anim.insect.cast")).ShouldHaveSingleItem();
        finding.Code.ShouldBe(ValidationCodes.AssetPlanMissing);
        finding.Message.ShouldContain("anim.insect.cast");
        finding.Message.ShouldContain("animation_id");
    }

    [Fact]
    public void A_code_clip_that_exists_must_say_in_game()
    {
        var finding = Check(Replace(Plan(), "anim.blob.attack", r => r with { Status = AssetPlanStatuses.Designed })).ShouldHaveSingleItem();
        finding.Code.ShouldBe(ValidationCodes.AssetPlanClip);
    }

    // ---- rows nothing uses ----

    [Fact]
    public void A_row_no_content_uses_fails_but_a_sound_sheet_key_may_have_one()
    {
        var finding = Check(With(Plan(), new AssetPlanRowDef { Key = "model.monster.retired", Kind = AssetPlanKinds.Model, Route = AssetRoutes.Meshy, Status = AssetPlanStatuses.NeedsDesign }))
            .ShouldHaveSingleItem();
        finding.Code.ShouldBe(ValidationCodes.AssetPlanUnused);
        Uses.Value.ShouldNotContain(u => u.Key == "music.map.boss_room");
        Sounds.Value.ShouldContainKey("music.map.boss_room");
        Plan().Assets.ShouldContain(r => r.Key == "music.map.boss_room");
    }

    [Fact]
    public void A_row_planned_for_a_later_task_may_wait_for_its_content_and_shows_apart_in_the_report()
    {
        var planned = new AssetPlanRowDef { Key = "model.prop.future_kiosk", Kind = AssetPlanKinds.Model, Source = "a card", Route = AssetRoutes.Meshy, Status = AssetPlanStatuses.Designed, PlannedFor = "T-9999 places it" };
        Check(With(Plan(), planned)).ShouldBeEmpty();

        var report = AssetPlanReport.Build(With(Plan(), planned), Uses.Value, Chain.Value, Sounds.Value);
        report.Planned.ShouldContain(l => l.Row.Key == "model.prop.future_kiosk");
        report.ToText().ShouldContain("Planned, not used by content yet: " + report.Planned.Count);
        report.ToText().ShouldContain("model.prop.future_kiosk  [now ");

        // Strict otherwise: an empty reason, a planned row that names users, and a planned key content uses now all fail.
        Check(With(Plan(), planned with { PlannedFor = " " })).ShouldHaveSingleItem().Code.ShouldBe(ValidationCodes.AssetPlanRow);
        Check(With(Plan(), planned with { Generic = true })).ShouldContain(f => f.Code == ValidationCodes.AssetPlanRow && f.Message.Contains("used by nothing yet"));
        var used = Replace(Plan(), "model.monster.gel_slime", r => r with { PlannedFor = "T-9999" });
        Check(used).ShouldContain(f => f.Code == ValidationCodes.AssetPlanRow && f.Key == "model.monster.gel_slime" && f.Message.Contains("take planned_for"));
    }

    // ---- shared keys ----

    [Fact]
    public void A_second_definition_on_a_key_fails_until_it_is_shared_or_borrowed()
    {
        var uses = Uses.Value.Append(new AssetUse("model.monster.exhaust_cloud", AssetPlanKinds.Model, "monster.smog_twin", "model_asset_key", "monsters/smog_twin.yaml")).ToList();
        var findings = Check(Plan(), uses);
        findings.ShouldAllBe(f => f.Code == ValidationCodes.AssetPlanShared);
        findings.Count.ShouldBe(2, "neither user is listed: " + Describe(findings));
        findings.ShouldContain(f => f.Message.Contains("monster.smog_twin") && f.Message.Contains("monsters/smog_twin.yaml"));

        Check(Replace(Plan(), "model.monster.exhaust_cloud", r => r with { BorrowedBy = new[] { "monster.smog_twin" } }), uses)
            .ShouldHaveSingleItem().Code.ShouldBe(ValidationCodes.AssetPlanShared, "the key's own monster must be listed too");
        Check(Replace(Plan(), "model.monster.exhaust_cloud", r => r with { SharedWith = new[] { "monster.exhaust_cloud" }, BorrowedBy = new[] { "monster.smog_twin" } }), uses)
            .ShouldBeEmpty();
        Check(Replace(Plan(), "model.monster.exhaust_cloud", r => r with { Generic = true }), uses).ShouldBeEmpty();
    }

    [Fact]
    public void A_listed_id_that_does_not_use_the_key_fails()
    {
        var finding = Check(Replace(Plan(), "model.npc.guide", r => r with { BorrowedBy = r.BorrowedBy.Append("npc.gone").ToList() })).ShouldHaveSingleItem();
        finding.Code.ShouldBe(ValidationCodes.AssetPlanShared);
        finding.Message.ShouldContain("npc.gone");
    }

    // ---- statuses against the theme ----

    [Fact]
    public void In_game_without_the_game_theme_shipping_it_fails_and_a_shipped_key_cannot_stay_designed()
    {
        // The Cable Tangle is made by hand (D-1042), so the game theme does not ship it yet.
        Check(Replace(Plan(), "model.monster.cable_tangle", r => r with { Status = AssetPlanStatuses.InGame })).ShouldHaveSingleItem().Code.ShouldBe(ValidationCodes.AssetPlanStatus);
        Check(Replace(Plan(), "model.monster.exhaust_cloud", r => r with { Status = AssetPlanStatuses.Designed })).ShouldHaveSingleItem().Code.ShouldBe(ValidationCodes.AssetPlanStatus);
        Check(Replace(Plan(), "model.monster.cable_tangle", r => r with { Status = AssetPlanStatuses.InGame, Route = AssetRoutes.PlaceholderOk }))
            .ShouldBeEmpty("an accepted placeholder is in the game from default");
    }

    // ---- malformed rows ----

    public static TheoryData<string, Func<AssetPlanRowDef, AssetPlanRowDef>> BadRows => new()
    {
        { "kind outside the vocabulary", r => r with { Kind = "mesh" } },
        { "kind that does not match the key", r => r with { Kind = AssetPlanKinds.Sfx } },
        { "route outside the vocabulary", r => r with { Route = "blender" } },
        { "status outside the vocabulary", r => r with { Status = "done" } },
        { "designed without a source", r => r with { Source = null } },
        { "generic with a list", r => r with { Generic = true } },
        { "one id in both lists", r => r with { BorrowedBy = new[] { "monster.wet_floor_sign" } } },
    };

    [Theory]
    [MemberData(nameof(BadRows))]
    public void A_malformed_row_fails(string why, Func<AssetPlanRowDef, AssetPlanRowDef> change)
    {
        var row = Plan().Assets.Single(r => r.Key == "model.monster.wet_floor_sign") with { SharedWith = new[] { "monster.wet_floor_sign" } };
        var findings = Check(Replace(Plan(), row.Key, _ => change(row)));
        findings.ShouldContain(f => f.Code == ValidationCodes.AssetPlanRow && f.Key == row.Key, why + ": " + Describe(findings));
    }

    [Fact]
    public void A_key_with_two_rows_fails()
    {
        var row = Plan().Assets.Single(r => r.Key == "sfx.skill.fire");
        Check(With(Plan(), row)).ShouldContain(f => f.Code == ValidationCodes.AssetPlanRow && f.Message.Contains("two rows"));
    }

    // ---- the report ----

    [Fact]
    public void The_report_counts_every_row_and_lists_what_each_route_still_has_to_make()
    {
        // The Wet Floor Sign set back to designed, so the test does not depend on how far the Meshy run has got (T-1036 generates the rest).
        var plan = Replace(Plan(), "model.monster.wet_floor_sign", r => r with { Status = AssetPlanStatuses.Designed });
        var report = AssetPlanReport.Build(plan, Uses.Value, Chain.Value, Sounds.Value);
        report.Lines.Count.ShouldBe(plan.Assets.Count);
        report.Count(r => r.Status, AssetPlanStatuses.All).Sum(c => c.Count).ShouldBe(plan.Assets.Count);
        report.Count(r => r.Route, AssetRoutes.All).Sum(c => c.Count).ShouldBe(plan.Assets.Count);
        report.Count(r => r.Kind, AssetPlanKinds.All).Sum(c => c.Count).ShouldBe(plan.Assets.Count);

        var meshy = report.ToMake(AssetRoutes.Meshy);
        meshy.ShouldNotContain(l => l.Row.Key == "model.monster.exhaust_cloud", "in the game already");
        meshy.ShouldContain(l => l.Row.Key == "model.monster.wet_floor_sign");
        meshy.ShouldAllBe(l => l.Row.Status != AssetPlanStatuses.InGame);

        var fire = report.ToMake(AssetRoutes.ElevenLabs).Single(l => l.Row.Key == "sfx.skill.fire");
        fire.Description.ShouldBe(Sounds.Value["sfx.skill.fire"], "the sound sheet's line is what ElevenLabs is sent");
        fire.Now.ShouldStartWith("default:");
        fire.Users.ShouldBeGreaterThan(1);

        report.Borrowed.ShouldContain(("npc.receptionist", "model.npc.guide"));
        report.Lines.Single(l => l.Row.Key == "anim.sprout.cast").Now.ShouldStartWith("clip in", Case.Sensitive, "T-1090 gave the creature rigs a cast clip");

        var text = report.ToText();
        text.ShouldContain($"Asset plan: {plan.Assets.Count} rows");
        text.ShouldContain("Meshy still has to make: " + meshy.Count);
        text.ShouldContain("ElevenLabs still has to make: " + report.ToMake(AssetRoutes.ElevenLabs).Count);
        text.ShouldContain(Sounds.Value["sfx.skill.fire"]);
    }

    // ---- tools/meshgen ----

    [Fact]
    public void Every_meshgen_list_entry_and_generated_model_agrees_with_the_plan()
    {
        var list = AssetList.Load(Path.Combine(Repo, "tools", "meshgen", "assets.yaml"));
        var recorded = ThemeWriter.Load(Path.Combine(Themes, Theme)).Select(r => r.Key).ToList();
        recorded.ShouldNotBeEmpty();
        var problems = PlanLink.Problems(Plan(), list, recorded, PlanFile);
        problems.ShouldBeEmpty(string.Join("\n", problems));

        var behind = Replace(Plan(), "model.monster.exhaust_cloud", r => r with { Status = AssetPlanStatuses.Designed });
        PlanLink.Problems(behind, list, recorded, PlanFile).ShouldHaveSingleItem().ShouldContain("in_game");
        var rerouted = Replace(Plan(), "model.monster.exhaust_cloud", r => r with { Route = AssetRoutes.Hand });
        PlanLink.Problems(rerouted, list, recorded, PlanFile).ShouldHaveSingleItem().ShouldContain("route hand");

        // A designed Meshy row the list has no entry for is waiting; one the list has (generated or not) is not.
        var ahead = With(Plan(), new AssetPlanRowDef { Key = "model.monster.not_listed_yet", Kind = AssetPlanKinds.Model, Source = "a card", Route = AssetRoutes.Meshy, Status = AssetPlanStatuses.Designed });
        var waiting = PlanLink.Waiting(ahead, list);
        waiting.ShouldNotContain(r => r.Key == "model.monster.exhaust_cloud");
        waiting.ShouldContain(r => r.Key == "model.monster.not_listed_yet");
        waiting.ShouldNotContain(r => list.Assets.Any(a => a.Key == r.Key));
        waiting.ShouldAllBe(r => r.Route == AssetRoutes.Meshy && r.Status == AssetPlanStatuses.Designed);
    }

    private static void CopyDirectory(string from, string to)
    {
        foreach (var dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)));
    }
}
