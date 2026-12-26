using System.Text.Json.Nodes;
using Game.Content.Themes;
using Game.Shared.Definitions;
using Game.ThemeGen;

namespace Game.MeshGen;

/// <summary>
/// T-1089 (docs/THEMES.md 1.9 and 7): the theme's one character image and the character parts drawn on it, so a dressed character is one surface, one draw call.
/// <para>
/// The client merges a character's body, face, hair, outfit and worn pieces into one mesh, one surface per image (ARCHITECTURE §7.5); it builds no atlas on the
/// phone (THEMES 1.9 says why). So the generated worn pieces, each painted on an image of its own, are packed here once, on the desktop: each piece's texture is
/// scaled into a cell of one 1024 x 1024 image and its texture coordinates are moved into that cell. Every part names the image by a file <c>uri</c> instead of
/// embedding a copy, so the engine imports it once and all parts share one texture: one image in memory, and the files stay small.
/// </para>
/// <para>
/// The bodies, faces, hairstyles, outfit pieces and the gear that has no art yet are <c>default</c>'s placeholders: they are copied onto the same image (cell 0,
/// plain white, so their vertex colours show exactly as before) with the same material settings, or each would split the merge again. They stay placeholders
/// (<see cref="ThemeContract.CharacterPlaceholderFolder"/>: the asset plan does not count them as the game's art) until the hand-built bodies replace them.
/// </para>
/// Deterministic: the same inputs give the same bytes, so <c>meshgen check</c> compares the theme's files with a fresh pack exactly.
/// </summary>
public static class CharacterImage
{
    /// <summary>The image's side: the largest texture §9 allows a character.</summary>
    public const int Side = ThemeContract.MaxTextureSize;

    /// <summary>A big piece's cell. 1024 / 128 = 8 x 8 cells; the bodies take 3 x 3 blocks of them (<see cref="CharacterParts.BodySide"/>).</summary>
    public const int Cell = 128;

    /// <summary>
    /// T-1106: a small piece's cell, a quarter of a 128 cell (<see cref="SmallPerCell"/> to one). The white cell is one too, the first quarter of cell 0.
    /// </summary>
    public const int SmallCell = 64;

    /// <summary>Small cells in one 128 cell.</summary>
    public const int SmallPerCell = Cell / SmallCell * (Cell / SmallCell);

    /// <summary>
    /// T-1106, the cell rule: a rigid piece whose near mesh has at most this much surface, in square cells (world units) of its own space, takes a
    /// <see cref="SmallCell"/>; a larger one a <see cref="Cell"/>. Its texels spread over its surface, so a piece's sharpness is its cell's side over the square root
    /// of its surface: at this limit a 64 cell still gives 64 / sqrt(1.25), about 57 texels per cell of surface, against the about 90 pixels a cell is drawn at by the
    /// game camera on the 720p frame (134 on a 1080p phone): slightly soft up close, not seen at the game camera (THEMES §7). Every hairstyle and cap of today's head (0.87 to 1.03), glasses, masks, badges, daggers, knuckles, shields and most
    /// weapons (thin, 0.05 to 0.95) are under it; the big calculators, crates and cabinets (1.3 to 3) are over it. Chosen over the triangle count (a 74-triangle
    /// pair of glasses and a 306-triangle cap are both small, and a 465-triangle hammer has a fifth of the cap's surface) and over a declared size (measured, it
    /// cannot drift from the model). A head piece is drawn larger by the head bone's scale (T-1103); the rule measures the file as it is.
    /// </summary>
    public const double SmallPieceArea = 1.25;

    /// <summary>T-1106: the cell side a rigid piece of <paramref name="area"/> square cells of surface takes (<see cref="SmallPieceArea"/>).</summary>
    public static int CellFor(double area) => area <= SmallPieceArea ? SmallCell : Cell;

