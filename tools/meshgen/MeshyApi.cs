using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Game.MeshGen;

/// <summary>What one image-to-3D generation asks for (docs.meshy.ai/en/api/v2/image-to-3d).</summary>
/// <remarks>
/// Image to 3D takes no prompt and no negative prompt: the concept image is the whole description. A <c>texture_prompt</c> exists only for the <c>meshy-7</c> texture
/// model (at most 800 characters, and not together with an image); the pilot's <c>meshy-n1</c> paints from the concept image and refuses one. So the card's prompt and
/// negative prompt are kept in the provenance record but not sent; <see cref="SentPrompt"/> says so in every record.
/// </remarks>
public sealed record MeshyRequest(string ImagePng64, string AiModel, string TextureModel, int TargetPolycount)
{
    public const string SentPrompt = "none: image to 3D takes the concept image only; the card's prompt and negative prompt are recorded, not sent";

    /// <summary>The request body. The image goes as a data URI, so no picture is ever published at a URL.</summary>
    public JsonObject Body() => new()
    {
        ["image_url"] = "data:image/png;base64," + ImagePng64,
        ["ai_model"] = AiModel,
        ["texture_model"] = TextureModel,
        ["should_texture"] = true,
        ["target_polycount"] = TargetPolycount,
        ["target_formats"] = new JsonArray("glb"),
        ["multi_view_thumbnails"] = true,
    };
}

/// <summary>A task as the service reports it: its status, cost and result files.</summary>
public sealed record MeshyTask(string Id, string Status, int Progress, int? ConsumedCredits, string? GlbUrl, string? BaseColorUrl, string? ThumbnailUrl,
    IReadOnlyDictionary<string, string> Views, string? Error)
{
    public const string Succeeded = "SUCCEEDED";
    public const string Failed = "FAILED";
    public const string Canceled = "CANCELED";

    public bool Finished => Status is Succeeded or Failed or Canceled;

    /// <summary>Reads a v2 task object (docs.meshy.ai/en/api/migrate-to-v2: results under <c>output</c>, empty values null).</summary>
    public static MeshyTask Parse(JsonNode node)
    {
        string? Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;
        var output = node["output"];
        var views = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (output?["thumbnail_urls"] is JsonObject thumbs)
            foreach (var (name, url) in thumbs)
                if (Text(url) is { } u) views[name] = u;
        var error = node["task_error"] is JsonObject e ? Text(e["message"]) ?? Text(e["code"]) ?? "failed" : null;
        return new MeshyTask(
            Text(node["id"]) ?? throw new MeshGenException("meshy: a task without an id in the answer"),
            Text(node["status"]) ?? "UNKNOWN",
            node["progress"] is JsonValue p && p.TryGetValue<int>(out var progress) ? progress : 0,
            node["consumed_credits"] is JsonValue c && c.TryGetValue<int>(out var credits) ? credits : null,
            Text(output?["model_urls"]?["glb"]),
            output?["texture_urls"] is JsonArray textures && textures.Count > 0 ? Text(textures[0]?["base_color"]) : null,
            Text(output?["thumbnail_url"]),
            views,
            error);
    }
}

/// <summary>The account's credits (docs.meshy.ai/en/api/balance).</summary>
public sealed record MeshyBalance(int Balance, int Monthly, int Permanent);

/// <summary>The calls the tool makes. The real one is <see cref="MeshyApi"/>; tests answer with recorded responses.</summary>
public interface IMeshyApi
{
    MeshyBalance Balance();
    MeshyTask Create(MeshyRequest request);
    MeshyTask Get(string taskId);
    byte[] Download(string url);
}

/// <summary>
/// Meshy's API v2 (https://docs.meshy.ai/en/api/v2/image-to-3d, https://docs.meshy.ai/en/api/migrate-to-v2). The owner makes the account and the key.
/// <para>The key is read from the environment variable <see cref="KeyVariable"/> and nowhere else: there is no option and no file for it in this tool. It goes into
/// one request header to one fixed HTTPS host (redirects are not followed), never to a download: the result files are signed URLs on <see cref="AssetHost"/> and are
/// fetched without it. Every message that could carry text from a request or an answer has it blanked out; it is never written to a record, a file or the console.</para>
/// </summary>
public sealed class MeshyApi : IMeshyApi
{
    public const string KeyVariable = "MESHY_API_KEY";
    public static readonly Uri Base = new("https://api.meshy.ai/");
    public const string CreatePath = "openapi/v2/image-to-3d";
    public const string TaskPath = "openapi/v2/tasks/";
    public const string BalancePath = "openapi/v1/balance";

