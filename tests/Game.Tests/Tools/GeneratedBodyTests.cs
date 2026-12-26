using System.Net;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using Game.Content.Themes;
using Game.MeshGen;
using Game.Shared.Vocabulary;

namespace Game.Tests.Tools;

/// <summary>
/// T-1098 and T-1103: the generated base bodies in <c>tools/meshgen</c> (docs/THEMES.md §7, "Generated base bodies"): a body generated in a pose, rigged by the
/// service and bound to the theme's humanoid rig (<see cref="HumanoidBinder"/>), its colour roles painted (<see cref="HumanoidBinder.Paint"/>), and the bodies'
/// place on the character image (<see cref="CharacterParts"/>). Recorded answers only: no network, no key.
/// </summary>
public sealed class GeneratedBodyTests : IDisposable
{
    private const string Secret = "msy_TEST_SENTINEL_pilot_0123456789";
    private const string BodyKey = "model.char.body_test";
    private const string GenerationId = "0193b7e2-0000-7000-9000-00000000a001";
    private const string RigId = "0193b7e2-0000-7000-9000-00000000b002";
    private const string AssetsUrl = "https://assets.meshy.ai/abc/tasks/";
    private static readonly string RepoRoot = Game.Tests.World.TestGrids.RepoRoot();

    private readonly string _root = Path.Combine(Path.GetTempPath(), "meshgen-body-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _log = new();

    public GeneratedBodyTests()
    {
        foreach (var file in new[] { "office/asset-manifest.json", "default/asset-manifest.json", "default/palette.json", "default/anims/humanoid.glb" })
        {
            var to = Path.Combine(_root, "themes", file);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(Path.Combine(RepoRoot, "themes", file), to);
        }
        Directory.CreateDirectory(Path.Combine(_root, "tools"));
        File.WriteAllText(ListPath, ListYaml());
        File.WriteAllBytes(ConceptPath, Png.Write(Flat(32, 200, 120, 90)));
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private string ListPath => Path.Combine(_root, "tools", "assets.yaml");
    private string LedgerPath => Path.Combine(_root, "tools", "ledger.json");
    private string ConceptPath => Path.Combine(_root, "concept.png");
    private string Office => Path.Combine(_root, "themes", "office");
    private string Log => string.Join("\n", _log);

    // ---------------- the test list: one body, the service's bones of the synthetic rig ----------------

    /// <summary>The synthetic rig's bones (meshyrig-like names) mapped onto the humanoid rig's.</summary>
    private static readonly Dictionary<string, string> Map = new()
    {
        ["Hips"] = "hips", ["Spine"] = "spine", ["Head"] = "head", ["LeftArm"] = "arm_l", ["LeftHand"] = "hand_l", ["RightArm"] = "arm_r", ["RightHand"] = "hand_r",
        ["LeftUpLeg"] = "leg_l", ["LeftFoot"] = "leg_l", ["LeftToe"] = "leg_l", ["RightUpLeg"] = "leg_r", ["RightFoot"] = "leg_r", ["RightToe"] = "leg_r",
    };

    private string ListYaml(string? bodyExtra = null) => $$"""
        service:
          name: Meshy API v2 (test)
          ai_model: meshy-t2.5
          texture_model: meshy-n1
          credits_per_generation: 15
          min_polycount: 100
          max_polycount: 30000
          max_generations_per_asset: 3
          poll_seconds: 1
          timeout_minutes: 5
          licence: test licence, full commercial use
          licence_read: 2026-12-26, test
          credits_per_rig: 5
          rig_height_meters: 1.7
          rig_bones: { {{string.Join(", ", Map.Select(p => $"{p.Key}: {p.Value}"))}} }
        assets:
          - key: {{BodyKey}}
            source: test card
            kind: char
            concept:
              sheet: none.html
              symbol: body
              view_box: [0, 0, 10, 10]
              image: {{ConceptPath.Replace('\\', '/')}}
            prompt: a test body
            triangles: 300
            triangle_limit: 2000
            texture: 64
            height: 1.7
            facing: +z
            pose: a-pose
            auto_rig: true
            rig: humanoid
            anims: anim.humanoid
            head_box: { min: [-0.3, 0.2, -0.3], max: [0.3, 0.55, 0.3] }
            max_file_kb: 900
        {{bodyExtra ?? ""}}
        """;

    private int Run(Services services, params string[] args) =>
        Cli.Run(args.Concat(new[] { "--list", ListPath, "--ledger", LedgerPath, "--themes", Path.Combine(_root, "themes"), "--content", Path.Combine(RepoRoot, "content"),
            "--out", Path.Combine(_root, "meshgen-out") }).ToArray(), _log.Add, services);

    // ---------------- a synthetic rigged body, as the service returns one ----------------

    private sealed record Joint(string Name, int Parent, Vector3 World);

    /// <summary>
    /// A small body in an A-pose facing +Z (the service's facing), in metres: hips 0.45 up, the arms 45 degrees out and down from the shoulders, the legs
    /// straight, a big head. Each bone carries a box from its joint to its child; one arm vertex is split half and half between the arm and the hand.
    /// </summary>
    private static readonly Joint[] Joints =
    {
        new("Hips", -1, new(0, 0.45f, 0)), new("Spine", 0, new(0, 0.55f, 0)), new("Head", 1, new(0, 0.8f, 0)),
        new("LeftArm", 1, new(0.12f, 0.7f, 0)), new("LeftHand", 3, new(0.27f, 0.55f, 0)), new("RightArm", 1, new(-0.12f, 0.7f, 0)), new("RightHand", 5, new(-0.27f, 0.55f, 0)),
        new("LeftUpLeg", 0, new(0.08f, 0.4f, 0)), new("LeftFoot", 7, new(0.08f, 0.05f, 0)), new("LeftToe", 8, new(0.08f, 0, 0.08f)),
        new("RightUpLeg", 0, new(-0.08f, 0.4f, 0)), new("RightFoot", 10, new(-0.08f, 0.05f, 0)), new("RightToe", 11, new(-0.08f, 0, 0.08f)),
    };

    /// <summary>The service's rigged file: one skinned mesh, one material with an embedded PNG whose left half is skin and right half shirt.</summary>
    private static byte[] RiggedBody()
    {
        var p = new List<Vector3>();
        var n = new List<Vector3>();
        var uv = new List<Vector2>();
        var j = new List<byte>();
        var w = new List<float>();
        var tris = new List<int>();
        void Box(Vector3 from, Vector3 to, float r, int bone, float u, int? half = null)
        {
            var start = p.Count;
            for (var k = 0; k < 8; k++)
            {
                var corner = ((k & 1) == 0 ? from : to) + new Vector3((k & 2) == 0 ? -r : r, 0, (k & 4) == 0 ? -r : r);
                p.Add(corner);
                n.Add(Vector3.Normalize(new Vector3((k & 2) == 0 ? -1 : 1, 0.01f, (k & 4) == 0 ? -1 : 1)));
                uv.Add(new Vector2(u + 0.05f * (k & 1), 0.1f + 0.1f * ((k >> 1) & 3)));
                if (half is { } other && k == 1) { j.AddRange(new byte[] { (byte)bone, (byte)other, 0, 0 }); w.AddRange(new[] { 0.5f, 0.5f, 0, 0 }); }
                else { j.AddRange(new byte[] { (byte)bone, 0, 0, 0 }); w.AddRange(new[] { 1f, 0, 0, 0 }); }
            }
            int[] faces = { 0, 1, 3, 0, 3, 2, 4, 6, 7, 4, 7, 5, 0, 4, 5, 0, 5, 1, 2, 3, 7, 2, 7, 6, 0, 2, 6, 0, 6, 4, 1, 5, 7, 1, 7, 3 };
            tris.AddRange(faces.Select(f => start + f));
        }
        Box(Joints[0].World, Joints[1].World, 0.1f, 0, 0.6f);                         // hips: shirt
        Box(Joints[1].World, Joints[2].World, 0.12f, 1, 0.7f);                        // spine: shirt
        Box(Joints[2].World, Joints[2].World + new Vector3(0, 0.5f, 0), 0.25f, 2, 0.1f); // head: skin
        Box(Joints[3].World, Joints[4].World, 0.03f, 3, 0.2f, half: 4);               // left arm: skin, one vertex half on the hand
        Box(Joints[4].World, Joints[4].World + new Vector3(0.04f, -0.04f, 0), 0.03f, 4, 0.25f);
        Box(Joints[5].World, Joints[6].World, 0.03f, 5, 0.2f);
        Box(Joints[6].World, Joints[6].World + new Vector3(-0.04f, -0.04f, 0), 0.03f, 6, 0.25f);
        Box(Joints[7].World, Joints[8].World, 0.04f, 7, 0.8f);
        Box(Joints[10].World, Joints[11].World, 0.04f, 10, 0.8f);

        var file = GltfFile.FromJson("{\"asset\":{\"version\":\"2.0\"}}", Array.Empty<byte>());
        var nodes = file.Array("nodes");
        for (var i = 0; i < Joints.Length; i++)
        {
            var local = Joints[i].Parent < 0 ? Joints[i].World : Joints[i].World - Joints[Joints[i].Parent].World;
            var node = new JsonObject { ["name"] = Joints[i].Name, ["translation"] = new JsonArray(local.X, local.Y, local.Z) };
            var children = Enumerable.Range(0, Joints.Length).Where(c => Joints[c].Parent == i).Select(c => (JsonNode)c).ToArray();
            if (children.Length > 0) node["children"] = new JsonArray(children);
            nodes.Add(node);
        }
        var ibm = Joints.SelectMany(x => new[] { 1f, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, -x.World.X, -x.World.Y, -x.World.Z, 1 }).ToArray();
        file.Array("skins").Add(new JsonObject { ["inverseBindMatrices"] = file.AddFloatAccessor(ibm, "MAT4"), ["joints"] = new JsonArray(Enumerable.Range(0, Joints.Length).Select(i => (JsonNode)i).ToArray()) });
        var attributes = new JsonObject
        {
            ["POSITION"] = file.AddFloatAccessor(p.SelectMany(v => new[] { v.X, v.Y, v.Z }).ToArray(), "VEC3", minMax: true),
            ["NORMAL"] = file.AddFloatAccessor(n.SelectMany(v => new[] { v.X, v.Y, v.Z }).ToArray(), "VEC3"),
            ["TEXCOORD_0"] = file.AddFloatAccessor(uv.SelectMany(v => new[] { v.X, v.Y }).ToArray(), "VEC2"),
            ["JOINTS_0"] = ModelBuilder.Accessor(file, j.ToArray(), 5121, p.Count, "VEC4", 34962),
            ["WEIGHTS_0"] = file.AddFloatAccessor(w.ToArray(), "VEC4"),
        };
        var index = ModelBuilder.Accessor(file, tris.SelectMany(i => BitConverter.GetBytes((ushort)i)).ToArray(), 5123, tris.Count, "SCALAR", 34963);
        var texture = new Picture(16, 16);
        for (var y = 0; y < 16; y++)
            for (var x = 0; x < 16; x++)
            {
                var skin = x < 8;
                var o = (y * 16 + x) * 4;
                (texture.Rgba[o], texture.Rgba[o + 1], texture.Rgba[o + 2], texture.Rgba[o + 3]) = skin ? ((byte)230, (byte)170, (byte)130, (byte)255) : ((byte)110, (byte)140, (byte)80, (byte)255);
            }
        file.Array("images").Add(new JsonObject { ["bufferView"] = file.AddView(Png.Write(texture)), ["mimeType"] = "image/png" });
        file.Array("textures").Add(new JsonObject { ["source"] = 0 });
        file.Array("materials").Add(new JsonObject { ["pbrMetallicRoughness"] = new JsonObject { ["baseColorTexture"] = new JsonObject { ["index"] = 0 } } });
        file.Array("meshes").Add(new JsonObject { ["primitives"] = new JsonArray(new JsonObject { ["attributes"] = attributes, ["indices"] = index, ["material"] = 0 }) });
        nodes.Add(new JsonObject { ["name"] = "char1", ["mesh"] = 0, ["skin"] = 0 });
        file.Json["scenes"] = new JsonArray(new JsonObject { ["nodes"] = new JsonArray(0, nodes.Count - 1) });
        return file.ToGlb();
    }

    private static Picture Flat(int size, byte r, byte g, byte b)
    {
        var picture = new Picture(size, size);
        for (var i = 0; i < size * size; i++) (picture.Rgba[i * 4], picture.Rgba[i * 4 + 1], picture.Rgba[i * 4 + 2], picture.Rgba[i * 4 + 3]) = (r, g, b, 255);
        return picture;
    }

    private static GltfFile Library() => GltfFile.Load(Path.Combine(RepoRoot, "themes", "default", "anims", "humanoid.glb"));

    private AssetSpec Spec(Action<AssetSpec>? change = null)
    {
        var spec = AssetList.Parse(ListYaml()).Asset(BodyKey);
        change?.Invoke(spec);
        return spec;
    }

    private HumanoidBinder.Result Bind(AssetSpec spec) =>
        HumanoidBinder.Bind(GltfFile.FromGlb(RiggedBody()), Flat(8, 255, 255, 255), spec, ModelBuilder.RigOf(Library()), Map);

    /// <summary>Where each vertex of the bound Body_LOD0 is at rest (the bones' rest pose, no clip): Σ w · rest world · inverse bind.</summary>
    private static (Vector3[] Resting, Vector3[] Bound, byte[] Joints, float[] Weights) AtRest(byte[] glb)
    {
        var file = GltfFile.FromGlb(glb);
        var world = file.WorldMatrices();
        var joints = file.Json["skins"]![0]!["joints"]!.AsArray().Select(x => x!.GetValue<int>()).ToArray();
        var ibm = file.ReadFloats(file.Json["skins"]![0]!["inverseBindMatrices"]!.GetValue<int>());
        var mesh = file.Json["meshes"]!.AsArray().First(m => m!["name"]!.GetValue<string>() == ModelFacts.Lod0)!;
        var a = mesh["primitives"]![0]!["attributes"]!;
        var p = file.ReadFloats(a["POSITION"]!.GetValue<int>());
        var j = file.ReadFloats(a["JOINTS_0"]!.GetValue<int>()).Select(x => (byte)x).ToArray();
        var w = file.ReadFloats(a["WEIGHTS_0"]!.GetValue<int>());
        var bind = Enumerable.Range(0, p.Length / 3).Select(i => new Vector3(p[i * 3], p[i * 3 + 1], p[i * 3 + 2])).ToArray();
        var rest = new Vector3[bind.Length];
        for (var v = 0; v < bind.Length; v++)
            for (var k = 0; k < 4; k++)
            {
                if (w[v * 4 + k] == 0) continue;
                var b = j[v * 4 + k];
                var m = new Matrix4x4(ibm[b * 16], ibm[b * 16 + 1], ibm[b * 16 + 2], ibm[b * 16 + 3], ibm[b * 16 + 4], ibm[b * 16 + 5], ibm[b * 16 + 6], ibm[b * 16 + 7],
                    ibm[b * 16 + 8], ibm[b * 16 + 9], ibm[b * 16 + 10], ibm[b * 16 + 11], ibm[b * 16 + 12], ibm[b * 16 + 13], ibm[b * 16 + 14], ibm[b * 16 + 15]);
                rest[v] += Vector3.Transform(bind[v], m * world[joints[b]]) * w[v * 4 + k];
            }
        return (rest, bind, j, w);
    }

    // ---------------- the list ----------------

    [Fact]
    public void The_repository_list_names_one_base_body_per_gender_and_maps_every_service_bone()
    {
        var list = AssetList.Load(Path.Combine(RepoRoot, "tools", "meshgen", "assets.yaml"));
        list.Service.CreditsPerRig.ShouldBe(5, "docs.meshy.ai/en/api/pricing: Automatic rigging, 5 per request");
        var humanoid = ModelBuilder.RigOf(Library()).Select(b => b.Name).ToHashSet();
        foreach (var (from, to) in list.Service.RigBones) humanoid.ShouldContain(to, $"rig_bones maps {from}");
        var bodies = list.Assets.Where(a => a.Body).ToList();
        bodies.Select(b => b.Key).ShouldBe(new[] { "model.char.body_male", "model.char.body_female" }, ignoreOrder: true, "the keys appearance.yaml names");
        foreach (var body in bodies)
        {
            (body.AutoRig, body.Pose, body.Rig, body.Anims, body.Packed).ShouldBe((true, "a-pose", "humanoid", "anim.humanoid", true), body.Key);
            body.Paint.Select(p => p.Role).ShouldContain(AppearanceColorRoles.Skin, body.Key);
            body.Paint.Select(p => p.Role).ShouldContain(AppearanceColorRoles.Cloth, body.Key);
            (body.Lod1 ?? int.MaxValue).ShouldBeLessThanOrEqualTo(ThemeContract.CharacterLod1Triangles, body.Key);
            body.Texture.ShouldBeGreaterThanOrEqualTo(CharacterParts.BodySide, $"{body.Key}: the generated texture is at least as fine as its region on the character image");
        }
        list.Assets.Where(a => a.Key.Contains(".pilot_", StringComparison.Ordinal)).ShouldBeEmpty("the T-1098 pilot's parts were retired by T-1103");
        foreach (var hair in list.Assets.Where(a => a.Kind == AssetSpec.CharKind && !a.Body)) (hair.Worn, hair.Attach).ShouldBe((true, "head"), hair.Key);
    }

    [Theory]
    [InlineData("    auto_rig: true\n", "", "a generated body is rigged by the service: auto_rig: true")]
    [InlineData("pose: a-pose", "pose: x-pose", "pose is for a generated body")]
    [InlineData("key: model.char.body_test", "key: model.char.test_body", "a generated player part is a base body (model.char.body_<gender>)")]
    [InlineData("    anims: anim.humanoid\n", "", "names the rig and anims it is bound to")]
    [InlineData("credits_per_rig: 5", "credits_per_rig: 0", "needs credits_per_rig")]
    [InlineData("max: [0.3, 0.55, 0.3]", "max: [0.3, 0.55]", "head_box is min and max as x, y, z")]
    [InlineData("max: [0.3, 0.55, 0.3]", "max: [0.3, 0.1, 0.3]", "each side above 0")]
    public void A_body_entry_with_a_mistake_is_refused_with_the_reason(string from, string to, string message)
    {
        var yaml = ListYaml().ReplaceLineEndings("\n");
        yaml.ShouldContain(from);
        Should.Throw<MeshGenException>(() => AssetList.Parse(yaml.Replace(from, to))).Message.ShouldContain(message);
    }

    [Fact]
    public void A_paint_role_outside_the_colour_roles_is_refused()
    {
        var yaml = ListYaml().Replace("    head_box: { min: [-0.3, 0.2, -0.3], max: [0.3, 0.55, 0.3] }\n", "    head_box: { min: [-0.3, 0.2, -0.3], max: [0.3, 0.55, 0.3] }\n    paint:\n      - { color: \"#e3a47d\", role: freckles }\n");
        Should.Throw<MeshGenException>(() => AssetList.Parse(yaml)).Message.ShouldContain("paint role 'freckles' must be one of skin, cloth, keep");
    }

    // ---------------- the service ----------------

    [Fact]
    public void The_rig_request_sends_the_model_as_a_data_uri_and_its_answer_names_the_rigged_file()
    {
        var body = new RigRequest(new byte[] { 1, 2, 3 }, 1.7).Body();
        body["model_url"]!.GetValue<string>().ShouldBe("data:model/gltf-binary;base64,AQID");
        body["animation_type"]!.GetValue<string>().ShouldBe("biped");
        body["height_meters"]!.GetValue<double>().ShouldBe(1.7);
        var task = RigRequest.Parse(JsonNode.Parse("{\"id\":\"r1\",\"type\":\"rig\",\"status\":\"SUCCEEDED\",\"progress\":100,\"consumed_credits\":5,\"task_error\":null," +
            "\"result\":{\"rigged_character_glb_url\":\"https://assets.meshy.ai/x/rigged.glb\",\"rigged_character_fbx_url\":\"\",\"basic_animations\":null}}")!);
        (task.Id, task.Status, task.ConsumedCredits, task.GlbUrl, task.Finished).ShouldBe(("r1", "SUCCEEDED", 5, "https://assets.meshy.ai/x/rigged.glb", true));
        new MeshyRequest("AAAA", "m", "t", 300, Pose: "a-pose").Body()["pose_mode"]!.GetValue<string>().ShouldBe("a-pose");
        new MeshyRequest("AAAA", "m", "t", 300).Body().ContainsKey("pose_mode").ShouldBeFalse();
    }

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

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    /// <summary>The service: the balance, an image-to-3D task that succeeds, an automatic rig that succeeds, and their files.</summary>
    private static FakeHttp Service(int balance = 3000) => new(request =>
    {
        var url = request.RequestUri!.ToString();
        if (url.EndsWith("/openapi/v1/balance", StringComparison.Ordinal)) return Json($"{{\"balance\":{balance},\"monthly_credits\":{balance},\"permanent_credits\":0}}");
        if (url.EndsWith("/openapi/v2/image-to-3d", StringComparison.Ordinal)) return Json($"{{\"id\":\"{GenerationId}\",\"status\":\"PENDING\",\"progress\":0}}");
        if (url.Contains("/openapi/v2/tasks/" + GenerationId, StringComparison.Ordinal))
            return Json($"{{\"id\":\"{GenerationId}\",\"status\":\"SUCCEEDED\",\"progress\":100,\"consumed_credits\":15,\"output\":{{\"model_urls\":{{\"glb\":\"{AssetsUrl}g/model.glb\"}}}}}}");
        if (url.EndsWith("/openapi/v1/rigging", StringComparison.Ordinal)) return Json($"{{\"result\":\"{RigId}\"}}");
        if (url.EndsWith("/openapi/v1/rigging/" + RigId, StringComparison.Ordinal))
            return Json($"{{\"id\":\"{RigId}\",\"type\":\"rig\",\"status\":\"SUCCEEDED\",\"progress\":100,\"consumed_credits\":5,\"result\":{{\"rigged_character_glb_url\":\"{AssetsUrl}r/rigged.glb\"}}}}");
        if (url.StartsWith(AssetsUrl, StringComparison.Ordinal)) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(RiggedBody()) };
        return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") };
    });

    private static Services Http(FakeHttp http) =>
        new(() => new MeshyApi(name => name == MeshyApi.KeyVariable ? Secret : null, () => http), _ => { }, () => new DateTime(2026, 12, 26, 9, 0, 0));

    [Fact]
    public void A_body_is_generated_in_a_pose_rigged_once_bound_and_kept_out_of_the_manifest_and_the_rig_counts_against_the_cap_not_the_tries()
    {
        var http = Service();

        Run(Http(http), "generate", "--key", BodyKey, "--credit-cap", "100").ShouldBe(0, Log);

        var create = http.Sent.Single(s => s.Url.EndsWith("/image-to-3d", StringComparison.Ordinal));
        JsonNode.Parse(create.Body)!["pose_mode"]!.GetValue<string>().ShouldBe("a-pose");
        var rig = http.Sent.Single(s => s.Url.EndsWith("/openapi/v1/rigging", StringComparison.Ordinal));
        JsonNode.Parse(rig.Body)!["model_url"]!.GetValue<string>().ShouldStartWith("data:model/gltf-binary;base64,");
        http.Sent.Where(s => s.Url.StartsWith(AssetsUrl, StringComparison.Ordinal)).ShouldAllBe(s => !s.Headers.Contains(Secret), "downloads go without the key");

        var ledger = Ledger.Load(LedgerPath);
        ledger.Generations.Select(g => (g.Key, g.TaskId, g.Credits)).ShouldBe(new[] { (BodyKey, GenerationId, (int?)15), (BodyKey + "#rig", RigId, (int?)5) });
        ledger.Tries(BodyKey).ShouldBe(1, "a rig is not a generation");
        ledger.Spent.ShouldBe(20);
        var record = ThemeWriter.Load(Office).ShouldHaveSingleItem();
        (record.Credits, record.HandWork).ShouldBe((20, ThemeWriter.HandWorkBody));
        File.Exists(Path.Combine(Office, "models", "char", "body_test.glb")).ShouldBeTrue();
        JsonNode.Parse(File.ReadAllText(Path.Combine(Office, "asset-manifest.json")))![BodyKey].ShouldBeNull("a body merges into its character: meshgen pack names it");
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)) File.ReadAllText(file).ShouldNotContain(Secret, customMessage: file);
        Log.ShouldNotContain(Secret);

