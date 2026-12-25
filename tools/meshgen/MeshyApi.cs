using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Game.MeshGen;

/// <summary>What one generation asks for: image to 3D from the concept image, or text to 3D from the card's prompt when the card has no drawing.</summary>
/// <remarks>
/// Image to 3D (docs.meshy.ai/en/api/v2/image-to-3d) takes no prompt and no negative prompt: the concept image is the whole description. A <c>texture_prompt</c>
/// exists only for the <c>meshy-7</c> texture model; <c>meshy-n1</c> paints from the image and refuses one. So for an image the card's prompts are kept in the
/// provenance record but not sent; <see cref="SentPrompt"/> says so in every record. Text to 3D (docs.meshy.ai/en/api/text-to-3d, the one-call form) takes the
/// prompt, at most <see cref="MaxTextPrompt"/> characters, and no negative prompt; <c>meshy-n1</c> then paints from the reference image Meshy makes from the prompt.
/// Both cost the same (docs.meshy.ai/en/api/pricing: meshy-t2.5 with meshy-n1, 15 credits).
/// </remarks>
public sealed record MeshyRequest(string? ImagePng64, string AiModel, string TextureModel, int TargetPolycount, string? Prompt = null, string? Pose = null)
{
    public const string SentPrompt = "none: image to 3D takes the concept image only; the card's prompt and negative prompt are recorded, not sent";

    /// <summary>The longest prompt text to 3D takes ("up to 800 characters. Longer text returns 400").</summary>
    public const int MaxTextPrompt = 800;

    /// <summary>True for text to 3D (no concept image).</summary>
    public bool FromText => ImagePng64 is null;

    /// <summary>The route the request is posted to.</summary>
    public string Path => FromText ? MeshyApi.TextPath : MeshyApi.CreatePath;

    /// <summary>The request body. An image goes as a data URI, so no picture is ever published at a URL.</summary>
    public JsonObject Body()
    {
        var body = new JsonObject();
        if (FromText) body["prompt"] = Prompt ?? throw new MeshGenException("a text-to-3D request needs a prompt");
        else body["image_url"] = "data:image/png;base64," + ImagePng64;
        body["ai_model"] = AiModel;
        body["texture_model"] = TextureModel;
        body["should_texture"] = true;
        body["target_polycount"] = TargetPolycount;
        body["target_formats"] = new JsonArray("glb");
        if (!FromText) body["multi_view_thumbnails"] = true;
        // T-1098: a body in a pose whose limbs stand clear of it, for the rig (pose_mode: a-pose or t-pose).
        if (Pose is not null) body["pose_mode"] = Pose;
        return body;
    }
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

/// <summary>
/// T-1098: one automatic rig of a generated body (docs.meshy.ai/en/api/rigging-and-animation, <c>POST /openapi/v1/rigging</c>): the generated model as a data URI
/// (so nothing is published at a URL), the height the service scales it to, the default <c>meshyrig</c> skeleton without fingers. 5 credits (docs.meshy.ai/en/api/pricing).
/// </summary>
public sealed record RigRequest(byte[] Glb, double HeightMeters)
{
    /// <summary>The largest model the service takes as a data URI ("100 MB as a data URI").</summary>
    public const int MaxDataUriBytes = 100 * 1024 * 1024;

    public JsonObject Body()
    {
        if (Glb.Length > MaxDataUriBytes) throw new MeshGenException($"the model is {Glb.Length / 1024 / 1024} MB; the rig takes at most 100 MB as a data URI");
        return new JsonObject
        {
            ["model_url"] = "data:model/gltf-binary;base64," + Convert.ToBase64String(Glb),
            ["animation_type"] = "biped",
            ["height_meters"] = HeightMeters,
        };
    }

    /// <summary>
    /// A rig task as the service reports it (<c>result.rigged_character_glb_url</c>) read into a <see cref="MeshyTask"/>: its <see cref="MeshyTask.GlbUrl"/> is the
    /// rigged character. The walking and running clips it also makes are not used: the theme's own library animates the body.
    /// </summary>
    public static MeshyTask Parse(JsonNode node)
    {
        string? Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;
        var error = node["task_error"] is JsonObject e ? Text(e["message"]) ?? Text(e["code"]) ?? "failed" : null;
        return new MeshyTask(
            Text(node["id"]) ?? throw new MeshGenException("meshy: a rig task without an id in the answer"),
            Text(node["status"]) ?? "UNKNOWN",
            node["progress"] is JsonValue p && p.TryGetValue<int>(out var progress) ? progress : 0,
            node["consumed_credits"] is JsonValue c && c.TryGetValue<int>(out var credits) ? credits : null,
            Text(node["result"]?["rigged_character_glb_url"]), null, null, new Dictionary<string, string>(), error);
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

    /// <summary>T-1098: asks for an automatic rig; the answer holds only the new task's id (<c>{"result": id}</c>), then <see cref="GetRig"/> follows it.</summary>
    string Rig(RigRequest request);

    MeshyTask GetRig(string taskId);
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
    public const string TextPath = "openapi/v2/text-to-3d";
    public const string TaskPath = "openapi/v2/tasks/";
    public const string BalancePath = "openapi/v1/balance";
    public const string RigPath = "openapi/v1/rigging";

    /// <summary>The only host result files are fetched from (docs.meshy.ai/en/api/asset-retention: "The URLs ... point at assets.meshy.ai").</summary>
    public const string AssetHost = "assets.meshy.ai";

    private static readonly TimeSpan CallTimeout = TimeSpan.FromMinutes(2);
    private const int ExcerptChars = 2000;
    private const int MessageChars = 400;

    /// <summary>
    /// Tries of one call that meets a passing fault (a dropped connection, a name that did not resolve, a busy service). A read is tried again on any of them; a
    /// create only when nothing can have been made: the connection never opened, or the service answered 429 (too many requests or too many tasks at once).
    /// </summary>
    public const int MaxAttempts = 8;
    private static readonly TimeSpan RetryStep = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(60);

    private readonly Func<HttpMessageHandler> _handler;
    private readonly Action<TimeSpan> _wait;
    private readonly string _key;

    public MeshyApi(Func<string, string?>? environment = null, Func<HttpMessageHandler>? handler = null, Action<TimeSpan>? wait = null)
    {
        _handler = handler ?? (() => new SocketsHttpHandler { AllowAutoRedirect = false });
        _wait = wait ?? Thread.Sleep;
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

    public MeshyTask Create(MeshyRequest request) => MeshyTask.Parse(Call(HttpMethod.Post, request.Path, request.Body(), request.FromText ? "text to 3D" : "image to 3D"));

    public MeshyTask Get(string taskId)
    {
        if (taskId.Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '-'))) throw new MeshGenException("meshy: a task id is letters, digits and dashes");
        return MeshyTask.Parse(Call(HttpMethod.Get, TaskPath + taskId, null, "task " + taskId));
    }

