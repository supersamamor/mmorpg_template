using System.Numerics;
using System.Text.Json.Nodes;
using Game.Content.Themes;

namespace Game.MeshGen;

/// <summary>
/// T-1098: binds a body the service rigged (its own skeleton, <c>meshyrig</c>) to the theme's humanoid rig (THEMES 1.3), so the theme's own clips (idle, walk,
/// attack, hit, die, cast, sit) play on it unchanged. Not a retarget of clips: the clips stay the library's, and the mesh is re-bound.
/// <list type="number">
/// <item>The rigged mesh is posed as it was rigged (each vertex by its skin), turned to face -Z, scaled to the card's height with its origin on the ground.</item>
/// <item>Each vertex's weights on the service's bones are added up on the humanoid bone each maps to (<see cref="ServiceSettings.RigBones"/>); the four largest
/// are kept and normalised. A service bone the map does not name is an error.</item>
/// <item>Each humanoid bone is put where its <b>anchor</b> is (the first of its service bones whose parent maps to another humanoid bone: the shoulder for an arm,
/// the hip for a leg), except the root, which stays where the library has it (the clips move it to absolute heights), and the head, which is put and scaled
/// so <see cref="AssetSpec.HeadBox"/> (the head the head pieces are placed for) becomes the generated head's box (it never turns, so its place only matters for
/// head pieces).</item>
/// <item>The rest pose has no turns, as the library's: an arm hangs straight down from its shoulder. A limb generated at an angle (the A-pose's arms) is bound
/// turned along its own direction (the anchor to the next bone's anchor, or to its farthest service joint), so at rest and in every clip it hangs and swings
/// as the library's straight limb does; its children inherit the turn.</item>
/// </list>
/// Deterministic: the same input gives the same bytes.
/// </summary>
public static class HumanoidBinder
{
    /// <summary>The bound model and what the binding noticed (limbs turned, bones without a vertex).</summary>
    public sealed record Result(byte[] Glb, IReadOnlyList<string> Notes);

    /// <summary>The largest number of bones a vertex follows (glTF <c>JOINTS_0</c>).</summary>
    private const int Influences = 4;

    /// <summary>A limb counts as generated at an angle when its direction is at least this far (degrees) from straight down; below it, it is bound as it is.</summary>
    private const float TurnDegrees = 2f;

    /// <summary>The mesh as the service rigged it: positions, normals and texture coordinates in its own space, its triangles, and each vertex's bones and weights.</summary>
    public sealed record Skinned(Vector3[] Positions, Vector3[] Normals, Vector2[] Uvs, int[] Indices, int[][] Joints, float[][] Weights, string[] JointNames,
        Matrix4x4[] SkinMatrices, Vector3[] JointPositions, int[] JointParents, Picture? Texture);

    public static Result Bind(GltfFile rigged, Picture texture, AssetSpec spec, IReadOnlyList<RigBone> rig, IReadOnlyDictionary<string, string> boneMap)
    {
        var source = Read(rigged);
        return Bind(source, source.Texture ?? texture, spec, rig, boneMap);
    }

