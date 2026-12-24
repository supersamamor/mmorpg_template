using Game.SoundGen;
using Microsoft.Extensions.Hosting;

return await Cli.Run(args, Console.WriteLine);

namespace Game.SoundGen
{
    /// <summary>The command line (docs/THEMES.md §5).</summary>
    public static class Cli
    {
        private const string Usage = """
            soundgen: makes a theme's sounds from its sound sheet (docs/THEMES.md §5). It installs and downloads nothing.

              list                                                  the sheet's keys, what the theme plays and how many takes each has
              generate --backend placeholder|audiogen|elevenlabs    make takes (into soundgen-out/<theme>/, not into the theme)
                       [--key a,b] [--kind sfx,ui,ambience,music]   which keys (default: all the back-end can make)
                       [--variations N]                             takes per key (default 1)
                       [--python <path>]                            audiogen: the Python that has AudioCraft (default: python)
                       [--output-format pcm_24000]                  elevenlabs: pcm_16000, pcm_22050, pcm_24000, pcm_44100 (Pro tier)
              review [--serve] [--port 7891]                        write the review page, or serve it on 127.0.0.1 until Ctrl+C
              choose --key k --take id[,id...]                      keep takes: copy into the theme, record the licence, point the manifest at them
                     [--commercial-use-confirmed "<plan or terms you checked>"]
              import --key k --file <recording.wav>                 bring in a recording made elsewhere as a take (T-1049: a CC0 music loop);
                     --title "..." --author "..." --source <page URL> --licence "<the page's licence line>"
                                                                    a loop keeps its own length; then listen and choose it
              check [--kind music] [--complete]                     the theme's chosen sounds against the sheet: format, length, size, loop,
                    [--allow-waiting a,b]                           licence, budget; --complete also fails a key still played from default,
                                                                    except the keys --allow-waiting names (each must be in the sheet)

            Everywhere: [--theme default] [--themes <dir>] [--out <dir>]
            The elevenlabs key is read from the environment variable ELEVENLABS_API_KEY only.
            """;

        public static async Task<int> Run(string[] args, Action<string> log, IProcessRunner? runner = null, ElevenLabsBackend? hosted = null)
        {
            try
            {
                if (args.Length == 0 || args[0] is "help" or "--help" or "-h")
                {
                    log(Usage);
                    return args.Length == 0 ? 2 : 0;
                }
                var command = args[0];
                var allowed = command switch
                {
                    "list" => Array.Empty<string>(),
                    "generate" => new[] { "backend", "key", "kind", "variations", "python", "output-format" },
                    "review" => new[] { "serve", "port" },
                    "choose" => new[] { "key", "take", "commercial-use-confirmed" },
                    "import" => new[] { "key", "file", "title", "author", "source", "licence" },
                    "check" => new[] { "kind", "complete", "allow-waiting" },
                    _ => throw new SoundGenException($"unknown command '{command}'; run with --help"),
                };
                var options = Options(args, allowed.Concat(new[] { "theme", "themes", "out" }).ToHashSet());
                var themes = options.GetValueOrDefault("themes") ?? Path.Combine(RepoRoot(), "themes");
                var outDir = options.GetValueOrDefault("out") ?? Path.Combine(themes, "..", "soundgen-out");
                var workspace = new Workspace(themes, options.GetValueOrDefault("theme") ?? "default", outDir);

                switch (command)
                {
                    case "list":
                        foreach (var key in workspace.Sheet.Sounds.Keys.OrderBy(k => k, StringComparer.Ordinal))
                            log($"  {key,-30} {workspace.Sheet.Sound(key).Kind,-9} takes: {workspace.Takes(key).Count,-3} theme: {string.Join(", ", workspace.ManifestFiles(key).Distinct())}");
                        log($"{workspace.Sheet.Sounds.Count} keys; theme audio {workspace.AudioBytes() / 1024.0:0.0} KB of {workspace.Sheet.Format.ThemeBudgetKb} KB");
                        return 0;

                    case "generate":
                        var name = options.GetValueOrDefault("backend") ?? throw new SoundGenException("name the back-end: --backend placeholder, audiogen or elevenlabs");
                        ISoundBackend backend = name switch
                        {
                            PlaceholderBackend.BackendName => new PlaceholderBackend(),
                            AudioGenBackend.BackendName => new AudioGenBackend(runner ?? new ProcessRunner(), options.GetValueOrDefault("python") ?? "python"),
                            ElevenLabsBackend.BackendName => hosted ?? new ElevenLabsBackend(outputFormat: options.GetValueOrDefault("output-format") ?? ElevenLabsBackend.DefaultOutputFormat),
                            _ => throw new SoundGenException($"unknown back-end '{name}'"),
                        };
                        var keys = Keys(workspace, options, backend, log);
                        var variations = Number(options, "variations", 1);
                        log($"soundgen: {keys.Count} key(s) x {variations} with {backend.Name}");
                        var failures = workspace.Generate(backend, keys, variations, DateTime.UtcNow, log);
                        log(failures == 0 ? $"done: takes are in {workspace.TakesDir}; listen with 'review --serve'" : $"FAILED: {failures} sound(s) could not be made");
                        return failures == 0 ? 0 : 1;

                    case "review":
                        if (!options.ContainsKey("serve"))
                        {
                            log($"review page written: {Review.Write(workspace)}");
                            return 0;
                        }
                        var port = Number(options, "port", 7891);
                        await using (var app = Review.Server(workspace, port))
                        {
                            await app.StartAsync();
                            log($"review page on http://127.0.0.1:{port}/ (this PC only). Ctrl+C stops it.");
                            await app.WaitForShutdownAsync();
                        }
                        return 0;

                    case "import":
                        var importKey = options.GetValueOrDefault("key") ?? throw new SoundGenException("name the key: --key music.map.plaza");
                        var file = options.GetValueOrDefault("file") ?? throw new SoundGenException("name the recording: --file <path to a WAV file>");
                        var source = new ImportSource(options.GetValueOrDefault("title") ?? "", options.GetValueOrDefault("author") ?? "",
                            options.GetValueOrDefault("source") ?? "", options.GetValueOrDefault("licence") ?? "");
                        var id = workspace.Import(importKey, file, source, DateTime.UtcNow, log);
                        log($"done: take {id} of {importKey} is in {workspace.TakesDir}; listen with 'review --serve', then 'choose --key {importKey} --take {id}'");
                        return 0;

                    case "check":
                        var complete = options.ContainsKey("complete");
                        var waiting = List(options.GetValueOrDefault("allow-waiting"));
                        foreach (var key in waiting) workspace.Sheet.Sound(key); // a mistyped key is refused, not silently allowed
                        var reports = TrackCheck.Run(workspace, List(options.GetValueOrDefault("kind")));
                        bool Fails(TrackReport r) => r.Problems.Count > 0 || (complete && r.Pending && !waiting.Contains(r.Key));
                        foreach (var report in reports)
                        {
                            var failed = Fails(report);
                            log($"  {(failed ? "FAIL" : report.Pending ? "wait" : "ok  ")} {report.Key,-30} plays from {report.PlaysFrom}");
                            foreach (var note in report.Notes) log("         " + note);
                            foreach (var problem in report.Problems) log("         problem: " + problem);
                        }
                        var failing = reports.Count(Fails);
                        log(failing == 0 ? $"check passed: {reports.Count} key(s), {reports.Count(r => r.Pending)} still from default" : $"check FAILED: {failing} key(s)");
                        return failing == 0 ? 0 : 1;

                    default:
                        var chosen = options.GetValueOrDefault("key") ?? throw new SoundGenException("name the key: --key sfx.ui.tap");
                        var takes = List(options.GetValueOrDefault("take"));
                        var files = workspace.Choose(chosen, takes, options.GetValueOrDefault("commercial-use-confirmed"));
                        log($"{chosen}: the theme '{workspace.Theme}' now plays {string.Join(", ", files)}");
                        if (!takes.All(t => t.StartsWith(PlaceholderBackend.BackendName, StringComparison.Ordinal)) && !options.ContainsKey("commercial-use-confirmed"))
                            log("  commercial use is NOT confirmed in the record (validate warns). Check the licence, then choose again with --commercial-use-confirmed \"<what you checked>\"");
                        log("  check it: dotnet run --project src/Game.Tools -- validate");
                        return 0;
                }
            }
            catch (Exception e) when (e is SoundGenException or InvalidDataException or IOException or UnauthorizedAccessException)
            {
                log("soundgen: " + e.Message);
                return 2;
            }
        }

