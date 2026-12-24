using System.Text;
using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Net;
using Game.Client.Core.World;
using Game.Content.ClientExport;
using Game.Server.Net;
using Game.Shared.Protocol;
using Game.Shared.Random;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.World;
using ClientSession = Game.Client.Core.ClientSession;

namespace Game.Tests.Client;

/// <summary>
/// T-1063: the own character's walk is drawn from a prediction the moment it is asked for, with no render delay, and the server's steps confirm it or
/// correct it. Everyone else is drawn as before, a render delay behind the server.
/// </summary>
public class PredictedWalkTests
{
    private const double Speed = 4;
    private const double Frame = 1.0 / 30;
    private const double Tolerance = 1e-9;
    private const long OwnId = 1;
    private const long OtherId = 2;

    private static readonly MapGrid Grid = TestGrids.Parse(
        "..........",
        "..........",
        "..........",
        "....#.....",
        "..........",
        "..........");

    private static readonly PathLimits Limits = new(32, 1000);

    private static GridCell C(int x, int y) => new(x, y);

    private static WorldView NewWorld(ClientConfig? config = null)
    {
        var world = new WorldView(config ?? new ClientConfig { PredictionConfirmSeconds = 100 });   // no server answers in most of these: no time limit
        world.ApplyWelcome(new WelcomeMessage(1, OwnId, Grid.MapId, 10));
        world.ApplySnapshot(new SnapshotMessage(0, Grid.MapId, OwnId,
        [
            new EntityRecord(OwnId, EntityKinds.Player, "job.a", C(0, 4), Directions.E, null, 0),
            new EntityRecord(OtherId, EntityKinds.Player, "job.a", C(0, 5), Directions.E, null, 0),
        ]), 0);
        world.Advance(0);
        return world;
    }

    private static void Deliver(WorldView world, double now, params ChangeRecord[] changes) => world.ApplyDelta(new DeltaMessage(1, [], changes, []), now);

    private static ChangeRecord Step(long id, GridCell cell, GridCell next) =>
        new(id, ChangedFields.Cell | ChangedFields.Next | ChangedFields.Speed, cell, null, next, Speed, null);

    private static ChangeRecord Stop(long id, GridCell cell) =>
        new(id, ChangedFields.Cell | ChangedFields.Next | ChangedFields.Speed, cell, null, null, 0, null);

    // ---- zero delay for the own character only ----

    [Fact]
    public void The_own_character_moves_at_once_and_another_waits_the_render_delay()
    {
        var world = NewWorld();
        var own = world.Find(OwnId)!;
        var other = world.Find(OtherId)!;
        world.PredictWalk(Grid, C(5, 4), Speed, Limits, 1).ShouldBeTrue();
        world.Predicting.ShouldBeTrue();
        own.Predicting.ShouldBeTrue();
        Deliver(world, 1, Step(OtherId, C(0, 5), C(1, 5)));   // the other one starts walking on the server at the same moment

        world.Advance(1 + Frame);
        own.X.ShouldBe(0.5 + Speed * Frame, Tolerance);       // one frame after the tap it is a frame's walk along
        other.X.ShouldBe(0.5, Tolerance);                      // still held back by the render delay
        world.Advance(1 + world.RenderDelay + Frame);
        other.X.ShouldBe(0.5 + Speed * Frame, Tolerance);
        other.Predicting.ShouldBeFalse();
    }

    [Fact]
    public void Without_a_prediction_the_own_character_waits_like_everyone_else()
    {
        var world = NewWorld();
        var own = world.Find(OwnId)!;
        Deliver(world, 1, Step(OwnId, C(0, 4), C(1, 4)));
        world.Advance(1 + Frame);
        own.X.ShouldBe(0.5, Tolerance);
        world.Advance(1 + world.RenderDelay + Frame);
        own.X.ShouldBe(0.5 + Speed * Frame, Tolerance);
    }

    // ---- agreeing ----

