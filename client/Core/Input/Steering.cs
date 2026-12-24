using System;
using Game.Shared.World;

namespace Game.Client.Core.Input;

/// <summary>
/// Turns a direction vector (a stick's offset, the way from the own character to a held finger, the WASD keys) into one of the 8 grid directions (T-1064,
/// ARCHITECTURE §7.3). Screen up is north (the camera looks north and never turns), so <c>x</c> is east and <c>y</c> is south, as on the grid. Below the dead
/// zone it says none; inside it, it keeps the direction it has while the vector stays within <see cref="HalfOctantDegrees"/> plus the hysteresis of that
/// direction's middle, so a thumb resting on the line between two directions does not flicker between them. Plain fields: it allocates nothing.
/// </summary>
public sealed class StickQuantizer
{
    /// <summary>Half of one direction's slice: eight slices of 45 degrees.</summary>
    public const double HalfOctantDegrees = 22.5;

    /// <summary>A vector that once passed the dead zone lets go only below this share of it, so a thumb resting on the dead zone's edge does not flicker.</summary>
    public const double ReleaseShare = 0.8;

    /// <summary>The direction now: 0 to 7 in the <see cref="GridDirection"/> order (n, ne, e, se, s, sw, w, nw), or −1 for none.</summary>
    public int Direction { get; private set; } = -1;

    /// <summary>
    /// Takes the vector now. <paramref name="deadZone"/> is the length under which there is no direction (in the vector's units); <paramref name="hysteresisDegrees"/>
    /// is how far past a slice's edge the direction held stays (0 to 22.5). Returns <see cref="Direction"/>.
    /// </summary>
    public int Update(double x, double y, double deadZone, double hysteresisDegrees)
    {
        var length = Math.Sqrt(x * x + y * y);
        var zone = Direction >= 0 ? deadZone * ReleaseShare : deadZone;
        if (!(length >= zone) || length <= 0)
        {
            Direction = -1;
            return Direction;
        }
        var angle = Math.Atan2(x, -y) * 180 / Math.PI;   // 0 north, 90 east, clockwise
        if (angle < 0) angle += 360;
        if (Direction >= 0)
        {
            var keep = HalfOctantDegrees + Math.Max(0, Math.Min(HalfOctantDegrees, hysteresisDegrees));
            if (Math.Abs(AngleBetween(angle, Direction * 45.0)) <= keep) return Direction;
        }
        Direction = (int)Math.Round(angle / 45.0) % GridDirection.Count;
        return Direction;
    }

    /// <summary>Lets go: no direction.</summary>
    public void Reset() => Direction = -1;

    /// <summary>The signed difference of two angles in degrees, −180 to 180.</summary>
    public static double AngleBetween(double a, double b)
    {
        var d = (a - b) % 360;
        if (d > 180) d -= 360;
        if (d < -180) d += 360;
        return d;
    }
}

/// <summary>
/// T-1064: the WASD keys of a desktop development build as a direction vector (<c>x</c> east, <c>y</c> south). Opposite keys cancel; two keys at right angles
/// make a diagonal. Phones have no keyboard path (the scene compiles it only for desktop builds).
/// </summary>
public static class KeyStick
{
    /// <summary>The direction of the held keys, 0 to 7 in the <see cref="GridDirection"/> order, or −1 for none (no key, or only opposite keys).</summary>
    public static int Direction(bool up, bool down, bool left, bool right)
    {
        var x = (right ? 1 : 0) - (left ? 1 : 0);
        var y = (down ? 1 : 0) - (up ? 1 : 0);
        if (x == 0 && y == 0) return -1;
        for (var i = 0; i < GridDirection.Count; i++)
            if (GridDirection.StepXOf(i) == x && GridDirection.StepYOf(i) == y) return i;
        return -1;
    }
}

/// <summary>
/// T-1064: the cell a held direction walks to: up to <c>cells</c> steps along it from where the walk is, each one onto a walkable cell and, for a diagonal,
/// with both cells beside the corner walkable (the server's own rule: no corner cutting). It stops before the first step that is not allowed, so it never
/// asks for a wall. A diagonal that cannot take even one step slides along the wall: the one of its two straight halves that can move (east or west first).
/// </summary>
public static class SteerAhead
{
    /// <summary>The farthest cell up to <paramref name="cells"/> steps along <paramref name="direction"/> from <paramref name="from"/>, or null when none can be taken.</summary>
    public static GridCell? Target(MapGrid grid, GridCell from, int direction, int cells)
    {
        if (direction < 0 || direction >= GridDirection.Count || cells < 1) return null;
        var dx = GridDirection.StepXOf(direction);
        var dy = GridDirection.StepYOf(direction);
        var reached = Walk(grid, from, dx, dy, cells);
        if (reached is not null || dx == 0 || dy == 0) return reached;
        return Walk(grid, from, dx, 0, cells) ?? Walk(grid, from, 0, dy, cells);
    }

    private static GridCell? Walk(MapGrid grid, GridCell from, int dx, int dy, int cells)
    {
        var x = from.X;
        var y = from.Y;
        var steps = 0;
        while (steps < cells && CanStep(grid, x, y, dx, dy))
        {
            x += dx;
            y += dy;
            steps++;
        }
        return steps == 0 ? null : new GridCell(x, y);
    }

