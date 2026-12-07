using Game.Content.Registry;
using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Server.World.Monsters;
using Game.Server.World.Party;
using Game.Server.World.Triggers;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Progression;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.World;

namespace Game.Tests.Server;

/// <summary>
/// T-1018: a monster's <c>phases</c> on the real server pipeline (movement, spawner, monster AI, combat, triggers, auras, ground zones). The monsters here
/// are fixtures; what their phases use is the real content's skills (Final Final adds one stack of a status per use, so the stacks count the phases that
/// ran). The ten bosses themselves are in <c>BossRosterTests</c>.
/// </summary>
public class BossPhaseTests
{
    private const string Id = "monster.t_phased";
    private const string Stack = "skill.final_final", Stacks = "status.final_final", Slam = "skill.need_by_eod";
    private const int MaxHp = 1000;

    private static ContentDatabase Db => TestGrids.SampleContent;

    private static readonly Lazy<EffectLibrary> Library = new(() => new EffectLibrary(Db.Skills.All, Db.Items.All, Db.Statuses.All, Db.Dialogue.All, Db.Quests.All));

    /// <summary>A monster of 1000 HP that hardly scratches, with one phase per threshold (each uses Final Final) and, when asked, a slam it may only cast from a phase on.</summary>
    private static MonsterDef Phased(int[] thresholds, int? slamFromPhase = null, int chaseRange = 30, string id = Id) =>
        TestCombat.Monster(id, maxHp: MaxHp, atk: 1, chaseRange: chaseRange) with
        {
            Phases = thresholds.Select(t => new MonsterPhaseDef { AtHpPercent = t, Skills = [new MonsterPhaseSkillDef { SkillId = Stack, Level = 1 }] }).ToArray(),
            Ai = new MonsterAiDef
            {
                ChaseRange = chaseRange,
                Skills = slamFromPhase is { } from ? [new MonsterSkillDef { SkillId = Slam, Level = 1, Chance = 1, FromPhase = from }] : [],
            },
        };

    private static CombatRig Rig(MonsterDef monster, ulong seed = 1, PartyRoster? parties = null, bool healOnReturn = true, GridSpawn[]? spawns = null) =>
        new(TestCombat.Open(40, 12, spawns), [monster], TestCombat.Balance(healOnReturn: healOnReturn), ai: true, seed: seed,
            aiBalance: TestMonsters.Ai with { HealOnReturn = healOnReturn }, effects: Library.Value, parties: parties, triggers: true, content: Db, auras: true, zones: true);

    private static MonsterAiSystem Ai(CombatRig rig) => rig.Instance.Systems.OfType<MonsterAiSystem>().Single();

    /// <summary>A monster the AI knows of: <c>AddMonster</c> has no spawner to announce it.</summary>
    private static EntityId Brained(CombatRig rig, MonsterDef monster, GridCell cell)
    {
        var id = rig.AddMonster(monster, cell);
        rig.Ticks();
        rig.Instance.Events.Publish(new EntitySpawned(id, EntityKind.Monster, monster.Id, cell, -1));
        rig.Ticks();
        return id;
    }

    private static EntityId Player(CombatRig rig, int x, int y, string job = "job.wanderer", params (string Skill, int Level)[] skills)
    {
        var id = rig.AddPlayer(new GridCell(x, y), TestCombat.PlayerSheet(aspd: null, speed: null, maxHp: 1000, hpRegen: 0, spRegen: 0, maxSp: 200));
        var state = rig.Progressions.GetOrCreate(id, () => new ProgressionRules(rig.Content.Balance, rig.Content.Progression).NewCharacter(rig.Content.Balance.NewCharacter.StartJobId));
        state.JobId = job;
        foreach (var (skill, level) in skills) state.Skills[skill] = level;
        return id;
    }

    /// <summary>The monster's HP as a hit would leave it, then the ticks a phase takes: the AI sees it, combat runs the phase's skills.</summary>
    private static void Hp(CombatRig rig, EntityId monster, int hp, int ticks = 3)
    {
        rig.Get(monster).Vitals!.Hp = hp;
        rig.Ticks(ticks);
    }

    private static int StacksOf(CombatRig rig, EntityId monster) => rig.Get(monster).Statuses?.Find(Stacks)?.Stacks ?? 0;

    private static List<(int Phase, int At)> Fired(CombatRig rig, EntityId monster) =>
        rig.Of<BossPhaseChanged>().Where(e => e.Boss == monster).Select(e => (e.Phase, e.AtHpPercent)).ToList();

    // ---- firing ----

