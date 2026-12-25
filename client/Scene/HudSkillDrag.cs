using Game.Client.Core;
using Game.Client.Core.Net;
using Game.Client.Core.Ui;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// T-816: dragging a skill from the Skills panel onto the skill bar, and taking one off. The same lift rules as the bar's own drag (T-815, <see cref="HotbarDrag"/>):
/// a finger resting on a learned active skill's row for the long-press time lifts it, a quick tap is still the row's press (it selects the row), and once lifted the
/// lift is never a press. While a row is lifted the panel turns see-through, so the bar it lies over shows on every phone, and its scroll stands still. The same ghost
/// follows the finger and the same order store keeps the result. While any skill that is on the bar is dragged, the remove target shows in the Attack button's
/// place (T-1046; it was the Skills button, which the HUD no longer has): a drop there takes the skill off the bar (it stays learned).
/// </summary>
public sealed partial class Hud
{
    private HotbarDrag? _rowDrag;
    private string? _rowSkill;      // the skill of the row held or lifted
    private bool _rowOnBar;         // it was on the bar when it was lifted: the remove target shows
    private int _rowScroll;         // the panel's scroll when the finger came down: a lift holds it there
    private bool _overRemove;       // the finger is over the remove target
    private bool _removeShown;
    private bool _rowSample;        // the layout check's lift: no learned skill behind it

    /// <summary>Hooks the Skills panel's rows to the drag (once, from the constructor).</summary>
    private void WireRowDrag(ClientConfig config)
    {
        _rowDrag = new HotbarDrag(config.LongPressSeconds, 0);   // the bar's hold and slop (T-815): one long press in the game
        if (_skillPanel is null) return;
        _skillPanel.RowInput = OnRowInput;
        _skillPanel.SwallowRowPress = () => _rowDrag.SwallowPress();
    }

    /// <summary>A drag of either kind is under way.</summary>
    private bool AnyDrag => _drag.Dragging || _rowDrag is { Dragging: true };

    /// <summary>The slot the dragged skill came from (dimmed while dragged), or -1.</summary>
    private int DragSourceSlot =>
        _drag.Dragging ? _drag.Source
        : _rowDrag is { Dragging: true } && _rowSkill is not null && _session is not null ? _session.Hotbar.ShownIndex(_session.Skills.SlotOf(_rowSkill))   // T-1082: -1 when on another page
        : -1;

    /// <summary>The remove target shows: a skill that is on the bar is being dragged.</summary>
    private bool RemoveTargetShown => _drag.Dragging || (_rowDrag is { Dragging: true } && _rowOnBar);

