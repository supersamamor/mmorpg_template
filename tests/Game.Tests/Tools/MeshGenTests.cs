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
        File.Exists(Path.Combine(RepoRoot, pilot.Concept!.Image)).ShouldBeTrue("the concept image is committed beside the list");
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
    public void The_concept_draws_only_its_symbol_when_the_sheet_keeps_its_symbols_outside_defs()
    {
        // D-1093's sheets put their symbols at the top level of the hidden SVG (it is 0 x 0 on the page): drawn as they are, every symbol would pile up behind the
        // one asked for. Everything of the hidden SVG goes into one <defs>, so only the <use> is drawn; a sheet that already had a <defs> is drawn the same.
        var sheet = "<svg width=\"0\" height=\"0\"><g id=\"p-bell\"><circle r=\"5\"/></g><defs><linearGradient id=\"q1\"/></defs><g id=\"p-bag\"><rect width=\"4\" height=\"4\" fill=\"url(#q1)\"/></g></svg>";
        var svg = Game.MeshGen.Concept.Svg(sheet, new ConceptSpec { Sheet = "s", Symbol = "p-bag", ViewBox = new List<double> { -50, -94, 100, 100 } });

        var defsOpen = svg.IndexOf("<defs>", StringComparison.Ordinal);
        var defsClose = svg.IndexOf("</defs>", StringComparison.Ordinal);
        svg.Split("<defs>").Length.ShouldBe(2, "one <defs>, none nested");
        svg.IndexOf("<g id=\"p-bell\">", StringComparison.Ordinal).ShouldBeInRange(defsOpen, defsClose, "a symbol not asked for is only defined, not drawn");
        svg.IndexOf("<g id=\"p-bag\">", StringComparison.Ordinal).ShouldBeInRange(defsOpen, defsClose);
        svg.IndexOf("<linearGradient id=\"q1\"/>", StringComparison.Ordinal).ShouldBeLessThan(svg.IndexOf("<g id=\"p-bell\">", StringComparison.Ordinal));
        svg.ShouldEndWith("</defs><use href=\"#p-bag\"/></svg>\n");
    }

    // ---------------- the full run (T-1036): text to 3D, passing faults, batches, far meshes, worn pieces ----------------

    /// <summary>The list with the pilot made into a card without a drawing: no concept block, a prompt short enough for text to 3D.</summary>
    private void PilotFromWords()
    {
        var yaml = File.ReadAllText(ListPath).ReplaceLineEndings("\n");
        var start = yaml.IndexOf("    concept:\n", StringComparison.Ordinal);
        var end = yaml.IndexOf("    prompt: >-\n", start, StringComparison.Ordinal);
        yaml = yaml.Remove(start, end - start);
        var p = yaml.IndexOf("    prompt: >-\n", StringComparison.Ordinal);
        var n = yaml.IndexOf("    negative_prompt:", p, StringComparison.Ordinal);
        yaml = yaml.Remove(p, n - p).Insert(p, "    prompt: A grumpy cute smog cloud monster rising from a short bent car exhaust pipe.\n");
        File.WriteAllText(ListPath, yaml);
    }

    [Fact]
    public void A_card_without_a_drawing_is_made_by_text_to_3D_and_its_record_says_what_was_sent()
    {
        PilotFromWords();
        var reads = 0;
        var http = new FakeHttp(request =>
        {
            var url = request.RequestUri!.ToString();
            if (url.EndsWith("/openapi/v1/balance", StringComparison.Ordinal)) return Json("{\"balance\":3000,\"monthly_credits\":3000,\"permanent_credits\":0}");
            if (url.EndsWith("/openapi/v2/text-to-3d", StringComparison.Ordinal)) return Json(TaskJson("PENDING", 0, null, output: false), HttpStatusCode.Accepted);
            if (url.Contains("/openapi/v2/tasks/" + TaskId, StringComparison.Ordinal)) return Json(reads++ == 0 ? TaskJson("IN_PROGRESS", 40, null, output: false) : TaskJson("SUCCEEDED", 100, 15));
            if (url.StartsWith(Assets + "model.glb", StringComparison.Ordinal)) return Bytes(GeneratedModel(1.0f, 16));
            if (url.StartsWith(Assets, StringComparison.Ordinal)) return Bytes(Png.Write(Checker(16, 255)));
            return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") };
        });

        Run(Http(http), "generate", "--key", Key, "--credit-cap", "400").ShouldBe(0, Log);

        var body = JsonNode.Parse(http.Sent.Single(s => s.Url.EndsWith("/text-to-3d", StringComparison.Ordinal)).Body)!.AsObject();
        body["prompt"]!.GetValue<string>().ShouldStartWith("A grumpy cute smog cloud");
        body.ContainsKey("image_url").ShouldBeFalse();
        body.ContainsKey("negative_prompt").ShouldBeFalse("text to 3D takes no negative prompt");
        var record = ThemeWriter.Load(Office).ShouldHaveSingleItem();
        (record.Concept, record.ConceptSha256, record.SentPrompt).ShouldBe((ThemeWriter.NoConcept, "", ThemeWriter.SentTextPrompt));
        Run(Unreachable(), "concept", "--key", Key).ShouldBe(2);
        Log.ShouldContain("no drawing on its card");
    }

    [Fact]
    public void A_card_without_a_drawing_needs_a_prompt_text_to_3D_takes()
    {
        var yaml = File.ReadAllText(ListPath).ReplaceLineEndings("\n");
        var start = yaml.IndexOf("    concept:\n", StringComparison.Ordinal);
        yaml = yaml.Remove(start, yaml.IndexOf("    prompt: >-\n", start, StringComparison.Ordinal) - start);
        var error = Should.Throw<MeshGenException>(() => AssetList.Parse(yaml.Replace("A grumpy cute smog cloud", new string('x', 600) + " A grumpy cute smog cloud")));
        error.Message.ShouldContain("takes at most 800 characters");
    }

    [Fact]
    public void A_dropped_connection_is_tried_again_on_a_read_but_a_create_only_when_nothing_was_made()
    {
        var waits = new List<TimeSpan>();
        var calls = 0;
        var flaky = new FakeHttp(request =>
        {
            if (calls++ < 2) throw new HttpRequestException(HttpRequestError.NameResolutionError, "Resource temporarily unavailable (api.meshy.ai:443)");
            return Json(TaskJson("IN_PROGRESS", 50, null, output: false));
        });
        new MeshyApi(_ => Secret, () => flaky, waits.Add).Get(TaskId).Progress.ShouldBe(50);
        (calls, waits.Count).ShouldBe((3, 2));

        // A create the service may have taken (a 500, a connection lost after sending) is never sent twice: it could be charged twice.
        var posts = 0;
        var busy = new FakeHttp(request => { posts++; return new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("{\"message\":\"oops\"}") }; });
        var request = new MeshyRequest("AAAA", "meshy-t2.5", "meshy-n1", 1000);
        Should.Throw<MeshGenException>(() => new MeshyApi(_ => Secret, () => busy, _ => { }).Create(request)).Message.ShouldContain("500");
        posts.ShouldBe(1);
        var lost = new FakeHttp(request => { posts++; throw new HttpRequestException(HttpRequestError.ResponseEnded, "the response ended"); });
        posts = 0;
        Should.Throw<MeshGenException>(() => new MeshyApi(_ => Secret, () => lost, _ => { }).Create(request));
        posts.ShouldBe(1);

        // Too many tasks at once (429): nothing was made, so the create waits and is tried again.
        posts = 0;
        var full = new FakeHttp(request => posts++ == 0
            ? new HttpResponseMessage((HttpStatusCode)429) { Content = new StringContent("{\"message\":\"NoMorePendingTasks\"}") }
            : Json(TaskJson("PENDING", 0, null, output: false), HttpStatusCode.Accepted));
        waits.Clear();
        new MeshyApi(_ => Secret, () => full, waits.Add).Create(request).Id.ShouldBe(TaskId);
        waits.ShouldHaveSingleItem().ShouldBe(TimeSpan.FromSeconds(30));

        // A fault that lasts is reported, with the key blanked out, after the last try.
        var down = new FakeHttp(request => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused " + request.Headers.Authorization));
        var message = Should.Throw<MeshGenException>(() => new MeshyApi(_ => Secret, () => down, _ => { }).Balance()).Message;
        message.ShouldContain($"after {MeshyApi.MaxAttempts} tries");
        message.ShouldNotContain(Secret);
    }

    /// <summary>A service that makes a new task for each create (ids t0, t1 ...), each done on its second read.</summary>
    private static FakeHttp Factory(int balance = 3000)
    {
        var made = 0;
        var reads = new Dictionary<string, int>();
        string Task(string id, string status, int? credits) => TaskJson(status, status == "SUCCEEDED" ? 100 : 10, credits, output: status == "SUCCEEDED").Replace(TaskId, id);
        return new FakeHttp(request =>
        {
            var url = request.RequestUri!.ToString();
            if (url.EndsWith("/openapi/v1/balance", StringComparison.Ordinal)) return Json($"{{\"balance\":{balance},\"monthly_credits\":{balance},\"permanent_credits\":0}}");
            if (url.EndsWith("/openapi/v2/image-to-3d", StringComparison.Ordinal)) return Json(Task("t" + made++, "PENDING", null), HttpStatusCode.Accepted);
            var at = url.IndexOf("/openapi/v2/tasks/", StringComparison.Ordinal);
            if (at >= 0)
            {
                var id = url[(at + "/openapi/v2/tasks/".Length)..];
                reads[id] = reads.GetValueOrDefault(id) + 1;
                return Json(reads[id] < 2 ? Task(id, "IN_PROGRESS", null) : Task(id, "SUCCEEDED", 15));
            }
            if (url.Contains("model.glb", StringComparison.Ordinal)) return Bytes(GeneratedModel(1.0f, 16));
            return Bytes(Png.Write(Checker(16, 255)));
        });
    }

    /// <summary>The list with a second monster, the pilot's twin under another key.</summary>
    private void TwoMonsters()
    {
        var yaml = File.ReadAllText(ListPath).ReplaceLineEndings("\n");
        var start = yaml.IndexOf("  - key: model.monster.exhaust_cloud\n", StringComparison.Ordinal);
        var end = yaml.IndexOf("\n  - key: ", start + 10, StringComparison.Ordinal);
        var entry = end < 0 ? yaml[start..] : yaml[start..(end + 1)];
        File.WriteAllText(ListPath, yaml.TrimEnd('\n') + "\n" + entry.Replace("model.monster.exhaust_cloud", "model.monster.twin_cloud").TrimEnd('\n') + "\n");
    }

    [Fact]
    public void A_batch_runs_its_keys_together_in_one_ledger_and_stops_new_ones_at_the_cap()
    {
        TwoMonsters();
        var http = Factory();
        Run(Http(http), "generate", "--keys", "model.monster.exhaust_cloud,model.monster.twin_cloud", "--credit-cap", "400", "--parallel", "2").ShouldBe(0, Log);
        var ledger = Ledger.Load(LedgerPath);
        ledger.Generations.Select(g => (g.Key, g.TaskId, g.Outcome)).ShouldBe(new[] { ("model.monster.exhaust_cloud", "t0", "in theme office"), ("model.monster.twin_cloud", "t1", "in theme office") });
        // Both were asked for before either was read: they ran at the same time.
        var urls = http.Sent.Select(s => s.Url).ToList();
        urls.FindLastIndex(u => u.EndsWith("/image-to-3d", StringComparison.Ordinal)).ShouldBeLessThan(urls.FindIndex(u => u.Contains("/tasks/", StringComparison.Ordinal)));
        ThemeWriter.Load(Office).Count.ShouldBe(2);

        // A cap that pays for one more: the first is made, the second is not asked for, and the run says so.
        File.Delete(LedgerPath);
        _log.Clear();
        Run(Http(Factory()), "generate", "--keys", "model.monster.exhaust_cloud,model.monster.twin_cloud", "--credit-cap", "20").ShouldBe(1);
        Log.ShouldContain("would pass the cap of 20");
        Log.ShouldContain("model.monster.twin_cloud: not generated");
        Ledger.Load(LedgerPath).Generations.ShouldHaveSingleItem().Key.ShouldBe("model.monster.exhaust_cloud");

        // A key past its tries is skipped, the others go on.
        var three = Ledger.Load(LedgerPath);
        three.Add(new Generation("model.monster.exhaust_cloud", "x1", "2026-12-25", "m", "t", 15, 0, "FAILED", "x"));
        three.Add(new Generation("model.monster.exhaust_cloud", "x2", "2026-12-25", "m", "t", 15, 0, "FAILED", "x"));
        _log.Clear();
        Run(Http(Factory()), "generate", "--keys", "model.monster.exhaust_cloud,model.monster.twin_cloud", "--credit-cap", "400").ShouldBe(0, Log);
        Log.ShouldContain("model.monster.exhaust_cloud: skipped: 3 tries already");
        Ledger.Load(LedgerPath).Tries("model.monster.twin_cloud").ShouldBe(1);

        Run(Unreachable(), "generate", "--keys", "a", "--key", "b", "--credit-cap", "9").ShouldBe(2);
        Run(Unreachable(), "generate", "--keys", Key, "--credit-cap", "9", "--parallel", "31").ShouldBe(2);
        Log.ShouldContain("--parallel is at most 30");
    }

    [Fact]
    public void A_request_the_service_turns_down_is_reported_and_the_rest_of_the_batch_goes_on()
    {
        TwoMonsters();
        var inner = Factory();
        var creates = 0;
        var http = new FakeHttp(request =>
        {
            if (request.RequestUri!.ToString().EndsWith("/openapi/v2/image-to-3d", StringComparison.Ordinal) && creates++ == 0)
                return new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("{\"code\":\"moderation_blocked\"}") };
            return (HttpResponseMessage)typeof(FakeHttp).GetMethod("Send", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(inner, new object[] { request, CancellationToken.None })!;
        });

        Run(Http(http), "generate", "--keys", "model.monster.exhaust_cloud,model.monster.twin_cloud", "--credit-cap", "400", "--parallel", "1").ShouldBe(1);

        Log.ShouldContain("model.monster.exhaust_cloud: not generated: meshy: image to 3D: the API answered 403");
        Log.ShouldNotContain("no new generation is started");
        var generation = Ledger.Load(LedgerPath).Generations.ShouldHaveSingleItem("the refused request made no task and is not a try");
        (generation.Key, generation.Outcome).ShouldBe(("model.monster.twin_cloud", "in theme office"));
    }

    [Fact]
    public void A_far_mesh_is_made_inside_its_budget_on_the_same_material_and_bones()
    {
        var spec = Spec(s => { s.Triangles = 3000; s.TriangleLimit = 5000; s.Lod1 = 1200; });
        var glb = Build(spec, GeneratedModel(1f, 36)); // 5,184 triangles: over the near limit on purpose, to see the far mesh alone
        var facts = ModelFacts.Of(GltfFile.FromGlb(glb));
        facts.Body1.ShouldNotBeNull();
        facts.Body1!.Triangles.ShouldBeLessThanOrEqualTo(1200);
        facts.Body1.Triangles.ShouldBeGreaterThan(300, "the finest grid inside the budget, not a lump");
        facts.Body1.Skinned.ShouldBeTrue();
        facts.Body1.Materials.ShouldBe(facts.Body0!.Materials);
        facts.Body1.Height.ShouldBe(facts.Body0.Height, 0.2f);
        facts.Textures.Count.ShouldBe(1, "both meshes draw the one image");

        var good = Build(spec, GeneratedModel(1f, 30));
        ModelCheck.Run(good, spec, Blob()).Problems.ShouldBeEmpty();
        ModelCheck.Run(good, Spec(s => { s.Triangles = 3000; s.TriangleLimit = 5000; }), Blob()).Problems.ShouldContain(p => p.Contains("2 meshes"));
        Build(spec, GeneratedModel(1f, 30)).ShouldBe(good, "the far mesh is made the same way every time");

        Should.Throw<MeshGenException>(() => AssetList.Parse(File.ReadAllText(ListPath).Replace("triangle_limit: 2000", "triangle_limit: 5000").Replace("height: 1.5", "height: 1.5\n    lod1: 2500")))
            .Message.ShouldContain("lod1 (a far mesh)");
        Should.Throw<MeshGenException>(() => AssetList.Parse(File.ReadAllText(ListPath).Replace("triangle_limit: 2000", "triangle_limit: 5000")))
            .Message.ShouldContain("without a far mesh");
    }

    // ---------------- T-1104: large props ----------------

    private const string TrainCar = "model.prop.parked_train_car";

    private static AssetSpec Car(Action<AssetSpec>? change = null)
    {
        var spec = AssetList.Load(Path.Combine(RepoRoot, "tools", "meshgen", "assets.yaml")).Asset(TrainCar);
        change?.Invoke(spec);
        return spec;
    }

    [Fact]
    public void The_list_refuses_a_large_prop_outside_its_class()
    {
        var yaml = File.ReadAllText(Path.Combine(RepoRoot, "tools", "meshgen", "assets.yaml")).ReplaceLineEndings("\n");
        const string entry = "    triangle_limit: 3000\n    texture: 512\n    height: 1.69\n    size_class: large\n    lod1: 1000\n";
        yaml.ShouldContain(entry);
        string Refused(string to) => Should.Throw<MeshGenException>(() => AssetList.Parse(yaml.Replace(entry, to))).Message;
        Refused(entry.Replace("    lod1: 1000\n", "")).ShouldContain("a large prop needs lod1");
        Refused(entry.Replace("lod1: 1000", "lod1: 1600")).ShouldContain("a large prop needs lod1");
        Refused(entry.Replace("texture: 512", "texture: 1024")).ShouldContain("a large prop's texture is at most 512");
        Refused(entry.Replace("height: 1.69", "height: 4.5")).ShouldContain("at most 4 cells high");
        Refused(entry.Replace("triangle_limit: 3000", "triangle_limit: 3500")).ShouldContain("inside the contract's 3000 for a large prop");
        Refused(entry.Replace("size_class: large", "size_class: huge")).ShouldContain("size_class must be one of large");
        Refused(entry.Replace("    size_class: large\n", "")).ShouldContain("inside the contract's 2000 for a prop");
        Should.Throw<MeshGenException>(() => AssetList.Parse(yaml.Replace("    bind_bone: body\n    max_file_kb", "    bind_bone: body\n    size_class: large\n    max_file_kb")))
            .Message.ShouldContain("size_class is for a prop");
    }

    [Fact]
    public void A_prop_is_checked_at_most_4_cells_across_unless_it_is_large()
    {
        var spec = Car(s => (s.Height, s.Triangles, s.Lod1) = (3.5, 1900, 1000));
        var good = Build(spec, GeneratedModel(3.5f, 20));
        ModelCheck.Run(good, spec, null).Problems.ShouldBeEmpty();
        ModelBuilder.Build(ModelBuilder.Read(GltfFile.FromGlb(GeneratedModel(3.5f, 20)), () => null), spec, null).ShouldBe(good);

        var normal = Car(s => (s.SizeClass, s.Height, s.Lod1, s.TriangleLimit) = (null, 4.5, null, 2000));
        ModelCheck.Run(Build(normal, GeneratedModel(4.5f, 20)), normal, null).Problems.ShouldContain(p => p.Contains("a prop is at most 4"));
        var tall = Car(s => s.Height = 4.5); // a list entry would refuse it; the model check holds the line on its own
        ModelCheck.Run(Build(tall, GeneratedModel(4.5f, 20)), tall, null).Problems.ShouldContain(p => p.Contains("a large prop is at most 16 long and 4 high"));
        ThemeWriter.Entry(spec)[ThemeContract.SizeClassField]!.GetValue<string>().ShouldBe(ThemeContract.LargeSizeClass);
        ThemeWriter.Entry(normal).ContainsKey(ThemeContract.SizeClassField).ShouldBeFalse();
    }

    [Fact]
    public void The_parked_train_car_is_a_large_prop_about_10_cells_long_with_a_far_mesh()
    {
        var office = Path.Combine(RepoRoot, "themes", "office");
        var spec = Car();
        spec.LargeProp.ShouldBeTrue();
        var entry = JsonNode.Parse(File.ReadAllText(Path.Combine(office, "asset-manifest.json")))![TrainCar]!;
        entry["file"]!.GetValue<string>().ShouldBe(spec.File);
        entry[ThemeContract.SizeClassField]!.GetValue<string>().ShouldBe(ThemeContract.LargeSizeClass);
        var facts = ModelFacts.Of(GltfFile.Load(Path.Combine(office, spec.File)));
        var body = facts.Body0!;
        var size = body.Max - body.Min;
        Math.Max(size.X, size.Z).ShouldBe(10f, 0.1f, "the owner's 10 units long");
        body.Height.ShouldBe(1.69f, 0.01f, "the generation's proportions kept (14.2 long at 2.4 high)");
        Math.Min(size.X, size.Z).ShouldBeLessThan(1.6f);
        body.Min.Y.ShouldBe(0f, 0.01f);
        body.Triangles.ShouldBeLessThanOrEqualTo(ThemeContract.LargePropTriangles);
        facts.Body1.ShouldNotBeNull();
        facts.Body1!.Triangles.ShouldBeLessThanOrEqualTo(spec.Lod1!.Value);
        facts.Body1.Triangles.ShouldBeLessThan(body.Triangles);
        facts.Textures.ShouldHaveSingleItem().Width.ShouldBe(ThemeContract.LargePropMaxTexture);
        ModelCheck.Run(File.ReadAllBytes(Path.Combine(office, spec.File)), spec, null).Problems.ShouldBeEmpty();
        var plan = File.ReadAllText(Path.Combine(office, "asset-plan.yaml")).ReplaceLineEndings("\n");
        var row = plan[plan.IndexOf($"  - key: {TrainCar}\n", StringComparison.Ordinal)..];
        row = row[..row.IndexOf("\n  - key:", 1, StringComparison.Ordinal)];
        row.ShouldContain("    status: in_game\n");   // T-1069 placed it in Sinag Central Station's office scene
        row.ShouldNotContain("planned_for");
    }

    private static AssetSpec Worn(Action<AssetSpec>? change = null) => Spec(s =>
    {
        (s.Rig, s.Anims, s.BindBone, s.Outline) = (null, null, null, null);
        (s.Key, s.Kind, s.Attach, s.Axis, s.Grip, s.Height, s.Triangles, s.TriangleLimit, s.Texture) = ("model.equip.iron_blade", "equip", "hand_r", "-z", 0.1, 0.9, 800, 1000, 256);
        change?.Invoke(s);
    });

    [Fact]
    public void A_worn_piece_is_placed_in_its_bones_space_and_written_with_its_attach_point()
    {
        // Held: the drawing's up along -Z, its grip (a tenth of the way up) at the bone.
        var held = Worn();
        var glb = ModelBuilder.Build(ModelBuilder.Read(GltfFile.FromGlb(GeneratedModel(1f, 10)), () => null), held, null);
        var facts = ModelFacts.Of(GltfFile.FromGlb(glb));
        var body = facts.Body0!;
        (body.Max.Z - body.Min.Z).ShouldBe(0.9f, 0.001f, "its length runs along -Z");
        body.Max.Z.ShouldBe(0.09f, 0.001f, "a tenth of its length is behind the hand");
        body.Min.Z.ShouldBe(-0.81f, 0.001f);
        ((body.Min.X + body.Max.X) / 2).ShouldBe(0, 0.001f);
        facts.SkeletonHolder.ShouldBeNull();
        body.Skinned.ShouldBeFalse();
        ModelCheck.Run(glb, held, null).Problems.ShouldBeEmpty();
        ThemeWriter.Entry(held).ToJsonString().ShouldBe("{\"file\":\"models/equip/iron_blade.glb\",\"attach\":\"hand_r\"}");

        // Written beside the theme with its record, but not named in the manifest: a worn piece is painted onto the character image first (THEMES §1.9).
        var before = File.ReadAllText(Path.Combine(Office, "asset-manifest.json"));
        ThemeWriter.Write(Office, held, glb, new ModelRecord(held.Key, held.File, "s", "t", "m", "tm", "2026-12-25", "src", "c", "h", "p", "n", "sp", "l", 15, 400, 256, ThemeWriter.HandWorkWorn, ThemeWriter.Hash(glb)));
        File.Exists(Path.Combine(Office, "models", "equip", "iron_blade.glb")).ShouldBeTrue();
        File.ReadAllText(Path.Combine(Office, "asset-manifest.json")).ShouldBe(before);
        ThemeWriter.Load(Office).ShouldHaveSingleItem().HandWork.ShouldBe(ThemeWriter.HandWorkWorn);

        // Worn: its middle where the card puts it.
        var cap = Worn(s => { (s.Key, s.Attach, s.Axis, s.Grip, s.Center, s.Height, s.HidesHair) = ("model.equip.leather_cap", "head", "+y", null, new List<double> { 0, 0.4, -0.05 }, 0.3, true); });
        var capFacts = ModelFacts.Of(GltfFile.FromGlb(ModelBuilder.Build(ModelBuilder.Read(GltfFile.FromGlb(GeneratedModel(1f, 10)), () => null), cap, null))).Body0!;
        ((capFacts.Min.Y + capFacts.Max.Y) / 2).ShouldBe(0.4f, 0.001f);
        ((capFacts.Min.Z + capFacts.Max.Z) / 2).ShouldBe(-0.05f, 0.001f);
        ThemeWriter.Entry(cap).ToJsonString().ShouldBe("{\"file\":\"models/equip/leather_cap.glb\",\"attach\":\"head\",\"hides_hair\":true}");

        // The list refuses a worn piece with a rig, without a place, or with the whole-model outline switch.
        var service = AssetList.Load(ListPath).Service;
        held.Problems(service).ShouldBeEmpty();
        Worn(s => (s.Rig, s.Anims, s.BindBone) = ("blob", "anim.blob", "body")).Problems(service).ShouldContain(p => p.Contains("no rig, anims or bind_bone"));
        Worn(s => s.Grip = null).Problems(service).ShouldContain(p => p.Contains("grip (held"));
        Worn(s => s.Outline = false).Problems(service).ShouldContain(p => p.Contains("outline: false is for a whole model"));
        Worn(s => s.TriangleLimit = 1500).Problems(service).ShouldContain(p => p.Contains("inside the contract's 1000"));
        Spec(s => s.Attach = "hand_r").Problems(service).ShouldContain(p => p.Contains("for a worn piece"));
    }

    [Fact]
    public void The_concept_puts_gradients_first_and_gives_a_level_dome_its_gradient_box()
    {
        // D-1066's sheets define their gradients after the symbols, and its Drip Tray's dome is one curve between two points on a level line: Godot's renderer
        // leaves both unfilled, so the concept moves the paint servers to the front and gives such an outline two empty corner points.
        const string dome = "<path d=\"M-28,-15 C-29,-40 29,-40 28,-15 Z\" fill=\"url(#k11)\"/>";
        var sheet = "<svg width=\"0\" height=\"0\"><g id=\"tray-f\">" + dome + "<path d=\"M0,0 L5,5 Z\" fill=\"url(#k11)\"/></g>"
            + "<linearGradient id=\"k11\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\"/></linearGradient></svg>";
        var svg = Game.MeshGen.Concept.Svg(sheet, new ConceptSpec { Sheet = "s", Symbol = "tray-f", ViewBox = new List<double> { -40, -45, 80, 50 } });
        svg.IndexOf("<linearGradient id=\"k11\"", StringComparison.Ordinal).ShouldBeLessThan(svg.IndexOf("id=\"tray-f\"", StringComparison.Ordinal));
        svg.ShouldContain("M-28,-15 C-29,-40 29,-40 28,-15 Z M-29,-40 L-29,-40 Z M29,-15 L29,-15 Z\"");
        svg.ShouldContain("<path d=\"M0,0 L5,5 Z\"", customMessage: "an outline whose points already span a box is left as it is");
        Game.MeshGen.Concept.Widen("m0,0 c1,-5 2,-5 3,0 z").ShouldBe("m0,0 c1,-5 2,-5 3,0 z", "relative outlines are not read");
    }

    [Fact]
    public void Writing_a_model_moves_its_plan_row_on_and_leaves_the_rest_of_the_plan_as_it_was()
    {
        const string plan = "# a comment\nversion: 1\nassets:\n  - key: model.monster.exhaust_cloud\n    kind: model\n    source: \"card\"\n    route: meshy\n    status: designed\n"
            + "  - key: model.prop.kiosk\n    kind: model\n    source: \"card\"\n    route: meshy\n    status: designed\n    planned_for: \"T-9\"\n"
            + "  - key: model.monster.other\n    kind: model\n    route: hand\n    status: needs_design\n";
        var path = Path.Combine(Office, AssetPlan.FileName);
        File.WriteAllText(path, plan);
        ThemeWriter.MarkPlan(Office, "model.monster.exhaust_cloud").ShouldBe("in_game");
        ThemeWriter.MarkPlan(Office, "model.prop.kiosk").ShouldBe("generated", "nothing shows a planned key yet");
        ThemeWriter.MarkPlan(Office, "model.monster.exhaust_cloud").ShouldBeNull("a row already past designed is left alone");
        ThemeWriter.MarkPlan(Office, "model.monster.missing").ShouldBeNull();
        File.ReadAllText(path).ShouldBe(plan.Replace("status: designed\n  - key: model.prop", "status: in_game\n  - key: model.prop").Replace("status: designed\n    planned_for", "status: generated\n    planned_for"));
        AssetPlan.Load(path).Assets.Count.ShouldBe(3);

        var http = Service(TaskJson("SUCCEEDED", 100, 15));
        File.WriteAllText(path, plan);
        Run(Http(http), "generate", "--key", Key, "--credit-cap", "400").ShouldBe(0, Log);
        Log.ShouldContain("is now in_game");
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