    /// <summary>The only host result files are fetched from (docs.meshy.ai/en/api/asset-retention: "The URLs ... point at assets.meshy.ai").</summary>
    public const string AssetHost = "assets.meshy.ai";

    private static readonly TimeSpan CallTimeout = TimeSpan.FromMinutes(2);
    private const int ExcerptChars = 2000;
    private const int MessageChars = 400;

    private readonly Func<HttpMessageHandler> _handler;
    private readonly string _key;

    public MeshyApi(Func<string, string?>? environment = null, Func<HttpMessageHandler>? handler = null)
    {
        _handler = handler ?? (() => new SocketsHttpHandler { AllowAutoRedirect = false });
        var key = (environment ?? Environment.GetEnvironmentVariable)(KeyVariable)?.Trim();
        if (string.IsNullOrEmpty(key))
            throw new MeshGenException($"meshy: the environment variable {KeyVariable} is not set. Load it for this command only, for example:\n\n"
                + $"  . ~/.config/meshy/env && dotnet run --project tools/meshgen -- ...\n\nThe key is read from there only; never put it in a file of this repository.");
        if (key.Any(c => c <= ' ' || c > '~'))
            throw new MeshGenException($"meshy: {KeyVariable} holds a space, a line break or another character a key cannot have (its value is not shown)");
        _key = key;
    }

    public MeshyBalance Balance()
    {
        var node = Call(HttpMethod.Get, BalancePath, null, "balance");
        int Int(string name) => node[name] is JsonValue v && v.TryGetValue<int>(out var i) ? i : 0;
        return new MeshyBalance(Int("balance"), Int("monthly_credits"), Int("permanent_credits"));
    }

    public MeshyTask Create(MeshyRequest request) => MeshyTask.Parse(Call(HttpMethod.Post, CreatePath, request.Body(), "image to 3D"));

    public MeshyTask Get(string taskId)
    {
        if (taskId.Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '-'))) throw new MeshGenException("meshy: a task id is letters, digits and dashes");
        return MeshyTask.Parse(Call(HttpMethod.Get, TaskPath + taskId, null, "task " + taskId));
    }

    public byte[] Download(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.Host != AssetHost)
            throw new MeshGenException($"meshy: refusing to download from outside https://{AssetHost}/");
        try
        {
            using var client = new HttpClient(_handler()) { Timeout = CallTimeout };
            using var response = client.Send(new HttpRequestMessage(HttpMethod.Get, uri));
            var body = response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode) throw new MeshGenException(Redact($"meshy: a download answered {(int)response.StatusCode} {response.ReasonPhrase}"));
            return body;
        }
        catch (Exception e) when (e is not MeshGenException)
        {
            throw new MeshGenException(Redact($"meshy: a download failed: {e.GetType().Name}: {e.Message}"));
        }
    }

    private JsonNode Call(HttpMethod method, string path, JsonObject? body, string what)
    {
        try
        {
            using var client = new HttpClient(_handler()) { Timeout = CallTimeout };
            using var message = new HttpRequestMessage(method, new Uri(Base, path));
            if (body is not null) message.Content = JsonContent.Create(body);
            message.Headers.TryAddWithoutValidation("Authorization", "Bearer " + _key);
            using var response = client.Send(message);
            var bytes = response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
                throw new MeshGenException(Redact($"meshy: {what}: the API answered {(int)response.StatusCode} {response.ReasonPhrase}: {Excerpt(bytes)}"));
            return JsonNode.Parse(bytes) ?? throw new MeshGenException($"meshy: {what}: an empty answer");
        }
        catch (Exception e) when (e is not MeshGenException)
        {
            // The inner exception is dropped on purpose: nothing from the request may reach a log.
            throw new MeshGenException(Redact($"meshy: {what}: the request failed: {e.GetType().Name}: {e.Message}"));
        }
    }

    private static string Excerpt(byte[] body)
    {
        var text = System.Text.Encoding.UTF8.GetString(body);
        return text.Length <= ExcerptChars ? text.ReplaceLineEndings(" ") : "(a long body, not shown)";
    }

    private string Redact(string text)
    {
        text = text.Replace(_key, "(key)", StringComparison.OrdinalIgnoreCase);
        return text.Length <= MessageChars ? text : text[..MessageChars] + " ...";
    }
}
