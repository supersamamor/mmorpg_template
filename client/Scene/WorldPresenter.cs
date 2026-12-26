using System;
using System.Collections.Generic;
using Game.Client.Core;
using Game.Client.Core.World;
using Game.Shared.Protocol;
using Game.Shared.World;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// Reads the view model and draws it, and nothing else: entity visuals, one batched layer of HP bars, one batched layer of the rings under the player and
/// under ground items this client may pick up (T-220: a ring each was one draw call, and a crowd fight leaves many drops), the tap marker and the target ring. It touches
/// only what changed, so a still scene costs a few comparisons (§9), and it allocates nothing per frame after warm-up.
/// </summary>
public sealed class WorldPresenter
{
    private const int MaxBars = 256;
    private const float BarHeight = (float)EntitySizing.DefaultBarHeight;   // an NPC's quest mark and a stall's sign: over a character-sized model
    private const float StatusMarkAbove = 0.22f;   // the status pips sit just above the HP bar
    private const float PipStep = 0.13f;           // T-1092 batch c: the distance between two pips in a row
    private const int MaxPipMarks = MaxBars * 2;   // T-1092 batch c: pips in view at once (up to StatusPips.MaxPips a head; a row is drawn whole or not at all)
    private const float CastBarAbove = 0.14f;      // the cast bar (T-502) sits just above the HP bar, filling left to right as the cast runs
    private const float QuestMarkAbove = 0.45f;    // the quest "!" (T-602) floats above an NPC, where an HP bar would be
    private const int MaxStalls = 12;              // T-1024: stalls drawn at once (a prop and a sign each); a plaza's stall zone holds fewer
    private const float StallSignAbove = 0.55f;    // the sign floats above the seller's head
    private const float StallInFront = 0.42f;      // the wares lie on the seller's own cell, on the camera's side of it

    private readonly WorldView _world;
    private readonly UiState _ui;
    private readonly IEntityVisualSource _visuals;
    private readonly ClientConfig _config;
    private readonly GroundHeights _ground;
    private readonly DetailPlanner _planner;
    private readonly Game.Client.Core.Theme.OutlinePlanner _outlines;
    private readonly MultiMesh _bars;
    private readonly MultiMesh _rings;
    private readonly MultiMesh _statusMarks;
    private readonly MultiMesh _castBars;
    private readonly MultiMesh _questMarks;
    private int _questMarksVersion = -1;
    private bool _questMarksDirty = true;
    private readonly MeshInstance3D _marker;
    private readonly MeshInstance3D _ring;
    private bool[] _fullRate = new bool[64];
    private bool _barsDirty;
    private bool _replan = true;
    private bool _sizesDirty = true;   // T-1043: a visual was taken or finished loading, so the models' sizes are read again
    private int _tall;                 // T-1043: entities whose model is tall enough to hide a character (nothing is checked per frame while 0)
    private int _uiVersion = -1;
    private int _visualVersion;
    private int _groundVersion;
    private long _frame;
    private readonly List<Corpse> _corpses = new();
    private readonly MultiMesh _stallCells;                 // T-1024: a tile on every walkable cell of the map's stall zones: one draw call
    private readonly List<GridCell> _stallCellList = new();
    private readonly Node3D _stallParent;
    private readonly List<StallMark> _stallMarks = new();   // T-1024: pooled, one per stall in view
    private int _stallCount;
    private bool _stallsDirty;

    /// <summary>Stalls drawn this frame (T-1024; for the scripted run and measuring).</summary>
    public int StallCount => _stallCount;

    /// <summary>The words of the signs drawn (for the scripted run).</summary>
    public IEnumerable<string> StallSigns
    {
        get
        {
            for (var i = 0; i < _stallCount; i++) yield return _stallMarks[i].Sign.Text;
        }
    }

    /// <summary>A death became visible (after its killing blow landed): world x, ground height, world z. The combat effects play there.</summary>
    public event Action<float, float, float>? DeathShown;

    /// <summary>A status started on an entity (T-501): status id, the entity (T-1092), world x, ground height, world z, and whether it is the own character. Its vfx plays there.</summary>
    public event Action<string, long, float, float, float, bool>? StatusStarted;

    /// <summary>Cast bars drawn above casters this frame (for the scripted run and measuring).</summary>
    public int CastBarCount => _castBars.VisibleInstanceCount;

    /// <summary>The quest log whose NPC markers are drawn (T-602); null draws none.</summary>
    public Game.Client.Core.Quests.QuestBook? Quests { get; set; }

    /// <summary>T-1090: the display bundle, for the animation of the skill an entity casts; null plays no cast clip.</summary>
    public Game.Client.Core.Bundle.DisplayBundle? Bundle { get; set; }

