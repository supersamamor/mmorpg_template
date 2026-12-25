using System.Globalization;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Game.MeshGen;

/// <summary>A mistake the person running the tool can fix (a bad list, a missing option, a refused call); printed without a stack trace.</summary>
public class MeshGenException : Exception
{
    public MeshGenException(string message) : base(message) { }
}

/// <summary>A generation refused because the run's cap or the account's balance cannot pay for it: in a batch, no later one can either, so the batch starts no more.</summary>
public sealed class CreditRefusal : MeshGenException
{
    public CreditRefusal(string message) : base(message) { }
}

/// <summary>
/// The asset list, <c>tools/meshgen/assets.yaml</c> (docs/THEMES.md §7): the service's settings (prices and licence as read from its documentation, the generation
/// limits the owner set) and one entry per model key, each taken from an approved concept card.
/// </summary>
public sealed class AssetList
{
    public ServiceSettings Service { get; set; } = new();
    public List<AssetSpec> Assets { get; set; } = new();

    /// <summary>The entry for <paramref name="key"/>, or a readable error naming the keys there are.</summary>
    public AssetSpec Asset(string key) =>
        Assets.FirstOrDefault(a => a.Key == key) ?? throw new MeshGenException($"'{key}' is not in the asset list; it has: {string.Join(", ", Assets.Select(a => a.Key))}");

    /// <summary>Reads and checks the list. Every problem is reported at once, with the entry it belongs to.</summary>
    public static AssetList Load(string path)
    {
        if (!File.Exists(path)) throw new MeshGenException($"no asset list at {path}");
        return Parse(File.ReadAllText(path), path);
    }

    public static AssetList Parse(string yaml, string where = "assets.yaml")
    {
        AssetList list;
        try
        {
            list = new DeserializerBuilder().WithNamingConvention(UnderscoredNamingConvention.Instance).Build().Deserialize<AssetList>(yaml)
                ?? throw new MeshGenException($"{where} is empty");
        }
        catch (YamlDotNet.Core.YamlException e)
        {
            throw new MeshGenException($"{where}: {e.Message}{(e.InnerException is null ? "" : ": " + e.InnerException.Message)}");
        }
        var problems = list.Problems().ToList();
        if (problems.Count > 0) throw new MeshGenException($"{where}:\n  " + string.Join("\n  ", problems));
        return list;
    }

    private IEnumerable<string> Problems()
    {
        foreach (var p in Service.Problems()) yield return "service: " + p;
        if (Assets.Count == 0) yield return "assets: the list has no asset";
        foreach (var group in Assets.GroupBy(a => a.Key).Where(g => g.Count() > 1)) yield return $"assets: '{group.Key}' is listed {group.Count()} times";
        foreach (var asset in Assets)
            foreach (var p in asset.Problems(Service)) yield return $"{asset.Key ?? "(an asset without a key)"}: {p}";
    }
}

/// <summary>The service's settings: what a generation is asked for and what it costs, and the owner's limits.</summary>
public sealed class ServiceSettings
{
    /// <summary>The image-to-3D model (a Smart Topology model, so the face count is set at generation, docs.meshy.ai/en/api/v2/image-to-3d).</summary>
    public string AiModel { get; set; } = "";

    /// <summary>The model that paints the mesh.</summary>
    public string TextureModel { get; set; } = "";

    /// <summary>Credits one generation costs with these settings (docs.meshy.ai/en/api/pricing), counted against the cap before the call.</summary>
    public int CreditsPerGeneration { get; set; }

    /// <summary>The owner's limit of generations per asset (D-1035: up to three tries, then stop and report).</summary>
    public int MaxGenerationsPerAsset { get; set; }

    /// <summary>Seconds between two reads of a running task, and the longest wait for one.</summary>
    public int PollSeconds { get; set; }
    public int TimeoutMinutes { get; set; }

    /// <summary>The service's name and the licence line for the owner's plan, as read on <see cref="LicenceRead"/>, copied into every provenance record.</summary>
    public string Name { get; set; } = "";
    public string Licence { get; set; } = "";
    public string LicenceRead { get; set; } = "";

    /// <summary>The smallest and largest face count the image-to-3D model takes (docs.meshy.ai/en/api/v2/image-to-3d, target_polycount).</summary>
    public int MinPolycount { get; set; }
    public int MaxPolycount { get; set; }

