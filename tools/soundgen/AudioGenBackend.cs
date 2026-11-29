using System.Diagnostics;
using System.Text.Json;

namespace Game.SoundGen;

/// <summary>Runs another program. A seam, so tests see exactly what the tool would run.</summary>
public interface IProcessRunner
{
    /// <summary>Runs <paramref name="file"/> with <paramref name="arguments"/> and extra environment (a null value removes the variable). Null when it cannot be started.</summary>
    ProcessResult? Run(string file, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?> environment, string? input);
}

public sealed record ProcessResult(int ExitCode, string Output, string Error);

public sealed class ProcessRunner : IProcessRunner
{
    public ProcessResult? Run(string file, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?> environment, string? input)
    {
        var start = new ProcessStartInfo(file)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        foreach (var (name, value) in environment)
        {
            if (value is null) start.Environment.Remove(name);
            else start.Environment[name] = value;
        }
        try
        {
            using var process = Process.Start(start);
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            process.StandardInput.Write(input ?? "");
            process.StandardInput.Close();
            process.WaitForExit();
            return new ProcessResult(process.ExitCode, output.Result, error.Result);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }
}

/// <summary>
/// Meta AudioCraft's AudioGen, run on this PC by <c>audiogen_runner.py</c>. The tool installs and downloads nothing: it checks for the package and the model's
/// files, and when one is missing it stops and prints the one command for the owner. The runner is started with the model libraries' offline switches set, so
/// they cannot fetch anything either.
/// </summary>
public sealed class AudioGenBackend : ISoundBackend
{
    public const string BackendName = "audiogen";
    public const string Model = "facebook/audiogen-medium";
    public const string Licence =
        "AudioCraft code: MIT. AudioGen model weights facebook/audiogen-medium: CC-BY-NC 4.0 (NonCommercial), as AudioCraft's README and the model card state, checked 2026-11-29. "
        + "That licence does not permit commercial use; the owner must check it, or get other terms, before publishing";

    private readonly IProcessRunner _runner;
    private readonly string _python;
    private readonly string _script;

    public AudioGenBackend(IProcessRunner runner, string python, string? script = null)
    {
        _runner = runner;
        _python = python;
        _script = script ?? Path.Combine(AppContext.BaseDirectory, "audiogen_runner.py");
    }

    /// <summary>Never a download, never the hosted API's key.</summary>
    private static readonly Dictionary<string, string?> Environment = new()
    {
        ["HF_HUB_OFFLINE"] = "1",
        ["TRANSFORMERS_OFFLINE"] = "1",
        ["HF_HUB_DISABLE_TELEMETRY"] = "1",
        [ElevenLabsBackend.KeyVariable] = null,
    };

    public string Name => BackendName;

    public bool MakesMusic => false;

    public SoundSource Prepare()
    {
        var probe = _runner.Run(_python, new[] { _script, "probe" }, Environment, null)
            ?? throw new SoundGenException(
                $"audiogen: cannot start Python as '{_python}'. Install Python for AudioCraft (docs/THEMES.md §5) and pass its path with --python.");
        Probe? answer = null;
        try { answer = JsonSerializer.Deserialize<Probe>(LastLine(probe.Output), JsonSerializerOptions.Web); }
        catch (JsonException) { }
        if (probe.ExitCode != 0 || answer is null)
            throw new SoundGenException($"audiogen: the check with '{_python}' failed (exit {probe.ExitCode}):\n{Tail(probe.Error)}");
        if (answer.Package is null)
            throw new SoundGenException(
                $"audiogen: the AudioCraft package is not installed for '{_python}'. This tool installs nothing. AudioCraft needs Python 3.9 and PyTorch 2.1.0 (its README), so use a Python 3.9 of its own. To install it, run:\n\n  {InstallCommand(_python)}\n");
        if (!answer.Model)
            throw new SoundGenException(
                $"audiogen: the model {Model} (and the text encoder it uses) is not on this PC. This tool downloads nothing. To download it, run:\n\n  {DownloadCommand(_python)}\n");
        return new SoundSource(BackendName, $"AudioCraft AudioGen {Model}", "audiocraft " + answer.Package, Licence);
    }

    public IEnumerable<(SoundRequest Request, Pcm Audio)> Generate(IReadOnlyList<SoundRequest> requests)
    {
        if (requests.Count == 0) yield break;
        var folder = Directory.CreateTempSubdirectory("soundgen-audiogen-").FullName;
        try
        {
            // One run for all of them: loading the model takes far longer than a sound.
            var jobs = requests.Select((r, i) => new { prompt = r.Prompt, seconds = Math.Max(1.0, Math.Ceiling(r.Seconds)), seed = r.Take, output = Path.Combine(folder, i + ".wav") });
            var run = _runner.Run(_python, new[] { _script, "generate" }, Environment, JsonSerializer.Serialize(new { model = Model, jobs }));
            if (run is not { ExitCode: 0 }) throw new SoundGenException($"audiogen: generating failed (exit {run?.ExitCode}):\n{Tail(run?.Error ?? "")}");
            for (var i = 0; i < requests.Count; i++)
            {
                var path = Path.Combine(folder, i + ".wav");
                if (!File.Exists(path)) throw new SoundGenException($"audiogen: it wrote no sound for {requests[i].Key}");
                yield return (requests[i], Pcm.FromWav(File.ReadAllBytes(path)));
            }
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }

    public static string InstallCommand(string python) => $"& \"{python}\" -m pip install \"torch==2.1.0\" setuptools wheel audiocraft";

    public static string DownloadCommand(string python) =>
        $"& \"{python}\" -c \"from audiocraft.models import AudioGen; AudioGen.get_pretrained('{Model}')\"";

    private static string LastLine(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? "";

    private static string Tail(string text) => string.Join("\n", text.Split('\n').TakeLast(15)).Trim();

    private sealed record Probe(string? Package, bool Model);
}
