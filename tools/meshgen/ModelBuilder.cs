using System.Numerics;
using System.Text.Json.Nodes;
using Game.Content.Themes;

namespace Game.MeshGen;

/// <summary>A bone of the rig a model is bound to, as the theme's animation library has it: its name, its parent among these bones and its local rest pose.</summary>
public sealed record RigBone(string Name, int Parent, JsonObject LocalPose, Matrix4x4 World);

/// <summary>
/// Turns a generated model into one that meets the theme contract (docs/THEMES.md §1, §1.12): one mesh named <c>Body_LOD0</c>, faced to -Z, scaled to the card's
/// height with its origin on the ground under it, one unlit material (<c>KHR_materials_unlit</c>) with the base colour image only, at the card's texture size, outline
/// directions as <c>TANGENT</c>, and, for a living model, the whole mesh bound to one bone of its existing rig under an <c>Armature</c> node (D-1035: "no auto-rig,
/// whole mesh bound to body"). Deterministic: the same input gives the same bytes.
/// </summary>
public static class ModelBuilder
{
    private const int ArrayBuffer = 34962;
    private const int ElementArrayBuffer = 34963;
    private const int UnsignedByte = 5121;
    private const int UnsignedShort = 5123;
    private const int UnsignedInt = 5125;
    private const int Triangles = 4;
    private const int LinearMipmapLinear = 9987;
    private const int Linear = 9729;
    private const int Repeat = 10497;

    /// <summary>Texels of colour pushed out past the edge of each painted island, so the smaller image and its mipmaps do not pull in the empty background at seams.</summary>
    private const int DilatePasses = 4;

    /// <summary>The generated geometry, merged into one list in the file's world space.</summary>
    public sealed record Source(Vector3[] Positions, Vector3[] Normals, Vector2[] Uvs, int[] Indices, Picture Texture, string TextureNote);

    /// <summary>Reads every triangle primitive of <paramref name="file"/>. One material and one base colour image are required; the image must be a PNG.</summary>
    public static Source Read(GltfFile file, Func<byte[]?> fallbackTexture)
    {
        var world = file.WorldMatrices();
        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var indices = new List<int>();
        var materials = new HashSet<int>();
        for (var n = 0; n < file.Nodes.Count; n++)
        {
            if (file.Nodes[n]?["mesh"] is not { } meshIndex || file.Json["meshes"]?[meshIndex.GetValue<int>()]?["primitives"] is not JsonArray primitives) continue;
            var normalMatrix = Matrix4x4.Invert(world[n], out var inverse) ? Matrix4x4.Transpose(inverse) : world[n];
            foreach (var primitive in primitives.OfType<JsonObject>())
            {
                if ((primitive["mode"]?.GetValue<int>() ?? Triangles) != Triangles) throw new MeshGenException("the generated model has a primitive that is not triangles");
                var attributes = primitive["attributes"] as JsonObject ?? throw new MeshGenException("a primitive without attributes");
                var p = file.ReadFloats(attributes["POSITION"]?.GetValue<int>() ?? throw new MeshGenException("a primitive without positions"));
                var uv = attributes["TEXCOORD_0"]?.GetValue<int>() is { } uvAccessor ? file.ReadFloats(uvAccessor)
                    : throw new MeshGenException("the generated model has no texture coordinates");
                var nr = attributes["NORMAL"]?.GetValue<int>() is { } na ? file.ReadFloats(na) : null;
                var start = positions.Count;
                var count = p.Length / 3;
                for (var i = 0; i < count; i++)
                {
                    positions.Add(Vector3.Transform(new Vector3(p[i * 3], p[i * 3 + 1], p[i * 3 + 2]), world[n]));
                    normals.Add(nr is null ? Vector3.Zero : Vector3.Normalize(Vector3.TransformNormal(new Vector3(nr[i * 3], nr[i * 3 + 1], nr[i * 3 + 2]), normalMatrix)));
                    uvs.Add(new Vector2(uv[i * 2], uv[i * 2 + 1]));
                }
                if (primitive["indices"]?.GetValue<int>() is { } ia)
                    indices.AddRange(file.ReadFloats(ia).Select(f => start + (int)f));
                else
                    indices.AddRange(Enumerable.Range(start, count));
                materials.Add(primitive["material"]?.GetValue<int>() ?? -1);
            }
        }
        if (positions.Count == 0 || indices.Count < 3) throw new MeshGenException("the generated model has no triangles");
        if (materials.Count != 1 || materials.Single() < 0) throw new MeshGenException($"the generated model has {materials.Count} materials; one textured material is needed");
        if (normals.All(v => v == Vector3.Zero)) FlatNormals(positions, indices, normals);

        var material = file.Json["materials"]![materials.Single()];
        var textureIndex = material?["pbrMetallicRoughness"]?["baseColorTexture"]?["index"]?.GetValue<int>();
        var imageIndex = textureIndex is { } t ? file.Json["textures"]?[t]?["source"]?.GetValue<int>() : null;
        var embedded = imageIndex is { } im ? file.ImageBytes(im) : null;
        byte[]? png = null;
        string note;
        if (embedded is not null && Png.Is(embedded)) { png = embedded; note = "the base colour image embedded in the model"; }
        else
        {
            png = fallbackTexture();
            note = "the base colour image downloaded beside the model (the embedded one is " + (embedded is null ? "missing" : "not a PNG") + ")";
            if (png is null || !Png.Is(png)) throw new MeshGenException("the generated model's base colour image is not a PNG and no PNG was found beside it");
        }
        return new Source(positions.ToArray(), normals.ToArray(), uvs.ToArray(), indices.ToArray(), Png.Read(png), note);
    }

