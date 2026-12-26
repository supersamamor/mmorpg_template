using System.Text.Json;
using Game.Content.Loading;
using Game.Content.Maps;
using Game.Content.Registry;
using Game.Content.Validation.Rules;
using Game.Shared.Definitions;
using Game.Shared.Vocabulary;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Game.Content.Themes;

/// <summary>One use of a tracked asset key by content: the key, its plan kind, the definition and field that names it, and the content file it is in.</summary>
/// <param name="Key">The asset key, or for an animation the library's key and the animation id (<c>anim.blob.cast</c>).</param>
/// <param name="Kind">An "Asset plan kinds" term.</param>
/// <param name="Owner">The definition that uses it (<c>skill.ember_bolt</c>, <c>appearance</c>).</param>
/// <param name="Path">The field, in YAML key naming; for an animation also who plays it.</param>
/// <param name="File">The content file, relative to the content folder.</param>
public sealed record AssetUse(string Key, string Kind, string Owner, string Path, string File);

/// <summary>
/// A theme's asset plan (T-1085, docs/THEMES.md §8): <c>themes/&lt;theme&gt;/asset-plan.yaml</c>, one row for every model, scene, animation clip, effect, sound and
/// music key the content uses, with how it is made (<see cref="AssetRoutes"/>) and how far it is (<see cref="AssetPlanStatuses"/>). This class reads the plan, the
/// theme chain and the sound sheet, and collects the keys content uses; <see cref="AssetPlanCheck"/> compares them and <see cref="AssetPlanReport"/> lists the work.
/// </summary>
public static class AssetPlan
{
    /// <summary>The plan's file name inside its theme folder.</summary>
    public const string FileName = "asset-plan.yaml";

    /// <summary>The sound sheet inside a theme folder (docs/THEMES.md §5).</summary>
    public const string SoundSheet = "audio/sounds.yaml";

    /// <summary>The placeholder theme every chain ends with.</summary>
    public const string DefaultTheme = "default";

    /// <summary>The plan of <paramref name="theme"/>.</summary>
    public static string PathFor(string themesDir, string theme) => Path.Combine(themesDir, theme, FileName);

