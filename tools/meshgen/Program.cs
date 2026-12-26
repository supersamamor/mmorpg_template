using Game.MeshGen;

return Cli.Run(args, Console.WriteLine);

namespace Game.MeshGen
{
    using System.Globalization;
    using System.Text.Json.Nodes;
    using Game.Content.Loading;
    using Game.Content.Themes;
    using Game.Content.Validation;

    /// <summary>Everything a run needs from outside, so tests can answer for the service, the clock and the waiting.</summary>
    public sealed record Services(Func<IMeshyApi> Api, Action<TimeSpan> Sleep, Func<DateTime> Now)
    {
        public static Services Real() => new(() => new MeshyApi(), Thread.Sleep, () => DateTime.Now);
    }

    /// <summary>The command line (docs/THEMES.md §7).</summary>
    public static class Cli
    {
        private const string Usage = """
            meshgen: makes the game theme's models with the Meshy API from approved concept cards (docs/THEMES.md §7).

              plan [--credit-cap N]                       the list, each asset's tries and the credits counted so far (no network)
              concept --key k [--godot godot]             draw the card's symbol into concept.image with Godot's SVG renderer
              balance                                     the account's credits (free, read-only)
              generate --key k --credit-cap N             ONE generation (it costs credits): refused past the asset's tries or the cap;
                                                          followed until done, then checked and, if it passes, written into the theme
              generate --keys k1,k2,... --credit-cap N [--parallel 8]
                                                          one generation of each key, at most --parallel running at once (Meshy's
                                                          Premium plan runs 30), in one process with one ledger; the cap and the
                                                          account's balance are checked before each one; a key past its tries is
                                                          skipped, a request the service turns down is reported and
                                                          the others go on; the first refusal by the cap or the balance
                                                          stops new ones
              process --key k --task id [--credit-cap N]  check and write an earlier generation of k again (no credits; from the
                                                          download kept in meshgen-out/, else from the service while it keeps the files);
                                                          an auto-rigged body (T-1098) not rigged yet is rigged first, which costs a rig
                                                          and needs --credit-cap
              pack                                        put the generated worn pieces on the theme's one character image (T-1089, THEMES §7):
                                                          character/character.png, the pieces with their texture coordinates moved
                                                          into their cells, default's placeholder parts copied onto it, the manifest
                                                          entries, and the pieces' plan rows to in_game (no network, no credits)
              check                                       the theme's generated models against the list and their records, and the
                                                          character image against a fresh pack (no network)

            Everywhere: [--list tools/meshgen/assets.yaml] [--ledger tools/meshgen/ledger.json] [--theme office] [--themes <dir>]
                        [--content <dir>] [--out meshgen-out]
            The key is read from the environment variable MESHY_API_KEY only (. ~/.config/meshy/env in the same command).
            """;

        private static readonly TimeSpan RenderTimeout = TimeSpan.FromMinutes(2);

        /// <summary>Generations running at once by default: well inside the 30 concurrent tasks of the owner's plan (docs.meshy.ai/en/api/rate-limits), and few
        /// enough that a run's reads stay far under the 20 requests a second.</summary>
        public const int DefaultParallel = 8;

        /// <summary>The Premium plan's concurrent tasks (docs.meshy.ai/en/api/rate-limits, 2026-12-25).</summary>
        public const int MostParallel = 30;

        public static int Run(string[] args, Action<string> log, Services? services = null)
        {
            services ??= Services.Real();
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
                    "plan" => new[] { "credit-cap" },
                    "concept" => new[] { "key", "godot" },
                    "balance" => Array.Empty<string>(),
                    "generate" => new[] { "key", "keys", "credit-cap", "parallel" },
                    "process" => new[] { "key", "task", "credit-cap" },
                    "check" => Array.Empty<string>(),
                    "pack" => Array.Empty<string>(),
                    _ => throw new MeshGenException($"unknown command '{command}'; run with --help"),
                };
                var options = Options(args, allowed.Concat(new[] { "list", "ledger", "theme", "themes", "content", "out" }).ToHashSet());
                var root = RepoRoot();
                var run = new Run(
                    AssetList.Load(options.GetValueOrDefault("list") ?? Path.Combine(root, "tools", "meshgen", "assets.yaml")),
                    Ledger.Load(options.GetValueOrDefault("ledger") ?? Path.Combine(root, "tools", "meshgen", "ledger.json")),
                    options.GetValueOrDefault("themes") ?? Path.Combine(root, "themes"),
                    options.GetValueOrDefault("theme") ?? "office",
                    options.GetValueOrDefault("content") ?? Path.Combine(root, "content"),
                    options.GetValueOrDefault("out") ?? Path.Combine(root, "meshgen-out"),
                    root, services, log);
                if (run.Theme == "default") throw new MeshGenException("the placeholder theme 'default' is generated by tools/themegen; generated models go into the game's theme");