    internal IEnumerable<string> Problems()
    {
        if (string.IsNullOrWhiteSpace(AiModel)) yield return "ai_model is missing";
        if (string.IsNullOrWhiteSpace(TextureModel)) yield return "texture_model is missing";
        if (CreditsPerGeneration <= 0) yield return "credits_per_generation must be above 0 (the price of one generation, from the pricing page)";
        if (MaxGenerationsPerAsset is < 1 or > Limits.MostGenerationsPerAsset)
            yield return $"max_generations_per_asset must be 1 to {Limits.MostGenerationsPerAsset} (the owner's rule)";
        if (PollSeconds < 1) yield return "poll_seconds must be at least 1";
        if (TimeoutMinutes < 1) yield return "timeout_minutes must be at least 1";
        if (string.IsNullOrWhiteSpace(Name)) yield return "name is missing";
        if (string.IsNullOrWhiteSpace(Licence) || string.IsNullOrWhiteSpace(LicenceRead)) yield return "licence and licence_read (where and when the licence was read) are required";
        if (MinPolycount < 1 || MaxPolycount < MinPolycount) yield return "min_polycount and max_polycount must be a range above 0";
    }
}

/// <summary>Fixed limits of the tool itself, not of an asset.</summary>
public static class Limits
{
    /// <summary>The owner's rule (D-1035, T-1036): never more than three generations of one asset.</summary>
    public const int MostGenerationsPerAsset = 3;

    /// <summary>Texture sides the tool writes: powers of two up to the contract's 1024 (THEMES §1.1).</summary>
    public static readonly IReadOnlyList<int> TextureSizes = new[] { 64, 128, 256, 512, 1024 };
}

/// <summary>Where the concept image comes from: a symbol of an approved design sheet, rendered to a PNG.</summary>
public sealed class ConceptSpec
{
    /// <summary>The design sheet (an HTML page whose first hidden SVG holds the symbols), relative to the repository.</summary>
    public string Sheet { get; set; } = "";

    /// <summary>The id of the symbol (<c>&lt;g id&gt;</c>) to draw.</summary>
    public string Symbol { get; set; } = "";

    /// <summary>The SVG view box around the symbol: x, y, width, height.</summary>
    public List<double> ViewBox { get; set; } = new();

    /// <summary>Elements of the symbol left out of the picture, by their exact markup (the ground shadow, which a generator would turn into a disc).</summary>
    public List<string> Omit { get; set; } = new();

    /// <summary>
    /// Degrees the symbol is turned (clockwise, about the sheet's origin) before it is drawn: a weapon drawn lying on its side is stood up, its front at the top,
    /// so the generated model's length runs up the picture like every other held piece.
    /// </summary>
    public double Rotate { get; set; }

    /// <summary>The rendered picture, relative to the repository: what is sent to the service.</summary>
    public string Image { get; set; } = "";

    /// <summary>Its width and height in pixels.</summary>
    public int Pixels { get; set; } = 1024;
}

/// <summary>One model to make, from its concept card.</summary>
public sealed class AssetSpec
{
    public string Key { get; set; } = null!;

    /// <summary>The approved card (e.g. "D-1035 round 2, card 2, option A").</summary>
    public string Source { get; set; } = "";

    /// <summary>
    /// <c>monster</c>, <c>npc</c> or <c>prop</c>: a whole model; <c>equip</c>: a rigid worn piece (a weapon, a shield, a head piece) on one bone. Garments, bodies
    /// and other player parts are built by hand (ADR-006 point 6), not here.
    /// </summary>
    public string Kind { get; set; } = "";

    /// <summary>
    /// The card's drawing, sent to image to 3D. Null when the approved card has no drawing (only its words, as the hero-prop tables of D-1066 and D-1074): the model
    /// is then made by text to 3D from <see cref="Prompt"/>, which is sent and so must fit the service's limit (<see cref="MeshyRequest.MaxTextPrompt"/>).
    /// </summary>
    public ConceptSpec? Concept { get; set; }

    /// <summary>True when the model is made from the card's words (no drawing).</summary>
    public bool FromText => Concept is null;

    /// <summary>The card's prompt and negative prompt, kept in the provenance record; sent only where the service takes them (see <see cref="MeshyRequest"/>).</summary>
    public string Prompt { get; set; } = "";
    public string NegativePrompt { get; set; } = "";