    [Fact]
    public void Each_phase_fires_once_in_list_order_when_the_hp_first_falls_to_its_threshold()
    {
        var rig = Rig(Phased([75, 50, 25]));
        var boss = Brained(rig, Phased([75, 50, 25]), new GridCell(10, 4));
        rig.Ticks(5);
        Fired(rig, boss).ShouldBeEmpty("at full HP nothing fires");
        Ai(rig).PhaseOf(boss).ShouldBe(0);

        Hp(rig, boss, 751);
        Fired(rig, boss).ShouldBeEmpty("one HP above the threshold is above it");
        Hp(rig, boss, 750);
        Fired(rig, boss).ShouldBe([(1, 75)], "at the threshold counts as at or below");
        StacksOf(rig, boss).ShouldBe(1, "the phase's skill ran on the monster");
        rig.Of<BossPhaseChanged>().Single().ShouldBe(new BossPhaseChanged(boss, Id, 1, 75));

        Hp(rig, boss, 900);
        Hp(rig, boss, 700);
        Fired(rig, boss).ShouldBe([(1, 75)], "healed above the threshold and brought down again: a phase fires once");

        Hp(rig, boss, 500);
        Hp(rig, boss, 250);
        Fired(rig, boss).ShouldBe([(1, 75), (2, 50), (3, 25)]);
        StacksOf(rig, boss).ShouldBe(3);
        Ai(rig).PhaseOf(boss).ShouldBe(3);
        Hp(rig, boss, 1, 20);
        Fired(rig, boss).Count.ShouldBe(3, "nothing is left to fire");
        rig.Of<SkillRefused>().ShouldBeEmpty();
    }

    [Fact]
    public void One_hit_that_crosses_several_thresholds_fires_them_all_in_order_in_the_same_tick()
    {
        var rig = Rig(Phased([80, 60, 40, 20]));
        var boss = Brained(rig, Phased([80, 60, 40, 20]), new GridCell(10, 4));

        Hp(rig, boss, 300);   // past 80, 60 and 40 at once; 20 is still ahead

        var fired = rig.TimedOf<BossPhaseChanged>();
        fired.Select(f => (f.Event.Phase, f.Event.AtHpPercent)).ShouldBe([(1, 80), (2, 60), (3, 40)]);
        fired.Select(f => f.Tick).Distinct().Count().ShouldBe(1, "all in the tick the AI saw the HP");
        var requests = rig.TimedOf<SkillRequested>().Where(r => r.Event.Caster == boss).ToList();
        requests.Count.ShouldBe(3);
        requests.ShouldAllBe(r => r.Event.Phase && r.Event.SkillId == Stack && r.Tick == fired[0].Tick);
        StacksOf(rig, boss).ShouldBe(3);

        // On the bus each phase's event comes before its own skill, and the phases one after the other.
        var order = rig.Events.Select(e => e.Event).Where(e => e is BossPhaseChanged || e is SkillRequested { Phase: true }).Select(e => e is BossPhaseChanged p ? "phase " + p.Phase : "skill").ToList();
        order.ShouldBe(["phase 1", "skill", "phase 2", "skill", "phase 3", "skill"]);
    }

    [Fact]
    public void A_monster_killed_outright_fires_no_phase_and_one_without_phases_never_does()
    {
        var frail = TestCombat.Monster("monster.t_frail", maxHp: 1) with { Phases = [new MonsterPhaseDef { AtHpPercent = 50, Skills = [new MonsterPhaseSkillDef { SkillId = Stack }] }] };
        var plain = TestCombat.Monster("monster.t_plain", maxHp: MaxHp);
        var rig = new CombatRig(TestCombat.Open(40, 12), [frail, plain], TestCombat.Balance(), ai: true, effects: Library.Value, triggers: true, content: Db, auras: true, zones: true);
        var player = Player(rig, 5, 4);
        var victim = Brained(rig, frail, new GridCell(6, 4));
        var other = Brained(rig, plain, new GridCell(20, 4));

        rig.Send(new AttackTarget(player, victim));
        rig.TickUntil(() => rig.Of<EntityDied>().Any(d => d.Entity == victim), 100, "the kill");
        Hp(rig, other, 10, 10);

        rig.Of<BossPhaseChanged>().ShouldBeEmpty("from full HP to dead: the dead do nothing; and no phases, no event");
        rig.Of<SkillRequested>().ShouldNotContain(r => r.Phase);
        Ai(rig).PhaseOf(other).ShouldBe(0);
    }