    private static void FlatNormals(List<Vector3> positions, List<int> indices, List<Vector3> normals)
    {
        var sum = new Vector3[positions.Count];
        for (var i = 0; i + 2 < indices.Count; i += 3)
        {
            var face = Vector3.Cross(positions[indices[i + 1]] - positions[indices[i]], positions[indices[i + 2]] - positions[indices[i]]);
            sum[indices[i]] += face; sum[indices[i + 1]] += face; sum[indices[i + 2]] += face;
        }
        for (var i = 0; i < normals.Count; i++) normals[i] = sum[i] == Vector3.Zero ? Vector3.UnitY : Vector3.Normalize(sum[i]);
    }

    /// <summary>The turn about +Y that makes a model facing <paramref name="facing"/> face -Z.</summary>
    public static float Turn(string facing) => facing switch
    {
        "-z" => 0,
        "+z" => MathF.PI,
        "+x" => MathF.PI / 2,
        "-x" => -MathF.PI / 2,
        _ => throw new MeshGenException($"unknown facing '{facing}'"),
    };

    /// <summary>The bones of the first skin of an animation library, in joint order, with their rest poses.</summary>
    public static IReadOnlyList<RigBone> RigOf(GltfFile library)
    {
        if (library.Json["skins"] is not JsonArray skins || skins.Count == 0 || skins[0]?["joints"] is not JsonArray joints)
            throw new MeshGenException("the animation library has no skin, so its bones cannot be read");
        var parents = library.Parents();
        var world = library.WorldMatrices();
        var order = joints.Select(j => j!.GetValue<int>()).ToList();
        return order.Select(j =>
        {
            var node = library.Nodes[j]!.AsObject();
            var pose = new JsonObject();
            foreach (var field in new[] { "translation", "rotation", "scale" })
                if (node[field] is { } value) pose[field] = value.DeepClone();
            return new RigBone(library.NodeName(j), order.IndexOf(parents[j]), pose, world[j]);
        }).ToList();
    }

