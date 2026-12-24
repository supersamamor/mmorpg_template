using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;
using Game.Content.Themes;

namespace Game.SoundGen;

/// <summary>What an Ogg Vorbis file's headers say: read from its pages, nothing decoded.</summary>
public sealed record OggInfo(int Channels, int SampleRate, long Frames)
{
    public double Seconds => SampleRate > 0 ? (double)Frames / SampleRate : 0;

    /// <summary>Walks every page, checking its capture pattern and checksum, and reads the identification header. Throws <see cref="SoundGenException"/> with the reason.</summary>
    public static OggInfo Read(byte[] bytes)
    {
        int channels = 0, rate = 0, pages = 0;
        long frames = 0;
        for (var at = 0; at < bytes.Length; pages++)
        {
            if (at + 27 > bytes.Length || !bytes.AsSpan(at, 4).SequenceEqual("OggS"u8)) throw new SoundGenException($"not an Ogg file (no page at byte {at})");
            var segments = bytes[at + 26];
            if (at + 27 + segments > bytes.Length) throw new SoundGenException("the last Ogg page is cut short");
            var body = 0;
            for (var i = 0; i < segments; i++) body += bytes[at + 27 + i];
            var length = 27 + segments + body;
            if (at + length > bytes.Length) throw new SoundGenException("the last Ogg page is cut short");
            var page = bytes.AsSpan(at, length).ToArray();
            var stated = BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(22));
            page.AsSpan(22, 4).Clear();
            if (Crc(page) != stated) throw new SoundGenException($"Ogg page {pages} fails its checksum: the file is damaged");
            if (pages == 0)
            {
                var data = at + 27 + segments;
                if (body < 16 || bytes[data] != 1 || !bytes.AsSpan(data + 1, 6).SequenceEqual("vorbis"u8)) throw new SoundGenException("an Ogg file, but not Vorbis (the client plays OGG Vorbis)");
                channels = bytes[data + 11];
                rate = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(data + 12));
            }
            frames = BinaryPrimitives.ReadInt64LittleEndian(page.AsSpan(6));
            at += length;
        }
        if (pages == 0) throw new SoundGenException("the file is empty");
        return new OggInfo(channels, rate, frames);
    }

    private static uint Crc(byte[] data)
    {
        var crc = 0u;
        foreach (var b in data)
        {
            crc ^= (uint)b << 24;
            for (var k = 0; k < 8; k++) crc = (crc & 0x80000000u) != 0 ? (crc << 1) ^ 0x04C11DB7u : crc << 1;
        }
        return crc;
    }
}

/// <summary>One key's line in the track check: where it plays from, and every problem found (none: it passes).</summary>
/// <param name="Pending">True when the theme has no file of its own for the key yet and the client plays the next theme's (the placeholder).</param>
public sealed record TrackReport(string Key, string PlaysFrom, bool Pending, IReadOnlyList<string> Problems, IReadOnlyList<string> Notes);

/// <summary>
/// The check of a theme's chosen sounds against the sound sheet (T-1049, docs/THEMES.md §5.5), for <c>soundgen check</c> and the tests: each file is OGG Vorbis
/// (every page's checksum holds), at the sheet's rate, with no more channels than its kind, between the kind's shortest length and the sheet's longest, within the
/// kind's size; the manifest entry loops when the sheet says so and plays on the bus of its prefix; the licence record is complete, matches the file and confirms
/// commercial use; and the theme's audio together fits its budget. Loudness is set when a take is made (its record beside the take) and is not measured again
/// here: the tool encodes OGG Vorbis but has no decoder.
/// </summary>
public static class TrackCheck
{
    /// <summary>The theme the chain ends in.</summary>
    public const string DefaultTheme = "default";

    /// <summary>The key of the report on the theme's whole audio.</summary>
    public const string TotalKey = "(all audio)";

