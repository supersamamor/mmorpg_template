using System.Text;
using Game.Server.Net;
using Game.Server.World;
using Game.Server.World.Aoi;
using Game.Server.World.Effects;
using Game.Server.World.GroundZones;
using Game.Shared.Definitions;
using Game.Shared.Protocol;
using Game.Shared.World;
using Game.Tests.World;
using static Game.Tests.Server.TriggerFixture;

namespace Game.Tests.Server;

/// <summary>
/// T-1105 (hard rule 11): a skill that places a <c>hidden</c> ground zone is told to no observer, by the zones' own rule (T-1081: a hidden zone reaches no
/// client, not even its caster's side). No <c>uses</c> entry, so no cell; its hits keep their damage but name no skill. What the trap does when sprung is still
/// shown. A zone skill that is not hidden is still a use for everyone in view (T-1092). The skills are the YAML of <see cref="TriggerFixture"/>. The rig's AOI
/// has buckets of 4 cells and a window of one bucket around the observer's: everybody here, x 1 to 6, sees everybody.
/// </summary>
public class HiddenZoneUseWireTests
{
    private const string PingSpike = "skill.t_ping_spike";   // hidden, no damage
    private const string Ambush = "skill.t_ambush";          // hidden, with an area hit when cast
    private const string Restock = "skill.t_restock";        // a zone that is not hidden

    private static readonly MonsterDef Dummy = TestCombat.Monster("monster.h_dummy", maxHp: 1_000_000, aspd: 0.001);

    /// <summary>Records a view twice: as the AOI's records and as the JSON the gateway would send.</summary>
    private sealed class WireSink : IViewSink
    {
        private readonly ViewMessageWriter _writer = new();
        public readonly RecordingSink Records = new();
        public readonly List<string> Json = new();

        public void OnSnapshot(ViewSnapshot snapshot)
        {
            Records.OnSnapshot(snapshot);
            Json.Add(Encoding.UTF8.GetString(_writer.Write(snapshot)));
        }

        public void OnDelta(ViewDelta delta)
        {
            Records.OnDelta(delta);
            Json.Add(Encoding.UTF8.GetString(_writer.Write(delta)));
        }

        public List<UseView> Uses => Records.Deltas.SelectMany(d => d.Uses!).ToList();

        public List<HitView> Hits => Records.Deltas.SelectMany(d => d.Hits!).ToList();

        public List<UseRecord> WireUses =>
            Json.Where(m => m.Contains("\"delta\"")).SelectMany(m => ((DeltaMessage)ProtocolJson.ReadServer(Encoding.UTF8.GetBytes(m)).Message!).Uses ?? []).ToList();

        public void Clear()
        {
            Records.Deltas.Clear();
            Records.Snapshots.Clear();
            Json.Clear();
        }
    }

    private static CombatRig Rig() =>
        new(TestCombat.Open(40, 12), [Dummy], TestCombat.Balance() with { Zones = new ZoneBalanceDef() }, effects: Effects, content: Db, zones: true, aoi: true);

    private static (EntityId Id, WireSink Sink) Watcher(CombatRig rig, int x, int y, int team = 0)
    {
        var id = rig.AddPlayer(new GridCell(x, y), TestCombat.PlayerSheet(maxHp: 1000, hpRegen: 0, spRegen: 0, maxSp: 200));
        rig.Ticks();
        rig.Get(id).Team = team;
        var sink = new WireSink();
        rig.Get(id).View = sink;
        rig.Ticks();
        return (id, sink);
    }

    private static void CastAt(CombatRig rig, EntityId caster, string skill, int x, int y) =>
        rig.Instance.Events.Publish(new SkillRequested(caster, skill, 1, null, new GridCell(x, y), rig.Now));

    private static void ShouldTellNothingOf(WireSink sink, string skill)
    {
        sink.Uses.ShouldBeEmpty();
        sink.WireUses.ShouldBeEmpty();
        sink.Hits.ShouldAllBe(h => h.Skill == null);
        sink.Json.ShouldAllBe(m => !m.Contains("\"uses\"") && !m.Contains(skill));
        sink.Records.Deltas.SelectMany(d => d.Zones!).ShouldBeEmpty();
    }

    [Fact]
    public void A_monsters_hidden_trap_gives_the_players_who_see_it_no_use_and_no_cell()
    {
        var rig = Rig();
        var (_, sink) = Watcher(rig, 2, 5);
        var monster = rig.AddMonster(Dummy, new GridCell(5, 5));
        rig.Ticks(2);
        sink.Clear();

        CastAt(rig, monster, PingSpike, 3, 5);   // the trap lies a cell from the watcher, who sees the monster
        rig.TickUntil(() => rig.Of<ZonePlaced>().Count > 0, 10, "the trap is placed");
        rig.Ticks(3);

        var used = rig.Of<SkillUsed>().Single();
        (used.SkillId, used.PlacedHiddenZone).ShouldBe((PingSpike, true));
        ShouldTellNothingOf(sink, PingSpike);
    }