    public string Rig(RigRequest request)
    {
        var node = Call(HttpMethod.Post, RigPath, request.Body(), "rig");
        return node["result"] is JsonValue v && v.TryGetValue<string>(out var id) && id.Length > 0 ? id : throw new MeshGenException("meshy: rig: the answer has no task id");
    }

    public MeshyTask GetRig(string taskId)
    {
        if (taskId.Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '-'))) throw new MeshGenException("meshy: a task id is letters, digits and dashes");
        return RigRequest.Parse(Call(HttpMethod.Get, RigPath + "/" + taskId, null, "rig " + taskId));
    }

    public byte[] Download(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.Host != AssetHost)
            throw new MeshGenException($"meshy: refusing to download from outside https://{AssetHost}/");
        return WithRetries("a download", read: true, () =>
        {
            using var client = new HttpClient(_handler()) { Timeout = CallTimeout };
            using var response = client.Send(new HttpRequestMessage(HttpMethod.Get, uri));
            var body = response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode) return Fault<byte[]>(response, $"a download answered {(int)response.StatusCode} {response.ReasonPhrase}", null);
            return (body, null);
        });
    }

    private JsonNode Call(HttpMethod method, string path, JsonObject? body, string what) =>
        WithRetries(what, read: method == HttpMethod.Get, () =>
        {
            using var client = new HttpClient(_handler()) { Timeout = CallTimeout };
            using var message = new HttpRequestMessage(method, new Uri(Base, path));
            if (body is not null) message.Content = JsonContent.Create(body);
            message.Headers.TryAddWithoutValidation("Authorization", "Bearer " + _key);
            using var response = client.Send(message);
            var bytes = response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
                return Fault<JsonNode>(response, $"{what}: the API answered {(int)response.StatusCode} {response.ReasonPhrase}: {Excerpt(bytes)}", bytes);
            return (JsonNode.Parse(bytes) ?? throw new MeshGenException($"meshy: {what}: an empty answer"), null);
        });

    /// <summary>A failed answer: passing (429, or a 5xx a read may try again) with the wait the service asks for, or final.</summary>
    private (T?, Passing?) Fault<T>(HttpResponseMessage response, string message, byte[]? body)
    {
        var code = (int)response.StatusCode;
        var after = response.Headers.RetryAfter?.Delta;
        if (code == 429) return (default, new Passing(message, AnyCall: true, after ?? (body is not null && Excerpt(body).Contains("NoMore", StringComparison.Ordinal) ? TimeSpan.FromSeconds(30) : (TimeSpan?)null)));
        if (code >= 500) return (default, new Passing(message, AnyCall: false, after));
        throw new MeshGenException(Redact("meshy: " + message));
    }

    /// <summary>A fault worth another try: <see cref="AnyCall"/> when nothing can have been made, so a create may be tried again too.</summary>
    private sealed record Passing(string Message, bool AnyCall, TimeSpan? Wait);

    private T WithRetries<T>(string what, bool read, Func<(T? Result, Passing? Fault)> call)
    {
        for (var attempt = 1; ; attempt++)
        {
            Passing fault;
            try
            {
                var (result, passing) = call();
                if (passing is null) return result!;
                fault = passing;
            }
            catch (MeshGenException)
            {
                throw;
            }
            catch (HttpRequestException e) when (e.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError)
            {
                // The connection never opened: nothing reached the service.
                fault = new Passing($"{what}: the request failed: {e.GetType().Name}: {e.Message}", AnyCall: true, null);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
            {
                fault = new Passing($"{what}: the request failed: {e.GetType().Name}: {e.Message}", AnyCall: false, null);
            }
            if (!(read || fault.AnyCall) || attempt >= MaxAttempts)
                throw new MeshGenException(Redact($"meshy: {fault.Message}{(attempt > 1 ? $" (after {attempt} tries)" : "")}"));
            var wait = fault.Wait ?? TimeSpan.FromTicks(Math.Min(LongestWait.Ticks, RetryStep.Ticks * attempt));
            _wait(wait);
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