    /// <summary>Reads the skinned primitives of the rigged file (one skin), with the skin's matrices at the file's rest pose.</summary>
    public static Skinned Read(GltfFile file)
    {
        var world = file.WorldMatrices();
        var parents = file.Parents();
        int? skinIndex = null;
        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var indices = new List<int>();
        var joints = new List<int[]>();
        var weights = new List<float[]>();
        var materials = new HashSet<int>();
        for (var n = 0; n < file.Nodes.Count; n++)
        {
            if (file.Nodes[n]?["mesh"] is not { } meshIndex || file.Nodes[n]?["skin"] is not { } skinNode) continue;
            if (skinIndex is { } known && known != skinNode.GetValue<int>()) throw new MeshGenException("the rigged model has more than one skin");
            skinIndex = skinNode.GetValue<int>();
            foreach (var primitive in (file.Json["meshes"]![meshIndex.GetValue<int>()]!["primitives"] as JsonArray)!.OfType<JsonObject>())
            {
                if ((primitive["mode"]?.GetValue<int>() ?? 4) != 4) throw new MeshGenException("the rigged model has a primitive that is not triangles");
                var a = primitive["attributes"] as JsonObject ?? throw new MeshGenException("a primitive without attributes");
                int Need(string name) => a[name]?.GetValue<int>() ?? throw new MeshGenException($"the rigged model's mesh has no {name}");
                var p = file.ReadFloats(Need("POSITION"));
                var uv = file.ReadFloats(Need("TEXCOORD_0"));
                var j = file.ReadFloats(Need("JOINTS_0"));
                var w = file.ReadFloats(Need("WEIGHTS_0"));
                var nr = a["NORMAL"]?.GetValue<int>() is { } na ? file.ReadFloats(na) : null;
                var start = positions.Count;
                var count = p.Length / 3;
                for (var i = 0; i < count; i++)
                {
                    positions.Add(new Vector3(p[i * 3], p[i * 3 + 1], p[i * 3 + 2]));
                    normals.Add(nr is null ? Vector3.Zero : new Vector3(nr[i * 3], nr[i * 3 + 1], nr[i * 3 + 2]));
                    uvs.Add(new Vector2(uv[i * 2], uv[i * 2 + 1]));
                    joints.Add(new[] { (int)j[i * 4], (int)j[i * 4 + 1], (int)j[i * 4 + 2], (int)j[i * 4 + 3] });
                    weights.Add(new[] { w[i * 4], w[i * 4 + 1], w[i * 4 + 2], w[i * 4 + 3] });
                }
                if (primitive["indices"]?.GetValue<int>() is { } ia) indices.AddRange(file.ReadFloats(ia).Select(f => start + (int)f));
                else indices.AddRange(Enumerable.Range(start, count));
                materials.Add(primitive["material"]?.GetValue<int>() ?? -1);
            }
        }
        if (skinIndex is null || positions.Count == 0) throw new MeshGenException("the rigged model has no skinned mesh");
        if (materials.Count != 1) throw new MeshGenException($"the rigged model has {materials.Count} materials; one is expected");
        var skin = file.Json["skins"]![skinIndex.Value]!;
        var jointNodes = (skin["joints"] as JsonArray)!.Select(x => x!.GetValue<int>()).ToArray();
        var ibm = skin["inverseBindMatrices"]?.GetValue<int>() is { } m ? file.ReadFloats(m) : null;
        var skinMatrices = new Matrix4x4[jointNodes.Length];
        for (var i = 0; i < jointNodes.Length; i++)
        {
            var inverse = ibm is null ? Matrix4x4.Identity : new Matrix4x4(
                ibm[i * 16], ibm[i * 16 + 1], ibm[i * 16 + 2], ibm[i * 16 + 3], ibm[i * 16 + 4], ibm[i * 16 + 5], ibm[i * 16 + 6], ibm[i * 16 + 7],
                ibm[i * 16 + 8], ibm[i * 16 + 9], ibm[i * 16 + 10], ibm[i * 16 + 11], ibm[i * 16 + 12], ibm[i * 16 + 13], ibm[i * 16 + 14], ibm[i * 16 + 15]);
            // Row vectors (System.Numerics): first the inverse bind, then the joint's world matrix.
            skinMatrices[i] = inverse * world[jointNodes[i]];
        }
        var jointParents = jointNodes.Select(node => Array.IndexOf(jointNodes, parents[node])).ToArray();

        Picture? texture = null;
        var material = file.Json["materials"]![materials.Single()];
        if (material?["pbrMetallicRoughness"]?["baseColorTexture"]?["index"]?.GetValue<int>() is { } t
            && file.Json["textures"]?[t]?["source"]?.GetValue<int>() is { } image && file.ImageBytes(image) is { } png && Png.Is(png))
            texture = Png.Read(png);
        return new Skinned(positions.ToArray(), normals.ToArray(), uvs.ToArray(), indices.ToArray(), joints.ToArray(), weights.ToArray(),
            jointNodes.Select(file.NodeName).ToArray(), skinMatrices, jointNodes.Select(node => world[node].Translation).ToArray(), jointParents, texture);
    }