    /// <summary>The card's triangle target (asked of the service), and the contract's hard limit the model must stay inside.</summary>
    public int Triangles { get; set; }
    public int TriangleLimit { get; set; }

    /// <summary>The side of the texture written into the theme, in pixels.</summary>
    public int Texture { get; set; }

    /// <summary>The model's height in cells, from the card. For a worn piece (<c>equip</c>): its length along <see cref="Axis"/>.</summary>
    public double Height { get; set; }

    /// <summary>
    /// The far mesh's triangle target: when set, a cheaper <c>Body_LOD1</c> is made from the generated mesh (vertex clustering inside each texture island) and
    /// <see cref="TriangleLimit"/> may be the near limit (THEMES §1.2: 5,000 near and 2,000 far). Null: one mesh, which must then stay inside the far limit.
    /// </summary>
    public int? Lod1 { get; set; }

    /// <summary>
    /// A worn piece (<c>equip</c>): the bone it is attached to (THEMES §1.4: modelled in the bone's own space, origin at the bone, facing -Z), the direction in that
    /// space the top of the card's drawing points (<c>-z</c> for a blade held forward, <c>+y</c> for a staff held upright), and where the bone holds it: <see cref="Grip"/>,
    /// the fraction of its length from the bottom of the drawing at the bone (a hand-held piece), or <see cref="Center"/>, where the middle of the piece sits in
    /// the bone's space (a cap, glasses, a shield).
    /// </summary>
    public string? Attach { get; set; }
    public string Axis { get; set; } = "+y";
    public double? Grip { get; set; }
    public List<double>? Center { get; set; }

    /// <summary>A head piece that hides the hair under it (the manifest's <c>hides_hair</c>).</summary>
    public bool HidesHair { get; set; }

    /// <summary>Which way the generated model faces: -z, +z, -x or +x; it is turned to face -Z (THEMES §1.1).</summary>
    public string Facing { get; set; } = "+z";

    /// <summary>For a living model: its rig, its animation library and the bone the whole mesh is bound to (D-1035: "no auto-rig, whole mesh bound to body"). Null for a static prop.</summary>
    public string? Rig { get; set; }
    public string? Anims { get; set; }
    public string? BindBone { get; set; }

    /// <summary>The largest file allowed, in KB.</summary>
    public int MaxFileKb { get; set; }

    /// <summary>The outline: false turns the client's outline off for this model (ADR-006 point 4).</summary>
    public bool? Outline { get; set; }

    /// <summary>Where in the theme the model goes, relative to the theme folder (the themegen layout: models/monster/&lt;name&gt;.glb).</summary>
    public string File => $"models/{Kind}/{Key[(Key.LastIndexOf('.') + 1)..]}.glb";

    internal static readonly string[] Kinds = { "monster", "npc", "prop", "equip" };
    internal static readonly string[] Facings = { "-z", "+z", "-x", "+x" };
    internal static readonly string[] Axes = { "-z", "+z", "-x", "+x", "+y", "-y" };

    /// <summary>True for a rigid worn piece.</summary>
    public bool Worn => Kind == "equip";