    /// <summary>One report for every sheet key of <paramref name="kinds"/> (all kinds when empty), then one for the theme's total when it is over budget.</summary>
    public static IReadOnlyList<TrackReport> Run(Workspace workspace, IReadOnlyCollection<string> kinds)
    {
        var sheet = workspace.Sheet;
        var themesDir = Path.GetDirectoryName(workspace.ThemeDir)!;
        var chain = workspace.Theme == DefaultTheme ? new[] { DefaultTheme } : new[] { workspace.Theme, DefaultTheme };
        var manifests = chain.ToDictionary(t => t, t => Manifest(Path.Combine(themesDir, t)));
        var records = AudioLicences.Load(workspace.ThemeDir).ToDictionary(r => r.File, StringComparer.Ordinal);
        var reports = new List<TrackReport>();

        foreach (var (key, sound) in sheet.Sounds.Where(s => kinds.Count == 0 || kinds.Contains(s.Value.Kind)).OrderBy(s => s.Key, StringComparer.Ordinal))
        {
            var problems = new List<string>();
            var notes = new List<string>();
            var from = chain.FirstOrDefault(t => Files(manifests[t], key) is { Count: > 0 } f && f.All(file => File.Exists(InTheme(Path.Combine(themesDir, t), file))));
            if (from is null)
            {
                reports.Add(new TrackReport(key, "nothing", false, new[] { "no theme of the chain lists it with a file that is there: the client plays silence" }, notes));
                continue;
            }
            if (from != workspace.Theme)
            {
                reports.Add(new TrackReport(key, $"{from} (no file of its own yet)", true, problems, notes));
                continue;
            }

            var kind = sheet.Kinds[sound.Kind];
            var entry = manifests[from]![key]!.AsObject();
            if ((entry["loop"]?.GetValue<bool>() ?? false) != sound.Loop) problems.Add(sound.Loop ? "the manifest entry does not loop (\"loop\": true)" : "the manifest entry loops, the sheet's sound does not");
            if (entry["bus"]?.GetValue<string>() is { } bus && bus != DefaultBus(key)) problems.Add($"plays on the bus '{bus}', not '{DefaultBus(key)}'");
            foreach (var file in Files(manifests[from], key)!)
            {
                var bytes = File.ReadAllBytes(InTheme(workspace.ThemeDir, file));
                try
                {
                    var info = OggInfo.Read(bytes);
                    if (info.SampleRate != sheet.Format.SampleRate) problems.Add($"{file}: {info.SampleRate} Hz, not {sheet.Format.SampleRate}");
                    if (info.Channels < 1 || info.Channels > kind.Channels) problems.Add($"{file}: {info.Channels} channels, at most {kind.Channels}");
                    if (info.Seconds < kind.MinSeconds) problems.Add($"{file}: {info.Seconds:0.0} s, shorter than the {kind.MinSeconds:0} s a {sound.Kind} file needs");
                    if (info.Seconds > Sheet.MaxSeconds) problems.Add($"{file}: {info.Seconds:0.0} s, longer than {Sheet.MaxSeconds:0} s");
                    notes.Add($"{file}: {info.Channels} ch, {info.SampleRate} Hz, {info.Seconds:0.0} s, {bytes.Length / 1024.0:0.0} KB");
                }
                catch (SoundGenException e)
                {
                    problems.Add($"{file}: {e.Message}");
                }
                if (bytes.Length > sheet.MaxBytes(key)) problems.Add($"{file}: {bytes.Length / 1024} KB, over the {kind.MaxKb} KB a {sound.Kind} file may weigh");
                if (!records.TryGetValue(file, out var record))
                {
                    problems.Add($"{file}: no licence record in {AudioLicences.RelativePath}");
                    continue;
                }
                if (AudioLicences.Missing(record) is { Count: > 0 } empty) problems.Add($"{file}: its licence record leaves {string.Join(", ", empty)} empty");
                if (record.Sha256 is { } hash && !string.Equals(hash, AudioLicences.Hash(bytes), StringComparison.OrdinalIgnoreCase)) problems.Add($"{file}: is not the file its licence record was written for");
                if (!record.CommercialUseConfirmed) problems.Add($"{file}: commercial use is not confirmed in its licence record ({record.Licence})");
                notes.Add($"{file}: {record.Service}, {record.Licence}");
            }
            reports.Add(new TrackReport(key, from, false, problems, notes));
        }

        var total = workspace.AudioBytes();
        if (total > sheet.Format.ThemeBudgetKb * 1024L)
            reports.Add(new TrackReport(TotalKey, workspace.Theme, false, new[] { $"the theme's audio is {total / 1024} KB, over its budget of {sheet.Format.ThemeBudgetKb} KB" }, Array.Empty<string>()));
        return reports;
    }

    private static string DefaultBus(string key) => key[..key.IndexOf('.')] switch { "music" => "music", "ambience" => "ambient", _ => "sfx" };

    private static JsonObject? Manifest(string themeDir)
    {
        var path = Path.Combine(themeDir, "asset-manifest.json");
        try
        {
            return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path))!.AsObject() : null;
        }
        catch (JsonException e)
        {
            throw new SoundGenException($"{path} cannot be read: {e.Message}");
        }
    }

    private static IReadOnlyList<string>? Files(JsonObject? manifest, string key)
    {
        if (manifest?[key] is not JsonObject entry) return null;
        if (entry["files"] is JsonArray list) return list.Select(f => f!.GetValue<string>()).ToList();
        return entry["file"]?.GetValue<string>() is { } file ? new[] { file } : null;
    }

    private static string InTheme(string themeDir, string relative) => Path.Combine(themeDir, relative.Replace('/', Path.DirectorySeparatorChar));
}