    /// <summary>The key prefix of each kind; an animation row is a library key (<c>anim.</c>) and a clip.</summary>
    public static readonly IReadOnlyDictionary<string, string> PrefixOfKind = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [AssetPlanKinds.Model] = AssetKeyPrefixes.Model,
        [AssetPlanKinds.Scene] = AssetKeyPrefixes.Scene,
        [AssetPlanKinds.Animation] = AssetKeyPrefixes.Anim,
        [AssetPlanKinds.Vfx] = AssetKeyPrefixes.Vfx,
        [AssetPlanKinds.Sfx] = AssetKeyPrefixes.Sfx,
        [AssetPlanKinds.Ambience] = AssetKeyPrefixes.Ambience,
        [AssetPlanKinds.Music] = AssetKeyPrefixes.Music,
    };

    /// <summary>The plan kind of a key by its prefix, or null for a key the plan does not track (icons, portraits, UI: T-1061 tracks the icons).</summary>
    public static string? KindOf(string key) =>
        PrefixOfKind.FirstOrDefault(p => key.StartsWith(p.Value, StringComparison.Ordinal)).Key;

    /// <summary>Reads a plan; throws <see cref="InvalidDataException"/> with the file and the reason when it cannot be read.</summary>
    public static AssetPlanDef Load(string path)
    {
        if (!File.Exists(path)) throw new InvalidDataException($"{path} does not exist");
        return Parse(File.ReadAllText(path), path);
    }

    /// <summary>Reads a plan from text; <paramref name="where"/> names it in errors.</summary>
    public static AssetPlanDef Parse(string yaml, string where)
    {
        try
        {
            return YamlSetup.BuildDeserializer().Deserialize<AssetPlanDef?>(yaml) ?? new AssetPlanDef();
        }
        catch (YamlException e)
        {
            throw new InvalidDataException($"{where}:{e.Start.Line}:{e.Start.Column}: {(e.InnerException ?? e).Message}", e);
        }
    }

    /// <summary>
    /// The sound sheet's lines, key → prompt: the theme's own <see cref="SoundSheet"/>, else <c>default</c>'s (as <c>tools/soundgen</c> reads it). Empty when there
    /// is none.
    /// </summary>
    public static IReadOnlyDictionary<string, string> SoundLines(string themesDir, string theme)
    {
        var lines = new Dictionary<string, string>(StringComparer.Ordinal);
        var file = new[] { theme, DefaultTheme }.Select(t => Path.Combine(themesDir, t, SoundSheet)).FirstOrDefault(File.Exists);
        if (file is null) return lines;
        var stream = new YamlStream();
        using (var reader = new StringReader(File.ReadAllText(file))) stream.Load(reader);
        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root) return lines;
        if (!root.Children.TryGetValue(new YamlScalarNode("sounds"), out var sounds) || sounds is not YamlMappingNode map) return lines;
        foreach (var (keyNode, value) in map.Children)
        {
            if (keyNode is not YamlScalarNode { Value: { } key }) continue;
            var prompt = value is YamlMappingNode entry && entry.Children.TryGetValue(new YamlScalarNode("prompt"), out var p) && p is YamlScalarNode { Value: { } text } ? text.Trim() : "";
            lines[key] = prompt;
        }
        return lines;
    }

    /// <summary>
    /// Every use of a tracked key by the content: the asset keys of <see cref="ContentWalker.Assets"/> and of <c>appearance.yaml</c> whose prefix the plan
    /// tracks, and for every skill with an <c>animation_id</c> the clip it needs on the library of each rig that uses the skill (the players' body models for a
    /// skill a job teaches or no monster uses; the monster's model for a monster skill), as the theme chain resolves them. T-1069: and the <c>model.prop.*</c> keys
    /// the map scenes of the chain's themes place (<see cref="MapProps"/>), each owned by its scene.
    /// </summary>
    public static IReadOnlyList<AssetUse> Uses(ContentDatabase db, ThemeChain chain)
    {
        var uses = new List<AssetUse>();
        string FileOf(string owner) => db.SourceOf(owner)?.File.Replace('\\', '/') ?? ContentLayout.AppearanceFile;

        void Add(string owner, string path, string? key)
        {
            if (string.IsNullOrEmpty(key) || KindOf(key!) is not { } kind || kind == AssetPlanKinds.Animation) return;
            uses.Add(new AssetUse(key!, kind, owner, path, FileOf(owner)));
        }

        foreach (var a in ContentWalker.Assets(db)) Add(a.Owner, a.Path, a.Key);
        const string appearance = "appearance";
        foreach (var (gender, g) in db.Appearance.Genders)
        {
            uses.Add(new AssetUse(g.BodyModelAssetKey, AssetPlanKinds.Model, appearance, $"genders.{gender}.body_model_asset_key", ContentLayout.AppearanceFile));
            for (var i = 0; i < g.Faces.Count; i++)
                uses.Add(new AssetUse(g.Faces[i].ModelAssetKey, AssetPlanKinds.Model, appearance, $"genders.{gender}.faces[{i}].model_asset_key", ContentLayout.AppearanceFile));
            for (var i = 0; i < g.Hairstyles.Count; i++)
                uses.Add(new AssetUse(g.Hairstyles[i].ModelAssetKey, AssetPlanKinds.Model, appearance, $"genders.{gender}.hairstyles[{i}].model_asset_key", ContentLayout.AppearanceFile));
        }
        // T-1069: the hero props the map scenes of the chain place (map prop markers): each scene is the owner of its props.
        foreach (var theme in chain.Themes)
            foreach (var (shown, full) in MapProps.Scenes(chain.ThemesDir, theme))
                foreach (var prop in MapProps.Read(File.ReadAllText(full)))
                    if (KindOf(prop.Key) == AssetPlanKinds.Model) uses.Add(new AssetUse(prop.Key, AssetPlanKinds.Model, shown, $"{prop.Node}.{MapProps.MetaKey}", shown));
        uses.RemoveAll(u => string.IsNullOrEmpty(u.Key));

        var playerLibraries = db.Appearance.Genders.Values.Select(g => chain.LibraryOf(g.BodyModelAssetKey)).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var taught = db.Jobs.All.SelectMany(j => j.Skills.Select(s => s.SkillId)).ToHashSet(StringComparer.Ordinal);
        var monsterUsers = new Dictionary<string, List<MonsterDef>>(StringComparer.Ordinal);
        foreach (var m in db.Monsters.All)
            foreach (var skillId in m.Ai.Skills.Select(s => s.SkillId).Concat(m.Phases.SelectMany(p => p.Skills.Select(s => s.SkillId))).Distinct(StringComparer.Ordinal))
            {
                if (!monsterUsers.TryGetValue(skillId, out var list)) monsterUsers[skillId] = list = new List<MonsterDef>();
                list.Add(m);
            }

        foreach (var skill in db.Skills.All)
        {
            if (string.IsNullOrEmpty(skill.AnimationId)) continue;
            var users = new List<(string Library, string Who)>();
            var byMonsters = monsterUsers.GetValueOrDefault(skill.Id);
            if (taught.Contains(skill.Id) || byMonsters is null)
                users.AddRange(playerLibraries.Select(l => (l, "players")));
            foreach (var m in byMonsters ?? new List<MonsterDef>())
                if (chain.LibraryOf(m.ModelAssetKey ?? chain.Fallback("monster") ?? "") is { } library) users.Add((library, m.Id));
            foreach (var group in users.GroupBy(u => u.Library, StringComparer.Ordinal))
                uses.Add(new AssetUse(group.Key + "." + skill.AnimationId, AssetPlanKinds.Animation, skill.Id,
                    $"animation_id ({string.Join(", ", group.Select(u => u.Who).Distinct(StringComparer.Ordinal))})", FileOf(skill.Id)));
        }
        return uses;
    }
}

