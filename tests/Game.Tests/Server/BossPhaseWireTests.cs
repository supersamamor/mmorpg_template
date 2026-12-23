using System.Text;
using Game.Client.Core;
using Game.Client.Core.World;
using Game.Content.Registry;
using Game.Server.Net;
using Game.Server.World;
using Game.Server.World.Aoi;
using Game.Server.World.Combat;
using Game.Server.World.Monsters;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.World;

namespace Game.Tests.Server;

/// <summary>
/// T-1046: the phase a monster is in, on the wire (ARCHITECTURE §10). The AI raises <c>BossPhaseChanged</c>; the AOI hears it and tells whoever sees the
/// monster, as the view field <c>phase</c>. Only the number goes out: no threshold and no count of the phases to come. The monster is a fixture, as in
/// <see cref="BossPhaseTests"/>; what its phases use is the real content's skill.
/// </summary>
public class BossPhaseWireTests
{
    private const string Id = "monster.t_phased";
    private const string Stack = "skill.final_final";
    private const int MaxHp = 1000;

    private static ContentDatabase Db => TestGrids.SampleContent;

    private static readonly Lazy<EffectLibrary> Library = new(() => new EffectLibrary(Db.Skills.All, Db.Items.All, Db.Statuses.All, Db.Dialogue.All, Db.Quests.All));

    private sealed class JsonSink : IViewSink
    {
        private readonly ViewMessageWriter _writer = new();
        public readonly List<string> Messages = new();

        public void OnSnapshot(ViewSnapshot snapshot) => Messages.Add(Encoding.UTF8.GetString(_writer.Write(snapshot)));

        public void OnDelta(ViewDelta delta) => Messages.Add(Encoding.UTF8.GetString(_writer.Write(delta)));
    }

    private static MonsterDef Phased(int[] thresholds, int chaseRange = 30) =>
        TestCombat.Monster(Id, maxHp: MaxHp, atk: 1, chaseRange: chaseRange) with
        {
            Phases = thresholds.Select(t => new MonsterPhaseDef { AtHpPercent = t, Skills = [new MonsterPhaseSkillDef { SkillId = Stack, Level = 1 }] }).ToArray(),
            Ai = new MonsterAiDef { ChaseRange = chaseRange },
        };

    /// <summary>The whole pipeline with the AOI: buckets of 4 cells, a view of one bucket around the observer's, on a map 60 cells wide.</summary>
    private static CombatRig Rig(MonsterDef monster, bool healOnReturn = true) =>
        new(TestCombat.Open(60, 12), [monster], TestCombat.Balance(healOnReturn: healOnReturn), ai: true,
            aiBalance: TestMonsters.Ai with { HealOnReturn = healOnReturn }, aoi: true, effects: Library.Value, triggers: true, content: Db, auras: true, zones: true);

    private static EntityId Brained(CombatRig rig, MonsterDef monster, GridCell cell)
    {
        var id = rig.AddMonster(monster, cell);
        rig.Ticks();
        rig.Instance.Events.Publish(new EntitySpawned(id, EntityKind.Monster, monster.Id, cell, -1));
        rig.Ticks();
        return id;
    }

    private static (EntityId Player, JsonSink Sink) Watcher(CombatRig rig, int x, int y)
    {
        var player = rig.AddPlayer(new GridCell(x, y), TestCombat.PlayerSheet(aspd: null, speed: null, maxHp: 1000, hpRegen: 0, spRegen: 0, maxSp: 200));
        var sink = new JsonSink();
        rig.Ticks();
        rig.Send(new AttachView(player, sink));
        rig.Ticks();
        return (player, sink);
    }

    private static void Hp(CombatRig rig, EntityId monster, int hp, int ticks = 3)
    {
        rig.Get(monster).Vitals!.Hp = hp;
        rig.Ticks(ticks);
    }

    private static List<ChangeRecord> PhaseChanges(JsonSink sink, EntityId boss) =>
        sink.Messages.Where(m => m.Contains("\"delta\"")).Select(m => (DeltaMessage)ProtocolJson.ReadServer(Encoding.UTF8.GetBytes(m)).Message!)
            .SelectMany(d => d.Changed).Where(c => c.Id == boss.Value && (c.Fields & ChangedFields.Phase) != 0).ToList();

