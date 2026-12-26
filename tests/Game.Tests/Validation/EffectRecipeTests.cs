using System.Text.Json;
using System.Text.Json.Nodes;
using Game.Content.Themes;
using Game.Content.Validation;
using Game.Tests.World;

namespace Game.Tests.Validation;

/// <summary>
/// T-1092 (D-1091 choice 2 B, docs/THEMES.md "Effect recipes"): an effect key's manifest entry as a recipe, read the same way by validate and the client, checked at
/// load (<see cref="EffectRecipeCheck"/>): the fields, the sheet, and every vfx key content uses playing something in the chain.
/// </summary>
public sealed class EffectRecipeTests : IDisposable
{
    private readonly string _themes = Path.Combine(Path.GetTempPath(), "fx-recipes-" + Guid.NewGuid().ToString("N"));

    public EffectRecipeTests()
    {
        Directory.CreateDirectory(Path.Combine(_themes, "default", "vfx"));
        File.Copy(Path.Combine(RepoRoot(), "themes", "default", "vfx", "fx_sheet.png"), Path.Combine(_themes, "default", "vfx", "fx_sheet.png"));
        Write(new JsonObject
        {
            ["vfx.fx_sheet"] = new JsonObject { ["file"] = "vfx/fx_sheet.png", ["render"] = EffectRecipe.SheetRole },
            ["vfx.skill.bolt.fire"] = Recipe("""{"family":"bolt","colors":["#f7bb30","#ff7f8c"],"motif":"flame","size":1.2}"""),
        });
    }

    public void Dispose()
    {
        if (Directory.Exists(_themes)) Directory.Delete(_themes, recursive: true);
    }

    private static JsonObject Recipe(string fx) => new() { [EffectRecipe.Field] = JsonNode.Parse(fx) };

    private static EffectRecipe? Read(string fx, out string? error)
    {
        using var doc = JsonDocument.Parse("{\"fx\":" + fx + "}");
        return EffectRecipe.Read(doc.RootElement, out error);
    }

    [Fact]
    public void A_recipe_reads_its_family_colours_motif_size_and_lasting_place()
    {
        var recipe = Read("""{"family":"debuff","colors":["#8E6BBF","#ff7f8c"],"motif":"snowflake","size":0.5,"lasting":"head"}""", out var error).ShouldNotBeNull(error);
        recipe.Family.ShouldBe("debuff");
        recipe.Colors.ShouldBe(["#8e6bbf", "#ff7f8c"]);
        recipe.Motif.ShouldBe("snowflake");
        recipe.Cell.ShouldBe(15, "the sheet's last cell");
        recipe.Size.ShouldBe(0.5);
        recipe.Lasting.ShouldBe("head");
    }

    [Fact]
    public void A_recipe_with_only_a_family_takes_the_family_s_motif_and_no_colours()
    {
        var recipe = Read("""{"family":"heal"}""", out _).ShouldNotBeNull();
        recipe.Motif.ShouldBe("heart");
        recipe.Colors.ShouldBeEmpty();
        recipe.Size.ShouldBe(1);
        recipe.Lasting.ShouldBeNull();
        foreach (var family in EffectRecipe.Families) EffectRecipe.Motifs.ShouldContain(EffectRecipe.DefaultMotif(family));
    }

    [Theory]
    [InlineData("""7""", "must be an object")]
    [InlineData("""{"colors":["#ffffff"]}""", "fx.family")]
    [InlineData("""{"family":"sparkles"}""", "fx.family")]
    [InlineData("""{"family":"bolt","colors":[]}""", "1 to 3")]
    [InlineData("""{"family":"bolt","colors":["#fff","#000000"]}""", "#rrggbb")]
    [InlineData("""{"family":"bolt","colors":["#111111","#222222","#333333","#444444"]}""", "1 to 3")]
    [InlineData("""{"family":"bolt","motif":"skull"}""", "fx.motif")]
    [InlineData("""{"family":"bolt","size":9}""", "fx.size")]
    [InlineData("""{"family":"bolt","size":"big"}""", "fx.size")]
    [InlineData("""{"family":"shield","lasting":"forever"}""", "fx.lasting")]
    [InlineData("""{"family":"bolt","colour":["#ffffff"]}""", "unknown field 'colour'")]
    public void A_malformed_recipe_says_what_is_wrong(string fx, string says)
    {
        Read(fx, out var error).ShouldBeNull();
        error.ShouldNotBeNull().ShouldContain(says);
    }

    [Fact]
    public void A_good_chain_passes()
    {
        Check().ShouldBeEmpty();
    }

