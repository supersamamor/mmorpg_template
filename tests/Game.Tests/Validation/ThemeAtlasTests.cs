using System.Text.Json.Nodes;
using Game.Content.Loading;
using Game.Content.Validation;

namespace Game.Tests.Validation;

/// <summary>
/// <c>validate</c>'s check of atlas pieces in a theme manifest (T-1046, docs/THEMES.md "The game's theme and the UI atlas"): the game's theme is clean, and each
/// mistake in a copy of it is found with the file, the key and the reason. The client draws a piece it cannot read as a flat box, so only this check shows it.
/// </summary>
public class ThemeAtlasTests : IDisposable
{
    private const string Key = "ui.panel.frame";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "themeatlas-" + Guid.NewGuid().ToString("N"));
    private readonly string _themes;

    public ThemeAtlasTests()
    {
        _themes = Path.Combine(_root, "themes");
        var source = Path.Combine(RepoRoot(), "themes", "office");
        Directory.CreateDirectory(Path.Combine(_themes, "office", "ui"));
        File.Copy(Path.Combine(source, "asset-manifest.json"), Path.Combine(_themes, "office", "asset-manifest.json"));
        File.Copy(Path.Combine(source, "ui", "atlas.png"), Path.Combine(_themes, "office", "ui", "atlas.png"));
        // T-1089: the character image and the parts drawn on it, which the manifest names for every worn piece and appearance part, and default behind it (the
        // bodies play its humanoid library): the shipped chain, as the client reads it.
        var defaults = Path.Combine(RepoRoot(), "themes", "default");
        foreach (var file in Directory.GetFiles(defaults, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".import", StringComparison.Ordinal)))
        {
            var to = Path.Combine(_themes, "default", Path.GetRelativePath(defaults, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
        foreach (var file in Directory.GetFiles(Path.Combine(source, Game.Content.Themes.ThemeContract.CharacterFolder), "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".import", StringComparison.Ordinal)))
        {
            var to = Path.Combine(_themes, "office", Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    [Fact]
    public void The_games_theme_has_no_findings() => Check().ShouldBeEmpty();

    [Fact]
    public void The_shipped_chain_office_then_default_has_no_findings()
    {
        var load = ContentLoader.Load(Path.Combine(RepoRoot(), "content"));
        ThemeCheck.Check(load.Database!, Path.Combine(RepoRoot(), "themes"), "office").ShouldBeEmpty();
    }

    [Fact]
    public void A_region_outside_the_image_is_an_error_that_names_the_key_and_the_image()
    {
        Edit(m => m[Key]!["region"] = new JsonArray(1000, 0, 124, 124));
        var issue = Check().ShouldHaveSingleItem();
        issue.Severity.ShouldBe(ValidationSeverity.Error);
        issue.Code.ShouldBe(ValidationCodes.ThemeAtlas);
        issue.File.ShouldBe("themes/office/asset-manifest.json");
        issue.Line.ShouldBeGreaterThan(0);
        issue.Message.ShouldContain(Key);
        issue.Message.ShouldContain("lies outside");
        issue.Message.ShouldContain("ui/atlas.png");
    }

    [Fact]
    public void A_region_that_is_not_four_whole_numbers_is_an_error()
    {
        Edit(m => m[Key]!["region"] = new JsonArray(0, 0, 124));
        var issue = Check().ShouldHaveSingleItem();
        issue.Code.ShouldBe(ValidationCodes.ThemeAtlas);
        issue.Message.ShouldContain("'region' must be");
    }

    [Fact]
    public void Margins_larger_than_the_piece_are_an_error()
    {
        Edit(m => m[Key]!["margin"] = new JsonArray(100, 10, 100, 10));
        var issue = Check().ShouldHaveSingleItem();
        issue.Code.ShouldBe(ValidationCodes.ThemeAtlas);
        issue.Message.ShouldContain("do not fit");
    }

    [Fact]
    public void A_bad_density_a_bad_tile_and_a_bad_expand_are_each_an_error()
    {
        Edit(m =>
        {
            m[Key]!["density"] = 0;
            m[Key]!["tile"] = "yes";
            m[Key]!["expand"] = new JsonArray(0, 0, -1, 0);
        });
        var issues = Check();
        issues.Count.ShouldBe(3);
        issues.ShouldAllBe(i => i.Code == ValidationCodes.ThemeAtlas && i.Message.Contains(Key));
        issues.Select(i => i.Path).OrderBy(p => p, StringComparer.Ordinal).ShouldBe(new[] { Key + ".density", Key + ".expand", Key + ".tile" });
    }

    [Fact]
    public void Margins_without_a_region_are_an_error()
    {
        Edit(m => ((JsonObject)m[Key]!).Remove("region"));
        var issues = Check();
        issues.ShouldNotBeEmpty();
        issues.ShouldAllBe(i => i.Code == ValidationCodes.ThemeAtlas && i.Message.Contains("needs a 'region'"));
    }

    [Fact]
    public void A_region_in_a_file_that_is_not_a_png_is_an_error()
    {
        File.WriteAllText(Path.Combine(_themes, "office", "ui", "notes.txt"), "not an image");
        Edit(m => m[Key]!["file"] = "ui/notes.txt");
        var issue = Check().ShouldHaveSingleItem();
        issue.Code.ShouldBe(ValidationCodes.ThemeAtlas);
        issue.Message.ShouldContain("PNG");
    }

    private IReadOnlyList<ValidationIssue> Check()
    {
        var load = ContentLoader.Load(Path.Combine(RepoRoot(), "content"));
        load.Database.ShouldNotBeNull();
        return ThemeCheck.Check(load.Database!, _themes, "office");
    }

    private void Edit(Action<JsonObject> change)
    {
        var path = Path.Combine(_themes, "office", "asset-manifest.json");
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
