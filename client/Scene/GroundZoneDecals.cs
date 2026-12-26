using System;
using Game.Client.Core.Fx;
using Game.Client.Core.World;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// T-1081 (ARCHITECTURE §7.4): the ground zones in view drawn as decals on the floor: a puddle, a trap that is not hidden, a burning barrier, a supply crate's
/// field. Procedural: one flat square per zone covering its cells (a zone reaches <c>radius</c> cells from its centre, Chebyshev), drawn by one shader from
/// the instance's colour and custom data, so no asset is needed and the whole set is one multimesh: one draw call, none while no zone is in view.
/// <list type="bullet">
/// <item><b>Side</b> is a colour <b>and</b> a pattern, so it reads without colour: a foe's zone is red-orange with diagonal stripes, a friend's teal and
/// plain.</item>
/// <item><b>Time left</b> is the rim: it drains clockwise from the top as the zone's time runs out, the drained part faint.</item>
/// <item><b>Arming</b>: before it arms the fill is faint and pulses; armed it is steady.</item>
/// <item><b>The end</b>: it fades out over its last moments, or as soon as the server says it is gone (spent, its caster left, out of view).</item>
/// </list>
/// When a zone first shows, its skill's vfx key (sent with it) plays once at its centre through <see cref="Shown"/>. Display only: who a zone hits is the
/// server's. Per frame with zones in view: one pass over them and no allocation.
/// <para>T-1092 batch b (D-1091 "Aura"): the same multimesh draws the lasting <b>aura rings</b> (<see cref="Auras"/>): the edge of the server's square round
/// a bearer of an aura status, only the rim, full and steady, in the bearer's side look (a foe's striped), so an aura costs no draw call of its own.</para>
/// </summary>
public sealed class GroundZoneDecals
{
    /// <summary>The most zones drawn at once: the server's default <c>zones.max_per_instance</c>; more in view would be unusual and are left out.</summary>
    public const int MaxZones = 64;

    /// <summary>T-1092 batch b: a ring's opacity (its rim only; the fill is left clear so the floor and a zone under it still read).</summary>
    private const float RingOpacity = 0.9f;

    // Instance custom data r: the side (1 a friend's) plus RingMode for an aura ring.
    private const float RingMode = 2f;

    private const float Lift = 0.035f;   // above the ground and the stall and war tiles (0.03), under everything that stands

    // T-1092: one source for the side colours, shared with the effects that lie on the ground (FxSides).
    private static readonly Color FoeColor = new(Core.Fx.FxSides.Foe.R, Core.Fx.FxSides.Foe.G, Core.Fx.FxSides.Foe.B);
    private static readonly Color FriendColor = new(Core.Fx.FxSides.Friend.R, Core.Fx.FxSides.Friend.G, Core.Fx.FxSides.Friend.B);

    private readonly WorldView _world;
    private readonly GroundHeights _ground;
    private readonly MultiMesh _decals;
    private bool _drawn;

