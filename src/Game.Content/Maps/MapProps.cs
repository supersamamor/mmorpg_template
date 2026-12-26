using System.Text.Json;
using System.Text.RegularExpressions;
using Game.Content.Themes;
using Game.Content.Validation;

namespace Game.Content.Maps;

/// <summary>One map prop marker of a map scene: the node's name and the model key it names.</summary>
/// <param name="Node">The marker node's name in the scene.</param>
/// <param name="Key">The <c>model.prop.*</c> key, resolved by the theme chain like every model.</param>
/// <param name="Line">The 1-based line of the key in the scene file.</param>
public sealed record MapProp(string Node, string Key, int Line);

/// <summary>
/// T-1069: <b>map prop markers</b> (docs/VOCABULARY.md "Map prop markers", THEMES.md §6.5). A map scene places a hero prop, a model of the theme (a parked train
/// car, a crane), as an empty <c>Node3D</c> with the metadata <see cref="MetaKey"/> naming its asset key, never a path: the client instances the key's model there
/// (its <c>Body_LOD0</c>), so only the manifest maps keys to files (CLAUDE.md rule 3). A prop is look only: it sits on cells the scene's collision already blocks,
/// and the grid never sees it. This reads the markers out of a scene's text without Godot, for <c>validate</c> and the asset plan.
/// </summary>
public static class MapProps
{
    /// <inheritdoc cref="MapPropMarker.MetaKey"/>
    public const string MetaKey = MapPropMarker.MetaKey;

    private static readonly Regex NodeHead = new(@"^\[node name=""([^""]+)""", RegexOptions.CultureInvariant);
    private static readonly Regex Meta = new(@"^metadata/" + MetaKey + @" = ""([^""]*)""", RegexOptions.CultureInvariant);

    /// <summary>The markers of a scene's text, in file order.</summary>
    public static IReadOnlyList<MapProp> Read(string sceneText)
    {
        var props = new List<MapProp>();
        var node = string.Empty;
        var lines = sceneText.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var head = NodeHead.Match(lines[i]);
            if (head.Success)
            {
                node = head.Groups[1].Value;
                continue;
            }
            var meta = Meta.Match(lines[i]);
            if (meta.Success) props.Add(new MapProp(node, meta.Groups[1].Value, i + 1));
        }
        return props;
    }

    /// <summary>The map scenes (<c>scene.*</c> entries with a <c>.tscn</c> file) of one theme's manifest: (theme-relative file, path under the themes folder).</summary>
    public static IReadOnlyList<(string Shown, string Full)> Scenes(string themesDir, string theme)
    {
        var scenes = new List<(string, string)>();
        var manifest = AssetManifest.PathFor(themesDir, theme);
        if (!File.Exists(manifest)) return scenes;
        using var document = JsonDocument.Parse(File.ReadAllText(manifest));
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (!property.Name.StartsWith(Game.Shared.Vocabulary.AssetKeyPrefixes.Scene, StringComparison.Ordinal) || property.Value.ValueKind != JsonValueKind.Object
                || !property.Value.TryGetProperty("file", out var file) || file.ValueKind != JsonValueKind.String) continue;
            var relative = file.GetString()!;
            if (!relative.EndsWith(".tscn", StringComparison.Ordinal)) continue;
            var full = Path.Combine(themesDir, theme, relative.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(full)) scenes.Add(($"themes/{theme}/{relative}", full));
        }
        return scenes;
    }

    /// <summary>
    /// <c>validate</c>'s check of the markers in every map scene of <paramref name="theme"/> and <c>default</c> behind it: each names a <c>model.prop.*</c>
    /// key that the theme of its scene, or <c>default</c> behind it, gives a model file that exists (a prop has no stand-in: a marker the client cannot fill
    /// would leave a hole in a scene that was drawn round it).
    /// </summary>
    public static IReadOnlyList<ValidationIssue> Check(string themesDir, string theme)
    {
        var issues = new List<ValidationIssue>();
        foreach (var name in theme == AssetPlan.DefaultTheme ? new[] { theme } : new[] { theme, AssetPlan.DefaultTheme })
        {
            var chain = ThemeChain.Load(themesDir, name);
            foreach (var (shown, full) in Scenes(themesDir, name))
            {
                foreach (var prop in Read(File.ReadAllText(full)))
                {
                    void Fail(string why) => issues.Add(new ValidationIssue(ValidationSeverity.Error, shown, prop.Line, 1, prop.Node, ValidationCodes.MapProp,
                        $"{shown}: the map prop marker '{prop.Node}' names '{prop.Key}': {why}"));
                    if (!prop.Key.StartsWith(ThemeContract.PropPrefix, StringComparison.Ordinal))
                    {
                        Fail($"a map prop is a {ThemeContract.PropPrefix}* key");
                        continue;
                    }
                    if (chain.Find(prop.Key) is not { } found)
                    {
                        Fail("no manifest of the theme chain has it");
                        continue;
                    }
                    var file = found.Entry.TryGetProperty("file", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
                    if (file is null || !File.Exists(Path.Combine(themesDir, found.Theme, file.Replace('/', Path.DirectorySeparatorChar))))
                        Fail($"themes/{found.Theme} gives it no model file that exists (a map prop has no variant or stand-in)");
                }
            }
        }
        return issues;
    }
}
