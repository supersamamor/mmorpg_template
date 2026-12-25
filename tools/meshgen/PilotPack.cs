using System.Numerics;
using System.Text.Json.Nodes;
using Game.Content.Themes;

namespace Game.MeshGen;

/// <summary>
/// T-1098: the pilot's generated player parts on the character image (docs/THEMES.md §7, "The T-1098 pilot"): the bodies on 256 x 256 regions and the hairstyles
/// on 128 cells, taken from the end of the page so the worn pieces keep their cells; the over-layer shells (<see cref="ShellSpec"/>) made from the bodies; and an
/// empty face (the generated body has its face painted on). All of it under <see cref="Folder"/>, with manifest keys of their own: no content names them, so the
/// game keeps drawing the placeholders until a manifest swap (or the owner's decision) points the appearance keys at them.
/// </summary>
public static class PilotPack
{
    public const string Folder = ThemeContract.CharacterFolder + "/pilot/";

    /// <summary>A body's region on the character image: a 2 x 2 block of cells (the 1024 image, ARCHITECTURE §9, has room for a few).</summary>
    public const int BodySide = 256;

    /// <summary>The face part a generated body is shown with: its face is painted on the body, so the face part draws nothing a player could see.</summary>
    public const string NoFaceKey = "model.char.pilot_face_none";

    public const string NoFaceFile = Folder + "pilot_face_none.glb";

    /// <summary>True for a key of the pilot (its parts, shells and the empty face).</summary>
    public static bool IsPilot(string key) => key.StartsWith("model.char.pilot_", StringComparison.Ordinal)
        || key.StartsWith("model.outfit.pilot_", StringComparison.Ordinal) || key.StartsWith("model.equip.pilot_", StringComparison.Ordinal);

    /// <summary>The generated pilot parts in the theme (records of <c>char</c> assets): bodies first, then hairstyles, each by key.</summary>
    public static List<AssetSpec> Parts(AssetList list, IEnumerable<ModelRecord> records) =>
        records.Select(r => list.Assets.FirstOrDefault(a => a.Key == r.Key)).OfType<AssetSpec>().Where(s => s.Kind == AssetSpec.CharKind)
            .OrderBy(s => s.Body ? 0 : 1).ThenBy(s => s.Key, StringComparer.Ordinal).ToList();

    /// <summary>Where everything goes: the worn pieces in cell order from cell 1, the pilot parts from the end of the page (a body on an aligned 2 x 2 block).</summary>
    public sealed record Placement(IReadOnlyList<(int X, int Y)> Pieces, IReadOnlyList<(AssetSpec Spec, CharacterImage.Region Region)> Pilot);

