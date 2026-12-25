using System.Text;
using Game.Content.Registry;
using Game.Server.Events;
using Game.Server.Net;
using Game.Server.World;
using Game.Server.World.Aoi;
using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Server.World.GroundZones;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.World;
using Xunit.Abstractions;
using static Game.Tests.Server.TriggerFixture;

namespace Game.Tests.Server;

/// <summary>
/// T-1081: ground zones (T-1008) reach the clients in view through the AOI's snapshots and deltas: a zone that is not hidden is told once when it comes into
/// view (placed, or the observer came near) and by id when it ends or leaves view; friend or foe by the observer's side; a hidden zone never. The zone skills
/// are the YAML of <see cref="TriggerFixture"/> (a Firewall that lasts 2 s, a supply crate for allies, a hidden Ping Spike) and the rooftop's Drip Tray.
/// The rig's AOI has buckets of 4 cells and a window of one bucket around the observer's: an observer at x 2 sees x 0 to 7.
/// </summary>
public class GroundZoneViewTests(ITestOutputHelper output)
{
    private const string Firewall = "skill.t_firewall";
    private const string PingSpike = "skill.t_ping_spike";
    private const string Restock = "skill.t_restock";
    private const int FirewallMs = 2000;

    private static readonly MonsterDef Dummy = TestCombat.Monster("monster.v_dummy", maxHp: 1_000_000, aspd: 0.001);

    private static CombatRig Rig() =>
        new(TestCombat.Open(40, 12), [Dummy], TestCombat.Balance() with { Zones = new ZoneBalanceDef() }, effects: Effects, content: Db, zones: true, aoi: true);

    private static EntityId Player(CombatRig rig, int x, int y) =>
        rig.AddPlayer(new GridCell(x, y), TestCombat.PlayerSheet(maxHp: 1000, hpRegen: 0, spRegen: 0, maxSp: 200));

    private static (EntityId Id, RecordingSink Sink) Observer(CombatRig rig, int x, int y)
    {
        var id = Player(rig, x, y);
        rig.Ticks();
        var sink = new RecordingSink();
        rig.Get(id).View = sink;
        rig.Ticks();
        return (id, sink);
    }

    private static ZonePlaced CastAt(CombatRig rig, EntityId caster, string skill, int x, int y)
    {
        var before = rig.Of<ZonePlaced>().Count;
        rig.Instance.Events.Publish(new SkillRequested(caster, skill, 1, null, new GridCell(x, y), rig.Now));
        rig.TickUntil(() => rig.Of<ZonePlaced>().Count > before, 10, "the zone is placed");
        rig.Of<SkillRefused>().ShouldBeEmpty();
        return rig.Of<ZonePlaced>()[^1];
    }

    private static List<ZoneView> Shown(RecordingSink sink) => sink.Deltas.SelectMany(d => d.Zones!).Concat(sink.Snapshots.SelectMany(s => s.Zones!)).ToList();

    private static List<long> Gone(RecordingSink sink) => sink.Deltas.SelectMany(d => d.ZonesGone!).ToList();

    private static AoiSystem Aoi(CombatRig rig) => rig.Instance.Systems.OfType<AoiSystem>().Single();

    [Fact]
    public void A_zone_placed_in_view_is_told_once_with_its_place_size_side_time_and_vfx_and_gone_when_it_expires()
    {
        var rig = Rig();
        var (me, sink) = Observer(rig, 2, 5);
        var placed = CastAt(rig, me, Firewall, 4, 5);
        rig.Ticks();

        var shown = sink.Deltas.Where(d => d.Zones!.Count > 0).ShouldHaveSingleItem();
        var zone = shown.Zones!.ShouldHaveSingleItem();
        (zone.Id, zone.Center, zone.Radius, zone.Friend, zone.ArmMs, zone.Vfx).ShouldBe((placed.ZoneId, new GridCell(4, 5), 1, true, 0, "vfx.skill.buff"));
        zone.Ms.ShouldBe((int)(placed.EndsAtMs - shown.Tick * TickRate.IntervalMs));
        zone.Ms.ShouldBe(FirewallMs);   // told on the tick it was placed

        rig.TickUntil(() => rig.Of<ZoneEnded>().Count > 0, 40, "the Firewall burns out");
        rig.Ticks();
        rig.Of<ZoneEnded>().Single().Reason.ShouldBe(GroundZoneEndReasons.Expired);
        Gone(sink).ShouldBe([placed.ZoneId]);
        Shown(sink).Count.ShouldBe(1, "told once, never again while it lay there");
        Aoi(rig).ZoneCount.ShouldBe(0);
    }

