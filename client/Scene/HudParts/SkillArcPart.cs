using System.Collections.Generic;
using Game.Client.Core;
using Game.Client.Core.Ui;
using Game.Client.Core.Ui.Kit;
using Game.Client.Scene.Kit;
using Godot;

namespace Game.Client.Scene.HudParts;

/// <summary>What a skill slot shows (T-1046). The HUD fills it from the skill bar's model, the bundle and what the client holds; the slot only draws it.</summary>
public struct SlotView
{
    /// <summary>The skill's name, or null for an empty slot.</summary>
    public string? Name;

    /// <summary>The icon's asset key, or null.</summary>
    public string? IconKey;

    /// <summary>The state to draw.</summary>
    public SlotState State;

    /// <summary>The share of the cooldown still to run, 0 to 1.</summary>
    public double Cooldown;

    /// <summary>The whole seconds of cooldown left.</summary>
    public int Seconds;

    /// <summary>The cost badge's words, or empty.</summary>
    public string Cost;
}

/// <summary>
/// The skill arc (T-1046, design D-1045): the Attack button in the corner and the skill slots on rings around it (<see cref="SkillArcLayout"/>). A slot is an icon
/// in a ring with its SP cost on a badge under it; a cooldown is a dark sweep with the whole seconds; not enough SP dims the icon and the badge reads "SP 26"; a
/// target out of range dims it under "Too far"; a skill that waits for its target has a dashed frame and "Tap a target"; an empty slot is a dashed outline. Every
/// state has words or a shape, never a colour alone. While a skill that is on the bar is dragged, the Attack button's place is the remove target.
/// </summary>
public sealed class SkillArcPart : HudPart
{
    private const int SweepSegments = 32;

    private readonly List<Button> _touch = new();
    private readonly SlotView[] _views;
    private readonly Texture2D?[] _pictures;
    private readonly HudText[] _costs, _labels, _letters, _seconds;
    private readonly Rect2[] _rects;
    private readonly int[] _steps;
    private readonly double[] _flashEnds;
    private readonly HudText _attackWord, _removeWord;
    private readonly Vector2[] _triangle = new Vector2[3];
    private readonly Vector2[] _triangleUv = new Vector2[3];
    private readonly Color[] _triangleColour = { HudInk.Sweep };
    private Rect2 _attack;
    private float _unit = 1;
    private bool _attackDown, _removeShown, _overRemove;
    private int _dragSource = -1, _dragOver = -1;
    private bool _flashing;

