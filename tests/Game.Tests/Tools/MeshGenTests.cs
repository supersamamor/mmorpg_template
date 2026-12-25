using System.Net;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using Game.Content.Themes;
using Game.MeshGen;
using Game.ThemeGen;

namespace Game.Tests.Tools;

/// <summary>
/// tools/meshgen (T-1036, docs/THEMES.md §7): the asset list, the limits (tries per asset, the credit cap), the model it builds and checks, what it writes into a
/// theme, and the key. No test touches the network: the service answers with responses shaped as its documentation shows them, from a fake HTTP handler.
/// </summary>
public sealed class MeshGenTests : IDisposable
{
    private const string Secret = "msy_TEST_SENTINEL_0123456789abcdef";
    private const string Key = "model.monster.exhaust_cloud";
    private const string TaskId = "0193b7e2-5c1a-7d3e-9f40-2a8b6c4d1e07";
    private static readonly string RepoRoot = Game.Tests.World.TestGrids.RepoRoot();

    private readonly string _root = Path.Combine(Path.GetTempPath(), "meshgen-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _log = new();

    public MeshGenTests()
    {
        // A themes folder with the game's theme and what of default the pilot needs (its manifest and the blob library), the list, and the concept image.
        foreach (var file in new[] { "office/asset-manifest.json", "default/asset-manifest.json", "default/palette.json", "default/anims/blob.glb" })
        {
            var to = Path.Combine(Themes, file);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(Path.Combine(RepoRoot, "themes", file), to);
        }
        Directory.CreateDirectory(Path.Combine(_root, "tools"));
        var list = File.ReadAllText(Path.Combine(RepoRoot, "tools", "meshgen", "assets.yaml"))
            .Replace("image: tools/meshgen/concepts/exhaust_cloud.png", "image: " + Concept.Replace('\\', '/'));
        File.WriteAllText(ListPath, list);
        File.WriteAllBytes(Concept, Png.Write(Checker(32, 255)));
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private string Themes => Path.Combine(_root, "themes");
    private string Office => Path.Combine(Themes, "office");
    private string ListPath => Path.Combine(_root, "tools", "assets.yaml");
    private string LedgerPath => Path.Combine(_root, "tools", "ledger.json");
    private string Concept => Path.Combine(_root, "concept.png");
    private string Out => Path.Combine(_root, "meshgen-out");
    private string Log => string.Join("\n", _log);

    private int Run(Services services, params string[] args) =>
        Cli.Run(args.Concat(new[] { "--list", ListPath, "--ledger", LedgerPath, "--themes", Themes, "--content", Path.Combine(RepoRoot, "content"), "--out", Out }).ToArray(), _log.Add, services);

    private static Services With(IMeshyApi api) => new(() => api, _ => { }, () => new DateTime(2026, 12, 25, 9, 0, 0));

    private static Services Http(FakeHttp http, string? key = Secret) =>
        new(() => new MeshyApi(name => name == MeshyApi.KeyVariable ? key : null, () => http), _ => { }, () => new DateTime(2026, 12, 25, 9, 0, 0));

    private static Services Unreachable() => new(() => throw new InvalidOperationException("the service may not be asked"), _ => { }, () => DateTime.UnixEpoch);

    // ---------------- recorded answers ----------------

    private const string Assets = "https://assets.meshy.ai/abc/tasks/" + TaskId + "/output/";

    private static string TaskJson(string status, int progress, int? credits, bool output = true, string? error = null) =>
        new JsonObject
        {
            ["id"] = TaskId,
            ["type"] = "image-to-3d",
            ["status"] = status,
            ["progress"] = progress,
            ["consumed_credits"] = credits,
            ["task_error"] = error is null ? null : new JsonObject { ["type"] = "task_failed", ["code"] = "generation_failed", ["message"] = error },
            ["output"] = !output ? null : new JsonObject
            {
                ["model_urls"] = new JsonObject { ["glb"] = Assets + "model.glb?Expires=1" },
                ["texture_urls"] = new JsonArray(new JsonObject { ["base_color"] = Assets + "texture_0.png?Expires=1" }),
                ["thumbnail_url"] = Assets + "preview.png?Expires=1",
                ["thumbnail_urls"] = new JsonObject { ["front"] = Assets + "preview_front.png?Expires=1" },
            },
        }.ToJsonString();

    /// <summary>The service as a fake HTTP server: the balance, a create, two reads (running, then <paramref name="final"/>) and the files.</summary>
    private static FakeHttp Service(string final, byte[]? glb = null, int balance = 3100)
    {
        var reads = 0;
        glb ??= GeneratedModel(1.0f, 16); // 1,024 triangles
        return new FakeHttp(request =>
        {
            var url = request.RequestUri!.ToString();
            if (url.EndsWith("/openapi/v1/balance", StringComparison.Ordinal)) return Json($"{{\"balance\":{balance},\"monthly_credits\":{balance},\"permanent_credits\":0,\"monthly_resets_at\":null}}");
            if (url.EndsWith("/openapi/v2/image-to-3d", StringComparison.Ordinal)) return Json(TaskJson("PENDING", 0, null, output: false), HttpStatusCode.Accepted);
            if (url.Contains("/openapi/v2/tasks/" + TaskId, StringComparison.Ordinal)) return Json(reads++ == 0 ? TaskJson("IN_PROGRESS", 40, null, output: false) : final);
            if (url.StartsWith(Assets + "model.glb", StringComparison.Ordinal)) return Bytes(glb);
            if (url.StartsWith(Assets, StringComparison.Ordinal)) return Bytes(Png.Write(Checker(16, 255)));
            return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"message\":\"no such route\"}") };
        });
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Bytes(byte[] body) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };

    private sealed class FakeHttp : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _answer;
        public List<(string Url, string Headers, string Body)> Sent { get; } = new();

        public FakeHttp(Func<HttpRequestMessage, HttpResponseMessage> answer) => _answer = answer;

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Sent.Add((request.RequestUri!.ToString(), request.Headers.ToString(), request.Content?.ReadAsStringAsync(cancellationToken).Result ?? ""));
            return _answer(request);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(Send(request, cancellationToken));
    }

    // ---------------- synthetic models ----------------

    /// <summary>A picture of two colours in squares.</summary>
    private static Picture Checker(int size, byte alpha)
    {
        var picture = new Picture(size, size);
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var o = (y * size + x) * 4;
                var light = ((x / 4) + (y / 4)) % 2 == 0;
                picture.Rgba[o] = light ? (byte)200 : (byte)60;
                picture.Rgba[o + 1] = 120;
                picture.Rgba[o + 2] = light ? (byte)90 : (byte)210;
                picture.Rgba[o + 3] = alpha;
            }
        return picture;
    }

    /// <summary>
    /// A model as an image-to-3D service returns one: a UV sphere of about <paramref name="rings"/>² x 2 triangles, <paramref name="height"/> tall around its centre,
    /// facing +Z, a PBR material with an embedded PNG base colour image.
    /// </summary>
    private static byte[] GeneratedModel(float height, int rings, int textureSide = 128)
    {
        var positions = new List<float>();
        var normals = new List<float>();
        var uvs = new List<float>();
        var indices = new List<int>();
        var segments = rings * 2;
        for (var r = 0; r <= rings; r++)
            for (var s = 0; s <= segments; s++)
            {
                var theta = MathF.PI * r / rings;
                var phi = 2 * MathF.PI * s / segments;
                var n = new Vector3(MathF.Sin(theta) * MathF.Cos(phi), MathF.Cos(theta), MathF.Sin(theta) * MathF.Sin(phi));
                positions.AddRange(new[] { n.X * height / 2, n.Y * height / 2, n.Z * height / 2 });
                normals.AddRange(new[] { n.X, n.Y, n.Z });
                uvs.AddRange(new[] { (float)s / segments, (float)r / rings });
            }
        for (var r = 0; r < rings; r++)
            for (var s = 0; s < segments; s++)
            {
                int a = r * (segments + 1) + s, b = a + segments + 1;
                indices.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
            }
        var file = GltfFile.FromJson("{\"asset\":{\"version\":\"2.0\"}}", Array.Empty<byte>());
        var attributes = new JsonObject
        {
            ["POSITION"] = file.AddFloatAccessor(positions.ToArray(), "VEC3", minMax: true),
            ["TEXCOORD_0"] = file.AddFloatAccessor(uvs.ToArray(), "VEC2"),
            ["NORMAL"] = file.AddFloatAccessor(normals.ToArray(), "VEC3"),
        };
        var indexView = file.AddView(indices.SelectMany(i => BitConverter.GetBytes((uint)i)).ToArray(), 34963);
        file.Array("accessors").Add(new JsonObject { ["bufferView"] = indexView, ["componentType"] = 5125, ["count"] = indices.Count, ["type"] = "SCALAR" });
        var image = file.AddView(Png.Write(Checker(textureSide, 255)));
        file.Array("images").Add(new JsonObject { ["bufferView"] = image, ["mimeType"] = "image/png" });
        file.Array("textures").Add(new JsonObject { ["source"] = 0 });
        file.Array("materials").Add(new JsonObject { ["pbrMetallicRoughness"] = new JsonObject { ["baseColorTexture"] = new JsonObject { ["index"] = 0 }, ["metallicFactor"] = 0 }, ["doubleSided"] = true });
        file.Array("meshes").Add(new JsonObject { ["primitives"] = new JsonArray(new JsonObject { ["attributes"] = attributes, ["indices"] = file.Array("accessors").Count - 1, ["material"] = 0 }) });
        file.Array("nodes").Add(new JsonObject { ["name"] = "geometry_0", ["mesh"] = 0 });
        file.Json["scenes"] = new JsonArray(new JsonObject { ["nodes"] = new JsonArray(0) });
        return file.ToGlb();
    }

    private static AssetSpec Spec(Action<AssetSpec>? change = null)
    {
        var spec = AssetList.Load(Path.Combine(RepoRoot, "tools", "meshgen", "assets.yaml")).Asset(Key);
        change?.Invoke(spec);
        return spec;
    }

    private static GltfFile Blob() => GltfFile.Load(Path.Combine(RepoRoot, "themes", "default", "anims", "blob.glb"));

    private static byte[] Build(AssetSpec spec, byte[] generated) =>
        ModelBuilder.Build(ModelBuilder.Read(GltfFile.FromGlb(generated), () => null), spec, spec.Rig is null ? null : ModelBuilder.RigOf(Blob()));

    // ---------------- the asset list ----------------

    [Fact]
    public void The_repository_list_reads_and_names_the_pilot_from_its_approved_card()
    {
        var list = AssetList.Load(Path.Combine(RepoRoot, "tools", "meshgen", "assets.yaml"));
        list.Service.MaxGenerationsPerAsset.ShouldBeLessThanOrEqualTo(Limits.MostGenerationsPerAsset);
        list.Service.CreditsPerGeneration.ShouldBeGreaterThan(0);
        list.Service.Licence.ShouldContain("commercial use");
        var pilot = list.Asset(Key);
        pilot.Source.ShouldContain("D-1035");
        pilot.Rig.ShouldBe("blob");
        pilot.File.ShouldBe("models/monster/exhaust_cloud.glb");
        pilot.TriangleLimit.ShouldBeLessThanOrEqualTo(ThemeContract.CharacterLod1Triangles, "a living model without a far mesh");
        pilot.Texture.ShouldBeLessThanOrEqualTo(ThemeContract.MaxTextureSize);
        File.Exists(Path.Combine(RepoRoot, pilot.Concept.Image)).ShouldBeTrue("the concept image is committed beside the list");
    }

    [Theory]
    [InlineData("max_generations_per_asset: 3", "max_generations_per_asset: 4", "max_generations_per_asset must be 1 to 3")]
    [InlineData("texture: 256", "texture: 300", "texture must be one of")]
    [InlineData("triangle_limit: 2000", "triangle_limit: 1000", "triangle_limit (the contract's) must be at least")]
    [InlineData("key: model.monster.exhaust_cloud", "key: item.knife", "key must be a model asset key")]
    [InlineData("    bind_bone: body\n", "", "a living model names rig, anims and bind_bone together")]
    [InlineData("credits_per_generation: 15", "credits_per_generation: 0", "credits_per_generation must be above 0")]
    [InlineData("height: 1.5", "height: 12", "height must be 0.1 to 8")]
    public void A_list_with_a_mistake_is_refused_with_the_entry_and_the_reason(string from, string to, string message)
    {
        var yaml = File.ReadAllText(Path.Combine(RepoRoot, "tools", "meshgen", "assets.yaml")).ReplaceLineEndings("\n");
        yaml.ShouldContain(from);
        var error = Should.Throw<MeshGenException>(() => AssetList.Parse(yaml.Replace(from, to)));
        error.Message.ShouldContain(message);
    }

    // ---------------- the limits ----------------

    [Fact]
    public void The_cap_refuses_a_generation_that_could_pass_it_before_anything_is_asked()
    {
        var ledger = Ledger.Load(LedgerPath);
        ledger.Add(new Generation("model.monster.other", "t1", "2026-12-25", "m", "t", 15, 390, "SUCCEEDED", "in theme office"));
        Should.Throw<MeshGenException>(() => ledger.Allow(Key, 3, 15, 400)).Message.ShouldContain("would pass the cap of 400");
        Should.NotThrow(() => ledger.Allow(Key, 3, 10, 400)); // exactly at the cap is allowed

        Run(Unreachable(), "generate", "--key", Key, "--credit-cap", "400").ShouldBe(2);
        Log.ShouldContain("Nothing was asked of the service");
    }

    [Fact]
    public void A_task_still_running_counts_its_estimate_against_the_cap()
    {
        var ledger = Ledger.Load(LedgerPath);
        ledger.Add(new Generation(Key, "t1", "2026-12-25", "m", "t", 15, null, "IN_PROGRESS", "submitted"));
        ledger.Spent.ShouldBe(15);
        ledger.Update("t1", g => g with { Credits = 0, Status = "FAILED" });
        Ledger.Load(LedgerPath).Spent.ShouldBe(0, "a failed task is refunded, and the ledger is read back from its file");
    }

    [Fact]
    public void A_fourth_generation_of_an_asset_is_refused_whatever_the_cap()
    {
        var ledger = Ledger.Load(LedgerPath);
        for (var i = 0; i < 3; i++) ledger.Add(new Generation(Key, "t" + i, "2026-12-25", "m", "t", 15, i == 1 ? 0 : 15, i == 1 ? "FAILED" : "SUCCEEDED", "x"));

        Run(Unreachable(), "generate", "--key", Key, "--credit-cap", "1000").ShouldBe(2);

        Log.ShouldContain("has had 3 generation(s), the limit is 3");
        Ledger.Load(LedgerPath).Generations.Count.ShouldBe(3);
    }

    [Fact]
    public void Generate_needs_a_cap_and_a_drawn_concept()
    {
        Run(Unreachable(), "generate", "--key", Key).ShouldBe(2);
        Log.ShouldContain("--credit-cap");
        File.Delete(Concept);
        Run(Unreachable(), "generate", "--key", Key, "--credit-cap", "400").ShouldBe(2);
        Log.ShouldContain("is not drawn yet");
    }

    [Fact]
    public void An_account_without_the_credits_for_one_generation_is_not_asked_to_make_one()
    {
        var http = Service(TaskJson("SUCCEEDED", 100, 15), balance: 10);

        Run(Http(http), "generate", "--key", Key, "--credit-cap", "400").ShouldBe(2);

        Log.ShouldContain("the account has 10 credit(s)");
        http.Sent.ShouldHaveSingleItem().Url.ShouldEndWith("/openapi/v1/balance");
        Ledger.Load(LedgerPath).Generations.ShouldBeEmpty();
    }

    // ---------------- a whole run, with recorded answers ----------------

    [Fact]
    public void A_generation_is_followed_checked_and_written_into_the_theme_with_its_record_and_the_key_is_nowhere()
    {
        var http = Service(TaskJson("SUCCEEDED", 100, 15));

        Run(Http(http), "generate", "--key", Key, "--credit-cap", "400").ShouldBe(0, Log);

        // The model, its manifest entry under the existing key, and the record.
        var model = File.ReadAllBytes(Path.Combine(Office, "models", "monster", "exhaust_cloud.glb"));
        var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(Office, "asset-manifest.json")))!.AsObject();
        manifest[Key]!.ToJsonString().ShouldBe("{\"file\":\"models/monster/exhaust_cloud.glb\",\"rig\":\"blob\",\"anims\":\"anim.blob\",\"outline\":false}");
        manifest.Select(p => p.Key).Where(k => k != "audio").ShouldBeInOrder(SortDirection.Ascending, StringComparer.Ordinal);
        var record = ThemeWriter.Load(Office).ShouldHaveSingleItem();
        record.TaskId.ShouldBe(TaskId);
        record.Credits.ShouldBe(15);
        record.Sha256.ShouldBe(ThemeWriter.Hash(model));
        record.Licence.ShouldContain("commercial use");
        record.Prompt.ShouldStartWith("A grumpy cute smog cloud");
        record.SentPrompt.ShouldBe(MeshyRequest.SentPrompt);
        record.HandWork.ShouldBe(ThemeWriter.HandWorkPending);
        var generation = Ledger.Load(LedgerPath).Generations.ShouldHaveSingleItem();
        (generation.Credits, generation.Status, generation.Outcome).ShouldBe((15, "SUCCEEDED", "in theme office"));

        // What went over the wire: the image as a data URI, the documented fields; the key in one header to the API host only, never to a download.
        var create = http.Sent.Single(s => s.Url.EndsWith("/openapi/v2/image-to-3d", StringComparison.Ordinal));
        var body = JsonNode.Parse(create.Body)!.AsObject();
        body["image_url"]!.GetValue<string>().ShouldStartWith("data:image/png;base64,");
        (body["ai_model"]!.GetValue<string>(), body["texture_model"]!.GetValue<string>(), body["target_polycount"]!.GetValue<int>()).ShouldBe(("meshy-t2.5", "meshy-n1", 1600));
        body.ContainsKey("texture_prompt").ShouldBeFalse("meshy-n1 refuses a texture prompt");
        foreach (var (url, headers, _) in http.Sent)
            if (url.StartsWith("https://api.meshy.ai/", StringComparison.Ordinal)) headers.ShouldContain("Bearer " + Secret);
            else
            {
                url.ShouldStartWith("https://" + MeshyApi.AssetHost + "/");
                headers.ShouldNotContain(Secret);
            }

        Log.ShouldNotContain(Secret);
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            Encoding.Latin1.GetString(File.ReadAllBytes(file)).Contains(Secret, StringComparison.OrdinalIgnoreCase).ShouldBeFalse(file);

        // The theme's own check passes over it, and the list's check agrees.
        Run(Unreachable(), "check").ShouldBe(0, Log);
    }

    [Fact]
    public void A_failed_task_is_recorded_as_a_refunded_try_and_nothing_is_written()
    {
        var before = File.ReadAllText(Path.Combine(Office, "asset-manifest.json"));
        var http = Service(TaskJson("FAILED", 0, null, output: false, error: "the image could not be read"));

        Run(Http(http), "generate", "--key", Key, "--credit-cap", "400").ShouldBe(1);

        var generation = Ledger.Load(LedgerPath).Generations.ShouldHaveSingleItem();
        (generation.Credits, generation.Status).ShouldBe((0, "FAILED"));
        generation.Outcome.ShouldContain("the image could not be read");
        Ledger.Load(LedgerPath).Tries(Key).ShouldBe(1, "a failed generation was still a try");
        File.ReadAllText(Path.Combine(Office, "asset-manifest.json")).ShouldBe(before);
        Directory.Exists(Path.Combine(Office, "models")).ShouldBeFalse();
    }

    [Fact]
    public void A_model_over_its_budget_is_rejected_and_the_theme_is_unchanged_and_process_needs_no_credits()
    {
        var before = File.ReadAllText(Path.Combine(Office, "asset-manifest.json"));
        var http = Service(TaskJson("SUCCEEDED", 100, 15), GeneratedModel(1.0f, 36)); // 36 x 72 x 2 = 5,184 triangles

        Run(Http(http), "generate", "--key", Key, "--credit-cap", "400").ShouldBe(1);

        Log.ShouldContain("over the limit of 2000");
        Ledger.Load(LedgerPath).Generations.Single().Outcome.ShouldStartWith("rejected:");
        File.ReadAllText(Path.Combine(Office, "asset-manifest.json")).ShouldBe(before);

        // Processing the same task again reads the kept download: nothing is asked of the service and no try is added.
        Run(Unreachable(), "process", "--key", Key, "--task", TaskId).ShouldBe(1);
        Ledger.Load(LedgerPath).Tries(Key).ShouldBe(1);
    }

    [Fact]
    public void Without_its_key_the_service_is_not_called_and_an_error_never_shows_the_key()
    {
        var http = Service(TaskJson("SUCCEEDED", 100, 15));
        Run(Http(http, key: null), "balance").ShouldBe(2);
        Log.ShouldContain("MESHY_API_KEY is not set");
        http.Sent.ShouldBeEmpty();

        var echo = new FakeHttp(request => new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent("{\"message\":\"bad key " + request.Headers.Authorization + "\"}"),
        });
        Run(Http(echo), "balance").ShouldBe(2);
        Log.ShouldContain("401");
        Log.ShouldNotContain(Secret);
    }

    [Fact]
    public void Downloads_only_come_from_the_service_asset_host()
    {
        var api = new MeshyApi(_ => Secret, () => new FakeHttp(_ => throw new InvalidOperationException("nothing may be sent")));
        foreach (var url in new[] { "http://assets.meshy.ai/x.glb", "https://example.com/x.glb", "https://assets.meshy.ai.example.com/x.glb", "file:///etc/passwd" })
            Should.Throw<MeshGenException>(() => api.Download(url)).Message.ShouldContain("refusing");
    }

    // ---------------- the model ----------------

    [Fact]
    public void The_built_model_meets_the_contract_for_a_monster_on_the_blob_rig()
    {
        var spec = Spec();
        var glb = Build(spec, GeneratedModel(0.9f, 20));
        var file = GltfFile.FromGlb(glb);
        var facts = ModelFacts.Of(file);

        facts.Body0.ShouldNotBeNull();
        facts.Body0!.Triangles.ShouldBe(20 * 40 * 2);
        facts.Body0.Height.ShouldBe(1.5f, 0.001f);
        facts.Body0.Min.Y.ShouldBe(0, 0.001f, "the origin is on the ground");
        ((facts.Body0.Min.X + facts.Body0.Max.X) / 2).ShouldBe(0, 0.001f);
        facts.Body0.HasOutlineDirections.ShouldBeTrue();
        facts.SkeletonHolder.ShouldBe(ModelFacts.ArmatureName);
        facts.Bones.ShouldBe(new[] { "root", "body" });
        facts.BoneAt["body"].ShouldBe(ModelFacts.Of(Blob()).BoneAt["body"], "the bones rest where the library's clips expect them");
        facts.Textures.ShouldHaveSingleItem().Width.ShouldBe(spec.Texture);
        facts.MaterialGroups.Values.ShouldHaveSingleItem().ShouldEndWith("|unlit");
        file.Json["extensionsUsed"]!.AsArray().Select(e => e!.GetValue<string>()).ShouldContain("KHR_materials_unlit");
        // Every vertex is bound wholly to the bind bone (joint 1).
        var primitive = file.Json["meshes"]![0]!["primitives"]![0]!;
        var joints = file.ReadFloats(primitive["attributes"]!["JOINTS_0"]!.GetValue<int>());
        var weights = file.ReadFloats(primitive["attributes"]!["WEIGHTS_0"]!.GetValue<int>());
        for (var v = 0; v < joints.Length; v += 4) (joints[v], weights[v], weights[v + 1]).ShouldBe((1f, 1f, 0f));

        var report = ModelCheck.Run(glb, spec, Blob());
        report.Problems.ShouldBeEmpty();
        Build(spec, GeneratedModel(0.9f, 20)).ShouldBe(glb, "the same input gives the same bytes");
    }

    [Fact]
    public void A_model_generated_facing_plus_z_is_turned_to_face_minus_z()
    {
        // One marked vertex at the front (+Z) of the generated sphere must end at -Z.
        var spec = Spec();
        var source = ModelBuilder.Read(GltfFile.FromGlb(GeneratedModel(1f, 8)), () => null);
        var front = Array.FindIndex(source.Positions, p => p.Z > 0.49f);
        front.ShouldBeGreaterThanOrEqualTo(0);
        var built = GltfFile.FromGlb(ModelBuilder.Build(source, spec, null));
        var positions = built.ReadFloats(built.Json["meshes"]![0]!["primitives"]![0]!["attributes"]!["POSITION"]!.GetValue<int>());
        positions[front * 3 + 2].ShouldBeLessThan(-0.7f);
    }

    [Fact]
    public void The_checks_name_each_budget_a_model_breaks()
    {
        var glb = Build(Spec(), GeneratedModel(1f, 20));
        ModelCheck.Run(Build(Spec(), GeneratedModel(1f, 30)), Spec(s => { s.TriangleLimit = 1600; s.Triangles = 1500; }), Blob()).Problems.ShouldContain(p => p.Contains("3600 triangles, over the limit of 1600"));
        ModelCheck.Run(glb, Spec(s => s.MaxFileKb = 10), Blob()).Problems.ShouldContain(p => p.Contains("over the card's 10 KB"));
        ModelCheck.Run(glb, Spec(s => s.Texture = 128), Blob()).Problems.ShouldContain(p => p.Contains("over the card's 128"));
        ModelCheck.Run(glb, Spec(s => s.Height = 2), Blob()).Problems.ShouldContain(p => p.Contains("the card says 2.00"));
        ModelCheck.Run(glb, Spec(), null).Problems.ShouldContain(p => p.Contains("anim.blob was not found"));
        var note = ModelCheck.Run(Build(Spec(), GeneratedModel(1f, 21)), Spec(), Blob()); // 1,764: over the card's 1,600, inside 2,000
        note.Problems.ShouldBeEmpty();
        note.Notes.ShouldContain(n => n.Contains("over the card's target of 1600"));
    }

    [Fact]
    public void The_texture_is_resampled_from_the_painted_texels_only()
    {
        // A 64-texel image whose left half is painted red and covered by the UVs; the right half is background (black) and not covered.
        var source = new Picture(64, 64);
        for (var i = 0; i < 64 * 64; i++)
        {
            var x = i % 64;
            source.Rgba[i * 4] = x < 32 ? (byte)250 : (byte)0;
            source.Rgba[i * 4 + 3] = 255;
        }
        var uvs = new[] { new Vector2(0, 0), new Vector2(0.5f, 0), new Vector2(0, 1), new Vector2(0.5f, 1) };
        var small = ModelBuilder.Resample(source, uvs, new[] { 0, 1, 2, 1, 3, 2 }, 16);
        small.Width.ShouldBe(16);
        for (var y = 0; y < 16; y++)
        {
            small.Rgba[(y * 16 + 7) * 4].ShouldBe((byte)250, "the island's edge texel keeps its colour");
            small.Rgba[(y * 16 + 9) * 4].ShouldBe((byte)250, "colour is pushed past the island's edge so a seam does not darken");
        }
        Png.Read(Png.Write(small)).Rgba.ShouldBe(small.Rgba, "the PNG writer and reader agree");
    }

    // ---------------- the theme ----------------

    [Fact]
    public void Themegen_keeps_the_model_entries_meshgen_writes()
    {
        var spec = Spec();
        var glb = Build(spec, GeneratedModel(1f, 10));
        ThemeWriter.Write(Office, spec, glb, new ModelRecord(Key, spec.File, "s", "t", "m", "tm", "2026-12-25", "src", "c", "h", "p", "n", "sp", "l", 15, 400, 256, ThemeWriter.HandWorkPending, ThemeWriter.Hash(glb)));
        var written = File.ReadAllBytes(Path.Combine(Office, "asset-manifest.json"));

        var files = UiPack.Generate(themesDir: Themes);

        Encoding.UTF8.GetString(files["office/asset-manifest.json"]).ShouldContain("\"" + Key + "\"");
        // The tools write the same manifest, so themegen --check stays exact after a model is added (the icons and UI pieces are the repository's in both).
        Encoding.UTF8.GetString(files["office/asset-manifest.json"]).ShouldBe(Encoding.UTF8.GetString(written));
    }

    [Fact]
    public void The_concept_is_drawn_from_the_sheet_symbol_without_what_the_card_leaves_out()
    {
        // A sheet shaped as the design pages are (a hidden SVG of shared gradients and symbols, then the cards); the sheets themselves are not in the repository.
        const string shadow = "<ellipse cx=\"0\" cy=\"1.5\" rx=\"24\" ry=\"5\" opacity=\"0.22\"/>";
        var sheet = "<html><body><svg width=\"0\" height=\"0\" style=\"position:absolute\" aria-hidden=\"true\"><defs><linearGradient id=\"g1\"/></defs>"
            + "<g id=\"other\">" + shadow + "</g><g id=\"cloudA-f\">" + shadow + "<circle r=\"9\" fill=\"url(#g1)\"/></g></svg><svg viewBox=\"0 0 9 9\"><use href=\"#cloudA-f\"/></svg></body></html>";
        var spec = new ConceptSpec { Sheet = "sheet.html", Symbol = "cloudA-f", ViewBox = new List<double> { -50, -98, 104, 104 }, Omit = new List<string> { shadow }, Pixels = 512 };

        var svg = Game.MeshGen.Concept.Svg(sheet, spec);

        svg.ShouldStartWith("<svg xmlns=\"http://www.w3.org/2000/svg\"");
        svg.ShouldContain("width=\"512\" height=\"512\" viewBox=\"-50 -98 104 104\"");
        svg.ShouldContain("<linearGradient id=\"g1\"/>", customMessage: "the shared definitions come along");
        svg.ShouldEndWith("<use href=\"#cloudA-f\"/></svg>\n");
        var symbol = svg[svg.IndexOf("id=\"cloudA-f\"", StringComparison.Ordinal)..];
        symbol.ShouldNotContain(shadow, Case.Sensitive, "the ground shadow is left out of the drawn symbol");
        svg.ShouldContain("<g id=\"other\">" + shadow, customMessage: "only in the symbol drawn");
        svg.ShouldNotContain("<svg viewBox=\"0 0 9 9\">", customMessage: "the cards are not part of the picture");
        Should.Throw<MeshGenException>(() => Game.MeshGen.Concept.Svg(sheet, new ConceptSpec { Sheet = "s", Symbol = "nope", ViewBox = spec.ViewBox })).Message.ShouldContain("no symbol");
        Should.Throw<MeshGenException>(() => Game.MeshGen.Concept.Svg(sheet, new ConceptSpec { Sheet = "s", Symbol = "cloudA-f", ViewBox = spec.ViewBox, Omit = new List<string> { "<rect/>" } }))
            .Message.ShouldContain("is not in symbol");
    }

    [Fact]
    public void Every_generated_model_in_the_game_theme_has_its_record_and_passes_its_checks()
    {
        // The repository itself: themes/office's generated models against tools/meshgen/assets.yaml, models/licences.json and the ledger (no network).
        var log = new List<string>();
        Cli.Run(new[] { "check" }, log.Add, Unreachable()).ShouldBe(0, string.Join("\n", log));
        var records = ThemeWriter.Load(Path.Combine(RepoRoot, "themes", "office"));
        foreach (var record in records)
        {
            record.Licence.ShouldContain("commercial use", customMessage: record.Key);
            record.Credits.ShouldBeGreaterThanOrEqualTo(0);
        }
    }

    [Fact]
    public void Nothing_in_the_tool_talks_to_the_network_but_the_service_client()
    {
        var folder = Path.Combine(RepoRoot, "tools", "meshgen");
        foreach (var file in Directory.GetFiles(folder, "*.cs").Where(f => !f.EndsWith("MeshyApi.cs", StringComparison.Ordinal)))
            System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(file), @"\b(HttpClient|WebClient|HttpWebRequest|TcpClient|Socket)\b").ShouldBeFalse(file);
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
            File.ReadAllText(file).ShouldNotContain("msy_", Case.Insensitive, file + ": nothing that looks like a Meshy key is committed");
    }
}
