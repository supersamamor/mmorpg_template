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

    /// <summary>T-1098: over-layer shells made by <c>meshgen pack</c> from a generated body (an outfit's uniform, a garment), no generation, no credits.</summary>
    public List<ShellSpec> Shells { get; set; } = new();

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
        foreach (var shell in Shells)
            foreach (var p in shell.Problems(Assets)) yield return $"shells: {shell.Key ?? "(a shell without a key)"}: {p}";
        foreach (var group in Shells.GroupBy(s => s.Key).Where(g => g.Count() > 1 || Assets.Any(a => a.Key == g.Key))) yield return $"shells: '{group.Key}' is listed twice";
        if (Assets.Any(a => a.AutoRig) && (Service.CreditsPerRig <= 0 || Service.RigBones.Count == 0))
            yield return "service: an auto-rigged body needs credits_per_rig (the price of a rig) and rig_bones (the service's bones mapped onto the rig's)";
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

    /// <summary>T-1098: the price of one automatic rig (docs.meshy.ai/en/api/pricing: "Automatic rigging: 5 per request"); 0 when the list rigs nothing.</summary>
    public int CreditsPerRig { get; set; }

    /// <summary>T-1098: the height the service scales a body to before it rigs it, in metres (its default for a biped is 1.7).</summary>
    public double RigHeightMeters { get; set; } = 1.7;

    /// <summary>
    /// T-1098: the service's rig bones (its <c>meshyrig</c> template) mapped onto the theme's humanoid bones (THEMES 1.3). A vertex's weights on the service's bones
    /// are added up on the bone each maps to; a service bone that is not listed is an error, so a changed skeleton is noticed, not guessed.
    /// </summary>
    public Dictionary<string, string> RigBones { get; set; } = new(StringComparer.Ordinal);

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
        if (CreditsPerRig < 0) yield return "credits_per_rig cannot be below 0";
        if (RigHeightMeters is <= 0 or > 5) yield return "rig_height_meters must be above 0 and at most 5";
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
    /// and other player parts are built by hand (ADR-006 point 6), except the T-1098 pilot's <c>char</c> parts: a generated player body (<see cref="AutoRig"/>:
    /// rigged by the service, then bound to the theme's humanoid rig, <see cref="HumanoidBinder"/>) or a generated hairstyle (<see cref="Attach"/>: a rigid piece).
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

    /// <summary>
    /// T-1098 (a <c>char</c> body): the pose the service generates the character in (<c>a-pose</c>, <c>t-pose</c>; docs.meshy.ai/en/api/v2/image-to-3d
    /// <c>pose_mode</c>), so its limbs stand clear of the body for the rig. Null: the drawing's own pose.
    /// </summary>
    public string? Pose { get; set; }

    /// <summary>
    /// T-1098 (a <c>char</c> body): after the generation the service rigs it (docs.meshy.ai/en/api/rigging-and-animation, <see cref="ServiceSettings.CreditsPerRig"/>
    /// credits), and the tool binds the rigged mesh to the theme's <see cref="Rig"/> by the service's bone weights mapped onto the rig's bones
    /// (<see cref="ServiceSettings.RigBones"/>). No <see cref="BindBone"/>: the weights say which bone moves each vertex.
    /// </summary>
    public bool AutoRig { get; set; }

    /// <summary>
    /// T-1098 (a <c>char</c> body): the generated texture's colours and the appearance colour role each stands for (THEMES 1.7): <c>skin</c> (takes the skin tone),
    /// <c>cloth</c> (takes the job's colour) or <c>keep</c> (stays as painted: trousers, shoes, eyes). Each triangle takes the role of the colour nearest its own;
    /// a triangle of a role is painted with the contract's paint by vertex colour and its texels become shading only, so the client's recolouring applies.
    /// Empty: the body keeps its painted colours (no skin tone, no job colour).
    /// </summary>
    public List<PaintSpec> Paint { get; set; } = new();

    /// <summary>
    /// T-1098 (a <c>char</c> body): how far under the top of the head the head bone is put, in cells. The head bone does not turn in any clip, so where it sits only
    /// matters for what is attached to it: the head pieces and hairstyles are placed in its space, and today's are placed for the placeholder head, whose head bone
    /// is 0.55 under its top. Null: at the service's neck joint.
    /// </summary>
    public double? HeadTop { get; set; }

    /// <summary>
    /// T-1098 (a <c>char</c> body with <see cref="HeadTop"/>): the width of the head today's head pieces are placed for (the placeholder head: 0.7). A generated head
    /// of another width gets a head bone scaled by its width over this one, so every head piece and hairstyle on the bone grows with the head; the head's own
    /// vertices are bound with the same scale and do not change. Null: no scale.
    /// </summary>
    public double? HeadWidth { get; set; }

    /// <summary>
    /// T-1104: a prop's size class (THEMES 1.1, the manifest's <c>size_class</c>): <c>large</c> for big scenery, with its own limits (up to 16 cells long and 4
    /// high, near mesh 3,000 triangles, a far mesh of at most 1,500 required, texture at most 512). Null: a prop of at most 4 cells.
    /// </summary>
    public string? SizeClass { get; set; }

    /// <summary>True for a prop of the large class.</summary>
    public bool LargeProp => Kind == "prop" && Key is not null && Game.Content.Themes.ThemeContract.IsLargeProp(Key, SizeClass);

    /// <summary>The outline: false turns the client's outline off for this model (ADR-006 point 4).</summary>
    public bool? Outline { get; set; }

    /// <summary>Where in the theme the model goes, relative to the theme folder (the themegen layout: models/monster/&lt;name&gt;.glb).</summary>
    public string File => $"models/{Kind}/{Key[(Key.LastIndexOf('.') + 1)..]}.glb";

    internal static readonly string[] Kinds = { "monster", "npc", "prop", "equip", CharKind };
    internal static readonly string[] Poses = { "a-pose", "t-pose" };

    /// <summary>T-1098: a generated player part (pilot): a body, or a hairstyle when it names <see cref="Attach"/>.</summary>
    public const string CharKind = "char";
    internal static readonly string[] Facings = { "-z", "+z", "-x", "+x" };
    internal static readonly string[] Axes = { "-z", "+z", "-x", "+x", "+y", "-y" };

    /// <summary>True for a rigid worn piece: equipment, or a generated hairstyle (a <c>char</c> part on a bone).</summary>
    public bool Worn => Kind == "equip" || (Kind == CharKind && Attach is not null);

    /// <summary>T-1098: a generated player body (a <c>char</c> part that is not on a bone).</summary>
    public bool Body => Kind == CharKind && Attach is null;

    /// <summary>
    /// True for a part a character merges, which draws one image (THEMES 1.9): it is written with its record but without a manifest entry, and goes into the game
    /// only through <c>meshgen pack</c>.
    /// </summary>
    public bool Packed => Worn || Body;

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
        var living = Rig is not null || Anims is not null || BindBone is not null;
        var nearLimit = Kind is "monster" or "npc" || Body ? (Lod1 is null ? Game.Content.Themes.ThemeContract.CharacterLod1Triangles : Game.Content.Themes.ThemeContract.CharacterLod0Triangles)
            : Worn ? Game.Content.Themes.ThemeContract.PieceTriangles : LargeProp ? Game.Content.Themes.ThemeContract.LargePropTriangles : Game.Content.Themes.ThemeContract.PropTriangles;
        if (TriangleLimit > nearLimit) yield return $"triangle_limit must stay inside the contract's {nearLimit} for a {(LargeProp ? "large prop" : Kind)}{(Lod1 is null && Kind is "monster" or "npc" ? " without a far mesh (lod1)" : "")}";
        if (SizeClass is not null)
        {
            if (!Game.Content.Themes.ThemeContract.SizeClasses.Contains(SizeClass)) yield return $"size_class must be one of {string.Join(", ", Game.Content.Themes.ThemeContract.SizeClasses)} (or left out)";
            else if (Kind != "prop") yield return "size_class is for a prop (kind prop)";
        }
        if (LargeProp)
        {
            if (Lod1 is not { } farProp || farProp < service.MinPolycount || farProp > Game.Content.Themes.ThemeContract.LargePropFarTriangles || farProp >= Triangles)
                yield return $"a large prop needs lod1 (a far mesh): {service.MinPolycount} to {Game.Content.Themes.ThemeContract.LargePropFarTriangles} triangles, fewer than triangles (THEMES §1.1)";
            if (Texture > Game.Content.Themes.ThemeContract.LargePropMaxTexture) yield return $"a large prop's texture is at most {Game.Content.Themes.ThemeContract.LargePropMaxTexture} (THEMES §1.1)";
            if (Height > Game.Content.Themes.ThemeContract.MaxLargePropHeight) yield return $"a large prop is at most {Game.Content.Themes.ThemeContract.MaxLargePropHeight} cells high (THEMES §1.1)";
        }
        else if (Lod1 is { } far && (!(Kind is "monster" or "npc" || Body) || far < service.MinPolycount || far > Game.Content.Themes.ThemeContract.CharacterLod1Triangles || far >= Triangles))
            yield return $"lod1 (a far mesh) is for a living model or a large prop: {service.MinPolycount} to {Game.Content.Themes.ThemeContract.CharacterLod1Triangles} triangles, fewer than triangles";
        if (!Limits.TextureSizes.Contains(Texture)) yield return $"texture must be one of {string.Join(", ", Limits.TextureSizes)}";
        if (Height is < 0.1 or > 8) yield return "height must be 0.1 to 8 cells (THEMES §1.1)";
        if (!Facings.Contains(Facing)) yield return $"facing must be one of {string.Join(", ", Facings)}";
        if (MaxFileKb <= 0) yield return "max_file_kb must be above 0";
        if (AutoRig)
        {
            if (!Body) yield return "auto_rig is for a generated body (kind char without attach)";
            if (string.IsNullOrWhiteSpace(Rig) || string.IsNullOrWhiteSpace(Anims)) yield return "an auto-rigged body names the rig and anims it is bound to";
            if (BindBone is not null) yield return "an auto-rigged body is bound by the service's weights: no bind_bone";
            if (Concept is null) yield return "an auto-rigged body is made from a drawing (concept)";
        }
        else if (living && (string.IsNullOrWhiteSpace(Rig) || string.IsNullOrWhiteSpace(Anims) || string.IsNullOrWhiteSpace(BindBone)))
            yield return "a living model names rig, anims and bind_bone together (or none of them for a static prop)";
        if (Body && !AutoRig) yield return "a generated body is rigged by the service: auto_rig: true";
        foreach (var paint in Paint)
        {
            if (!Body) { yield return "paint is for a generated body"; break; }
            if (paint.Color is not { Length: 7 } c || c[0] != '#' || !int.TryParse(c.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _)) yield return $"paint colour '{paint.Color}' must be #rrggbb";
            if (!PaintSpec.Roles.Contains(paint.Role)) yield return $"paint role '{paint.Role}' must be one of {string.Join(", ", PaintSpec.Roles)}";
        }
        if (HeadWidth is { } width && (!Body || HeadTop is null || width <= 0 || width > 4)) yield return "head_width is for a generated body with head_top: above 0, at most 4";
        if (HeadTop is { } top && (!Body || top <= 0 || top >= Height)) yield return "head_top is for a generated body: above 0 and below its height";
        if (Pose is not null && (!Body || !Poses.Contains(Pose))) yield return $"pose is for a generated body: one of {string.Join(", ", Poses)}";
        if (Kind == CharKind && Key is not null && !Key.StartsWith("model.char.pilot_", StringComparison.Ordinal))
            yield return "a generated player part is a T-1098 pilot part for now: key model.char.pilot_<name> (ADR-006 point 6 keeps the game's own parts by hand)";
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
        LargeProp ? "large prop" : Kind, Key, Triangles, TriangleLimit, Texture, Height, Rig is not null ? $"rig {Rig} bound to {BindBone ?? "the service's rig weights"}, {Anims}" : Worn ? $"worn on {Attach}" : "static",
        Lod1 is { } far ? $", far mesh {far}" : "", FromText ? ", from the card's words (text to 3D)" : "");
}