    /// <summary>Quest markers drawn above NPCs this frame (for the scripted run and measuring).</summary>
    public int QuestMarkCount => _questMarks.VisibleInstanceCount;

    /// <summary>Status markers drawn above other characters this frame (for the scripted run and measuring).</summary>
    public int StatusMarkCount => _statusMarks.VisibleInstanceCount;

    /// <summary>
    /// T-1092 batch c: says whether a status's theme look is a control (its pip is a diamond); null: none is. Set once the theme is loaded; asked once per status id.
    /// </summary>
    public Func<string, bool>? IsControlStatus { get; set; }

    private readonly Dictionary<string, bool> _controlStatuses = new(StringComparer.Ordinal);
    private readonly PipKind[] _pips = new PipKind[StatusPips.MaxPips];
    private Func<string, bool>? _isControlCached;

    /// <summary>Whether a status's look is a control, asked of <see cref="IsControlStatus"/> once per status id.</summary>
    private bool IsControl(string status)
    {
        if (_controlStatuses.TryGetValue(status, out var known)) return known;
        if (IsControlStatus is null) return false;   // not set yet: asked again once it is
        var control = IsControlStatus(status);
        _controlStatuses[status] = control;
        return control;
    }

    private IReadOnlyList<string>? _dressOverride;
    private int _dressEpoch;

    /// <summary>
    /// Measuring only (<c>--measure-dress</c>): every player is drawn wearing these item ids instead of what the server says, so a crowd's cost can be measured
    /// fully equipped without server changes. Null (the default) draws what the server says. Never set while playing.
    /// </summary>
    public IReadOnlyList<string>? DressOverride
    {
        get => _dressOverride;
        set
        {
            _dressOverride = value;
            _dressEpoch++;
            var entities = _world.Entities;
            for (var i = 0; i < entities.Count; i++) entities[i].LookDirty = true;
        }
    }

    /// <summary>
    /// Measuring only (<c>--measure-looks</c>, T-706): gives every player these looks instead of the server's, so a crowd of all different characters can be measured.
    /// Null (the default) draws what the server says. Never set while playing.
    /// </summary>
    public Func<EntityView, Game.Shared.Protocol.AppearanceRecord?>? LooksOverride { get; set; }

    // T-1100: an NPC with a look in the bundle is drawn like a player, by its ids from the bundle.
    private Game.Shared.Protocol.AppearanceRecord? LooksOf(EntityView entity) => LooksOverride is { } looks && entity.Kind == EntityKinds.Player ? looks(entity)
        : Bundle is { } bundle ? bundle.LooksOf(entity.Kind, entity.DisplayKey, entity.Appearance) : entity.Appearance;

    /// <summary>Measuring only: draws every player in these outfits instead of its own (T-708).</summary>
    public Func<EntityView, IReadOnlyList<Game.Shared.Protocol.ShownOutfit>>? OutfitOverride { get; set; }

    private IReadOnlyList<Game.Shared.Protocol.ShownOutfit> OutfitOf(EntityView entity) =>
        OutfitOverride is { } outfits && entity.Kind == EntityKinds.Player ? outfits(entity) : entity.Outfit;

    /// <summary>Measuring only: gives every visual back, so the next frame draws every entity anew (after a setting that decides the model changed).</summary>
    public void Redraw()
    {
        var entities = _world.Entities;
        for (var i = 0; i < entities.Count; i++)
        {
            if (entities[i].Visual is not IEntityVisual visual) continue;
            visual.SetOutline(false);
            _visuals.Release(visual);
            entities[i].Visual = null;
        }
        _replan = true;
    }

    /// <summary>Entities drawn with an outline after the last plan (for measuring, T-222).</summary>
    public int OutlinedCount { get; private set; }

    /// <summary>Corpses fading out after leaving view (for measuring).</summary>
    public int FadingCorpses => _corpses.Count;

    private readonly record struct Corpse(IEntityVisual Visual, double Start);

