using System.Globalization;
using Game.Content.Themes;

namespace Game.MeshGen;

/// <summary>What a built model measures, against its card and the contract.</summary>
public sealed record ModelReport(int Triangles, int TextureSide, long Bytes, float Height, IReadOnlyList<string> Bones, IReadOnlyList<string> Problems, IReadOnlyList<string> Notes)
{
    /// <summary>The far mesh's triangles, when there is one.</summary>
    public int? FarTriangles { get; init; }

    public bool Passed => Problems.Count == 0;

    /// <summary>Texture memory: RGBA8 with mipmaps (what a desktop holds when the import keeps it uncompressed) and 4 bits a texel with mipmaps (ETC2 / ASTC 4x4 on a phone).</summary>
    public (long Rgba8, long Compressed) TextureMemory => (TextureSide * (long)TextureSide * 4 * 4 / 3, TextureSide * (long)TextureSide / 2 * 4 / 3);
}

/// <summary>
/// The checks a model passes before it goes into the theme (docs/THEMES.md §1, §1.12): one mesh <c>Body_LOD0</c> inside the triangle limit, one material, the texture
/// at the card's size or smaller, the file inside its size, the height of the card, and for a living model the bones its animation library moves.
/// The theme's own <c>validate</c> runs over it as well (<see cref="Cli"/>).
/// </summary>
public static class ModelCheck
{
    private const float HeightTolerance = 0.01f;

    public static ModelReport Run(byte[] glb, AssetSpec spec, GltfFile? library)
    {
        var problems = new List<string>();
        var notes = new List<string>();
        var facts = ModelFacts.Of(GltfFile.FromGlb(glb, spec.Key));
        var body = facts.Body0;
        var triangles = body?.Triangles ?? 0;
        if (body is null) problems.Add($"no mesh named {ModelFacts.Lod0}");
        else
        {
            if (triangles > spec.TriangleLimit) problems.Add($"{triangles} triangles, over the limit of {spec.TriangleLimit} ({LimitReason(spec)})");
            else if (triangles > spec.Triangles) notes.Add($"{triangles} triangles: over the card's target of {spec.Triangles}, inside the limit of {spec.TriangleLimit}");
            if (body.Materials.Count != ThemeContract.MaxMaterials) problems.Add($"{body.Materials.Count} materials; one is allowed (THEMES §1.1)");
            var length = Length(body, spec);
            if (Math.Abs(length - (float)spec.Height) > HeightTolerance)
                problems.Add(string.Format(CultureInfo.InvariantCulture, spec.Worn ? "{0:0.00} cells long along {2}, the card says {1:0.00}" : "{0:0.00} cells tall, the card says {1:0.00}", length, spec.Height, spec.Axis));
            var size = body.Max - body.Min;
            if (spec.Worn && Math.Max(size.X, Math.Max(size.Y, size.Z)) > ThemeContract.MaxPieceSize) problems.Add($"a worn piece is at most {ThemeContract.MaxPieceSize} cells across (THEMES §1.1)");
            // T-1104: a static prop, as the theme's validate sees it (THEMES §1.1): at most 4 cells across, or a large prop's 16 long and 4 high.
            if (spec.Kind == "prop" && spec.LargeProp && (Math.Max(size.X, size.Z) > ThemeContract.MaxLargePropLength || size.Y > ThemeContract.MaxLargePropHeight))
                problems.Add(string.Format(CultureInfo.InvariantCulture, "{0:0.00} cells long and {1:0.00} high; a large prop is at most {2} long and {3} high (THEMES §1.1)", Math.Max(size.X, size.Z), size.Y, ThemeContract.MaxLargePropLength, ThemeContract.MaxLargePropHeight));
            else if (spec.Kind == "prop" && !spec.LargeProp && Math.Max(size.X, Math.Max(size.Y, size.Z)) > ThemeContract.MaxPieceSize)
                problems.Add(string.Format(CultureInfo.InvariantCulture, "{0:0.00} cells across; a prop is at most {1} (THEMES §1.1; big scenery: size_class large)", Math.Max(size.X, Math.Max(size.Y, size.Z)), ThemeContract.MaxPieceSize));
        }
        var far = facts.Body1;
        var expected = spec.Lod1 is null ? 1 : 2;
        if (facts.Meshes.Count != expected) problems.Add($"{facts.Meshes.Count} meshes; {(expected == 1 ? "one is" : "Body_LOD0 and Body_LOD1 are")} expected");
        if (spec.Lod1 is { } target)
        {
            if (far is null) problems.Add($"no far mesh named {ModelFacts.Lod1}");
            else
            {
                var farLimit = Math.Min(target, spec.LargeProp ? ThemeContract.LargePropFarTriangles : ThemeContract.CharacterLod1Triangles);
                if (far.Triangles > farLimit) problems.Add($"the far mesh has {far.Triangles} triangles, over {farLimit} ({(spec.LargeProp ? "THEMES §1.1: a large prop" : "THEMES §1.2")})");
                if (far.Materials.Count != ThemeContract.MaxMaterials) problems.Add("the far mesh does not share the one material");
                if (spec.Rig is not null && !far.Skinned) problems.Add("the far mesh is not skinned");
            }
        }
        var side = facts.Textures.Count == 0 ? 0 : facts.Textures.Max(t => Math.Max(t.Width, t.Height));
        if (facts.Textures.Count != 1) problems.Add($"{facts.Textures.Count} images; one base colour image is expected");
        if (side > spec.Texture) problems.Add($"a {side}-texel texture, over the card's {spec.Texture}");
        if (side > ThemeContract.MaxTextureSize) problems.Add($"a {side}-texel texture, over the contract's {ThemeContract.MaxTextureSize}");
        if (spec.LargeProp && side > ThemeContract.LargePropMaxTexture) problems.Add($"a {side}-texel texture, over a large prop's {ThemeContract.LargePropMaxTexture} (THEMES §1.1)");
        if (facts.MaterialGroups.Values.Any(g => g.StartsWith("own:", StringComparison.Ordinal))) problems.Add("a material with another map than the base colour, or see-through (ADR-006 point 3)");
        if (!facts.MaterialGroups.Values.All(g => g.EndsWith("|unlit", StringComparison.Ordinal))) problems.Add("the material is not unlit (ADR-006 point 4)");
        if (glb.Length > spec.MaxFileKb * 1024L) problems.Add($"{glb.Length / 1024} KB, over the card's {spec.MaxFileKb} KB");

        if (spec.Rig is not null)
        {
            if (facts.SkeletonHolder != ModelFacts.ArmatureName) problems.Add($"the skeleton is not under a node named {ModelFacts.ArmatureName}");
            if (body is { Skinned: false }) problems.Add("the mesh is not skinned");
            if (library is null) problems.Add($"the animation library {spec.Anims} was not found in the theme chain");
            else
            {
                var moved = ModelFacts.Of(library).AnimatedNodes;
                var missing = moved.Where(b => !facts.Bones.Contains(b)).OrderBy(b => b, StringComparer.Ordinal).ToList();
                if (missing.Count > 0) problems.Add($"{spec.Anims} moves bones the model lacks: {string.Join(", ", missing)}");
            }
        }
        return new ModelReport(triangles, side, glb.Length, body is null ? 0 : Length(body, spec), facts.Bones, problems, notes) { FarTriangles = far?.Triangles };
    }