    internal IEnumerable<string> Problems(ServiceSettings service)
    {
        if (string.IsNullOrWhiteSpace(Key) || !Key.StartsWith("model.", StringComparison.Ordinal) || Key.Contains(' '))
            yield return "key must be a model asset key (model.monster.<name>)";
        if (!Kinds.Contains(Kind)) yield return $"kind must be one of {string.Join(", ", Kinds)}";
        else if (Key is not null && !Key.StartsWith($"model.{Kind}.", StringComparison.Ordinal)) yield return $"a {Kind} has a key model.{Kind}.<name>";
        if (string.IsNullOrWhiteSpace(Source)) yield return "source (the approved design card) is required";
        if (Concept is null)
        {
            if (Prompt.Trim().Length > MeshyRequest.MaxTextPrompt)
                yield return $"without a concept the prompt is sent to text to 3D, which takes at most {MeshyRequest.MaxTextPrompt} characters; it has {Prompt.Trim().Length}";
        }
        else
        {
            if (string.IsNullOrWhiteSpace(Concept.Image)) yield return "concept.image is required";
            if (!Concept.Image.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) yield return "concept.image must be a .png";
            if (Concept.ViewBox.Count != 4 || Concept.ViewBox[2] <= 0 || Concept.ViewBox[3] <= 0) yield return "concept.view_box is x, y, width, height";
            if (Concept.Pixels is < 64 or > 4096) yield return "concept.pixels must be 64 to 4096";
        }
        if (string.IsNullOrWhiteSpace(Prompt)) yield return "prompt (the card's) is required";
        if (Triangles < service.MinPolycount || Triangles > service.MaxPolycount)
            yield return $"triangles must be {service.MinPolycount} to {service.MaxPolycount} (what the service takes)";
        if (TriangleLimit < Triangles) yield return "triangle_limit (the contract's) must be at least triangles (the card's target)";
        var nearLimit = Kind is "monster" or "npc" ? (Lod1 is null ? Game.Content.Themes.ThemeContract.CharacterLod1Triangles : Game.Content.Themes.ThemeContract.CharacterLod0Triangles)
            : Worn ? Game.Content.Themes.ThemeContract.PieceTriangles : Game.Content.Themes.ThemeContract.PropTriangles;
        if (TriangleLimit > nearLimit) yield return $"triangle_limit must stay inside the contract's {nearLimit} for a {Kind}{(Lod1 is null && Kind is "monster" or "npc" ? " without a far mesh (lod1)" : "")}";
        if (Lod1 is { } far && (Kind is not ("monster" or "npc") || far < service.MinPolycount || far > Game.Content.Themes.ThemeContract.CharacterLod1Triangles || far >= Triangles))
            yield return $"lod1 (a far mesh) is for a living model: {service.MinPolycount} to {Game.Content.Themes.ThemeContract.CharacterLod1Triangles} triangles, fewer than triangles";
        if (!Limits.TextureSizes.Contains(Texture)) yield return $"texture must be one of {string.Join(", ", Limits.TextureSizes)}";
        if (Height is < 0.1 or > 8) yield return "height must be 0.1 to 8 cells (THEMES §1.1)";
        if (!Facings.Contains(Facing)) yield return $"facing must be one of {string.Join(", ", Facings)}";
        if (MaxFileKb <= 0) yield return "max_file_kb must be above 0";
        var living = Rig is not null || Anims is not null || BindBone is not null;
        if (living && (string.IsNullOrWhiteSpace(Rig) || string.IsNullOrWhiteSpace(Anims) || string.IsNullOrWhiteSpace(BindBone)))
            yield return "a living model names rig, anims and bind_bone together (or none of them for a static prop)";
        if (Kind is "monster" or "npc" && !living) yield return $"a {Kind} moves: name its rig, anims and bind_bone";
        if (Worn)
        {
            if (living) yield return "a worn piece follows its bone: no rig, anims or bind_bone (name attach)";
            if (string.IsNullOrWhiteSpace(Attach)) yield return "a worn piece names the bone it is attached to (attach: hand_r, hand_l, head ...)";
            if (!Axes.Contains(Axis)) yield return $"axis must be one of {string.Join(", ", Axes)}";
            if ((Grip is null) == (Center is null)) yield return "a worn piece is placed by grip (held: the fraction of its length at the bone) or center (worn: where its middle sits), one of them";
            if (Grip is < 0 or > 1) yield return "grip is a fraction of the length, 0 to 1";
            if (Center is not null && Center.Count != 3) yield return "center is x, y, z in the bone's space";
            if (Outline == false) yield return "a worn piece merges into its character: outline: false is for a whole model only (THEMES §1.12), leave it out";
            if (Height > 4) yield return "a worn piece is at most 4 cells across (THEMES §1.1)";
        }
        else if (Attach is not null || Grip is not null || Center is not null || HidesHair) yield return "attach, grip, center and hides_hair are for a worn piece (kind equip)";
        if (Anims is not null && !Anims.StartsWith("anim.", StringComparison.Ordinal)) yield return "anims must be an anim.* key";
    }

    /// <summary>A short line for the plan.</summary>
    public string Describe() => string.Format(CultureInfo.InvariantCulture, "{0} {1}, {2} triangles (limit {3}){7}, {4}x{4} texture, {5} cells, {6}{8}",
        Kind, Key, Triangles, TriangleLimit, Texture, Height, Rig is not null ? $"rig {Rig} bound to {BindBone}, {Anims}" : Worn ? $"worn on {Attach}" : "static",
        Lod1 is { } far ? $", far mesh {far}" : "", FromText ? ", from the card's words (text to 3D)" : "");
}