    [Fact]
    public void A_players_hidden_trap_is_told_to_no_observer_its_caster_an_ally_or_an_enemy_by_the_zones_rule()
    {
        var rig = Rig();
        var (caster, own) = Watcher(rig, 2, 5);
        var (_, ally) = Watcher(rig, 3, 5);
        var (foe, enemy) = Watcher(rig, 4, 6, team: 1);   // another side, as in a war match
        rig.Get(foe).Side.ShouldNotBe(rig.Get(caster).Side);
        foreach (var sink in new[] { own, ally, enemy }) sink.Clear();

        CastAt(rig, caster, PingSpike, 5, 5);
        rig.TickUntil(() => rig.Of<ZonePlaced>().Count > 0, 10, "the trap is placed");
        rig.Ticks(3);

        rig.Of<ZonePlaced>().Single().Hidden.ShouldBeTrue();
        // T-1081 shows a hidden zone to no client, not even its caster's side; the use follows that rule, so the caster's own client is not told either.
        foreach (var sink in new[] { own, ally, enemy }) ShouldTellNothingOf(sink, PingSpike);
    }

    [Fact]
    public void A_sprung_hidden_trap_still_shows_the_status_it_applies()
    {
        var rig = Rig();
        var (victim, own) = Watcher(rig, 2, 5);
        var (_, ally) = Watcher(rig, 1, 5);
        var monster = rig.AddMonster(Dummy, new GridCell(5, 5));
        rig.Ticks(2);
        own.Clear();
        ally.Clear();

        CastAt(rig, monster, PingSpike, 2, 5);   // under the victim: it goes off once armed
        rig.TickUntil(() => rig.Get(victim).Statuses?.Find(Rooted) is not null, 20, "the trap goes off");
        rig.Ticks(2);

        foreach (var sink in new[] { own, ally })
        {
            ShouldTellNothingOf(sink, PingSpike);
            sink.Records.Deltas.SelectMany(d => d.Changed).Where(c => c.View.Id == victim)
                .ShouldContain(c => c.View.Statuses != null && c.View.Statuses.Icons.Any(i => i.Id == Rooted));
            sink.Json.ShouldContain(m => m.Contains(Rooted));
        }
    }

    [Fact]
    public void A_hidden_trap_skill_that_also_hits_keeps_its_damage_on_the_wire_but_names_no_skill()
    {
        var rig = Rig();
        var (caster, sink) = Watcher(rig, 2, 5);
        var monster = rig.AddMonster(Dummy, new GridCell(5, 5));
        rig.Ticks(2);
        sink.Clear();

        CastAt(rig, caster, Ambush, 5, 5);
        rig.TickUntil(() => rig.Of<ZonePlaced>().Count > 0, 10, "the trap is placed");
        rig.Ticks(2);

        var dealt = rig.Of<DamageDealt>().Where(d => d.Source == caster && d.Target == monster).ShouldHaveSingleItem();
        dealt.Skill.ShouldBe(Ambush);   // the server still knows which skill dealt it
        var hit = sink.Hits.ShouldHaveSingleItem();
        (hit.Attacker, hit.Target, hit.Amount, hit.Skill).ShouldBe((caster, monster, dealt.Amount, (string?)null));
        ShouldTellNothingOf(sink, Ambush);
        sink.Json.ShouldContain(m => m.Contains($"[{caster.Value},{monster.Value},{dealt.Amount},\"hit\"]"));
    }

    [Fact]
    public void A_duo_skill_that_places_a_hidden_zone_is_told_to_no_observer_either()
    {
        var rig = Rig();
        var (caster, own) = Watcher(rig, 2, 5);
        var (partner, ally) = Watcher(rig, 4, 5);
        own.Clear();
        ally.Clear();

        rig.Instance.Events.Publish(new Game.Server.World.Duo.DuoSkillRequested(caster, partner, Ambush));   // run on the partner, as a duo's bond skill is
        rig.TickUntil(() => rig.Of<ZonePlaced>().Count > 0, 10, "the trap is placed");
        rig.Ticks(2);

        rig.Of<ZonePlaced>().Single().Hidden.ShouldBeTrue();
        rig.Of<SkillUsed>().Single().PlacedHiddenZone.ShouldBeTrue();
        foreach (var sink in new[] { own, ally }) ShouldTellNothingOf(sink, Ambush);
    }

    [Fact]
    public void A_zone_skill_that_is_not_hidden_is_still_a_use_with_its_cell_for_everyone_in_view()
    {
        var rig = Rig();
        var (caster, own) = Watcher(rig, 2, 5);
        var (_, ally) = Watcher(rig, 3, 5);
        var (_, enemy) = Watcher(rig, 4, 6, team: 1);
        foreach (var sink in new[] { own, ally, enemy }) sink.Clear();

        CastAt(rig, caster, Restock, 6, 6);
        rig.TickUntil(() => rig.Of<ZonePlaced>().Count > 0, 10, "the zone is placed");
        rig.Ticks(2);

        rig.Of<SkillUsed>().Single().PlacedHiddenZone.ShouldBeFalse();
        foreach (var sink in new[] { own, ally, enemy })
        {
            sink.WireUses.ShouldHaveSingleItem().ShouldBe(new UseRecord(caster.Value, Restock, null, new GridCell(6, 6)));
            sink.Records.Deltas.SelectMany(d => d.Zones!).ShouldHaveSingleItem();
        }
    }
}
