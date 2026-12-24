using Game.Client.Core;
using Game.Client.Core.World;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Tests.Client;

/// <summary>
/// T-1062: a path's corners are drawn as curves (<see cref="CornerTurn"/>), a walker faces the way it is drawn moving, and nothing leaves the path's cells
/// or misses the cell a stop lands on. The server's steps are simulated the way <c>MovementSystem</c> sends them: each step begins when the last one
/// ended and is told on the next 10 Hz tick.
/// </summary>
public class PathSmoothingTests
{
    private const double TickSeconds = 0.1;
    private const double Frame = 1.0 / 30;
    private const double Speed = 4;
    private const double Tolerance = 1e-9;

    // At 30 fps and 4 cells/s a rounded 90-degree corner turns the drawn motion by about 27 degrees a frame at most; a sharp one by 90 at once.
    private const double MaxHeadingChangePerFrame = 35 * Math.PI / 180;

    private static readonly GridCell[] LPath = [new(0, 0), new(1, 0), new(2, 0), new(2, 1), new(2, 2)];
    private static readonly GridCell[] ZigZag = [new(0, 0), new(1, 0), new(2, 1), new(3, 1), new(4, 2), new(5, 2), new(6, 3)];

    // ---- the walk as drawn ----

    [Fact]
    public void An_L_shaped_path_turns_without_a_kink()
    {
        var walk = Walk(LPath, new ClientConfig());
        walk.MaxHeadingChange.ShouldBeLessThan(MaxHeadingChangePerFrame);
        walk.CornerFrames.ShouldBeGreaterThan(0, "the corner was drawn sharp");
    }

    [Fact]
    public void A_zig_zag_path_turns_without_a_kink()
    {
        var walk = Walk(ZigZag, new ClientConfig());
        walk.MaxHeadingChange.ShouldBeLessThan(MaxHeadingChangePerFrame);
        walk.CornerFrames.ShouldBeGreaterThan(0, "the corners were drawn sharp");
    }

    [Fact]
    public void With_no_corner_radius_the_corners_stay_sharp()
    {
        // The measure above would see a kink: the same walk with rounding off turns 90 degrees in one frame.
        var walk = Walk(LPath, new ClientConfig { CornerRadiusCells = 0 });
        walk.MaxHeadingChange.ShouldBeGreaterThan(80 * Math.PI / 180);
        walk.CornerFrames.ShouldBe(0);
    }

    [Theory]
    [InlineData(0.35)]
    [InlineData(0.5)]
    public void The_drawn_point_never_leaves_the_paths_cells(double radius)
    {
        foreach (var path in new[] { LPath, ZigZag })
        {
            var walk = Walk(path, new ClientConfig { CornerRadiusCells = radius });
            walk.OutsideFrames.ShouldBe(0, $"left the path's cells at {walk.FirstOutside}");
        }
    }

    [Fact]
    public void A_stop_lands_on_the_cells_centre()
    {
        foreach (var path in new[] { LPath, ZigZag })
        {
            var walk = Walk(path, new ClientConfig());
            walk.Entity.X.ShouldBe(path[^1].X + 0.5, Tolerance);
            walk.Entity.Z.ShouldBe(path[^1].Y + 0.5, Tolerance);
            walk.Entity.IsWalking.ShouldBeFalse();
        }
    }

    [Fact]
    public void A_walker_faces_the_way_it_is_drawn_moving()
    {
        var walk = Walk(LPath, new ClientConfig());
        walk.MaxYawLag.ShouldBeLessThan(30 * Math.PI / 180);       // the turn rate keeps up with the curve
        Math.IEEERemainder(walk.Entity.Yaw - Math.PI, 2 * Math.PI).ShouldBe(0, 1e-6); // and it ends facing south, its last step
    }

    [Fact]
    public void A_late_corner_step_waits_at_the_cell_and_does_not_jump()
    {
        var world = NewWorld(new EntityRecord(2, EntityKinds.Monster, "monster.a", new GridCell(0, 0), Directions.E, null, 0));
        var entity = world.Find(2)!;
        var delay = world.RenderDelay;
        world.ApplyDelta(Delta(new ChangeRecord(2, ChangedFields.Next | ChangedFields.Speed, default, null, new GridCell(1, 0), Speed, null)), 0);
        world.Advance(0.25 + delay + 0.3);                     // the first step is done and nothing came after it
        entity.X.ShouldBe(1.5, Tolerance);
        entity.Z.ShouldBe(0.5, Tolerance);

        world.ApplyDelta(Delta(Stepped(2, new GridCell(1, 0), new GridCell(1, 1))), 0.25 + delay + 0.3);
        world.Advance(0.25 + delay + 0.3);
        entity.X.ShouldBe(1.5, Tolerance);                     // no jump onto a curve it is already past: it turns on the cell
        entity.Z.ShouldBe(0.5, Tolerance);
        world.Advance(0.25 + delay + 0.3 + 0.1);
        entity.X.ShouldBe(1.5, Tolerance);
        entity.Z.ShouldBe(0.9, Tolerance);
    }