    /// <summary>One step from (x, y) by (dx, dy) is allowed: the cell is walkable and a diagonal cuts no corner.</summary>
    public static bool CanStep(MapGrid grid, int x, int y, int dx, int dy)
    {
        if (!grid.IsWalkable(x + dx, y + dy)) return false;
        return dx == 0 || dy == 0 || (grid.IsWalkable(x + dx, y) && grid.IsWalkable(x, y + dy));
    }
}

/// <summary>What the steering asks the session to send.</summary>
public enum SteerOrderKind
{
    /// <summary>Nothing this frame.</summary>
    None,

    /// <summary>Walk to <see cref="SteerOrder.Cell"/>: the usual <c>move</c>, predicted as a tap's is.</summary>
    Walk,

    /// <summary>Stop within a cell: the session sends a <c>move</c> to the cell the walk is heading to (or the one it stands on).</summary>
    Stop,
}

/// <summary>One order of the steering.</summary>
public readonly struct SteerOrder
{
    /// <summary>An order.</summary>
    public SteerOrder(SteerOrderKind kind, GridCell cell)
    {
        Kind = kind;
        Cell = cell;
    }

    /// <summary>What to do.</summary>
    public SteerOrderKind Kind { get; }

    /// <summary>The cell of a walk.</summary>
    public GridCell Cell { get; }

    /// <summary>Nothing to send.</summary>
    public static SteerOrder None => default;
}

/// <summary>
/// T-1064: walks the own character while a direction is held (the virtual stick, a held finger, the WASD keys), with the protocol the game already has: one
/// <c>move</c> to a cell a few steps ahead (<see cref="SteerAhead"/>), sent again when the direction changes or the walk is within
/// <see cref="ClientConfig.SteerRetargetCells"/> of the cell, and a <c>move</c> to the next cell when the direction is let go, so the server stops there. It
/// never sends twice within <see cref="ClientConfig.SteerMinIntervalSeconds"/>: an order that comes sooner waits for it (the newest wins), so a wiggled stick
/// costs at most one message per interval, far below the gateway's limit. Pure: the caller gives it the time, the walk's cell and the grid each frame.
/// </summary>
public sealed class SteerController
{
    private readonly ClientConfig _config;
    private int _sentDirection = -1;
    private GridCell? _target;
    private GridCell _blockedFrom;
    private bool _blocked;
    private bool _walking;
    private double _lastSend = double.NegativeInfinity;

    /// <summary>A controller with the steering settings of <paramref name="config"/>.</summary>
    public SteerController(ClientConfig config) => _config = config;

    /// <summary>True from the first walk it sends until the stop that ends it is sent.</summary>
    public bool Walking => _walking;

    /// <summary>The cell of the last walk sent, or null.</summary>
    public GridCell? Target => _target;

    /// <summary>How many orders it has sent (walks and stops), for measuring.</summary>
    public int Sent { get; private set; }

    /// <summary>
    /// One frame. <paramref name="direction"/> is the direction held (−1: none, let go); <paramref name="from"/> is where the walk is (the cell the drawn walk
    /// heads to, or the cell it stands on); <paramref name="grid"/> is the map's walkable cells. Returns what to send now, if anything.
    /// </summary>
    public SteerOrder Update(int direction, GridCell from, MapGrid grid, double now)
    {
        var ready = now - _lastSend >= _config.SteerMinIntervalSeconds - 1e-9;
        if (direction < 0)
        {
            _sentDirection = -1;
            _blocked = false;
            if (!_walking || !ready) return SteerOrder.None;
            return Send(SteerOrderKind.Stop, from, now);
        }

        if (_blocked && direction == _sentDirection && Same(from, _blockedFrom)) return SteerOrder.None;   // facing a wall: nothing new to ask
        var retarget = direction != _sentDirection || _target is not { } target || GridDistance.Chebyshev(from, target) <= _config.SteerRetargetCells;
        if (!retarget || !ready) return SteerOrder.None;

        var next = SteerAhead.Target(grid, from, direction, _config.SteerLookAheadCells);
        if (next is not { } cell)
        {
            _blocked = true;
            _blockedFrom = from;
            _sentDirection = direction;
            if (!_walking) return SteerOrder.None;
            return Send(SteerOrderKind.Stop, from, now);   // turned into a wall: stop where the walk is
        }
        _blocked = false;
        _sentDirection = direction;
        if (_walking && _target is { } old && Same(old, cell)) return SteerOrder.None;   // already on its way there (near a wall the target cannot move on)
        _target = cell;
        _walking = true;
        Sent++;
        _lastSend = now;
        return new SteerOrder(SteerOrderKind.Walk, cell);
    }

    /// <summary>Forgets the walk without a stop (a tap's own order replaced it, or the character changed maps or died).</summary>
    public void Reset()
    {
        _sentDirection = -1;
        _target = null;
        _blocked = false;
        _walking = false;
    }

    private SteerOrder Send(SteerOrderKind kind, GridCell cell, double now)
    {
        _walking = false;
        _target = null;
        Sent++;
        _lastSend = now;
        return new SteerOrder(kind, cell);
    }

    private static bool Same(GridCell a, GridCell b) => a.X == b.X && a.Y == b.Y;
}
