using System.Net.Http.Json;
using System.Text.Json;

namespace Game.SoundGen;

/// <summary>
/// ElevenLabs' sound-effects API (https://elevenlabs.io/docs/api-reference/text-to-sound-effects/convert). The owner makes the account and the key.
/// <para>The key is read from the environment variable <see cref="KeyVariable"/> and nowhere else: there is no option and no file for it. It goes into one
/// request header of one fixed HTTPS address (redirects are not followed), and every message that could carry text from the request or the answer has it
/// blanked out. It is never written to a record, a file or the console.</para>
/// </summary>
public sealed class ElevenLabsBackend : ISoundBackend
{
    public const string BackendName = "elevenlabs";
    public const string KeyVariable = "ELEVENLABS_API_KEY";
    public const string Model = "eleven_text_to_sound_v2";
    public static readonly Uri Endpoint = new("https://api.elevenlabs.io/v1/sound-generation");

    /// <summary>Raw 16-bit PCM, which needs no decoder. 44.1 kHz PCM needs the Pro tier, so 24 kHz is asked for unless the owner says otherwise.</summary>
    public static readonly IReadOnlyList<string> OutputFormats = new[] { "pcm_16000", "pcm_22050", "pcm_24000", "pcm_44100" };
    public const string DefaultOutputFormat = "pcm_24000";

    private const double LongestSeconds = 30;
    private const double ShortestSeconds = 0.5;

    private readonly Func<string, string?> _environment;
    private readonly Func<HttpMessageHandler> _handler;
    private readonly string _format;
    private string? _key;

    public ElevenLabsBackend(Func<string, string?>? environment = null, Func<HttpMessageHandler>? handler = null, string outputFormat = DefaultOutputFormat)
    {
        _environment = environment ?? Environment.GetEnvironmentVariable;
        _handler = handler ?? (() => new SocketsHttpHandler { AllowAutoRedirect = false });
        if (!OutputFormats.Contains(outputFormat)) throw new SoundGenException($"elevenlabs: --output-format is one of {string.Join(", ", OutputFormats)}");
        _format = outputFormat;
    }

    public string Name => BackendName;

    public bool MakesMusic => false;

    public SoundSource Prepare()
    {
        var key = _environment(KeyVariable)?.Trim();
        if (string.IsNullOrEmpty(key))
            throw new SoundGenException(
                $"elevenlabs: the environment variable {KeyVariable} is not set. Create a key in your own ElevenLabs account and set it for this window only:\n\n"
                + $"  $env:{KeyVariable} = '<your key>'\n\nThe key is read from there only; never put it in a file of this repository.");
        // A header refuses other characters with a message that quotes the value, so it is refused here, without it.
        if (key.Any(c => c <= ' ' || c > '~'))
            throw new SoundGenException($"elevenlabs: {KeyVariable} holds a space, a line break or another character a key cannot have (its value is not shown)");
        _key = key;
        return new SoundSource(BackendName, "ElevenLabs sound effects API", Model,
            "ElevenLabs terms of service for the owner's plan on the day above; the owner checks that the plan allows commercial use (and what attribution it asks for) before publishing");
    }

    public IEnumerable<(SoundRequest Request, Pcm Audio)> Generate(IReadOnlyList<SoundRequest> requests)
    {
        if (_key is null) Prepare();
        using var client = new HttpClient(_handler()) { Timeout = TimeSpan.FromMinutes(3) };
        foreach (var request in requests) yield return (request, Send(client, request));
    }

    private Pcm Send(HttpClient client, SoundRequest request)
    {
        if (request.Seconds > LongestSeconds)
            throw new SoundGenException($"elevenlabs: {request.Key} asks for {request.Seconds:0.#} s (with its loop fade); the API makes at most {LongestSeconds} s");
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(Endpoint + "?output_format=" + _format))
            {
                Content = JsonContent.Create(new
                {
                    text = request.Prompt,
                    duration_seconds = Math.Max(ShortestSeconds, Math.Round(request.Seconds, 2)),
                    loop = request.Loop,
                    model_id = Model,
                }),
            };
            message.Headers.TryAddWithoutValidation("xi-api-key", _key);
            using var response = client.Send(message);
            var body = response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
                throw new SoundGenException(Redact($"elevenlabs: {request.Key}: the API answered {(int)response.StatusCode} {response.ReasonPhrase}: {Excerpt(body)}"));
            return Pcm.FromRaw16(body, int.Parse(_format[4..], System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (Exception e) when (e is not SoundGenException)
        {
            // The inner exception is dropped on purpose: nothing from the request may reach a log.
            throw new SoundGenException(Redact($"elevenlabs: {request.Key}: the request failed: {e.GetType().Name}: {e.Message}"));
        }
    }

    private static string Excerpt(byte[] body)
    {
        var text = System.Text.Encoding.UTF8.GetString(body);
        // Redacted whole and then cut, or a cut through the key would leave part of it.
        return text.Length <= 2000 ? text.ReplaceLineEndings(" ") : "(a long body, not shown)";
    }

    private string Redact(string text)
    {
        if (!string.IsNullOrEmpty(_key)) text = text.Replace(_key, "(key)", StringComparison.OrdinalIgnoreCase);
        return text.Length <= 400 ? text : text[..400] + " ...";
    }
}