        // Processed again: the kept rig is reused, nothing is asked.
        _log.Clear();
        Run(new Services(() => throw new InvalidOperationException("no service"), _ => { }, () => DateTime.UnixEpoch), "process", "--key", BodyKey, "--task", GenerationId).ShouldBe(0, Log);
    }

    [Fact]
    public void A_rig_that_could_pass_the_cap_is_refused_before_it_is_asked()
    {
        var http = Service();

        Run(Http(http), "generate", "--key", BodyKey, "--credit-cap", "18").ShouldBe(2);

        Log.ShouldContain("would pass the cap of 18");
        http.Sent.ShouldNotContain(s => s.Url.EndsWith("/openapi/v1/rigging", StringComparison.Ordinal));
        Ledger.Load(LedgerPath).Generations.ShouldHaveSingleItem().Key.ShouldBe(BodyKey);
        File.Exists(Path.Combine(Office, "models", "char", "body_test.glb")).ShouldBeFalse();

        // Later, with room: process rigs the kept generation (a rig, no new generation) and needs the cap to say so.
        _log.Clear();
        Run(Http(Service()), "process", "--key", BodyKey, "--task", GenerationId).ShouldBe(2);
        Log.ShouldContain("--credit-cap");
        Run(Http(Service()), "process", "--key", BodyKey, "--task", GenerationId, "--credit-cap", "100").ShouldBe(0, Log);
        Ledger.Load(LedgerPath).Generations.Count.ShouldBe(2);
    }

    // ---------------- binding ----------------

    [Fact]
    public void The_bound_body_has_the_humanoid_bones_the_clips_move_and_meets_the_contract()
    {
        var spec = Spec();
        var bound = Bind(spec);
        var report = ModelCheck.Run(bound.Glb, spec, Library());
        report.Problems.ShouldBeEmpty();
        report.Bones.ShouldBe(ModelBuilder.RigOf(Library()).Select(b => b.Name).ToList());
        report.Height.ShouldBe(1.7f, 0.01f);
        var nodes = GltfFile.FromGlb(bound.Glb).Nodes;
        nodes.Single(x => x!["name"]!.GetValue<string>() == "hips")!["translation"]!.AsArray().Select(v => v!.GetValue<double>()).ShouldBe(new[] { 0, 0.9, 0 },
            "the root stays where the library has it: the clips move it to absolute heights");
        Bind(spec).Glb.ShouldBe(bound.Glb, "deterministic");
    }

    [Fact]
    public void An_arm_generated_at_an_angle_hangs_straight_down_at_rest_and_weights_add_up_on_the_humanoid_bone()
    {
        var bound = Bind(Spec());
        bound.Notes.ShouldContain(n => n.StartsWith("arm_l generated 45 degrees", StringComparison.Ordinal));
        var (rest, bind, joints, weights) = AtRest(bound.Glb);
        var bones = ModelBuilder.RigOf(Library()).Select(b => b.Name).ToList();
        int Bone(string name) => bones.IndexOf(name);
        // Faced -Z: the character's left (the service's LeftArm, +X when facing +Z) is now on -X.
        var armVertices = Enumerable.Range(0, bind.Length).Where(v => joints[v * 4] == Bone("arm_l") && weights[v * 4] == 1).ToList();
        armVertices.ShouldNotBeEmpty();
        armVertices.ShouldAllBe(v => bind[v].X < 0);
        var spread = armVertices.Select(v => rest[v].X).Max() - armVertices.Select(v => rest[v].X).Min();
        var bindSpread = armVertices.Select(v => bind[v].X).Max() - armVertices.Select(v => bind[v].X).Min();
        spread.ShouldBeLessThan(bindSpread / 2, "at rest the arm hangs down, so it spreads much less sideways than in the A-pose");
        // The half-and-half vertex follows the arm and the hand.
        Enumerable.Range(0, bind.Length).ShouldContain(v => joints[v * 4] != joints[v * 4 + 1] && Math.Abs(weights[v * 4] - 0.5f) < 1e-4 && Math.Abs(weights[v * 4 + 1] - 0.5f) < 1e-4);
        // The spine is not turned: its vertices rest where they were made.
        foreach (var v in Enumerable.Range(0, bind.Length).Where(v => joints[v * 4] == Bone("spine")))
            Vector3.Distance(rest[v], bind[v]).ShouldBeLessThan(1e-4f);
    }

    [Fact]
    public void A_service_bone_the_map_does_not_name_is_an_error_not_a_guess()
    {
        var map = new Dictionary<string, string>(Map);
        map.Remove("LeftToe");
        Should.Throw<MeshGenException>(() => HumanoidBinder.Bind(GltfFile.FromGlb(RiggedBody()), Flat(8, 255, 255, 255), Spec(), ModelBuilder.RigOf(Library()), map))
            .Message.ShouldContain("LeftToe");
    }

    [Fact]
    public void The_head_bone_is_scaled_by_one_factor_so_the_pieces_skull_takes_in_the_generated_one()
    {
        var plain = GltfFile.FromGlb(Bind(Spec(s => s.HeadBox = null)).Glb);
        plain.Nodes.Single(x => x!["name"]!.GetValue<string>() == "head")!["scale"].ShouldBeNull("no head_box: the service's neck joint, unscaled");
        double[] Scale(double half)
        {
            var bound = Bind(Spec(s => s.HeadBox = new HeadBoxSpec { Min = [-half, 0, -half], Max = [half, half, half] }));
            bound.Notes.ShouldContain(n => n.StartsWith("skull ", StringComparison.Ordinal));
            var head = GltfFile.FromGlb(bound.Glb).Nodes.Single(x => x!["name"]!.GetValue<string>() == "head")!;
            return head["scale"]!.AsArray().Select(v => v!.GetValue<double>()).ToArray();
        }
        var small = Scale(0.05);
        small.Distinct().ShouldHaveSingleItem("one factor on every axis, so a hairstyle or cap keeps its shape");
        var large = Scale(0.1);
        (small[0] / large[0]).ShouldBe(2, 0.02, "pieces placed for a skull half the size are scaled twice as much");
    }

    [Fact]
    public void Paint_splits_the_body_into_colour_roles_so_skin_tone_and_job_colour_apply()
    {
        var spec = Spec(s => s.Paint = new List<PaintSpec>
        {
            new() { Color = "#e6aa82", Role = AppearanceColorRoles.Skin },
            new() { Color = "#6e8c50", Role = AppearanceColorRoles.Cloth },
        });
        var bound = Bind(spec);
        bound.Notes.ShouldContain(n => n.StartsWith("paint:", StringComparison.Ordinal));
        var file = GltfFile.FromGlb(bound.Glb);
        var a = file.Json["meshes"]![0]!["primitives"]![0]!["attributes"]!;
        var colors = file.ReadFloats(a["COLOR_0"]!.GetValue<int>()).Select(x => (byte)MathF.Round(x * 255)).ToArray();
        var seen = Enumerable.Range(0, colors.Length / 4).Select(v => (colors[v * 4], colors[v * 4 + 1], colors[v * 4 + 2])).Distinct().ToList();
        // The contract's paint as the placeholders store it: skin #f1c7a1 and cloth #efe3c8, linear.
        seen.ShouldContain(((byte)224, (byte)146, (byte)91));
        seen.ShouldContain(((byte)220, (byte)196, (byte)147));
        // Their texels keep only the shading: the role's brightest colour becomes white.
        var image = Png.Read(file.ImageBytes(0)!);
        image.Rgba.Where((_, i) => i % 4 != 3).ShouldContain((byte)255);
    }

    // ---------------- the character image ----------------

    [Fact]
    public void The_bodies_take_three_by_three_blocks_from_the_end_of_the_page_and_the_big_pieces_fill_the_cells_left_in_order()
    {
        var list = AssetList.Load(Path.Combine(RepoRoot, "tools", "meshgen", "assets.yaml"));
        var bodies = list.Assets.Where(a => a.Body).OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => (a.Key, CharacterParts.BodySide)).ToList();
        bodies.Count.ShouldBe(2);
        (string, int) Big(int i) => ($"model.equip.big_{i:D2}", CharacterImage.Cell);
        var items = Enumerable.Range(0, 43).Select(Big).Concat(bodies).ToList();
        var layout = CharacterParts.Layout(items);
        layout.Regions.Select(r => r.Key).ShouldBe(items.Select(i => i.Item1), "one region for each item, in the items' order");
        var bodyRegions = layout.Regions.Where(r => r.Size == CharacterParts.BodySide).ToList();
        var bodyCells = bodyRegions.SelectMany(r => Enumerable.Range(0, 3).SelectMany(dy => Enumerable.Range(0, 3).Select(dx => (r.Y / CharacterImage.Cell + dy) * 8 + r.X / CharacterImage.Cell + dx))).ToHashSet();
        bodyCells.Count.ShouldBe(18);
        layout.Regions.Take(43).Select(r => (r.X, r.Y)).ShouldBe(Enumerable.Range(1, 63).Where(c => !bodyCells.Contains(c)).Take(43).Select(CharacterImage.CellAt).ToList(),
            "the 128 pieces fill the cells left, in order from cell 1 (two 3 x 3 blocks in the last three rows)");
        CharacterParts.BodySide.ShouldBe(3 * CharacterImage.Cell, "2.25 times the pilot's 256 x 256 region");
        foreach (var region in bodyRegions)
        {
            (region.X % CharacterImage.Cell, region.Y % CharacterImage.Cell).ShouldBe((0, 0), $"{region.Key}: on whole cells");
            (region.Y + region.Size).ShouldBe(CharacterImage.Side, $"{region.Key}: on the last rows");
        }
        (layout.FreeCells, layout.FreeSmallCells).ShouldBe((2, 3), "T-1103's page at 128 a piece: two cells left beside 43 pieces and the two bodies (and the white cell's three neighbours)");
        Should.Throw<MeshGenException>(() => CharacterParts.Layout(Enumerable.Range(0, 46).Select(Big).Concat(bodies).ToList())).Message.ShouldContain("do not fit");
        CharacterParts.Layout(Enumerable.Range(0, 45).Select(Big).Concat(bodies).ToList()).FreeCells.ShouldBe(0);
        CharacterParts.Layout(Enumerable.Range(0, 63).Select(Big).ToList()).Regions.Count.ShouldBe(63, "without bodies the page holds 63 cells of 128 beside the white cell's");
    }

    [Fact]
    public void Small_pieces_share_cells_four_to_one_after_the_white_cell_and_fill_the_page_exactly()
    {
        // T-1106: cell 0 holds the white cell and three small cells; each further small cell opens the next free 128 cell in four.
        (string, int) Small(int i) => ($"model.equip.small_{i:D3}", CharacterImage.SmallCell);
        (string, int) Big(int i) => ($"model.equip.big_{i:D2}", CharacterImage.Cell);
        var bodies = new[] { ("model.char.body_female", CharacterParts.BodySide), ("model.char.body_male", CharacterParts.BodySide) };
        CharacterImage.SmallPerCell.ShouldBe(4);
        CharacterImage.White.ShouldBe(new CharacterImage.Region("white", 0, 0, CharacterImage.SmallCell));

        var three = CharacterParts.Layout(Enumerable.Range(0, 3).Select(Small).ToList());
        three.Regions.Select(r => (r.X, r.Y)).ShouldBe(new[] { (64, 0), (0, 64), (64, 64) }, "the white cell's three neighbours first");
        (three.FreeCells, three.FreeSmallCells).ShouldBe((63, 0));
        var four = CharacterParts.Layout(Enumerable.Range(0, 4).Select(Small).Append(Big(0)).ToList());
        four.Regions[3].ShouldBe(new CharacterImage.Region("model.equip.small_003", 256, 0, 64), "the big piece takes cell 1 first; the fourth small one opens cell 2");
        four.Regions[4].ShouldBe(new CharacterImage.Region("model.equip.big_00", 128, 0, 128));
        (four.FreeCells, four.FreeSmallCells, four.FreeAsSmallCells).ShouldBe((61, 3, 247));

        // The whole page beside the bodies: 45 free cells, 3 small cells in cell 0. 40 big pieces and 23 small ones (3 + 5 x 4) fill it exactly.
        var full = Enumerable.Range(0, 40).Select(Big).Concat(Enumerable.Range(0, 23).Select(Small)).Concat(bodies).ToList();
        var layout = CharacterParts.Layout(full);
        (layout.FreeCells, layout.FreeSmallCells).ShouldBe((0, 0));
        Should.Throw<MeshGenException>(() => CharacterParts.Layout(full.Append(Small(23)).ToList())).Message.ShouldContain("do not fit");
        Should.Throw<MeshGenException>(() => CharacterParts.Layout(full.Append(Big(40)).ToList())).Message.ShouldContain("do not fit");
        Should.Throw<MeshGenException>(() => CharacterParts.Layout(new[] { ("model.equip.odd", 96) })).Message.ShouldContain("not a size");
    }

    [Fact]
    public void Mixed_sizes_never_overlap_stay_on_the_page_and_on_their_own_grid_and_the_same_items_give_the_same_page()
    {
        // T-1106: shuffled mixes of bodies, 128 and 64 items (a fixed seed: the test is the same every run).
        var random = new Random(1106);
        for (var run = 0; run < 50; run++)
        {
            var bodies = random.Next(0, 3);
            var big = random.Next(0, 64 - 9 * bodies - 1 + 1);
            var room = 64 - 9 * bodies - 1 - big;
            var small = random.Next(0, Math.Max(0, room * 4 + 3) + 1);
            var items = Enumerable.Range(0, bodies).Select(i => ($"model.char.body_{i}", CharacterParts.BodySide))
                .Concat(Enumerable.Range(0, big).Select(i => ($"model.equip.big_{i}", CharacterImage.Cell)))
                .Concat(Enumerable.Range(0, small).Select(i => ($"model.equip.small_{i}", CharacterImage.SmallCell)))
                .OrderBy(_ => random.Next()).ToList();
            var layout = CharacterParts.Layout(items);
            var regions = layout.Regions.Append(CharacterImage.White).ToList();
            foreach (var r in regions)
            {
                (r.X >= 0 && r.Y >= 0 && r.X + r.Size <= CharacterImage.Side && r.Y + r.Size <= CharacterImage.Side).ShouldBeTrue($"run {run}: {r.Key} off the page");
                var grid = r.Size == CharacterParts.BodySide ? CharacterImage.Cell : r.Size;
                (r.X % grid, r.Y % grid).ShouldBe((0, 0), $"run {run}: {r.Key} on its own grid");
            }
            for (var i = 0; i < regions.Count; i++)
                for (var j = i + 1; j < regions.Count; j++)
                {
                    var (a, b) = (regions[i], regions[j]);
                    (a.X + a.Size <= b.X || b.X + b.Size <= a.X || a.Y + a.Size <= b.Y || b.Y + b.Size <= a.Y).ShouldBeTrue($"run {run}: {a.Key} and {b.Key} overlap");
                }
            var used = regions.Sum(r => r.Size * r.Size) + (layout.FreeCells * CharacterImage.Cell * CharacterImage.Cell) + layout.FreeSmallCells * CharacterImage.SmallCell * CharacterImage.SmallCell;
            used.ShouldBe(CharacterImage.Side * CharacterImage.Side, $"run {run}: every texel is a region or counted as free");
            var again = CharacterParts.Layout(items.ToList());
            again.Regions.ShouldBe(layout.Regions, $"run {run}: the same items give the same page");
            (again.FreeCells, again.FreeSmallCells).ShouldBe((layout.FreeCells, layout.FreeSmallCells), $"run {run}");
        }
    }

    [Fact]
    public void The_cell_rule_takes_a_small_cell_up_to_the_surface_limit()
    {
        CharacterImage.CellFor(0.05).ShouldBe(CharacterImage.SmallCell, "a pair of glasses");
        CharacterImage.CellFor(CharacterImage.SmallPieceArea).ShouldBe(CharacterImage.SmallCell, "at the limit");
        CharacterImage.CellFor(CharacterImage.SmallPieceArea + 0.01).ShouldBe(CharacterImage.Cell);
        CharacterImage.CellFor(3.0).ShouldBe(CharacterImage.Cell, "the giant calculator");
        // A 64 cell at the limit still gives about 57 texels per cell of surface (THEMES §7).
        (CharacterImage.SmallCell / Math.Sqrt(CharacterImage.SmallPieceArea)).ShouldBeInRange(56, 58);

        // A unit square at twice the scale on one axis: 2 square cells.
        var file = GltfFile.FromJson("{\"asset\":{\"version\":\"2.0\"}}", Array.Empty<byte>());
        var positions = file.AddFloatAccessor(new float[] { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0 }, "VEC3", minMax: true);
        var indices = ModelBuilder.Accessor(file, new ushort[] { 0, 1, 2, 0, 2, 3 }.SelectMany(BitConverter.GetBytes).ToArray(), 5123, 6, "SCALAR", 34963);
        file.Array("meshes").Add(new JsonObject { ["name"] = ModelFacts.Lod0, ["primitives"] = new JsonArray(new JsonObject { ["attributes"] = new JsonObject { ["POSITION"] = positions }, ["indices"] = indices }) });
        file.Nodes.Add(new JsonObject { ["name"] = ModelFacts.Lod0, ["mesh"] = 0, ["scale"] = new JsonArray(2.0, 1.0, 1.0) });
        CharacterImage.SurfaceArea(file).ShouldBe(2.0, 1e-6);
    }

    [Fact]
    public void A_rigid_part_gets_a_far_mesh_of_at_most_a_third_of_its_triangles_with_its_colours_and_its_place()
    {
        // A rigid piece as default's hairstyles are: a vertex-coloured mesh on a node with an offset (a 12 x 12 grid, 288 triangles).
        var file = GltfFile.FromJson("{\"asset\":{\"version\":\"2.0\"}}", Array.Empty<byte>());
        const int side = 13;
        var positions = new List<Vector3>();
        for (var y = 0; y < side; y++) for (var x = 0; x < side; x++) positions.Add(new Vector3(x / 12f, y / 12f, MathF.Sin(x * 0.5f) * 0.1f));
        var triangles = new List<int>();
        for (var y = 0; y < side - 1; y++)
            for (var x = 0; x < side - 1; x++)
            {
                var at = y * side + x;
                triangles.AddRange(new[] { at, at + 1, at + side, at + 1, at + side + 1, at + side });
            }
        var colors = positions.SelectMany(p => new byte[] { (byte)(p.X * 255), 40, 200, 255 }).ToArray();
        var attributes = new JsonObject
        {
            ["POSITION"] = file.AddFloatAccessor(ModelBuilder.Flat(positions.ToArray()), "VEC3", minMax: true),
            ["NORMAL"] = file.AddFloatAccessor(ModelBuilder.Flat(positions.Select(_ => Vector3.UnitZ).ToArray()), "VEC3"),
            ["TEXCOORD_0"] = file.AddFloatAccessor(positions.SelectMany(_ => new[] { 0.06f, 0.06f }).ToArray(), "VEC2"),
            ["COLOR_0"] = ModelBuilder.Accessor(file, colors, 5121, positions.Count, "VEC4", 34962),
        };
        file.Array("accessors")[attributes["COLOR_0"]!.GetValue<int>()]!["normalized"] = true;
        var indices = ModelBuilder.Accessor(file, triangles.SelectMany(i => BitConverter.GetBytes((ushort)i)).ToArray(), 5123, triangles.Count, "SCALAR", 34963);
        file.Array("materials").Add(new JsonObject { ["name"] = "m" });
        file.Array("meshes").Add(new JsonObject { ["name"] = ModelFacts.Lod0, ["primitives"] = new JsonArray(new JsonObject { ["attributes"] = attributes, ["indices"] = indices, ["material"] = 0 }) });
        file.Nodes.Add(new JsonObject { ["name"] = ModelFacts.Lod0, ["mesh"] = 0, ["translation"] = new JsonArray(0, 0.3, 0.05) });
        file.Json["scenes"] = new JsonArray(new JsonObject { ["nodes"] = new JsonArray(0) });

        CharacterImage.AddFar(file);
        var facts = ModelFacts.Of(GltfFile.FromGlb(file.ToGlb()));

        facts.Body0!.Triangles.ShouldBe(288);
        facts.Body1.ShouldNotBeNull("a far mesh beside the near one");
        facts.Body1!.Triangles.ShouldBeInRange(1, 288 / CharacterImage.FarDivisor);
        var farNode = file.Nodes.OfType<JsonObject>().Single(n => n["name"]!.GetValue<string>() == ModelFacts.Lod1);
        farNode["translation"]!.ToJsonString().ShouldBe(new JsonArray(0, 0.3, 0.05).ToJsonString(), "where the near mesh sits on its bone");
        file.Json["scenes"]![0]!["nodes"]!.AsArray().Select(n => n!.GetValue<int>()).ShouldContain(file.Nodes.IndexOf(farNode));
        var far = file.Json["meshes"]![1]!["primitives"]![0]!;
        far["material"]!.GetValue<int>().ShouldBe(0);
        var farColors = file.ReadFloats(far["attributes"]!["COLOR_0"]!.GetValue<int>());
        farColors.Where((_, i) => i % 4 == 2).ShouldAllBe(b => Math.Abs(b - 200 / 255f) < 1e-3, "colours come from the nearest near vertex");
        file.ReadFloats(far["attributes"]!["TEXCOORD_0"]!.GetValue<int>()).ShouldAllBe(u => Math.Abs(u - 0.06f) < 1e-5);

        CharacterImage.AddFar(file);
        file.Json["meshes"]!.AsArray().Count.ShouldBe(2, "a part that has a far mesh keeps it");
    }
}
