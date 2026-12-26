using Game.Client.Core;
using Game.Client.Core.Theme;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// The storybook toon look (ADR-003, T-222), from the theme: the environment scene (sky gradient, flat ambient, haze, the warm key light with the player's one
/// shadow), the toon material that replaces the plain materials of models and map meshes, and the outline material drawn over nearby characters. Which files
/// those are is theme data (<see cref="RenderPlan"/>, the manifest's <c>"render"</c> tags); a theme without them keeps the look from before T-222, with one warning.
/// <para>T-1075: a map scene may bring its own environment (a <see cref="WorldEnvironment"/> and its key light, D-1074): while that map is shown the theme's is out
/// of the world, so there is still one environment and one light. Whichever is shown, its haze moves back with the camera (<see cref="HazeRange"/>).</para>
/// <para>Conversion keeps one surface per character (§9): an untextured opaque <see cref="BaseMaterial3D"/> becomes a toon material with the same colour, vertex
/// colours and texture, and identical looks share one material. Anything else (unshaded, transparent, already a shader) is left as it is.</para>
/// </summary>
public sealed class ToonLook
{
    private readonly ShaderMaterial? _toon;
    private readonly Dictionary<ulong, Material> _bySource = new();
    private readonly Dictionary<string, ShaderMaterial> _byLook = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Material> _tinted = new(StringComparer.Ordinal);
    private readonly Dictionary<ThemeColor, Material> _outlines = new();
    private readonly Node3D? _world;
    private readonly Node3D? _themeEnvironment;
    private readonly double _usualDistance;
    private Godot.Environment? _haze;
    private double _hazeBegin;
    private double _hazeEnd;
    private double _hazeAt = double.NaN;

    private ToonLook(RenderPlan plan, ShaderMaterial? toon, Material? outline, Node3D? world = null, Node3D? themeEnvironment = null, double usualDistance = 0)
    {
        Plan = plan;
        _toon = toon;
        Outline = outline;
        _world = world;
        _themeEnvironment = themeEnvironment;
        _usualDistance = usualDistance;
    }

    /// <summary>What the theme gave.</summary>
    public RenderPlan Plan { get; }

    /// <summary>True when models and map meshes are drawn with the toon material.</summary>
    public bool Enabled => _toon is not null;

    /// <summary>The outline overlay material, or null (no outlines).</summary>
    public Material? Outline { get; }

    /// <summary>Distinct toon materials made so far (for measuring: identical looks share one).</summary>
    public int Materials => _byLook.Count;