    [Fact]
    public void A_knock_back_glides_without_turning_around()
    {
        var world = NewWorld(new EntityRecord(2, EntityKinds.Monster, "monster.a", new GridCell(0, 3), Directions.N, null, 0));
        var entity = world.Find(2)!;
        world.Advance(1);
        world.ApplyDelta(Delta(new ChangeRecord(2, ChangedFields.Cell | ChangedFields.Next, new GridCell(0, 5), null, null, 0, null)), 1);
        for (var t = 1.0; t < 3; t += Frame)
        {
            world.Advance(t);
            entity.Yaw.ShouldBe(0, Tolerance);                 // pushed south, still facing north
        }
        entity.Z.ShouldBe(5.5, Tolerance);
    }

    [Fact]
    public void Advancing_through_corners_allocates_nothing()
    {
        var world = NewWorld(new EntityRecord(2, EntityKinds.Monster, "monster.a", new GridCell(0, 0), Directions.E, null, 0));
        world.ApplyDelta(Delta(new ChangeRecord(2, ChangedFields.Next | ChangedFields.Speed, default, null, new GridCell(1, 0), Speed, null)), 0);
        world.ApplyDelta(Delta(Stepped(2, new GridCell(1, 0), new GridCell(2, 1))), 0.1);
        world.ApplyDelta(Delta(Stepped(2, new GridCell(2, 1), new GridCell(3, 1))), 0.2);
        var t = 0.0;
        AllocationProbe.MinAllocatedBytes(() =>
        {
            for (var i = 0; i < 60; i++) world.Advance(t += 0.01);
        }).ShouldBe(0);
    }

    // ---- the curve itself ----

    [Fact]
    public void Every_corner_between_two_of_the_eight_directions_stays_in_the_corner_cell_and_keeps_its_directions()
    {
        for (var i = 0; i < GridDirection.Count; i++)
        for (var o = 0; o < GridDirection.Count; o++)
        {
            double cx = 5.5, cz = 5.5;
            var fromX = cx - GridDirection.StepXOf(i);
            var fromZ = cz - GridDirection.StepYOf(i);
            var toX = cx + GridDirection.StepXOf(o);
            var toZ = cz + GridDirection.StepYOf(o);
            var rounded = CornerTurn.TryCreate(fromX, fromZ, cx, cz, toX, toZ, CornerTurn.MaxRadius, out var turn);
            var turnSteps = Math.Min((o - i + 8) % 8, (i - o + 8) % 8);   // 45-degree steps between the ways in and out
            rounded.ShouldBe(turnSteps is 1 or 2 or 3, $"{GridDirection.Name(i)} then {GridDirection.Name(o)}");
            if (!rounded) continue;

            turn.Sample(0, out var ax, out var az, out var hx0, out var hz0);
            turn.Sample(1, out var bx, out var bz, out var hx1, out var hz1);
            Cross(hx0, hz0, GridDirection.StepXOf(i), GridDirection.StepYOf(i)).ShouldBe(0, Tolerance); // leaves along the way in
            Cross(hx1, hz1, GridDirection.StepXOf(o), GridDirection.StepYOf(o)).ShouldBe(0, Tolerance); // joins along the way out
            ax.ShouldBe(turn.Ax, Tolerance);
            bz.ShouldBe(turn.Bz, Tolerance);
            for (var s = 0.0; s <= 1; s += 0.05)
            {
                turn.Sample(s, out var x, out var z, out _, out _);
                x.ShouldBeInRange(5.0, 6.0);
                z.ShouldBeInRange(5.0, 6.0);
            }
        }
    }

    [Fact]
    public void A_radius_is_clamped_to_half_a_cell_and_to_half_of_a_short_step()
    {
        CornerTurn.TryCreate(0.5, 0.5, 1.5, 0.5, 1.5, 1.5, 3, out var big).ShouldBeTrue();
        big.Ax.ShouldBe(1.0, Tolerance);                       // half a cell
        CornerTurn.TryCreate(1.3, 0.5, 1.5, 0.5, 1.5, 1.5, 0.35, out var shortIn).ShouldBeTrue();
        shortIn.Ax.ShouldBe(1.4, Tolerance);                   // half of a 0.2-cell way in
        CornerTurn.TryCreate(0.5, 0.5, 1.5, 0.5, 1.5, 1.5, 0, out _).ShouldBeFalse();
        CornerTurn.TryCreate(1.5, 0.5, 1.5, 0.5, 1.5, 1.5, 0.35, out _).ShouldBeFalse(); // no way in
    }

    [Fact]
    public void The_corner_radius_setting_is_read_and_clamped()
    {
        var config = new ClientConfig();
        config.CornerRadiusCells.ShouldBe(0.35);
        config.ApplyArgs(["--set", "corner_radius_cells=0.9"]);
        config.CornerRadiusCells.ShouldBe(CornerTurn.MaxRadius);
        config.ApplyArgs(["--set", "corner_radius_cells=-1"]);
        config.CornerRadiusCells.ShouldBe(0);
    }