    /// <summary>The turn that makes the drawing's up (+Y) point along <paramref name="axis"/> in a bone's space.</summary>
    public static Matrix4x4 UpTo(string axis) => axis switch
    {
        "+y" => Matrix4x4.Identity,
        "-y" => Matrix4x4.CreateRotationX(MathF.PI),
        "-z" => Matrix4x4.CreateRotationX(-MathF.PI / 2),
        "+z" => Matrix4x4.CreateRotationX(MathF.PI / 2),
        "+x" => Matrix4x4.CreateRotationZ(-MathF.PI / 2),
        "-x" => Matrix4x4.CreateRotationZ(MathF.PI / 2),
        _ => throw new MeshGenException($"unknown axis '{axis}'"),
    };

    /// <summary>
    /// Where the generated vertices go: turned to face -Z and scaled to the card's height; a whole model with its origin on the ground under its middle, a worn
    /// piece placed in its bone's space (its grip at the bone, or its middle at <see cref="AssetSpec.Center"/>) with the drawing's up along <see cref="AssetSpec.Axis"/>.
    /// </summary>
    public static Matrix4x4 Placement(Vector3[] positions, AssetSpec spec)
    {
        var turn = Matrix4x4.CreateRotationY(Turn(spec.Facing));
        var turned = positions.Select(p => Vector3.Transform(p, turn)).ToArray();
        var min = turned.Aggregate(new Vector3(float.MaxValue), Vector3.Min);
        var max = turned.Aggregate(new Vector3(float.MinValue), Vector3.Max);
        var height = max.Y - min.Y;
        if (height <= 0) throw new MeshGenException("the generated model is flat (no height)");
        var scale = (float)spec.Height / height;
        var middle = (min + max) / 2;
        if (!spec.Worn)
            return turn * Matrix4x4.CreateTranslation(-middle.X, -min.Y, -middle.Z) * Matrix4x4.CreateScale(scale);
        var anchor = spec.Grip is { } grip ? new Vector3(middle.X, min.Y + (float)grip * height, middle.Z) : middle;
        var at = spec.Center is { Count: 3 } c ? new Vector3((float)c[0], (float)c[1], (float)c[2]) : Vector3.Zero;
        return turn * Matrix4x4.CreateTranslation(-anchor) * Matrix4x4.CreateScale(scale) * UpTo(spec.Axis) * Matrix4x4.CreateTranslation(at);
    }

