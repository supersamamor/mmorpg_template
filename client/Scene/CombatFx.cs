using System.Collections.Generic;
using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Combat;
using Game.Client.Core.Fx;
using Game.Client.Core.Theme;
using Game.Client.Core.World;
using Game.Shared.Protocol;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// Draws what a landed hit leaves behind (T-303, §7.6): floating damage numbers and small pooled effects at the hit, the death effect and the level-up effect.
/// Presentation only. Everything is pooled and capped, and a frame with nothing playing costs a few comparisons (§9 battery): no node is touched, nothing moves.
/// Numbers are anchored to the world through the camera on a canvas layer above the HUD, so their size is dp times the UI scale like the rest of the HUD.
/// All numbers are drawn by one canvas item, outlines first and then fills, each grouped by font size, so the engine batches them into a few draw
/// calls however many are up (T-220: a label each cost about two calls, up to 32 at the cap of 16, the largest part of a crowd fight's peak, §9).
/// <para>T-1092 (D-1091): an effect key whose theme entry is a <b>recipe</b> plays in the one effect batch (<see cref="FxBatch"/>, one draw call): a skill's hits
/// (the wire names the skill), a skill used that hit nothing (<c>uses</c>), a status that starts and a death; a key with a scene plays its scene as before.
/// <see cref="FxDirector"/> decides what plays (a bolt sets off on the swing, an area once per use); the half-pool rule counts the batch and the scenes together.</para>
/// <para>T-1092 batch c: a status whose recipe lasts keeps its look on its bearer while it lasts (<see cref="LastingLooks"/>: one per place, at most 8 on screen,
/// the own first), drawn in the same batch; Reduced effects (Options) keeps only the own character's lasting looks and drops the zones' accents.</para>
/// </summary>
public sealed partial class CombatFx
{
    // Sizes in dp at UI scale 1.
    private static readonly double[] FontDp = { 26, 38, 22, 26, 38, 22, 18, 26, 16 };
    private const double RiseDp = 56;
    private const double LaneDp = 34;
    private const float AnchorHeight = (float)EntitySizing.DefaultNumberHeight;
    private const float EffectHeight = 0.9f;

    private readonly ClientConfig _config;
    private readonly ClientSession _session;
    private readonly FollowCamera _camera;
    private readonly Hud _hud;
    private readonly ThemeCatalog _catalog;
    private readonly Node3D _parent;
    private readonly CanvasLayer _layer = new() { Layer = 1, Name = "DamageNumbers" };
    private readonly NumberCanvas _canvas;
    private readonly Drawn[] _drawn;
    private readonly int[] _fontSizes = new int[NumberStyles.Count];
    private int _outline;
    private readonly Dictionary<string, PackedScene?> _scenes = new();
    private readonly Dictionary<string, Stack<Fx>> _free = new();
    private readonly List<Fx> _active = new();
    private double _settingsScale = -1;
    private int _levelUpSerial;
    private int _shown;
    private readonly DisplayBundle? _bundle;
    private readonly FxBatchModel _fxModel;
    private readonly FxDirector _director;
    private readonly FxBatch _batch;
    private readonly Dictionary<string, FxLook?> _looks = new();   // T-1092: a key's recipe made ready once
    private readonly FxLook? _deathLook;
    private GroundHeights? _ground;
    private string? _fxMap;   // T-1092: the map the playing recipe effects belong to
    private readonly LastingLooks _lasting;   // T-1092 batch c
    private readonly System.Func<long, bool> _isParty;

