using System.Text.Json;
using Game.Content.Registry;
using Game.Content.Themes;

namespace Game.Content.Validation;

/// <summary>
/// T-1092: <c>validate</c>'s check of a theme chain's effect recipes (docs/THEMES.md "Effect recipes", <see cref="EffectRecipe"/>). It reads the manifests only.
/// <list type="bullet">
/// <item>An <c>fx</c> entry is a <c>vfx.*</c> key, has no <c>file</c> beside it, and is a valid recipe (family, colours, motif, size, lasting).</item>
/// <item>A chain with any recipe has a sprite sheet: an entry with the render role <see cref="EffectRecipe.SheetRole"/> whose PNG is there and
/// <see cref="EffectRecipe.SheetSize"/> pixels square.</item>
/// <item>Every vfx key content names plays something in the chain: the first layer that lists it with a recipe or with a file that is there.</item>
/// </list>
/// </summary>
public static class EffectRecipeCheck
{
    private const string DefaultTheme = "default";
    private const string RenderField = "render";
    private static readonly byte[] PngSignature = { 137, 80, 78, 71, 13, 10, 26, 10 };

    /// <summary>The findings for <paramref name="theme"/> and, when it is another theme, <c>default</c> behind it.</summary>
    public static IReadOnlyList<ValidationIssue> Check(ContentDatabase database, string themesDir, string theme)
    {
        var issues = new List<ValidationIssue>();
        var chain = new List<(string Theme, string Display, JsonDocument Doc)>();
        foreach (var name in theme == DefaultTheme ? new[] { DefaultTheme } : new[] { theme, DefaultTheme })
        {
            var path = AssetManifest.PathFor(themesDir, name);
            if (!File.Exists(path)) continue;
            try
            {
                var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.ValueKind == JsonValueKind.Object) chain.Add((name, $"themes/{name}/asset-manifest.json", doc));
            }
            catch (JsonException)
            {
                // the content boot reports a manifest that is not JSON
            }
        }
        if (chain.Count == 0) return issues;

        void Error(string display, string path, string message) => issues.Add(new ValidationIssue(ValidationSeverity.Error, display, 0, 0, path, ValidationCodes.ThemeEffect, message));

        var anyRecipe = false;
        foreach (var (_, display, doc) in chain)
        {
            foreach (var property in doc.RootElement.EnumerateObject())
            {
                if (!EffectRecipe.Has(property.Value)) continue;
                anyRecipe = true;
                var key = property.Name;
                if (!key.StartsWith(EffectRecipe.KeyPrefix, StringComparison.Ordinal))
                    Error(display, key + "." + EffectRecipe.Field, $"{key}: only an effect key ({EffectRecipe.KeyPrefix}*) can be a recipe");
                if (property.Value.TryGetProperty("file", out _))
                    Error(display, key + "." + EffectRecipe.Field, $"{key}: has both a 'file' and an '{EffectRecipe.Field}' recipe; keep one (a scene, or a recipe the effect batch plays)");
                if (EffectRecipe.Read(property.Value, out var error) is null)
                    Error(display, key + "." + EffectRecipe.Field, $"{key}: {error}");
            }
        }

        if (anyRecipe)
        {
            string? sheet = null;
            foreach (var (name, display, doc) in chain)
            {
                foreach (var property in doc.RootElement.EnumerateObject())
                {
                    if (property.Value.ValueKind != JsonValueKind.Object || !property.Value.TryGetProperty(RenderField, out var role) || role.ValueKind != JsonValueKind.String
                        || role.GetString() != EffectRecipe.SheetRole) continue;
                    var file = property.Value.TryGetProperty("file", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
                    var full = file is null ? null : Path.Combine(themesDir, name, file.Replace('/', Path.DirectorySeparatorChar));
                    if (full is null || !File.Exists(full))
                    {
                        Error(display, property.Name, $"{property.Name}: the sprite sheet's file '{file}' is not there; run tools/themegen");
                    }
                    else if (PngSide(full) is not { } side || side != (EffectRecipe.SheetSize, EffectRecipe.SheetSize))
                    {
                        Error(display, property.Name, $"{property.Name}: the sprite sheet must be a {EffectRecipe.SheetSize}x{EffectRecipe.SheetSize} PNG ({EffectRecipe.SheetCells}x{EffectRecipe.SheetCells} cells)");
                    }
                    sheet ??= property.Name;
                }
                if (sheet is not null) break;
            }
            if (sheet is null)
                Error(chain[0].Display, EffectRecipe.SheetRole, $"the theme has effect recipes but no sprite sheet: an entry with \"{RenderField}\": \"{EffectRecipe.SheetRole}\" (tools/themegen draws it)");
        }

        // Every vfx key content names plays something: the first layer that lists it decides, a recipe or a file that is there.
        foreach (var key in ThemeCheck.KeysContentUses(database).Where(k => k.StartsWith(EffectRecipe.KeyPrefix, StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal))
        {
            var listed = false;
            var plays = false;
            foreach (var (name, _, doc) in chain)
            {
                if (!doc.RootElement.TryGetProperty(key, out var entry) || entry.ValueKind != JsonValueKind.Object) continue;
                listed = true;
                if (EffectRecipe.Has(entry))
                {
                    plays = EffectRecipe.Read(entry, out _) is not null;
                    break;
                }
                if (entry.TryGetProperty("file", out var file) && file.ValueKind == JsonValueKind.String
                    && File.Exists(Path.Combine(themesDir, name, file.GetString()!.Replace('/', Path.DirectorySeparatorChar))))
                {
                    plays = true;
                    break;
                }
                if (entry.TryGetProperty("variant_of", out _)) { plays = true; break; }   // ThemeCheck checks variants
            }
            if (listed && !plays)
                Error(chain[0].Display, key, $"{key}: content uses it but no theme of the chain plays it (no recipe, no scene file); add an '{EffectRecipe.Field}' recipe");
        }
        foreach (var (_, _, doc) in chain) doc.Dispose();
        return issues;
    }

    /// <summary>The width and height of a PNG from its header, or null for a file that is not one.</summary>
    private static (int Width, int Height)? PngSide(string path)
    {
        var head = new byte[24];
        using (var stream = File.OpenRead(path))
            if (stream.Read(head, 0, head.Length) < head.Length) return null;
        if (!head.AsSpan(0, 8).SequenceEqual(PngSignature)) return null;
        static int Big(byte[] b, int at) => (b[at] << 24) | (b[at + 1] << 16) | (b[at + 2] << 8) | b[at + 3];
        return (Big(head, 16), Big(head, 20));
    }
}
