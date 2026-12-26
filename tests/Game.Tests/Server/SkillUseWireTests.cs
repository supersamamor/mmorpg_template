using System.Text;
using Game.Server.Net;
using Game.Server.World;
using Game.Server.World.Aoi;
using Game.Server.World.Effects;
using Game.Shared.Protocol;
using Game.Shared.World;
using Game.Tests.World;

namespace Game.Tests.Server;

/// <summary>
/// T-1092 (D-1091 choice 1 A, ARCHITECTURE §10): a skill's hits name the skill, and a skill used in view that hit nothing comes as a <c>uses</c> entry, so the
/// client can show its effect. An auto-attack and a status tick name none; nothing but the skill id, who and where reaches the client.
/// </summary>
public class SkillUseWireTests
{
    private sealed class JsonSink : IViewSink
    {
        private readonly ViewMessageWriter _writer = new();
        public readonly List<string> Messages = new();

        public void OnSnapshot(ViewSnapshot snapshot) => Messages.Add(Encoding.UTF8.GetString(_writer.Write(snapshot)));

        public void OnDelta(ViewDelta delta) => Messages.Add(Encoding.UTF8.GetString(_writer.Write(delta)));
    }

    private static (CombatRig Rig, JsonSink Sink, EntityId Player, EntityId Monster) Watched(int viewRadius = 4, GridCell? monsterCell = null)
    {
        var dummy = TestCombat.Monster("monster.dummy", maxHp: 1000, aspd: 0.001);
        var rig = new CombatRig(TestCombat.Open(24, 8), [dummy], aoi: true, effects: TestEffects.Library.Value, viewRadius: viewRadius);
        var sink = new JsonSink();
        var player = rig.AddPlayer(new GridCell(2, 2), TestCombat.PlayerSheet(maxHp: 500, hpRegen: 0, spRegen: 0, maxSp: 100));
        var monster = rig.AddMonster(dummy, monsterCell ?? new GridCell(3, 2));
        rig.Ticks();
        rig.Send(new AttachView(player, sink));
        rig.Ticks();
        sink.Messages.Clear();
        return (rig, sink, player, monster);
    }

    private static DeltaMessage[] Deltas(JsonSink sink) =>
        sink.Messages.Where(m => m.Contains("\"delta\"")).Select(m => (DeltaMessage)ProtocolJson.ReadServer(Encoding.UTF8.GetBytes(m)).Message!).ToArray();

    [Fact]
    public void A_skill_that_hits_names_itself_on_each_hit_and_is_not_told_again_as_a_use()
    {
        var (rig, sink, player, monster) = Watched();
        rig.Instance.Events.Publish(new SkillRequested(player, "skill.t_bolt", 1, monster, null, rig.Now));
        rig.Ticks(2);

        var hit = Deltas(sink).SelectMany(d => d.Hits ?? []).Single();
        (hit.Attacker, hit.Target, hit.Skill).ShouldBe((player.Value, monster.Value, "skill.t_bolt"));
        Deltas(sink).ShouldAllBe(d => d.Uses == null || d.Uses.Count == 0);
        sink.Messages.Single(m => m.Contains("\"hits\"")).ShouldContain($"[{player.Value},{monster.Value},{hit.Amount},\"hit\",\"skill.t_bolt\"]");
    }

    [Fact]
    public void An_area_skill_names_itself_on_every_body_it_hits()
    {
        var (rig, sink, player, monster) = Watched();
        rig.Instance.Events.Publish(new SkillRequested(player, "skill.t_blast", 1, null, null, rig.Now));
        rig.Ticks(2);
        var hits = Deltas(sink).SelectMany(d => d.Hits ?? []).ToList();
        hits.ShouldNotBeEmpty();
        hits.ShouldAllBe(h => h.Skill == "skill.t_blast" && h.Attacker == player.Value);
        hits.ShouldContain(h => h.Target == monster.Value);
    }

    [Fact]
    public void A_heal_a_buff_and_a_status_only_skill_hit_nothing_and_come_as_uses_with_their_target_and_cell()
    {
        var (rig, sink, player, monster) = Watched();
        rig.Instance.Events.Publish(new SkillRequested(player, "skill.t_heal", 1, null, null, rig.Now));
        rig.Instance.Events.Publish(new SkillRequested(player, "skill.t_poison", 1, monster, null, rig.Now));
        rig.Ticks(2);

        var uses = Deltas(sink).SelectMany(d => d.Uses ?? []).ToList();
        uses.ShouldContain(new UseRecord(player.Value, "skill.t_heal", player.Value, new GridCell(2, 2)));     // a self skill: on the caster, at its cell
        uses.ShouldContain(new UseRecord(player.Value, "skill.t_poison", monster.Value, new GridCell(3, 2)));  // on the target, at the target's cell
        Deltas(sink).SelectMany(d => d.Hits ?? []).ShouldBeEmpty();
        sink.Messages.ShouldContain(m => m.Contains($"\"uses\":[[{player.Value},\"skill.t_heal\",{player.Value},2,2]"));
    }

    [Fact]
    public void A_status_tick_and_an_auto_attack_name_no_skill()
    {
        var (rig, sink, player, monster) = Watched();
        rig.Instance.Events.Publish(new SkillRequested(player, "skill.t_poison", 1, monster, null, rig.Now));
        rig.Ticks(14);   // the poison ticks once a second
        var ticks = Deltas(sink).SelectMany(d => d.Hits ?? []).Where(h => h.Result == Game.Shared.Vocabulary.HitResults.Status).ToList();
        ticks.ShouldNotBeEmpty();
        ticks.ShouldAllBe(h => h.Skill == null);

        rig.Send(new Game.Server.World.Combat.AttackTarget(player, monster));
        rig.Ticks(20);
        var swings = Deltas(sink).SelectMany(d => d.Hits ?? []).Where(h => h.Result != Game.Shared.Vocabulary.HitResults.Status).ToList();
        swings.ShouldNotBeEmpty();
        swings.ShouldAllBe(h => h.Skill == null);
        sink.Messages.Where(m => m.Contains("\"hits\"")).ShouldAllBe(m => !m.Contains("\"skill.t_poison\""));
    }

    [Fact]
    public void A_use_is_told_only_to_those_who_see_its_caster_or_its_target()
    {
        var (rig, sink, player, _) = Watched(viewRadius: 1, monsterCell: new GridCell(20, 6));
        var far = rig.AddPlayer(new GridCell(21, 6));
        rig.Ticks();
        sink.Messages.Clear();
        rig.Instance.Events.Publish(new SkillRequested(far, "skill.t_heal", 1, null, null, rig.Now));
        rig.Ticks(2);
        Deltas(sink).SelectMany(d => d.Uses ?? []).ShouldBeEmpty();

        rig.Instance.Events.Publish(new SkillRequested(player, "skill.t_heal", 1, null, null, rig.Now));
        rig.Ticks(2);
        Deltas(sink).SelectMany(d => d.Uses ?? []).Single().Caster.ShouldBe(player.Value);
    }
}