    [Fact]
    public void A_monsters_zone_is_a_foes_and_a_players_zone_is_a_friends_for_every_player_in_view()
    {
        var rig = Rig();
        var (_, mine) = Observer(rig, 2, 5);
        var (other, theirs) = Observer(rig, 3, 8);
        var monster = rig.AddMonster(Dummy, new GridCell(6, 9));
        rig.Ticks();

        var foes = CastAt(rig, monster, Firewall, 5, 6);
        var friends = CastAt(rig, other, Firewall, 2, 6);
        rig.Ticks();

        foreach (var sink in new[] { mine, theirs })
        {
            var shown = Shown(sink).ToDictionary(z => z.Id);
            shown[foes.ZoneId].Friend.ShouldBeFalse();
            shown[friends.ZoneId].Friend.ShouldBeTrue();
        }
    }

    [Fact]
    public void In_a_team_fight_a_zone_is_a_friends_only_for_its_casters_team()
    {
        var rig = Rig();
        var caster = Player(rig, 4, 4);
        rig.Ticks();
        rig.Get(caster).Team = 1;
        var (teammate, ally) = Observer(rig, 2, 5);
        var (opponent, enemy) = Observer(rig, 5, 7);
        rig.Get(teammate).Team = 1;
        rig.Get(opponent).Team = 2;

        var placed = CastAt(rig, caster, Firewall, 4, 6);
        rig.Ticks();

        placed.CasterSide.ShouldBe(rig.Get(caster).Side);
        Shown(ally).Single(z => z.Id == placed.ZoneId).Friend.ShouldBeTrue();
        Shown(enemy).Single(z => z.Id == placed.ZoneId).Friend.ShouldBeFalse();
    }

    [Fact]
    public void A_player_who_walks_into_view_sees_a_zone_already_lying_there_with_the_time_it_has_left_and_walking_away_removes_it()
    {
        var rig = Rig();
        var (me, sink) = Observer(rig, 2, 5);
        var caster = Player(rig, 30, 5);
        rig.Ticks();
        var placed = CastAt(rig, caster, Restock, 31, 5);   // 30 s, far out of view
        rig.Ticks(3);
        Shown(sink).ShouldBeEmpty();

        rig.Get(me).Cell = new GridCell(27, 5);   // into view: x 24 to 35
        rig.Ticks();
        var delta = sink.Deltas.Last(d => d.Zones!.Count > 0);
        var zone = delta.Zones!.ShouldHaveSingleItem();
        zone.Id.ShouldBe(placed.ZoneId);
        zone.Ms.ShouldBe((int)(placed.EndsAtMs - delta.Tick * TickRate.IntervalMs));
        zone.Ms.ShouldBeLessThan(30_000);

        rig.Get(me).Cell = new GridCell(2, 5);   // and out again
        rig.Ticks();
        Gone(sink).ShouldBe([placed.ZoneId]);
        rig.Of<ZoneEnded>().ShouldBeEmpty("the zone still lies there; it only left this view");

        rig.Get(me).Cell = new GridCell(28, 6);   // back: told again
        rig.Ticks();
        Shown(sink).Count(z => z.Id == placed.ZoneId).ShouldBe(2);
    }