    [Fact]
    public void Agreeing_server_steps_change_nothing_drawn_and_the_walk_ends_on_the_servers_cell()
    {
        var alone = NewWorld();
        alone.PredictWalk(Grid, C(5, 4), Speed, Limits, 1);
        var confirmed = NewWorld();
        confirmed.PredictWalk(Grid, C(5, 4), Speed, Limits, 1);

        // The server's steps arrive a round trip and a tick after the drawing took each one.
        var lag = 0.15;
        var events = new List<(double At, ChangeRecord Change)>();
        for (var i = 0; i < 5; i++) events.Add((1 + lag + i / Speed, Step(OwnId, C(i, 4), C(i + 1, 4))));
        events.Add((1 + lag + 5 / Speed, Stop(OwnId, C(5, 4))));

        var next = 0;
        for (var t = 1.0; t < 4; t += Frame)
        {
            while (next < events.Count && events[next].At <= t) Deliver(confirmed, t, events[next++].Change);
            alone.Advance(t);
            confirmed.Advance(t);
            confirmed.Find(OwnId)!.X.ShouldBe(alone.Find(OwnId)!.X, Tolerance, $"t={t}");
            confirmed.Find(OwnId)!.Z.ShouldBe(alone.Find(OwnId)!.Z, Tolerance, $"t={t}");
        }
        var own = confirmed.Find(OwnId)!;
        (own.X, own.Z).ShouldBe((5.5, 4.5));
        own.IsWalking.ShouldBeFalse();
        confirmed.Predicting.ShouldBeFalse();                  // it arrived on the server's cell: back to the server's steps
        own.Predicting.ShouldBeFalse();
        confirmed.PredictionCorrections.ShouldBe(0);
        alone.Predicting.ShouldBeTrue();                       // the server never confirmed this one: it waits on the end cell
    }

    [Fact]
    public void A_walk_around_a_wall_is_drawn_with_rounded_corners_inside_the_paths_cells()
    {
        var world = NewWorld();
        world.PredictWalk(Grid, C(8, 3), Speed, Limits, 1).ShouldBeTrue();
        var route = world.PredictedRoute.Select(c => (c.X, c.Y)).ToHashSet();
        var own = world.Find(OwnId)!;
        var curved = 0;
        for (var t = 1.0; t < 5; t += Frame)
        {
            world.Advance(t);
            route.ShouldContain(((int)Math.Floor(own.X), (int)Math.Floor(own.Z)), $"t={t} ({own.X}, {own.Z})");
            var offRow = Math.Abs(own.Z - Math.Floor(own.Z) - 0.5) > 1e-6;
            var offColumn = Math.Abs(own.X - Math.Floor(own.X) - 0.5) > 1e-6;
            var offDiagonal = Math.Abs(Math.Abs(own.X - Math.Floor(own.X) - 0.5) - Math.Abs(own.Z - Math.Floor(own.Z) - 0.5)) > 1e-6;
            if (offRow && offColumn && offDiagonal) curved++;
        }
        curved.ShouldBeGreaterThan(0, "the corners were drawn sharp");
        (own.X, own.Z).ShouldBe((8.5, 3.5));
    }

    [Fact]
    public void A_second_tap_while_walking_turns_at_the_next_cell_without_a_jump()
    {
        var world = NewWorld();
        var own = world.Find(OwnId)!;
        world.PredictWalk(Grid, C(5, 4), Speed, Limits, 1);
        world.Advance(1.1);                                    // 0.4 cells along the first step
        var (x, z) = (own.X, own.Z);
        world.PredictWalk(Grid, C(1, 0), Speed, Limits, 1.1).ShouldBeTrue();
        world.PredictedRoute[0].ShouldBe(C(1, 4));             // from the cell it was walking to
        world.Advance(1.1);
        (own.X, own.Z).ShouldBe((x, z));
        var lastX = own.X;
        var lastZ = own.Z;
        for (var t = 1.1 + Frame; t < 3; t += Frame)
        {
            world.Advance(t);
            Math.Sqrt((own.X - lastX) * (own.X - lastX) + (own.Z - lastZ) * (own.Z - lastZ)).ShouldBeLessThan(Speed * Frame + 1e-6, $"t={t} from ({lastX}, {lastZ}) to ({own.X}, {own.Z}) route {string.Join(" ", world.PredictedRoute)}");
            (lastX, lastZ) = (own.X, own.Z);
        }
        (own.X, own.Z).ShouldBe((1.5, 0.5));
    }

    [Fact]
    public void A_server_speed_change_is_taken_for_the_rest_of_the_walk()
    {
        var world = NewWorld();
        var own = world.Find(OwnId)!;
        world.PredictWalk(Grid, C(9, 4), Speed, Limits, 0);
        Deliver(world, 0.1, new ChangeRecord(OwnId, ChangedFields.Next | ChangedFields.Speed, default, null, C(1, 4), 2 * Speed, null));
        for (var t = 0.0; t < 1 + 1e-9; t += Frame) world.Advance(t);
        own.X.ShouldBeGreaterThan(0.5 + Speed * 1 + 0.5);      // the steps queued after the change are walked at twice the speed
        for (var t = 1.0; t < 3; t += Frame) world.Advance(t);
        (own.X, own.Z).ShouldBe((9.5, 4.5));
    }