        private static IReadOnlyList<string> Keys(Workspace workspace, Dictionary<string, string> options, ISoundBackend backend, Action<string> log)
        {
            var named = List(options.GetValueOrDefault("key"));
            var kinds = List(options.GetValueOrDefault("kind"));
            foreach (var kind in kinds)
                if (!workspace.Sheet.Kinds.ContainsKey(kind)) throw new SoundGenException($"the sheet has no kind '{kind}'");
            if (named.Count > 0)
            {
                foreach (var key in named) workspace.Sheet.Sound(key);
                return named;
            }
            var all = workspace.Sheet.Sounds.Where(s => kinds.Count == 0 || kinds.Contains(s.Value.Kind)).ToList();
            var keys = all.Where(s => backend.MakesMusic || s.Value.Kind != "music").Select(s => s.Key).ToList();
            if (keys.Count < all.Count) log($"soundgen: {all.Count - keys.Count} music key(s) left out: {backend.Name} does not make music (docs/THEMES.md §5)");
            return keys.Count > 0 ? keys : throw new SoundGenException("no key to make");
        }

        private static IReadOnlyList<string> List(string? value) =>
            value?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? Array.Empty<string>();

        private static int Number(Dictionary<string, string> options, string name, int fallback) =>
            !options.TryGetValue(name, out var text) ? fallback : int.TryParse(text, out var n) ? n : throw new SoundGenException($"--{name} takes a number");

        private static Dictionary<string, string> Options(string[] args, IReadOnlySet<string> allowed)
        {
            var options = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 1; i < args.Length; i++)
            {
                var name = args[i].StartsWith("--", StringComparison.Ordinal) ? args[i][2..] : "";
                // The argument itself is not repeated: it could be a key pasted where it does not belong.
                if (!allowed.Contains(name)) throw new SoundGenException($"argument {i + 1} is not an option of '{args[0]}'; run with --help");
                if (name is "serve" or "complete") { options[name] = ""; continue; }
                if (i + 1 >= args.Length) throw new SoundGenException($"--{name} needs a value");
                options[name] = args[++i];
            }
            return options;
        }

        private static string RepoRoot()
        {
            var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Game.sln"))) directory = directory.Parent;
            return directory?.FullName ?? throw new SoundGenException("run from inside the repository, or pass --themes");
        }
    }
}