    /// <summary>The size the card sets: a whole model's height, a worn piece's length along its axis.</summary>
    private static float Length(MeshFacts body, AssetSpec spec)
    {
        var size = body.Max - body.Min;
        return !spec.Worn ? size.Y : spec.Axis[1] switch { 'x' => size.X, 'y' => size.Y, _ => size.Z };
    }

    private static string LimitReason(AssetSpec spec) => spec.Kind switch
    {
        "equip" => "THEMES §1.1 and ARCHITECTURE §9: a worn piece",
        "prop" => spec.LargeProp ? "THEMES §1.1: a large prop's near mesh" : "THEMES §1.1 and ARCHITECTURE §9: a prop",
        _ => spec.Lod1 is null ? "THEMES §1.2: a living model without a far mesh" : "THEMES §1.2: a living model's near mesh",
    };

    /// <summary>A short summary line.</summary>
    public static string Describe(ModelReport report, AssetSpec spec)
    {
        var (rgba, compressed) = report.TextureMemory;
        return string.Format(CultureInfo.InvariantCulture,
            "{0} triangles (card {1}, limit {2}){11}; texture {3}x{3} (card {4}): {5:0} KB RGBA8 with mipmaps, {6:0} KB at 4 bits a texel; file {7:0.0} KB (card {8} KB); {9:0.00} cells tall; bones {10}",
            report.Triangles, spec.Triangles, spec.TriangleLimit, report.TextureSide, spec.Texture, rgba / 1024.0, compressed / 1024.0, report.Bytes / 1024.0, spec.MaxFileKb, report.Height,
            report.Bones.Count == 0 ? "none (static)" : string.Join(", ", report.Bones), report.FarTriangles is { } f ? $", far mesh {f} (card {spec.Lod1})" : "");
    }
}