    // ---- correcting ----

    [Fact]
    public void A_stop_on_another_cell_glides_back_from_where_it_is_drawn()
    {
        var world = NewWorld();
        var own = world.Find(OwnId)!;
        world.PredictWalk(Grid, C(5, 4), Speed, Limits, 1);
        Deliver(world, 1.1, Step(OwnId, C(0, 4), C(1, 4)));
        world.Advance(1.6);                                    // two cells along
        Deliver(world, 1.6, Stop(OwnId, C(1, 4)));            // stunned on (1, 4)
        world.Predicting.ShouldBeFalse();
        world.PredictionCorrections.ShouldBe(1);
        var (x, z) = (own.X, own.Z);
        world.Advance(1.6 + Frame);
        Math.Abs(own.X - x).ShouldBeLessThan(0.5, "no jump");
        (own.Z - z).ShouldBe(0, Tolerance);
        world.Advance(5);
        (own.X, own.Z).ShouldBe((1.5, 4.5));
        own.Predicting.ShouldBeFalse();
    }

    [Fact]
    public void A_correction_farther_than_the_snap_distance_snaps()
    {
        var world = NewWorld(new ClientConfig { SnapDistanceCells = 1, PredictionConfirmSeconds = 100 });
        var own = world.Find(OwnId)!;
        world.PredictWalk(Grid, C(5, 4), Speed, Limits, 1);
        Deliver(world, 1.1, Step(OwnId, C(0, 4), C(1, 4)));
        world.Advance(2);                                      // about four cells along
        Deliver(world, 2, Stop(OwnId, C(1, 4)));
        (own.X, own.Z).ShouldBe((1.5, 4.5));
    }

    [Fact]
    public void A_refused_move_goes_back_and_one_for_an_older_tap_does_not()
    {
        var world = NewWorld();
        var own = world.Find(OwnId)!;
        world.PredictWalk(Grid, C(5, 4), Speed, Limits, 1);
        world.Advance(1.2);
        world.RefusedMove(C(9, 9), 1.2);
        world.Predicting.ShouldBeTrue();
        world.RefusedMove(C(5, 4), 1.2);
        world.Predicting.ShouldBeFalse();
        world.Advance(5);
        (own.X, own.Z).ShouldBe((0.5, 4.5));                   // the server never left (0, 4)
    }

    [Fact]
    public void No_answer_in_time_goes_back_to_the_servers_cell()
    {
        var world = NewWorld(new ClientConfig { PredictionConfirmSeconds = 0.5 });
        var own = world.Find(OwnId)!;
        world.PredictWalk(Grid, C(5, 4), Speed, Limits, 1);
        world.Advance(1.4);
        world.Predicting.ShouldBeTrue();
        world.Advance(1.6);
        world.Predicting.ShouldBeFalse();
        world.Advance(5);
        (own.X, own.Z).ShouldBe((0.5, 4.5));
    }

    [Fact]
    public void A_knock_back_mid_walk_ends_the_prediction_and_is_drawn_as_the_server_says()
    {
        var world = NewWorld();
        var own = world.Find(OwnId)!;
        world.PredictWalk(Grid, C(5, 4), Speed, Limits, 1);
        Deliver(world, 1.1, Step(OwnId, C(0, 4), C(1, 4)));
        world.Advance(1.3);
        Deliver(world, 1.3, Stop(OwnId, C(1, 1)));            // pushed north
        world.Predicting.ShouldBeFalse();
        world.Advance(5);
        (own.X, own.Z).ShouldBe((1.5, 1.5));
    }

    [Fact]
    public void Death_and_a_snapshot_end_the_prediction()
    {
        var world = NewWorld();
        world.PredictWalk(Grid, C(5, 4), Speed, Limits, 1);
        Deliver(world, 1.1, new ChangeRecord(OwnId, ChangedFields.Dead, default, null, null, 0, null, Dead: true));
        world.Predicting.ShouldBeFalse();
        world.PredictWalk(Grid, C(5, 4), Speed, Limits, 1.2).ShouldBeFalse();   // nothing is predicted for the dead

        var warped = NewWorld();
        warped.PredictWalk(Grid, C(5, 4), Speed, Limits, 1);
        warped.ApplySnapshot(new SnapshotMessage(5, Grid.MapId, OwnId, [new EntityRecord(OwnId, EntityKinds.Player, "job.a", C(9, 0), Directions.E, null, 0)]), 1.2);
        warped.Predicting.ShouldBeFalse();
        warped.Find(OwnId)!.Predicting.ShouldBeFalse();
        (warped.Find(OwnId)!.X, warped.Find(OwnId)!.Z).ShouldBe((9.5, 0.5));
    }