    /// <summary>Builds the pools and listens for impacts. Call after the HUD exists so the numbers draw above it.</summary>
    public CombatFx(Node3D parent, ClientConfig config, ClientSession session, FollowCamera camera, Hud hud, ThemeCatalog catalog, DisplayBundle? bundle = null)
    {
        _bundle = bundle;
        _parent = parent;
        _config = config;
        _session = session;
        _camera = camera;
        _hud = hud;
        _catalog = catalog;
        _drawn = new Drawn[session.Numbers.Capacity];
        parent.AddChild(_layer);
        _canvas = new NumberCanvas(this) { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore, Name = "Numbers" };
        _layer.AddChild(_canvas);
        _levelUpSerial = session.Ui.LevelUpSerial;
        session.World.Combat.Impact += OnImpact;
        // T-1092: the recipe effects: one pool as large as the scenes' (max_effects), one multimesh, the half rule counted over both.
        _fxModel = new FxBatchModel(config.MaxEffects, LastingLooks.MaxShown);
        _lasting = new LastingLooks(status => _bundle?.Status(status)?.VfxKey is { } vfx ? LookOf(vfx) : null);
        _isParty = id => _session.Party.IsMember(id);
        _director = new FxDirector(_fxModel, config.MaxEffects, () => _active.Count);
        _batch = new FxBatch(parent, catalog, _fxModel.Sprites.Length);
        _deathLook = catalog.ResolveEffectRecipe(EffectNames.Death, out var death) ? FxLook.From(death) : null;
        session.World.Combat.Swing += OnSwing;
        session.World.Combat.Used += OnUsed;
        // Resolve the scenes now, on the main thread (they are tiny, and headless loading must stay on it, §7.7).
        foreach (var key in new[] { EffectNames.Hit, EffectNames.Crit, EffectNames.Death, EffectNames.LevelUp }) SceneOf(key);
    }

    /// <summary>Numbers actually on screen this frame (the others float over targets outside the view and are not drawn).</summary>
    public int Shown => _shown;

    /// <summary>Numbers drawn inside the screen less an <paramref name="inset"/> share on every side (for the scripted run's screenshot, which wants a fight in view).</summary>
    public int ShownInside(float inset)
    {
        var size = _layer.GetViewport().GetVisibleRect().Size;
        var count = 0;
        for (var i = 0; i < _shown; i++)
        {
            var centre = _drawn[i].Centre;
            if (centre.X > size.X * inset && centre.X < size.X * (1 - inset) && centre.Y > size.Y * inset && centre.Y < size.Y * (1 - inset)) count++;
        }
        return count;
    }

    /// <summary>Numbers drawn this frame and effects playing now, scenes and recipe effects together (for measuring).</summary>
    public (int Numbers, int Effects) Active => (_session.Numbers.ActiveCount, _active.Count + _fxModel.Count);

    /// <summary>Effects ever started (scenes and recipe effects), and numbers dropped for the cap (for measuring).</summary>
    public (long Effects, long NumbersDropped) Totals => (_started + _fxModel.Started, _session.Numbers.DroppedForCap);

    /// <summary>T-1092: recipe effects playing now, the sprites they draw this frame, and those started in all (for measuring and the scripted run).</summary>
    public (int Playing, int Sprites, long Started) Recipes => (_fxModel.Count, _batch.Count, _fxModel.Started);

    /// <summary>T-1092 batch c: lasting looks shown this frame, those that wanted to show before the cap, and starts merged into a skill's look (for measuring).</summary>
    public (int Shown, int Wanted, long Merged) Lasting => (_lasting.Count, _lasting.Wanted, _director.Merged);

    private long _started;

    /// <summary>Where the first drawn number is and what it looks like (for the scripted run's log).</summary>
    public string Describe()
    {
        if (_shown == 0) return "no number drawn";
        var d = _drawn[0];
        return $"number \"{d.Text}\" centred at {d.Centre} font {_fontSizes[(int)d.Style]} alpha {d.Alpha:0.00} scale {d.Scale:0.00} in tree {_canvas.IsVisibleInTree()}; viewport {_hud.Metrics.CanvasWidth:0}x{_hud.Metrics.CanvasHeight:0}";
    }

    /// <summary>A hit landed: show its effect. (The number is started by the session, from the same event.)</summary>
    private void OnImpact(in HitImpact impact)
    {
        if (impact.Kind == HitKind.Status) return;   // a status tick: its vfx played when the status started
        // T-1092: a skill's hit plays the skill's recipe in place of the plain hit effect (a bolt set off on its swing and has landed with it).
        if (impact.Skill is { } skillId && _bundle?.Skill(skillId) is { } skill && skill.Vfx is { } key && LookOf(key) is { } look)
        {
            // A miss shows only its number, except a chain's: the jump still happened, and the next hop leaves from the one it missed (batch b).
            if (impact.Kind == HitKind.Miss && look.Family != FxFamily.Chain) return;
            var own = impact.Side != HitSide.Other;
            var caster = _session.World.Find(impact.Attacker);
            var target = Place(impact.Target, impact.X, impact.Z, impact.Attacker, skill.AreaRadius, caster);   // batch b: from the attacker (a chain, a pull)
            var centre = skill.OnSelf && caster is not null ? Place(impact.Attacker, caster.X, caster.Z, impact.Attacker, skill.AreaRadius) : target;
            _director.Hit(look, impact.Attacker, skillId, centre, target, impact.At, own, impact.Target);
            return;
        }
        if (impact.Kind == HitKind.Miss) return;
        // Fights this client is not in only take half the effect pool, so a crowd cannot crowd out the player's own hits (and the draw calls stay down).
        if (impact.Side == HitSide.Other && _director.Busy >= _config.MaxEffects / 2) return;
        Spawn(impact.Kind == HitKind.Crit ? EffectNames.Crit : EffectNames.Hit, impact.X, impact.Z, impact.At, _config.EffectSeconds, 1f);
    }