    [Fact]
    public void A_snapshot_carries_every_zone_in_view()
    {
        var rig = Rig();
        var (me, sink) = Observer(rig, 2, 5);
        var near = CastAt(rig, me, Restock, 4, 5);
        var far = CastAt(rig, me, Restock, 7, 9);
        rig.Ticks();

        rig.World.TryEnqueue(new RequestSnapshot(me));
        rig.Ticks();
        sink.Snapshots[^1].Zones!.Select(z => z.Id).ShouldBe([near.ZoneId, far.ZoneId]);
    }

    [Fact]
    public void A_zone_that_ends_early_is_gone_at_once()
    {
        var rig = Rig();
        var (me, sink) = Observer(rig, 2, 5);
        var placed = CastAt(rig, me, Restock, 4, 5);
        rig.Ticks();
        Shown(sink).ShouldHaveSingleItem();

        rig.World.Despawn(me);   // the caster leaves: its zones end (caster_gone); a second player watches
        var (_, watcher) = Observer(rig, 3, 6);
        rig.Ticks(2);
        rig.Of<ZoneEnded>().Single().Reason.ShouldBe(GroundZoneEndReasons.CasterGone);
        Aoi(rig).ZoneCount.ShouldBe(0);
        Shown(watcher).Where(z => z.Id == placed.ZoneId).ShouldBeEmpty("it ended before this observer could be told");
    }

    [Fact]
    public void A_hidden_zone_reaches_nobody_not_even_its_caster_or_the_casters_side()
    {
        var rig = Rig();
        var (me, sink) = Observer(rig, 2, 5);
        var (_, ally) = Observer(rig, 3, 6);
        var monster = rig.AddMonster(Dummy, new GridCell(6, 9));
        rig.Ticks();

        var trap = CastAt(rig, me, PingSpike, 5, 5);
        var theirs = CastAt(rig, monster, PingSpike, 3, 3);
        rig.Ticks(10);
        rig.World.TryEnqueue(new RequestSnapshot(me));
        rig.Ticks();

        (trap.Hidden, theirs.Hidden).ShouldBe((true, true));
        Shown(sink).ShouldBeEmpty();
        Shown(ally).ShouldBeEmpty();
        Aoi(rig).ZoneCount.ShouldBe(0);
        rig.Get(monster).ShouldNotBeNull();
    }

    [Fact]
    public void The_view_writer_puts_zones_on_the_wire_and_the_client_reads_them_back()
    {
        var rig = Rig();
        var me = Player(rig, 2, 5);
        rig.Ticks();
        var sink = new WireSink();
        rig.Get(me).View = sink;
        rig.Ticks();
        var placed = CastAt(rig, me, Firewall, 4, 5);
        rig.Ticks();
        rig.World.TryEnqueue(new RequestSnapshot(me));
        rig.Ticks();
        rig.TickUntil(() => rig.Of<ZoneEnded>().Count > 0, 40, "it burns out");
        rig.Ticks();

        var deltas = sink.Messages.OfType<DeltaMessage>().ToList();
        var appeared = deltas.SelectMany(d => d.Zones ?? []).ShouldHaveSingleItem();
        appeared.ShouldBe(new ZoneRecord(placed.ZoneId, new GridCell(4, 5), 1, true, FirewallMs, 0, "vfx.skill.buff"));
        sink.Messages.OfType<SnapshotMessage>().Last().Zones!.ShouldHaveSingleItem().Id.ShouldBe(placed.ZoneId);
        deltas.SelectMany(d => d.ZonesGone ?? []).ShouldBe([placed.ZoneId]);
        sink.Texts.ShouldContain(t => t.Contains($"\"zones\":[[{placed.ZoneId},4,5,1,true,{FirewallMs},0,\"vfx.skill.buff\"]]"));
        sink.Texts.ShouldContain(t => t.Contains($"\"zones_gone\":[{placed.ZoneId}]"));
        foreach (var text in sink.Texts) text.ShouldNotContain("damage");
    }

