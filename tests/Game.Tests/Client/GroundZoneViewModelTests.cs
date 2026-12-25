using System.Text;
using Game.Client.Core;
using Game.Client.Core.World;
using Game.Server.Net;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Tests.Client;

/// <summary>
/// T-1081: the client's picture of the ground zones in view (<see cref="WorldView.Zones"/>), which the scene draws as decals: a zone appears with its side and
/// time left, arms, drains, fades at its end or as soon as the server says it is gone, and a snapshot replaces the set.
/// </summary>
public class GroundZoneViewModelTests
{
    private const double Tolerance = 1e-9;

    private static ZoneRecord Puddle(long id = 3, int ms = 8000, int armMs = 500, bool friend = false) =>
        new(id, new GridCell(6, 4), 1, friend, ms, armMs, "vfx.skill.shockwave");

    private static WorldView NewWorld(params ZoneRecord[] zones)
    {
        var world = new WorldView(new ClientConfig());
        world.ApplyWelcome(new WelcomeMessage(1, 1, "map.tower_rooftop", 10));
        world.ApplySnapshot(new SnapshotMessage(0, "map.tower_rooftop", 1, [new EntityRecord(1, EntityKinds.Player, null, new GridCell(5, 4), Directions.S, null, 0)],
            null, zones), 0);
        return world;
    }

    private static DeltaMessage Came(params ZoneRecord[] zones) => new(1, [], [], [], Zones: zones);

    private static DeltaMessage Went(params long[] ids) => new(2, [], [], [], ZonesGone: ids);

    [Fact]
    public void A_zone_that_comes_into_view_has_its_place_size_side_and_times_on_the_view_clock()
    {
        var world = NewWorld();
        var version = world.ZoneVersion;
        world.ApplyDelta(Came(Puddle()), 10);

        var zone = world.Zones.ShouldHaveSingleItem();
        (zone.Id, zone.Cell, zone.Radius, zone.Side, zone.Friend, zone.Vfx).ShouldBe((3L, new GridCell(6, 4), 1, 3, false, "vfx.skill.shockwave"));
        zone.ArmsAt.ShouldBe(10.5, Tolerance);
        zone.EndsAt.ShouldBe(18, Tolerance);
        zone.Armed(10.4).ShouldBeFalse();
        zone.Armed(10.5).ShouldBeTrue();
        zone.Remaining(14).ShouldBe(4, Tolerance);
        world.ZoneVersion.ShouldBeGreaterThan(version);
    }

    [Fact]
    public void Its_time_left_drains_from_when_it_arms_to_its_end()
    {
        var zone = new GroundZoneMark(Puddle(ms: 8000, armMs: 500), 10);
        zone.FractionLeft(10).ShouldBe(1);
        zone.FractionLeft(10.5).ShouldBe(1, Tolerance);
        zone.FractionLeft(14.25).ShouldBe(0.5, Tolerance);
        zone.FractionLeft(18).ShouldBe(0);
        zone.FractionLeft(30).ShouldBe(0);

        // Seen when already armed (walked into view): it drains from then, as the record says only what is left.
        var late = new GroundZoneMark(Puddle(ms: 2000, armMs: 0), 5);
        late.FractionLeft(6).ShouldBe(0.5, Tolerance);
    }

    [Fact]
    public void It_fades_in_and_fades_out_over_its_last_moments()
    {
        var zone = new GroundZoneMark(Puddle(ms: 8000, armMs: 0), 10);
        zone.Opacity(10).ShouldBe(0);
        zone.Opacity(10 + GroundZoneMark.FadeSeconds / 2).ShouldBe(0.5, Tolerance);
        zone.Opacity(12).ShouldBe(1);
        zone.Opacity(18 - GroundZoneMark.FadeSeconds / 2).ShouldBe(0.5, Tolerance);
        zone.Opacity(18).ShouldBe(0);
    }