    /// <summary>Builds the theme's model. <paramref name="rig"/> is null for a static prop or a worn piece.</summary>
    public static byte[] Build(Source source, AssetSpec spec, IReadOnlyList<RigBone>? rig)
    {
        var place = Placement(source.Positions, spec);
        var positions = source.Positions.Select(p => Vector3.Transform(p, place)).ToArray();
        var normals = source.Normals.Select(n => Vector3.Normalize(Vector3.TransformNormal(n, place))).ToArray();

        var file = GltfFile.FromJson("{\"asset\":{\"version\":\"2.0\",\"generator\":\"tools/meshgen (T-1036)\"}}", Array.Empty<byte>());
        var json = file.Json;
        var nodes = file.Array("nodes");
        var sceneRoots = new JsonArray();
        int? skin = null;
        var bindIndex = -1;
        if (rig is not null)
        {
            var bind = rig.Select((b, i) => (b, i)).FirstOrDefault(x => x.b.Name == spec.BindBone);
            if (bind.b is null) throw new MeshGenException($"the rig has no bone '{spec.BindBone}' (it has {string.Join(", ", rig.Select(b => b.Name))})");
            bindIndex = bind.i;

            // Armature, then the bones in the library's order, so a bone's index is its joint index plus one.
            nodes.Add(new JsonObject { ["name"] = ModelFacts.ArmatureName, ["children"] = new JsonArray(rig.Select((b, i) => (b, i)).Where(x => x.b.Parent < 0).Select(x => (JsonNode)(x.i + 1)).ToArray()) });
            for (var i = 0; i < rig.Count; i++)
            {
                var node = (JsonObject)rig[i].LocalPose.DeepClone();
                node["name"] = rig[i].Name;
                var children = rig.Select((b, j) => (b, j)).Where(x => x.b.Parent == i).Select(x => (JsonNode)(x.j + 1)).ToArray();
                if (children.Length > 0) node["children"] = new JsonArray(children);
                var ordered = new JsonObject { ["name"] = node["name"]!.DeepClone() };
                foreach (var (name, value) in node.Where(p => p.Key != "name")) ordered[name] = value!.DeepClone();
                nodes.Add(ordered);
            }
            var inverse = new float[rig.Count * 16];
            for (var i = 0; i < rig.Count; i++)
            {
                if (!Matrix4x4.Invert(rig[i].World, out var m)) throw new MeshGenException($"bone {rig[i].Name} cannot be inverted");
                // System.Numerics is row-vector, so its fields in order are glTF's column-major matrix.
                new[] { m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44 }.CopyTo(inverse, i * 16);
            }
            var ibmBytes = new byte[inverse.Length * 4];
            Buffer.BlockCopy(inverse, 0, ibmBytes, 0, ibmBytes.Length);
            var ibm = Accessor(file, ibmBytes, 5126, rig.Count, "MAT4", null);
            file.Array("skins").Add(new JsonObject
            {
                ["name"] = "Skin",
                ["inverseBindMatrices"] = ibm,
                ["joints"] = new JsonArray(Enumerable.Range(1, rig.Count).Select(j => (JsonNode)j).ToArray()),
                ["skeleton"] = 1,
            });
            skin = 0;
            sceneRoots.Add(0);
        }

        var texture = Resample(source.Texture, source.Uvs, source.Indices, spec.Texture);
        var image = file.AddView(Png.Write(texture));
        file.Array("images").Add(new JsonObject { ["bufferView"] = image, ["mimeType"] = "image/png" });
        file.Array("samplers").Add(new JsonObject { ["magFilter"] = Linear, ["minFilter"] = LinearMipmapLinear, ["wrapS"] = Repeat, ["wrapT"] = Repeat });
        file.Array("textures").Add(new JsonObject { ["sampler"] = 0, ["source"] = 0 });
        file.Array("materials").Add(new JsonObject
        {
            ["name"] = "Painted",
            ["pbrMetallicRoughness"] = new JsonObject { ["baseColorTexture"] = new JsonObject { ["index"] = 0 }, ["metallicFactor"] = 0, ["roughnessFactor"] = 1 },
            ["extensions"] = new JsonObject { ["KHR_materials_unlit"] = new JsonObject() },
        });
        json["extensionsUsed"] = new JsonArray("KHR_materials_unlit");

        void AddMesh(string name, Vector3[] p, Vector3[] n, Vector2[] uv, int[] indices)
        {
            var attributes = new JsonObject
            {
                ["POSITION"] = file.AddFloatAccessor(Flat(p), "VEC3", minMax: true),
                ["NORMAL"] = file.AddFloatAccessor(Flat(n), "VEC3"),
                ["TANGENT"] = file.AddFloatAccessor(OutlineDirections(p, n), "VEC4"),
                ["TEXCOORD_0"] = file.AddFloatAccessor(uv.SelectMany(u => new[] { u.X, u.Y }).ToArray(), "VEC2"),
            };
            if (skin is not null)
            {
                var joints = new byte[p.Length * 4];
                var weights = new float[p.Length * 4];
                for (var v = 0; v < p.Length; v++) { joints[v * 4] = (byte)bindIndex; weights[v * 4] = 1; }
                attributes["JOINTS_0"] = Accessor(file, joints, UnsignedByte, p.Length, "VEC4", ArrayBuffer);
                attributes["WEIGHTS_0"] = file.AddFloatAccessor(weights, "VEC4");
            }
            var index = p.Length < ushort.MaxValue
                ? Accessor(file, indices.SelectMany(i => BitConverter.GetBytes((ushort)i)).ToArray(), UnsignedShort, indices.Length, "SCALAR", ElementArrayBuffer)
                : Accessor(file, indices.SelectMany(i => BitConverter.GetBytes((uint)i)).ToArray(), UnsignedInt, indices.Length, "SCALAR", ElementArrayBuffer);
            var meshes = file.Array("meshes");
            meshes.Add(new JsonObject
            {
                ["name"] = name,
                ["primitives"] = new JsonArray(new JsonObject { ["attributes"] = attributes, ["indices"] = index, ["material"] = 0, ["mode"] = Triangles }),
            });
            var body = new JsonObject { ["name"] = name, ["mesh"] = meshes.Count - 1 };
            if (skin is { } s) body["skin"] = s;
            nodes.Add(body);
            sceneRoots.Add(nodes.Count - 1);
        }

        AddMesh(ModelFacts.Lod0, positions, normals, source.Uvs, source.Indices);
        if (spec.Lod1 is { } far)
        {
            var lod = Simplify(positions, normals, source.Uvs, source.Indices, far);
            AddMesh(ModelFacts.Lod1, lod.Positions, lod.Normals, lod.Uvs, lod.Indices);
        }
        json["scenes"] = new JsonArray(new JsonObject { ["name"] = spec.Key, ["nodes"] = sceneRoots });
        json["scene"] = 0;
        return file.ToGlb();
    }

