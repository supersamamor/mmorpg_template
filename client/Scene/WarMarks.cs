using Game.Client.Core.Bundle;
using Game.Client.Core.War;
using Game.Client.Core.World;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// What a guild war draws in the world (T-1026, ARCHITECTURE §7.4), from the map's zones in the display bundle and what the server says of the match:
/// <list type="bullet">
/// <item><b>Zones on the ground</b>: a tile on every walkable cell of the map's <c>capture</c> and <c>team_base</c> zones. A base has its team's colour and
/// shape; a capture point has its holder's, or a grey ring while nobody holds it. One multimesh: one draw call, none on a map without such zones.</item>
/// <item><b>Team marks</b>: over every fighter of the match in view, its team's shape in its team's colour. One multimesh: one more draw call, none outside a
/// match.</item>
/// </list>
/// A team is a colour <b>and</b> a shape, drawn by one shader from the instance's custom data: team 1 is blue and round, team 2 orange and square, nobody a
/// grey ring. So the two are told apart without colour. Display only: who holds a point and who is on which team are the server's. The tiles are rewritten
/// when the map, the ground's heights or a holder changes; the marks only while the character is inside a match (at most 64 instances a frame, no allocation).
/// </summary>
public sealed class WarMarks
{
    private const int MaxTiles = 256;
    private const int MaxMarks = 64;
    private const float MarkAbove = 0.62f;   // over the HP bar and the status dot

    private static readonly Color Blue = new(0.16f, 0.47f, 0.86f);
    private static readonly Color Orange = new(0.95f, 0.55f, 0.1f);
    private static readonly Color Grey = new(0.78f, 0.8f, 0.84f);

    private readonly WorldView _world;
    private readonly WarBook _war;
    private readonly GroundHeights _ground;
    private readonly MultiMesh _tiles;
    private readonly MultiMesh _marks;
    private readonly List<(GridCell Cell, int Point, int Team)> _cells = new();   // Point: the capture point's number, or 0 for a base cell of Team
    private int _warVersion = -1;
    private int _groundVersion = -1;
    private bool _marksShown;

