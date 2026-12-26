using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Game.Content.Themes;
using Game.ThemeGen;

namespace Game.MeshGen;

/// <summary>The provenance and licence of one generated model in a theme (like a sound's in <c>audio/licences.json</c>).</summary>
public sealed record ModelRecord(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("service")] string Service,
    [property: JsonPropertyName("task_id")] string TaskId,
    [property: JsonPropertyName("ai_model")] string AiModel,
    [property: JsonPropertyName("texture_model")] string TextureModel,
    [property: JsonPropertyName("date")] string Date,
    [property: JsonPropertyName("source")] string Source,
    [property: JsonPropertyName("concept")] string Concept,
    [property: JsonPropertyName("concept_sha256")] string ConceptSha256,
    [property: JsonPropertyName("prompt")] string Prompt,
    [property: JsonPropertyName("negative_prompt")] string NegativePrompt,
    [property: JsonPropertyName("sent_prompt")] string SentPrompt,
    [property: JsonPropertyName("licence")] string Licence,
    [property: JsonPropertyName("credits")] int Credits,
    [property: JsonPropertyName("triangles")] int Triangles,
    [property: JsonPropertyName("texture")] int Texture,
    [property: JsonPropertyName("hand_work")] string HandWork,
    [property: JsonPropertyName("sha256")] string Sha256);

/// <summary>
/// Writes an accepted model into a theme: the file, its manifest entry under the existing key, and its record in <c>models/licences.json</c>. The manifest is written
/// the way <c>tools/themegen</c> writes the theme's (keys in ordinal order, the <c>audio</c> table last, <see cref="Pack.ManifestJson"/>), and themegen keeps the
/// <c>model.*</c> entries it finds, so <c>themegen --check</c> stays exact.
/// </summary>
public static class ThemeWriter
{
    public const string RecordsPath = "models/licences.json";

    /// <summary>The concept line of a model made from its card's words (text to 3D): the card has no drawing.</summary>
    public const string NoConcept = "none: the approved card has no drawing; made by text to 3D from the prompt below";

    /// <summary>What was sent for such a model: the prompt (text to 3D takes no negative prompt).</summary>
    public const string SentTextPrompt = "the prompt, to text to 3D (it takes no negative prompt)";

    /// <summary>The hand work every generated model still waits for (ADR-006 point 7), until a person has done it and changed the record.</summary>
    public const string HandWorkWorn = "not done: to be painted onto the shared character image (THEMES §1.9, one draw call a character), then named in the manifest with its attach point; small details by hand (ADR-006 point 7)";

    /// <summary>A worn piece once <c>meshgen pack</c> has put it on the character image (T-1089): what is still left for a person.</summary>
    public const string HandWorkPacked = "packed onto the character image by meshgen pack (T-1089: its texture scaled into a 128 cell of character/character.png); still to do: small details by hand (ADR-006 point 7) and its placement checked on the hand-built chibi bodies";

    public const string HandWorkBody = "a generated base body (T-1103), bound to the humanoid rig by the service's rig weights and packed onto the character image by meshgen pack; no face painted (the face part draws it); still to do: small details by hand (ADR-006 point 7)";

    public const string HandWorkPending = "not done: the face and small details are to be painted by hand (ADR-006 point 7); the tool does not paint";

    /// <summary>Tables in a manifest that are not asset keys; they keep their place at the end.</summary>
    private static readonly string[] Tables = { "audio", "fallbacks" };