/// <summary>T-1098: a colour of a generated body's texture and the appearance colour role it stands for (<see cref="AssetSpec.Paint"/>).</summary>
public sealed class PaintSpec
{
    public const string Keep = "keep";

    public static readonly string[] Roles = { Game.Shared.Vocabulary.AppearanceColorRoles.Skin, Game.Shared.Vocabulary.AppearanceColorRoles.Cloth, Keep };

    public string Color { get; set; } = "";
    public string Role { get; set; } = "";
}

/// <summary>
/// T-1098: an over-layer shell over a generated body (an outfit's uniform, a garment such as the Aircon Jacket): the body's far mesh where the listed bones carry
/// it, pushed out along its averaged normals by <see cref="Offset"/>, each vertex keeping the bones and weights of the body vertex it was made from (so it bends
/// with the body exactly), painted by vertex colour per bone, on the character image's white cell. Made by <c>meshgen pack</c>.
/// </summary>
public sealed class ShellSpec
{
    public string Key { get; set; } = null!;

    /// <summary>The design it follows.</summary>
    public string Source { get; set; } = "";

    /// <summary>The generated body (an asset of the list, <see cref="AssetSpec.Body"/>) it is made from.</summary>
    public string Body { get; set; } = "";

    /// <summary>How far outside the body, in cells.</summary>
    public double Offset { get; set; }