    /// <summary>
    /// A status started on an entity (T-501): play its <c>vfx</c> asset key from the bundle once there, resolved through the theme chain (§7.7). A key no
    /// theme has plays nothing (the catalog warns once). Fights this client is not in take only half the effect pool, as hits do.
    /// </summary>
    /// <param name="auraRadius">T-1092 batch b: for an aura status, how far it reaches (the bundle's), so its start grows to the real square; 0 for any other.</param>
    public void OnStatusStarted(string? vfxKey, long bearer, float x, float y, float z, bool own, int auraRadius = 0)
    {
        if (vfxKey is not null && LookOf(vfxKey) is { } look)   // T-1092: a recipe plays on the bearer, in its side's colour where it touches the ground
        {
            var entity = _session.World.Find(bearer);
            _director.Status(look, FxPlace.At(x, y, z, HeightOf(entity), auraRadius, IsFriend(bearer)), Clocks.View(), own, bearer);
            return;
        }
        if (vfxKey is null || !_catalog.TryFind(vfxKey, out var path, out _)) return;
        if (!own && _director.Busy >= _config.MaxEffects / 2) return;
        SpawnPath(path, x, z, Clocks.View(), _config.LongEffectSeconds, 1.2f, y);
    }

    /// <summary>
    /// T-1081: a ground zone showed: play its skill's vfx key once at its centre, resolved like a status's (a key no theme has plays nothing). It takes only half
    /// the effect pool, as the fights of others do, so zones cannot crowd out the player's own hits. T-1092 batch b: a recipe (the zone accent) plays on the decal,
    /// over its <paramref name="radius"/> and in its side's look.
    /// </summary>
    public void OnZoneShown(string? vfxKey, float x, float y, float z, int radius = 0, bool friend = false)
    {
        if (vfxKey is not null && LookOf(vfxKey) is { } look)
        {
            _director.Zone(look, FxPlace.At(x, y, z, FxFamilies.DefaultHeight, radius, friend), Clocks.View());
            return;
        }
        if (vfxKey is null || !_catalog.TryFind(vfxKey, out var path, out _)) return;
        if (_director.Busy >= _config.MaxEffects / 2) return;
        SpawnPath(path, x, z, Clocks.View(), _config.LongEffectSeconds, 1.2f, y);
    }

    /// <summary>A death became visible: play the death effect where the body lies (T-1092: the theme's death recipe when it has one).</summary>
    public void OnDeath(float x, float y, float z)
    {
        if (_deathLook is { } look) _director.Death(look, FxPlace.At(x, y, z), Clocks.View());
        else Spawn(EffectNames.Death, x, z, Clocks.View(), _config.LongEffectSeconds, 1.4f, y);
    }

    /// <summary>T-1092: a skill's hit swung: a bolt sets off from its attacker and lands with the hit; batch b: a dash leaves from where its attacker stands.</summary>
    private void OnSwing(in SkillSwing swing)
    {
        if (_bundle?.Skill(swing.Skill) is not { Vfx: { } key } || LookOf(key) is not { } look || !FxDirector.PlaysOnSwing(look.Family)) return;
        var to = _session.World.Find(swing.Target);
        var place = new FxPlace((float)swing.FromX, GroundAt(swing.FromX, swing.FromZ), (float)swing.FromZ, (float)swing.ToX, GroundAt(swing.ToX, swing.ToZ), (float)swing.ToZ,
            HeightOf(to), 0, IsFriend(swing.Attacker));
        _director.Swing(look, place, swing.At, swing.ImpactAt, swing.Side != HitSide.Other);
    }

