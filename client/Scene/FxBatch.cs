using Game.Client.Core.Fx;
using Game.Client.Core.Theme;
using Game.Content.Themes;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// T-1092 (D-1091 choice 2 B, ARCHITECTURE §7.6): every sprite of every recipe effect drawn as <b>one</b> multimesh of quads with the theme's sprite sheet and one
/// unlit shader: one draw call however many effects play, none while nothing plays. A billboard faces the camera (turned by its rotation); a flat sprite lies on
/// the ground along its direction; a beam (T-1092 batch b: a chain's line, a pull's cable, a dash's streak) is stretched between two points and turned about its
/// length to face the camera, so lines need no ribbon pass of their own. The shader reads one texel of the sheet and multiplies it by the sprite's colour: no lighting, no screen or depth texture.
/// Per frame with effects playing: one pass over the frame's sprites writing the instance data in place, no allocation.
/// </summary>
public sealed class FxBatch
{
    // Instance custom data: r the sheet cell, g the turn on screen, b 1 for a flat sprite, 2 for a beam (its transform's x column the length along its direction,
    // y column the width). Instance colour: the sprite's colour and opacity (sRGB, made linear here).
    private const string ShaderCode = """
        shader_type spatial;
        render_mode unshaded, cull_disabled, shadows_disabled, blend_mix, depth_draw_never;
        uniform sampler2D sheet : source_color, filter_linear_mipmap, repeat_disable;
        uniform float cells = 4.0;
        uniform float sheet_size = 256.0;
        uniform float pull = 0.6;
        varying vec4 v_color;
        varying vec2 v_uv;
        vec3 to_linear(vec3 c) { return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c)); }
        void vertex() {
            v_color = vec4(to_linear(COLOR.rgb), COLOR.a);
            float cell = INSTANCE_CUSTOM.r;
            vec2 origin = vec2(mod(cell, cells), floor(cell / cells)) / cells;
            float inset = 0.5 / sheet_size;   // half a texel, so a cell never samples its neighbour at full size
            v_uv = origin + vec2(inset) + UV * (1.0 / cells - 2.0 * inset);
            vec3 world;
            if (INSTANCE_CUSTOM.b > 1.5) {
                vec3 centre = MODEL_MATRIX[3].xyz;
                vec3 along = MODEL_MATRIX[0].xyz;
                float width = length(MODEL_MATRIX[1].xyz);
                vec3 to_camera = normalize(CAMERA_POSITION_WORLD - centre);
                vec3 side = cross(along, to_camera);
                side = length(side) > 1e-5 ? normalize(side) * width : INV_VIEW_MATRIX[1].xyz * width;
                world = centre + along * VERTEX.x + side * VERTEX.y;
                world += to_camera * pull;
            } else if (INSTANCE_CUSTOM.b > 0.5) {
                world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
            } else {
                float size = length(MODEL_MATRIX[0].xyz);
                float turn = INSTANCE_CUSTOM.g;
                vec2 v = vec2(VERTEX.x * cos(turn) - VERTEX.y * sin(turn), VERTEX.x * sin(turn) + VERTEX.y * cos(turn)) * size;
                world = MODEL_MATRIX[3].xyz + INV_VIEW_MATRIX[0].xyz * v.x + INV_VIEW_MATRIX[1].xyz * v.y;
                world += normalize(CAMERA_POSITION_WORLD - world) * pull;   // drawn a little in front, so a body does not swallow its own effect
            }
            POSITION = PROJECTION_MATRIX * VIEW_MATRIX * vec4(world, 1.0);
        }
        void fragment() {
            vec4 texel = texture(sheet, v_uv);
            ALBEDO = texel.rgb * v_color.rgb;
            ALPHA = texel.a * v_color.a;
        }
        """;

    private readonly MultiMesh _sprites;
    private readonly MultiMeshInstance3D _node;
    private bool _drawn;

    /// <summary>Builds the (empty) multimesh under <paramref name="parent"/> for up to <paramref name="capacity"/> sprites, with the theme chain's sheet.</summary>
    public FxBatch(Node3D parent, ThemeCatalog catalog, int capacity)
    {
        var material = new ShaderMaterial { Shader = new Shader { Code = ShaderCode } };
        material.SetShaderParameter("cells", (float)EffectRecipe.SheetCells);
        material.SetShaderParameter("sheet_size", (float)EffectRecipe.SheetSize);
        if (LoadSheet(catalog) is { } sheet) material.SetShaderParameter("sheet", sheet);
        else GD.PushWarning("[theme] no effect sprite sheet (render role '" + EffectRecipe.SheetRole + "') in any theme; recipe effects draw as plain squares");
        _sprites = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true,
            Mesh = new QuadMesh { Size = Vector2.One }, InstanceCount = capacity, VisibleInstanceCount = 0,
        };
        _node = new MultiMeshInstance3D
        {
            Name = "Effects",
            Multimesh = _sprites,
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(new Vector3(-4096, -64, -4096), new Vector3(8192, 128, 8192)),
            Visible = false,
        };
        parent.AddChild(_node);
    }

    /// <summary>Sprites drawn this frame (for measuring).</summary>
    public int Count => _sprites.VisibleInstanceCount;

    /// <summary>Once a frame, after <see cref="FxBatchModel.Update"/>: copies its sprites in. Two comparisons when nothing played last frame or this one.</summary>
    public void Sync(FxBatchModel model)
    {
        var count = model.SpriteCount;
        if (count == 0 && !_drawn) return;
        var sprites = model.Sprites;
        for (var i = 0; i < count; i++)
        {
            ref readonly var s = ref sprites[i];
            Transform3D transform;
            if (s.Beam)
            {
                var along = new Vector3(s.DirX, s.DirY, s.DirZ) * s.Size;
                transform = new Transform3D(new Basis(along, new Vector3(0, s.Width, 0), Vector3.Forward), new Vector3(s.X, s.Y, s.Z));
            }
            else if (s.Flat)
            {
                var along = new Vector3(s.DirX, 0, s.DirZ) * s.Size;
                var across = new Vector3(-s.DirZ, 0, s.DirX) * s.Width;
                transform = new Transform3D(new Basis(along, across, Vector3.Up), new Vector3(s.X, s.Y, s.Z));
            }
            else
            {
                transform = new Transform3D(Basis.Identity.Scaled(new Vector3(s.Size, s.Size, s.Size)), new Vector3(s.X, s.Y, s.Z));
            }
            _sprites.SetInstanceTransform(i, transform);
            _sprites.SetInstanceColor(i, new Color(s.R, s.G, s.B, s.A));
            _sprites.SetInstanceCustomData(i, new Color(s.Cell, s.Rotation, s.Beam ? 2 : s.Flat ? 1 : 0, 0));
        }
        _sprites.VisibleInstanceCount = count;
        _node.Visible = count > 0;
        _drawn = count > 0;
    }

    /// <summary>The sheet: an imported texture where the project has one, else read straight from the PNG (a theme mounted after the last import).</summary>
    private static Texture2D? LoadSheet(ThemeCatalog catalog)
    {
        if (!catalog.ResolveRender(EffectRecipe.SheetRole, out var path)) return null;
        var resource = "res://" + path;
        if (ResourceLoader.Exists(resource)) return ResourceLoader.Load<Texture2D>(resource);
        var image = Image.LoadFromFile(ProjectSettings.GlobalizePath(resource));
        if (image is null || image.IsEmpty()) return null;
        image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }
}