    /// <summary>A cheaper copy of a mesh.</summary>
    public sealed record Reduced(Vector3[] Positions, Vector3[] Normals, Vector2[] Uvs, int[] Indices);

    /// <summary>
    /// The far mesh (THEMES §1.2, <c>Body_LOD1</c>): vertex clustering on a grid, separately for each texture island (vertices joined by triangles), so a merged
    /// vertex never takes its texture from another island; the finest grid that gives at most <paramref name="target"/> triangles. Each merged vertex is the
    /// average of its cluster. Deterministic. Seams between islands may open by a little at a distance, where only the far mesh is drawn.
    /// </summary>
    public static Reduced Simplify(Vector3[] positions, Vector3[] normals, Vector2[] uvs, int[] indices, int target)
    {
        var parent = Enumerable.Range(0, positions.Length).ToArray();
        int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            var a = Find(indices[i]);
            parent[Find(indices[i + 1])] = a;
            parent[Find(indices[i + 2])] = a;
        }
        var island = Enumerable.Range(0, positions.Length).Select(Find).ToArray();
        var min = positions.Aggregate(new Vector3(float.MaxValue), Vector3.Min);
        var max = positions.Aggregate(new Vector3(float.MinValue), Vector3.Max);
        var extent = Math.Max(1e-6f, Math.Max(max.X - min.X, Math.Max(max.Y - min.Y, max.Z - min.Z)));

        Reduced? best = null;
        int low = 2, high = 1024;
        while (low <= high)
        {
            var cells = (low + high) / 2;
            var reduced = Cluster(cells);
            if (reduced.Indices.Length / 3 <= target) { best = reduced; low = cells + 1; }
            else high = cells - 1;
        }
        return best ?? Cluster(2);