    /// <summary>Builds the two multimeshes (empty) under <paramref name="parent"/>.</summary>
    public WarMarks(Node3D parent, WorldView world, WarBook war, GroundHeights ground)
    {
        _world = world;
        _war = war;
        _ground = ground;
        // The shape is the instance's custom red: 0 a ring, 1 a disc, 2 a square with a hollow middle. The colour is the instance's.
        const string shape = """
            float mark(vec2 uv, float kind) {
                vec2 p = uv - vec2(0.5);
                float r = length(p);
                float box = max(abs(p.x), abs(p.y));
                if (kind > 1.5) return (box < 0.46 && box > 0.24) ? 1.0 : 0.0;
                if (kind > 0.5) return r < 0.44 ? 1.0 : 0.0;
                return (r < 0.44 && r > 0.36) ? 1.0 : 0.0;
            }
            """;
        var tileShader = new Shader
        {
            Code = "shader_type spatial;\nrender_mode unshaded, cull_disabled, shadows_disabled, blend_mix;\nvarying float v_team;\n" + shape + """
                void vertex() { v_team = INSTANCE_CUSTOM.r; }
                void fragment() {
                    float a = mark(UV, v_team);
                    if (a < 0.5) discard;
                    ALBEDO = COLOR.rgb;
                    ALPHA = 0.62;
                }
                """,
        };
        var markShader = new Shader
        {
            Code = "shader_type spatial;\nrender_mode unshaded, cull_disabled, shadows_disabled;\nvarying float v_team;\n" + shape + """
                void vertex() {
                    v_team = INSTANCE_CUSTOM.r;
                    vec3 center = MODEL_MATRIX[3].xyz;
                    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0], INV_VIEW_MATRIX[1], INV_VIEW_MATRIX[2], vec4(center, 1.0));
                }
                void fragment() {
                    vec2 p = UV - vec2(0.5);
                    float rim = v_team > 1.5 ? max(abs(p.x), abs(p.y)) : length(p);
                    if (rim > 0.5) discard;
                    ALBEDO = mark(UV, v_team) > 0.5 ? COLOR.rgb : vec3(0.06, 0.06, 0.08);
                }
                """,
        };
        _tiles = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true,
            Mesh = new PlaneMesh { Size = new Vector2(0.9f, 0.9f) }, InstanceCount = MaxTiles, VisibleInstanceCount = 0,
        };
        _marks = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true,
            Mesh = new QuadMesh { Size = new Vector2(0.3f, 0.3f) }, InstanceCount = MaxMarks, VisibleInstanceCount = 0,
        };
        foreach (var (mesh, shader) in new[] { (_tiles, tileShader), (_marks, markShader) })
            parent.AddChild(new MultiMeshInstance3D
            {
                Multimesh = mesh,
                MaterialOverride = new ShaderMaterial { Shader = shader },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                CustomAabb = new Aabb(new Vector3(-4096, -8, -4096), new Vector3(8192, 16, 8192)),
            });
    }

    /// <summary>Tiles painted on the ground (for the scripted run and measuring).</summary>
    public int TileCount => _tiles.VisibleInstanceCount;

    /// <summary>Team marks drawn this frame (for the scripted run and measuring).</summary>
    public int MarkCount => _marks.VisibleInstanceCount;

    /// <summary>The colour of a team: blue for 1, orange for 2, grey for nobody. Never shown without the team's shape.</summary>
    public static Color ColorOf(int team) => team == WarTeams.First ? Blue : team == WarTeams.Second ? Orange : Grey;

    /// <summary>The map changed: the walkable cells of its capture points and team bases are listed (none on any other map).</summary>
    public void ShowZones(MapData map)
    {
        _cells.Clear();
        var point = 0;
        foreach (var zone in map.Zones)
        {
            var capture = zone.Kind == ZoneKinds.Capture;
            if (!capture && zone.Kind != ZoneKinds.TeamBase) continue;
            if (capture) point++;
            for (var y = zone.Area.Y; y < zone.Area.Y + zone.Area.H; y++)
                for (var x = zone.Area.X; x < zone.Area.X + zone.Area.W; x++)
                    if (map.IsWalkable(x, y) && _cells.Count < MaxTiles) _cells.Add((new GridCell(x, y), capture ? point : 0, capture ? 0 : zone.Team));
        }
        _warVersion = -1;
    }

    /// <summary>Once a frame: the tiles when something about them changed, the team marks while inside a match. Two comparisons on a map without a war.</summary>
    public void Sync()
    {
        if (_cells.Count == 0 && !_marksShown && !_war.InMatch)
        {
            if (_tiles.VisibleInstanceCount != 0) _tiles.VisibleInstanceCount = 0;
            return;
        }
        if (_warVersion != _war.Version || _groundVersion != _ground.Version)
        {
            _warVersion = _war.Version;
            _groundVersion = _ground.Version;
            PlaceTiles();
        }
        PlaceMarks();
    }

    private void PlaceTiles()
    {
        var points = _war.Points;
        for (var i = 0; i < _cells.Count; i++)
        {
            var (cell, point, team) = _cells[i];
            if (point > 0)
            {
                team = WarTeams.None;
                for (var p = 0; p < points.Count; p++)
                    if (points[p].Number == point) team = points[p].Holder;
            }
            var (x, z) = (cell.X + 0.5f, cell.Y + 0.5f);
            _tiles.SetInstanceTransform(i, new Transform3D(Basis.Identity, new Vector3(x, _ground.At(x, z) + 0.03f, z)));
            _tiles.SetInstanceColor(i, ColorOf(team));
            _tiles.SetInstanceCustomData(i, new Color(team, 0, 0, 0));
        }
        _tiles.VisibleInstanceCount = _cells.Count;
    }

    private void PlaceMarks()
    {
        var count = 0;
        if (_war.InMatch && _war.Result is null)
        {
            var entities = _world.Entities;
            for (var i = 0; i < entities.Count && count < MaxMarks; i++)
            {
                var entity = entities[i];
                var team = _war.TeamOf(entity.Id);
                if (team == WarTeams.None || entity.DeadShown) continue;
                var height = entity.DisplayHeight > 0 ? (float)entity.DisplayHeight : (float)EntitySizing.DefaultBarHeight;
                _marks.SetInstanceTransform(count, new Transform3D(Basis.Identity, new Vector3((float)entity.X, _ground.At(entity.X, entity.Z) + height + MarkAbove, (float)entity.Z)));
                _marks.SetInstanceColor(count, ColorOf(team));
                _marks.SetInstanceCustomData(count, new Color(team, 0, 0, 0));
                count++;
            }
        }
        _marks.VisibleInstanceCount = count;
        _marksShown = count > 0;
    }
}