    [Fact]
    public void Validate_reports_a_malformed_recipe_a_recipe_beside_a_file_and_a_recipe_on_a_non_effect_key()
    {
        Edit(m =>
        {
            m["vfx.skill.bolt.fire"] = Recipe("""{"family":"bolt","motif":"skull"}""");
            m["vfx.skill.burst.fire"] = new JsonObject { ["file"] = "vfx/burst.tscn", ["fx"] = JsonNode.Parse("""{"family":"burst"}""") };
            m["model.prop.crate"] = Recipe("""{"family":"burst"}""");
        });
        var issues = Check();
        issues.ShouldAllBe(i => i.Code == ValidationCodes.ThemeEffect && i.Severity == ValidationSeverity.Error);
        issues.ShouldContain(i => i.Message.Contains("vfx.skill.bolt.fire") && i.Message.Contains("fx.motif"));
        issues.ShouldContain(i => i.Message.Contains("vfx.skill.burst.fire") && i.Message.Contains("both a 'file'"));
        issues.ShouldContain(i => i.Message.Contains("model.prop.crate") && i.Message.Contains("only an effect key"));
    }

    [Fact]
    public void A_chain_with_recipes_needs_a_square_sprite_sheet()
    {
        Edit(m => m.Remove("vfx.fx_sheet"));
        Check().ShouldHaveSingleItem().Message.ShouldContain("no sprite sheet");

        Edit(m => m["vfx.fx_sheet"] = new JsonObject { ["file"] = "vfx/other.png", ["render"] = EffectRecipe.SheetRole });
        Check().ShouldHaveSingleItem().Message.ShouldContain("is not there");

        File.Copy(Path.Combine(RepoRoot(), "themes", "office", "ui", "atlas.png"), Path.Combine(_themes, "default", "vfx", "other.png"));
        Check().ShouldHaveSingleItem().Message.ShouldContain("256x256");
    }

    [Fact]
    public void A_vfx_key_content_uses_must_play_something_a_recipe_or_a_scene_that_is_there()
    {
        // The content names vfx.skill.bolt.fire (Ember Bolt): listed with neither a recipe nor a file that is there, it plays nothing.
        Edit(m => m["vfx.skill.bolt.fire"] = new JsonObject { ["file"] = "vfx/gone.tscn" });
        Check().ShouldContain(i => i.Path == "vfx.skill.bolt.fire" && i.Message.Contains("plays it"));
    }

    [Fact]
    public void The_repository_s_themes_have_good_recipes_a_sheet_each_and_every_vfx_key_of_the_content_plays()
    {
        var content = TestGrids.SampleContent;
        var themes = Path.Combine(RepoRoot(), "themes");
        EffectRecipeCheck.Check(content, themes, "default").ShouldBeEmpty();
        EffectRecipeCheck.Check(content, themes, "office").ShouldBeEmpty();
        // The game's theme gives every key of batch a's families a recipe of its own (D-1091 keys.html), and restyles the death.
        using var office = JsonDocument.Parse(File.ReadAllText(Path.Combine(themes, "office", "asset-manifest.json")));
        var keys = ThemeCheck.KeysContentUses(content).Where(k => k.StartsWith("vfx.", StringComparison.Ordinal)).ToList();
        string[] batchA = ["vfx.skill.bolt.", "vfx.skill.burst.", "vfx.skill.strike.", "vfx.skill.heal.", "vfx.skill.buff.", "vfx.skill.debuff.", "vfx.status.buff.", "vfx.status.debuff.", "vfx.status.heal."];
        var mine = keys.Where(k => batchA.Any(p => k.StartsWith(p, StringComparison.Ordinal))).ToList();
        mine.Count.ShouldBe(34);
        foreach (var key in mine)
        {
            var recipe = EffectRecipe.Read(office.RootElement.GetProperty(key), out var error).ShouldNotBeNull(key + ": " + error);
            key.Split('.')[2].ShouldBe(recipe.Family, key + " is named for its family");
            recipe.Colors.ShouldNotBeEmpty(key);
        }
        EffectRecipe.Read(office.RootElement.GetProperty("vfx.death.generic"), out _).ShouldNotBeNull().Family.ShouldBe(EffectRecipe.Death);
        // One small picture a theme for every effect (D-1091: 256 KB in memory with mipmaps); on disk well under its own budget.
        foreach (var theme in new[] { "default", "office" })
            new FileInfo(Path.Combine(themes, theme, "vfx", "fx_sheet.png")).Length.ShouldBeLessThan(48 * 1024, theme);
    }

    private IReadOnlyList<ValidationIssue> Check() => EffectRecipeCheck.Check(TestGrids.SampleContent, _themes, "default");

    private void Write(JsonObject manifest) =>
        File.WriteAllText(Path.Combine(_themes, "default", "asset-manifest.json"), manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

    private void Edit(Action<JsonObject> change)
    {
        var path = Path.Combine(_themes, "default", "asset-manifest.json");
        var manifest = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        change(manifest);
        Write(manifest);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Game.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