    [Fact]
    public void Nothing_is_predicted_on_another_map_without_speed_or_without_a_path()
    {
        var world = NewWorld();
        world.PredictWalk(TestGrids.SampleGrid("map.starter_meadow"), C(5, 4), Speed, Limits, 1).ShouldBeFalse();
        world.PredictWalk(Grid, C(5, 4), 0, Limits, 1).ShouldBeFalse();
        world.PredictWalk(Grid, C(4, 3), Speed, Limits, 1).ShouldBeFalse();   // a wall
        world.Predicting.ShouldBeFalse();
    }

    [Fact]
    public void An_unpredictable_second_tap_hands_the_walk_back_to_the_server()
    {
        var world = NewWorld();
        world.PredictWalk(Grid, C(5, 4), Speed, Limits, 1);
        world.Advance(1.2);
        world.PredictWalk(Grid, C(4, 3), Speed, Limits, 1.2).ShouldBeFalse();
        world.Predicting.ShouldBeFalse();
        world.Find(OwnId)!.Predicting.ShouldBeFalse();
        world.Advance(5);
        (world.Find(OwnId)!.X, world.Find(OwnId)!.Z).ShouldBe((0.5, 4.5));
    }

    [Fact]
    public void Advancing_a_predicted_walk_allocates_nothing()
    {
        var world = NewWorld();
        world.PredictWalk(Grid, C(8, 3), Speed, Limits, 0);
        var t = 0.0;
        world.Advance(t += 0.01);
        AllocationProbe.MinAllocatedBytes(() =>
        {
            for (var i = 0; i < 60; i++) world.Advance(t += 0.01);
        }).ShouldBe(0);
    }

    // ---- the predicted swing ----

    [Fact]
    public void A_predicted_swing_plays_at_once_and_the_servers_matching_swing_does_not_play_again()
    {
        var world = NewWorld();
        var own = world.Find(OwnId)!;
        world.PredictSwing(OtherId, 1);
        own.AttackCount.ShouldBe(1);
        world.ApplyHits([new HitRecord(OwnId, OtherId, 5, HitResults.Hit)], 1.1, 2);
        world.Advance(1.1 + world.RenderDelay + 0.01);
        own.AttackCount.ShouldBe(1);                           // the server's first swing was the predicted one
        world.ApplyHits([new HitRecord(OwnId, OtherId, 5, HitResults.Hit)], 1.8, 3);
        world.Advance(1.8 + world.RenderDelay + 0.01);
        own.AttackCount.ShouldBe(2);                           // the next one plays
    }

    // ---- the session ----

    [Fact]
    public void A_ground_tap_predicts_once_the_walk_speed_is_known_and_the_setting_turns_it_off()
    {
        var (session, socket) = Playing(new ClientConfig { AllowCleartext = true });
        session.TapGround(C(8, 5), 1);
        session.World.Predicting.ShouldBeFalse();              // no speed known yet: drawn from the server's steps

        socket.Push(new StatsMessage(0, [], [new DerivedRecord(DerivedStats.MoveSpeed, 4)]));
        session.Update(1, 1);
        session.TapGround(C(8, 5), 1);
        socket.Sent.Last().ShouldBe("""{"type":"move","cell":[8,5]}""");   // the order is sent as before
        session.World.Predicting.ShouldBeTrue();

        socket.Push(new RejectedMessage(MessageTypes.Move, Game.Server.World.MovementReasons.NoPath, C(8, 5)));
        session.Update(1.1, 1.1);
        session.World.Predicting.ShouldBeFalse();

        var (off, offSocket) = Playing(new ClientConfig { AllowCleartext = true, PredictOwnMovement = false });
        offSocket.Push(new StatsMessage(0, [], [new DerivedRecord(DerivedStats.MoveSpeed, 4)]));
        off.Update(1, 1);
        off.TapGround(C(8, 5), 1);
        off.World.Predicting.ShouldBeFalse();
    }