    // ---- helpers ----

    private static double Cross(double ax, double az, double bx, double bz) => ax * bz - az * bx;

    private static DeltaMessage Delta(params ChangeRecord[] changes) => new(1, [], changes, []);

    private static ChangeRecord Stepped(long id, GridCell cell, GridCell next) =>
        new(id, ChangedFields.Cell | ChangedFields.Next, cell, null, next, 0, null);

    private static WorldView NewWorld(params EntityRecord[] entities)
    {
        var world = new WorldView(new ClientConfig());
        world.ApplyWelcome(new WelcomeMessage(1, 1, "map.a", 10));
        world.ApplySnapshot(new SnapshotMessage(0, "map.a", 1, entities), 0);
        return world;
    }

    private sealed record WalkResult(EntityView Entity, double MaxHeadingChange, int CornerFrames, int OutsideFrames, string FirstOutside, double MaxYawLag);

    /// <summary>
    /// Walks <paramref name="path"/> the way the server tells it (each step begins where the last ended, told on the next tick, with the facing of its
    /// direction), advancing the view at 30 fps, and measures the drawn motion.
    /// </summary>
    private static WalkResult Walk(GridCell[] path, ClientConfig config)
    {
        var world = new WorldView(config);
        world.ApplyWelcome(new WelcomeMessage(1, 1, "map.a", 10));
        world.ApplySnapshot(new SnapshotMessage(0, "map.a", 1,
            [new EntityRecord(2, EntityKinds.Monster, "monster.a", path[0], Directions.E, null, 0)]), 0);
        var entity = world.Find(2)!;

        // When each delta arrives: step i begins at the exact time the last ended, and is told on the first tick at or after it.
        var events = new List<(double At, ChangeRecord Change)>();
        var begins = 0.0;
        for (var i = 0; i + 1 <= path.Length; i++)
        {
            var told = Math.Ceiling(begins / TickSeconds - 1e-9) * TickSeconds;
            if (i + 1 == path.Length)
            {
                events.Add((told, new ChangeRecord(2, ChangedFields.Cell | ChangedFields.Next | ChangedFields.Speed, path[i], null, null, 0, null)));
                break;
            }
            var dx = path[i + 1].X - path[i].X;
            var dy = path[i + 1].Y - path[i].Y;
            var facing = GridDirection.Name(DirectionIndex(dx, dy));
            events.Add((told, new ChangeRecord(2, ChangedFields.Cell | ChangedFields.Next | ChangedFields.Speed | ChangedFields.Facing,
                path[i], facing, path[i + 1], Speed, null)));
            begins += Math.Sqrt(dx * dx + dy * dy) / Speed;
        }

        var cells = new HashSet<(int, int)>(path.Select(c => (c.X, c.Y)));
        double lastX = entity.X, lastZ = entity.Z, lastHeading = double.NaN;
        double maxChange = 0, maxLag = 0;
        int cornerFrames = 0, outside = 0;
        var firstOutside = string.Empty;
        var next = 0;
        for (var t = Frame; t < begins + 2; t += Frame)
        {
            while (next < events.Count && events[next].At <= t) world.ApplyDelta(Delta(events[next++].Change), t);
            world.Advance(t);
            double x = entity.X, z = entity.Z;
            if (!cells.Contains(((int)Math.Floor(x), (int)Math.Floor(z))))
            {
                if (outside++ == 0) firstOutside = $"t={t:0.000} ({x:0.000}, {z:0.000})";
            }
            // Off every cell centre's row and column at once: the point is on a curve, not on the grid's straight or diagonal lines.
            var offRow = Math.Abs(z - Math.Floor(z) - 0.5) > 1e-6;
            var offColumn = Math.Abs(x - Math.Floor(x) - 0.5) > 1e-6;
            var offDiagonal = Math.Abs(Math.Abs(x - Math.Floor(x) - 0.5) - Math.Abs(z - Math.Floor(z) - 0.5)) > 1e-6;
            if (offRow && offColumn && offDiagonal) cornerFrames++;

            var mx = x - lastX;
            var mz = z - lastZ;
            if (Math.Sqrt(mx * mx + mz * mz) > 1e-6)
            {
                var heading = Math.Atan2(-mx, -mz);
                if (!double.IsNaN(lastHeading)) maxChange = Math.Max(maxChange, Math.Abs(Math.IEEERemainder(heading - lastHeading, 2 * Math.PI)));
                lastHeading = heading;
                maxLag = Math.Max(maxLag, Math.Abs(Math.IEEERemainder(entity.Yaw - heading, 2 * Math.PI)));
            }
            lastX = x;
            lastZ = z;
        }
        return new WalkResult(entity, maxChange, cornerFrames, outside, firstOutside, maxLag);
    }

    private static int DirectionIndex(int dx, int dy)
    {
        for (var i = 0; i < GridDirection.Count; i++)
            if (GridDirection.StepXOf(i) == dx && GridDirection.StepYOf(i) == dy) return i;
        throw new ArgumentException("not a step");
    }
}
