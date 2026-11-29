using System.Text.Json;
using System.Text.Json.Nodes;
using Game.Content.Themes;
using Game.Content.Validation;
using Game.ThemeGen;

namespace Game.SoundGen;

/// <summary>One made variation of a key, waiting in the takes folder: its file, its licence record and what was measured.</summary>
public sealed record Take(string Id, string Path, AudioRecord Record, double Seconds, int Channels, double Lufs, double PeakDb, long Bytes);

/// <summary>
/// One theme's sounds: its sheet, the takes made for it (outside the theme, in <c>soundgen-out/&lt;theme&gt;/&lt;key&gt;/</c>, so they never ship) and the
/// chosen ones (copied into the theme, recorded in <c>audio/licences.json</c> and named by the manifest).
/// </summary>
public sealed class Workspace
{
    private sealed record Sidecar(string Record, double Seconds, int Channels, double Lufs, double PeakDb);

    public Workspace(string themesDir, string theme, string outDir)
    {
        if (theme.Length == 0 || theme.IndexOfAny(new[] { '/', '\\', '.', ':' }) >= 0) throw new SoundGenException($"'{theme}' is not a theme name");
        Theme = theme;
        ThemeDir = System.IO.Path.GetFullPath(System.IO.Path.Combine(themesDir, theme));
        if (!Directory.Exists(ThemeDir)) throw new SoundGenException($"there is no theme folder {ThemeDir}");
        TakesDir = System.IO.Path.GetFullPath(System.IO.Path.Combine(outDir, theme));
        // A fork's partial theme may have no sheet of its own; default's then stands in.
        var own = System.IO.Path.Combine(ThemeDir, "audio", "sounds.yaml");
        Sheet = Sheet.Load(File.Exists(own) ? own : System.IO.Path.Combine(themesDir, "default", "audio", "sounds.yaml"));
    }

    public string Theme { get; }
    public string ThemeDir { get; }
    public string TakesDir { get; }
    public Sheet Sheet { get; }

    private string ManifestPath => System.IO.Path.Combine(ThemeDir, "asset-manifest.json");