    /// <summary>An arc of <paramref name="slots"/> slots; <paramref name="attack"/> is what the Attack button does.</summary>
    public SkillArcPart(HudContext hud, int slots, Action attack) : base(hud)
    {
        slots = Math.Min(slots, SkillArcLayout.MaxSlots);
        _views = new SlotView[slots];
        _pictures = new Texture2D?[slots];
        _costs = new HudText[slots];
        _labels = new HudText[slots];
        _letters = new HudText[slots];
        _seconds = new HudText[slots];
        _rects = new Rect2[slots];
        _steps = new int[slots];
        _flashEnds = new double[slots];
        for (var i = 0; i < slots; i++)
        {
            _views[i].Cost = string.Empty;
            _views[i].State = SlotState.Empty;
            _costs[i] = NewText();
            _costs[i].Colour = HudInk.White;
            _labels[i] = NewText();
            _labels[i].Colour = HudInk.Cream;
            _letters[i] = NewText();
            _letters[i].Colour = HudInk.Ink;
            _seconds[i] = NewText(fast: true);
            _seconds[i].Colour = HudInk.White;
            _seconds[i].Outline = HudInk.Ink;
            // Pressed and the drag's input are wired by the HUD, which owns the skill bar's model.
            var button = new Button { ThemeTypeVariation = KitStyle.Bare, FocusMode = Control.FocusModeEnum.None, Visible = false };
            hud.Touch.AddChild(button);
            _touch.Add(button);
        }
        _attackWord = NewText();
        _attackWord.Colour = HudInk.White;
        _attackWord.Set(UiText.Attack);
        _removeWord = NewText();
        _removeWord.Colour = HudInk.White;
        _removeWord.Set(UiText.RemoveFromBar);
        _removeWord.Visible = false;
        AttackButton = hud.Target(attack);
        AttackButton.ButtonDown += () => SetAttackDown(true);
        AttackButton.ButtonUp += () => SetAttackDown(false);
        RemoveTarget = new Button { ThemeTypeVariation = KitStyle.Bare, FocusMode = Control.FocusModeEnum.None, Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        hud.Touch.AddChild(RemoveTarget);
    }

    /// <summary>The slots' touch targets, in order.</summary>
    public IReadOnlyList<Button> Slots => _touch;

    /// <summary>The Attack button's touch target.</summary>
    public Button AttackButton { get; }

    /// <summary>The remove target: over the Attack button's place, shown only while a skill that is on the bar is dragged. It takes no touch itself: the drag asks where the finger is.</summary>
    public Button RemoveTarget { get; }

    /// <summary>What slot <paramref name="index"/> shows.</summary>
    public SlotView View(int index) => _views[index];

    /// <summary>The words above slot <paramref name="index"/> ("Too far", "Tap a target"), or empty.</summary>
    public string LabelOf(int index) => _labels[index].Visible ? _labels[index].Text : string.Empty;

    /// <summary>A slot's square, in canvas units from the safe area's top left.</summary>
    public Rect2 SlotRect(int index) => _rects[index];

    /// <inheritdoc />
    protected override void OnShown(bool shown)
    {
        foreach (var button in _touch) button.Visible = shown;
        AttackButton.Visible = shown && !_removeShown;
        RemoveTarget.Visible = shown && _removeShown;
    }

    /// <summary>Puts the arc where the layout says.</summary>
    public void Layout(SkillArc arc)
    {
        _unit = Hud.Px(1, arc.Scale);
        Rect = HudContext.R(arc.Bounds);
        _attack = HudContext.R(arc.Attack);
        HudContext.Put(AttackButton, arc.Attack);
        HudContext.Put(RemoveTarget, arc.Attack);
        var small = Hud.FontPx(12, arc.Scale);
        for (var i = 0; i < _rects.Length; i++)
        {
            var shown = i < arc.Slots.Length;
            _touch[i].Visible = shown && Shown;
            if (!shown) continue;
            _rects[i] = HudContext.R(arc.Slots[i]);
            HudContext.Put(_touch[i], arc.Slots[i]);
            _costs[i].Style(Hud.Bold, small);
            _labels[i].Style(Hud.Bold, small);
            _letters[i].Style(Hud.Bold, Math.Max(8, Mathf.RoundToInt(_rects[i].Size.X * 0.36f)));
            _seconds[i].Style(Hud.Bold, Math.Max(8, Mathf.RoundToInt(_rects[i].Size.X * 0.36f)));
            _seconds[i].OutlineSize = Math.Max(2, Mathf.RoundToInt(3 * _unit));
            _seconds[i].Place(_rects[i], HorizontalAlignment.Center);
            _letters[i].Place(_rects[i], HorizontalAlignment.Center);
            Arrange(i);
        }
        _attackWord.Style(Hud.Bold, Hud.FontPx(13, arc.Scale));
        _removeWord.Style(Hud.Bold, Hud.FontPx(12, arc.Scale));
        var words = new Rect2(_attack.Position.X + 4 * _unit, _attack.Position.Y + _attack.Size.Y * 0.56f, _attack.Size.X - 8 * _unit, 18 * _unit);
        _attackWord.Place(words, HorizontalAlignment.Center);
        _removeWord.Place(words, HorizontalAlignment.Center);
        Hud.Dirty();
        Hud.DirtyFast();
    }

    /// <summary>Shows a slot. Redraws only what changed: the static canvas for the icon, the state and the words; the fast one for the sweep and the seconds.</summary>
    public void Set(int index, in SlotView view)
    {
        if (index < 0 || index >= _views.Length) return;
        ref var old = ref _views[index];
        var step = SkillSlotRules.SweepStep(view.Cooldown, SweepSegments * 2);
        if (step != _steps[index] || view.Seconds != old.Seconds)
        {
            _steps[index] = step;
            _seconds[index].Visible = view.Seconds > 0;
            _seconds[index].Set(view.Seconds > 0 ? view.Seconds.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty);
            Hud.DirtyFast();
        }
        var cost = view.Cost ?? string.Empty;
        if (old.Name == view.Name && old.IconKey == view.IconKey && old.State == view.State && old.Cost == cost)
        {
            old.Cooldown = view.Cooldown;
            old.Seconds = view.Seconds;
            return;
        }
        if (old.IconKey != view.IconKey || old.Name != view.Name) _pictures[index] = UiSkin.Current.Icon(view.IconKey);
        old = view;
        old.Cost = cost;
        Arrange(index);
        Hud.Dirty();
    }

    /// <summary>The icons load again (the theme's loader arrived).</summary>
    public void Reload()
    {
        for (var i = 0; i < _views.Length; i++)
        {
            _pictures[i] = UiSkin.Current.Icon(_views[i].IconKey);
            Arrange(i);
        }
        Hud.Dirty();
    }

    /// <summary>The drag's state: the slot it came from (dimmed), the slot under the finger (lit), whether the remove target shows and whether the finger is over it.</summary>
    public void SetDrag(int source, int over, bool removeShown, bool overRemove)
    {
        if (source == _dragSource && over == _dragOver && removeShown == _removeShown && overRemove == _overRemove) return;
        _dragSource = source;
        _dragOver = over;
        _removeShown = removeShown;
        _overRemove = overRemove;
        _attackWord.Visible = !removeShown;
        _removeWord.Visible = removeShown;
        AttackButton.Visible = Shown && !removeShown;
        RemoveTarget.Visible = Shown && removeShown;
        Hud.Dirty();
    }

    /// <summary>A press was taken: the slot flashes for a moment.</summary>
    public void Flash(int index, double now)
    {
        if (index < 0 || index >= _flashEnds.Length) return;
        _flashEnds[index] = now + 0.18;
        _flashing = true;
        Hud.Dirty();
    }

    /// <summary>Once a frame: ends a flash. One comparison while none runs.</summary>
    public void Tick(double now)
    {
        if (!_flashing) return;
        var any = false;
        for (var i = 0; i < _flashEnds.Length; i++)
        {
            if (_flashEnds[i] <= 0) continue;
            if (_flashEnds[i] <= now)
            {
                _flashEnds[i] = 0;
                Hud.Dirty();
            }
            else any = true;
        }
        _flashing = any;
    }

    private void SetAttackDown(bool down)
    {
        if (_attackDown == down) return;
        _attackDown = down;
        Hud.Dirty();
    }

    private Rect2 CostPill(int index)
    {
        var rect = _rects[index];
        var width = _costs[index].Natural + 12 * _unit;
        return new Rect2(rect.Position.X + (rect.Size.X - width) / 2, rect.End.Y - 6 * _unit, width, 15 * _unit);
    }

    private Rect2 LabelPill(int index)
    {
        var rect = _rects[index];
        var width = _labels[index].Natural + 12 * _unit;
        return new Rect2(rect.Position.X + (rect.Size.X - width) / 2, rect.Position.Y - 11 * _unit, width, 16 * _unit);
    }

    private void Arrange(int index)
    {
        var view = _views[index];
        var empty = view.State == SlotState.Empty || view.Name is null;
        _costs[index].Visible = !empty && view.Cost.Length > 0;
        _costs[index].Set(view.Cost);
        _costs[index].Colour = view.State == SlotState.NoSp ? HudInk.RefusalLine : HudInk.White;
        _costs[index].Place(CostPill(index), HorizontalAlignment.Center);
        var words = SkillSlotRules.Words(view.State);
        _labels[index].Visible = !empty && words.Length > 0;
        _labels[index].Set(words);
        _labels[index].Place(LabelPill(index), HorizontalAlignment.Center);
        _letters[index].Visible = !empty && _pictures[index] is null;
        _letters[index].Set(UiIcon.LetterOf(view.Name));
        _letters[index].Colour = SkillSlotRules.Dimmed(view.State) ? HudInk.Mute : HudInk.Ink;
    }

    /// <inheritdoc />
    public override void PaintUnder(HudCanvas canvas)
    {
        for (var i = 0; i < _views.Length; i++)
        {
            if (!_touch[i].Visible) continue;
            var rect = _rects[i];
            var view = _views[i];
            var tint = i == _dragSource ? HudInk.Faint : i == _dragOver ? new Color(0.55f, 1f, 0.85f) : _flashEnds[i] > 0 ? HudInk.Sun : Colors.White;
            if (view.State == SlotState.Empty || view.Name is null)
            {
                canvas.Piece(UiKeys.CellEmpty, rect, i == _dragOver ? tint : HudInk.Cream);
                continue;
            }
            canvas.Piece(UiKeys.SlotRing, rect, tint);
            if (view.State == SlotState.Waiting) canvas.Piece(UiKeys.CellEmpty, rect.Grow(4 * _unit), HudInk.Sun);
        }
        if (_removeShown)
        {
            canvas.Piece(UiKeys.ButtonDanger, _attack, _overRemove ? Colors.White : new Color(1, 1, 1, 0.82f));
            canvas.Piece(UiKeys.Glyphs.Trash, GlyphRect(), HudInk.White);
        }
        else
        {
            canvas.Piece(_attackDown ? UiKeys.AttackPressed : UiKeys.AttackUp, _attack);
            canvas.Piece(UiKeys.Glyphs.Hit, GlyphRect(), HudInk.White);
        }
    }

    private Rect2 GlyphRect()
    {
        var side = _attack.Size.X * 0.32f;
        return new Rect2(_attack.Position.X + (_attack.Size.X - side) / 2, _attack.Position.Y + _attack.Size.Y * 0.2f, side, side);
    }

    /// <inheritdoc />
    public override void PaintIcons(HudCanvas canvas)
    {
        for (var i = 0; i < _views.Length; i++)
        {
            if (!_touch[i].Visible || _views[i].Name is null || _pictures[i] is not { } picture) continue;
            var side = _rects[i].Size.X * 0.6f;   // a square inside the ring's cream circle
            var rect = new Rect2(_rects[i].Position + (_rects[i].Size - new Vector2(side, side)) / 2, new Vector2(side, side));
            UiIcon.Paint(canvas, rect, picture, string.Empty, 0, SkillSlotRules.Dimmed(_views[i].State) || i == _dragSource, false);
        }
    }

    /// <inheritdoc />
    public override void PaintOver(HudCanvas canvas)
    {
        for (var i = 0; i < _views.Length; i++)
        {
            if (!_touch[i].Visible) continue;
            if (_costs[i].Visible)
            {
                var pill = CostPill(i);
                var short_ = _views[i].State == SlotState.NoSp;
                canvas.Piece(UiKeys.TagPill, pill, short_ ? HudInk.Ink : HudInk.SpBadge);
                canvas.Piece(UiKeys.TagOutline, pill, short_ ? HudInk.RefusalLine : HudInk.Ink);
            }
            if (_labels[i].Visible) canvas.Piece(UiKeys.TagPill, LabelPill(i), HudInk.Ink);
        }
    }

    /// <inheritdoc />
    public override void PaintFast(HudCanvas canvas)
    {
        // The cooldown sweep: the part of the circle still to run is dark, clockwise from the top. Plain triangles that sample a white atlas piece, so they
        // share the atlas's draw call; the three arrays are reused, so a redraw allocates nothing.
        Texture2D? texture = null;
        var uv = Vector2.Zero;
        if (UiSkin.Current.TryMiddle(UiKeys.Dot, out var atlas, out var middle))
        {
            texture = atlas;
            uv = middle;
        }
        _triangleUv[0] = _triangleUv[1] = _triangleUv[2] = uv;
        for (var i = 0; i < _views.Length; i++)
        {
            if (!_touch[i].Visible || _steps[i] <= 0 || _views[i].Name is null) continue;
            var centre = _rects[i].GetCenter();
            var radius = _rects[i].Size.X * 0.45f;
            var total = SweepSegments * 2;
            var from = total - _steps[i];   // in half segments: the elapsed share is clear
            _triangle[0] = centre;
            for (var half = from; half < total; half += 2)
            {
                var end = Math.Min(total, half + 2);
                _triangle[1] = On(centre, radius, half / (float)total);
                _triangle[2] = On(centre, radius, end / (float)total);
                canvas.DrawPrimitive(_triangle, _triangleColour, _triangleUv, texture);
            }
        }
    }

    private static Vector2 On(Vector2 centre, float radius, float turn)
    {
        var angle = turn * Mathf.Tau - Mathf.Pi / 2;
        return centre + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
    }
}