                switch (command)
                {
                    case "plan": return run.Plan(options.TryGetValue("credit-cap", out var c) ? Number(c, "--credit-cap") : null);
                    case "concept": return run.Concept(Key(options), options.GetValueOrDefault("godot") ?? "godot");
                    case "balance":
                        var balance = services.Api().Balance();
                        log($"balance: {balance.Balance} credits ({balance.Monthly} monthly, {balance.Permanent} permanent)");
                        return 0;
                    case "generate":
                        if (!options.TryGetValue("credit-cap", out var cap)) throw new MeshGenException("generate costs credits: say the run's cap with --credit-cap N");
                        if (options.ContainsKey("key") == options.ContainsKey("keys")) throw new MeshGenException("name one asset with --key, or several with --keys k1,k2,...");
                        var parallel = options.TryGetValue("parallel", out var p) ? Number(p, "--parallel") : DefaultParallel;
                        if (parallel > MostParallel) throw new MeshGenException($"--parallel is at most {MostParallel} (Meshy's Premium plan runs 30 tasks at once)");
                        return options.TryGetValue("keys", out var keys)
                            ? run.Generate(keys.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), Number(cap, "--credit-cap"), parallel, batch: true)
                            : run.Generate(new[] { Key(options) }, Number(cap, "--credit-cap"), 1, batch: false);
                    case "pack":
                        return run.Pack();
                    case "process":
                        return run.Process(Key(options), options.GetValueOrDefault("task") ?? throw new MeshGenException("name the task: --task <id> (from the ledger)"),
                            options.TryGetValue("credit-cap", out var processCap) ? Number(processCap, "--credit-cap") : null);
                    default:
                        return run.Check();
                }
            }
            catch (MeshGenException e)
            {
                log("meshgen: " + e.Message);
                return 2;
            }
        }

        private static string Key(Dictionary<string, string> options) => options.GetValueOrDefault("key") ?? throw new MeshGenException("name the asset: --key model.monster.<name>");

        private static int Number(string text, string option) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : throw new MeshGenException($"{option} takes a whole number above 0");

        private static Dictionary<string, string> Options(string[] args, IReadOnlySet<string> allowed)
        {
            var options = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 1; i < args.Length; i++)
            {
                if (!args[i].StartsWith("--", StringComparison.Ordinal)) throw new MeshGenException($"unexpected '{args[i]}'; options start with --");
                var name = args[i][2..];
                if (!allowed.Contains(name)) throw new MeshGenException($"'{args[0]}' has no option --{name}");
                if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal)) throw new MeshGenException($"--{name} needs a value");
                options[name] = args[++i];
            }
            return options;
        }

        internal static string RepoRoot()
        {
            foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
                for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
                    if (File.Exists(Path.Combine(directory.FullName, "Game.sln"))) return directory.FullName;
            throw new MeshGenException("run from inside the repository (no Game.sln above the current folder)");
        }
    }

    /// <summary>One invocation: the list, the ledger, the theme and the services.</summary>
    internal sealed class Run
    {
        private readonly AssetList _list;
        private readonly Ledger _ledger;
        private readonly string _themes;
        private readonly string _content;
        private readonly string _out;
        private readonly string _root;
        private readonly Services _services;
        private readonly Action<string> _log;

        public Run(AssetList list, Ledger ledger, string themes, string theme, string content, string outDir, string root, Services services, Action<string> log)
        {
            (_list, _ledger, _themes, Theme, _content, _out, _root, _services, _log) = (list, ledger, themes, theme, content, outDir, root, services, log);
        }

        public string Theme { get; }

        private string ThemeDir => Path.Combine(_themes, Theme);

        private string FromRoot(string relative) => Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));

        public int Plan(int? cap)
        {
            var service = _list.Service;
            _log($"meshgen plan: {_list.Assets.Count} asset(s); {service.AiModel} + {service.TextureModel}, {service.CreditsPerGeneration} credits a generation, at most {service.MaxGenerationsPerAsset} each");
            var records = ThemeWriter.Load(ThemeDir).ToDictionary(r => r.Key);
            foreach (var asset in _list.Assets)
            {
                var tries = _ledger.Tries(asset.Key);
                var spent = _ledger.Generations.Where(g => g.Key == asset.Key).Sum(g => g.Counted);
                _log($"  {asset.Describe()}");
                _log($"      tries {tries} of {service.MaxGenerationsPerAsset}, {spent} credit(s); in the theme: {(records.TryGetValue(asset.Key, out var r) ? "task " + r.TaskId : "no")}; concept {(asset.Concept is null ? "none (text to 3D)" : File.Exists(FromRoot(asset.Concept.Image)) ? "ready" : "not drawn yet")}");
            }
            var left = _list.Assets.Sum(a => Math.Max(0, service.MaxGenerationsPerAsset - _ledger.Tries(a.Key))) * service.CreditsPerGeneration;
            _log($"counted so far: {_ledger.Spent} credit(s); every try left would cost {left} more" + (cap is { } c ? $"; the cap {c} leaves {c - _ledger.Spent}" : ""));
            if (AssetPlanOrNull() is { } plan)
            {
                var waiting = PlanLink.Waiting(plan, _list);
                _log($"the asset plan ({AssetPlanCheck.DisplayPath(Theme)}): {waiting.Count} key(s) with route meshy and an approved card have no entry in the list yet");
                foreach (var row in waiting) _log($"  {row.Key}  {row.Source}");
            }
            return 0;
        }

        /// <summary>The theme's asset plan (T-1085), or null when the theme has none.</summary>
        private Game.Shared.Definitions.AssetPlanDef? AssetPlanOrNull()
        {
            var path = AssetPlan.PathFor(_themes, Theme);
            try
            {
                return File.Exists(path) ? AssetPlan.Load(path) : null;
            }
            catch (InvalidDataException e)
            {
                throw new MeshGenException(e.Message);
            }
        }

        public int Concept(string key, string godot)
        {
            var spec = _list.Asset(key);
            var concept = spec.Concept ?? throw new MeshGenException($"{key} has no drawing on its card: it is made by text to 3D from its prompt, with no concept image");
            var sheet = FromRoot(concept.Sheet);
            if (!File.Exists(sheet)) throw new MeshGenException($"the design sheet {concept.Sheet} is not there");
            var png = FromRoot(concept.Image);
            // The SVG is a step, made again from the sheet each time; only the picture that is sent (and hashed in the record) is kept in the repository.
            var svg = Path.Combine(_out, "concepts", Path.GetFileNameWithoutExtension(png) + ".svg");
            Directory.CreateDirectory(Path.GetDirectoryName(png)!);
            Directory.CreateDirectory(Path.GetDirectoryName(svg)!);
            File.WriteAllText(svg, MeshGen.Concept.Svg(File.ReadAllText(sheet), concept));
            MeshGen.Concept.Render(godot, Path.Combine(AppContext.BaseDirectory, "svg_to_png.gd"), svg, png, TimeSpan.FromMinutes(2));
            _log($"concept of {key}: {Path.GetRelativePath(_root, png)} ({new FileInfo(png).Length / 1024} KB), from {concept.Sheet}#{concept.Symbol}");
            return 0;
        }

        /// <summary>
        /// One generation of each key, at most <paramref name="parallel"/> running at once, followed in one loop so the ledger has one writer. With
        /// <paramref name="batch"/> false (one key) every refusal is an error, as before; in a batch a key past its tries is skipped and the first refusal by the cap
        /// or the balance stops new submissions while the running ones are followed to the end.
        /// </summary>
        public int Generate(IReadOnlyList<string> keys, int cap, int parallel, bool batch)
        {
            _cap = cap;
            var specs = keys.Select(_list.Asset).ToList();
            foreach (var group in specs.GroupBy(s => s.Key).Where(g => g.Count() > 1)) throw new MeshGenException($"{group.Key} is named twice");
            foreach (var spec in specs.Where(s => s.Concept is not null))
                if (!File.Exists(FromRoot(spec.Concept!.Image))) throw new MeshGenException($"the concept image {spec.Concept.Image} is not drawn yet: run 'concept --key {spec.Key}' first");
            var service = _list.Service;
            var api = (IMeshyApi?)null;
            var queue = new Queue<AssetSpec>(specs);
            var running = new List<(AssetSpec Spec, MeshyTask Task, DateTime Deadline)>();
            var results = new SortedDictionary<string, string>(StringComparer.Ordinal);
            var stopped = (string?)null;
            var failures = 0;
            while (true)
            {
                while (stopped is null && queue.Count > 0 && running.Count < parallel)
                {
                    var spec = queue.Dequeue();
                    if (batch && _ledger.Tries(spec.Key) >= service.MaxGenerationsPerAsset)
                    {
                        results[spec.Key] = $"skipped: {_ledger.Tries(spec.Key)} tries already, the limit is {service.MaxGenerationsPerAsset}";
                        continue;
                    }
                    try
                    {
                        var task = Submit(spec, cap, () => api ??= _services.Api());
                        running.Add((spec, task, _services.Now() + TimeSpan.FromMinutes(service.TimeoutMinutes)));
                    }
                    catch (CreditRefusal e) when (batch)
                    {
                        // The cap or the balance (nothing was asked): no later generation can be paid either.
                        stopped = e.Message;
                        results[spec.Key] = "not generated: " + e.Message;
                        _log($"{spec.Key}: {e.Message}");
                        _log("no new generation is started; the running ones are followed to the end");
                    }
                    catch (MeshGenException e) when (batch)
                    {
                        // The service turned this one request down (its content, say): no task was made and nothing charged; the others go on.
                        results[spec.Key] = "not generated: " + e.Message;
                        failures++;
                        _log($"{spec.Key}: {e.Message}");
                    }
                }
                if (running.Count == 0) break;

                _services.Sleep(TimeSpan.FromSeconds(service.PollSeconds));
                foreach (var (spec, task, deadline) in running.ToList())
                {
                    MeshyTask now;
                    try
                    {
                        now = api!.Get(task.Id);
                    }
                    catch (MeshGenException e) when (batch)
                    {
                        _log($"{spec.Key}: task {task.Id} could not be read ({e.Message}); it still counts. Later: process --key {spec.Key} --task {task.Id}");
                        _ledger.Update(task.Id, g => g with { Outcome = "not followed (the service could not be read); follow it with 'process --task'" });
                        running.RemoveAll(r => r.Task.Id == task.Id);
                        results[spec.Key] = "not followed: read it later with process";
                        failures++;
                        continue;
                    }
                    if (!batch) _log($"  {now.Status} {now.Progress}%");
                    if (!now.Finished)
                    {
                        if (_services.Now() <= deadline) continue;
                        _ledger.Update(task.Id, g => g with { Status = now.Status, Outcome = "not finished in time; follow it with 'process --task'" });
                        var message = $"task {task.Id} did not finish in {service.TimeoutMinutes} min; it still counts. Later: process --key {spec.Key} --task {task.Id}";
                        if (!batch) throw new MeshGenException(message);
                        _log($"{spec.Key}: {message}");
                        running.RemoveAll(r => r.Task.Id == task.Id);
                        results[spec.Key] = "not finished in time";
                        failures++;
                        continue;
                    }
                    running.RemoveAll(r => r.Task.Id == task.Id);
                    int code;
                    try
                    {
                        code = Finish(spec, now, api!);
                    }
                    catch (MeshGenException e) when (batch)
                    {
                        _log($"{spec.Key}: {e.Message}");
                        code = 1;
                    }
                    results[spec.Key] = code == 0 ? "in theme " + Theme : _ledger.Find(task.Id)?.Outcome ?? "rejected";
                    if (code != 0) failures++;
                    if (!batch) return code;
                }
            }
            if (!batch) return failures == 0 ? 0 : 1;
            _log($"generate: {specs.Count} key(s); {results.Count(r => r.Value.StartsWith("in theme", StringComparison.Ordinal))} in the theme; {_ledger.Spent} credit(s) counted of the cap {cap}");
            foreach (var (key, result) in results) _log($"  {key}: {result}");
            foreach (var spec in queue) _log($"  {spec.Key}: not started{(stopped is null ? "" : " (stopped)")}");
            return failures == 0 && stopped is null && queue.Count == 0 && results.All(r => r.Value.StartsWith("in theme", StringComparison.Ordinal) || r.Value.StartsWith("skipped", StringComparison.Ordinal)) ? 0 : 1;
        }

        /// <summary>Asks for one generation after every limit is checked: the asset's tries, the run's cap and what the account can pay.</summary>
        private MeshyTask Submit(AssetSpec spec, int cap, Func<IMeshyApi> connect)
        {
            var service = _list.Service;
            _ledger.Allow(spec.Key, service.MaxGenerationsPerAsset, service.CreditsPerGeneration, cap);
            var api = connect();
            var balance = api.Balance();
            if (balance.Balance < service.CreditsPerGeneration)
                throw new CreditRefusal($"the account has {balance.Balance} credit(s), a generation costs {service.CreditsPerGeneration}: nothing was asked");
            _log($"{spec.Key}: try {_ledger.Tries(spec.Key) + 1} of {service.MaxGenerationsPerAsset}; {_ledger.Spent} of the cap {cap} counted; the account has {balance.Balance}");
            MeshyRequest request;
            if (spec.Concept is { } concept)
            {
                var png = File.ReadAllBytes(FromRoot(concept.Image));
                if (!Png.Is(png)) throw new MeshGenException($"{concept.Image} is not a PNG");
                request = new MeshyRequest(Convert.ToBase64String(png), service.AiModel, service.TextureModel, spec.Triangles, Pose: spec.Pose);
            }
            else
            {
                request = new MeshyRequest(null, service.AiModel, service.TextureModel, spec.Triangles, spec.Prompt.Trim());
            }
            var task = api.Create(request);
            _ledger.Add(new Generation(spec.Key, task.Id, Today(), service.AiModel, service.TextureModel, service.CreditsPerGeneration, null, task.Status, "submitted"));
            _log($"{spec.Key}: task {task.Id} submitted{(request.FromText ? " (text to 3D)" : "")}");
            return task;
        }

        /// <summary>Records what a finished task charged, then checks and writes it (<see cref="Accept"/>) when it succeeded.</summary>
        private int Finish(AssetSpec spec, MeshyTask task, IMeshyApi api)
        {
            var service = _list.Service;
            var credits = task.Status == MeshyTask.Succeeded ? task.ConsumedCredits ?? service.CreditsPerGeneration : task.ConsumedCredits ?? 0;
            _ledger.Update(task.Id, g => g with { Status = task.Status, Credits = credits });
            if (task.Status != MeshyTask.Succeeded)
            {
                _ledger.Update(task.Id, g => g with { Outcome = "failed: " + (task.Error ?? task.Status) });
                _log($"{spec.Key}: task {task.Id} {task.Status}: {task.Error}; {credits} credit(s) charged (a failed task is refunded)");
                return 1;
            }
            _log($"{spec.Key}: task {task.Id} done, {credits} credit(s)");
            return Accept(spec, task, api);
        }

        public int Process(string key, string taskId, int? cap = null)
        {
            _cap = cap;
            var spec = _list.Asset(key);
            var generation = _ledger.Find(taskId) ?? throw new MeshGenException($"task {taskId} is not in the ledger");
            if (generation.Key != key) throw new MeshGenException($"task {taskId} made {generation.Key}, not {key}");
            var cached = File.Exists(Path.Combine(WorkDir(key, taskId), ModelFileName));
            IMeshyApi? api = null;
            var task = new MeshyTask(taskId, MeshyTask.Succeeded, 100, generation.Credits, null, null, null, new Dictionary<string, string>(), null);
            if (!cached)
            {
                api = _services.Api();
                task = api.Get(taskId);
                if (task.Status != MeshyTask.Succeeded) throw new MeshGenException($"task {taskId} is {task.Status}; only a finished task can be processed");
                var credits = task.ConsumedCredits ?? generation.Estimate;
                _ledger.Update(taskId, g => g with { Status = task.Status, Credits = credits });
            }
            return Accept(spec, task, api);
        }

        /// <summary>The run's credit cap, for a rig bought on the way (T-1098); null in a run that may buy nothing.</summary>
        private int? _cap;

        /// <summary>The ledger's key for the rigs of a body: a rig is not a generation, so it does not count against the asset's tries, but it counts against the cap.</summary>
        public static string RigLedgerKey(string key) => key + "#rig";

        /// <summary>The ledger's model name for a rig (its estimate is <see cref="ServiceSettings.CreditsPerRig"/>).</summary>
        public const string RigModel = "rigging";

        private const string RiggedFileName = "rigged.glb";

        /// <summary>
        /// T-1098: the rigged body of generation <paramref name="taskId"/>: the kept download, else one automatic rig, bought after the same limits as a generation
        /// (at most <see cref="ServiceSettings.MaxGenerationsPerAsset"/> rigs per asset, the run's cap, the account's balance), recorded in the ledger before it is
        /// followed, and downloaded beside the generation.
        /// </summary>
        private byte[] Rigged(AssetSpec spec, string taskId, IMeshyApi? api)
        {
            var path = Path.Combine(WorkDir(spec.Key, taskId), RiggedFileName);
            if (File.Exists(path)) return File.ReadAllBytes(path);
            var service = _list.Service;
            var cap = _cap ?? throw new MeshGenException($"{spec.Key}: generation {taskId} is not rigged yet; a rig costs {service.CreditsPerRig} credit(s): say the run's cap with --credit-cap N");
            var ledgerKey = RigLedgerKey(spec.Key);
            _ledger.Allow(ledgerKey, service.MaxGenerationsPerAsset, service.CreditsPerRig, cap);
            api ??= _services.Api();
            var balance = api.Balance();
            if (balance.Balance < service.CreditsPerRig) throw new CreditRefusal($"the account has {balance.Balance} credit(s), a rig costs {service.CreditsPerRig}: nothing was asked");
            var id = api.Rig(new RigRequest(File.ReadAllBytes(Path.Combine(WorkDir(spec.Key, taskId), ModelFileName)), service.RigHeightMeters));
            _ledger.Add(new Generation(ledgerKey, id, Today(), RigModel, "meshyrig", service.CreditsPerRig, null, "PENDING", "rig of " + taskId));
            _log($"{spec.Key}: rig {id} submitted for generation {taskId}; {_ledger.Spent} of the cap {cap} counted");
            var deadline = _services.Now() + TimeSpan.FromMinutes(service.TimeoutMinutes);
            while (true)
            {
                _services.Sleep(TimeSpan.FromSeconds(service.PollSeconds));
                var rig = api.GetRig(id);
                if (!rig.Finished)
                {
                    if (_services.Now() <= deadline) continue;
                    _ledger.Update(id, g => g with { Status = rig.Status, Outcome = "not finished in time" });
                    throw new MeshGenException($"rig {id} did not finish in {service.TimeoutMinutes} min; it still counts");
                }
                var credits = rig.Status == MeshyTask.Succeeded ? rig.ConsumedCredits ?? service.CreditsPerRig : rig.ConsumedCredits ?? 0;
                _ledger.Update(id, g => g with { Status = rig.Status, Credits = credits });
                if (rig.Status != MeshyTask.Succeeded || rig.GlbUrl is null)
                {
                    _ledger.Update(id, g => g with { Outcome = "failed: " + (rig.Error ?? rig.Status) });
                    throw new MeshGenException($"rig {id} {rig.Status}: {rig.Error}; {credits} credit(s) charged (a failed rig is refunded)");
                }
                File.WriteAllBytes(path, api.Download(rig.GlbUrl));
                _ledger.Update(id, g => g with { Outcome = "rigged: " + Path.GetRelativePath(_root, path) });
                _log($"{spec.Key}: rig {id} done, {credits} credit(s)");
                return File.ReadAllBytes(path);
            }
        }

        private const string ModelFileName = "model.glb";
        private const string TextureFileName = "base_color.png";

        private string WorkDir(string key, string taskId) => Path.Combine(_out, key, taskId);

        /// <summary>Downloads (or reuses the kept download), builds, checks, and writes into the theme when every check passes.</summary>
        private int Accept(AssetSpec spec, MeshyTask task, IMeshyApi? api)
        {
            var work = WorkDir(spec.Key, task.Id);
            Directory.CreateDirectory(work);
            var modelPath = Path.Combine(work, ModelFileName);
            if (!File.Exists(modelPath))
            {
                if (api is null || task.GlbUrl is null) throw new MeshGenException($"task {task.Id} has no model file to download");
                File.WriteAllBytes(modelPath, api.Download(task.GlbUrl));
                if (task.BaseColorUrl is not null) File.WriteAllBytes(Path.Combine(work, TextureFileName), api.Download(task.BaseColorUrl));
                foreach (var (view, url) in task.Views) File.WriteAllBytes(Path.Combine(work, $"view_{view}.png"), api.Download(url));
                if (task.ThumbnailUrl is not null) File.WriteAllBytes(Path.Combine(work, "thumbnail.png"), api.Download(task.ThumbnailUrl));
            }
            var texturePath = Path.Combine(work, TextureFileName);
            var source = ModelBuilder.Read(GltfFile.Load(modelPath), () => File.Exists(texturePath) ? File.ReadAllBytes(texturePath) : null);
            _log($"{spec.Key}: generated {source.Indices.Length / 3} triangles, {source.Texture.Width}x{source.Texture.Height} texture ({source.TextureNote}); kept in {Path.GetRelativePath(_root, work)}");

            var library = Library(spec);
            byte[] glb;
            if (spec.AutoRig)
            {
                var rigged = GltfFile.FromGlb(Rigged(spec, task.Id, api), spec.Key);
                var bound = HumanoidBinder.Bind(rigged, source.Texture, spec, ModelBuilder.RigOf(library ?? throw new MeshGenException($"the animation library {spec.Anims} was not found")), _list.Service.RigBones);
                foreach (var note in bound.Notes) _log("  bind: " + note);
                glb = bound.Glb;
            }
            else glb = ModelBuilder.Build(source, spec, library is null ? null : ModelBuilder.RigOf(library));
            var report = ModelCheck.Run(glb, spec, library);
            _log($"  {ModelCheck.Describe(report, spec)}");
            foreach (var note in report.Notes) _log("  note: " + note);
            File.WriteAllBytes(Path.Combine(work, "built.glb"), glb);
            if (!report.Passed)
            {
                foreach (var problem in report.Problems) _log("  problem: " + problem);
                _ledger.Update(task.Id, g => g with { Outcome = "rejected: " + string.Join("; ", report.Problems) });
                _log($"{spec.Key}: REJECTED; the theme is unchanged (the built model is {Path.GetRelativePath(_root, Path.Combine(work, "built.glb"))})");
                return 1;
            }

            var generation = _ledger.Find(task.Id)!;
            var record = new ModelRecord(spec.Key, spec.File, _list.Service.Name, task.Id, generation.AiModel, generation.TextureModel, generation.Date, spec.Source,
                spec.Concept is { } concept ? $"{concept.Sheet}#{concept.Symbol} -> {concept.Image}" : ThemeWriter.NoConcept,
                spec.Concept is { } c ? ThemeWriter.Hash(File.ReadAllBytes(FromRoot(c.Image))) : "",
                spec.Prompt.Trim(), spec.NegativePrompt.Trim(), spec.Concept is null ? ThemeWriter.SentTextPrompt : MeshyRequest.SentPrompt, $"{_list.Service.Licence.Trim()} (read {_list.Service.LicenceRead.Trim()})",
                generation.Counted + RigCredits(task.Id), report.Triangles, report.TextureSide, spec.Body ? ThemeWriter.HandWorkBody : spec.Worn ? ThemeWriter.HandWorkWorn : ThemeWriter.HandWorkPending, ThemeWriter.Hash(glb));

            // The theme's own contract check runs over the written model; on an error the theme is put back as it was.
            var saved = Snapshot(spec);
            ThemeWriter.Write(ThemeDir, spec, glb, record);
            var errors = ThemeErrors(spec);
            if (errors.Count > 0)
            {
                Restore(saved);
                foreach (var error in errors) _log("  validate: " + error);
                _ledger.Update(task.Id, g => g with { Outcome = "rejected by validate: " + string.Join("; ", errors) });
                _log($"{spec.Key}: REJECTED by the theme check; the theme is unchanged");
                return 1;
            }
            if (ThemeWriter.MarkPlan(ThemeDir, spec.Key, shipped: !spec.Packed) is { } status) _log($"{spec.Key}: its row in {AssetPlanCheck.DisplayPath(Theme)} is now {status}");
            _ledger.Update(task.Id, g => g with { Outcome = "in theme " + Theme });
            _log(spec.Packed
                ? $"{spec.Key}: written to themes/{Theme}/{spec.File} and {ThemeWriter.RecordsPath}, not into the manifest: a worn piece is painted onto the character image first (THEMES §1.9)"
                : $"{spec.Key}: written to themes/{Theme}/{spec.File}, its manifest entry and {ThemeWriter.RecordsPath}. Look at it in the client before it is kept; the face is still to be painted by hand.");
            return 0;
        }

        /// <summary>The credits of the rigs made of generation <paramref name="taskId"/> (T-1098), so a body's record says what it cost in all.</summary>
        private int RigCredits(string taskId) => _ledger.Generations.Where(g => g.AiModel == RigModel && g.Outcome.Contains(taskId, StringComparison.Ordinal)).Sum(g => g.Counted);

        /// <summary>The animation library file the model's clips come from, found through the theme chain (this theme, then default).</summary>
        private GltfFile? Library(AssetSpec spec)
        {
            if (spec.Anims is null) return null;
            foreach (var theme in new[] { Theme, "default" }.Distinct())
            {
                var manifest = Path.Combine(_themes, theme, "asset-manifest.json");
                if (!File.Exists(manifest)) continue;
                if (JsonNode.Parse(File.ReadAllText(manifest))?[spec.Anims]?["file"]?.GetValue<string>() is not { } file) continue;
                var path = Path.Combine(_themes, theme, file.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(path)) return GltfFile.Load(path);
            }
            return null;
        }

        private List<string> ThemeErrors(AssetSpec spec)
        {
            var boot = ContentBoot.Check(_content, Theme, _themes);
            var issues = boot.Issues.ToList();
            if (boot.Database is { } database) issues.AddRange(ThemeCheck.Check(database, _themes, Theme));
            // This theme's findings about this key: another theme's entry for the same key (default's placeholder variant) is that theme's business.
            var here = Path.Combine(_themes, Theme);
            bool InThisTheme(ValidationIssue i) => Path.GetFullPath(i.File, _root).StartsWith(Path.GetFullPath(here), StringComparison.Ordinal)
                || i.File.Replace('\\', '/').Contains($"themes/{Theme}/", StringComparison.Ordinal);
            return issues.Where(i => i.Severity == ValidationSeverity.Error && InThisTheme(i)
                    && (i.Path.StartsWith(spec.Key, StringComparison.Ordinal) || i.Message.Contains(spec.Key, StringComparison.Ordinal)))
                .Select(i => i.ToString()).ToList();
        }

        private Dictionary<string, byte[]?> Snapshot(AssetSpec spec)
        {
            var paths = new[] { spec.File, "asset-manifest.json", ThemeWriter.RecordsPath, AssetPlan.FileName }.Select(p => Path.Combine(ThemeDir, p.Replace('/', Path.DirectorySeparatorChar)));
            return paths.ToDictionary(p => p, p => File.Exists(p) ? File.ReadAllBytes(p) : null);
        }

        private static void Restore(Dictionary<string, byte[]?> saved)
        {
            foreach (var (path, bytes) in saved)
                if (bytes is null) File.Delete(path);
                else File.WriteAllBytes(path, bytes);
        }

        /// <summary>Packs the theme's character image and writes it (T-1089, <see cref="CharacterImage"/>).</summary>
        public int Pack()
        {
            var pack = CharacterImage.Generate(_themes, Theme, _list, AssetPlanOrNull());
            var changed = CharacterImage.Write(ThemeDir, pack);
            foreach (var region in pack.Regions) _log($"  {region.Key}: cell {region.X},{region.Y} ({region.Size}x{region.Size})");
            _log($"packed {pack.Regions.Count} worn piece(s) and {pack.Placeholders.Count} placeholder part(s) onto themes/{Theme}/{ThemeContract.CharacterImageFile}; {changed} file(s) written or removed");
            _log($"room left: {pack.Placement.FreeCells} cell(s) of {CharacterImage.Cell} and {pack.Placement.FreeSmallCells} of {CharacterImage.SmallCell} ({pack.Placement.FreeAsSmallCells} small cells in all)");
            return 0;
        }

        public int Check()
        {
            var records = ThemeWriter.Load(ThemeDir);
            var failures = 0;
            foreach (var record in records)
            {
                var problems = new List<string>();
                var spec = _list.Assets.FirstOrDefault(a => a.Key == record.Key);
                var path = Path.Combine(ThemeDir, record.File.Replace('/', Path.DirectorySeparatorChar));
                if (spec is null) problems.Add("not in the asset list");
                if (!File.Exists(path)) problems.Add($"{record.File} is missing");
                else
                {
                    var bytes = File.ReadAllBytes(path);
                    if (ThemeWriter.Hash(bytes) != record.Sha256) problems.Add($"{record.File} is not the recorded file (sha256 differs): record a hand-painted version as such");
                    if (spec is not null) problems.AddRange(ModelCheck.Run(bytes, spec, Library(spec)).Problems);
                }
                if (_ledger.Find(record.TaskId) is null) problems.Add($"task {record.TaskId} is not in the ledger");
                _log($"  {(problems.Count == 0 ? "ok  " : "FAIL")} {record.Key} (task {record.TaskId})");
                foreach (var problem in problems) _log("         " + problem);
                if (problems.Count > 0) failures++;
            }
            var models = Directory.Exists(Path.Combine(ThemeDir, "models"))
                ? Directory.EnumerateFiles(Path.Combine(ThemeDir, "models"), "*.glb", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(ThemeDir, f).Replace('\\', '/')).ToList()
                : new List<string>();
            foreach (var orphan in models.Where(m => records.All(r => r.File != m)))
            {
                _log($"  FAIL {orphan}: a model without a provenance record");
                failures++;
            }
            if (AssetPlanOrNull() is { } plan)
                foreach (var problem in PlanLink.Problems(plan, _list, records.Select(r => r.Key), AssetPlanCheck.DisplayPath(Theme)))
                {
                    _log($"  FAIL {problem}");
                    failures++;
                }
            // T-1089: the character image against a fresh pack, once the theme has one or has a piece to put on it.
            if (Directory.Exists(Path.Combine(ThemeDir, ThemeContract.CharacterFolder)) || CharacterImage.HasPieces(_themes, Theme, _list, AssetPlanOrNull()))
            {
                var pack = CharacterImage.Generate(_themes, Theme, _list, AssetPlanOrNull());
                foreach (var problem in CharacterImage.Differences(ThemeDir, pack, AssetPlanOrNull()))
                {
                    _log($"  FAIL {problem}");
                    failures++;
                }
                _log($"  the character image: {pack.Regions.Count} worn piece(s) and {pack.Placeholders.Count} placeholder part(s) on {ThemeContract.CharacterImageFile}");
            }
            _log(failures == 0 ? $"{records.Count} generated model(s), all recorded and inside their budgets" : $"FAILED: {failures}");
            return failures == 0 ? 0 : 1;
        }

        private string Today() => _services.Now().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