    [Fact]
    public void A_phase_is_not_a_cast_a_stun_or_a_silence_does_not_hold_it_back()
    {
        var rig = Rig(Phased([50]));
        var hr = Player(rig, 5, 4);
        var boss = Brained(rig, Phased([50]), new GridCell(8, 4));
        rig.Instance.Events.Publish(new SkillRequested(hr, "skill.notice_to_explain", 1, boss, null, rig.Now));   // HR's NTE: no skills for 5 s
        rig.Instance.Events.Publish(new SkillRequested(hr, "skill.hold_please", 1, boss, null, rig.Now));         // Customer Service's stun
        rig.TickUntil(() => rig.Get(boss).CannotUseSkills, 20, "the silence");

        Hp(rig, boss, 400);

        rig.Get(boss).CannotUseSkills.ShouldBeTrue("still silenced when the phase ran");
        StacksOf(rig, boss).ShouldBe(1);
        rig.Of<SkillRefused>().ShouldBeEmpty();
        rig.Of<SkillUsed>().ShouldContain(u => u.Caster == boss && u.SkillId == Stack);
    }

    [Fact]
    public void A_skill_with_from_phase_is_cast_only_once_that_many_phases_have_fired()
    {
        var def = Phased([75, 50], slamFromPhase: 2);
        var rig = Rig(def);
        var player = Player(rig, 5, 4);
        var boss = Brained(rig, def, new GridCell(6, 4));
        rig.Send(new AttackTarget(player, boss));
        rig.TickUntil(() => rig.Of<AttackRequested>().Count(a => a.Attacker == boss) >= 5, 300, "five of its attacks");
        rig.Of<SkillCastStarted>().ShouldNotContain(c => c.Caster == boss, "the slam's chance is 1, but no phase has fired");

        Hp(rig, boss, 700, 40);
        rig.Of<SkillCastStarted>().ShouldNotContain(c => c.Caster == boss, "one phase is not two");

        Hp(rig, boss, 400, 3);
        rig.TickUntil(() => rig.Of<SkillCastStarted>().Any(c => c.Caster == boss && c.SkillId == Slam), 60, "the slam, unlocked by the second phase");
    }

    // ---- starting over ----

    [Fact]
    public void A_boss_that_leashes_home_and_is_healed_starts_over_its_phases_fire_again_and_its_statuses_are_gone()
    {
        var def = Phased([75, 50], chaseRange: 3);
        var rig = Rig(def);
        var player = Player(rig, 9, 4);
        var boss = Brained(rig, def, new GridCell(10, 4));
        rig.Send(new AttackTarget(player, boss));
        rig.TickUntil(() => rig.Of<AggroGained>().Any(a => a.Monster == boss), 100, "the fight");
        Hp(rig, boss, 400);
        Fired(rig, boss).ShouldBe([(1, 75), (2, 50)]);
        StacksOf(rig, boss).ShouldBe(2);
        rig.Instance.Events.Publish(new SkillRequested(player, "skill.audit_trail", 1, null, new GridCell(10, 4), rig.Now));   // a player's debuff on it
        rig.TickUntil(() => rig.Get(boss).Statuses?.Find("status.audited") is not null, 20, "the shred");

        // The player runs: three cells from home the boss gives up, walks back and is healed.
        rig.Send(new MoveTo(player, new GridCell(30, 4)));
        rig.TickUntil(() => rig.Of<MonsterReturned>().Any(r => r.Monster == boss), 600, "back home");
        rig.Ticks(2);

        rig.Of<AggroLost>().Last(l => l.Monster == boss).Reason.ShouldBe(AggroReasons.Leash);
        rig.Hp(boss).ShouldBe(MaxHp, "ai.heal_on_return");
        Ai(rig).PhaseOf(boss).ShouldBe(0);
        (rig.Get(boss).Statuses?.IsEmpty ?? true).ShouldBeTrue("what its phases gave it and what players put on it");
        rig.Of<StatusRemoved>().ShouldContain(r => r.Target == boss && r.StatusId == Stacks && r.Reason == StatusEndReasons.Removed);
        rig.Of<StatusRemoved>().ShouldContain(r => r.Target == boss && r.StatusId == "status.audited" && r.Reason == StatusEndReasons.Removed);

        // The next party meets the same fight.
        Hp(rig, boss, 700);
        Fired(rig, boss).ShouldBe([(1, 75), (2, 50), (1, 75)]);
        StacksOf(rig, boss).ShouldBe(1);
    }

