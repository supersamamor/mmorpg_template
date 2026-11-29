using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Game.Content.Themes;

/// <summary>Where one audio file of a theme came from and under what terms it is used (docs/THEMES.md §5).</summary>
/// <param name="File">The file, relative to the theme folder, with forward slashes.</param>
/// <param name="Backend">What made it: <c>audiogen</c>, <c>elevenlabs</c>, <c>placeholder</c>, or any word for a sound made another way.</param>
/// <param name="Service">The model or service, e.g. its name.</param>
/// <param name="Version">The model's or service's version.</param>
/// <param name="Prompt">The text it was made from (or what it is, when it was not made from text).</param>
/// <param name="Date">The day it was made, <c>yyyy-MM-dd</c>.</param>
/// <param name="Licence">The licence terms that applied.</param>
/// <param name="CommercialUseConfirmed">True when the owner has confirmed that those terms (their plan) allow commercial use.</param>
/// <param name="Sha256">Optional: the file's SHA-256 in hex. When present, the file must still match it.</param>
/// <param name="Key">Optional: the asset key it was made for.</param>
public sealed record AudioRecord(
    string File, string Backend, string Service, string Version, string Prompt, string Date, string Licence, bool CommercialUseConfirmed,
    string? Sha256 = null, string? Key = null);

/// <summary>
/// A theme's licence record, <c>themes/&lt;theme&gt;/audio/licences.json</c>: <c>{ "version": 1, "records": [ ... ] }</c>, one record on a line.
/// <c>validate</c> fails a theme with an audio file that has no complete record.
/// </summary>
public static class AudioLicences
{
    /// <summary>The record file, relative to the theme folder.</summary>
    public const string RelativePath = "audio/licences.json";

    /// <summary>The file types that count as audio.</summary>
    public static readonly IReadOnlyList<string> Extensions = new[] { ".ogg", ".oga", ".wav", ".mp3", ".flac", ".m4a", ".opus", ".aac" };

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
    };

    private sealed record Document(int Version, List<AudioRecord> Records);

    /// <summary>The records of a theme folder; empty when it has no record file. Throws <see cref="InvalidDataException"/> for one that cannot be read.</summary>
    public static List<AudioRecord> Load(string themeDir)
    {
        var path = Path.Combine(themeDir, RelativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!System.IO.File.Exists(path)) return new List<AudioRecord>();
        try
        {
            var document = JsonSerializer.Deserialize<Document>(System.IO.File.ReadAllText(path), Options);
            if (document is not { Version: 1, Records: not null } || document.Records.Any(r => r is null || r.File is null))
                throw new InvalidDataException("expected { \"version\": 1, \"records\": [ ... ] }, each record with its 'file'");
            return document.Records;
        }
        catch (JsonException e)
        {
            throw new InvalidDataException(e.Message, e);
        }
    }

    /// <summary>The file's text: records sorted by file, one on a line, so a change is one line in a diff.</summary>
    public static string Format(IEnumerable<AudioRecord> records)
    {
        var lines = records.OrderBy(r => r.File, StringComparer.Ordinal).Select(r => "    " + Line(r)).ToList();
        return new StringBuilder("{\n  \"version\": 1,\n  \"records\": [\n").Append(string.Join(",\n", lines)).Append(lines.Count > 0 ? "\n" : "").Append("  ]\n}\n").ToString();
    }

    /// <summary>One record as one line of JSON.</summary>
    public static string Line(AudioRecord record) => JsonSerializer.Serialize(record, Options);

    /// <summary>One record from one line of JSON.</summary>
    public static AudioRecord Parse(string json) => JsonSerializer.Deserialize<AudioRecord>(json, Options) ?? throw new InvalidDataException("an empty record");

    /// <summary>The names of the fields a record leaves empty.</summary>
    public static IReadOnlyList<string> Missing(AudioRecord record) =>
        new[] { ("backend", record.Backend), ("service", record.Service), ("version", record.Version), ("prompt", record.Prompt), ("date", record.Date), ("licence", record.Licence) }
            .Where(f => string.IsNullOrWhiteSpace(f.Item2)).Select(f => f.Item1).ToList();

    /// <summary>The SHA-256 of a file's bytes, in lower-case hex.</summary>
    public static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