    /// <summary>Builds the bar layer and markers under <paramref name="parent"/>.</summary>
    public WorldPresenter(Node3D parent, ClientConfig config, WorldView world, UiState ui, IEntityVisualSource visuals, GroundHeights ground)
    {
        _config = config;
        _ground = ground;
        _planner = new DetailPlanner(config.Lod0Count, config.FullRateAnimatedCount);
        _outlines = new Game.Client.Core.Theme.OutlinePlanner(config.OutlineDistanceCells, config.OutlineMaxCount);
        _world = world;
        _ui = ui;
        _visuals = visuals;
        _stallParent = parent;

        var shader = new Shader
        {
            Code = """
                shader_type spatial;
                render_mode unshaded, cull_disabled, shadows_disabled;
                varying float fill;
                void vertex() {
                    fill = INSTANCE_CUSTOM.r;
                    vec3 center = MODEL_MATRIX[3].xyz;
                    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0], INV_VIEW_MATRIX[1], INV_VIEW_MATRIX[2], vec4(center, 1.0));
                }
                void fragment() {
                    ALBEDO = UV.x < fill ? vec3(0.25, 0.85, 0.3) : vec3(0.12, 0.12, 0.12);
                }
                """,
        };
        _bars = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true,
            Mesh = new QuadMesh { Size = new Vector2(0.9f, 0.1f) },
            InstanceCount = MaxBars,
            VisibleInstanceCount = 0,
        };
        parent.AddChild(new MultiMeshInstance3D
        {
            Multimesh = _bars,
            MaterialOverride = new ShaderMaterial { Shader = shader },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(new Vector3(-4096, -8, -4096), new Vector3(8192, 16, 8192)),
        });