    [Fact]
    public void After_a_hot_reload_the_observer_gets_a_snapshot_without_the_old_zones_and_never_hears_of_them_again()
    {
        var rig = Rig();
        var (me, sink) = Observer(rig, 2, 5);
        var placed = CastAt(rig, me, Restock, 4, 5);
        rig.Ticks();
        Shown(sink).ShouldHaveSingleItem();
        var snapshots = sink.Snapshots.Count;
        var deltas = sink.Deltas.Count;

        var swap = new Game.Server.World.Reload.ContentSwap(Game.Server.World.Reload.ServerContent.Build(Db), _ => null);
        rig.World.Reload(swap);   // the real swap, between two ticks: players off and back on, every content-reloadable system takes the new set
        rig.TickUntil(() => swap.Done, 10, "the instance swaps");
        rig.Ticks(3);

        rig.Instance.Systems.OfType<GroundZoneSystem>().Single().Count.ShouldBe(0);
        Aoi(rig).ZoneCount.ShouldBe(0);
        sink.Snapshots.Count.ShouldBeGreaterThan(snapshots, "the returning player is given a new view");
        sink.Snapshots[^1].Zones!.ShouldBeEmpty();
        sink.Deltas.Skip(deltas).SelectMany(d => d.Zones!.Select(z => z.Id).Concat(d.ZonesGone!)).ShouldNotContain(placed.ZoneId);
    }

    [Fact]
    public void The_drip_trays_puddle_on_the_rooftop_is_shown_to_the_player_under_it_as_a_foes_arming_zone()
    {
        var library = new EffectLibrary(Db.Skills.All, Db.Items.All, Db.Statuses.All, Db.Dialogue.All, Db.Quests.All);
        var drip = Db.Monsters.Get("monster.drip_tray");
        var rig = new CombatRig(TestCombat.Open(40, 12), [drip], TestCombat.Balance(), effects: library, content: Db, zones: true, aoi: true, triggers: true, auras: true);
        var (me, sink) = Observer(rig, 6, 4);
        var tray = rig.AddMonster(drip, new GridCell(8, 4));
        rig.Ticks();
        var level = drip.Ai.Skills.Single(s => s.SkillId == "skill.drip_puddle").Level;
        rig.Instance.Events.Publish(new SkillRequested(tray, "skill.drip_puddle", level, me, null, rig.Now));
        rig.TickUntil(() => rig.Of<ZonePlaced>().Count > 0, 10, "the puddle is placed");
        rig.Ticks();

        var zone = Shown(sink).ShouldHaveSingleItem();
        var def = Db.Skills.Get("skill.drip_puddle").Effects.OfType<ZoneEffect>().Single();
        (zone.Center, zone.Radius, zone.Friend, zone.ArmMs, zone.Vfx).ShouldBe((new GridCell(6, 4), def.Radius, false, def.ArmDelayMs, def.VfxAssetKey));
        zone.Ms.ShouldBe(def.ArmDelayMs + 8000);
    }

