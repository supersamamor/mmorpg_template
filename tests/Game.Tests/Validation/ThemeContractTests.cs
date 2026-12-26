using System.Text.Json.Nodes;
using Game.Content.Loading;
using Game.Content.Themes;
using Game.Content.Validation;

namespace Game.Tests.Validation;

/// <summary>
/// <c>validate</c>'s theme contract checks (T-224, docs/THEMES.md) on a copy of the shipped pack: variants, animation libraries and the measured facts of the
/// placeholder models. Each broken copy is caught with the key, the reason and the fix. The model-file rules are also exercised on a synthetic pack in
/// <c>Tools/ThemeImportTests</c>.
/// </summary>
public class ThemeContractTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "themecontract-" + Guid.NewGuid().ToString("N"));
    private readonly string _themes;

    public ThemeContractTests()
    {
        _themes = Path.Combine(_root, "themes");
        var source = Path.Combine(RepoRoot(), "themes", "default");
        foreach (var folder in new[] { "models", "anims" })
            foreach (var file in Directory.GetFiles(Path.Combine(source, folder), "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(_themes, "default", Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
        File.Copy(Path.Combine(source, "asset-manifest.json"), Path.Combine(_themes, "default", "asset-manifest.json"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    // ---- the shipped pack ----

    [Fact]
    public void The_shipped_variant_example_draws_the_slime_bigger_and_warmer_and_takes_its_rig()
    {
        var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(_themes, "default", "asset-manifest.json")))!;
        var variants = manifest.AsObject().Where(p => p.Value?["variant_of"] is not null).ToList();
        // The one example (T-224), since T-1033 the eight monsters of the game's skywalk, which have no model file of their own, since T-1017 the guards' tinted NPC model,
        // since T-1018 the thirteen of the boss roster (nine bosses, the inaanak and three summoned monsters), and since T-1024 the vending stall (the loot bag, bigger).
        // T-1065: the eleven monsters of the rooftop and the server room. T-1069: the eleven of the station and the depot. T-1100: the rubber duck's own key.
        variants.Count.ShouldBe(47);
        variants.Select(v => v.Key).ShouldContain("model.monster.gel_slime_elite");
        var keys = (AssetKeySet)AssetManifest.LoadKeys(Path.Combine(_themes, "default", "asset-manifest.json"));
        foreach (var variant in variants)
            keys.InfoOf(variant.Key)!.Rig.ShouldBe(keys.InfoOf(variant.Value!["variant_of"]!.GetValue<string>())!.Rig, variant.Key);
    }

    [Theory]
    [InlineData("model.char.wanderer", 1.2, 2.4)]
    [InlineData("model.char.body_female", 1.2, 2.4)]
    [InlineData("model.monster.gel_slime", 0.2, 1.5)]
    [InlineData("model.monster.thornback_boar", 0.4, 2)]
    public void The_placeholders_are_measured_in_cells(string key, double low, double high)
    {
        var facts = Facts(key);
        facts.Body0.ShouldNotBeNull();
        facts.Body0!.Height.ShouldBeInRange((float)low, (float)high);
        Math.Abs(facts.Body0.Min.Y).ShouldBeLessThan(0.05f, "the origin is on the ground");
        facts.SkeletonHolder.ShouldBe(ModelFacts.ArmatureName);
    }

    [Fact]
    public void The_placeholder_humanoid_has_the_shared_bones_and_faces_minus_z()
    {
        var facts = Facts("model.char.warden");
        ThemeContract.HumanoidBones.ShouldAllBe(b => facts.Bones.Contains(b));
        facts.BoneAt["hand_r"].X.ShouldBeGreaterThan(facts.BoneAt["hand_l"].X);
        facts.Body0!.HasOutlineDirections.ShouldBeTrue();
        facts.Body0.Triangles.ShouldBeLessThanOrEqualTo(ThemeContract.CharacterLod0Triangles);
        facts.Body1!.Triangles.ShouldBeLessThanOrEqualTo(ThemeContract.CharacterLod1Triangles);
    }

    // ---- variants ----

    [Fact]
    public void A_variant_whose_base_is_in_no_theme_is_an_error()
    {
        Edit(m => m["model.monster.gel_slime_elite"]!["variant_of"] = "model.monster.nothing");
        var issue = Check().ShouldHaveSingleItem();
        issue.Code.ShouldBe(ValidationCodes.ThemeVariant);
        issue.Message.ShouldContain("model.monster.nothing");
        issue.Line.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void Variants_that_form_a_loop_are_an_error()
    {
        Edit(m =>
        {
            m["model.monster.loop_a"] = new JsonObject { ["variant_of"] = "model.monster.loop_b" };
            m["model.monster.loop_b"] = new JsonObject { ["variant_of"] = "model.monster.loop_a" };
        });
        var issues = Check();
        issues.Count.ShouldBe(2);
        issues.ShouldAllBe(i => i.Message.Contains("loop"));
    }

    [Fact]
    public void A_variant_with_its_own_file_or_rig_is_an_error_that_says_it_comes_from_the_base()
    {
        Edit(m =>
        {
            m["model.monster.gel_slime_elite"]!["file"] = "models/monster/gel_slime.glb";
            m["model.monster.gel_slime_elite"]!["rig"] = "blob";
        });
        var issues = Check();
        issues.Count.ShouldBe(2);
        issues.ShouldAllBe(i => i.Message.Contains("from its base"));
    }

    [Theory]
    [InlineData("tint", "orange", "colour")]
    [InlineData("scale", "big", "number")]
    [InlineData("outline", "#12", "false (no outline)")]
    public void A_bad_tint_scale_or_outline_is_an_error(string field, string value, string says)
    {
        Edit(m => m["model.monster.gel_slime_elite"]![field] = value);
        var issue = Check().ShouldHaveSingleItem();
        issue.Message.ShouldContain($"'{field}'");
        issue.Message.ShouldContain(says);
    }

    [Fact]
    public void A_scale_outside_the_range_is_an_error()
    {
        Edit(m => m["model.monster.gel_slime_elite"]!["scale"] = 40);
        Check().ShouldHaveSingleItem().Message.ShouldContain("from 0.1 to 4");
    }

    [Fact]
    public void A_worn_piece_cannot_be_a_variant_nor_the_base_of_one()
    {
        Edit(m =>
        {
            m["model.equip.iron_blade_gold"] = new JsonObject { ["variant_of"] = "model.equip.iron_blade", ["tint"] = "#ffd700" };
            m["model.monster.hairy"] = new JsonObject { ["variant_of"] = "model.char.hair_male_crop" };
        });
        var issues = Check();
        issues.ShouldContain(i => i.Message.StartsWith("model.equip.iron_blade_gold") && i.Message.Contains("whole models"));
        issues.ShouldContain(i => i.Message.StartsWith("model.monster.hairy") && i.Message.Contains("worn piece"));
    }

    // ---- animation libraries ----

    [Fact]
    public void A_library_missing_a_required_clip_is_an_error_that_lists_the_file_s_clips()
    {
        Edit(m => ((JsonObject)m["anim.blob"]!["clips"]!).Remove("die"));
        var issue = Check().ShouldHaveSingleItem();
        issue.Code.ShouldBe(ValidationCodes.ThemeAnim);
        issue.Message.ShouldContain("'die'");
        issue.Message.ShouldContain("the file has: ");
        issue.Message.ShouldContain("Die");
    }

    [Fact]
    public void A_clip_name_the_file_lacks_is_an_error()
    {
        Edit(m => m["anim.blob"]!["clips"]!["walk"] = "Wobble");
        var issue = Check().ShouldHaveSingleItem();
        issue.Message.ShouldContain("'Wobble'");
        issue.Message.ShouldContain("does not have");
    }

    [Fact]
    public void A_clip_id_that_is_no_animation_id_is_an_error()
    {
        Edit(m => m["anim.blob"]!["clips"]!["dance"] = "Idle");
        Check().ShouldHaveSingleItem().Message.ShouldContain("not an animation id");
    }

    [Fact]
    public void A_model_whose_library_is_on_another_rig_is_an_error()
    {
        Edit(m => m["model.monster.gel_slime"]!["anims"] = "anim.insect");
        var issues = Check();
        issues.ShouldContain(i => i.Message.StartsWith("model.monster.gel_slime:") && i.Message.Contains("rig 'insect'"));
    }

    // ---- T-1104: prop size classes ----

    private const string BigProp = "model.prop.test_coach";

    /// <summary>
    /// Writes a static prop into the default copy: a box <paramref name="length"/> x <paramref name="height"/> x 1.4 standing on the ground as <c>Body_LOD0</c>
    /// (padded to <paramref name="triangles"/> with small triangles inside it), a <c>Body_LOD1</c> box of <paramref name="far"/> triangles when given, and its
    /// manifest entry with <paramref name="sizeClass"/>.
    /// </summary>
    private void Prop(float length, float height, string? sizeClass, int triangles = 12, int? far = 12)
    {
        var file = GltfFile.FromJson("{\"asset\":{\"version\":\"2.0\"}}", Array.Empty<byte>());
        file.Array("materials").Add(new JsonObject { ["name"] = "Painted" });
        var roots = new JsonArray();
        void Mesh(string name, int count)
        {
            var (hx, hz) = (length / 2, 0.7f);
            var corners = new[] { (-hx, 0f, -hz), (hx, 0f, -hz), (hx, 0f, hz), (-hx, 0f, hz), (-hx, height, -hz), (hx, height, -hz), (hx, height, hz), (-hx, height, hz) };
            var positions = corners.SelectMany(c => new[] { c.Item1, c.Item2, c.Item3 }).ToList();
            var indices = new List<ushort> { 0, 1, 2, 0, 2, 3, 4, 6, 5, 4, 7, 6, 0, 4, 5, 0, 5, 1, 1, 5, 6, 1, 6, 2, 2, 6, 7, 2, 7, 3, 3, 7, 4, 3, 4, 0 };
            for (var t = 12; t < count; t++)
            {
                var at = (ushort)(positions.Count / 3);
                var x = -hx + length * (t % 97) / 97f;
                positions.AddRange(new[] { x, 0.5f, 0f, x + 0.01f, 0.5f, 0f, x, 0.51f, 0f });
                indices.AddRange(new[] { at, (ushort)(at + 1), (ushort)(at + 2) });
            }
            var indexBytes = new byte[indices.Count * 2];
            Buffer.BlockCopy(indices.ToArray(), 0, indexBytes, 0, indexBytes.Length);
            var accessors = file.Array("accessors");
            accessors.Add(new JsonObject { ["bufferView"] = file.AddView(indexBytes, 34963), ["componentType"] = 5123, ["count"] = indices.Count, ["type"] = "SCALAR" });
            var index = accessors.Count - 1;
            var attributes = new JsonObject { ["POSITION"] = file.AddFloatAccessor(positions.ToArray(), "VEC3", minMax: true) };
            var meshes = file.Array("meshes");
            meshes.Add(new JsonObject { ["name"] = name, ["primitives"] = new JsonArray(new JsonObject { ["attributes"] = attributes, ["indices"] = index, ["material"] = 0 }) });
            file.Nodes.Add(new JsonObject { ["name"] = name, ["mesh"] = meshes.Count - 1 });
            roots.Add(file.Nodes.Count - 1);
        }
        Mesh(ModelFacts.Lod0, triangles);
        if (far is { } f) Mesh(ModelFacts.Lod1, f);
        file.Json["scenes"] = new JsonArray(new JsonObject { ["nodes"] = roots });
        file.Json["scene"] = 0;
        var path = Path.Combine(_themes, "default", "models", "prop", "test_coach.glb");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, file.ToGlb());
        Edit(m =>
        {
            var entry = new JsonObject { ["file"] = "models/prop/test_coach.glb" };
            if (sizeClass is not null) entry[ThemeContract.SizeClassField] = sizeClass;
            m[BigProp] = entry;
        });
    }

    private List<ValidationIssue> PropIssues() => Check().Where(i => i.Message.StartsWith(BigProp + ":", StringComparison.Ordinal)).ToList();

    [Theory]
    [InlineData(10f, 1.7f, 1941, 964)]   // the parked train car's numbers
    [InlineData(16f, 4f, 3000, 1500)]    // at every limit of the class
    public void A_large_prop_inside_its_class_passes(float length, float height, int triangles, int far)
    {
        Prop(length, height, ThemeContract.LargeSizeClass, triangles, far);
        Check().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(16.5f, 1.7f, 1000, 500, "at most 16 long and 4 high")]
    [InlineData(10f, 4.5f, 1000, 500, "at most 16 long and 4 high")]
    [InlineData(10f, 1.7f, 3100, 500, "over the 3000 budget for a large prop")]
    [InlineData(10f, 1.7f, 1000, 1600, "over the 1500 budget of a large prop's far mesh")]
    public void A_large_prop_over_its_class_fails(float length, float height, int triangles, int far, string says)
    {
        Prop(length, height, ThemeContract.LargeSizeClass, triangles, far);
        PropIssues().ShouldHaveSingleItem().Message.ShouldContain(says);
    }

    [Fact]
    public void A_large_prop_without_a_far_mesh_fails()
    {
        Prop(10f, 1.7f, ThemeContract.LargeSizeClass, far: null);
        var issue = PropIssues().ShouldHaveSingleItem();
        issue.Code.ShouldBe(ValidationCodes.ThemeBudget);
        issue.Message.ShouldContain($"needs a far mesh '{ModelFacts.Lod1}'");
    }

    [Fact]
    public void A_prop_without_a_size_class_over_4_units_still_fails_and_names_the_class()
    {
        Prop(10f, 1.7f, null);
        var issue = PropIssues().ShouldHaveSingleItem();
        issue.Code.ShouldBe(ValidationCodes.ThemeModel);
        issue.Message.ShouldContain("larger than 4 units");
        issue.Message.ShouldContain("\"size_class\": \"large\"");
        Prop(3.9f, 1.7f, null);
        PropIssues().ShouldBeEmpty();
    }

    [Fact]
    public void A_size_class_outside_the_list_or_on_another_model_is_an_error()
    {
        Prop(3f, 1.7f, "huge");
        PropIssues().ShouldContain(i => i.Message.Contains("'size_class' must be one of large"));
        Edit(m =>
        {
            m.Remove(BigProp);
            m["model.monster.gel_slime"]![ThemeContract.SizeClassField] = ThemeContract.LargeSizeClass;
        });
        Check().ShouldHaveSingleItem().Message.ShouldContain("only a whole static prop");
    }

    private ModelFacts Facts(string key)
    {
        var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(_themes, "default", "asset-manifest.json")))!;
        return ModelFacts.Of(GltfFile.Load(Path.Combine(_themes, "default", manifest[key]!["file"]!.GetValue<string>())));
    }

    private IReadOnlyList<ValidationIssue> Check()
    {
        var load = ContentLoader.Load(Path.Combine(RepoRoot(), "content"));
        load.Database.ShouldNotBeNull();
        return ThemeCheck.Check(load.Database!, _themes, "default");
    }

    private void Edit(Action<JsonObject> change)
    {
        var path = Path.Combine(_themes, "default", "asset-manifest.json");
        var manifest = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        change(manifest);
        File.WriteAllText(path, manifest.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Game.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Game.sln not found");
    }
}