    /// <summary>Only triangles with a vertex above this height (cells): leaves the shoes out of trousers.</summary>
    public double Above { get; set; }

    /// <summary>Only triangles the body paints with one of these roles (<see cref="AssetSpec.Paint"/>: skin, cloth, keep); empty: any.</summary>
    public List<string> Roles { get; set; } = new();

    /// <summary>At most this many triangles (a worn piece's limit is 1,000, THEMES 1.8); more are reduced by vertex clustering.</summary>
    public int Triangles { get; set; } = 800;

    /// <summary>The humanoid bones it covers and the colour of each (sRGB <c>#rrggbb</c>); the contract's cloth paint takes the job's colour.</summary>
    public Dictionary<string, string> Paint { get; set; } = new(StringComparer.Ordinal);

    internal IEnumerable<string> Problems(IReadOnlyList<AssetSpec> assets)
    {
        if (string.IsNullOrWhiteSpace(Key) || !(Key.StartsWith("model.outfit.pilot_", StringComparison.Ordinal) || Key.StartsWith("model.equip.pilot_", StringComparison.Ordinal)))
            yield return "a pilot shell has a key model.outfit.pilot_<name> or model.equip.pilot_<name>";
        if (string.IsNullOrWhiteSpace(Source)) yield return "source (the design) is required";
        if (assets.FirstOrDefault(a => a.Key == Body) is not { Body: true }) yield return $"body '{Body}' is not a generated body of the list";
        if (Offset is <= 0 or > 0.2) yield return "offset must be above 0 and at most 0.2 cells";
        if (Above < 0) yield return "above cannot be below 0";
        if (Paint.Count == 0) yield return "paint names the bones it covers and their colours";
        if (Triangles is < 12 or > Game.Content.Themes.ThemeContract.PieceTriangles) yield return $"triangles must be 12 to {Game.Content.Themes.ThemeContract.PieceTriangles} (a worn piece, THEMES 1.8)";
        foreach (var role in Roles.Where(r => !PaintSpec.Roles.Contains(r))) yield return $"role '{role}' must be one of {string.Join(", ", PaintSpec.Roles)}";
        foreach (var (bone, color) in Paint)
            if (color is not { Length: 7 } c || c[0] != '#' || !int.TryParse(c.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
                yield return $"paint of {bone}: '{color}' must be #rrggbb";
    }
}