    [Fact]
    public void Without_heal_on_return_a_leashed_boss_keeps_its_hp_its_phases_and_its_statuses()
    {
        var def = Phased([75, 50], chaseRange: 3);
        var rig = Rig(def, healOnReturn: false);
        var player = Player(rig, 9, 4);
        var boss = Brained(rig, def, new GridCell(10, 4));
        rig.Send(new AttackTarget(player, boss));
        rig.TickUntil(() => rig.Of<AggroGained>().Any(a => a.Monster == boss), 100, "the fight");
        Hp(rig, boss, 700);
        rig.Send(new MoveTo(player, new GridCell(30, 4)));
        rig.TickUntil(() => rig.Of<MonsterReturned>().Any(r => r.Monster == boss), 600, "back home");
        rig.Ticks(2);

        rig.Hp(boss).ShouldBeLessThanOrEqualTo(700, "not healed: the same wounded monster");
        Ai(rig).PhaseOf(boss).ShouldBe(1);
        StacksOf(rig, boss).ShouldBe(1);
        Hp(rig, boss, 400);
        Fired(rig, boss).ShouldBe([(1, 75), (2, 50)], "the first phase does not fire a second time");
    }

    [Fact]
    public void A_respawned_boss_is_a_new_monster_with_every_phase_ahead_of_it()
    {
        var def = Phased([50]);
        var rig = Rig(def, spawns: [new GridSpawn { MonsterId = Id, Area = new GridRect(10, 4, 1, 1), Count = 1, RespawnSeconds = 1 }]);
        var player = Player(rig, 9, 4);
        rig.Ticks(3);
        var first = rig.Instance.Entities.Single(e => e.Kind == EntityKind.Monster).Id;

        Hp(rig, first, 400);
        Fired(rig, first).ShouldBe([(1, 50)]);
        rig.Get(first).Vitals!.Hp = 1;
        rig.Send(new AttackTarget(player, first));
        rig.TickUntil(() => rig.Of<EntityDied>().Any(d => d.Entity == first), 100, "the kill");
        rig.TickUntil(() => rig.Instance.Entities.Any(e => e.Kind == EntityKind.Monster && !e.Dead && e.Id != first), 100, "the respawn");
        var second = rig.Instance.Entities.Single(e => e.Kind == EntityKind.Monster && !e.Dead).Id;

        rig.Ticks(3);
        Ai(rig).PhaseOf(second).ShouldBe(0);
        StacksOf(rig, second).ShouldBe(0);
        rig.Hp(second).ShouldBe(MaxHp);
        Hp(rig, second, 400);
        Fired(rig, second).ShouldBe([(1, 50)]);
        StacksOf(rig, second).ShouldBe(1);
    }

    // ---- the boss_phase trigger ----

    [Fact]
    public void A_phase_raises_the_boss_phase_trigger_Milestone_Pay_restores_eight_percent_to_the_party()
    {
        var roster = new PartyRoster();
        var rig = Rig(Phased([75, 50]), parties: roster);
        var manager = Player(rig, 4, 4, "job.project_manager", ("skill.milestone_bonus", 1));
        var member = Player(rig, 5, 5);
        var stranger = Player(rig, 6, 6);
        var boss = Brained(rig, Phased([75, 50]), new GridCell(10, 4));
        roster.Set(new PartyView(1, manager, [manager, member]));
        foreach (var id in new[] { manager, member, stranger })
        {
            rig.Get(id).Vitals!.Hp = 500;
            rig.Get(id).Vitals!.Sp = 50;
        }

        Hp(rig, boss, 700, 5);

        var fired = rig.Of<TriggerFired>().ShouldHaveSingleItem();
        (fired.Owner, fired.SourceId, fired.Other).ShouldBe((manager, "skill.milestone_bonus", (EntityId?)boss));
        foreach (var id in new[] { manager, member })
        {
            rig.Hp(id).ShouldBe(580, "8% of 1000");
            rig.Get(id).Vitals!.Sp.ShouldBe(66, "8% of 200");
        }
        rig.Hp(stranger).ShouldBe(500, "not in the party");

        Hp(rig, boss, 400, 5);
        rig.Of<TriggerFired>().Count.ShouldBe(2, "once per phase");
        rig.Hp(manager).ShouldBe(660);
    }

    // ---- determinism ----

    [Fact]
    public void The_same_seed_gives_the_same_phases_on_the_same_ticks()
    {
        static List<(long Tick, int Phase, int At)> Run()
        {
            var def = Phased([80, 60, 40, 20], slamFromPhase: 1);
            var rig = Rig(def, seed: 7);
            var player = Player(rig, 9, 4);
            var boss = Brained(rig, def, new GridCell(10, 4));
            rig.Send(new AttackTarget(player, boss));
            rig.Ticks(20);
            foreach (var hp in new[] { 790, 590, 100 }) Hp(rig, boss, Math.Min(hp, rig.Hp(boss)), 15);
            return rig.TimedOf<BossPhaseChanged>().Select(e => (e.Tick, e.Event.Phase, e.Event.AtHpPercent)).ToList();
        }

        var first = Run();
        first.Select(f => f.Phase).ShouldBe([1, 2, 3, 4]);
        Run().ShouldBe(first);
    }
}