    private static readonly JsonSerializerOptions Line = new() { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static void Write(string themeDir, AssetSpec spec, byte[] glb, ModelRecord record)
    {
        var path = Path.Combine(themeDir, spec.File.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, glb);
        // A worn piece merges into its character, which draws one image (THEMES §1.9, §1.12): a generated piece has its own, so it waits beside the theme,
        // recorded, until it is painted onto the character image; only then does the manifest name it (meshgen pack, T-1089: CharacterImage).
        if (!spec.Packed) WriteManifest(themeDir, spec);
        SaveRecords(themeDir, Load(themeDir).Where(r => r.Key != record.Key).Append(record));
    }

    /// <summary>Writes the theme's records, in key order.</summary>
    public static void SaveRecords(string themeDir, IEnumerable<ModelRecord> records) =>
        File.WriteAllText(Path.Combine(themeDir, RecordsPath.Replace('/', Path.DirectorySeparatorChar)), Format(records.OrderBy(r => r.Key, StringComparer.Ordinal)));

    /// <summary>The manifest entry for a model: its file, and for a living model its rig and library; the outline off when the card says so; a prop's size class (T-1104).</summary>
    public static JsonObject Entry(AssetSpec spec)
    {
        var entry = new JsonObject { ["file"] = spec.File };
        if (spec.Rig is not null) entry["rig"] = spec.Rig;
        if (spec.Anims is not null) entry["anims"] = spec.Anims;
        if (spec.Outline == false) entry["outline"] = false;
        if (spec.SizeClass is not null) entry[ThemeContract.SizeClassField] = spec.SizeClass;
        if (spec.Attach is not null) entry["attach"] = spec.Attach;
        if (spec.HidesHair) entry["hides_hair"] = true;
        return entry;
    }

    private static void WriteManifest(string themeDir, AssetSpec spec) => WriteEntries(themeDir, keys => keys[spec.Key] = Entry(spec));

    /// <summary>Changes the theme manifest's asset entries through <paramref name="change"/> and writes it the way themegen does (keys in order, the tables last).</summary>
    public static void WriteEntries(string themeDir, Action<SortedDictionary<string, JsonNode?>> change)
    {
        var path = Path.Combine(themeDir, "asset-manifest.json");
        var old = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path))!.AsObject() : new JsonObject();
        var keys = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var (key, node) in old)
            if (!Tables.Contains(key)) keys[key] = node?.DeepClone();
        change(keys);
        var manifest = new JsonObject();
        foreach (var (key, node) in keys) manifest[key] = node;
        foreach (var table in Tables)
            if (old[table] is { } value) manifest[table] = value.DeepClone();
        File.WriteAllBytes(path, Pack.ManifestJson(manifest));
    }

    /// <summary>
    /// Moves the key's row of the theme's asset plan (docs/THEMES.md §8) on once its model is in the theme: <c>in_game</c>, or <c>generated</c> for a row planned
    /// ahead of its content (<c>planned_for</c>: the theme has the model, nothing shows it yet) or not <paramref name="shipped"/> (a worn piece waiting for its
    /// repaint onto the character image). A row already past <c>designed</c>, or no row, is left alone.
    /// The file is edited as text, so its comments and layout stay. Returns the new status, or null when nothing changed.
    /// </summary>
    public static string? MarkPlan(string themeDir, string key, bool shipped = true)
    {
        var path = Path.Combine(themeDir, AssetPlan.FileName);
        if (!File.Exists(path)) return null;
        var text = File.ReadAllText(path);
        var row = new System.Text.RegularExpressions.Regex(@"(?m)^  - key: " + System.Text.RegularExpressions.Regex.Escape(key) + @"\n((?:    .*\n)*)");
        var match = row.Match(text);
        if (!match.Success) return null;
        var body = match.Groups[1].Value;
        var status = System.Text.RegularExpressions.Regex.Match(body, @"(?m)^    status: (\S+)$");
        if (!status.Success || status.Groups[1].Value is not (Game.Shared.Vocabulary.AssetPlanStatuses.NeedsDesign or Game.Shared.Vocabulary.AssetPlanStatuses.Designed)) return null;
        var next = !shipped || System.Text.RegularExpressions.Regex.IsMatch(body, @"(?m)^    planned_for: ") ? Game.Shared.Vocabulary.AssetPlanStatuses.Generated : Game.Shared.Vocabulary.AssetPlanStatuses.InGame;
        var at = match.Groups[1].Index + status.Groups[1].Index;
        File.WriteAllText(path, text[..at] + next + text[(at + status.Groups[1].Length)..]);
        return next;
    }

    /// <summary>
    /// Moves a worn piece's plan row from <c>generated</c> to <c>in_game</c> once <c>meshgen pack</c> has put it on the character image and in the manifest (T-1089).
    /// Edited as text, like <see cref="MarkPlan"/>. Returns true when it changed.
    /// </summary>
    public static bool MarkInGame(string themeDir, string key)
    {
        var path = Path.Combine(themeDir, AssetPlan.FileName);
        if (!File.Exists(path)) return false;
        var text = File.ReadAllText(path);
        var match = new System.Text.RegularExpressions.Regex(@"(?m)^  - key: " + System.Text.RegularExpressions.Regex.Escape(key) + @"\n((?:    .*\n)*)").Match(text);
        if (!match.Success) return false;
        var status = System.Text.RegularExpressions.Regex.Match(match.Groups[1].Value, @"(?m)^    status: (\S+)$");
        if (!status.Success || status.Groups[1].Value != Game.Shared.Vocabulary.AssetPlanStatuses.Generated) return false;
        var at = match.Groups[1].Index + status.Groups[1].Index;
        File.WriteAllText(path, text[..at] + Game.Shared.Vocabulary.AssetPlanStatuses.InGame + text[(at + status.Groups[1].Length)..]);
        return true;
    }

    public static List<ModelRecord> Load(string themeDir)
    {
        var path = Path.Combine(themeDir, RecordsPath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path)) return new List<ModelRecord>();
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.GetProperty("records").EnumerateArray().Select(e => e.Deserialize<ModelRecord>()!).ToList();
    }

    /// <summary>One record a line, as the audio licence record is written.</summary>
    public static string Format(IEnumerable<ModelRecord> records)
    {
        var lines = records.Select(r => "    " + JsonSerializer.Serialize(r, Line)).ToList();
        return "{\n  \"version\": 1,\n  \"records\": [\n" + string.Join(",\n", lines) + (lines.Count > 0 ? "\n" : "") + "  ]\n}\n";
    }

    public static string Hash(ReadOnlySpan<byte> bytes) => AudioLicences.Hash(bytes);
}
