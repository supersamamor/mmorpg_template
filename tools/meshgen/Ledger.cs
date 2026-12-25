using System.Text.Json;
using System.Text.Json.Serialization;

namespace Game.MeshGen;

/// <summary>One generation the tool asked for: written before the task is followed, so a crash or a timeout still counts it against the limits.</summary>
public sealed record Generation(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("task_id")] string TaskId,
    [property: JsonPropertyName("date")] string Date,
    [property: JsonPropertyName("ai_model")] string AiModel,
    [property: JsonPropertyName("texture_model")] string TextureModel,
    [property: JsonPropertyName("estimate")] int Estimate,
    [property: JsonPropertyName("credits")] int? Credits,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("outcome")] string Outcome)
{
    /// <summary>What this generation counts against the cap: what the service charged once known, else the estimate (a failed task is refunded: 0).</summary>
    [JsonIgnore]
    public int Counted => Credits ?? Estimate;
}

/// <summary>
/// Every generation of the run, <c>tools/meshgen/ledger.json</c>, committed: the record the per-asset limit and the credit cap are counted from, across runs and machines.
/// It holds task ids, dates, models, credits and outcomes; never a key, a URL or an image.
/// </summary>
public sealed class Ledger
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    private readonly string _path;
    private readonly List<Generation> _generations;

    private Ledger(string path, List<Generation> generations)
    {
        _path = path;
        _generations = generations;
    }

    public IReadOnlyList<Generation> Generations => _generations;

    public static Ledger Load(string path)
    {
        if (!File.Exists(path)) return new Ledger(path, new List<Generation>());
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var list = document.RootElement.GetProperty("generations").EnumerateArray()
                .Select(e => e.Deserialize<Generation>() ?? throw new MeshGenException($"{path}: an empty generation")).ToList();
            return new Ledger(path, list);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new MeshGenException($"{path} cannot be read ({e.Message}); it is the record the limits are counted from, so fix it rather than delete it");
        }
    }

    /// <summary>Credits counted against the cap so far.</summary>
    public int Spent => _generations.Sum(g => g.Counted);

    /// <summary>Generations of one asset, failed ones included (each was a try).</summary>
    public int Tries(string key) => _generations.Count(g => g.Key == key);

    /// <summary>
    /// Refuses the next generation of <paramref name="key"/> when it would be one try too many or could take the run past <paramref name="cap"/>; called before the
    /// service is asked anything that costs.
    /// </summary>
    public void Allow(string key, int maxTries, int estimate, int cap)
    {
        var tries = Tries(key);
        if (tries >= maxTries)
            throw new MeshGenException($"{key} has had {tries} generation(s), the limit is {maxTries}: stop and report (the owner decides on more)");
        if (Spent + estimate > cap)
            throw new MeshGenException($"the next generation could cost {estimate} credit(s) and {Spent} are counted already: {Spent + estimate} would pass the cap of {cap}. Nothing was asked of the service");
    }

    public void Add(Generation generation)
    {
        _generations.Add(generation);
        Save();
    }

    public void Update(string taskId, Func<Generation, Generation> change)
    {
        var at = _generations.FindIndex(g => g.TaskId == taskId);
        if (at < 0) throw new MeshGenException($"task {taskId} is not in the ledger");
        _generations[at] = change(_generations[at]);
        Save();
    }

    public Generation? Find(string taskId) => _generations.FirstOrDefault(g => g.TaskId == taskId);

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        var lines = _generations.Select(g => "    " + JsonSerializer.Serialize(g, Options));
        File.WriteAllText(_path, "{\n  \"version\": 1,\n  \"generations\": [\n" + string.Join(",\n", lines) + (_generations.Count > 0 ? "\n" : "") + "  ]\n}\n");
    }
}