    private string InTheme(string relative) => System.IO.Path.Combine(ThemeDir, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));

    // ---------------- generating ----------------

    /// <summary>
    /// Makes <paramref name="variations"/> new takes of each key with the back-end, post-processed to the sheet's targets. The back-end refuses before
    /// anything is written. A sound that cannot be finished (silent, over its budget) is reported and the rest go on. Returns the number of failures.
    /// </summary>
    public int Generate(ISoundBackend backend, IReadOnlyList<string> keys, int variations, DateTime today, Action<string> log)
    {
        if (variations is < 1 or > 20) throw new SoundGenException("--variations is 1 to 20");
        foreach (var key in keys)
            if (Sheet.Sound(key).Kind == "music" && !backend.MakesMusic)
                throw new SoundGenException($"{key}: {backend.Name} makes sound effects and ambience, not music. Music needs a music tool the owner chooses (docs/THEMES.md §5); until then use --backend placeholder for it");
        var source = backend.Prepare();

        var requests = new List<SoundRequest>();
        foreach (var key in keys)
        {
            var sound = Sheet.Sound(key);
            var next = Takes(key).Where(t => t.Record.Backend == backend.Name).Select(t => int.Parse(t.Id[(t.Id.LastIndexOf('-') + 1)..])).DefaultIfEmpty(0).Max();
            var seconds = sound.Seconds + (sound.Loop ? Sheet.Format.LoopFadeSeconds : 0);
            for (var i = 1; i <= variations; i++)
                requests.Add(new SoundRequest(key, sound.Kind, sound.Prompt.Trim(), seconds, sound.Loop, next + i, Sheet.Format.SampleRate));
        }

        var failures = 0;
        foreach (var (request, raw) in backend.Generate(requests))
        {
            var id = $"{backend.Name}-{request.Take}";
            try
            {
                var done = PostProcess.Run(raw, Sheet.Target(request.Key));
                var bytes = VorbisEncoder.Encode(done.Audio, Sheet.MaxBytes(request.Key), request.Loop);
                var folder = System.IO.Path.Combine(TakesDir, request.Key);
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(System.IO.Path.Combine(folder, id + ".ogg"), bytes);
                var record = new AudioRecord(id + ".ogg", source.Backend, source.Service, source.Version, request.Prompt, today.ToString("yyyy-MM-dd"), source.Licence,
                    CommercialUseConfirmed: backend.Name == PlaceholderBackend.BackendName, Sha256: AudioLicences.Hash(bytes), Key: request.Key);
                var sidecar = new Sidecar(AudioLicences.Line(record), done.Audio.Seconds, done.Audio.Channels.Length, done.Lufs, done.PeakDb);
                File.WriteAllText(System.IO.Path.Combine(folder, id + ".json"), JsonSerializer.Serialize(sidecar, JsonSerializerOptions.Web) + "\n");
                var wanted = Sheet.Target(request.Key).LoudnessLufs;
                var shortfall = Math.Abs(done.Lufs - wanted) > 1 ? $"  (target {wanted:0.#} LUFS not reached under the peak ceiling)" : "";
                log($"  {request.Key,-30} {id,-16} {done.Audio.Seconds,6:0.00} s  {done.Lufs,6:0.0} LUFS  {done.PeakDb,5:0.0} dBFS  {bytes.Length / 1024.0,7:0.0} KB{shortfall}");
            }
            catch (SoundGenException e)
            {
                failures++;
                log($"  FAILED {request.Key} {id}: {e.Message}");
            }
        }
        return failures;
    }

    public IReadOnlyList<Take> Takes(string key)
    {
        var folder = System.IO.Path.Combine(TakesDir, key);
        if (!Directory.Exists(folder)) return Array.Empty<Take>();
        var takes = new List<Take>();
        foreach (var file in Directory.GetFiles(folder, "*.ogg"))
        {
            var sidecarPath = System.IO.Path.ChangeExtension(file, ".json");
            if (!File.Exists(sidecarPath)) continue;
            var sidecar = JsonSerializer.Deserialize<Sidecar>(File.ReadAllText(sidecarPath), JsonSerializerOptions.Web)!;
            takes.Add(new Take(System.IO.Path.GetFileNameWithoutExtension(file), file, AudioLicences.Parse(sidecar.Record), sidecar.Seconds, sidecar.Channels,
                sidecar.Lufs, sidecar.PeakDb, new FileInfo(file).Length));
        }
        return takes.OrderBy(t => t.Record.Backend, StringComparer.Ordinal).ThenBy(t => t.Id.Length).ThenBy(t => t.Id, StringComparer.Ordinal).ToList();
    }

    // ---------------- choosing ----------------

    /// <summary>Where a key's chosen sound goes in the theme: <c>audio/&lt;prefix&gt;/&lt;the rest of the key&gt;.ogg</c>, numbered when there are several.</summary>
    public static string ThemeFile(string key, int index, int count) => $"audio/{key.Replace('.', '/')}{(count > 1 ? "_" + (index + 1) : "")}.ogg";

    /// <summary>The files the theme's manifest names for a key; empty when it does not list it.</summary>
    public IReadOnlyList<string> ManifestFiles(string key)
    {
        var entry = ReadManifest()[key] as JsonObject;
        if (entry?["files"] is JsonArray list) return list.Select(f => f!.GetValue<string>()).ToList();
        return entry?["file"]?.GetValue<string>() is { } file ? new[] { file } : Array.Empty<string>();
    }

    private JsonObject ReadManifest() =>
        File.Exists(ManifestPath) ? JsonNode.Parse(File.ReadAllText(ManifestPath))!.AsObject() : throw new SoundGenException($"there is no manifest {ManifestPath}");

    /// <summary>
    /// Keeps one take, or several as variations: copies them into the theme, writes their licence records and points the manifest's entry at them. The key's
    /// earlier files that nothing names any more are removed with their records (their takes stay). <paramref name="confirmed"/> is the owner's own words for the
    /// plan or terms they checked allow commercial use; without it the record says it is not confirmed and <c>validate</c> warns.
    /// </summary>
    public IReadOnlyList<string> Choose(string key, IReadOnlyList<string> takeIds, string? confirmed)
    {
        var sound = Sheet.Sound(key);
        if (takeIds.Count == 0 || takeIds.Distinct().Count() != takeIds.Count) throw new SoundGenException("name each take to keep once, e.g. --take placeholder-1,placeholder-2");
        var takes = Takes(key);
        var chosen = takeIds.Select(id => takes.FirstOrDefault(t => t.Id == id)
            ?? throw new SoundGenException($"{key} has no take '{id}'; it has: {(takes.Count == 0 ? "none (generate first)" : string.Join(", ", takes.Select(t => t.Id)))}")).ToList();

        var manifest = ReadManifest();
        var files = chosen.Select((_, i) => ThemeFile(key, i, chosen.Count)).ToList();
        var bytes = chosen.Select(t => File.ReadAllBytes(t.Path)).ToList();
        for (var i = 0; i < chosen.Count; i++)
            if (AudioLicences.Hash(bytes[i]) != chosen[i].Record.Sha256)
                throw new SoundGenException($"{chosen[i].Path} is not the file its record was written for; generate it again");

        var records = AudioLicences.Load(ThemeDir);
        // What another entry still names stays, whoever made it (the silent placeholder is shared by many).
        var namedElsewhere = manifest.Where(p => p.Key is not ("audio" or "fallbacks") && p.Key != key && p.Value is JsonObject)
            .SelectMany(p => p.Value!["files"] is JsonArray l ? l.Select(f => f!.GetValue<string>()) : p.Value!["file"] is { } f ? new[] { f.GetValue<string>() } : Array.Empty<string>())
            .ToHashSet(StringComparer.Ordinal);
        var old = records.Where(r => r.Key == key && !files.Contains(r.File) && !namedElsewhere.Contains(r.File)).Select(r => r.File).ToList();

        var total = AudioBytes() - files.Concat(old).Where(f => File.Exists(InTheme(f))).Sum(f => new FileInfo(InTheme(f)).Length) + bytes.Sum(b => (long)b.Length);
        if (total > Sheet.Format.ThemeBudgetKb * 1024L)
            throw new SoundGenException($"the theme's audio would be {total / 1024} KB, over its budget of {Sheet.Format.ThemeBudgetKb} KB (format.theme_budget_kb in the sheet; ARCHITECTURE §9)");

        records.RemoveAll(r => files.Contains(r.File) || old.Contains(r.File));
        for (var i = 0; i < chosen.Count; i++)
        {
            var record = chosen[i].Record with { File = files[i] };
            if (!string.IsNullOrWhiteSpace(confirmed) && record.Backend != PlaceholderBackend.BackendName)
                record = record with { CommercialUseConfirmed = true, Licence = record.Licence + ". Owner confirmed commercial use: " + confirmed.Trim() };
            records.Add(record);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(InTheme(files[i]))!);
            File.WriteAllBytes(InTheme(files[i]), bytes[i]);
        }
        foreach (var file in old)
        {
            File.Delete(InTheme(file));
            File.Delete(InTheme(file) + ".import"); // the engine's settings beside it, if the editor has seen it
        }
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(InTheme(AudioLicences.RelativePath))!);
        File.WriteAllText(InTheme(AudioLicences.RelativePath), AudioLicences.Format(records));

        if (manifest[key] is not JsonObject entry) manifest[key] = entry = new JsonObject();
        if (files.Count == 1)
        {
            entry.Remove("files");
            entry["file"] = files[0];
        }
        else
        {
            entry.Remove("file");
            entry["files"] = new JsonArray(files.Select(f => (JsonNode)f!).ToArray());
        }
        if (sound.Loop) entry["loop"] = true;
        else entry.Remove("loop");
        File.WriteAllBytes(ManifestPath, Pack.ManifestJson(manifest));
        return files;
    }

    /// <summary>The size of all audio files in the theme.</summary>
    public long AudioBytes() => Directory.EnumerateFiles(ThemeDir, "*", SearchOption.AllDirectories)
        .Where(f => AudioLicences.Extensions.Contains(System.IO.Path.GetExtension(f).ToLowerInvariant())).Sum(f => new FileInfo(f).Length);

    /// <summary>The sound keys of the theme's manifest.</summary>
    public IReadOnlyList<string> ManifestKeys() => ReadManifest().Select(p => p.Key).Where(AudioManifest.IsSoundKey).ToList();
}