    /// <summary>Builds the multimesh (empty) under <paramref name="parent"/>.</summary>
    public GroundZoneDecals(Node3D parent, WorldView world, GroundHeights ground)
    {
        _world = world;
        _ground = ground;
        // Instance colour: rgb the side's colour, a the cells across (for the stripe density). Custom: r friend (+2 for an aura ring: rim only, striped for a foe),
        // g share of time left, b armed, a opacity.
        // The cells ride in the colour's alpha because the custom data is full: Godot 4 keeps multimesh colours as full floats (not clamped to 0..1).
        var shader = new Shader
        {
            Code = """
                shader_type spatial;
                render_mode unshaded, cull_disabled, shadows_disabled, blend_mix, depth_draw_never;
                varying vec4 v_data;
                varying vec4 v_color;
                void vertex() { v_data = INSTANCE_CUSTOM; v_color = COLOR; }
                void fragment() {
                    vec2 p = UV - vec2(0.5);
                    float box = max(abs(p.x), abs(p.y));
                    if (box > 0.5) discard;
                    float cells = max(v_color.a, 1.0);
                    float rimWidth = 0.09 / cells + 0.02;
                    float onRim = step(0.5 - rimWidth, box);
                    float turn = fract(atan(p.x, -p.y) / 6.2831853 + 1.0);   // 0 at the top, growing clockwise
                    float left = step(1.0 - v_data.g, turn);   // the drained part grows clockwise from the top
                    float stripes = step(0.5, fract((UV.x + UV.y) * cells * 1.5));
                    bool ring = v_data.r > 1.5;
                    bool is_friend = mod(v_data.r, 2.0) > 0.5;
                    float fill = is_friend ? 0.30 : mix(0.14, 0.42, stripes);
                    if (v_data.b < 0.5) fill *= 0.45 + 0.25 * sin(TIME * 7.0);
                    float a = onRim > 0.5 ? mix(0.22, 0.92, left) : fill;
                    if (ring) a = onRim > 0.5 ? (is_friend ? 0.85 : mix(0.25, 0.95, stripes)) : 0.0;
                    if (a <= 0.0) discard;
                    ALBEDO = v_color.rgb;
                    ALPHA = a * v_data.a;
                }
                """,
        };
        _decals = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true,
            Mesh = new PlaneMesh { Size = Vector2.One }, InstanceCount = MaxZones + AuraRings.MaxRings, VisibleInstanceCount = 0,
        };
        parent.AddChild(new MultiMeshInstance3D
        {
            Name = "GroundZones",
            Multimesh = _decals,
            MaterialOverride = new ShaderMaterial { Shader = shader },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(new Vector3(-4096, -8, -4096), new Vector3(8192, 16, 8192)),
        });
    }

    /// <summary>
    /// A zone showed for the first time: its vfx key (or null), where its centre is on the ground, its radius in cells and whether it is a friend's (T-1092 batch b:
    /// its accent plays on it in its side's look).
    /// </summary>
    public event Action<string?, float, float, float, int, bool>? Shown;

    /// <summary>T-1092 batch b: the aura rings to draw with the decals, or null for none (set once the effects exist).</summary>
    public AuraRings? Auras { get; set; }

    /// <summary>Decals drawn this frame, zones and aura rings (for the scripted run and measuring).</summary>
    public int Count => _decals.VisibleInstanceCount;

    /// <summary>T-1092 batch b: aura rings drawn this frame.</summary>
    public int RingCount { get; private set; }

    /// <summary>The colour of a zone's side: teal for a friend's, red-orange for a foe's. Never shown without its pattern.</summary>
    public static Color ColorOf(bool friend) => friend ? FriendColor : FoeColor;

    /// <summary>Once a frame, at view time <paramref name="now"/>. A few comparisons when no zone and no aura is in view and none was drawn.</summary>
    public void Sync(double now)
    {
        var zones = _world.Zones;
        var rings = Auras?.Collect(_world.Entities, _world.OwnId) ?? 0;   // T-1092 batch c: the own ring is the one Reduced effects keeps
        if (zones.Count == 0 && rings == 0 && !_drawn) return;
        var count = 0;
        for (var i = 0; i < zones.Count && count < MaxZones; i++)
        {
            var zone = zones[i];
            var (x, z) = (zone.Cell.X + 0.5f, zone.Cell.Y + 0.5f);
            var y = _ground.At(x, z) + Lift;
            if (!zone.Announced)
            {
                zone.Announced = true;
                Shown?.Invoke(zone.Vfx, x, y, z, zone.Radius, zone.Friend);
            }
            var opacity = (float)zone.Opacity(now);
            if (opacity <= 0) continue;
            var side = zone.Side;
            _decals.SetInstanceTransform(count, new Transform3D(Basis.Identity.Scaled(new Vector3(side, 1, side)), new Vector3(x, y, z)));
            var color = ColorOf(zone.Friend);
            _decals.SetInstanceColor(count, new Color(color.R, color.G, color.B, side));
            _decals.SetInstanceCustomData(count, new Color(zone.Friend ? 1 : 0, (float)zone.FractionLeft(now), zone.Armed(now) ? 1 : 0, opacity));
            count++;
        }
        RingCount = 0;
        for (var i = 0; i < rings; i++)
        {
            var ring = Auras![i];
            var side = 2 * ring.Radius + 1;
            var y = _ground.At(ring.X, ring.Z) + Lift;
            _decals.SetInstanceTransform(count, new Transform3D(Basis.Identity.Scaled(new Vector3(side, 1, side)), new Vector3(ring.X, y, ring.Z)));
            var color = ColorOf(ring.Friend);
            _decals.SetInstanceColor(count, new Color(color.R, color.G, color.B, side));
            _decals.SetInstanceCustomData(count, new Color((ring.Friend ? 1 : 0) + RingMode, 1, 1, RingOpacity));
            count++;
            RingCount++;
        }
        _decals.VisibleInstanceCount = count;
        _drawn = count > 0;
    }
}