        _rings = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = new TorusMesh { InnerRadius = 0.5f, OuterRadius = 0.62f, Rings = 20, RingSegments = 4 },
            InstanceCount = MaxBars,
            VisibleInstanceCount = 0,
        };
        parent.AddChild(new MultiMeshInstance3D
        {
            Multimesh = _rings,
            MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(new Vector3(-4096, -8, -4096), new Vector3(8192, 16, 8192)),
        });

        // Status markers (T-501): above every other character with a status. One multimesh, so one draw call for the whole crowd (ADR-002 row 164). The own
        // character's statuses are icons in the HUD instead. T-1092 batch c (D-1091 status rule 4): the single dot became up to 7 pips in a row, one per kind
        // (StatusPips): a diamond for a control, a triangle down for a debuff, up for a buff, each in its colour with a dark rim, so shape and colour both tell them.
        var dotShader = new Shader
        {
            Code = """
                shader_type spatial;
                render_mode unshaded, cull_disabled, shadows_disabled;
                varying float v_kind;
                void vertex() {
                    v_kind = INSTANCE_CUSTOM.r;
                    vec3 center = MODEL_MATRIX[3].xyz + INV_VIEW_MATRIX[0].xyz * INSTANCE_CUSTOM.g;   // its place in the row, sideways on the screen
                    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0], INV_VIEW_MATRIX[1], INV_VIEW_MATRIX[2], vec4(center, 1.0));
                }
                // 0 a diamond, 1 a triangle pointing down, 2 one pointing up: the distance outside the shape (below 0 inside), in quad units.
                float shape(vec2 p, float kind) {
                    if (kind < 0.5) return abs(p.x) + abs(p.y) - 0.46;
                    float y = kind < 1.5 ? -p.y : p.y;   // UV.y grows downwards: a debuff's point is at the bottom
                    return max(abs(p.x) * 1.73 - y - 0.26, y - 0.36);
                }
                void fragment() {
                    float d = shape(UV - vec2(0.5), v_kind);
                    if (d > 0.0) discard;
                    ALBEDO = d > -0.09 ? vec3(0.16, 0.1, 0.18) : COLOR.rgb;
                }
                """,
        };
        _statusMarks = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            UseCustomData = true,
            Mesh = new QuadMesh { Size = new Vector2(0.17f, 0.17f) },
            InstanceCount = MaxPipMarks,
            VisibleInstanceCount = 0,
        };
        parent.AddChild(new MultiMeshInstance3D
        {
            Multimesh = _statusMarks,
            MaterialOverride = new ShaderMaterial { Shader = dotShader },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(new Vector3(-4096, -8, -4096), new Vector3(8192, 16, 8192)),
        });

        // Cast bars (T-502): the HP bar's billboard shader again in amber, one multimesh for every caster in view, so one draw call and none when nobody casts.
        var castShader = new Shader
        {
            Code = """
                shader_type spatial;
                render_mode unshaded, cull_disabled, shadows_disabled;
                varying float fill;
                void vertex() {
                    fill = INSTANCE_CUSTOM.r;
                    vec3 center = MODEL_MATRIX[3].xyz;
                    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0], INV_VIEW_MATRIX[1], INV_VIEW_MATRIX[2], vec4(center, 1.0));
                }
                void fragment() {
                    ALBEDO = UV.x < fill ? vec3(1.0, 0.75, 0.2) : vec3(0.12, 0.12, 0.12);
                }
                """,
        };
        _castBars = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true,
            Mesh = new QuadMesh { Size = new Vector2(0.9f, 0.08f) },
            InstanceCount = MaxBars,
            VisibleInstanceCount = 0,
        };
        parent.AddChild(new MultiMeshInstance3D
        {
            Multimesh = _castBars,
            MaterialOverride = new ShaderMaterial { Shader = castShader },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(new Vector3(-4096, -8, -4096), new Vector3(8192, 16, 8192)),
        });

        // Quest markers (T-602): a "!" drawn by the shader above every NPC the server marks for this player, gold to offer a quest and green to turn one in. One
        // multimesh, so one draw call for all of them and none when no NPC is marked; it is rewritten only when the markers or the NPCs in view change.
        var questShader = new Shader
        {
            Code = """
                shader_type spatial;
                render_mode unshaded, cull_disabled, shadows_disabled;
                void vertex() {
                    vec3 center = MODEL_MATRIX[3].xyz;
                    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0], INV_VIEW_MATRIX[1], INV_VIEW_MATRIX[2], vec4(center, 1.0));
                }
                void fragment() {
                    vec2 p = UV;
                    bool bar = abs(p.x - 0.5) < 0.16 && p.y > 0.06 && p.y < 0.66;
                    bool dot = distance(p, vec2(0.5, 0.84)) < 0.14;
                    bool rim = (abs(p.x - 0.5) < 0.24 && p.y > 0.0 && p.y < 0.72) || distance(p, vec2(0.5, 0.84)) < 0.22;
                    if (!rim) discard;
                    ALBEDO = (bar || dot) ? COLOR.rgb : vec3(0.08, 0.06, 0.04);
                }
                """,
        };
        _questMarks = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = new QuadMesh { Size = new Vector2(0.32f, 0.62f) },
            InstanceCount = 64,
            VisibleInstanceCount = 0,
        };
        parent.AddChild(new MultiMeshInstance3D
        {
            Multimesh = _questMarks,
            MaterialOverride = new ShaderMaterial { Shader = questShader },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(new Vector3(-4096, -8, -4096), new Vector3(8192, 16, 8192)),
        });

        // Stall cells (T-1024): a flat tile, a little smaller than a cell, on each cell a stall may stand on, so a seller sees where to go. Nothing is drawn on a
        // map without a stall zone.
        _stallCells = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = new PlaneMesh { Size = new Vector2(0.86f, 0.86f) },
            InstanceCount = 64,
            VisibleInstanceCount = 0,
        };
        parent.AddChild(new MultiMeshInstance3D
        {
            Multimesh = _stallCells,
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(PlaceholderColors.QuestOffer, 0.38f),
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(new Vector3(-4096, -8, -4096), new Vector3(8192, 16, 8192)),
        });

        _marker = Disc(parent, 0.8f, PlaceholderColors.Marker);
        _ring = Disc(parent, 1.1f, PlaceholderColors.TargetRing);
    }

    /// <summary>Visuals currently at the full level of detail, and animated characters at the reduced rate (for measuring).</summary>
    public (int Lod0, int Lod1, int Reduced) DetailCounts()
    {
        int lod0 = 0, lod1 = 0, reduced = 0;
        for (var i = 0; i < _slots.Length && i < _world.Entities.Count; i++)
        {
            if (_slots[i] < 0) continue;
            if (_planner.LodOf(_slots[i]) == 0) lod0++;
            else lod1++;
            if (!_planner.FullRate(_slots[i])) reduced++;
        }
        return (lod0, lod1, reduced);
    }

    private int[] _slots = new int[64];

    /// <summary>Brings the screen up to date. Allocates nothing once visuals are pooled. <paramref name="dt"/> is the frame time in seconds.</summary>
    public void Sync(double dt)
    {
        _frame++;
        _visuals.Update();
        var removed = _world.Removed;
        for (var i = 0; i < removed.Count; i++)
        {
            var entity = removed[i];
            if (entity.Visual is IEntityVisual visual)
            {
                visual.SetOutline(false); // a corpse fading out, or a visual going back to the pool, is never outlined
                // A body that leaves view fades out instead of vanishing (§7.6); anything else goes back to the pool at once.
                if (entity.DeadShown) _corpses.Add(new Corpse(visual, Clocks.View()));
                else _visuals.Release(visual);
            }
            _barsDirty = true;
            _replan = true;
            _sizesDirty = true;
            _questMarksDirty = true;
            if (entity.Stall is not null) _stallsDirty = true;
        }
        if (removed.Count > 0) _world.ClearRemoved();

        if (_corpses.Count > 0) FadeCorpses(dt);

        var entities = _world.Entities;
        var ownId = _world.OwnId;
        if (_groundVersion != _ground.Version)
        {
            // The heights arrive a few frames after the scene: everything on the ground is placed again.
            _groundVersion = _ground.Version;
            for (var i = 0; i < entities.Count; i++) entities[i].PoseDirty = true;
            _barsDirty = true;
            _uiVersion = -1;
            _questMarksDirty = true;
            _stallsDirty = true;
            PlaceStallCells();
        }
        for (var i = 0; i < entities.Count; i++)
        {
            var entity = entities[i];
            if (entity.Visual is null)
            {
                entity.Visual = _visuals.Acquire(entity.Kind, entity.DisplayKey, LooksOf(entity));
                entity.PoseDirty = entity.LookDirty = true;
                _replan = true;
                _sizesDirty = true;
                if (entity.Kind == EntityKinds.Npc) _questMarksDirty = true;
            }
            var visual = (IEntityVisual)entity.Visual;
            if (entity.LookDirty)
            {
                visual.SetLook(new EntityLook(entity.Id == ownId, entity.DeadShown, entity.Mine));
                visual.SetOutfit(OutfitOf(entity)); // before the rest: one merge, not two
                visual.SetCharacter(entity.DisplayKey, LooksOf(entity)); // a job change puts the new job's look on the same body (T-706)
                // Worn equipment (T-403): the visual re-dresses only when the look counter moved, and swaps only the changed pieces.
                var worn = _dressOverride is not null && entity.Kind == EntityKinds.Player ? _dressOverride : entity.Worn;
                visual.SetGear(entity.Weapon, worn, unchecked(entity.LookVersion + _dressEpoch * 1_000_003));
                entity.LookDirty = false;
                _replan = true; // a death takes the outline off
                _barsDirty = true;
                if (entity.Kind == EntityKinds.Player) _stallsDirty = true;   // T-1024: a stall opened or closed (or anything else of its look changed: cheap enough)
            }
            if (entity.PoseDirty)
            {
                visual.SetPose((float)entity.X, _ground.At(entity.X, entity.Z), (float)entity.Z, (float)entity.Yaw);
                entity.PoseDirty = false;
                if (entity.Stall is not null) _stallsDirty = true;
                _replan = true; // distances to the player changed
                if (entity.Hp.HasValue || entity.Mine) _barsDirty = true; // bars and rings follow
            }
            visual.SetMotion(entity.IsWalking, entity.AttackCount, entity.HitCount,
                entity.CastSkill is null ? null : Game.Client.Core.Animation.AnimClips.HeldFor(Bundle?.Skill(entity.CastSkill)?.Animation));   // T-1090
            if (entity.StartedStatuses.Count > 0)
            {
                foreach (var status in entity.StartedStatuses)
                    StatusStarted?.Invoke(status, entity.Id, (float)entity.X, _ground.At(entity.X, entity.Z), (float)entity.Z, entity.Id == ownId);
                entity.StartedStatuses.Clear();
            }
            if (entity.DeathFxPending)
            {
                entity.DeathFxPending = false;
                DeathShown?.Invoke((float)entity.X, _ground.At(entity.X, entity.Z), (float)entity.Z);
            }
        }

        if (_visualVersion != _visuals.Version)
        {
            _visualVersion = _visuals.Version;
            _replan = true;
            _sizesDirty = true;
        }
        if (_sizesDirty) ReadSizes();
        if (_tall > 0) FadeTall(dt);
        if (_replan) Replan();
        for (var i = 0; i < entities.Count; i++)
            ((IEntityVisual)entities[i].Visual!).Animate(dt, _fullRate[i], _frame, _config.ReducedAnimationDivisor);

        if (_barsDirty) RewriteBars();
        SyncCasts();
        SyncMarkers();
        SyncQuestMarks();
        if (_stallsDirty) SyncStalls();
    }

    /// <summary>
    /// The stalls in view (T-1024): beside every player the server says has one open, the theme's stall model (<c>fallbacks.stall</c>, pooled like any visual) and
    /// its sign in words over the seller's head. Rewritten only when a stall opened, closed, moved into or out of view; at most <see cref="MaxStalls"/> are drawn.
    /// </summary>
    private void SyncStalls()
    {
        _stallsDirty = false;
        var entities = _world.Entities;
        var count = 0;
        for (var i = 0; i < entities.Count && count < MaxStalls; i++)
        {
            var entity = entities[i];
            if (entity.Stall is not { } sign || entity.DeadShown) continue;
            if (count == _stallMarks.Count)
            {
                var label = new Label3D
                {
                    Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                    FontSize = 40,
                    OutlineSize = 10,
                    PixelSize = 0.0075f,
                    Modulate = PlaceholderColors.QuestOffer,
                    OutlineModulate = new Color(0.08f, 0.06f, 0.04f),
                    Shaded = false,
                    DoubleSided = false,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    Visible = false,
                };
                _stallParent.AddChild(label);
                _stallMarks.Add(new StallMark(label));
            }
            var mark = _stallMarks[count++];
            mark.Prop ??= _visuals.Acquire(Game.Client.Core.Theme.ThemeCatalog.StallName, null);
            var ground = _ground.At(entity.X, entity.Z);
            mark.Prop.SetPose((float)entity.X, ground, (float)entity.Z + StallInFront, 0);
            var words = UiText.StallSign(sign);
            if (!ReferenceEquals(mark.Words, words))
            {
                mark.Words = words;
                mark.Sign.Text = words;
            }
            mark.Sign.Position = new Vector3((float)entity.X, ground + BarHeight + StallSignAbove, (float)entity.Z);
            mark.Sign.Visible = true;
        }
        for (var i = count; i < _stallMarks.Count; i++)
        {
            var mark = _stallMarks[i];
            if (mark.Prop is { } prop)
            {
                _visuals.Release(prop);
                mark.Prop = null;
            }
            mark.Sign.Visible = false;
        }
        _stallCount = count;
    }

    /// <summary>Stall cells painted on the ground (for the scripted run and measuring).</summary>
    public int StallCellCount => _stallCells.VisibleInstanceCount;

    /// <summary>The map changed: its stall zones' walkable cells are painted (none on a map without one). Display only: the server decides where a stall opens.</summary>
    public void ShowStallCells(Game.Client.Core.Bundle.MapData map)
    {
        _stallCellList.Clear();
        foreach (var zone in map.Zones)
        {
            if (zone.Kind != Game.Shared.Vocabulary.ZoneKinds.Stall) continue;
            for (var y = zone.Area.Y; y < zone.Area.Y + zone.Area.H; y++)
                for (var x = zone.Area.X; x < zone.Area.X + zone.Area.W; x++)
                    if (map.IsWalkable(x, y) && _stallCellList.Count < _stallCells.InstanceCount) _stallCellList.Add(new GridCell(x, y));
        }
        PlaceStallCells();
    }

    private void PlaceStallCells()
    {
        for (var i = 0; i < _stallCellList.Count; i++)
        {
            var (x, z) = (_stallCellList[i].X + 0.5f, _stallCellList[i].Y + 0.5f);
            _stallCells.SetInstanceTransform(i, new Transform3D(Basis.Identity, new Vector3(x, _ground.At(x, z) + 0.025f, z)));
        }
        _stallCells.VisibleInstanceCount = _stallCellList.Count;
    }

    /// <summary>One stall's drawing: the pooled model while a stall uses it, and its sign.</summary>
    private sealed class StallMark(Label3D sign)
    {
        public readonly Label3D Sign = sign;
        public IEntityVisual? Prop;
        public string? Words;
    }

    /// <summary>The quest "!" over every NPC in view the server marked for this player (T-602). Nothing per frame unless the markers or the NPCs in view changed.</summary>
    private void SyncQuestMarks()
    {
        var quests = Quests;
        var version = quests?.MarkersVersion ?? 0;
        if (!_questMarksDirty && _questMarksVersion == version) return;
        _questMarksDirty = false;
        _questMarksVersion = version;
        var count = 0;
        var entities = _world.Entities;
        for (var i = 0; quests is not null && i < entities.Count && count < _questMarks.InstanceCount; i++)
        {
            var entity = entities[i];
            if (entity.Kind != EntityKinds.Npc || quests.MarkerFor(entity.DisplayKey) is not { } marker) continue;
            _questMarks.SetInstanceTransform(count, new Transform3D(Basis.Identity,
                new Vector3((float)entity.X, _ground.At(entity.X, entity.Z) + BarHeight + QuestMarkAbove, (float)entity.Z)));
            _questMarks.SetInstanceColor(count, marker == Game.Shared.Vocabulary.QuestMarkers.TurnIn ? PlaceholderColors.QuestTurnIn : PlaceholderColors.QuestOffer);
            count++;
        }
        _questMarks.VisibleInstanceCount = count;
    }

    private void FadeCorpses(double dt)
    {
        var now = Clocks.View();
        var seconds = Math.Max(0.01, _config.CorpseFadeSeconds);
        for (var i = _corpses.Count - 1; i >= 0; i--)
        {
            var corpse = _corpses[i];
            var t = (float)((now - corpse.Start) / seconds);
            if (t >= 1f)
            {
                _visuals.Release(corpse.Visual);
                _corpses.RemoveAt(i);
                continue;
            }
            corpse.Visual.SetFade(t);
            corpse.Visual.Animate(dt, true, _frame, 1); // a dying body may still be going down
        }
    }

    /// <summary>Ranks the animated characters by distance to the player: the nearest few get the full level of detail, the nearest 40 the full animation rate (§9).</summary>
    private void Replan()
    {
        _replan = false;
        var entities = _world.Entities;
        if (entities.Count > _fullRate.Length)
        {
            Array.Resize(ref _fullRate, entities.Count * 2);
            Array.Resize(ref _slots, entities.Count * 2);
        }
        var own = _world.Own;
        var ox = own?.X ?? 0;
        var oz = own?.Z ?? 0;
        _planner.Begin();
        for (var i = 0; i < entities.Count; i++)
        {
            var entity = entities[i];
            if (((IEntityVisual)entity.Visual!).Animated)
            {
                var dx = entity.X - ox;
                var dz = entity.Z - oz;
                _slots[i] = _planner.Add(entity.Id, dx * dx + dz * dz);
            }
            else
            {
                _slots[i] = -1;
            }
        }
        _planner.Plan();
        for (var i = 0; i < entities.Count; i++)
        {
            var slot = _slots[i];
            _fullRate[i] = slot < 0 || _planner.FullRate(slot);
            if (slot >= 0) ((IEntityVisual)entities[i].Visual!).SetDetail(_planner.LodOf(slot));
        }

        // Outlines (T-222, ADR-003 point 2): alive characters, monsters, NPCs and ground items near the camera target, nearest first up to the count.
        _outlines.Begin();
        for (var i = 0; i < entities.Count; i++)
        {
            var entity = entities[i];
            var dx = entity.X - ox;
            var dz = entity.Z - oz;
            _outlines.Add(entity.Id, entity.Kind, entity.DeadShown || entity.Dead, dx * dx + dz * dz);
        }
        _outlines.Plan();
        for (var i = 0; i < entities.Count; i++) ((IEntityVisual)entities[i].Visual!).SetOutline(_outlines.Outlined(i));
        OutlinedCount = _outlines.OutlinedCount;
    }

    /// <summary>
    /// T-1043: every entity's model size, from its visual (0 while the model loads): the bars, marks, ring, numbers and taps follow it (<see cref="EntitySizing"/>).
    /// Only when a visual was taken, finished loading or left.
    /// </summary>
    private void ReadSizes()
    {
        _sizesDirty = false;
        var entities = _world.Entities;
        _tall = 0;
        for (var i = 0; i < entities.Count; i++)
        {
            var entity = entities[i];
            var visual = (IEntityVisual)entity.Visual!;
            if (entity.DisplayHeight != visual.Height || entity.DisplayRadius != visual.Radius)
            {
                entity.DisplayHeight = visual.Height;
                entity.DisplayRadius = visual.Radius;
                _barsDirty = true;
                _uiVersion = -1;
            }
            if (entity.Kind == EntityKinds.Monster && entity.DisplayHeight > EntitySizing.TallHeight) _tall++;
        }
    }

    /// <summary>
    /// T-1043 (§7.2 "Tall models"): a living monster whose model is tall becomes see-through while it stands between the fixed camera and a player's
    /// character, the client's own or another's, and whole again after. Entities times players, and only while a tall model is in view.
    /// </summary>
    private void FadeTall(double dt)
    {
        var entities = _world.Entities;
        for (var i = 0; i < entities.Count; i++)
        {
            var entity = entities[i];
            if (entity.Kind != EntityKinds.Monster || !(entity.DisplayHeight > EntitySizing.TallHeight)) continue;
            var hides = false;
            if (!entity.DeadShown)
                for (var p = 0; p < entities.Count && !hides; p++)
                {
                    var player = entities[p];
                    hides = player.Kind == EntityKinds.Player
                            && CameraMath.Hides(_config.CameraPitchDegrees, entity.X, entity.Z, entity.DisplayHeight, entity.DisplayRadius, player.X, player.Z, EntitySizing.TallHeight);
                }
            var next = CameraMath.Ease(entity.SeeThrough, hides ? _config.OccluderFade : 0, dt, _config.CameraZoneSeconds);
            if (next == entity.SeeThrough) continue;
            entity.SeeThrough = next;
            ((IEntityVisual)entity.Visual!).SetSeeThrough((float)next);
        }
    }

    /// <summary>Tall models drawn see-through this frame (for the scripted run and measuring).</summary>
    public int SeeThroughCount
    {
        get
        {
            var count = 0;
            var entities = _world.Entities;
            for (var i = 0; i < entities.Count; i++)
                if (entities[i].SeeThrough > 0) count++;
            return count;
        }
    }

    private static float BarTop(EntityView entity) => (float)EntitySizing.BarHeight(entity.DisplayHeight);

    private void RewriteBars()
    {
        _barsDirty = false;
        var entities = _world.Entities;
        var ownId = _world.OwnId;
        var count = 0;
        for (var i = 0; i < entities.Count && count < MaxBars; i++)
        {
            var entity = entities[i];
            if (entity.Hp is not { } hp || entity.Dead || (hp >= 1 && entity.Id != ownId)) continue;
            _bars.SetInstanceTransform(count, new Transform3D(Basis.Identity, new Vector3((float)entity.X, _ground.At(entity.X, entity.Z) + BarTop(entity), (float)entity.Z)));
            _bars.SetInstanceCustomData(count, new Color((float)hp, 0, 0, 0));
            count++;
        }
        _bars.VisibleInstanceCount = count;

        var rings = 0;
        for (var i = 0; i < entities.Count && rings < MaxBars; i++)
        {
            var entity = entities[i];
            var own = entity.Id == ownId;
            if (!own && !entity.Mine) continue;
            _rings.SetInstanceTransform(rings, new Transform3D(Basis.Identity, new Vector3((float)entity.X, _ground.At(entity.X, entity.Z) + 0.03f, (float)entity.Z)));
            _rings.SetInstanceColor(rings, own ? PlaceholderColors.Own : PlaceholderColors.ItemMine);
            rings++;
        }
        _rings.VisibleInstanceCount = rings;

        var marks = 0;
        var isControl = _isControlCached ??= IsControl;
        for (var i = 0; i < entities.Count && marks < MaxPipMarks; i++)
        {
            var entity = entities[i];
            if (entity.Statuses.Count == 0 || entity.Dead || entity.Id == ownId) continue;
            // T-1092 batch c: a row of pips centred over the head, sideways on the screen (the billboard's right is the camera's).
            var pips = StatusPips.Of(entity.Statuses, isControl, _pips);
            if (marks + pips > MaxPipMarks) break;   // no half rows
            var centre = new Vector3((float)entity.X, _ground.At(entity.X, entity.Z) + BarTop(entity) + StatusMarkAbove, (float)entity.Z);
            var transform = new Transform3D(Basis.Identity, centre);
            for (var p = 0; p < pips && marks < MaxPipMarks; p++)
            {
                var kind = _pips[p];
                _statusMarks.SetInstanceTransform(marks, transform);
                _statusMarks.SetInstanceColor(marks, kind == PipKind.Control ? PlaceholderColors.StatusControl : kind == PipKind.Debuff ? PlaceholderColors.StatusDebuff : PlaceholderColors.StatusBuff);
                _statusMarks.SetInstanceCustomData(marks, new Color((int)kind, (p - (pips - 1) * 0.5f) * PipStep, 0, 0));
                marks++;
            }
        }
        _statusMarks.VisibleInstanceCount = marks;
    }

    /// <summary>The cast bars: every caster in view, filled by how far its cast has run on the view clock. Does nothing while nobody casts.</summary>
    private void SyncCasts()
    {
        var casts = _world.Casts;
        if (casts.Count == 0 && _castBars.VisibleInstanceCount == 0) return;
        var now = Clocks.View();
        var count = 0;
        for (var i = 0; i < casts.Count && count < MaxBars; i++)
        {
            var cast = casts[i];
            if (_world.Find(cast.Caster) is not { Dead: false } entity) continue;
            _castBars.SetInstanceTransform(count, new Transform3D(Basis.Identity,
                new Vector3((float)entity.X, _ground.At(entity.X, entity.Z) + BarTop(entity) + CastBarAbove, (float)entity.Z)));
            _castBars.SetInstanceCustomData(count, new Color((float)cast.Fraction(now), 0, 0, 0));
            count++;
        }
        _castBars.VisibleInstanceCount = count;
    }

    private void SyncMarkers()
    {
        if (_uiVersion != _ui.Version)
        {
            _uiVersion = _ui.Version;
            if (_ui.Marker is { } cell)
            {
                _marker.Position = new Vector3(cell.X + 0.5f, _ground.At(cell.X + 0.5, cell.Y + 0.5) + 0.03f, cell.Y + 0.5f);
                _marker.Visible = true;
            }
            else
            {
                _marker.Visible = false;
            }
            _ring.Visible = _ui.Target.HasValue;
        }
        if (_ui.Target is { } target && _world.Find(target) is { } entity)
        {
            _ring.Position = new Vector3((float)entity.X, _ground.At(entity.X, entity.Z) + 0.04f, (float)entity.Z);
            var scale = (float)EntitySizing.RingScale(entity.DisplayRadius);   // T-1043: the ring is as wide as the body it is under
            if (_ring.Scale.X != scale) _ring.Scale = new Vector3(scale, 1, scale);
        }
    }

    private static MeshInstance3D Disc(Node3D parent, float size, Color color)
    {
        var node = new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(size, size) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = color, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        parent.AddChild(node);
        return node;
    }
}