    /// <summary>A row's pointer events (mouse, and a phone's touch as the engine sends it to a button).</summary>
    private void OnRowInput(int index, Button row, InputEvent input)
    {
        if (_rowDrag is null || _skillPanel is null || _session is null) return;
        switch (input)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } button:
                var at = row.GetGlobalRect().Position + button.Position;
                if (button.Pressed)
                {
                    CancelDrag(animate: false);
                    CancelRowDrag(animate: false);
                    _rowSkill = _skillPanel.RowSkill(index);
                    var can = _rowSkill is not null && _session.Skills.CanPlace(_rowSkill) && _session.Connection.Phase == ConnectionPhase.Online;
                    _rowScroll = _skillPanel.ScrollValue;
                    _rowDrag.Down(index, can, at.X, at.Y, Clocks.View());
                }
                else
                {
                    RowPointer(at);
                    EndRowDrag();
                }
                break;
            case InputEventMouseMotion motion:
                RowPointer(row.GetGlobalRect().Position + motion.Position);
                // Lifted, the motion is the drag's alone: the scroll container never sees it, so it cannot scroll under the finger.
                if (_rowDrag.Dragging) row.AcceptEvent();
                break;
        }
    }

    /// <summary>
    /// The pointer is at <paramref name="at"/> while a row is held or lifted: the ghost follows it, the slot under it is lit, and the remove target lights when the
    /// finger is over it. Allocates nothing (measured by the ui run). Public for the scripted runs.
    /// </summary>
    public void RowPointer(Vector2 at)
    {
        if (_rowDrag is null) return;
        _rowDrag.MoveTo(at.X, at.Y);
        if (!_rowDrag.Dragging) return;
        PlaceGhost(at);
        var over = SlotUnder(at);
        var remove = over < 0 && _rowOnBar && OverRemove(at);
        if (over == _dragOver && remove == _overRemove) return;
        _dragOver = over;
        _overRemove = remove;
        _hotbarVersion = -1;
    }

    /// <summary>Once a frame: a held row becomes a lift; a hold whose scroll moved gives up (the scroll wins until the lift); a lift whose panel closed ends.</summary>
    private void TickRowDrag()
    {
        if (_rowDrag is null || _skillPanel is null || _session is null || _rowDrag.Source < 0) return;
        var online = _session.Connection.Phase == ConnectionPhase.Online;
        if (_rowDrag.Dragging)
        {
            if (!_skillPanel.Open || (!_rowSample && (!online || _rowSkill is null || !_session.Skills.CanPlace(_rowSkill))))
            {
                CancelRowDrag(animate: false);
                return;
            }
            _skillPanel.ScrollValue = _rowScroll;   // a fling started before the lift stops where the finger lifted the row
            // T-1046: the layout check's lift follows its target: the panel's own bar is placed a frame after the panel opens.
            if (_rowSample) RowPointer(RowSamplePoint(_rowSampleOver));
            return;
        }
        if (_rowDrag.Holding && (!_skillPanel.Open || !online || _skillPanel.ScrollValue != _rowScroll || _rowSkill is null || !_session.Skills.CanPlace(_rowSkill)))
        {
            _rowDrag.Cancel();
            return;
        }
        if (!_rowDrag.Tick(Clocks.View())) return;
        StartRowGhost(_bundle?.NameOf(_rowSkill) ?? string.Empty, _session.Skills.SlotOf(_rowSkill!) >= 0);
        _session.SkillDragStarted();   // as on the bar: a skill waiting for its target stops waiting
        RowDragStarts++;
    }

    /// <summary>The row is lifted: the ghost (a slot's size, the slots' fitted font) appears over the finger and the panel turns see-through.</summary>
    private void StartRowGhost(string name, bool onBar)
    {
        _ghostTween?.Kill();
        _ghost.Scale = Vector2.One;   // T-816: a drop on Remove shrinks it
        _rowOnBar = onBar;
        var size = _arc.Slots.Count > 0 ? _arc.Slots[0].CustomMinimumSize : new Vector2(64, 64) * (float)(_metrics.UnitsPerDp * _scale);
        _ghost.Text = name;
        _ghost.CustomMinimumSize = size;
        if (name.Length > 0 && _arc.Slots.Count > 0) FitSlotFont(_ghost, name);
        else _ghost.AddThemeFontSizeOverride("font_size", _slotFontPx);
        _ghost.Size = size;
        _ghost.Modulate = Colors.White;
        _ghost.Visible = true;
        _skillPanel?.SetLifted(true);
        var at = new Vector2((float)_rowDrag!.X, (float)_rowDrag.Y);
        PlaceGhost(at);
        _dragOver = SlotUnder(at);
        _overRemove = _dragOver < 0 && _rowOnBar && OverRemove(at);
        _hotbarVersion = -1;
        Tap();
    }

    /// <summary>The finger lifted a lifted row: on a slot it takes the slot, on the remove target it comes off the bar, anywhere else nothing changes.</summary>
    private void EndRowDrag()
    {
        if (_rowDrag is null) return;
        var at = new Vector2((float)_rowDrag.X, (float)_rowDrag.Y);
        var row = _rowDrag.Source;
        var was = _rowDrag.Dragging;
        _rowDrag.Up(-1);   // judged here: the row drag's source is a row, not a slot
        if (!was || _rowSkill is null || _session is null) return;
        var over = SlotUnder(at);
        var remove = over < 0 && _rowOnBar && OverRemove(at);
        _skillPanel?.SetLifted(false);
        if (over >= 0 && _session.PlaceSkillOnBar(_rowSkill, _session.Hotbar.BarIndex(over)))   // T-1082: a slot of the page shown
        {
            RowDrops++;
            EndGhostOn(over);
            return;
        }
        if (remove && _session.Skills.SlotOf(_rowSkill) is var slot and >= 0 && _session.TakeSkillOffBar(slot))
        {
            DragRemoves++;
            EndGhostOnRemove();
            return;
        }
        DragCancels++;
        AnimateRowCancel(row);
    }

    /// <summary>Ends a held or lifted row without a drop; <paramref name="animate"/>: the skill floats back to its row and fades.</summary>
    private void CancelRowDrag(bool animate)
    {
        if (_rowDrag is null) return;
        var row = _rowDrag.Source;
        var was = _rowDrag.Dragging;
        _rowDrag.Cancel();
        if (!was) return;
        _rowSample = false;
        _skillPanel?.SetLifted(false);
        DragCancels++;
        if (animate) AnimateRowCancel(row);
        else
        {
            _ghostTween?.Kill();
            _ghost.Visible = false;
        }
        _dragOver = -1;
        _overRemove = false;
        _hotbarVersion = -1;
    }

    /// <summary>A cancelled lift: the skill glides back onto its row in 0.15 s and fades, so the player sees nothing moved.</summary>
    private void AnimateRowCancel(int row)
    {
        _dragOver = -1;
        _overRemove = false;
        _hotbarVersion = -1;
        _ghostTween?.Kill();
        var button = _skillPanel?.Row(row);
        if (button is null || !button.IsVisibleInTree() || !_ghost.Visible)
        {
            _ghost.Visible = false;
            return;
        }
        _ghostTween = _ghost.CreateTween().SetParallel();
        _ghostTween.TweenProperty(_ghost, "global_position", button.GetGlobalRect().Position, 0.15);
        _ghostTween.TweenProperty(_ghost, "modulate:a", 0f, 0.15);
        _ghostTween.Chain().TweenCallback(Callable.From(() => _ghost.Visible = false));
    }

    /// <summary>A drop that changed the bar: the ghost goes, and the slot flashes as a press does.</summary>
    private void EndGhostOn(int slot)
    {
        _ghostTween?.Kill();
        _ghost.Visible = false;
        _dragOver = -1;
        _overRemove = false;
        _hotbarVersion = -1;
        _arc.Flash(slot, Clocks.View());
        Tap();
    }

    /// <summary>A drop on the remove target: the ghost shrinks into it and fades, so the player sees the skill go.</summary>
    private void EndGhostOnRemove()
    {
        _dragOver = -1;
        _overRemove = false;
        _hotbarVersion = -1;
        _ghostTween?.Kill();
        _ghostTween = _ghost.CreateTween().SetParallel();
        _ghostTween.TweenProperty(_ghost, "global_position", RemoveCentre() - _ghost.Size / 4, 0.15);
        _ghostTween.TweenProperty(_ghost, "scale", new Vector2(0.5f, 0.5f), 0.15);
        _ghostTween.TweenProperty(_ghost, "modulate:a", 0f, 0.15);
        _ghostTween.Chain().TweenCallback(Callable.From(() =>
        {
            _ghost.Visible = false;
            _ghost.Scale = Vector2.One;
        }));
        Tap();
    }

    /// <summary>True when <paramref name="at"/> is over the remove target (T-1046: it takes the Attack button's place while a skill on the bar is dragged).</summary>
    private bool OverRemove(Vector2 at) =>
        _skillPanel is { BarInPanel: true } panel && !_drag.Dragging && panel.PanelRect.HasPoint(at) ? panel.OverOffBar(at)   // T-1046: the panel's "Off the bar"
        : _arc.Shown && _arc.RemoveTarget.GetGlobalRect().HasPoint(at);

    /// <summary>The middle of the remove target a drag from the Skills panel ends on: the panel's "Off the bar" where the panel draws the bar, else the arc's.</summary>
    private Vector2 RemoveCentre() =>
        _skillPanel is { BarInPanel: true } panel && !_drag.Dragging ? panel.OffBarRect.GetCenter() : _arc.RemoveTarget.GetGlobalRect().GetCenter();

    /// <summary>
    /// The arc's drag state: the slot the skill came from, the slot under the finger, and the remove target, which shows only while a skill that is on the bar is
    /// dragged and is brighter under the finger. Called with the slots' redraw, so only when a drag starts, ends or moves onto or off something.
    /// </summary>
    private void RefreshRemoveTarget()
    {
        _removeShown = RemoveTargetShown;
        _arc.SetDrag(AnyDrag ? DragSourceSlot : -1, AnyDrag ? _dragOver : -1, _removeShown, _removeShown && _overRemove);
        _skillPanel?.SetDrag(_rowDrag is { Dragging: true }, _dragOver, _overRemove);   // T-1046: the bar in the panel lights the same slot
    }

    /// <summary>How many lifts from the Skills panel started (for the scripted runs).</summary>
    public int RowDragStarts { get; private set; }

    /// <summary>How many lifts from the Skills panel were dropped on a slot and changed the bar (for the scripted runs).</summary>
    public int RowDrops { get; private set; }

    /// <summary>How many drags (from the bar or the panel) took a skill off the bar (for the scripted runs).</summary>
    public int DragRemoves { get; private set; }

    /// <summary>A row of the Skills panel is lifted (for the scripted runs).</summary>
    public bool RowDragging => _rowDrag is { Dragging: true };

    /// <summary>The finger is over the remove target during a drag (for the scripted runs).</summary>
    public bool OverRemoveTarget => AnyDrag && _overRemove;

    /// <summary>The remove target: in the Attack button's place while a skill on the bar is dragged (for the scripted runs). It draws nothing itself: the arc paints it.</summary>
    public Button RemoveTarget => _arc.RemoveTarget;

    /// <summary>The remove target shows: a skill that is on the bar is being dragged (for the scripted runs).</summary>
    public bool RemoveShown => AnyDrag && _removeShown;

    /// <summary>
    /// For the layout check (T-816): the Skills panel open with a row lifted, the ghost carrying the longest name and the panel see-through, held over the panel
    /// (<paramref name="over"/> -2), over a slot, or (-1) over the remove target, as a real lift draws it. <see cref="ClearRowDragSample"/> ends it.
    /// </summary>
    public void ShowRowDragSample(int over)
    {
        if (_skillPanel is null || _rowDrag is null || _arc.Slots.Count == 0) return;
        CancelDrag(animate: false);
        CancelRowDrag(animate: false);
        _skillPanel.SetOpen(true);
        _skillPanel.Refresh();
        _rowSampleOver = over;
        var at = RowSamplePoint(over);
        _rowSkill = _skillPanel.RowSkill(0);
        _rowSample = true;
        _rowScroll = _skillPanel.ScrollValue;
        _rowDrag.Down(0, true, at.X, at.Y, double.NegativeInfinity);
        _rowDrag.Tick(0);
        StartRowGhost(_sampleLongName, true);
        RowPointer(at);
        RefreshHotbar();
    }

    private int _rowSampleOver;

    /// <summary>Where the layout check's lift is held: over the panel (-2), over a slot, or (-1) over the remove target.</summary>
    private Vector2 RowSamplePoint(int over)
    {
        // Over the panel: its first row, or, where the bar reaches up under that row (a 360 dp phone at the largest scale), the panel's top edge.
        var row = _skillPanel!.Row(0);
        var top = _skillPanel.PanelRect;
        var onPanel = row is not null && row.IsVisibleInTree() && SlotUnder(row.GetGlobalRect().GetCenter()) < 0 && !OverRemove(row.GetGlobalRect().GetCenter())
            ? row.GetGlobalRect().GetCenter()
            : new Vector2(top.GetCenter().X, top.Position.Y + 1);
        // T-1046: where the panel draws the bar, the slots and the remove target are the panel's.
        var inPanel = _skillPanel.BarInPanel;
        return over >= 0 && over < _arc.Slots.Count ? (inPanel ? _skillPanel.BarSlotRect(over).GetCenter() : _arc.Slots[over].GetGlobalRect().GetCenter())
            : over == -1 ? (inPanel ? _skillPanel.OffBarRect.GetCenter() : _arc.RemoveTarget.GetGlobalRect().GetCenter())
            : onPanel;
    }

    /// <summary>Ends <see cref="ShowRowDragSample"/> and closes the panel.</summary>
    public void ClearRowDragSample()
    {
        CancelRowDrag(animate: false);
        _rowSample = false;
        _rowDrag?.SwallowPress();
        _skillPanel?.SetOpen(false);
        if (_hotbarModel is not null) RefreshHotbar();
    }
}
