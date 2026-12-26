using System.Text.Json;
using System.Text.Json.Nodes;
using Game.Client.Core.Bundle;
using Game.Client.Core.Theme;
using Game.Content.ClientExport;
using Game.Content.Loading;
using Game.Content.Themes;
using Game.Content.Validation;
using Game.Shared.ClientContent;
using Game.Shared.Protocol;
using Game.Tests.World;

namespace Game.Tests.Client;

/// <summary>
/// T-1100 (D-1093 option A): an NPC's look on the player kit. It is checked at load (every id and piece resolves), goes to the client in the display bundle with
/// display data only, and the client draws it with the player merge: one surface on the one character image, inside the character budgets. An NPC without a look
/// keeps its model. The rubber duck draws its own key.
/// </summary>
public class NpcLookTests : IDisposable
{
    private static readonly string Root = TestGrids.RepoRoot();
    private static readonly string Themes = Path.Combine(Root, "themes");

    /// <summary>What an NPC's look may carry to the client, and nothing else (ARCHITECTURE §5.4).</summary>
    private static readonly string[] LookFields = { "gender", "skin", "face", "hair", "hair_color", "cloth_color", "pieces" };

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "npclook_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_temp)) Directory.Delete(_temp, recursive: true);
    }

    // ---- content ----

    [Fact]
    public void Every_npc_wears_a_look_whose_ids_and_pieces_resolve()
    {
        var content = TestGrids.SampleContent;
        content.Npcs.All.ShouldNotBeEmpty();
        var defaults = AssetManifest.LoadKeys(AssetManifest.PathFor(Themes, "default"));
        var office = JsonNode.Parse(File.ReadAllText(Path.Combine(Themes, "office", "asset-manifest.json")))!.AsObject();
        foreach (var npc in content.Npcs.All)
        {
            var look = npc.Look.ShouldNotBeNull($"{npc.Id}: D-1093 dresses every NPC");
            var gender = content.Appearance.Genders[look.Gender];
            gender.Faces.ShouldContain(f => f.Id == look.Face, npc.Id);
            gender.Hairstyles.ShouldContain(h => h.Id == look.Hair, npc.Id);
            content.Appearance.SkinTones.ShouldContain(s => s.Id == look.Skin, npc.Id);
            content.Appearance.HairColors.ShouldContain(c => c.Id == look.HairColor, npc.Id);
            (look.JobId is null || look.ClothColor is null).ShouldBeTrue(npc.Id);
            if (look.JobId is { } job) content.Jobs.TryGet(job, out _).ShouldBeTrue(npc.Id);
            look.Pieces.ShouldNotBeEmpty($"{npc.Id}: at least one prop or job piece says what it does");
            foreach (var piece in look.Pieces)
            {
                defaults.ShouldContain(piece.ModelAssetKey, $"{npc.Id}: the placeholder theme draws {piece.ModelAssetKey}");
                var entry = office[piece.ModelAssetKey].ShouldNotBeNull($"{npc.Id}: the game theme draws {piece.ModelAssetKey}");
                entry["attach"].ShouldNotBeNull($"{piece.ModelAssetKey}: a rigid piece on a bone");
            }
        }
    }

    [Fact]
    public void A_lead_wears_its_jobs_colour_and_never_a_weapon()
    {
        var content = TestGrids.SampleContent;
        var weapons = content.Items.All.Select(i => i.Equip?.VisualAssetKey).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var leads = content.Npcs.All.Where(n => n.Look?.JobId is not null).ToList();
        leads.Count.ShouldBe(14, "D-1093: the guide, the CS team lead and the twelve job leads");
        foreach (var npc in content.Npcs.All)
            npc.Look!.Pieces.ShouldAllBe(p => !weapons.Contains(p.ModelAssetKey), $"{npc.Id}: no item's piece (D-1093: the combat pieces are left off)");
    }

    [Theory]
    [InlineData("face: face.female_bright", "face: face.male_calm", "look.face", "npc.look")]
    [InlineData("skin: skin.tan", "skin: skin.green", "look.skin", "npc.look")]
    [InlineData("hair_color: haircolor.chestnut", "hair_color: haircolor.blue", "look.hair_color", "npc.look")]
    [InlineData("hair: hair.female_ponytail", "hair: hair.male_crop", "look.hair", "npc.look")]
    [InlineData("job_id: job.wanderer", "job_id: job.wanderer\n  cloth_color: \"#112233\"", "look.cloth_color", "npc.look")]
    public void A_wrong_look_is_a_load_error_on_its_field(string from, string to, string path, string code)
    {
        var report = ValidateGuideWith(from, to);
        report.Issues.ShouldContain(i => i.File.EndsWith("guide.yaml", StringComparison.Ordinal) && i.Path == path && i.Code == code && i.Severity == ValidationSeverity.Error, string.Join("\n", report.Issues));
    }

    [Fact]
    public void A_missing_job_or_piece_is_a_load_error()
    {
        var report = ValidateGuideWith("job_id: job.wanderer", "job_id: job.nobody");
        report.Issues.ShouldContain(i => i.File.EndsWith("guide.yaml", StringComparison.Ordinal) && i.Path == "look.job_id" && i.Severity == ValidationSeverity.Error, string.Join("\n", report.Issues));
        Dispose();
        report = ValidateGuideWith("model.equip.npc_welcome_folder", "model.equip.npc_nothing");
        report.Issues.ShouldContain(i => i.File.EndsWith("guide.yaml", StringComparison.Ordinal) && i.Path == "look.pieces[0].model_asset_key" && i.Severity == ValidationSeverity.Error,
            string.Join("\n", report.Issues));
    }

    private ValidationReport ValidateGuideWith(string from, string to)
    {
        foreach (var file in Directory.GetFiles(Path.Combine(Root, "content"), "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(_temp, Path.GetRelativePath(Path.Combine(Root, "content"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
        var path = Path.Combine(_temp, "npcs", "guide.yaml");
        var text = File.ReadAllText(path).Replace("\r\n", "\n");
        text.ShouldContain(from, customMessage: "test setup");
        File.WriteAllText(path, text.Replace(from, to));
        var load = ContentLoader.Load(_temp);
        load.Errors.ShouldBeEmpty(string.Join("\n", load.Errors));
        return ContentValidator.Validate(load.Database!, _temp, AssetManifest.LoadKeys(AssetManifest.PathFor(Themes, "default")));
    }

    // ---- the display bundle ----

    [Fact]
    public void The_bundle_carries_each_npc_look_with_display_data_only()
    {
        var content = TestGrids.SampleContent;
        using var json = JsonDocument.Parse(ClientBundleExporter.Export(content).FileBytes);
        var npcs = json.RootElement.GetProperty("npcs").EnumerateArray().ToDictionary(n => n.GetProperty("id").GetString()!);
        foreach (var npc in content.Npcs.All)
        {
            var look = npcs[npc.Id].GetProperty("look");
            look.EnumerateObject().Select(p => p.Name).ShouldAllBe(name => LookFields.Contains(name), $"{npc.Id}: display fields only (no job id, no schedule, no dialogue)");
            look.GetProperty("gender").GetString().ShouldBe(npc.Look!.Gender);
            look.GetProperty("face").GetString().ShouldBe(npc.Look.Face);
            var cloth = npc.Look.ClothColor ?? (npc.Look.JobId is { } job ? content.Jobs.Get(job).Look.ClothColor : null);
            look.GetProperty("cloth_color").GetString().ShouldBe(cloth, $"{npc.Id}: a lead's colour is its job's, worked out when the bundle is built");
            look.GetProperty("pieces").EnumerateArray().Select(p => p.GetString()).ShouldBe(npc.Look.Pieces.Select(p => p.ModelAssetKey));
        }
        var text = System.Text.Encoding.UTF8.GetString(ClientBundleExporter.Export(content).FileBytes);
        text.ShouldNotContain("\"job_id\"");
    }

    [Fact]
    public void The_client_reads_an_npc_look_as_appearance_ids_and_pieces_and_a_player_keeps_its_own()
    {
        var content = TestGrids.SampleContent;
        DisplayBundle.TryRead(ClientBundleExporter.Export(content).FileBytes, out var bundle, out _).ShouldBe(BundleStatus.Ok);
        foreach (var npc in content.Npcs.All)
        {
            var ids = bundle!.LooksOf(EntityKinds.Npc, npc.Id, null).ShouldNotBeNull(npc.Id);
            ReferenceEquals(ids, bundle.LooksOf(EntityKinds.Npc, npc.Id, null)).ShouldBeTrue("the same object every time, so a visual sees no change");
            ids.ShouldBe(new AppearanceRecord(npc.Look!.Gender, npc.Look.Skin, npc.Look.Face, npc.Look.Hair, npc.Look.HairColor));
            var added = bundle.BodyLookOf(npc.Id);
            added.Pieces.Select(p => (p.ModelAssetKey, p.Gender, p.Slot)).ShouldBe(npc.Look.Pieces.Select(p => (p.ModelAssetKey, (string?)null, (string?)null)), npc.Id);
        }
        var own = new AppearanceRecord("male", "skin.fair", "face.male_calm", "hair.male_crop", "haircolor.raven");
        bundle!.LooksOf(EntityKinds.Player, "job.warden", own).ShouldBeSameAs(own);
        bundle.LooksOf(EntityKinds.Monster, "monster.gel_slime", null).ShouldBeNull();
        bundle.BodyLookOf("job.warden").ShouldBeSameAs(bundle.JobLookOf("job.warden"));
    }

    [Fact]
    public void An_npc_without_a_look_keeps_its_model()
    {
        var npc = new ClientNpc("npc.plain", "Plain", null, "model.npc.plain", null);
        var bundle = new ClientBundle(ClientBundle.CurrentFormatVersion, [], [], [], [], [], [], [], [npc], [], [], new ClientAppearance([], [], "", [], ""));
        DisplayBundle.TryRead(ClientBundleWriter.Export(bundle).FileBytes, out var read, out _).ShouldBe(BundleStatus.Ok);
        read!.LooksOf(EntityKinds.Npc, "npc.plain", null).ShouldBeNull();
        read.NpcLookOf("npc.plain").ShouldBeNull();
        read.ModelKeyOf("npc.plain").ShouldBe("model.npc.plain");
        read.BodyLookOf("npc.plain").ShouldBe(JobLook.None);
    }

    // ---- drawing ----

    private static (DisplayBundle Bundle, AppearanceCatalog Looks, ThemeCatalog Catalog, List<string> Warnings) Pack(params string[] themes)
    {
        var layers = themes.Select(theme =>
        {
            ThemeManifest.TryParse(theme, File.ReadAllText(Path.Combine(Themes, theme, "asset-manifest.json")), out var manifest, out var error).ShouldBeTrue(error);
            return manifest!;
        }).ToList();
        var warnings = new List<string>();
        var catalog = new ThemeCatalog(layers, path => File.Exists(Path.Combine(Root, path)), warnings.Add);
        DisplayBundle.TryRead(ClientBundleExporter.Export(TestGrids.SampleContent).FileBytes, out var bundle, out _).ShouldBe(BundleStatus.Ok);
        var equipment = new EquipmentCatalog(catalog, id => bundle!.Item(id)?.Visual, id => bundle!.Item(id)?.Slots);
        return (bundle!, new AppearanceCatalog(catalog, equipment, bundle!), catalog, warnings);
    }

    [Theory]
    [InlineData("default")]
    [InlineData("office")]
    public void Every_npc_look_is_drawn_on_its_genders_body_with_its_own_parts_and_no_warning(string theme)
    {
        var (bundle, looks, _, warnings) = theme == "default" ? Pack("default") : Pack("office", "default");
        foreach (var npc in TestGrids.SampleContent.Npcs.All)
        {
            var look = looks.Resolve(bundle.LooksOf(EntityKinds.Npc, npc.Id, null), npc.Id).ShouldNotBeNull(npc.Id);
            look.Body.Key.ShouldBe(TestGrids.SampleContent.Appearance.Genders[npc.Look!.Gender].BodyModelAssetKey);
            look.Face!.Fallback.ShouldBeFalse(npc.Id);
            look.Hair!.Fallback.ShouldBeFalse(npc.Id);
            look.JobParts.Select(p => p.Piece.Model.Key).ShouldBe(npc.Look.Pieces.Select(p => p.ModelAssetKey), npc.Id);
            look.JobParts.ShouldAllBe(p => !p.Piece.Fallback && p.Slot == null);
            (look.Cloth is null).ShouldBe(bundle.BodyLookOf(npc.Id).ClothColor is null, npc.Id);
        }
        warnings.ShouldBeEmpty();
    }

    [Fact]
    public void An_npc_with_a_look_draws_the_merged_kit_as_one_surface_inside_both_budgets()
    {
        // D-1093: an NPC is a dressed character, so it has a player's budgets (ARCHITECTURE §9: 5,000 near, 2,000 far) and is one surface on the one character image.
        var (bundle, looks, _, _) = Pack("office", "default");
        var drawn = 0;
        foreach (var npc in TestGrids.SampleContent.Npcs.All)
        {
            var look = looks.Resolve(bundle.LooksOf(EntityKinds.Npc, npc.Id, null), npc.Id)!;
            var parts = new List<DressPart>();
            DressPlan.Fill(look, Array.Empty<WornItem>(), parts);
            parts.Count(p => p.Role == PartRole.Job).ShouldBe(npc.Look!.Pieces.Count, npc.Id);
            var hidden = look.JobParts.Any(j => j.Piece.HidesHair);
            parts.Any(p => p.Role == PartRole.Hair).ShouldBe(!hidden, $"{npc.Id}: a cap that hides hair takes the hairstyle off");
            var paths = new[] { look.Body.Path! }.Concat(parts.Select(p => p.Piece.Model.Path!)).ToList();
            var facts = paths.Select(p => ModelFacts.Of(GltfFile.Load(Path.Combine(Root, p.Replace('/', Path.DirectorySeparatorChar))))).ToList();
            paths.ShouldAllBe(p => p.Contains("/office/character/"), $"{npc.Id}: every part on the game theme's character image");
            facts.SelectMany(f => f.MaterialGroups.Values).Distinct().ShouldHaveSingleItem($"{npc.Id}: one surface");
            facts.Sum(f => f.Body0!.Triangles).ShouldBeLessThanOrEqualTo(ThemeContract.CharacterLod0Triangles, $"{npc.Id}, near");
            facts.Sum(f => (f.Body1 ?? f.Body0)!.Triangles).ShouldBeLessThanOrEqualTo(ThemeContract.CharacterLod1Triangles, $"{npc.Id}, far");
            drawn++;
        }
        drawn.ShouldBe(TestGrids.SampleContent.Npcs.All.Count);
    }

    [Theory]
    [InlineData("default")]
    [InlineData("office")]
    public void The_rubber_duck_draws_its_own_key(string theme)
    {
        var duck = TestGrids.SampleContent.Monsters.Get("monster.rubber_duck");
        duck.ModelAssetKey.ShouldBe("model.monster.rubber_duck");
        var (_, _, catalog, warnings) = theme == "default" ? Pack("default") : Pack("office", "default");
        var model = catalog.ResolveModel(duck.ModelAssetKey, EntityKinds.Monster);
        model.Level.ShouldBe(ResolutionLevel.Exact);
        model.Key.ShouldBe("model.monster.rubber_duck");
        if (theme == "office") model.Path!.ShouldEndWith("office/models/monster/rubber_duck.glb");
        warnings.ShouldBeEmpty();
    }
}