    /// <summary>
    /// T-1092: a skill used that hit nothing (a heal, a buff, a status-only or ground skill): its recipe plays on its target, or from its caster for a bolt, or round
    /// the caster for an area it used on itself. A key with only a scene plays nothing here (it never did).
    /// </summary>
    private void OnUsed(in SkillUseShown use)
    {
        if (_bundle?.Skill(use.Skill) is not { Vfx: { } key } skill || LookOf(key) is not { } look) return;
        var target = use.Target is { } id ? _session.World.Find(id) : null;
        // An area used on oneself plays round the caster; a warp (batch b) from where its caster stands to the cell the server says it went to.
        var (toX, toZ) = skill.OnSelf && skill.AreaRadius > 0 ? (use.FromX, use.FromZ) : look.Family == FxFamily.Warp ? (use.CellX, use.CellZ) : (use.X, use.Z);
        var place = new FxPlace((float)use.FromX, GroundAt(use.FromX, use.FromZ), (float)use.FromZ, (float)toX, GroundAt(toX, toZ), (float)toZ, HeightOf(target),
            skill.AreaRadius, IsFriend(use.Caster));
        _director.Use(look, place, use.At, use.Side != HitSide.Other, use.Target ?? 0);
    }

    /// <summary>
    /// T-1092, the scripted run's pictures only: plays <paramref name="vfxKey"/>'s recipe from <paramref name="caster"/> to <paramref name="target"/> (an area of
    /// <paramref name="radius"/> cells round the target) and holds the batch at <paramref name="share"/> of its life until <see cref="EndPreview"/>, so a screenshot
    /// shows it whatever the frame rate. False for a key with no recipe.
    /// </summary>
    /// <param name="hops">T-1092 batch b: for a chain, the targets its next hops go on to, in order (each hop from the one before).</param>
    public bool Preview(string vfxKey, EntityView caster, EntityView target, int radius, double share, IReadOnlyList<EntityView>? hops = null)
    {
        if (LookOf(vfxKey) is not { } look) return false;
        _fxModel.Clear();
        var now = Clocks.View();
        var flight = look.Family == FxFamily.Bolt ? 0.4 : 0;
        var friend = look.Family is FxFamily.Aura or FxFamily.Shield or FxFamily.Control ? IsFriend(target.Id) : IsFriend(caster.Id);   // a status's side is its bearer's
        var place = new FxPlace((float)caster.X, GroundAt(caster.X, caster.Z), (float)caster.Z, (float)target.X, GroundAt(target.X, target.Z), (float)target.Z, HeightOf(target),
            radius, friend);
        _fxModel.Play(look, place, now, flight);
        var last = target;
        for (var i = 0; look.Family == FxFamily.Chain && hops is not null && i < hops.Count; i++)
        {
            var next = hops[i];
            _fxModel.Play(look, new FxPlace((float)last.X, GroundAt(last.X, last.Z), (float)last.Z, (float)next.X, GroundAt(next.X, next.Z), (float)next.Z, HeightOf(next), 0,
                friend, i + 1), now);   // held at one moment, every hop shows at once
            last = next;
        }
        _holdAt = now + share * (FxFamilies.SecondsOf(look.Family) + flight);
        return true;
    }

    /// <summary>T-1092, the scripted run's pictures only: the theme's death recipe held mid-life on <paramref name="at"/>. False when the theme has none.</summary>
    public bool PreviewDeath(EntityView at)
    {
        if (_deathLook is not { } look) return false;
        _fxModel.Clear();
        var now = Clocks.View();
        _fxModel.Play(look, FxPlace.At((float)at.X, GroundAt(at.X, at.Z), (float)at.Z, HeightOf(at)), now);
        _holdAt = now + 0.35 * FxFamilies.SecondsOf(FxFamily.Death);
        return true;
    }

    /// <summary>T-1092: ends <see cref="Preview"/>.</summary>
    public void EndPreview()
    {
        _holdAt = null;
        _fxModel.Clear();
    }

    private double? _holdAt;

    /// <summary>T-1092: the family of an effect key's recipe, or null for a scene (for the scripted run's measuring).</summary>
    public FxFamily? FamilyOf(string vfxKey) => LookOf(vfxKey)?.Family;