    /// <summary>
    /// Reads the theme's render entries, puts the environment under <paramref name="parent"/> (the theme's scene, or the built-in light and background), and
    /// loads the materials. With <c>toon_shading</c> off everything is the look from before T-222.
    /// </summary>
    public static ToonLook Mount(Node3D parent, ClientConfig config, ThemeCatalog catalog)
    {
        var plan = config.ToonShading ? RenderPlan.Resolve(catalog) : RenderPlan.Off;
        // T-1075: under a holder of its own, so a map with its own environment can take the theme's out of the world while it is shown.
        var holder = new Node3D { Name = ThemeEnvironmentNode };
        parent.AddChild(holder);
        AddEnvironment(holder, plan.Environment);
        var toon = plan.Toon is { } t ? Load<ShaderMaterial>(t) : null;
        var outline = plan.Outline is { } o ? Load<Material>(o) : null;
        GD.Print($"[client] look: {(toon is null ? "plain (before T-222)" : "toon")}, outlines {(outline is null ? "off" : $"within {config.OutlineDistanceCells:0.#} cells, nearest {config.OutlineMaxCount}")}, environment {(plan.Environment ?? "built-in")}");
        var look = new ToonLook(plan, toon, outline, parent, holder, config.CameraDistance);
        look.WatchHaze(FindEnvironment(holder));
        return look;
    }

    /// <summary>The node that holds the theme's environment in the world.</summary>
    public const string ThemeEnvironmentNode = "ThemeEnvironment";

    /// <summary>True while a map's own environment is shown instead of the theme's (for measuring and the scripted runs).</summary>
    public bool MapEnvironmentShown => _themeEnvironment is not null && _themeEnvironment.GetParent() is null;

    /// <summary>
    /// Call before a map scene enters the world (T-1075, D-1074): a scene that brings its own environment (a <see cref="WorldEnvironment"/> anywhere in it, with
    /// its key light beside it) is shown with it, and the theme's environment and light leave the world until a map without one (or the placeholder,
    /// <paramref name="scene"/> null) comes back. Either way the haze of the one shown follows the camera from then on.
    /// </summary>
    public void UseEnvironmentOf(Node? scene)
    {
        if (_world is null || _themeEnvironment is null) return;
        var own = scene is null ? null : FindEnvironment(scene);
        if (own is not null)
        {
            if (_themeEnvironment.GetParent() is not null) _world.RemoveChild(_themeEnvironment);
            WatchHaze(own);
            return;
        }
        if (_themeEnvironment.GetParent() is null) _world.AddChild(_themeEnvironment);
        WatchHaze(FindEnvironment(_themeEnvironment));
    }

    /// <summary>
    /// Moves the shown environment's haze back when the camera is further than the usual distance (a boss room's camera zone, #1086), so the fight is never
    /// drawn through it. Call every frame with the camera's distance; it changes the environment only when the distance has changed.
    /// </summary>
    public void FollowCamera(double distance)
    {
        if (_haze is null || Math.Abs(distance - _hazeAt) < 0.01) return;
        _hazeAt = distance;
        var (begin, end) = HazeRange.Follow(_hazeBegin, _hazeEnd, _usualDistance, distance);
        _haze.FogDepthBegin = (float)begin;
        _haze.FogDepthEnd = (float)end;
    }

    /// <summary>Frees the theme's environment when it is out of the world (the world frees it otherwise).</summary>
    public void Release()
    {
        if (_themeEnvironment is not null && GodotObject.IsInstanceValid(_themeEnvironment) && _themeEnvironment.GetParent() is null) _themeEnvironment.Free();
    }

    // The environment the haze follows from now on: once per node a copy of its own (the loaded one is shared by every instance of the scene), with the
    // authored haze kept beside it, so moving the copy's haze never moves what it was authored at.
    private void WatchHaze(WorldEnvironment? node)
    {
        _haze = null;
        _hazeAt = double.NaN;
        if (node?.Environment is not { FogEnabled: true } environment) return;
        if (!node.HasMeta(AuthoredHaze))
        {
            node.SetMeta(AuthoredHaze, new Vector2(environment.FogDepthBegin, environment.FogDepthEnd));
            environment = (Godot.Environment)environment.Duplicate();
            node.Environment = environment;
        }
        var authored = node.GetMeta(AuthoredHaze).AsVector2();
        _haze = environment;
        _hazeBegin = authored.X;
        _hazeEnd = authored.Y;
    }

    private static readonly StringName AuthoredHaze = "authored_haze";

    private static WorldEnvironment? FindEnvironment(Node node)
    {
        if (node is WorldEnvironment found) return found;
        foreach (var child in node.GetChildren())
            if (FindEnvironment(child) is { } inner) return inner;
        return null;
    }

    private static T? Load<T>(string path) where T : Resource
    {
        if (ResourceLoader.Load("res://" + path) is T loaded) return loaded;
        GD.PushWarning($"[theme] {path} is not a {typeof(T).Name}; drawing the look from before T-222 for it");
        return null;
    }

    /// <summary>Puts the theme's environment scene under <paramref name="parent"/>, or the built-in light and background when there is none (the world, and each preview's small world, T-706).</summary>
    public static void AddEnvironment(Node parent, string? environment)
    {
        if (environment is not null && ResourceLoader.Load<PackedScene>("res://" + environment)?.Instantiate() is Node node) parent.AddChild(node);
        else AddBuiltInEnvironment(parent, environment is not null);
    }

    /// <summary>The light and background from before T-222: what a theme without an environment gets (and the refusal screens, which come before the theme).</summary>
    public static void AddBuiltInEnvironment(Node parent, bool broken = false)
    {
        if (broken) GD.PushWarning("[theme] the environment scene could not be instanced; using the built-in light");
        var environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = PlaceholderColors.Background,
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = Colors.White,
            AmbientLightEnergy = 0.45f,
        };
        parent.AddChild(new WorldEnvironment { Environment = environment });
        parent.AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-55, -30, 0),
            LightEnergy = 0.75f,
            ShadowEnabled = true, // only the player casts (§9)
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Orthogonal,
            DirectionalShadowMaxDistance = 40f,
        });
    }

    /// <summary>
    /// The outline overlay for a model whose manifest entry overrides the outline colour (a variant, T-224): a copy of the theme's outline material with
    /// <c>outline_color</c> set, one per colour. Null colour, or an outline material without that parameter, gives the theme's own outline.
    /// </summary>
    public Material? OutlineFor(ThemeColor? color)
    {
        if (color is not { } c || Outline is not ShaderMaterial shader) return Outline;
        if (_outlines.TryGetValue(c, out var known)) return known;
        var copy = (ShaderMaterial)shader.Duplicate();
        copy.SetShaderParameter("outline_color", new Color(c.R, c.G, c.B));
        return _outlines[c] = copy;
    }

    /// <summary>
    /// <see cref="Convert(Material?)"/> with a variant's tint (T-224): the converted material's colour multiplied by <paramref name="tint"/>, one material per
    /// source and tint (so a crowd of the same variant shares it). Without a tint this is <see cref="Convert(Material?)"/>.
    /// </summary>
    public Material? Convert(Material? source, ThemeColor? tint)
    {
        var converted = Convert(source);
        if (tint is not { } t || converted is null) return converted;
        var key = $"{converted.GetInstanceId()}:{t}";
        if (_tinted.TryGetValue(key, out var known)) return known;
        var copy = (Material)converted.Duplicate();
        var multiply = new Color(t.R, t.G, t.B);
        switch (copy)
        {
            case ShaderMaterial shader when shader.GetShaderParameter("albedo").VariantType == Variant.Type.Color:
                shader.SetShaderParameter("albedo", shader.GetShaderParameter("albedo").AsColor() * multiply);
                break;
            case BaseMaterial3D plain:
                plain.AlbedoColor *= multiply;
                break;
            default:
                return _tinted[key] = converted; // a material we cannot tint (an unknown shader) stays as it is
        }
        return _tinted[key] = copy;
    }

    /// <summary>The toon material for <paramref name="source"/>, or <paramref name="source"/> itself when it is not one to convert (or the look is off).</summary>
    /// <remarks>
    /// Vertex colours always count: glTF says COLOR_0 multiplies the base colour, but Godot's importer leaves the material's vertex-colour flag off, and the
    /// generated models keep their palette colours there (a mesh without vertex colours reads white, so nothing changes for it). With the look off, a model's
    /// material only gets that flag turned on, so the placeholders keep their colours in the look from before T-222.
    /// </remarks>
    public Material? Convert(Material? source)
    {
        if (source is not BaseMaterial3D plain) return source;
        var id = plain.GetInstanceId();
        if (_bySource.TryGetValue(id, out var known)) return known;
        if (plain.Transparency != BaseMaterial3D.TransparencyEnum.Disabled || plain.ShadingMode == BaseMaterial3D.ShadingModeEnum.Unshaded || plain.VertexColorIsSrgb)
            return _bySource[id] = plain;
        if (_toon is null)
        {
            if (plain.VertexColorUseAsAlbedo) return _bySource[id] = plain;
            var coloured = (BaseMaterial3D)plain.Duplicate();
            coloured.VertexColorUseAsAlbedo = true;
            return _bySource[id] = coloured;
        }
        var texture = plain.AlbedoTexture;
        var look = $"{plain.AlbedoColor.ToHtml()}:{texture?.GetInstanceId() ?? 0}";
        if (!_byLook.TryGetValue(look, out var toon))
        {
            toon = (ShaderMaterial)_toon.Duplicate();
            toon.SetShaderParameter("albedo", plain.AlbedoColor);
            toon.SetShaderParameter("use_vertex_color", true);
            if (texture is not null) toon.SetShaderParameter("albedo_texture", texture);
            _byLook[look] = toon;
        }
        return _bySource[id] = toon;
    }

    /// <summary>Gives every surface of <paramref name="node"/> its toon material (as a surface override; the mesh is shared and untouched). Call again after the mesh changes.</summary>
    public void Apply(MeshInstance3D? node) => Apply(node, null);

    /// <summary><see cref="Apply(MeshInstance3D?)"/> with a variant's tint (T-224).</summary>
    public void Apply(MeshInstance3D? node, ThemeColor? tint)
    {
        if (node?.Mesh is not { } mesh) return;
        var count = mesh.GetSurfaceCount();
        for (var s = 0; s < count; s++)
        {
            var source = mesh.SurfaceGetMaterial(s);
            var toon = Convert(source, tint);
            node.SetSurfaceOverrideMaterial(s, ReferenceEquals(toon, source) ? null : toon);
        }
    }

    /// <summary>Converts every mesh under <paramref name="root"/> (a map scene, ADR-003 point 6: terrain and props use the same ramp, without outlines).</summary>
    public void ApplyTree(Node root)
    {
        if (_toon is null) return;
        if (root is MeshInstance3D node) Apply(node);
        foreach (var child in root.GetChildren()) ApplyTree(child);
    }
}
