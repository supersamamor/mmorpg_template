using System;

namespace Game.Client.Core.Ui;

/// <summary>What lifting the finger (or the mouse button) came to.</summary>
public enum HotbarDragEnd
{
    /// <summary>No drag had started: the slot's own press runs as before (a quick tap uses the skill).</summary>
    None,

    /// <summary>The drag was dropped outside the bar, or back on its own slot: nothing changes.</summary>
    Cancelled,

    /// <summary>The drag was dropped on another slot: swap or move.</summary>
    Dropped,
}

/// <summary>
/// How a drag on the skill bar starts and ends (T-815), without the engine. Touch first: a drag starts only when a finger rests on a filled slot for the long-press
/// time without sliding more than the slop, so a quick tap never starts one and is still the slot's ordinary press. Once a drag has started, lifting the finger is never
/// a press (<see cref="SwallowPress"/>), wherever it lands. Mouse in development builds goes the same way (press and hold, then drag). Allocates nothing.
/// </summary>
public sealed class HotbarDrag
{
    private readonly double _holdSeconds;
    private readonly double _slop;
    private double _downAt, _downX, _downY;
    private bool _swallow;

    /// <summary>Creates the machine: a drag starts after <paramref name="holdSeconds"/> of holding within <paramref name="slop"/> (pointer units) of the touch-down.</summary>
    public HotbarDrag(double holdSeconds, double slop)
    {
        _holdSeconds = Math.Max(0, holdSeconds);
        _slop = Math.Max(0, slop);
    }

    /// <summary>The slot held or dragged, or -1.</summary>
    public int Source { get; private set; } = -1;

    /// <summary>A finger rests on <see cref="Source"/> and the drag has not started yet.</summary>
    public bool Holding { get; private set; }

    /// <summary>A drag is under way from <see cref="Source"/>.</summary>
    public bool Dragging { get; private set; }

    /// <summary>Where the pointer is now (the pointer's units, the canvas in the HUD).</summary>
    public double X { get; private set; }

    /// <summary>Where the pointer is now.</summary>
    public double Y { get; private set; }

    /// <summary>
    /// A finger came down on slot <paramref name="slot"/>; <paramref name="canDrag"/> is false for an empty slot (a hold there does nothing). Any earlier drag's swallowed
    /// press is forgotten: this touch's own lift is judged on its own.
    /// </summary>
    public void Down(int slot, bool canDrag, double x, double y, double now)
    {
        _swallow = false;
        Dragging = false;
        Holding = canDrag && slot >= 0;
        Source = Holding ? slot : -1;
        _downAt = now;
        _downX = X = x;
        _downY = Y = y;
    }

    /// <summary>The pointer moved. While holding, sliding past the slop gives the hold up (it stays an ordinary touch of the button).</summary>
    public void MoveTo(double x, double y)
    {
        X = x;
        Y = y;
        if (!Holding) return;
        var dx = x - _downX;
        var dy = y - _downY;
        if (dx * dx + dy * dy > _slop * _slop)
        {
            Holding = false;
            Source = -1;
        }
    }

    /// <summary>Once a frame: true in the frame the hold becomes a drag.</summary>
    public bool Tick(double now)
    {
        if (!Holding || now - _downAt < _holdSeconds) return false;
        Holding = false;
        Dragging = true;
        _swallow = true;
        return true;
    }

    /// <summary>
    /// The finger lifted over slot <paramref name="over"/> (-1: outside the bar). <see cref="HotbarDragEnd.Dropped"/> on another slot, <see cref="HotbarDragEnd.Cancelled"/>
    /// elsewhere or on its own slot, <see cref="HotbarDragEnd.None"/> when no drag had started.
    /// </summary>
    public HotbarDragEnd Up(int over)
    {
        var was = Dragging;
        Holding = false;
        Dragging = false;
        if (!was)
        {
            Source = -1;
            return HotbarDragEnd.None;
        }
        return over >= 0 && over != Source ? HotbarDragEnd.Dropped : HotbarDragEnd.Cancelled;
    }

    /// <summary>Ends a hold or a drag without a drop (the bar was hidden, the layout changed, the connection dropped).</summary>
    public void Cancel()
    {
        if (Dragging) _swallow = true;
        Holding = false;
        Dragging = false;
        Source = -1;
    }

    /// <summary>The slot's own press after a drag: true (and forgotten) when it must do nothing, because the lift ended a drag.</summary>
    public bool SwallowPress()
    {
        var swallow = _swallow;
        _swallow = false;
        return swallow;
    }
}