    /// <summary>T-1092 batch c: where an effect key's recipe lasts (<c>head</c>, <c>body</c>, <c>ground</c>), or null for a one-shot or a scene (for the scripted run).</summary>
    public string? LastingOf(string vfxKey) => LookOf(vfxKey)?.Lasting;

    /// <summary>The recipe look of an effect key, made once; null for a key whose theme entry is a scene (or missing).</summary>
    private FxLook? LookOf(string key)
    {
        if (_looks.TryGetValue(key, out var known)) return known;
        var look = _catalog.TryFindRecipe(key, out var recipe) ? FxLook.From(recipe) : null;
        _looks[key] = look;
        return look;
    }

    /// <summary>
    /// Where a hit's effect plays: on the target's spot, its side from the attacker's (an area's edge is the attacker's colour); batch b: from <paramref name="from"/>
    /// (the attacker as drawn: where a chain or a pull's line starts) when it is in view.
    /// </summary>
    private FxPlace Place(long target, double x, double z, long attacker, int radius, EntityView? from = null)
    {
        var y = GroundAt(x, z);
        var height = HeightOf(_session.World.Find(target));
        if (from is null) return FxPlace.At((float)x, y, (float)z, height, radius, IsFriend(attacker));
        return new FxPlace((float)from.X, GroundAt(from.X, from.Z), (float)from.Z, (float)x, y, (float)z, height, radius, IsFriend(attacker));
    }

    /// <summary>
    /// D-1091 "Friend is from the viewer": this client's own side is players, except the other team on a war map (T-1026). Monsters are foes; an entity no longer in view
    /// counts as a foe. T-1092 batch b: the aura rings on the ground use it too.
    /// </summary>
    public bool IsFriend(long id) =>
        id == _session.World.OwnId || (_session.World.Find(id) is { Kind: EntityKinds.Player } && !_session.War.IsEnemy(id));

    private static float HeightOf(EntityView? entity) => entity is { DisplayHeight: > 0 } e ? (float)e.DisplayHeight : FxFamilies.DefaultHeight;

    private float GroundAt(double x, double z) => _ground?.At(x, z) ?? 0f;

    /// <summary>Once a frame, after the session and presenter ran. Does nothing when no number or effect is playing and no level was gained.</summary>
    public void Update(double now, GroundHeights ground)
    {
        _ground = ground;
        var ui = _session.Ui;
        if (ui.LevelUpSerial != _levelUpSerial)
        {
            _levelUpSerial = ui.LevelUpSerial;
            if (_session.World.Own is { } own) Spawn(EffectNames.LevelUp, own.X, own.Z, now, _config.LongEffectSeconds, 2f, ground.At(own.X, own.Z));
        }
        UpdateEffects(now);
        if (!ReferenceEquals(_fxMap, _session.World.MapId))
        {
            if (_fxMap is not null && !string.Equals(_fxMap, _session.World.MapId, System.StringComparison.Ordinal))
            {
                _fxModel.Clear();   // T-1092: a warp ends the old map's effects
                _director.Clear();
            }
            _fxMap = _session.World.MapId;
        }
        // T-1092 batch c: the lasting looks (a pass over the entities: one comparison for one with no status), Reduced effects from Options.
        var reduced = _hud.ReducedEffects;
        _lasting.Reduced = reduced;
        _director.Reduced = reduced;
        var lasting = _lasting.Collect(_session.World.Entities, _session.World.OwnId, _session.Ui.Target, _isParty, now, _hud.InView);
        if (_fxModel.Count > 0 || lasting > 0 || _batch.Count > 0)   // T-1092: nothing to do while no recipe effect plays (§9 battery)
        {
            _fxModel.Update(_holdAt ?? now);
            for (var i = 0; i < lasting; i++)
            {
                var shown = _lasting[i];
                var bearer = shown.Bearer;
                _fxModel.Loop(shown.Look, FxPlace.At((float)bearer.X, GroundAt(bearer.X, bearer.Z), (float)bearer.Z, HeightOf(bearer), 0, IsFriend(bearer.Id)), now - shown.Since,
                    (int)bearer.Id);
            }
            _batch.Sync(_fxModel);
        }
        UpdateNumbers(now);
    }

    // ---------------- numbers ----------------

