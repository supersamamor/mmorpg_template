using System.CommandLine;
using Game.Content.Loading;
using Game.Content.Maps;
using Game.Content.Themes;
using Game.Content.Validation;
using Game.Tools.Validation;

namespace Game.Tools.Commands;

/// <summary>
/// <c>validate [--content &lt;dir&gt;] [--schemas &lt;dir&gt;] [--theme &lt;name&gt;] [--format text|json]</c>: loads the content, runs every
/// validation rule, checks every document against its JSON Schema and every grid against its map scene (once the content loads) and prints the findings.
/// Exit code 0 when there are no errors (warnings allowed), 1 otherwise.
/// </summary>
internal static class ValidateCommand
{
    public static Command Create()
    {
        var contentOption = new Option<DirectoryInfo?>("--content") { Description = "Content directory (default: <repo>/content)" };
        var themeOption = new Option<string>("--theme") { Description = "Theme whose asset-manifest.json is checked", DefaultValueFactory = _ => "default" };
        var schemasOption = new Option<DirectoryInfo?>("--schemas") { Description = "Directory of *.schema.json files (default: schemas/ next to the content directory)" };
        var assetsOption = new Option<bool>("--assets") { Description = "Also print the theme's asset plan as a work list: what Meshy, ElevenLabs, hand and code still have to make (T-1085)" };
        var formatOption = new Option<string>("--format") { Description = "Output format: text or json", DefaultValueFactory = _ => "text" };
        formatOption.AcceptOnlyFromAmong("text", "json");

        var command = new Command("validate", "Validate all content and cross-references") { contentOption, schemasOption, themeOption, formatOption, assetsOption };
        command.SetAction(parse => Run(parse.GetValue(contentOption), parse.GetValue(schemasOption), parse.GetValue(themeOption)!, parse.GetValue(formatOption)!, parse.GetValue(assetsOption)));
        return command;
    }

    private static int Run(DirectoryInfo? contentDir, DirectoryInfo? schemasDir, string theme, string format, bool assets)
    {
        var content = contentDir?.FullName ?? Path.Combine(FindRepoRoot(), "content");
        var issues = Collect(content, schemasDir?.FullName ?? Path.GetFullPath(Path.Combine(content, "..", "schemas")), theme);
        Console.WriteLine(format == "json" ? ValidationReportFormatter.ToJson(issues) : ValidationReportFormatter.ToText(issues));
        var failed = issues.Any(i => i.Severity == ValidationSeverity.Error);
        if (assets) failed |= !PrintAssetPlan(content, theme);
        return failed ? 1 : 0;
    }

    /// <summary><c>--assets</c>: the theme's asset plan as a work list (docs/THEMES.md §8). False when the theme has no plan or the content does not load.</summary>
    private static bool PrintAssetPlan(string content, string theme)
    {
        var themes = Path.GetFullPath(Path.Combine(content, "..", "themes"));
        var path = AssetPlan.PathFor(themes, theme);
        if (!File.Exists(path))
        {
            Console.WriteLine($"--assets: the theme '{theme}' has no {AssetPlan.FileName}; the game's plan is in themes/office (run with --theme office)");
            return false;
        }
        var db = ContentBoot.Load(content, theme, themes, out _);
        if (db is null) return false;
        var chain = ThemeChain.Load(themes, theme);
        Console.WriteLine();
        Console.Write(AssetPlanReport.Build(AssetPlan.Load(path), AssetPlan.Uses(db, chain), chain, AssetPlan.SoundLines(themes, theme)).ToText());
        return true;
    }

    /// <summary>
    /// Every finding <c>validate</c> prints for <paramref name="content"/>. <paramref name="themes"/> is the themes folder (null: <c>themes/</c> next to the content); the content
    /// editor (T-801) checks a copy of the content in a temporary folder against the repository's themes.
    /// </summary>
    internal static IReadOnlyList<ValidationIssue> Collect(string content, string schemas, string theme, string? themes = null)
    {
        // The same load and checks the server runs at boot; the schema and map scene checks are the tools' extras.
        themes = Path.GetFullPath(themes ?? Path.Combine(content, "..", "themes"));
        var boot = ContentBoot.Check(content, theme, themes);
        if (boot.Database is null) return boot.Issues;
        var issues = boot.Issues.ToList();
        issues.AddRange(SchemaCheck.Check(Path.GetFullPath(content), schemas));
        issues.AddRange(MapSceneCheck.Check(boot.Database, Path.GetFullPath(content), themes, theme));
        issues.AddRange(MapProps.Check(themes, theme));   // T-1069: the hero props a map scene places
        issues.AddRange(ThemeCheck.Check(boot.Database, themes, theme));
        issues.AddRange(EffectRecipeCheck.Check(boot.Database, themes, theme));   // T-1092: effect recipes and the sprite sheet
        var plan = AssetPlan.PathFor(themes, theme);   // T-1085: a theme with an asset-plan.yaml
        if (File.Exists(plan)) issues.AddRange(SchemaCheck.CheckFile(plan, AssetPlanCheck.DisplayPath(theme), Path.Combine(schemas, AssetPlanSchema)));
        issues.AddRange(AssetPlanCheck.Validate(boot.Database, themes, theme));
        return issues;
    }

    /// <summary>The schema a theme's asset plan is checked against (generated from <c>AssetPlanDef</c>).</summary>
    internal const string AssetPlanSchema = "asset_plan.schema.json";

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Game.sln"))) return dir.FullName;
        throw new InvalidOperationException("Game.sln not found above the current directory; run from the repo or pass --content.");
    }
}
