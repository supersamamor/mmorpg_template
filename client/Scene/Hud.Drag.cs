using Game.Client.Core;
using Game.Client.Core.Net;
using Game.Client.Core.Ui;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// T-815: dragging a skill between the slots of the skill bar. T-1046: the slots are the arc's circles (<c>SkillArcPart</c>), which draw the lifted and the lit
/// slot; the rules, the ghost that follows the finger and the counters are as they were.
/// </summary>
public sealed partial class Hud
{
    /// <summary>
    /// The slot's font: the largest step from <see cref="SlotFontDp"/> down to <see cref="SlotFontMinDp"/> (times the UI scale) at which every word of the name fits the
    /// slot's width, so a name wraps only between words (T-222, ADR-002 row 220).
    /// </summary>
    private void FitSlotFont(Button slot, string name)
    {
        var font = slot.GetThemeFont("font");
        var inner = slot.CustomMinimumSize.X - _slotPadPx;
        var size = HotbarText.FitFontSize(name, (word, px) => font.GetStringSize(word, HorizontalAlignment.Left, -1, px).X, inner,
            _slotFontPx, _slotFontMinPx);
        slot.AddThemeFontSizeOverride("font_size", size);
    }


    // ---- T-815: drag to rearrange ----

    /// <summary>
    /// The slot's own input, before the button's. Mouse events only: on a phone the engine sends a touch as these too (the button presses on them), so touch and mouse
    /// go one way. A press-down starts the hold, a slide past the slop gives it up, the lift ends a drag; the button's own press still comes after a lift and is swallowed
    /// when that lift ended a drag.
    /// </summary>
    private void OnSlotInput(int index, Button slot, InputEvent input)
    {
        if (_hotbarModel is null) return;
        switch (input)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } button:
                var at = slot.GetGlobalRect().Position + button.Position;
                if (button.Pressed)
                {
                    CancelDrag(animate: false);
                    _drag.Down(index, _hotbarModel.CanDrag(_hotbarModel.BarIndex(index)) && _session?.Connection.Phase == ConnectionPhase.Online, at.X, at.Y, Clocks.View());
                }
                else
                {
                    DragPointer(at);
                    EndDrag();
                }
                break;
            case InputEventMouseMotion motion:
                DragPointer(slot.GetGlobalRect().Position + motion.Position);
                break;
        }
    }

    /// <summary>
    /// The pointer is at <paramref name="at"/> (canvas): the ghost follows it while a drag runs, and the slot under it is lit. Allocates nothing (measured by the ui run).
    /// Public for the scripted runs, which drive a drag through the slot's own input or straight through here.
    /// </summary>
    public void DragPointer(Vector2 at)
    {
        _drag.MoveTo(at.X, at.Y);
        if (!_drag.Dragging) return;
        PlaceGhost(at);
        var over = SlotUnder(at);
        var remove = over < 0 && OverRemove(at);   // T-816: the remove target, in the Attack button's place while a drag runs (T-1046)
        if (over == _dragOver && remove == _overRemove) return;
        _dragOver = over;
        _overRemove = remove;
        _hotbarVersion = -1;   // the lit slot moved: redraw the slots' colours
    }

    /// <summary>Once a frame: a hold long enough becomes a drag; a drag whose bar went away (a panel, the connection) ends.</summary>
    private void TickDrag()
    {
        if (_hotbarModel is null || _drag.Source < 0) return;
        if (_drag.Dragging && (_drag.Source >= _arc.Slots.Count || !_arc.Slots[_drag.Source].IsVisibleInTree() || _session?.Connection.Phase != ConnectionPhase.Online))
        {
            CancelDrag(animate: false);
            return;
        }
        if (_drag.Holding && (_drag.Source >= _arc.Slots.Count || !_hotbarModel.CanDrag(_hotbarModel.BarIndex(_drag.Source)) || !_arc.Slots[_drag.Source].IsVisibleInTree()))
        {
            _drag.Cancel();
            return;
        }
        if (!_drag.Tick(Clocks.View())) return;
        StartGhost(_drag.Source, null);
        _hotbarModel.BeginDrag(_hotbarModel.BarIndex(_drag.Source));   // a skill waiting for its target stops waiting
        DragStarts++;
    }

    /// <summary>The drag has started: the ghost takes the slot's size, font and skill name and appears over the finger.</summary>
    private void StartGhost(int source, string? text)
    {
        _ghostTween?.Kill();
        _ghost.Scale = Vector2.One;   // T-816: a drop on Remove shrinks it
        var slot = _arc.Slots[source];
        var view = _hotbarModel!.Slot(_hotbarModel.BarIndex(source));
        _ghost.Text = text ?? (view.IsEmpty ? string.Empty : _bundle?.NameOf(view.DisplayKey) ?? string.Empty);
        _ghost.CustomMinimumSize = slot.CustomMinimumSize;
        // The name at the slots' fitted font (every word fits the width, ADR-002 row 220), so a long name wraps between words and stays inside the slot's size.
        if (_ghost.Text.Length > 0) FitSlotFont(_ghost, _ghost.Text);
        else _ghost.AddThemeFontSizeOverride("font_size", _slotFontPx);
        _ghost.Size = slot.CustomMinimumSize;
        _ghost.Modulate = Colors.White;
        _ghost.Visible = true;
        var at = new Vector2((float)_drag.X, (float)_drag.Y);
        PlaceGhost(at);
        _dragOver = SlotUnder(at);
        _hotbarVersion = -1;
        Tap();
    }

    /// <summary>The ghost sits centred above the finger (so the finger never hides it), kept inside the safe area.</summary>
    private void PlaceGhost(Vector2 at)
    {
        var size = _ghost.Size;
        var safe = _metrics.Safe;
        // Max of Min, not Mathf.Clamp: a safe area smaller than the ghost (the headless window before the first layout) must not throw; the left and top edges win.
        var x = Mathf.Max((float)safe.X, Mathf.Min(at.X - size.X / 2, (float)(safe.X + safe.Width) - size.X));
        var y = Mathf.Max((float)safe.Y, Mathf.Min(at.Y - size.Y * 1.25f, (float)(safe.Y + safe.Height) - size.Y));
        _ghost.GlobalPosition = new Vector2(x, y);
    }

    /// <summary>The slot whose rectangle holds <paramref name="at"/>, or -1 (outside the bar).</summary>
    private int SlotUnder(Vector2 at)
    {
        // T-1046: while the Skills panel draws the bar, a skill lifted from it is dropped on the panel's slots; the arc lies under the panel.
        if (_skillPanel is { BarInPanel: true } panel && !_drag.Dragging)
        {
            var slot = panel.BarSlotUnder(at);
            if (slot >= 0 || panel.PanelRect.HasPoint(at)) return slot;
        }
        for (var i = 0; i < _arc.Slots.Count; i++)
            if (_arc.Slots[i].IsVisibleInTree() && _arc.Slots[i].GetGlobalRect().HasPoint(at)) return i;
        return -1;
    }

    /// <summary>The finger lifted: a drop on another slot swaps or moves, anywhere else the drag is cancelled. A lift with no drag is the slot's ordinary press.</summary>
    private void EndDrag()
    {
        var source = _drag.Source;
        var at = new Vector2((float)_drag.X, (float)_drag.Y);
        var over = SlotUnder(at);
        // T-816: a drop on the remove target takes the skill off the bar (it stays learned and can be put back from the Skills panel).
        if (over < 0 && _drag.Dragging && OverRemove(at))
        {
            _drag.Up(-1);
            if (_hotbarModel!.TakeOff(_hotbarModel.BarIndex(source)))
            {
                DragRemoves++;
                EndGhostOnRemove();
                return;
            }
            DragCancels++;
            AnimateCancel(source);
            return;
        }
        switch (_drag.Up(over))
        {
            case HotbarDragEnd.Dropped:
                var moved = _hotbarModel!.Move(_hotbarModel.BarIndex(source), _hotbarModel.BarIndex(over));   // T-1082: both on the page shown
                _ghostTween?.Kill();
                _ghost.Visible = false;
                _dragOver = -1;
                _overRemove = false;
                _hotbarVersion = -1;
                if (!moved) break;
                DragDrops++;
                _arc.Flash(over, Clocks.View());
                Tap();
                break;
            case HotbarDragEnd.Cancelled:
                DragCancels++;
                AnimateCancel(source);
                break;
        }
    }

    /// <summary>Ends a hold or a drag without a drop; <paramref name="animate"/>: the skill floats back to its slot and fades, as a cancelled drop does.</summary>
    private void CancelDrag(bool animate)
    {
        var source = _drag.Source;
        var was = _drag.Dragging;
        _drag.Cancel();
        if (!was) return;
        DragCancels++;
        if (animate) AnimateCancel(source);
        else
        {
            _ghostTween?.Kill();
            _ghost.Visible = false;
        }
        _dragOver = -1;
        _overRemove = false;
        _hotbarVersion = -1;
    }

    /// <summary>A cancelled drag: the skill glides back onto its own slot in 0.15 s and fades out, so the player sees nothing moved.</summary>
    private void AnimateCancel(int source)
    {
        _dragOver = -1;
        _overRemove = false;
        _hotbarVersion = -1;
        _ghostTween?.Kill();
        if (source < 0 || source >= _arc.Slots.Count || !_ghost.Visible)
        {
            _ghost.Visible = false;
            return;
        }
        _ghostTween = _ghost.CreateTween().SetParallel();
        _ghostTween.TweenProperty(_ghost, "global_position", _arc.Slots[source].GetGlobalRect().Position, 0.15);
        _ghostTween.TweenProperty(_ghost, "modulate:a", 0f, 0.15);
        _ghostTween.Chain().TweenCallback(Callable.From(() => _ghost.Visible = false));
    }

    /// <summary>How many drags started (for the scripted runs).</summary>
    public int DragStarts { get; private set; }

    /// <summary>How many drags were dropped onto another slot and changed the bar (for the scripted runs).</summary>
    public int DragDrops { get; private set; }

    /// <summary>How many drags were cancelled (for the scripted runs).</summary>
    public int DragCancels { get; private set; }

    /// <summary>A drag is under way (for the scripted runs).</summary>
    public bool Dragging => _drag.Dragging;

    /// <summary>The slot lit under the finger, or -1 (for the scripted runs).</summary>
    public int DragOver => AnyDrag ? _dragOver : -1;

    /// <summary>The dragged skill that follows the finger (for the scripted runs).</summary>
    public Button DragGhost => _ghost;

    /// <summary>
    /// For the layout check (T-815): a drag from slot 0 held over slot <paramref name="over"/> (or, with -1, past the right end of the bar), with the longest name on
    /// the ghost, drawn as a real drag draws it. <see cref="ClearDragSample"/> ends it.
    /// </summary>
    public void ShowDragSample(int over, bool remove = false)
    {
        if (_arc.Slots.Count == 0) return;
        CancelDrag(animate: false);
        var at = remove ? _arc.RemoveTarget.GetGlobalRect().GetCenter()   // T-816: over the remove target (T-1046: in the Attack button's place)
            : over >= 0 && over < _arc.Slots.Count
            ? _arc.Slots[over].GetGlobalRect().GetCenter()
            : new Vector2((float)(_metrics.Safe.X + _metrics.Safe.Width) - 1, _arc.Slots[^1].GetGlobalRect().GetCenter().Y);
        _drag.Down(0, true, at.X, at.Y, double.NegativeInfinity);
        _drag.Tick(0);
        StartGhost(0, _sampleLongName);
        DragPointer(at);
        RefreshHotbar();
    }

    /// <summary>Ends <see cref="ShowDragSample"/>.</summary>
    public void ClearDragSample()
    {
        CancelDrag(animate: false);
        _drag.SwallowPress();
        if (_hotbarModel is not null) RefreshHotbar();
    }

    /// <summary>
    /// T-1082: the page button: the arc shows the next page of the bar (after the last, the first). A hold or a drag on a slot ends first, so nothing lands on a
    /// slot of the other page.
    /// </summary>
    private void OnNextPage()
    {
        if (_hotbarModel is null || _hotbarModel.PageCount <= 1) return;
        CancelDrag(animate: false);
        if (_hotbarModel.NextPage()) PageChanged();
    }

    /// <summary>T-1082: the page shown changed: the arc and the Skills panel's bar draw it; the slots' words are written again.</summary>
    private void PageChanged()
    {
        _arc.SetPage(_hotbarModel!.Page, _hotbarModel.PageCount);
        PageSwitches++;
        _hotbarVersion = -1;
        _skillPanel?.Refresh();
    }

    /// <summary>T-1082: how many times the page changed (for the scripted runs).</summary>
    public int PageSwitches { get; private set; }

    /// <summary>A slot was pressed: the model decides what it comes to; the client sends nothing yet (T-502 binds the activator).</summary>
    private void OnSlotPressed(int index)
    {
        if (_drag.SwallowPress()) return;   // T-815: this lift ended a drag: never a press
        Tap();
        LastHotbarPress = _hotbarModel!.Press(_hotbarModel.BarIndex(index));   // T-1082: the slot of the page shown
        HotbarPresses++;
        // Feedback for every press, empty or not.
        _arc.Flash(index, Clocks.View());
        _hotbarVersion = -1;   // redraw: a press may have made a skill wait for its target
    }
}