    private void UpdateNumbers(double now)
    {
        var pool = _session.Numbers;
        if (!pool.Update(now))
        {
            if (_shown > 0) HideNumbers();
            return;
        }
        EnsureSettings();
        var slots = pool.Slots;
        var camera = _camera.Camera;
        var units = _hud.UnitsPerDp * _hud.Scale;
        var lifetime = pool.Lifetime;
        var canvas = _hud.Metrics.CanvasWidth > 0 ? new Vector2((float)_hud.Metrics.CanvasWidth, (float)_hud.Metrics.CanvasHeight) : _layer.GetViewport().GetVisibleRect().Size;
        var margin = (float)(LaneDp * 3 * units);
        _shown = 0;
        for (var i = 0; i < slots.Length; i++)
        {
            ref readonly var slot = ref slots[i];
            if (!slot.Active) continue;
            // T-1043: over a tall model the number starts higher (EntitySizing); a target that left view keeps the usual height.
            var anchor = _session.World.Find(slot.Target) is { } over ? (float)EntitySizing.NumberHeight(over.DisplayHeight) : AnchorHeight;
            var world = new Vector3((float)slot.X, anchor, (float)slot.Z);
            if (camera.IsPositionBehind(world)) continue;
            var t = (float)((now - slot.Start) / lifetime);
            var screen = camera.UnprojectPosition(world);
            if (screen.X < -margin || screen.Y < -margin || screen.X > canvas.X + margin || screen.Y > canvas.Y + margin) continue; // over a target outside the view: nothing to draw
            var rise = (float)(RiseDp * units) * (1f - (1f - t) * (1f - t)); // eases out
            var pop = NumberStyles.IsCrit(slot.Style) && t < 0.2f ? 1f + (0.2f - t) * 2.5f : 1f; // a crit lands with a small pop
            _drawn[_shown++] = new Drawn(
                slot.Text, slot.Style, new Vector2(screen.X + (float)(slot.Lane * LaneDp * units), screen.Y - rise), pop, t < 0.6f ? 1f : (1f - t) / 0.4f);
        }
        _canvas.Visible = _shown > 0;
        if (_shown > 0) _canvas.QueueRedraw();
    }

    /// <summary>One number to draw this frame: its text, style, centre on the canvas, crit pop scale and opacity.</summary>
    private readonly record struct Drawn(string Text, NumberStyle Style, Vector2 Centre, float Scale, float Alpha);

    /// <summary>Draws this frame's numbers: every outline, then every fill, each pass in font-size order, so equal glyph textures sit next to each other and batch.</summary>
    private void Draw(Control canvas)
    {
        var font = canvas.GetThemeDefaultFont();
        var outline = new Color(0, 0, 0, 0.9f);
        for (var pass = 0; pass < 2; pass++)
        {
            for (var style = 0; style < NumberStyles.Count; style++)
            {
                var size = _fontSizes[style];
                if (size <= 0) continue;
                for (var i = 0; i < _shown; i++)
                {
                    ref readonly var d = ref _drawn[i];
                    if ((int)d.Style != style) continue;
                    var extent = font.GetStringSize(d.Text, HorizontalAlignment.Left, -1, size);
                    var baseline = new Vector2(-extent.X / 2, font.GetAscent(size) - extent.Y / 2);
                    canvas.DrawSetTransform(d.Centre, 0, new Vector2(d.Scale, d.Scale));
                    if (pass == 0) canvas.DrawStringOutline(font, baseline, d.Text, HorizontalAlignment.Left, -1, size, _outline, new Color(outline, outline.A * d.Alpha));
                    else canvas.DrawString(font, baseline, d.Text, HorizontalAlignment.Left, -1, size, new Color(ColorOf(d.Style), d.Alpha));
                }
            }
        }
        canvas.DrawSetTransform(Vector2.Zero, 0, Vector2.One);
    }

    /// <summary>The one canvas item all numbers are drawn on.</summary>
    private sealed partial class NumberCanvas : Control
    {
        private readonly CombatFx _owner;

        public NumberCanvas(CombatFx owner) => _owner = owner;

        public override void _Draw() => _owner.Draw(this);
    }

    private void HideNumbers()
    {
        _canvas.Visible = false;
        _shown = 0;
    }