    /// <summary>T-1106: the surface of a part's near mesh (<see cref="ModelFacts.Lod0"/>, its node's scale applied), in square cells.</summary>
    public static double SurfaceArea(GltfFile file)
    {
        var node = file.Nodes.OfType<JsonObject>().FirstOrDefault(n => n["name"]?.GetValue<string>() == ModelFacts.Lod0 && n["mesh"] is not null)
            ?? throw new MeshGenException($"the part has no {ModelFacts.Lod0} mesh to measure");
        var scale = node["scale"] is JsonArray s ? new System.Numerics.Vector3((float)s[0]!.GetValue<double>(), (float)s[1]!.GetValue<double>(), (float)s[2]!.GetValue<double>()) : System.Numerics.Vector3.One;
        var mesh = (file.Json["meshes"] as JsonArray)![node["mesh"]!.GetValue<int>()]!;
        var area = 0.0;
        foreach (var primitive in (mesh["primitives"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
        {
            if (primitive["attributes"]?["POSITION"]?.GetValue<int>() is not { } at || primitive["indices"]?.GetValue<int>() is not { } ia) continue;
            var p = file.ReadFloats(at);
            var indices = file.ReadFloats(ia);
            System.Numerics.Vector3 V(float i) => new System.Numerics.Vector3(p[(int)i * 3], p[(int)i * 3 + 1], p[(int)i * 3 + 2]) * scale;
            for (var t = 0; t + 2 < indices.Length; t += 3)
            {
                var a = V(indices[t]);
                area += System.Numerics.Vector3.Cross(V(indices[t + 1]) - a, V(indices[t + 2]) - a).Length() / 2;
            }
        }
        return area;
    }

    /// <summary>Where the packed worn pieces go, inside the theme.</summary>
    public const string WornFolder = ThemeContract.CharacterFolder + "/worn/";

    /// <summary>The image as every part in <see cref="ThemeContract.CharacterFolder"/>'s sub-folders names it.</summary>
    public const string ImageUri = "../character.png";

    /// <summary>The 128 cell that holds the placeholders' white cell (its first <see cref="SmallCell"/> quarter): plain white, so vertex colours times the image are the vertex colours.</summary>
    public const int WhiteCell = 0;

    /// <summary>T-1106: the white cell itself, a small cell at the top left (the placeholders read one point, its middle).</summary>
    public static Region White => new("white", CellAt(WhiteCell).X, CellAt(WhiteCell).Y, SmallCell);

    /// <summary>The name of the one material every part has.</summary>
    private const string MaterialName = "character";

    /// <summary>glTF sampler: linear, with mipmaps; repeat (the default), the same on every part so the client's merge keys match.</summary>
    private const int Linear = 9729, LinearMipmapLinear = 9987;

    private const string Unlit = "KHR_materials_unlit";

    private const string DefaultTheme = "default";

    /// <summary>One packed piece: its key and its cell in the image, in pixels.</summary>
    public sealed record Region(string Key, int X, int Y, int Size);

    /// <summary>What a pack makes: the files (relative to the theme folder), the manifest entries, the regions and the placeholder keys copied.</summary>
    public sealed record Result(SortedDictionary<string, byte[]> Files, SortedDictionary<string, JsonObject> Entries, IReadOnlyList<Region> Regions, IReadOnlyList<string> Placeholders,
        CharacterParts.Placement Placement);

    /// <summary>
    /// The pieces to pack: generated worn pieces (records of <c>kind: equip</c>) whose key the content draws (default has a worn entry for it) and whose plan row
    /// is not planned ahead of its content (a job piece no job wears yet keeps its own image until it is switched on).
    /// </summary>
    public static List<AssetSpec> Pieces(AssetList list, IEnumerable<ModelRecord> records, JsonObject defaultManifest, AssetPlanDef? plan)
    {
        var planned = plan?.Assets.Where(r => r.PlannedFor is not null).Select(r => r.Key).ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>(StringComparer.Ordinal);
        return records.Select(r => list.Assets.FirstOrDefault(a => a.Key == r.Key)).OfType<AssetSpec>()
            .Where(s => s.Worn && s.Kind != AssetSpec.CharKind && !planned.Contains(s.Key) && defaultManifest[s.Key] is JsonObject entry && (entry["attach"] is not null || entry["skinned"] is not null))
            .OrderBy(s => s.Key, StringComparer.Ordinal).ToList();
    }

    /// <summary>True when the theme has a generated worn piece to pack (<see cref="Pieces"/>).</summary>
    public static bool HasPieces(string themesDir, string theme, AssetList list, AssetPlanDef? plan)
    {
        var manifest = Path.Combine(themesDir, DefaultTheme, "asset-manifest.json");
        return File.Exists(manifest) && Pieces(list, ThemeWriter.Load(Path.Combine(themesDir, theme)), JsonNode.Parse(File.ReadAllText(manifest))!.AsObject(), plan).Count > 0;
    }

    /// <summary>Packs the theme's character image from the files on disk (the theme's generated pieces and default's placeholders).</summary>
    public static Result Generate(string themesDir, string theme, AssetList list, AssetPlanDef? plan)
    {
        var themeDir = Path.Combine(themesDir, theme);
        var defaults = JsonNode.Parse(File.ReadAllText(Path.Combine(themesDir, DefaultTheme, "asset-manifest.json")))!.AsObject();
        var records = ThemeWriter.Load(themeDir);
        var pieces = Pieces(list, records, defaults, plan);
        var parts = CharacterParts.Parts(list, records);
        GltfFile Read(AssetSpec spec) => GltfFile.FromGlb(File.ReadAllBytes(Path.Combine(themeDir, spec.File.Replace('/', Path.DirectorySeparatorChar))), spec.Key);
        // T-1106: the worn pieces in key order, then the bodies and hairstyles; each rigid one on the cell its surface asks for.
        var all = pieces.Select(s => (Spec: s, Folder: WornFolder)).Concat(parts.Select(s => (Spec: s, Folder: CharacterParts.Folder)))
            .Select(p => (p.Spec, p.Folder, File: Read(p.Spec))).ToList();
        var layout = CharacterParts.Layout(all.Select(p => (p.Spec.Key, p.Spec.Body ? CharacterParts.BodySide : CellFor(SurfaceArea(p.File)))).ToList());

        var material = Settings(defaults, themesDir);
        var page = new Picture(Side, Side);
        Array.Fill(page.Rgba, (byte)255);
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var entries = new SortedDictionary<string, JsonObject>(StringComparer.Ordinal);
        var regions = new List<Region>();

        for (var i = 0; i < all.Count; i++)
        {
            var (spec, folder, file) = all[i];
            var region = layout.Regions[i];
            regions.Add(region);
            var texture = Png.Read(file.ImageBytes(0) ?? throw new MeshGenException($"{spec.Key}: {spec.File} has no embedded image to pack"));
            Blit(Scale(texture, region.Size), page, region.X, region.Y);
            MoveUvs(file, region);
            if (!spec.Body) AddFar(file);
            var name = folder + Path.GetFileName(spec.File);
            files[name] = Finish(file, material);
            var entry = spec.Body ? new JsonObject { ["file"] = name, ["rig"] = spec.Rig, ["anims"] = spec.Anims } : new JsonObject { ["file"] = name, ["attach"] = spec.Attach };
            if (!spec.Body && spec.HidesHair) entry["hides_hair"] = true;
            entries[spec.Key] = entry;
        }

        var packed = all.Select(p => p.Spec.Key).ToHashSet(StringComparer.Ordinal);
        var placeholders = new List<string>();
        var white = White;
        var point = new[] { (white.X + white.Size / 2f) / Side, (white.Y + white.Size / 2f) / Side };
        foreach (var (key, node) in defaults)
        {
            if (packed.Contains(key) || node is not JsonObject entry || !TexturedTheme.PartPrefixes.Any(p => key.StartsWith(p, StringComparison.Ordinal))) continue;
            if (entry["file"]?.GetValue<string>() is not { } source || !source.EndsWith(".glb", StringComparison.Ordinal)) continue;
            var name = ThemeContract.CharacterPlaceholderFolder + Path.GetFileName(source);
            if (files.ContainsKey(name)) throw new MeshGenException($"{key}: two placeholder parts are both named {Path.GetFileName(source)}");
            var file = GltfFile.FromGlb(File.ReadAllBytes(Path.Combine(themesDir, DefaultTheme, source.Replace('/', Path.DirectorySeparatorChar))), key);
            foreach (var primitive in Primitives(file))
            {
                if (primitive["attributes"] is not JsonObject attributes || attributes["POSITION"]?.GetValue<int>() is not { } positions) continue;
                var count = file.Count(positions);
                var uvs = new float[count * 2];
                for (var v = 0; v < count; v++) (uvs[v * 2], uvs[v * 2 + 1]) = (point[0], point[1]);
                attributes["TEXCOORD_0"] = file.AddFloatAccessor(uvs, "VEC2");
            }
            if (entry["attach"] is not null) AddFar(file);
            files[name] = Finish(file, material);
            var copy = entry.DeepClone().AsObject();
            copy["file"] = name;
            entries[key] = copy;
            placeholders.Add(key);
        }

        files[ThemeContract.CharacterImageFile] = Png.Write(page, canonical: true);
        return new Result(files, entries, regions, placeholders, layout);
    }

    /// <summary>The top left corner of cell <paramref name="index"/>, row by row.</summary>
    public static (int X, int Y) CellAt(int index) => (index % (Side / Cell) * Cell, index / (Side / Cell) * Cell);

    /// <summary>The material factors every part gets: those of default's first body, so the placeholders keep their look and every part is one material group.</summary>
    private static (float Roughness, float Metallic) Settings(JsonObject defaults, string themesDir)
    {
        var body = defaults.Where(p => p.Key.StartsWith("model.char.body_", StringComparison.Ordinal)).Select(p => p.Value?["file"]?.GetValue<string>()).FirstOrDefault(f => f is not null)
            ?? throw new MeshGenException("default has no character body to take the material settings from");
        var pbr = GltfFile.Load(Path.Combine(themesDir, DefaultTheme, body.Replace('/', Path.DirectorySeparatorChar))).Json["materials"]?[0]?["pbrMetallicRoughness"];
        return (pbr?["roughnessFactor"]?.GetValue<double>() is { } r ? (float)r : 1f, pbr?["metallicFactor"]?.GetValue<double>() is { } m ? (float)m : 1f);
    }

    private static IEnumerable<JsonObject> Primitives(GltfFile file) =>
        (file.Json["meshes"] as JsonArray ?? new JsonArray()).SelectMany(m => m?["primitives"] as JsonArray ?? new JsonArray()).OfType<JsonObject>();

    /// <summary>A rigid part's far mesh has at most this share of its near mesh's triangles (T-1103: a dressed far character stays inside 2,000, ARCHITECTURE §9).</summary>
    public const int FarDivisor = 3;

    /// <summary>
    /// T-1103: gives a rigid part (a worn piece, a hairstyle) a far mesh (<see cref="ModelFacts.Lod1"/>) beside its near one, so a far character draws it cheaply:
    /// <see cref="ModelBuilder.Simplify"/> to at most a <see cref="FarDivisor"/>th of the near triangles; texture coordinates are averaged with the positions,
    /// and every other attribute (vertex colours) is taken from the nearest near vertex. The node has the near node's place. A part that already has one, or a
    /// skinned part, is left as it is.
    /// </summary>
    internal static void AddFar(GltfFile file)
    {
        var meshes = file.Json["meshes"] as JsonArray ?? new JsonArray();
        if (meshes.OfType<JsonObject>().Any(m => m["name"]?.GetValue<string>() == ModelFacts.Lod1)) return;
        var nodes = file.Nodes;
        var nearNode = nodes.OfType<JsonObject>().FirstOrDefault(n => n["name"]?.GetValue<string>() == ModelFacts.Lod0 && n["mesh"] is not null);
        if (nearNode is null || nearNode["skin"] is not null) return;
        var near = meshes[nearNode["mesh"]!.GetValue<int>()]!.AsObject();
        var primitives = (near["primitives"] as JsonArray)!.OfType<JsonObject>().ToList();
        if (primitives.Count != 1 || primitives[0]["indices"] is null) return;
        var primitive = primitives[0];
        var a = (JsonObject)primitive["attributes"]!;
        var p = file.ReadFloats(a["POSITION"]!.GetValue<int>());
        var count = p.Length / 3;
        var positions = Enumerable.Range(0, count).Select(i => new System.Numerics.Vector3(p[i * 3], p[i * 3 + 1], p[i * 3 + 2])).ToArray();
        var n = a["NORMAL"]?.GetValue<int>() is { } na ? file.ReadFloats(na) : new float[count * 3];
        var normals = Enumerable.Range(0, count).Select(i => new System.Numerics.Vector3(n[i * 3], n[i * 3 + 1], n[i * 3 + 2])).ToArray();
        var t = a["TEXCOORD_0"]?.GetValue<int>() is { } ta ? file.ReadFloats(ta) : new float[count * 2];
        var uvs = Enumerable.Range(0, count).Select(i => new System.Numerics.Vector2(t[i * 2], t[i * 2 + 1])).ToArray();
        var indices = file.ReadFloats(primitive["indices"]!.GetValue<int>()).Select(x => (int)x).ToArray();
        var target = Math.Max(1, indices.Length / 3 / FarDivisor);
        var far = ModelBuilder.Simplify(positions, normals, uvs, indices, target);
        if (far.Indices.Length == 0 || far.Indices.Length >= indices.Length) return;

        var attributes = new JsonObject
        {
            ["POSITION"] = file.AddFloatAccessor(ModelBuilder.Flat(far.Positions), "VEC3", minMax: true),
            ["NORMAL"] = file.AddFloatAccessor(ModelBuilder.Flat(far.Normals), "VEC3"),
        };
        if (a["TANGENT"] is not null) attributes["TANGENT"] = file.AddFloatAccessor(ModelBuilder.OutlineDirections(far.Positions, far.Normals), "VEC4");
        if (a["TEXCOORD_0"] is not null) attributes["TEXCOORD_0"] = file.AddFloatAccessor(far.Uvs.SelectMany(u => new[] { u.X, u.Y }).ToArray(), "VEC2");
        var nearest = far.Positions.Select(q => HumanoidBinder.Nearest(positions, q)).ToArray();
        var accessors = file.Array("accessors");
        foreach (var (name, node) in a.ToList())
        {
            if (attributes.ContainsKey(name)) continue;
            var source = accessors[node!.GetValue<int>()]!.AsObject();
            var type = source["type"]!.GetValue<string>();
            var component = source["componentType"]!.GetValue<int>();
            var normalized = source["normalized"]?.GetValue<bool>() ?? false;
            var width = GltfFile.Width(type);
            var values = file.ReadFloats(node.GetValue<int>());
            var picked = nearest.SelectMany(v => values.Skip(v * width).Take(width)).ToArray();
            if (component == 5126) { attributes[name] = file.AddFloatAccessor(picked, type); continue; }
            var bytes = component switch
            {
                5121 => picked.Select(x => (byte)(normalized ? MathF.Round(x * 255) : x)).ToArray(),
                5123 => picked.SelectMany(x => BitConverter.GetBytes((ushort)(normalized ? MathF.Round(x * 65535) : x))).ToArray(),
                _ => throw new MeshGenException($"{name}: component type {component} is not carried to a far mesh"),
            };
            var at = ModelBuilder.Accessor(file, bytes, component, far.Positions.Length, type, 34962);
            if (normalized) accessors[at]!["normalized"] = true;
            attributes[name] = at;
        }
        var triangles = ModelBuilder.Accessor(file, far.Indices.SelectMany(i => BitConverter.GetBytes((ushort)i)).ToArray(), 5123, far.Indices.Length, "SCALAR", 34963);
        var farPrimitive = new JsonObject { ["attributes"] = attributes, ["indices"] = triangles, ["mode"] = 4 };
        if (primitive["material"] is { } material) farPrimitive["material"] = material.DeepClone();
        meshes.Add(new JsonObject { ["name"] = ModelFacts.Lod1, ["primitives"] = new JsonArray(farPrimitive) });
        var farNode = new JsonObject { ["name"] = ModelFacts.Lod1, ["mesh"] = meshes.Count - 1 };
        foreach (var field in new[] { "translation", "rotation", "scale", "matrix" })
            if (nearNode[field] is { } value) farNode[field] = value.DeepClone();
        nodes.Add(farNode);
        var nearIndex = nodes.IndexOf(nearNode);
        var parent = nodes.OfType<JsonObject>().FirstOrDefault(x => x["children"] is JsonArray c && c.Any(i => i!.GetValue<int>() == nearIndex));
        if (parent is not null) ((JsonArray)parent["children"]!).Add(nodes.Count - 1);
        else foreach (var scene in file.Json["scenes"] as JsonArray ?? new JsonArray())
                if (scene?["nodes"] is JsonArray roots && roots.Any(i => i!.GetValue<int>() == nearIndex)) roots.Add(nodes.Count - 1);
    }

    /// <summary>Moves every texture coordinate into the piece's cell, half a texel inside its edge so filtering does not reach the neighbour.</summary>
    private static void MoveUvs(GltfFile file, Region region)
    {
        foreach (var primitive in Primitives(file))
        {
            if (primitive["attributes"] is not JsonObject attributes || attributes["TEXCOORD_0"]?.GetValue<int>() is not { } at) continue;
            var uvs = file.ReadFloats(at);
            for (var i = 0; i < uvs.Length; i += 2)
            {
                uvs[i] = (region.X + 0.5f + Math.Clamp(uvs[i], 0f, 1f) * (region.Size - 1)) / Side;
                uvs[i + 1] = (region.Y + 0.5f + Math.Clamp(uvs[i + 1], 0f, 1f) * (region.Size - 1)) / Side;
            }
            attributes["TEXCOORD_0"] = file.AddFloatAccessor(uvs, "VEC2");
        }
    }

    /// <summary>
    /// One material that names the character image by uri (lit like default's parts, with their roughness and metallic), one sampler, no embedded image; then
    /// the buffer is rebuilt with only what is still used.
    /// </summary>
    private static byte[] Finish(GltfFile file, (float Roughness, float Metallic) settings)
    {
        var json = file.Json;
        json["images"] = new JsonArray { new JsonObject { ["uri"] = ImageUri, ["mimeType"] = "image/png" } };
        json["samplers"] = new JsonArray { new JsonObject { ["magFilter"] = Linear, ["minFilter"] = LinearMipmapLinear } };
        json["textures"] = new JsonArray { new JsonObject { ["source"] = 0, ["sampler"] = 0 } };
        json["materials"] = new JsonArray { new JsonObject
        {
            ["name"] = MaterialName,
            ["pbrMetallicRoughness"] = new JsonObject { ["baseColorTexture"] = new JsonObject { ["index"] = 0 }, ["metallicFactor"] = settings.Metallic, ["roughnessFactor"] = settings.Roughness },
        } };
        foreach (var primitive in Primitives(file)) primitive["material"] = 0;
        // Lit like the placeholder bodies they merge with (THEMES 1.12: all parts unlit or none); unlit again once the hand-built bodies are.
        if (json["extensionsUsed"] is JsonArray used)
        {
            foreach (var node in used.Where(n => n?.GetValue<string>() == Unlit).ToList()) used.Remove(node);
            if (used.Count == 0) json.Remove("extensionsUsed");
        }
        return Compact(file);
    }

    /// <summary>
    /// The file with its buffer holding only the views its accessors still use (the replaced texture coordinates and the embedded image go), accessors and views
    /// renumbered in their old order.
    /// </summary>
    private static byte[] Compact(GltfFile file)
    {
        var json = file.Json;
        var accessors = json["accessors"] as JsonArray ?? new JsonArray();
        var used = new SortedSet<int>();
        foreach (var primitive in Primitives(file))
        {
            if (primitive["indices"] is { } indices) used.Add(indices.GetValue<int>());
            if (primitive["attributes"] is JsonObject attributes) foreach (var (_, a) in attributes) used.Add(a!.GetValue<int>());
            if (primitive["targets"] is JsonArray targets) foreach (var t in targets.OfType<JsonObject>()) foreach (var (_, a) in t) used.Add(a!.GetValue<int>());
        }
        foreach (var skin in json["skins"] as JsonArray ?? new JsonArray()) if (skin?["inverseBindMatrices"] is { } m) used.Add(m.GetValue<int>());
        foreach (var anim in json["animations"] as JsonArray ?? new JsonArray())
            foreach (var sampler in anim?["samplers"] as JsonArray ?? new JsonArray())
            {
                if (sampler?["input"] is { } input) used.Add(input.GetValue<int>());
                if (sampler?["output"] is { } output) used.Add(output.GetValue<int>());
            }
        var accessorMap = used.Select((old, i) => (old, i)).ToDictionary(p => p.old, p => p.i);
        var views = json["bufferViews"] as JsonArray ?? new JsonArray();
        var usedViews = new SortedSet<int>(used.Select(a => accessors[a]?["bufferView"]).Where(v => v is not null).Select(v => v!.GetValue<int>()));
        var viewMap = new Dictionary<int, int>();
        var bin = new List<byte>();
        var newViews = new JsonArray();
        foreach (var old in usedViews)
        {
            var view = views[old]!.AsObject();
            var offset = view["byteOffset"]?.GetValue<int>() ?? 0;
            var length = view["byteLength"]!.GetValue<int>();
            while (bin.Count % 4 != 0) bin.Add(0);
            var copy = view.DeepClone().AsObject();
            copy["buffer"] = 0;
            copy["byteOffset"] = bin.Count;
            bin.AddRange(file.Bin.AsSpan(offset, length).ToArray());
            viewMap[old] = newViews.Count;
            newViews.Add(copy);
        }
        var newAccessors = new JsonArray();
        foreach (var old in used)
        {
            var accessor = accessors[old]!.DeepClone().AsObject();
            if (accessor["bufferView"] is { } v) accessor["bufferView"] = viewMap[v.GetValue<int>()];
            newAccessors.Add(accessor);
        }
        int Remap(JsonNode? node) => accessorMap[node!.GetValue<int>()];
        foreach (var primitive in Primitives(file))
        {
            if (primitive["indices"] is { } indices) primitive["indices"] = Remap(indices);
            if (primitive["attributes"] is JsonObject attributes) foreach (var name in attributes.Select(p => p.Key).ToList()) attributes[name] = Remap(attributes[name]);
            if (primitive["targets"] is JsonArray targets) foreach (var t in targets.OfType<JsonObject>()) foreach (var name in t.Select(p => p.Key).ToList()) t[name] = Remap(t[name]);
        }
        foreach (var skin in json["skins"] as JsonArray ?? new JsonArray()) if (skin?["inverseBindMatrices"] is { } m) skin["inverseBindMatrices"] = Remap(m);
        foreach (var anim in json["animations"] as JsonArray ?? new JsonArray())
            foreach (var sampler in anim?["samplers"] as JsonArray ?? new JsonArray())
            {
                if (sampler?["input"] is { } input) sampler["input"] = Remap(input);
                if (sampler?["output"] is { } output) sampler["output"] = Remap(output);
            }
        json["accessors"] = newAccessors;
        json["bufferViews"] = newViews;
        while (bin.Count % 4 != 0) bin.Add(0);
        json["buffers"] = new JsonArray { new JsonObject { ["byteLength"] = bin.Count } };
        return Glb(json, bin.ToArray());
    }

    /// <summary>A binary glTF of <paramref name="json"/> and <paramref name="bin"/>, read back once so it is written the way every other tool writes it.</summary>
    private static byte[] Glb(JsonObject json, byte[] bin)
    {
        var text = System.Text.Encoding.UTF8.GetBytes(json.ToJsonString());
        var jsonLength = (text.Length + 3) & ~3;
        var output = new byte[12 + 8 + jsonLength + 8 + bin.Length];
        void U32(int at, uint value) => BitConverter.GetBytes(value).CopyTo(output, at);
        U32(0, 0x46546C67);
        U32(4, 2);
        U32(8, (uint)output.Length);
        U32(12, (uint)jsonLength);
        U32(16, 0x4E4F534A);
        text.CopyTo(output, 20);
        for (var i = 20 + text.Length; i < 20 + jsonLength; i++) output[i] = (byte)' ';
        U32(20 + jsonLength, (uint)bin.Length);
        U32(24 + jsonLength, 0x004E4942);
        bin.CopyTo(output, 28 + jsonLength);
        return GltfFile.FromGlb(output).ToGlb();
    }

    /// <summary>The picture at <paramref name="size"/> x <paramref name="size"/>: each new texel the average of the source texels under it (a larger source), or the one it falls in (a smaller).</summary>
    public static Picture Scale(Picture source, int size)
    {
        var result = new Picture(size, size);
        double sx = (double)source.Width / size, sy = (double)source.Height / size;
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                int x0 = (int)(x * sx), x1 = Math.Max(x0 + 1, (int)((x + 1) * sx)), y0 = (int)(y * sy), y1 = Math.Max(y0 + 1, (int)((y + 1) * sy));
                long r = 0, g = 0, b = 0, n = 0;
                for (var v = y0; v < y1; v++)
                    for (var u = x0; u < x1; u++)
                    {
                        var o = (v * source.Width + u) * 4;
                        r += source.Rgba[o]; g += source.Rgba[o + 1]; b += source.Rgba[o + 2]; n++;
                    }
                var d = (y * size + x) * 4;
                result.Rgba[d] = (byte)((r + n / 2) / n); result.Rgba[d + 1] = (byte)((g + n / 2) / n); result.Rgba[d + 2] = (byte)((b + n / 2) / n); result.Rgba[d + 3] = 255;
            }
        return result;
    }

    private static void Blit(Picture piece, Picture page, int x, int y)
    {
        for (var row = 0; row < piece.Height; row++)
            Buffer.BlockCopy(piece.Rgba, row * piece.Width * 4, page.Rgba, ((y + row) * page.Width + x) * 4, piece.Width * 4);
    }

    /// <summary>
    /// Writes a pack into the theme: its files (a file that is already the same is left alone, so the engine does not import it again), the stale files of
    /// <see cref="ThemeContract.CharacterFolder"/> removed (the engine's <c>.import</c> files stay), the manifest's character entries replaced, the packed pieces'
    /// records and plan rows moved on. Returns the files written or removed.
    /// </summary>
    public static int Write(string themeDir, Result pack)
    {
        var changed = 0;
        foreach (var (relative, bytes) in pack.Files)
        {
            var path = Path.Combine(themeDir, relative.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
            changed++;
        }
        foreach (var stale in Stale(themeDir, pack))
        {
            File.Delete(Path.Combine(themeDir, stale.Replace('/', Path.DirectorySeparatorChar)));
            changed++;
        }
        ThemeWriter.WriteEntries(themeDir, keys =>
        {
            foreach (var key in keys.Where(k => k.Value?["file"]?.GetValue<string>() is { } f && f.StartsWith(ThemeContract.CharacterFolder + "/", StringComparison.Ordinal)).Select(k => k.Key).ToList())
                keys.Remove(key);
            foreach (var (key, entry) in pack.Entries) keys[key] = entry.DeepClone();
        });
        var packed = pack.Regions.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        var records = ThemeWriter.Load(themeDir);
        ThemeWriter.SaveRecords(themeDir, records.Select(r => packed.Contains(r.Key) && r.HandWork == ThemeWriter.HandWorkWorn ? r with { HandWork = ThemeWriter.HandWorkPacked } : r));
        foreach (var key in packed) ThemeWriter.MarkInGame(themeDir, key);
        return changed;
    }

    /// <summary>Files under <see cref="ThemeContract.CharacterFolder"/> a pack does not make (the engine's <c>.import</c> files aside), relative to the theme.</summary>
    public static List<string> Stale(string themeDir, Result pack)
    {
        var folder = Path.Combine(themeDir, ThemeContract.CharacterFolder);
        if (!Directory.Exists(folder)) return new List<string>();
        return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(themeDir, f).Replace('\\', '/'))
            .Where(f => !f.EndsWith(".import", StringComparison.Ordinal) && !pack.Files.ContainsKey(f)).OrderBy(f => f, StringComparer.Ordinal).ToList();
    }

    /// <summary>Where the theme differs from a fresh pack, one line each: files, stale files, manifest entries, records and plan rows.</summary>
    public static List<string> Differences(string themeDir, Result pack, AssetPlanDef? plan)
    {
        var problems = new List<string>();
        foreach (var (relative, bytes) in pack.Files)
        {
            var path = Path.Combine(themeDir, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path)) problems.Add($"{relative} is missing: run meshgen pack");
            else if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) problems.Add($"{relative} is not what meshgen pack makes now: run meshgen pack");
        }
        problems.AddRange(Stale(themeDir, pack).Select(f => $"{f} is not made by meshgen pack: run meshgen pack"));
        var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(themeDir, "asset-manifest.json")))!.AsObject();
        foreach (var (key, entry) in pack.Entries)
            if (manifest[key]?.ToJsonString() != entry.ToJsonString()) problems.Add($"the manifest's {key} is not the packed entry {entry.ToJsonString()}: run meshgen pack");
        foreach (var (key, node) in manifest)
            if (!pack.Entries.ContainsKey(key) && node?["file"]?.GetValue<string>() is { } f && f.StartsWith(ThemeContract.CharacterFolder + "/", StringComparison.Ordinal))
                problems.Add($"the manifest's {key} points into {ThemeContract.CharacterFolder}/ but the pack makes no such entry: run meshgen pack");
        if (plan is not null)
            foreach (var region in pack.Regions)
                if (plan.Assets.FirstOrDefault(r => r.Key == region.Key) is { } row && row.Status != Game.Shared.Vocabulary.AssetPlanStatuses.InGame)
                    problems.Add($"{region.Key} is packed onto the character image, but its plan row says {row.Status}: run meshgen pack");
        return problems;
    }
}