    [Fact]
    public void A_phase_that_begins_reaches_those_who_see_the_boss_and_nobody_else()
    {
        var def = Phased([75, 50]);
        var rig = Rig(def);
        var boss = Brained(rig, def, new GridCell(10, 4));
        var near = Watcher(rig, 9, 6);
        var far = Watcher(rig, 50, 6);
        near.Sink.Messages.Single(m => m.Contains("\"snapshot\"")).ShouldNotContain("\"phase\"", Case.Sensitive, "nothing has begun: the field is left out");
        near.Sink.Messages.Clear();
        far.Sink.Messages.Clear();

        Hp(rig, boss, 750);
        rig.Of<BossPhaseChanged>().Single().Phase.ShouldBe(1);
        PhaseChanges(near.Sink, boss).Select(c => c.Phase).ShouldBe([1], "one change, in the tick the event was raised");
        near.Sink.Messages.Count(m => m.Contains("\"phase\":1")).ShouldBe(1);
        far.Sink.Messages.ShouldAllBe(m => !m.Contains("\"phase\""), "out of view: it is told nothing of the boss");
        far.Sink.Messages.ShouldAllBe(m => !m.Contains("\"id\":" + boss.Value + ","));

        Hp(rig, boss, 400);
        PhaseChanges(near.Sink, boss).Select(c => c.Phase).ShouldBe([1, 2]);
        rig.Ticks(20);
        PhaseChanges(near.Sink, boss).Count.ShouldBe(2, "sent when it changes, never per tick");

        // Only the number: no threshold, nothing of the phases to come, nothing of the event's other fields.
        foreach (var message in near.Sink.Messages)
        {
            message.ShouldNotContain("at_hp");
            message.ShouldNotContain("percent");
            message.ShouldNotContain("phases");
            message.ShouldNotContain("threshold");
        }
    }

    [Fact]
    public void One_hit_across_two_thresholds_is_one_change_with_the_last_phase()
    {
        var def = Phased([75, 50, 25]);
        var rig = Rig(def);
        var boss = Brained(rig, def, new GridCell(10, 4));
        var near = Watcher(rig, 9, 6);
        near.Sink.Messages.Clear();

        Hp(rig, boss, 300);

        rig.Of<BossPhaseChanged>().Select(e => e.Phase).ShouldBe([1, 2]);
        PhaseChanges(near.Sink, boss).Select(c => c.Phase).ShouldBe([2], "the view is state: one change a tick");
    }

    [Fact]
    public void A_late_viewer_gets_the_current_phase_with_the_record_in_a_snapshot_and_when_the_boss_appears()
    {
        var def = Phased([75, 50]);
        var rig = Rig(def);
        var boss = Brained(rig, def, new GridCell(10, 4));
        Hp(rig, boss, 400);
        rig.Of<BossPhaseChanged>().Count().ShouldBe(2);

        // A view attached mid-fight: the snapshot's record carries the number.
        var late = Watcher(rig, 9, 6);
        var snapshot = (SnapshotMessage)ProtocolJson.ReadServer(Encoding.UTF8.GetBytes(late.Sink.Messages.Single(m => m.Contains("\"snapshot\"")))).Message!;
        snapshot.Entities.Single(e => e.Id == boss.Value).Phase.ShouldBe(2);
        snapshot.Entities.Single(e => e.Id == late.Player.Value).Phase.ShouldBe(0);

        // A player who walks into view: the appeared record carries it too.
        var walker = Watcher(rig, 50, 6);
        walker.Sink.Messages.ShouldAllBe(m => !m.Contains("\"phase\""));
        rig.Send(new MoveTo(walker.Player, new GridCell(14, 6)));
        rig.TickUntil(() => walker.Sink.Messages.Any(m => m.Contains("\"appeared\"") && m.Contains("\"id\":" + boss.Value + ",")), 600, "the boss comes into view");
        var appeared = walker.Sink.Messages.Where(m => m.Contains("\"delta\"")).Select(m => (DeltaMessage)ProtocolJson.ReadServer(Encoding.UTF8.GetBytes(m)).Message!)
            .SelectMany(d => d.Appeared).Single(e => e.Id == boss.Value);
        appeared.Phase.ShouldBe(2);
    }

    [Fact]
    public void A_boss_healed_at_home_is_shown_without_a_phase_again_and_one_that_is_not_healed_keeps_it()
    {
        foreach (var heal in new[] { true, false })
        {
            var def = Phased([75, 50], chaseRange: 3);
            var rig = Rig(def, healOnReturn: heal);
            var boss = Brained(rig, def, new GridCell(10, 4));
            var watcher = Watcher(rig, 9, 4);
            // A second observer that stays beside the boss's home while the first one runs.
            var stays = Watcher(rig, 10, 7);
            rig.Send(new AttackTarget(watcher.Player, boss));
            rig.TickUntil(() => rig.Of<AggroGained>().Any(a => a.Monster == boss), 100, "the fight");
            Hp(rig, boss, 700);
            PhaseChanges(stays.Sink, boss).Select(c => c.Phase).ShouldBe([1]);

            rig.Send(new MoveTo(watcher.Player, new GridCell(40, 4)));
            rig.TickUntil(() => rig.Of<MonsterReturned>().Any(r => r.Monster == boss), 600, "back home");
            rig.Ticks(2);

            rig.Instance.Systems.OfType<MonsterAiSystem>().Single().PhaseOf(boss).ShouldBe(heal ? 0 : 1);
            PhaseChanges(stays.Sink, boss).Select(c => c.Phase).ShouldBe(heal ? [1, 0] : [1], $"heal_on_return {heal}: what is shown follows the AI");
        }
    }