/// <summary>
/// The manifests of a theme and <c>default</c> behind it (the client's lookup order, ARCHITECTURE §7.7), read for what the asset plan needs: which theme answers a
/// key, with a file or as a variant, a model's rig library, and a library's clips.
/// </summary>
public sealed class ThemeChain
{
    private readonly List<(string Theme, Dictionary<string, JsonElement> Entries)> _manifests = new();

    private ThemeChain(string theme, string themesDir)
    {
        Theme = theme;
        ThemesDir = themesDir;
    }

    /// <summary>The theme the chain starts with.</summary>
    public string Theme { get; }

    /// <summary>The folder that holds the theme folders.</summary>
    public string ThemesDir { get; }

    /// <summary>The themes whose manifests were read, in lookup order.</summary>
    public IEnumerable<string> Themes => _manifests.Select(m => m.Theme);

    /// <summary>Reads <paramref name="theme"/>'s manifest and <c>default</c>'s; a missing manifest is left out.</summary>
    public static ThemeChain Load(string themesDir, string theme)
    {
        var chain = new ThemeChain(theme, themesDir);
        foreach (var name in theme == AssetPlan.DefaultTheme ? new[] { theme } : new[] { theme, AssetPlan.DefaultTheme })
        {
            var path = Path.Combine(themesDir, name, "asset-manifest.json");
            if (!File.Exists(path)) continue;
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var entries = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
                if (property.Value.ValueKind == JsonValueKind.Object) entries[property.Name] = property.Value.Clone();
            chain._manifests.Add((name, entries));
        }
        return chain;
    }

    /// <summary>The first theme of the chain that has <paramref name="key"/>, with its entry; null when none has it.</summary>
    public (string Theme, JsonElement Entry)? Find(string key)
    {
        foreach (var (theme, entries) in _manifests)
            if (entries.TryGetValue(key, out var entry)) return (theme, entry);
        return null;
    }

    /// <summary>
    /// True when a theme other than <c>default</c> answers <paramref name="key"/> (the game's own asset, not the template's placeholder). A copy of default's
    /// placeholder on the theme's character image (T-1089, <see cref="ThemeContract.CharacterPlaceholderFolder"/>) is still the placeholder.
    /// </summary>
    public bool InGameTheme(string key) => Find(key) is { } found && found.Theme != AssetPlan.DefaultTheme && !ThemeContract.IsPlaceholderCopy(Text(found.Entry, "file"));

    /// <summary>What the client plays for <paramref name="key"/> now: <c>office: models/monster/x.glb</c>, <c>default: variant of model.monster.y</c>, or <c>missing</c>.</summary>
    public string Now(string key)
    {
        if (Find(key) is not { } found) return "missing";
        if (EffectRecipe.Read(found.Entry, out _) is { } recipe) return $"{found.Theme}: {recipe.Family} recipe";   // T-1092: played by the effect batch
        if (Text(found.Entry, "file") is { } file)
            return ThemeContract.IsPlaceholderCopy(file) ? $"{found.Theme}: {file} (default's placeholder on the character image)" : $"{found.Theme}: {file}";
        if (found.Entry.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array && files.GetArrayLength() > 0)
            return $"{found.Theme}: {files[0].GetString()}{(files.GetArrayLength() > 1 ? $" and {files.GetArrayLength() - 1} more" : "")}";
        return Text(found.Entry, "variant_of") is { } of ? $"{found.Theme}: variant of {of}" : found.Theme;
    }

    /// <summary>The key of the animation library a model plays (its <c>anims</c>, following <c>variant_of</c>), or null for a model without one.</summary>
    public string? LibraryOf(string modelKey)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var key = modelKey; !string.IsNullOrEmpty(key) && seen.Add(key);)
        {
            if (Find(key) is not { } found) return null;
            if (Text(found.Entry, "anims") is { } anims) return anims;
            key = Text(found.Entry, "variant_of") ?? "";
        }
        return null;
    }

    /// <summary>The animation ids a library maps to clips (its <c>clips</c>); empty when the library is unknown.</summary>
    public IReadOnlySet<string> ClipsOf(string libraryKey)
    {
        var clips = new HashSet<string>(StringComparer.Ordinal);
        if (Find(libraryKey) is { } found && found.Entry.TryGetProperty("clips", out var map) && map.ValueKind == JsonValueKind.Object)
            foreach (var clip in map.EnumerateObject()) clips.Add(clip.Name);
        return clips;
    }

    /// <summary>The manifest's <c>fallbacks</c> entry <paramref name="name"/> (<c>monster</c>, <c>player</c>), first in the chain.</summary>
    public string? Fallback(string name) =>
        Find("fallbacks") is { } found && found.Entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string? Text(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