    /// <summary>The font sizes follow the UI scale: worked out again only when the player changes the size.</summary>
    private void EnsureSettings()
    {
        var scale = _hud.UnitsPerDp * _hud.Scale;
        if (scale == _settingsScale) return;
        _settingsScale = scale;
        for (var i = 0; i < NumberStyles.Count; i++) _fontSizes[i] = (int)System.Math.Round(FontDp[i] * scale);
        _outline = (int)System.Math.Max(2, System.Math.Round(4 * scale));
    }

    private static Color ColorOf(NumberStyle style)
    {
        if (NumberStyles.IsTaken(style)) return NumberStyles.IsCrit(style) ? new Color(1f, 0.35f, 0.25f) : NumberStyles.IsMiss(style) ? new Color(0.8f, 0.85f, 0.95f) : new Color(1f, 0.55f, 0.5f);
        if (NumberStyles.IsOther(style)) return new Color(0.82f, 0.82f, 0.82f);
        return NumberStyles.IsCrit(style) ? new Color(1f, 0.82f, 0.15f) : NumberStyles.IsMiss(style) ? new Color(0.8f, 0.85f, 0.95f) : Colors.White;
    }

    // ---------------- effects ----------------

    private void Spawn(string key, double x, double z, double now, double seconds, float scale, float? groundY = null)
    {
        if (!_catalog.ResolveEffect(key, out var resolved)) return;
        SpawnPath(resolved, x, z, now, seconds, scale, groundY);
    }

    /// <summary>Plays the effect scene at <paramref name="pooledKey"/> (a theme file path; the pool is per path).</summary>
    private void SpawnPath(string pooledKey, double x, double z, double now, double seconds, float scale, float? groundY = null)
    {
        if (_active.Count >= _config.MaxEffects) Retire(0); // the oldest ends early
        if (!_free.TryGetValue(pooledKey, out var free)) _free[pooledKey] = free = new Stack<Fx>();
        Fx fx;
        if (free.Count > 0)
        {
            fx = free.Pop();
        }
        else
        {
            var scene = SceneAt(pooledKey);
            if (scene is null) return;
            var node = scene.Instantiate<Node3D>();
            _parent.AddChild(node);
            fx = new Fx(node, pooledKey);
        }
        fx.Start = now;
        fx.Seconds = seconds;
        fx.Scale = scale;
        fx.Node.Position = new Vector3((float)x, (groundY ?? 0f) + EffectHeight, (float)z);
        fx.Node.Visible = true;
        _active.Add(fx);
        _started++;
        Apply(fx, 0f);
    }

    private PackedScene? SceneAt(string path)
    {
        if (_scenes.TryGetValue(path, out var cached)) return cached;
        var scene = ResourceLoader.Exists("res://" + path) ? ResourceLoader.Load<PackedScene>("res://" + path) : null;
        _scenes[path] = scene;
        return scene;
    }

    private PackedScene? SceneOf(string key)
    {
        if (_scenes.TryGetValue(key, out var cached)) return cached;
        PackedScene? scene = null;
        if (_catalog.ResolveEffect(key, out var path)) scene = ResourceLoader.Load<PackedScene>("res://" + path);
        _scenes[key] = scene;
        return scene;
    }

    private void UpdateEffects(double now)
    {
        for (var i = _active.Count - 1; i >= 0; i--)
        {
            var fx = _active[i];
            var t = (float)((now - fx.Start) / fx.Seconds);
            if (t >= 1f)
            {
                Retire(i);
                continue;
            }
            Apply(fx, t);
        }
    }

    // A pop: it swells quickly and shrinks away, so it needs no transparency and no animation player.
    private static void Apply(Fx fx, float t)
    {
        var size = fx.Scale * (t < 0.3f ? 0.4f + t / 0.3f * 0.8f : 1.2f * (1f - (t - 0.3f) / 0.7f));
        size = Mathf.Max(size, 0.001f);
        fx.Node.Scale = new Vector3(size, size, size);
    }

    private void Retire(int index)
    {
        var fx = _active[index];
        _active.RemoveAt(index);
        fx.Node.Visible = false;
        _free[fx.Key].Push(fx);
    }

    private sealed class Fx
    {
        public Fx(Node3D node, string key)
        {
            Node = node;
            Key = key;
        }

        public Node3D Node { get; }
        public string Key { get; }
        public double Start;
        public double Seconds;
        public float Scale;
    }
}