    public static Result Bind(Skinned source, Picture texture, AssetSpec spec, IReadOnlyList<RigBone> rig, IReadOnlyDictionary<string, string> boneMap)
    {
        var notes = new List<string>();
        var unmapped = source.JointNames.Where(n => !boneMap.ContainsKey(n)).ToList();
        if (unmapped.Count > 0) throw new MeshGenException($"the service's bones {string.Join(", ", unmapped)} are not in rig_bones (it has {string.Join(", ", source.JointNames)})");
        var gameIndex = rig.Select((b, i) => (b.Name, i)).ToDictionary(x => x.Name, x => x.i, StringComparer.Ordinal);
        foreach (var (from, to) in boneMap)
            if (!gameIndex.ContainsKey(to)) throw new MeshGenException($"rig_bones maps {from} to {to}, which the rig does not have ({string.Join(", ", rig.Select(b => b.Name))})");
        var mapped = source.JointNames.Select(n => gameIndex[boneMap[n]]).ToArray();

        // 1. Posed as rigged, then faced, scaled and stood on the ground.
        var posed = new Vector3[source.Positions.Length];
        var posedNormals = new Vector3[source.Positions.Length];
        for (var v = 0; v < posed.Length; v++)
        {
            var m = new Matrix4x4();
            var total = 0f;
            for (var k = 0; k < Influences; k++)
            {
                var w = source.Weights[v][k];
                if (w <= 0) continue;
                m += source.SkinMatrices[source.Joints[v][k]] * w;
                total += w;
            }
            if (total <= 0) throw new MeshGenException($"vertex {v} of the rigged model has no weight");
            m *= 1 / total;
            posed[v] = Vector3.Transform(source.Positions[v], m);
            posedNormals[v] = Vector3.TransformNormal(source.Normals[v], m);
        }
        var place = ModelBuilder.Placement(posed, spec);
        var positions = posed.Select(p => Vector3.Transform(p, place)).ToArray();
        var normals = posedNormals.Select(n => n == Vector3.Zero ? Vector3.UnitY : Vector3.Normalize(Vector3.TransformNormal(n, place))).ToArray();
        var serviceJoints = source.JointPositions.Select(p => Vector3.Transform(p, place)).ToArray();

        // 2. Weights summed onto the humanoid bones.
        var joints = new byte[positions.Length * Influences];
        var weights = new float[positions.Length * Influences];
        var used = new bool[rig.Count];
        for (var v = 0; v < positions.Length; v++)
        {
            var sums = new SortedDictionary<int, float>();
            for (var k = 0; k < Influences; k++)
                if (source.Weights[v][k] > 0) sums[mapped[source.Joints[v][k]]] = sums.GetValueOrDefault(mapped[source.Joints[v][k]]) + source.Weights[v][k];
            var top = sums.OrderByDescending(p => p.Value).ThenBy(p => p.Key).Take(Influences).ToList();
            var total = top.Sum(p => p.Value);
            for (var k = 0; k < top.Count; k++)
            {
                joints[v * Influences + k] = (byte)top[k].Key;
                weights[v * Influences + k] = top[k].Value / total;
                used[top[k].Key] = true;
            }
        }
        foreach (var bone in rig.Where((_, i) => !used[i])) notes.Add($"no vertex follows {bone.Name}");

        // 3. Where each humanoid bone is (world, at rest), and the turn each is bound with.
        var anchors = new Vector3?[rig.Count];
        var ends = new Vector3?[rig.Count];
        for (var j = 0; j < source.JointNames.Length; j++)
        {
            var g = mapped[j];
            var parent = source.JointParents[j];
            if (anchors[g] is null && (parent < 0 || mapped[parent] != g)) anchors[g] = serviceJoints[j];
        }
        for (var g = 0; g < rig.Count; g++)
        {
            // The farthest of its service joints from its anchor that has a child (a leg's ankle, not the toe, which points forward): where a limb without a
            // humanoid child ends.
            if (anchors[g] is not { } a) continue;
            var inner = Enumerable.Range(0, source.JointNames.Length).Where(j => mapped[j] == g && source.JointParents.Contains(j)).ToList();
            var own = (inner.Count > 0 ? inner : Enumerable.Range(0, source.JointNames.Length).Where(j => mapped[j] == g).ToList())
                .Select(j => serviceJoints[j]).OrderByDescending(p => (p - a).LengthSquared()).ToList();
            if (own.Count > 0 && own[0] != a) ends[g] = own[0];
        }
        var world = new Vector3[rig.Count];
        var turns = new Quaternion[rig.Count];
        var restWorld = new Vector3[rig.Count];
        var root = rig.Select((b, i) => (b, i)).First(x => x.b.Parent < 0).i;
        for (var g = 0; g < rig.Count; g++)
        {
            if (g == root) world[g] = rig[g].World.Translation;
            else if (anchors[g] is { } a) world[g] = a;
            else throw new MeshGenException($"no service bone maps to {rig[g].Name}");
        }
        const float HeadSlice = 0.025f;
        var headScale = Vector3.One;
        var headIndex = gameIndex.GetValueOrDefault("head", -1);
        if (spec.HeadBox is { } box && gameIndex.TryGetValue("head", out var head))
        {
            var headVertices = Enumerable.Range(0, positions.Length).Where(v => joints[v * Influences] == head && weights[v * Influences] >= 0.5f).Select(v => positions[v]).ToList();
            if (headVertices.Count > 0)
            {
                // The skull: from the height where the head is widest up to its top (a chin or a neck under it would stretch the box, and pieces sit on the skull).
                var widest = headVertices.GroupBy(p => MathF.Round(p.Y / HeadSlice)).OrderByDescending(slice => slice.Max(p => MathF.Abs(p.X))).First().Key * HeadSlice;
                headVertices = headVertices.Where(p => p.Y >= widest).ToList();
                var low = headVertices.Aggregate(new Vector3(float.MaxValue), Vector3.Min);
                var high = headVertices.Aggregate(new Vector3(float.MinValue), Vector3.Max);
                var placedMin = new Vector3((float)box.Min[0], (float)box.Min[1], (float)box.Min[2]);
                var placedMax = new Vector3((float)box.Max[0], (float)box.Max[1], (float)box.Max[2]);
                // One scale, the largest of the three, so the pieces keep their shape and close round the skull on every side; the skull's top meets the
                // box's top (a cap sits on it, not in it) and the two are centred across and front to back.
                var placed = placedMax - placedMin;
                var size = high - low;
                var fit = Round(Math.Max(size.X / placed.X, Math.Max(size.Y / placed.Y, size.Z / placed.Z)));
                headScale = new Vector3(fit);
                var middle = (low + high) / 2;
                var placedMiddle = (placedMin + placedMax) / 2;
                world[head] = new Vector3(middle.X - fit * placedMiddle.X, high.Y - fit * placedMax.Y, middle.Z - fit * placedMiddle.Z);
                notes.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "skull {0:0.00} wide, {1:0.00} high (widest to top), {2:0.00} deep; the head pieces are placed for {3:0.00} x {4:0.00} x {5:0.00}: the head bone is scaled {6:0.00} and put {7:0.00} under the top, so they close round it",
                    size.X, size.Y, size.Z, placed.X, placed.Y, placed.Z, fit, high.Y - world[head].Y));
            }
        }
        for (var g = 0; g < rig.Count; g++)
        {
            var parent = rig[g].Parent;
            if (parent >= 0 && turns[parent] != Quaternion.Identity && turns[parent] != default) { turns[g] = turns[parent]; continue; }
            turns[g] = Quaternion.Identity;
            if (g == root) continue;
            var child = Enumerable.Range(0, rig.Count).FirstOrDefault(c => rig[c].Parent == g && anchors[c] is not null, -1);
            // Measured between the service's joints (the head bone is moved for its pieces; its neck still points up).
            var end = child >= 0 ? anchors[child] : ends[g];
            if (end is not { } e || anchors[g] is not { } from) continue;
            var direction = Vector3.Normalize(e - from);
            var angle = MathF.Acos(Math.Clamp(Vector3.Dot(direction, -Vector3.UnitY), -1, 1)) * 180 / MathF.PI;
            if (angle >= 90 || angle < TurnDegrees) continue; // a bone that points up (the spine, the head) or is already straight
            turns[g] = FromTo(-Vector3.UnitY, direction);
            notes.Add($"{rig[g].Name} generated {angle:0} degrees from straight down: bound along its own direction, so at rest it hangs as the library's");
        }
        // Rest: no turns (as the library's); a child of a turned limb keeps its distance, straight down the limb.
        for (var g = 0; g < rig.Count; g++)
        {
            var parent = rig[g].Parent;
            if (parent < 0) restWorld[g] = world[g];
            else if (turns[parent] != Quaternion.Identity) restWorld[g] = restWorld[parent] + new Vector3(0, -(world[g] - world[parent]).Length(), 0);
            else restWorld[g] = restWorld[parent] + (world[g] - world[parent]);
        }

        // 4. The model: the rig's bones at their rest, bound with their turns where they were generated.
        var file = GltfFile.FromJson("{\"asset\":{\"version\":\"2.0\",\"generator\":\"tools/meshgen (T-1098 HumanoidBinder)\"}}", Array.Empty<byte>());
        var nodes = file.Array("nodes");
        nodes.Add(new JsonObject { ["name"] = ModelFacts.ArmatureName, ["children"] = new JsonArray(rig.Select((b, i) => (b, i)).Where(x => x.b.Parent < 0).Select(x => (JsonNode)(x.i + 1)).ToArray()) });
        for (var g = 0; g < rig.Count; g++)
        {
            var local = rig[g].Parent < 0 ? restWorld[g] : restWorld[g] - restWorld[rig[g].Parent];
            var node = new JsonObject { ["name"] = rig[g].Name, ["translation"] = new JsonArray(Round(local.X), Round(local.Y), Round(local.Z)) };
            if (g == headIndex && headScale != Vector3.One) node["scale"] = new JsonArray(headScale.X, headScale.Y, headScale.Z);
            var children = rig.Select((b, j) => (b, j)).Where(x => x.b.Parent == g).Select(x => (JsonNode)(x.j + 1)).ToArray();
            if (children.Length > 0) node["children"] = new JsonArray(children);
            nodes.Add(node);
        }
        var inverse = new float[rig.Count * 16];
        for (var g = 0; g < rig.Count; g++)
        {
            var bind = (g == headIndex ? Matrix4x4.CreateScale(headScale) : Matrix4x4.Identity) * Matrix4x4.CreateFromQuaternion(turns[g]) * Matrix4x4.CreateTranslation(world[g]);
            if (!Matrix4x4.Invert(bind, out var m)) throw new MeshGenException($"bone {rig[g].Name} cannot be inverted");
            new[] { m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44 }.CopyTo(inverse, g * 16);
        }
        var ibmBytes = new byte[inverse.Length * 4];
        Buffer.BlockCopy(inverse, 0, ibmBytes, 0, ibmBytes.Length);
        file.Array("skins").Add(new JsonObject
        {
            ["name"] = "Skin",
            ["inverseBindMatrices"] = ModelBuilder.Accessor(file, ibmBytes, 5126, rig.Count, "MAT4", null),
            ["joints"] = new JsonArray(Enumerable.Range(1, rig.Count).Select(j => (JsonNode)j).ToArray()),
            ["skeleton"] = 1,
        });
        var sceneRoots = new JsonArray(0);

        var picture = ModelBuilder.Resample(texture, source.Uvs, source.Indices, spec.Texture);
        var uvs = source.Uvs;
        var indices = source.Indices;
        byte[]? colors = null;
        if (spec.Paint.Count > 0)
        {
            var painted = Paint(picture, positions, normals, uvs, indices, joints, weights, spec.Paint);
            (positions, normals, uvs, indices, joints, weights, colors, picture) = painted.Mesh;
            notes.Add(painted.Note);
        }
        file.Array("images").Add(new JsonObject { ["bufferView"] = file.AddView(Png.Write(picture)), ["mimeType"] = "image/png" });
        file.Array("samplers").Add(new JsonObject { ["magFilter"] = 9729, ["minFilter"] = 9987, ["wrapS"] = 10497, ["wrapT"] = 10497 });
        file.Array("textures").Add(new JsonObject { ["sampler"] = 0, ["source"] = 0 });
        file.Array("materials").Add(new JsonObject
        {
            ["name"] = "Painted",
            ["pbrMetallicRoughness"] = new JsonObject { ["baseColorTexture"] = new JsonObject { ["index"] = 0 }, ["metallicFactor"] = 0, ["roughnessFactor"] = 1 },
            ["extensions"] = new JsonObject { ["KHR_materials_unlit"] = new JsonObject() },
        });
        file.Json["extensionsUsed"] = new JsonArray("KHR_materials_unlit");

        void AddMesh(string name, Vector3[] p, Vector3[] n, Vector2[] uv, int[] tris, byte[] j, float[] w, byte[]? c)
        {
            var attributes = new JsonObject
            {
                ["POSITION"] = file.AddFloatAccessor(ModelBuilder.Flat(p), "VEC3", minMax: true),
                ["NORMAL"] = file.AddFloatAccessor(ModelBuilder.Flat(n), "VEC3"),
                ["TANGENT"] = file.AddFloatAccessor(ModelBuilder.OutlineDirections(p, n), "VEC4"),
                ["TEXCOORD_0"] = file.AddFloatAccessor(uv.SelectMany(u => new[] { u.X, u.Y }).ToArray(), "VEC2"),
                ["JOINTS_0"] = ModelBuilder.Accessor(file, j, 5121, p.Length, "VEC4", 34962),
                ["WEIGHTS_0"] = file.AddFloatAccessor(w, "VEC4"),
            };
            if (c is not null)
            {
                attributes["COLOR_0"] = ModelBuilder.Accessor(file, c, 5121, p.Length, "VEC4", 34962);
                file.Array("accessors")[attributes["COLOR_0"]!.GetValue<int>()]!["normalized"] = true;
            }
            var index = p.Length < ushort.MaxValue
                ? ModelBuilder.Accessor(file, tris.SelectMany(i => BitConverter.GetBytes((ushort)i)).ToArray(), 5123, tris.Length, "SCALAR", 34963)
                : ModelBuilder.Accessor(file, tris.SelectMany(i => BitConverter.GetBytes((uint)i)).ToArray(), 5125, tris.Length, "SCALAR", 34963);
            file.Array("meshes").Add(new JsonObject
            {
                ["name"] = name,
                ["primitives"] = new JsonArray(new JsonObject { ["attributes"] = attributes, ["indices"] = index, ["material"] = 0, ["mode"] = 4 }),
            });
            nodes.Add(new JsonObject { ["name"] = name, ["mesh"] = file.Array("meshes").Count - 1, ["skin"] = 0 });
            sceneRoots.Add(nodes.Count - 1);
        }

        AddMesh(ModelFacts.Lod0, positions, normals, uvs, indices, joints, weights, colors);
        if (spec.Lod1 is { } far)
        {
            var lod = ModelBuilder.Simplify(positions, normals, uvs, indices, far);
            var fc = colors is null ? null : new byte[lod.Positions.Length * 4];
            // Each far vertex follows the bones of the nearest near vertex.
            var fj = new byte[lod.Positions.Length * Influences];
            var fw = new float[lod.Positions.Length * Influences];
            for (var v = 0; v < lod.Positions.Length; v++)
            {
                var nearest = Nearest(positions, lod.Positions[v]);
                Array.Copy(joints, nearest * Influences, fj, v * Influences, Influences);
                Array.Copy(weights, nearest * Influences, fw, v * Influences, Influences);
                if (fc is not null) Array.Copy(colors!, NearestOnIsland(positions, uvs, lod.Positions[v], lod.Uvs[v]) * 4, fc, v * 4, 4);
            }
            AddMesh(ModelFacts.Lod1, lod.Positions, lod.Normals, lod.Uvs, lod.Indices, fj, fw, fc);
        }
        file.Json["scenes"] = new JsonArray(new JsonObject { ["name"] = spec.Key, ["nodes"] = sceneRoots });
        file.Json["scene"] = 0;
        return new Result(file.ToGlb(), notes);
    }

    /// <summary>The painted mesh (<see cref="Paint"/>): vertices split where triangles of two roles meet, their colours, and the image with shading only under a role.</summary>
    public sealed record Painted((Vector3[] Positions, Vector3[] Normals, Vector2[] Uvs, int[] Indices, byte[] Joints, float[] Weights, byte[] Colors, Picture Picture) Mesh, string Note);

    /// <summary>
    /// The appearance colour roles on a generated body (THEMES 1.7, <see cref="AssetSpec.Paint"/>). Each triangle takes the role of the listed colour nearest the
    /// average of its texels; a vertex shared by triangles of two roles is split, so every triangle is one role. A triangle of <c>skin</c> or <c>cloth</c> gets the
    /// contract's paint for the role (<see cref="Game.Shared.Vocabulary.AppearancePaint"/>) as vertex colour, and its texels are divided by the role's brightest
    /// colour, so they keep only the painted shading and the client's skin tone or job colour shows through (a vertex colour multiplies the texture). <c>keep</c>
    /// triangles are white and keep their texels. Deterministic.
    /// </summary>
    public static Painted Paint(Picture picture, Vector3[] positions, Vector3[] normals, Vector2[] uvs, int[] indices, byte[] joints, float[] weights, IReadOnlyList<PaintSpec> paint)
    {
        var references = paint.Select(p => (Color: Hex(p.Color), p.Role)).ToList();
        var roles = new string[indices.Length / 3];
        var texelRole = new string?[picture.Width * picture.Height];
        for (var t = 0; t < roles.Length; t++)
        {
            var a = uvs[indices[t * 3]]; var b = uvs[indices[t * 3 + 1]]; var c = uvs[indices[t * 3 + 2]];
            var centre = (a + b + c) / 3;
            var sample = (Sample(picture, centre) + Sample(picture, (a + centre) / 2) + Sample(picture, (b + centre) / 2) + Sample(picture, (c + centre) / 2)) / 4;
            roles[t] = references.OrderBy(r => (r.Color - sample).LengthSquared()).First().Role;
            if (roles[t] != PaintSpec.Keep) Cover(picture, a, b, c, (x, y) => texelRole[y * picture.Width + x] = roles[t]);
        }

        // The role's brightest colour: the 95th percentile of each channel over its texels, so the shading of nearly every texel stays at or under 1.
        var output = new Picture(picture.Width, picture.Height);
        Array.Copy(picture.Rgba, output.Rgba, picture.Rgba.Length);
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var role in PaintSpec.Roles.Where(r => r != PaintSpec.Keep))
        {
            var texels = Enumerable.Range(0, texelRole.Length).Where(i => texelRole[i] == role).ToList();
            counts[role] = roles.Count(r => r == role);
            if (texels.Count == 0) continue;
            var top = new float[3];
            for (var ch = 0; ch < 3; ch++)
            {
                var values = texels.Select(i => (int)picture.Rgba[i * 4 + ch]).OrderBy(v => v).ToList();
                top[ch] = Math.Max(1, values[(int)((values.Count - 1) * 0.95)]);
            }
            foreach (var i in texels)
                for (var ch = 0; ch < 3; ch++) output.Rgba[i * 4 + ch] = (byte)Math.Min(255, (int)MathF.Round(picture.Rgba[i * 4 + ch] * 255f / top[ch]));
        }
        counts[PaintSpec.Keep] = roles.Count(r => r == PaintSpec.Keep);

        // Split: one vertex per (vertex, role).
        var map = new Dictionary<(int, string), int>();
        var order = new List<(int Vertex, string Role)>();
        var newIndices = new int[indices.Length];
        for (var i = 0; i < indices.Length; i++)
        {
            var key = (indices[i], roles[i / 3]);
            if (!map.TryGetValue(key, out var at)) { at = order.Count; map[key] = at; order.Add(key); }
            newIndices[i] = at;
        }
        var skin = Paint8(Game.Shared.Vocabulary.AppearancePaint.Skin[0]);
        var cloth = Paint8(Game.Shared.Vocabulary.AppearancePaint.Cloth[0]);
        var white = new byte[] { 255, 255, 255, 255 };
        var colors = new byte[order.Count * 4];
        var newJoints = new byte[order.Count * Influences];
        var newWeights = new float[order.Count * Influences];
        for (var n = 0; n < order.Count; n++)
        {
            var (v, role) = order[n];
            (role == Game.Shared.Vocabulary.AppearanceColorRoles.Skin ? skin : role == Game.Shared.Vocabulary.AppearanceColorRoles.Cloth ? cloth : white).CopyTo(colors, n * 4);
            Array.Copy(joints, v * Influences, newJoints, n * Influences, Influences);
            Array.Copy(weights, v * Influences, newWeights, n * Influences, Influences);
        }
        var note = $"paint: {string.Join(", ", counts.Select(c => $"{c.Value} triangles {c.Key}"))}; {order.Count - positions.Length} vertices split where roles meet";
        return new Painted((order.Select(o => positions[o.Vertex]).ToArray(), order.Select(o => normals[o.Vertex]).ToArray(), order.Select(o => uvs[o.Vertex]).ToArray(),
            newIndices, newJoints, newWeights, colors, output), note);
    }

    /// <summary>A paint colour as glTF <c>COLOR_0</c> bytes: linear, as the placeholders store theirs (THEMES 1.7: the sRGB value of the vertex colour).</summary>
    private static byte[] Paint8(string hex)
    {
        var srgb = Hex(hex) / 255f;
        static byte Linear(float s) => (byte)MathF.Round((s <= 0.04045f ? s / 12.92f : MathF.Pow((s + 0.055f) / 1.055f, 2.4f)) * 255);
        return new[] { Linear(srgb.X), Linear(srgb.Y), Linear(srgb.Z), (byte)255 };
    }

    private static Vector3 Hex(string hex) => new(
        int.Parse(hex.AsSpan(1, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture),
        int.Parse(hex.AsSpan(3, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture),
        int.Parse(hex.AsSpan(5, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture));

    private static Vector3 Sample(Picture picture, Vector2 uv)
    {
        var x = Math.Clamp((int)(uv.X * picture.Width), 0, picture.Width - 1);
        var y = Math.Clamp((int)(uv.Y * picture.Height), 0, picture.Height - 1);
        var o = (y * picture.Width + x) * 4;
        return new Vector3(picture.Rgba[o], picture.Rgba[o + 1], picture.Rgba[o + 2]);
    }

    /// <summary>Calls <paramref name="texel"/> for every texel whose centre is inside the triangle (in texture space), one texel around it included, so edges are covered.</summary>
    private static void Cover(Picture picture, Vector2 a, Vector2 b, Vector2 c, Action<int, int> texel)
    {
        var w = picture.Width; var h = picture.Height;
        Vector2 P(Vector2 uv) => new(uv.X * w, uv.Y * h);
        var (pa, pb, pc) = (P(a), P(b), P(c));
        var minX = Math.Max(0, (int)MathF.Floor(MathF.Min(pa.X, MathF.Min(pb.X, pc.X))) - 1);
        var maxX = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(pa.X, MathF.Max(pb.X, pc.X))) + 1);
        var minY = Math.Max(0, (int)MathF.Floor(MathF.Min(pa.Y, MathF.Min(pb.Y, pc.Y))) - 1);
        var maxY = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(pa.Y, MathF.Max(pb.Y, pc.Y))) + 1);
        var area = Edge(pa, pb, pc);
        if (MathF.Abs(area) < 1e-9f) return;
        for (var y = minY; y <= maxY; y++)
            for (var x = minX; x <= maxX; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                // Inside, or within one texel of an edge (barycentric with a margin in texels).
                float w0 = Edge(pb, pc, p) / area, w1 = Edge(pc, pa, p) / area, w2 = Edge(pa, pb, p) / area;
                var margin = 1.0f / MathF.Max(1, MathF.Sqrt(MathF.Abs(area)));
                if (w0 >= -margin && w1 >= -margin && w2 >= -margin) texel(x, y);
            }
    }

    private static float Edge(Vector2 a, Vector2 b, Vector2 p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);

    /// <summary>The near vertex nearest <paramref name="p"/> among those whose texture coordinates are nearest <paramref name="uv"/> (the same island, so the same role).</summary>
    private static int NearestOnIsland(Vector3[] positions, Vector2[] uvs, Vector3 p, Vector2 uv)
    {
        var best = 0;
        var score = float.MaxValue;
        for (var i = 0; i < positions.Length; i++)
        {
            var s = (uvs[i] - uv).LengthSquared() * 100 + (positions[i] - p).LengthSquared();
            if (s < score) { score = s; best = i; }
        }
        return best;
    }

    /// <summary>The index of the point of <paramref name="points"/> nearest to <paramref name="p"/> (the first of equals).</summary>
    public static int Nearest(Vector3[] points, Vector3 p)
    {
        var best = 0;
        var distance = float.MaxValue;
        for (var i = 0; i < points.Length; i++)
        {
            var d = (points[i] - p).LengthSquared();
            if (d < distance) { distance = d; best = i; }
        }
        return best;
    }

    /// <summary>The shortest turn that takes direction <paramref name="from"/> to <paramref name="to"/> (both unit length).</summary>
    public static Quaternion FromTo(Vector3 from, Vector3 to)
    {
        var axis = Vector3.Cross(from, to);
        var dot = Math.Clamp(Vector3.Dot(from, to), -1f, 1f);
        if (axis.LengthSquared() < 1e-12f) return dot > 0 ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI);
        return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Acos(dot));
    }

    private static float Round(float value) => MathF.Round(value, 5);
}