        Reduced Cluster(int cells)
        {
            var size = extent / cells;
            var clusterOf = new int[positions.Length];
            var keys = new Dictionary<(int, int, int, int), int>();
            var sumP = new List<Vector3>();
            var sumN = new List<Vector3>();
            var sumUv = new List<Vector2>();
            var count = new List<int>();
            for (var v = 0; v < positions.Length; v++)
            {
                var c = (positions[v] - min) / size;
                var key = (island[v], (int)c.X, (int)c.Y, (int)c.Z);
                if (!keys.TryGetValue(key, out var id))
                {
                    id = keys[key] = sumP.Count;
                    sumP.Add(Vector3.Zero); sumN.Add(Vector3.Zero); sumUv.Add(Vector2.Zero); count.Add(0);
                }
                clusterOf[v] = id;
                sumP[id] += positions[v]; sumN[id] += normals[v]; sumUv[id] += uvs[v]; count[id]++;
            }
            var faces = new HashSet<(int, int, int)>();
            var result = new List<int>();
            for (var i = 0; i + 2 < indices.Length; i += 3)
            {
                int a = clusterOf[indices[i]], b = clusterOf[indices[i + 1]], c = clusterOf[indices[i + 2]];
                if (a == b || b == c || a == c) continue;
                // One copy of a face whatever its winding start.
                var key = a < b && a < c ? (a, b, c) : b < c ? (b, c, a) : (c, a, b);
                if (!faces.Add(key)) continue;
                result.Add(a); result.Add(b); result.Add(c);
            }
            // Only the clusters a face still uses, renumbered in order.
            var used = new Dictionary<int, int>();
            var p = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>();
            var remapped = result.Select(id =>
            {
                if (!used.TryGetValue(id, out var at))
                {
                    at = used[id] = p.Count;
                    p.Add(sumP[id] / count[id]);
                    n.Add(sumN[id] == Vector3.Zero ? Vector3.UnitY : Vector3.Normalize(sumN[id]));
                    uv.Add(sumUv[id] / count[id]);
                }
                return at;
            }).ToArray();
            return new Reduced(p.ToArray(), n.ToArray(), uv.ToArray(), remapped);
        }
    }

    internal static float[] Flat(Vector3[] v) => v.SelectMany(x => new[] { x.X, x.Y, x.Z }).ToArray();

    internal static int Accessor(GltfFile file, byte[] data, int component, int count, string type, int? target)
    {
        var accessors = file.Array("accessors");
        accessors.Add(new JsonObject { ["bufferView"] = file.AddView(data, target), ["componentType"] = component, ["count"] = count, ["type"] = type });
        return accessors.Count - 1;
    }

    /// <summary>The outline direction of each vertex: the normal averaged over every vertex at the same place, so the client's outline hull stays closed at seams (THEMES §1.2).</summary>
    internal static float[] OutlineDirections(Vector3[] positions, Vector3[] normals)
    {
        var sums = new Dictionary<(int, int, int), Vector3>();
        (int, int, int) At(Vector3 p) => ((int)MathF.Round(p.X * 10000), (int)MathF.Round(p.Y * 10000), (int)MathF.Round(p.Z * 10000));
        for (var i = 0; i < positions.Length; i++) sums[At(positions[i])] = sums.GetValueOrDefault(At(positions[i])) + normals[i];
        var result = new float[positions.Length * 4];
        for (var i = 0; i < positions.Length; i++)
        {
            var d = sums[At(positions[i])];
            d = d == Vector3.Zero ? normals[i] : Vector3.Normalize(d);
            result[i * 4] = d.X; result[i * 4 + 1] = d.Y; result[i * 4 + 2] = d.Z; result[i * 4 + 3] = 1;
        }
        return result;
    }

    /// <summary>
    /// The texture at <paramref name="size"/> x <paramref name="size"/>: each new texel the average of the painted source texels under it (texels outside every UV
    /// triangle are the generator's empty background and are left out), then the islands' colours pushed a few texels outward so seams do not darken.
    /// </summary>
    public static Picture Resample(Picture source, Vector2[] uvs, int[] indices, int size)
    {
        var painted = new bool[source.Width * source.Height];
        for (var i = 0; i + 2 < indices.Length; i += 3)
            Fill(painted, source.Width, source.Height, uvs[indices[i]], uvs[indices[i + 1]], uvs[indices[i + 2]]);

        var result = new Picture(size, size);
        var known = new bool[size * size];
        var sx = (double)source.Width / size;
        var sy = (double)source.Height / size;
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                int x0 = (int)(x * sx), x1 = Math.Max(x0 + 1, (int)((x + 1) * sx)), y0 = (int)(y * sy), y1 = Math.Max(y0 + 1, (int)((y + 1) * sy));
                long r = 0, g = 0, b = 0, a = 0, n = 0;
                for (var v = y0; v < y1; v++)
                    for (var u = x0; u < x1; u++)
                    {
                        if (!painted[v * source.Width + u]) continue;
                        var o = (v * source.Width + u) * 4;
                        r += source.Rgba[o]; g += source.Rgba[o + 1]; b += source.Rgba[o + 2]; a += source.Rgba[o + 3]; n++;
                    }
                if (n == 0) continue;
                var d = (y * size + x) * 4;
                result.Rgba[d] = (byte)((r + n / 2) / n); result.Rgba[d + 1] = (byte)((g + n / 2) / n); result.Rgba[d + 2] = (byte)((b + n / 2) / n); result.Rgba[d + 3] = (byte)((a + n / 2) / n);
                known[y * size + x] = true;
            }
        for (var pass = 0; pass < DilatePasses; pass++) Dilate(result, known);
        // The image is opaque: the material is opaque (THEMES §1.1), and an alpha channel would only cost bytes.
        for (var i = 0; i < size * size; i++)
        {
            if (!known[i]) { result.Rgba[i * 4] = result.Rgba[i * 4 + 1] = result.Rgba[i * 4 + 2] = 0; }
            result.Rgba[i * 4 + 3] = 255;
        }
        return result;
    }

    private static void Dilate(Picture picture, bool[] known)
    {
        var size = picture.Width;
        var grown = new List<(int Index, byte R, byte G, byte B, byte A)>();
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                if (known[y * size + x]) continue;
                int r = 0, g = 0, b = 0, a = 0, n = 0;
                for (var dy = -1; dy <= 1; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= size || ny >= size || !known[ny * size + nx]) continue;
                        var o = (ny * size + nx) * 4;
                        r += picture.Rgba[o]; g += picture.Rgba[o + 1]; b += picture.Rgba[o + 2]; a += picture.Rgba[o + 3]; n++;
                    }
                if (n > 0) grown.Add((y * size + x, (byte)(r / n), (byte)(g / n), (byte)(b / n), (byte)(a / n)));
            }
        foreach (var (i, r, g, b, a) in grown)
        {
            picture.Rgba[i * 4] = r; picture.Rgba[i * 4 + 1] = g; picture.Rgba[i * 4 + 2] = b; picture.Rgba[i * 4 + 3] = a;
            known[i] = true;
        }
    }

    /// <summary>Marks the texels whose centres lie in the UV triangle (glTF UV: 0,0 is the image's top left corner).</summary>
    private static void Fill(bool[] mask, int width, int height, Vector2 a, Vector2 b, Vector2 c)
    {
        Vector2 P(Vector2 uv) => new(uv.X * width, uv.Y * height);
        var (p0, p1, p2) = (P(a), P(b), P(c));
        var area = Edge(p0, p1, p2);
        if (MathF.Abs(area) < 1e-9f) return;
        var minX = Math.Max(0, (int)MathF.Floor(MathF.Min(p0.X, MathF.Min(p1.X, p2.X))));
        var maxX = Math.Min(width - 1, (int)MathF.Ceiling(MathF.Max(p0.X, MathF.Max(p1.X, p2.X))));
        var minY = Math.Max(0, (int)MathF.Floor(MathF.Min(p0.Y, MathF.Min(p1.Y, p2.Y))));
        var maxY = Math.Min(height - 1, (int)MathF.Ceiling(MathF.Max(p0.Y, MathF.Max(p1.Y, p2.Y))));
        for (var y = minY; y <= maxY; y++)
            for (var x = minX; x <= maxX; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                float w0 = Edge(p1, p2, p) / area, w1 = Edge(p2, p0, p) / area, w2 = Edge(p0, p1, p) / area;
                // A small margin keeps texels on a shared edge from being lost to rounding.
                if (w0 >= -0.01f && w1 >= -0.01f && w2 >= -0.01f) mask[y * width + x] = true;
            }
    }

    private static float Edge(Vector2 a, Vector2 b, Vector2 p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);
}