    public static Placement Layout(int pieces, IReadOnlyList<AssetSpec> pilot)
    {
        const int per = CharacterImage.Side / CharacterImage.Cell;
        var taken = new bool[per * per];
        taken[CharacterImage.WhiteCell] = true;
        var regions = new List<(AssetSpec, CharacterImage.Region)>();
        foreach (var spec in pilot)
        {
            var span = spec.Body ? BodySide / CharacterImage.Cell : 1;
            var placed = false;
            for (var row = per - span; row >= 0 && !placed; row -= span)
                for (var column = per - span; column >= 0 && !placed; column -= span)
                {
                    var cells = Enumerable.Range(0, span).SelectMany(dy => Enumerable.Range(0, span).Select(dx => (row + dy) * per + column + dx)).ToList();
                    if (cells.Any(c => taken[c])) continue;
                    foreach (var c in cells) taken[c] = true;
                    regions.Add((spec, new CharacterImage.Region(spec.Key, column * CharacterImage.Cell, row * CharacterImage.Cell, span * CharacterImage.Cell)));
                    placed = true;
                }
            if (!placed) throw new MeshGenException($"{spec.Key}: no room left on the {CharacterImage.Side}x{CharacterImage.Side} character image");
        }
        var free = Enumerable.Range(0, per * per).Where(c => !taken[c]).ToList();
        if (pieces > free.Count)
            throw new MeshGenException($"{pieces} worn pieces do not fit the {CharacterImage.Side}x{CharacterImage.Side} character image at {CharacterImage.Cell}x{CharacterImage.Cell} a piece ({free.Count} cells left{(pilot.Count > 0 ? " beside the T-1098 pilot's parts" : "")})");
        return new Placement(free.Take(pieces).Select(CharacterImage.CellAt).ToList(), regions);
    }

    /// <summary>The far mesh of a body as arrays (positions, normals, joints, weights, triangles).</summary>
    private sealed record Mesh(Vector3[] Positions, Vector3[] Normals, byte[] Joints, float[] Weights, int[] Indices, byte[]? Colors);

    private static Mesh Read(GltfFile file, string name)
    {
        var mesh = (file.Json["meshes"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(m => m["name"]?.GetValue<string>() == name)
            ?? throw new MeshGenException($"the body has no mesh {name}");
        var primitive = (JsonObject)(mesh["primitives"] as JsonArray)![0]!;
        var a = (JsonObject)primitive["attributes"]!;
        var p = file.ReadFloats(a["POSITION"]!.GetValue<int>());
        var n = file.ReadFloats(a["NORMAL"]!.GetValue<int>());
        var j = file.ReadFloats(a["JOINTS_0"]!.GetValue<int>());
        var w = file.ReadFloats(a["WEIGHTS_0"]!.GetValue<int>());
        var count = p.Length / 3;
        return new Mesh(
            Enumerable.Range(0, count).Select(i => new Vector3(p[i * 3], p[i * 3 + 1], p[i * 3 + 2])).ToArray(),
            Enumerable.Range(0, count).Select(i => new Vector3(n[i * 3], n[i * 3 + 1], n[i * 3 + 2])).ToArray(),
            j.Select(x => (byte)x).ToArray(), w, file.ReadFloats(primitive["indices"]!.GetValue<int>()).Select(x => (int)x).ToArray(),
            a["COLOR_0"]?.GetValue<int>() is { } c ? file.ReadFloats(c).Select(x => (byte)MathF.Round(x * 255)).ToArray() : null);
    }

    /// <summary>
    /// An over-layer shell from a generated body (<see cref="ShellSpec"/>): the body's near mesh where a triangle's main bone is one the shell covers, it reaches above
    /// <see cref="ShellSpec.Above"/> and its body paint is one of <see cref="ShellSpec.Roles"/> (the shirt's cloth, say, so a polo keeps short sleeves); welded by
    /// place into one piece, reduced to at most <see cref="ShellSpec.Triangles"/> by vertex clustering, and pushed out along its averaged normals by
    /// <see cref="ShellSpec.Offset"/>. Each shell vertex takes the bones and weights of the nearest body vertex (closest-vertex transfer), so it bends with the body.
    /// Painted by vertex colour per bone; every texture coordinate on the white cell. Skinned to the body's rig, with the body's bones and bind matrices.
    /// </summary>
    public static byte[] Shell(GltfFile body, ShellSpec shell, Vector2 white)
    {
        var mesh = Read(body, ModelFacts.Lod0);
        var boneNames = (body.Json["skins"]![0]!["joints"] as JsonArray)!.Select(j => body.NodeName(j!.GetValue<int>())).ToList();
        foreach (var bone in shell.Paint.Keys)
            if (!boneNames.Contains(bone)) throw new MeshGenException($"{shell.Key}: the body has no bone {bone} ({string.Join(", ", boneNames)})");
        int Main(int v) => mesh.Joints[v * 4 + Enumerable.Range(0, 4).OrderByDescending(k => mesh.Weights[v * 4 + k]).First()];
        var roleOf = RoleColors();
        var picked = new List<int>();
        for (var t = 0; t < mesh.Indices.Length; t += 3)
        {
            var corners = new[] { mesh.Indices[t], mesh.Indices[t + 1], mesh.Indices[t + 2] };
            var main = corners.Select(v => boneNames[Main(v)]).GroupBy(b => b).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).First().Key;
            if (!shell.Paint.ContainsKey(main) || corners.All(v => mesh.Positions[v].Y <= shell.Above)) continue;
            if (shell.Roles.Count > 0)
            {
                var role = mesh.Colors is null ? PaintSpec.Keep : roleOf(mesh.Colors, corners[0]);
                if (!shell.Roles.Contains(role)) continue;
            }
            picked.AddRange(corners);
        }
        if (picked.Count == 0) throw new MeshGenException($"{shell.Key}: no triangle of the body is on the bones and paint it covers");

        // Welded by place (the body's texture seams split vertices), so the shell is one piece and pushes out without cracks.
        var weld = new Dictionary<(int, int, int), int>();
        var welded = new List<Vector3>();
        var normalSums = new List<Vector3>();
        var source = new List<int>();
        var tris = new List<int>();
        foreach (var v in picked)
        {
            var key = ((int)MathF.Round(mesh.Positions[v].X * 10000), (int)MathF.Round(mesh.Positions[v].Y * 10000), (int)MathF.Round(mesh.Positions[v].Z * 10000));
            if (!weld.TryGetValue(key, out var at)) { at = welded.Count; weld[key] = at; welded.Add(mesh.Positions[v]); normalSums.Add(Vector3.Zero); source.Add(v); }
            tris.Add(at);
        }
        for (var t = 0; t < tris.Count; t += 3)
        {
            var face = Vector3.Cross(welded[tris[t + 1]] - welded[tris[t]], welded[tris[t + 2]] - welded[tris[t]]);
            for (var k = 0; k < 3; k++) normalSums[tris[t + k]] += face;
        }
        var basePositions = welded.ToArray();
        var baseNormals = normalSums.Select((n, i) => n == Vector3.Zero ? mesh.Normals[source[i]] : Vector3.Normalize(n)).ToArray();
        var indices = tris.ToArray();
        var positions = basePositions;
        var normals = baseNormals;
        if (indices.Length / 3 > shell.Triangles)
        {
            var reduced = ModelBuilder.Simplify(basePositions, baseNormals, new Vector2[basePositions.Length], indices, shell.Triangles);
            (positions, normals, indices) = (reduced.Positions, reduced.Normals.Select(n => n == Vector3.Zero ? Vector3.UnitY : Vector3.Normalize(n)).ToArray(), reduced.Indices);
        }
        // Closest-vertex transfer: each shell vertex follows the bones of the nearest body vertex.
        var nearest = positions.Select(p => HumanoidBinder.Nearest(mesh.Positions, p)).ToArray();
        var offset = (float)shell.Offset;
        positions = positions.Select((p, i) => p + normals[i] * offset).ToArray();
        var joints = nearest.SelectMany(v => mesh.Joints.Skip(v * 4).Take(4)).ToArray();
        var weights = nearest.SelectMany(v => mesh.Weights.Skip(v * 4).Take(4)).ToArray();
        var colors = nearest.SelectMany(v => Linear(shell.Paint.TryGetValue(boneNames[Main(v)], out var c) ? c : shell.Paint.Values.First())).ToArray();

        // The body's rig, copied: its Armature and bone nodes and its skin (bind matrices) as they are.
        var file = GltfFile.FromJson("{\"asset\":{\"version\":\"2.0\",\"generator\":\"tools/meshgen (T-1098 PilotPack)\"}}", Array.Empty<byte>());
        var nodes = file.Array("nodes");
        foreach (var node in body.Nodes.Take(boneNames.Count + 1)) nodes.Add(node!.DeepClone());
        var ibm = body.ReadFloats(body.Json["skins"]![0]!["inverseBindMatrices"]!.GetValue<int>());
        file.Array("skins").Add(new JsonObject
        {
            ["name"] = "Skin",
            ["inverseBindMatrices"] = file.AddFloatAccessor(ibm, "MAT4"),
            ["joints"] = body.Json["skins"]![0]!["joints"]!.DeepClone(),
            ["skeleton"] = body.Json["skins"]![0]!["skeleton"]?.DeepClone(),
        });
        var attributes = new JsonObject
        {
            ["POSITION"] = file.AddFloatAccessor(ModelBuilder.Flat(positions), "VEC3", minMax: true),
            ["NORMAL"] = file.AddFloatAccessor(ModelBuilder.Flat(normals), "VEC3"),
            ["TANGENT"] = file.AddFloatAccessor(ModelBuilder.OutlineDirections(positions, normals), "VEC4"),
            ["TEXCOORD_0"] = file.AddFloatAccessor(Enumerable.Repeat(new[] { white.X, white.Y }, positions.Length).SelectMany(x => x).ToArray(), "VEC2"),
            ["COLOR_0"] = ModelBuilder.Accessor(file, colors, 5121, positions.Length, "VEC4", 34962),
            ["JOINTS_0"] = ModelBuilder.Accessor(file, joints, 5121, positions.Length, "VEC4", 34962),
            ["WEIGHTS_0"] = file.AddFloatAccessor(weights, "VEC4"),
        };
        file.Array("accessors")[attributes["COLOR_0"]!.GetValue<int>()]!["normalized"] = true;
        var triangles = ModelBuilder.Accessor(file, indices.SelectMany(i => BitConverter.GetBytes((ushort)i)).ToArray(), 5123, indices.Length, "SCALAR", 34963);
        file.Array("materials").Add(new JsonObject { ["name"] = "character" });
        file.Array("meshes").Add(new JsonObject { ["name"] = ModelFacts.Lod0, ["primitives"] = new JsonArray(new JsonObject { ["attributes"] = attributes, ["indices"] = triangles, ["material"] = 0, ["mode"] = 4 }) });
        nodes.Add(new JsonObject { ["name"] = ModelFacts.Lod0, ["mesh"] = 0, ["skin"] = 0 });
        file.Json["scenes"] = new JsonArray(new JsonObject { ["name"] = shell.Key, ["nodes"] = new JsonArray(0, nodes.Count - 1) });
        file.Json["scene"] = 0;
        return file.ToGlb();
    }

    /// <summary>
    /// The empty face: one triangle a hundredth of a cell across at the head bone (inside the head), skinned to it with the body's own rig, copied (the face slot
    /// of appearance.yaml must name a model; the generated body's face is painted on it).
    /// </summary>
    public static byte[] NoFace(GltfFile body, Vector2 white)
    {
        var joints = (body.Json["skins"]![0]!["joints"] as JsonArray)!.Select(j => j!.GetValue<int>()).ToList();
        var head = joints.FindIndex(j => body.NodeName(j) == "head");
        if (head < 0) throw new MeshGenException("the body has no head bone for the empty face");
        var ibm = body.ReadFloats(body.Json["skins"]![0]!["inverseBindMatrices"]!.GetValue<int>());
        // The head bone's place at bind: the inverse of its inverse bind matrix (no turn at the head).
        var at = new Vector3(-ibm[head * 16 + 12], -ibm[head * 16 + 13], -ibm[head * 16 + 14]);
        var file = GltfFile.FromJson("{\"asset\":{\"version\":\"2.0\",\"generator\":\"tools/meshgen (T-1098 PilotPack)\"}}", Array.Empty<byte>());
        var nodes = file.Array("nodes");
        foreach (var node in body.Nodes.Take(joints.Count + 1)) nodes.Add(node!.DeepClone());
        file.Array("skins").Add(new JsonObject
        {
            ["name"] = "Skin",
            ["inverseBindMatrices"] = file.AddFloatAccessor(ibm, "MAT4"),
            ["joints"] = body.Json["skins"]![0]!["joints"]!.DeepClone(),
            ["skeleton"] = body.Json["skins"]![0]!["skeleton"]?.DeepClone(),
        });
        var p = new[] { at, at + new Vector3(0.01f, 0, 0), at + new Vector3(0, 0.01f, 0) };
        var n = new[] { -Vector3.UnitZ, -Vector3.UnitZ, -Vector3.UnitZ };
        var j4 = new byte[] { (byte)head, 0, 0, 0, (byte)head, 0, 0, 0, (byte)head, 0, 0, 0 };
        var attributes = new JsonObject
        {
            ["POSITION"] = file.AddFloatAccessor(ModelBuilder.Flat(p), "VEC3", minMax: true),
            ["NORMAL"] = file.AddFloatAccessor(ModelBuilder.Flat(n), "VEC3"),
            ["TANGENT"] = file.AddFloatAccessor(ModelBuilder.OutlineDirections(p, n), "VEC4"),
            ["TEXCOORD_0"] = file.AddFloatAccessor(new[] { white.X, white.Y, white.X, white.Y, white.X, white.Y }, "VEC2"),
            ["JOINTS_0"] = ModelBuilder.Accessor(file, j4, 5121, 3, "VEC4", 34962),
            ["WEIGHTS_0"] = file.AddFloatAccessor(new float[] { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0 }, "VEC4"),
        };
        var tris = ModelBuilder.Accessor(file, new byte[] { 0, 0, 1, 0, 2, 0 }, 5123, 3, "SCALAR", 34963);
        file.Array("materials").Add(new JsonObject { ["name"] = "character" });
        file.Array("meshes").Add(new JsonObject { ["name"] = ModelFacts.Lod0, ["primitives"] = new JsonArray(new JsonObject { ["attributes"] = attributes, ["indices"] = tris, ["material"] = 0, ["mode"] = 4 }) });
        nodes.Add(new JsonObject { ["name"] = ModelFacts.Lod0, ["mesh"] = 0, ["skin"] = 0 });
        file.Json["scenes"] = new JsonArray(new JsonObject { ["name"] = NoFaceKey, ["nodes"] = new JsonArray(0, nodes.Count - 1) });
        file.Json["scene"] = 0;
        return file.ToGlb();
    }

    /// <summary>The paint role of a body vertex from its colour (<see cref="HumanoidBinder.Paint"/>): the contract's skin or cloth paint, else keep.</summary>
    private static Func<byte[], int, string> RoleColors()
    {
        var skin = Linear(Game.Shared.Vocabulary.AppearancePaint.Skin[0]);
        var cloth = Linear(Game.Shared.Vocabulary.AppearancePaint.Cloth[0]);
        static bool Near(byte[] colors, int v, byte[] paint) => Enumerable.Range(0, 3).All(c => Math.Abs(colors[v * 4 + c] - paint[c]) <= 2);
        return (colors, v) => Near(colors, v, skin) ? Game.Shared.Vocabulary.AppearanceColorRoles.Skin : Near(colors, v, cloth) ? Game.Shared.Vocabulary.AppearanceColorRoles.Cloth : PaintSpec.Keep;
    }

    /// <summary>An sRGB paint colour as linear <c>COLOR_0</c> bytes, as the placeholders store theirs.</summary>
    private static byte[] Linear(string hex)
    {
        static byte Channel(string hex, int at)
        {
            var s = int.Parse(hex.AsSpan(at, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture) / 255f;
            return (byte)MathF.Round((s <= 0.04045f ? s / 12.92f : MathF.Pow((s + 0.055f) / 1.055f, 2.4f)) * 255);
        }
        return new[] { Channel(hex, 1), Channel(hex, 3), Channel(hex, 5), (byte)255 };
    }
}