    /// <summary>
    /// The §9 budget is 10 KB/s per client with 50 visible entities. Zones cost bytes only when one comes into view or goes: eight players in view each lay
    /// another Firewall as soon as they have none lying, for 60 s of simulated time (measured: 6 to 7 zones appear and as many go every second in this view,
    /// far more than a real fight). Measured on the real writer's bytes; the zone part is what the same message costs with and without its zone arrays.
    /// </summary>
    [Fact]
    public void Zone_bytes_per_second_with_several_new_zones_a_second_in_view_stay_far_inside_the_budget()
    {
        var rig = Rig();
        var me = Player(rig, 2, 5);
        var casters = Enumerable.Range(0, 8).Select(i => Player(rig, 1 + i % 4, 2 + i / 4 * 6)).ToList();
        rig.Ticks();
        var sink = new WireSink();
        rig.Get(me).View = sink;
        rig.Ticks();
        sink.Clear();

        const int ticks = 600;
        var cell = 0;
        for (var t = 0; t < ticks; t++)
        {
            foreach (var caster in casters)
            {
                var zones = rig.Instance.Systems.OfType<GroundZoneSystem>().Single();
                if (zones.CountOf(caster) > 0 || rig.Of<ZoneRequested>().Count(r => r.Caster == caster) > rig.Of<ZonePlaced>().Count(p => p.Caster == caster)) continue;
                rig.Instance.Events.Publish(new SkillRequested(caster, Firewall, 1, null, new GridCell(cell++ % 7 + 1, 6), rig.Now));
            }
            rig.Ticks();
        }
        var seconds = ticks / (double)TickRate.Hz;
        var placed = rig.Of<ZonePlaced>().Count;
        var zoneBytes = sink.ZoneBytes / seconds;
        var allBytes = sink.Bytes / seconds;
        output.WriteLine($"{placed} zones placed in {seconds:F0} s ({placed / seconds:F1}/s) in view of one observer with {rig.Instance.Entities.Count} entities");
        output.WriteLine($"zone bytes: {zoneBytes:F0} B/s ({zoneBytes / 1024:F3} KB/s); all view bytes (with the fire's hits): {allBytes / 1024:F2} KB/s");
        output.WriteLine($"one zone appearing costs {sink.BytesPerAppearance:F0} B, one going {sink.BytesPerGone:F0} B; budget (ARCHITECTURE §9): 10 KB/s per client");

        (placed / seconds).ShouldBeGreaterThan(3.5);
        zoneBytes.ShouldBeLessThan(0.05 * 10 * 1024, "zones take under 5% of the per-client budget even at several a second");
    }

    /// <summary>Writes every message with the tick thread's writer and reads it back as the client does.</summary>
    private sealed class WireSink : IViewSink
    {
        private readonly ViewMessageWriter _writer = new();
        public readonly List<ServerMessage> Messages = new();
        public readonly List<string> Texts = new();
        public long Bytes;
        public long ZoneBytes;
        private long _appearances;
        private long _appearanceBytes;
        private long _gone;
        private long _goneBytes;

        public double BytesPerAppearance => _appearances == 0 ? 0 : _appearanceBytes / (double)_appearances;

        public double BytesPerGone => _gone == 0 ? 0 : _goneBytes / (double)_gone;

        public void Clear()
        {
            Messages.Clear();
            Texts.Clear();
            Bytes = ZoneBytes = _appearances = _appearanceBytes = _gone = _goneBytes = 0;
        }

        public void OnSnapshot(ViewSnapshot snapshot) => Keep(_writer.Write(snapshot));

        public void OnDelta(ViewDelta delta)
        {
            var bytes = _writer.Write(delta);
            Keep(bytes);
            var message = (DeltaMessage)Messages[^1];
            if (message.Zones is not { Count: > 0 } && message.ZonesGone is not { Count: > 0 }) return;
            var without = ProtocolJson.ToBytes(message with { Zones = null, ZonesGone = null }).Length;
            var zonePart = bytes.Length - without;
            ZoneBytes += zonePart;
            var appeared = message.Zones?.Count ?? 0;
            var gone = message.ZonesGone?.Count ?? 0;
            var goneOnly = gone == 0 ? 0 : ProtocolJson.ToBytes(message with { Zones = null }).Length - without;
            _appearances += appeared;
            _appearanceBytes += zonePart - goneOnly;
            _gone += gone;
            _goneBytes += goneOnly;
        }

        private void Keep(byte[] bytes)
        {
            Bytes += bytes.Length;
            Texts.Add(Encoding.UTF8.GetString(bytes));
            var read = ProtocolJson.ReadServer(bytes);
            read.Error.ShouldBeNull();
            Messages.Add(read.Message!);
        }
    }
}
