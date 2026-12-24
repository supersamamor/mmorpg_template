using System.Text.RegularExpressions;
using Game.Content.Validation;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Game.SoundGen;

/// <summary>A theme's sound sheet, <c>themes/&lt;theme&gt;/audio/sounds.yaml</c>.</summary>
public sealed class Sheet
{
    public const string RelativePath = "audio/sounds.yaml";

    /// <summary>The longest sound a sheet may ask for, and the longest file the track check passes.</summary>
    public const double MaxSeconds = 180;

    public int Version { get; set; }
    public SheetFormat Format { get; set; } = new();
    public Dictionary<string, SheetKind> Kinds { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, SheetSound> Sounds { get; set; } = new(StringComparer.Ordinal);

    public static Sheet Load(string path)
    {
        if (!File.Exists(path)) throw new SoundGenException($"there is no sound sheet at {path}");
        Sheet sheet;
        try
        {
            sheet = new DeserializerBuilder().WithNamingConvention(UnderscoredNamingConvention.Instance).Build().Deserialize<Sheet>(File.ReadAllText(path))
                ?? throw new SoundGenException($"{path} is empty");
        }
        catch (YamlDotNet.Core.YamlException e)
        {
            throw new SoundGenException($"{path}, line {e.Start.Line}: {e.InnerException?.Message ?? e.Message}");
        }
        var problems = sheet.Problems().ToList();
        if (problems.Count > 0) throw new SoundGenException($"{path}:\n  {string.Join("\n  ", problems)}");
        return sheet;
    }

    private IEnumerable<string> Problems()
    {
        if (Version != 1) yield return $"version {Version} is not 1";
        if (Format.SampleRate is < 8000 or > 48000) yield return $"format.sample_rate {Format.SampleRate} is outside 8000 to 48000";
        if (Format.PeakDb is > 0 or < -20) yield return $"format.peak_db {Format.PeakDb} is outside -20 to 0";
        foreach (var (name, kind) in Kinds)
        {
            if (kind.Channels is < 1 or > 2) yield return $"kinds.{name}.channels must be 1 or 2";
            if (kind.MaxKb < 4) yield return $"kinds.{name}.max_kb must be at least 4";
            if (kind.LoudnessLufs is > -6 or < -40) yield return $"kinds.{name}.loudness_lufs {kind.LoudnessLufs} is outside -40 to -6";
            if (kind.MinSeconds is < 0 or > MaxSeconds) yield return $"kinds.{name}.min_seconds {kind.MinSeconds} is outside 0 to {MaxSeconds}";
        }
        foreach (var (key, sound) in Sounds)
        {
            if (!AudioManifest.IsSoundKey(key) || !Regex.IsMatch(key, "^[a-z0-9_]+(\\.[a-z0-9_]+)+$")) yield return $"{key}: is not a sound key (sfx.*, ambience.*, music.*)";
            if (!Kinds.ContainsKey(sound.Kind)) yield return $"{key}: kind '{sound.Kind}' is not in 'kinds'";
            var prefix = key[..(key.IndexOf('.') is var dot and > 0 ? dot : key.Length)];
            if (prefix == "sfx" ? sound.Kind is "ambience" or "music" : sound.Kind != prefix) yield return $"{key}: a '{prefix}.' key cannot be of kind '{sound.Kind}'";
            if (sound.Seconds is < 0.05 or > MaxSeconds) yield return $"{key}: seconds {sound.Seconds} is outside 0.05 to {MaxSeconds}";
            if (string.IsNullOrWhiteSpace(sound.Prompt)) yield return $"{key}: has no prompt";
        }
    }

    public SheetSound Sound(string key) =>
        Sounds.TryGetValue(key, out var sound) ? sound : throw new SoundGenException($"'{key}' is not in the sound sheet");

    public ProcessTarget Target(string key)
    {
        var sound = Sound(key);
        var kind = Kinds[sound.Kind];
        return new ProcessTarget(Format.SampleRate, kind.Channels, sound.Seconds, sound.Loop, kind.LoudnessLufs, Format.PeakDb, Format.TrimDb, Format.LoopFadeSeconds);
    }

    public int MaxBytes(string key) => Kinds[Sound(key).Kind].MaxKb * 1024;
}

public sealed class SheetFormat
{
    public int SampleRate { get; set; } = 44100;
    public double PeakDb { get; set; } = -1.5;
    public double TrimDb { get; set; } = -50;
    public double LoopFadeSeconds { get; set; } = 1.5;
    public int ThemeBudgetKb { get; set; } = 8192;
}

public sealed class SheetKind
{
    public double LoudnessLufs { get; set; }
    public int MaxKb { get; set; }
    public int Channels { get; set; } = 1;

    /// <summary>The shortest file of this kind the track check passes (T-1049: a music loop shorter than this repeats too soon). 0: no lower limit.</summary>
    public double MinSeconds { get; set; }
}

public sealed class SheetSound
{
    public string Kind { get; set; } = "";
    public double Seconds { get; set; }
    public bool Loop { get; set; }
    public string Prompt { get; set; } = "";
}