    [Fact]
    public void A_monster_tap_out_of_reach_walks_to_the_first_cell_in_reach_and_within_reach_swings()
    {
        var (session, socket) = Playing(new ClientConfig { AllowCleartext = true },
            new EntityRecord(7, EntityKinds.Monster, "monster.gel_slime", C(9, 5), Directions.S, null, 0, 1),
            new EntityRecord(8, EntityKinds.Monster, "monster.gel_slime", C(6, 6), Directions.S, null, 0, 1));
        socket.Push(new StatsMessage(0, [], [new DerivedRecord(DerivedStats.MoveSpeed, 4)]));
        session.Update(1, 1);
        var reach = Bundle().UnarmedAttackRange;
        reach.ShouldBeGreaterThan(0);

        session.TapEntity(7);
        session.World.Predicting.ShouldBeTrue();
        GridDistance.Chebyshev(session.World.PredictedRoute[^1], C(9, 5)).ShouldBe(reach);
        socket.Push(new AttackStoppedMessage(7, AttackReasons.TargetDead));
        session.Update(1.1, 1.1);
        session.World.Predicting.ShouldBeFalse();

        session.Update(5, 5);
        var swings = session.World.Own!.AttackCount;
        session.TapEntity(8);                                  // beside it (one cell away)
        session.World.Predicting.ShouldBeFalse();
        session.World.Own!.AttackCount.ShouldBe(swings + 1);
    }

    [Fact]
    public void The_bundle_carries_the_weapons_attack_range_and_the_unarmed_one()
    {
        var content = TestGrids.SampleContent;
        var bundle = Bundle();
        bundle.UnarmedAttackRange.ShouldBe(content.Balance.Combat.PlayerAttackRange);
        foreach (var item in content.Items.All)
        {
            var expected = item.Equip is { WeaponType: not null } weapon ? weapon.AttackRange : 0;
            bundle.Item(item.Id)!.AttackRange.ShouldBe(expected, item.Id);
        }
    }

    [Fact]
    public void The_prediction_settings_are_read()
    {
        var config = new ClientConfig();
        config.PredictOwnMovement.ShouldBeTrue();
        config.ApplyArgs(["--set", "predict_own_movement=0", "--set", "prediction_confirm_seconds=0.01", "--set", "predict_max_path_cells=0", "--set", "predicted_swing_seconds=-1"]);
        config.PredictOwnMovement.ShouldBeFalse();
        config.PredictionConfirmSeconds.ShouldBe(0.1);
        config.PredictMaxPathCells.ShouldBe(1);
        config.PredictedSwingSeconds.ShouldBe(0);
        config.ApplyJson("""{"predict_own_movement": true}"""u8);
        config.PredictOwnMovement.ShouldBeTrue();
    }

    // ---- helpers ----

    private static DisplayBundle Bundle()
    {
        var file = ClientBundleExporter.Export(TestGrids.SampleContent);
        DisplayBundle.TryRead(file.FileBytes, out var bundle, out _).ShouldBe(BundleStatus.Ok);
        return bundle!;
    }

    private sealed class ScriptedSocket : IClientSocket
    {
        public readonly Queue<SocketEvent> Events = new();
        public readonly List<string> Sent = new();

        public void Open(string url) { }

        public void Send(byte[] utf8) => Sent.Add(Encoding.UTF8.GetString(utf8));

        public void Close() { }

        public bool TryDequeue(out SocketEvent socketEvent) => Events.TryDequeue(out socketEvent);

        public void Push(ServerMessage message) => Events.Enqueue(new SocketEvent(SocketEventKind.Message, message));
    }

    private static (ClientSession Session, ScriptedSocket Socket) Playing(ClientConfig config, params EntityRecord[] entities)
    {
        var socket = new ScriptedSocket();
        var session = new ClientSession(config, Bundle(), socket, new Pcg32Random(1));
        session.Login("Ada", 0);
        socket.Events.Enqueue(new SocketEvent(SocketEventKind.Opened));
        socket.Push(new WelcomeMessage(1, OwnId, "map.starter_meadow", 10, null, "secret-token"));
        var all = new List<EntityRecord> { new(OwnId, EntityKinds.Player, "job.wanderer", C(5, 5), Directions.N, null, 0) };
        all.AddRange(entities);
        socket.Push(new SnapshotMessage(1, "map.starter_meadow", OwnId, all, new VitalsRecord(40, 40, 10, 10)));
        session.Update(0, 0);
        session.Connection.Phase.ShouldBe(ConnectionPhase.Online);
        socket.Sent.Clear();
        return (session, socket);
    }
}