    [Fact]
    public void The_phase_field_has_golden_json_round_trips_and_costs_a_few_bytes()
    {
        var record = new EntityRecord(7, EntityKinds.Monster, "monster.x", new GridCell(1, 2), Directions.E, null, 0, 0.5, Phase: 2);
        var plain = record with { Phase = 0 };
        var snapshot = Encoding.UTF8.GetString(ProtocolJson.ToBytes(new SnapshotMessage(3, "map.x", 7, [record], null)));
        snapshot.ShouldBe("""{"type":"snapshot","tick":3,"map":"map.x","id":7,"entities":[{"id":7,"kind":"monster","display_key":"monster.x","cell":[1,2],"facing":"e","hp":0.5,"phase":2}]}""");
        ((SnapshotMessage)ProtocolJson.ReadServer(Encoding.UTF8.GetBytes(snapshot)).Message!).Entities.Single().Phase.ShouldBe(2);
        ProtocolJson.ToBytes(new SnapshotMessage(3, "map.x", 7, [plain], null)).Length.ShouldBe(Encoding.UTF8.GetByteCount(snapshot) - 10, "left out when 0: a monster without a phase costs nothing");

        var delta = new DeltaMessage(4, [], [new ChangeRecord(7, ChangedFields.Phase, default, null, null, 0, null, Phase: 2), new ChangeRecord(8, ChangedFields.Phase, default, null, null, 0, null)], []);
        var json = Encoding.UTF8.GetString(ProtocolJson.ToBytes(delta));
        json.ShouldBe("""{"type":"delta","tick":4,"changed":[{"id":7,"phase":2},{"id":8,"phase":0}]}""");
        var back = (DeltaMessage)ProtocolJson.ReadServer(Encoding.UTF8.GetBytes(json)).Message!;
        back.Changed.Select(c => (c.Id, c.Fields, c.Phase)).ShouldBe([(7L, ChangedFields.Phase, 2), (8L, ChangedFields.Phase, 0)]);
        // The network budget: a phase beginning adds {"id":7,"phase":2} (19 bytes with a one-digit id) to a delta that goes out anyway.
        Encoding.UTF8.GetByteCount("""{"id":7,"phase":2}""").ShouldBe(18);
    }

    [Fact]
    public void The_client_keeps_the_phase_on_the_entity_and_counts_the_phases_it_saw_begin()
    {
        var world = new WorldView(new ClientConfig());
        EntityRecord Monster(long id, int phase) => new(id, EntityKinds.Monster, "monster.a", new GridCell((int)id, 1), Directions.S, null, 0, 1, Phase: phase);
        world.ApplySnapshot(new SnapshotMessage(0, "map.a", 1,
            [new EntityRecord(1, EntityKinds.Player, "job.a", new GridCell(1, 1), Directions.S, null, 0, 1), Monster(2, 0), Monster(3, 2)]), 10);
        var fresh = world.Find(2)!;
        var late = world.Find(3)!;
        fresh.Phase.ShouldBe(0);
        late.Phase.ShouldBe(2, "a boss met mid-fight");
        late.PhaseBeganCount.ShouldBe(0, "a record is state, not news: no cue for a phase that began before this client looked");

        var version = fresh.PhaseVersion;
        world.ApplyDelta(new DeltaMessage(1, [], [new ChangeRecord(2, ChangedFields.Phase, default, null, null, 0, null, Phase: 1)], []), 11);
        fresh.Phase.ShouldBe(1);
        fresh.PhaseVersion.ShouldBe(version + 1);
        fresh.PhaseBeganCount.ShouldBe(1);

        // A change of something else leaves it alone.
        world.ApplyDelta(new DeltaMessage(2, [], [new ChangeRecord(2, ChangedFields.Hp, default, null, null, 0, null, Hp: 0.4)], []), 12);
        fresh.Phase.ShouldBe(1);
        fresh.PhaseVersion.ShouldBe(version + 1);

        // The fight started over: the marks go, and that is not a phase beginning.
        world.ApplyDelta(new DeltaMessage(3, [], [new ChangeRecord(2, ChangedFields.Phase, default, null, null, 0, null, Phase: 0)], []), 13);
        fresh.Phase.ShouldBe(0);
        fresh.PhaseVersion.ShouldBe(version + 2);
        fresh.PhaseBeganCount.ShouldBe(1);
    }
}