    [Fact]
    public void A_zone_the_server_says_is_gone_fades_at_once_and_is_dropped_and_one_that_expired_goes_too()
    {
        var world = NewWorld(Puddle(id: 3), Puddle(id: 4, ms: 1000, armMs: 0, friend: true));
        world.Zones.Count.ShouldBe(2);

        world.ApplyDelta(Went(3), 2);   // spent, or its caster left: long before its end
        var gone = world.Zones.Single(z => z.Id == 3);
        gone.GoneAt.ShouldBe(2);
        gone.Opacity(2 + GroundZoneMark.FadeSeconds / 2).ShouldBe(0.5, Tolerance);
        world.Advance(2 + GroundZoneMark.FadeSeconds / 2);
        world.Zones.Count.ShouldBe(2, "still fading");
        world.Advance(2 + GroundZoneMark.FadeSeconds);
        world.Zones.ShouldNotContain(z => z.Id == 3);

        world.ApplyDelta(Went(4), 1.1);   // the friend's field ended by time; the gone came a little after its end
        world.Advance(1.2);
        world.Zones.ShouldBeEmpty();
    }

    [Fact]
    public void A_zone_whose_gone_never_comes_is_dropped_a_little_after_its_end()
    {
        var world = NewWorld(Puddle(ms: 1000, armMs: 0));
        world.Advance(1 + GroundZoneMark.LateGoneSeconds - 0.1);
        world.Zones.Count.ShouldBe(1);
        world.Advance(1 + GroundZoneMark.LateGoneSeconds);
        world.Zones.ShouldBeEmpty();
    }

    [Fact]
    public void A_snapshot_replaces_the_zones_keeping_the_marks_still_in_view_and_another_map_clears_them()
    {
        var world = NewWorld(Puddle(id: 3), Puddle(id: 4));
        var kept = world.Zones.Single(z => z.Id == 4);
        kept.Announced = true;

        world.ApplySnapshot(new SnapshotMessage(5, "map.tower_rooftop", 1, [], null, [Puddle(id: 4, ms: 3000), Puddle(id: 5)]), 3);
        world.Zones.Select(z => z.Id).OrderBy(i => i).ShouldBe([4L, 5L]);
        world.Zones.Single(z => z.Id == 4).ShouldBeSameAs(kept, "no second fade-in or vfx for a zone still in view");

        world.ApplySnapshot(new SnapshotMessage(6, "map.office_floor", 1, [], null, [Puddle(id: 4)]), 4);   // ids are per map instance
        world.Zones.ShouldHaveSingleItem().ShouldNotBeSameAs(kept);
        world.ApplySnapshot(new SnapshotMessage(7, "map.office_floor", 1, []), 5);
        world.Zones.ShouldBeEmpty();
    }

    [Fact]
    public void A_zone_told_twice_stands_and_one_that_left_view_and_came_back_replaces_its_fading_mark()
    {
        var world = NewWorld(Puddle(id: 3));
        var first = world.Zones.Single();
        world.ApplyDelta(Came(Puddle(id: 3)), 1);
        world.Zones.Single().ShouldBeSameAs(first);

        world.ApplyDelta(Went(3), 2);
        world.ApplyDelta(Came(Puddle(id: 3, ms: 4000, armMs: 0)), 2.1);
        var back = world.Zones.ShouldHaveSingleItem();
        back.ShouldNotBeSameAs(first);
        back.GoneAt.ShouldBeNull();
    }

    [Fact]
    public void A_gone_for_an_unknown_zone_and_a_reset_are_harmless()
    {
        var world = NewWorld(Puddle());
        world.ApplyDelta(Went(99), 1);
        world.Zones.Count.ShouldBe(1);
        world.Reset();
        world.Zones.ShouldBeEmpty();
    }

    [Fact]
    public void The_wire_bytes_of_the_server_land_in_the_view()
    {
        var json = """{"type":"delta","tick":151,"zones":[[5,30,20,1,true,20000,500,"vfx.skill.buff"]],"zones_gone":[3]}""";
        var read = ProtocolJson.ReadServer(Encoding.UTF8.GetBytes(json));
        var world = NewWorld(Puddle(id: 3));
        world.ApplyDelta((DeltaMessage)read.Message!, 1);
        var zone = world.Zones.Single(z => z.Id == 5);
        (zone.Cell, zone.Friend, zone.EndsAt, zone.ArmsAt).ShouldBe((new GridCell(30, 20), true, 21.0, 1.5));
        world.Zones.Single(z => z.Id == 3).GoneAt.ShouldBe(1);
    }

    [Fact]
    public void Advancing_with_zones_lying_there_allocates_nothing()
    {
        var world = NewWorld(Puddle(id: 3, ms: 60_000), Puddle(id: 4, ms: 60_000));
        world.Advance(1);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++) world.Advance(1 + i * 0.033);
        (GC.GetAllocatedBytesForCurrentThread() - before).ShouldBe(0);
    }
}
