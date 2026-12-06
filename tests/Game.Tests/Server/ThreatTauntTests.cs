using Game.Server.Events;
using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Server.World.Monsters;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Protocol;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.World;

namespace Game.Tests.Server;

/// <summary>
/// T-1004 on the server: the <c>taunt</c> effect, a monster's <c>ai.taunt_resist</c> and the <c>threat</c> stat, with the monster AI and combat on one map
/// and all of it as test content (no sample skill taunts). As in <see cref="StatusRuleTests"/> every caster has MATK 100 and every target MDEF 0, so
/// the bolt deals exactly 100 × its level.
/// </summary>
public class ThreatTauntTests
{
    private const string Stance = "status.a_stance";
    private const string OtherMap = "map.other";
    private const int Bolt = 100;
    private static readonly GridCell Home = new(10, 6);

    private static readonly MonsterDef Dummy = Caster(TestCombat.Monster("monster.a_dummy", maxHp: 1_000_000, atk: 1, aspd: 1, chaseRange: 30));
    private static readonly MonsterDef Homebody = Caster(TestCombat.Monster("monster.a_homebody", maxHp: 1_000_000, atk: 1, aspd: 1, chaseRange: 4));
    private static readonly MonsterDef Still = Caster(TestCombat.Monster("monster.a_still", maxHp: 1_000_000, atk: 1, aspd: 0, chaseRange: 30));
    private static readonly MonsterDef Boss = Dummy with { Id = "monster.a_boss", Ai = Dummy.Ai with { TauntResist = 1 } };
    private static readonly MonsterDef Stubborn = Dummy with { Id = "monster.a_stubborn", Ai = Dummy.Ai with { TauntResist = 0.5 } };
    private static readonly MonsterDef Killer = Caster(TestCombat.Monster("monster.a_killer", atk: 1_000_000));
    private static readonly MonsterDef Pet = Caster(TestCombat.Monster("monster.a_pet", maxHp: 1_000_000, atk: 1, aspd: 1));

    private static MonsterDef Caster(MonsterDef def) =>
        def with { Stats = new Dictionary<string, double>(def.Stats) { [DerivedStats.Matk] = Bolt, [DerivedStats.Mdef] = 0 } };

    private static SkillDef Skill(string id, int range, bool friendly, params EffectDef[] effects) =>
        new() { Id = id, Name = id, MaxLevel = 100, Target = new SkillTargetDef { Range = range, Friendly = friendly }, Effects = effects };

    private static readonly SkillDef[] Skills =
    [
        Skill("skill.a_bolt", 30, false, new DamageEffect { Magic = true, Multiplier = "level" }),
        Skill("skill.a_taunt", 30, false, new TauntEffect { DurationMs = "1000 * level" }),
        // An AoE taunt around the caster: every enemy within 3 cells.
        Skill("skill.a_roar", 0, false, new AreaEffect { Radius = 3, Friendly = false, Effects = [new TauntEffect { DurationMs = "3000" }] }),
        Skill("skill.a_whisper", 30, false, new TauntEffect { DurationMs = "level - 1" }),   // level 1: 0 ms, nothing
        Skill("skill.a_stance", 0, true, TestEffects.Apply(Stance, "60000")),
        Skill("skill.a_away", 0, true, new TeleportEffect { MapId = OtherMap, X = 2, Y = 2 }),
    ];

    private static readonly StatusDef[] Statuses =
    [
        // A tank stance: +50 threat for as long as it lasts.
        new()
        {
            Id = Stance, Name = "S", Tags = ["buff"],
            OnApply = [new ModifyStatEffect { Modifier = new ModifierDef { Stat = DerivedStats.Threat, Op = ModifierOp.Flat, Value = "50" } }],
        },
    ];

    private static readonly Lazy<EffectLibrary> Library = new(() =>
    {
        var sample = TestGrids.SampleContent;
        return new EffectLibrary(sample.Skills.All.Concat(Skills), sample.Items.All, sample.Statuses.All.Concat(Statuses));
    });

    private static CombatRig Rig(MapGrid[]? more = null, Func<ITickSystem, ITickSystem>? wrap = null) =>
        new(TestCombat.Open(40, 12), [Dummy, Homebody, Still, Boss, Stubborn, Killer, Pet], ai: true, effects: Library.Value, moreMaps: more, wrap: wrap);

    private static MonsterAiSystem Ai(CombatRig rig) =>
        rig.Instance.Systems.Select(s => s is IWrappedSystem w ? w.Inner : s).OfType<MonsterAiSystem>().Single();

    private static StatSheet Sheet(double threat = 0, int maxHp = 100_000)
    {
        var sheet = TestCombat.PlayerSheet(maxHp: maxHp, hpRegen: 0, spRegen: 0, maxSp: 100);
        sheet.Modifiers.Add("test", DerivedStats.Matk, ModifierOp.Override, Bolt);
        sheet.Modifiers.Add("test", DerivedStats.Mdef, ModifierOp.Override, 0);
        if (threat != 0) sheet.Modifiers.Add("gear", DerivedStats.Threat, ModifierOp.Flat, threat);
        return sheet;
    }

    /// <summary>A monster with a brain: the rig has no spawner entry for it, so the test announces it.</summary>
    private static EntityId Spawn(CombatRig rig, MonsterDef def, GridCell cell)
    {
        var id = rig.AddMonster(def, cell);
        rig.Ticks();
        rig.Instance.Events.Publish(new EntitySpawned(id, EntityKind.Monster, def.Id, cell, -1));
        rig.Ticks();
        return id;
    }

    private static EntityId Player(CombatRig rig, int x, int y, double threat = 0, int maxHp = 100_000)
    {
        var id = rig.AddPlayer(new GridCell(x, y), Sheet(threat, maxHp));
        rig.Ticks();
        return id;
    }

    /// <summary>
    /// Publishes skill requests and runs three ticks: dispatched at the end of the first, resolved by combat in the second, and what combat raised
    /// (a hit, a taunt) acted on by the monster AI in the third. Returns the events of those ticks.
    /// </summary>
    private static List<IGameEvent> Use(CombatRig rig, params (EntityId Caster, string Skill, EntityId Target, int Level)[] casts)
    {
        var before = rig.Events.Count;
        foreach (var (caster, skill, target, level) in casts)
            rig.Instance.Events.Publish(new SkillRequested(caster, skill, level, target, null, rig.Now));
        rig.Ticks(3);
        rig.Of<SkillRefused>().ShouldBeEmpty();
        return rig.Events.Skip(before).Select(e => e.Event).ToList();
    }

    private static List<IGameEvent> Use(CombatRig rig, EntityId caster, string skill, EntityId target, int level = 1) =>
        Use(rig, (caster, skill, target, level));

    /// <summary>The killer (a monster without a brain) attacks until the victim is dead: a single attack may miss.</summary>
    private static void Kill(CombatRig rig, EntityId killer, EntityId victim)
    {
        for (var i = 0; i < 40 && !rig.Get(victim).Dead; i++)
        {
            rig.Request(killer, victim, range: 30);
            rig.Ticks(2);
        }
        rig.Get(victim).Dead.ShouldBeTrue();
    }

    private static EntityId? Target(CombatRig rig, EntityId monster) => Ai(rig).TryGetView(monster, out var view) ? view.Target : null;

    private static AggroGained[] Gained(IEnumerable<IGameEvent> events) => events.OfType<AggroGained>().ToArray();

    /// <summary>A passive monster at home and two players beside it: <c>First</c> has hit it and is its target.</summary>
    private static (CombatRig Rig, EntityId Monster, EntityId First, EntityId Second) Fight(MonsterDef? def = null, double firstThreat = 0,
        double secondThreat = 0, MapGrid[]? more = null)
    {
        var rig = Rig(more);
        var monster = Spawn(rig, def ?? Dummy, Home);
        var first = Player(rig, Home.X - 1, Home.Y, firstThreat);
        var second = Player(rig, Home.X + 1, Home.Y, secondThreat);
        Gained(Use(rig, first, "skill.a_bolt", monster)).ShouldBe([new AggroGained(monster, first, AggroReasons.Attacked)]);
        return (rig, monster, first, second);
    }

    // ---- taunt ----------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_taunt_holds_the_monster_on_the_taunter_for_its_duration_and_then_gives_it_back_to_the_target_it_had()
    {
        var (rig, monster, first, taunter) = Fight();

        var events = Use(rig, taunter, "skill.a_taunt", monster, level: 2);   // 2000 ms

        events.OfType<TauntRequested>().Single().ShouldBe(new TauntRequested(taunter, monster, 2000));
        Gained(events).ShouldBe([new AggroGained(monster, taunter, AggroReasons.Taunted)]);
        Target(rig, monster).ShouldBe(taunter);
        Ai(rig).TaunterOf(monster).ShouldBe(taunter);
        var landed = rig.TimedOf<TauntRequested>().Single().Tick;

        // Whoever hits it meanwhile, it stays on the taunter.
        Use(rig, first, "skill.a_bolt", monster, level: 50).OfType<AggroGained>().ShouldBeEmpty();
        Target(rig, monster).ShouldBe(taunter);

        rig.TickUntil(() => Ai(rig).TaunterOf(monster) is null, 30, "the end of the taunt");
        rig.Ticks();

        var back = rig.TimedOf<AggroGained>().Last();
        back.Event.ShouldBe(new AggroGained(monster, first, AggroReasons.TauntEnded));
        (back.Tick - landed).ShouldBe(20);   // 2000 ms of simulated time after it landed
        Target(rig, monster).ShouldBe(first);
        rig.Of<AggroLost>().ShouldBeEmpty();   // it never went home
    }

    [Fact]
    public void A_taunt_pulls_an_idle_monster_which_keeps_the_taunter_as_an_ordinary_target_afterwards()
    {
        var rig = Rig();
        var monster = Spawn(rig, Dummy, Home);
        var taunter = Player(rig, Home.X + 5, Home.Y);

        Gained(Use(rig, taunter, "skill.a_taunt", monster)).ShouldBe([new AggroGained(monster, taunter, AggroReasons.Taunted)]);
        rig.Ticks(30);

        Ai(rig).TaunterOf(monster).ShouldBeNull();   // 1000 ms are long over
        Target(rig, monster).ShouldBe(taunter);      // nobody else to go back to
        rig.Of<AggroGained>().Count.ShouldBe(1);
        rig.Of<AggroLost>().ShouldBeEmpty();
        rig.Of<DamageDealt>().ShouldContain(d => d.Source == monster && d.Target == taunter);   // it walked over and fights
    }

    [Fact]
    public void A_taunt_on_the_monsters_own_target_holds_it_against_threat_and_raises_no_second_aggro()
    {
        var (rig, monster, first, tank) = Fight(secondThreat: 100);

        Gained(Use(rig, first, "skill.a_taunt", monster, level: 3)).ShouldBeEmpty();   // already its target
        Ai(rig).TaunterOf(monster).ShouldBe(first);

        Use(rig, tank, "skill.a_bolt", monster).OfType<AggroGained>().ShouldBeEmpty();   // 100 threat, but the taunt holds
        Target(rig, monster).ShouldBe(first);

        rig.TickUntil(() => Ai(rig).TaunterOf(monster) is null, 40, "the end of the taunt");
        rig.Ticks();

        // The taunt over, the table decides again.
        rig.Of<AggroGained>().Last().ShouldBe(new AggroGained(monster, tank, AggroReasons.Threat));
    }

    [Fact]
    public void A_duration_below_1_ms_taunts_nothing()
    {
        var (rig, monster, first, second) = Fight();

        var events = Use(rig, second, "skill.a_whisper", monster, level: 1);

        events.OfType<SkillUsed>().Single().SkillId.ShouldBe("skill.a_whisper");
        events.OfType<TauntRequested>().ShouldBeEmpty();
        Target(rig, monster).ShouldBe(first);
    }

    [Fact]
    public void A_monster_with_taunt_resist_1_is_never_taunted()
    {
        var (rig, monster, first, second) = Fight(Boss);

        for (var i = 0; i < 5; i++)
        {
            var events = Use(rig, second, "skill.a_taunt", monster, level: 5);
            events.OfType<TauntRequested>().Single().ShouldBe(new TauntRequested(second, monster, 5000));   // combat asked; the monster resisted
            events.OfType<AggroGained>().ShouldBeEmpty();
        }
        Target(rig, monster).ShouldBe(first);
        Ai(rig).TaunterOf(monster).ShouldBeNull();
    }

    [Fact]
    public void A_taunt_resist_between_0_and_1_is_rolled_for_each_monster()
    {
        var rig = Rig();
        var monsters = new List<EntityId>();
        for (var y = -3; y <= 3; y++)
        for (var x = -3; x <= 3; x++)
            if (x != 0 || y != 0) monsters.Add(Spawn(rig, Stubborn, new GridCell(Home.X + x, Home.Y + y)));
        var taunter = Player(rig, Home.X, Home.Y);

        var events = Use(rig, taunter, "skill.a_roar", taunter);

        events.OfType<TauntRequested>().Count().ShouldBe(48);
        var taunted = Gained(events).Count(g => g.Reason == AggroReasons.Taunted);
        taunted.ShouldBeInRange(12, 36);   // a chance of 0.5 over 48 monsters; the run is seeded, so this is one fixed number
        monsters.Count(m => Ai(rig).TaunterOf(m) == taunter).ShouldBe(taunted);
        monsters.Count(m => Target(rig, m) is null).ShouldBe(48 - taunted);   // the ones that resisted never noticed
    }

    [Fact]
    public void A_taunt_in_an_area_takes_every_monster_in_it_and_no_player()
    {
        var rig = Rig();
        var near = new[] { Spawn(rig, Dummy, new GridCell(Home.X + 2, Home.Y)), Spawn(rig, Dummy, new GridCell(Home.X - 3, Home.Y + 1)), Spawn(rig, Dummy, new GridCell(Home.X, Home.Y - 3)) };
        var far = Spawn(rig, Dummy, new GridCell(Home.X + 4, Home.Y));
        var taunter = Player(rig, Home.X, Home.Y);
        var friend = Player(rig, Home.X + 1, Home.Y + 1);

        var events = Use(rig, taunter, "skill.a_roar", taunter);

        events.OfType<TauntRequested>().Select(t => t.Target).OrderBy(t => t.Value).ShouldBe(near.OrderBy(t => t.Value));
        Gained(events).OrderBy(g => g.Monster.Value).ShouldBe(near.OrderBy(m => m.Value).Select(m => new AggroGained(m, taunter, AggroReasons.Taunted)));
        foreach (var monster in near) Ai(rig).TaunterOf(monster).ShouldBe(taunter);
        Target(rig, far).ShouldBeNull();
        events.OfType<TauntRequested>().ShouldNotContain(t => t.Target == friend);
    }

    [Fact]
    public void A_second_taunt_replaces_the_first_and_when_it_ends_the_monster_goes_back_to_the_target_from_before_any_taunt()
    {
        var (rig, monster, first, second) = Fight();
        var third = Player(rig, Home.X, Home.Y + 1);

        Use(rig, second, "skill.a_taunt", monster, level: 60);   // a minute
        Target(rig, monster).ShouldBe(second);

        Gained(Use(rig, third, "skill.a_taunt", monster, level: 1)).ShouldBe([new AggroGained(monster, third, AggroReasons.Taunted)]);
        Ai(rig).TaunterOf(monster).ShouldBe(third);

        rig.TickUntil(() => Ai(rig).TaunterOf(monster) is null, 15, "the end of the second taunt");
        rig.Ticks();

        // The first taunt is gone with the second, although its minute is not over: the latest taunt is the only one.
        rig.Of<AggroGained>().Last().ShouldBe(new AggroGained(monster, first, AggroReasons.TauntEnded));
        Target(rig, monster).ShouldBe(first);
        rig.Ticks(20);
        Target(rig, monster).ShouldBe(first);
    }

    [Fact]
    public void Two_taunts_in_the_same_tick_leave_the_later_one()
    {
        var (rig, monster, first, second) = Fight();

        var events = Use(rig, (second, "skill.a_taunt", monster, 5), (first, "skill.a_taunt", monster, 5));

        events.OfType<TauntRequested>().Select(t => t.Source).ShouldBe([second, first]);
        Ai(rig).TaunterOf(monster).ShouldBe(first);
        Gained(events).ShouldBeEmpty();   // the later taunter was its target already
    }

    [Fact]
    public void A_taunter_who_walks_beyond_the_leash_loses_the_monster_to_the_target_it_had()
    {
        var (rig, monster, first, taunter) = Fight(Homebody);   // chase_range 4

        Use(rig, taunter, "skill.a_taunt", monster, level: 60);
        Target(rig, monster).ShouldBe(taunter);

        rig.Send(new MoveTo(taunter, new GridCell(Home.X + 12, Home.Y)));
        rig.TickUntil(() => Ai(rig).TaunterOf(monster) is null, 60, "the taunter leaving the leash");

        var taunterCell = rig.Get(taunter).Cell;
        GridDistance.Chebyshev(taunterCell, Home).ShouldBe(5);   // the first cell beyond chase_range 4
        rig.Ticks();
        rig.Of<AggroGained>().Last().ShouldBe(new AggroGained(monster, first, AggroReasons.TauntEnded));
        Target(rig, monster).ShouldBe(first);
        rig.Of<AggroLost>().ShouldBeEmpty();
    }

    [Fact]
    public void The_leash_still_wins_and_a_returning_monster_ignores_taunts()
    {
        var rig = Rig();
        var monster = Spawn(rig, Homebody, Home);
        var taunter = Player(rig, Home.X + 1, Home.Y);
        Use(rig, taunter, "skill.a_taunt", monster, level: 60);
        Target(rig, monster).ShouldBe(taunter);

        // Nobody else to go back to: the taunt ends at the leash, the monster follows as it would follow any target, and its own leash sends it home.
        rig.Send(new MoveTo(taunter, new GridCell(Home.X + 20, Home.Y)));
        rig.TickUntil(() => rig.Of<AggroLost>().Count > 0, 200, "the leash");

        rig.Of<AggroLost>().Single().ShouldBe(new AggroLost(monster, taunter, AggroReasons.Leash));
        Ai(rig).TaunterOf(monster).ShouldBeNull();
        Ai(rig).TryGetView(monster, out var view).ShouldBeTrue();
        view.State.ShouldBe(AiStates.Return);

        // On its way home it ignores taunts as it ignores hits; from beyond the leash a taunt does nothing either.
        var gained = rig.Of<AggroGained>().Count;
        Use(rig, taunter, "skill.a_taunt", monster, level: 60).OfType<TauntRequested>().ShouldHaveSingleItem();
        rig.TickUntil(() => rig.Of<MonsterReturned>().Count > 0, 300, "the way home");
        Use(rig, taunter, "skill.a_taunt", monster, level: 60).OfType<TauntRequested>().ShouldHaveSingleItem();
        rig.Ticks(10);

        rig.Of<AggroGained>().Count.ShouldBe(gained);
        Target(rig, monster).ShouldBeNull();
        Ai(rig).TaunterOf(monster).ShouldBeNull();
    }

    [Fact]
    public void A_taunt_ends_when_the_taunter_dies_and_the_monster_goes_back_to_the_target_it_had()
    {
        var rig = Rig();
        var monster = Spawn(rig, Dummy, Home);
        var first = Player(rig, Home.X - 1, Home.Y);
        var taunter = Player(rig, Home.X + 1, Home.Y, maxHp: 50);
        var killer = rig.AddMonster(Killer, new GridCell(Home.X + 2, Home.Y));   // no brain: it only hits when the test says so
        rig.Ticks();
        Use(rig, first, "skill.a_bolt", monster);
        Use(rig, taunter, "skill.a_taunt", monster, level: 60);
        Target(rig, monster).ShouldBe(taunter);

        Kill(rig, killer, taunter);
        rig.Ticks(2);

        Ai(rig).TaunterOf(monster).ShouldBeNull();
        rig.Of<AggroGained>().Last().ShouldBe(new AggroGained(monster, first, AggroReasons.TauntEnded));
        Target(rig, monster).ShouldBe(first);
        rig.Of<AggroLost>().ShouldBeEmpty();
    }

    [Fact]
    public void A_taunter_who_dies_with_nobody_to_go_back_to_sends_the_monster_home_as_any_dead_target_does()
    {
        var rig = Rig();
        var monster = Spawn(rig, Dummy, Home);
        var taunter = Player(rig, Home.X + 3, Home.Y, maxHp: 50);
        var killer = rig.AddMonster(Killer, new GridCell(Home.X + 4, Home.Y));
        rig.Ticks();
        Use(rig, taunter, "skill.a_taunt", monster, level: 60);

        Kill(rig, killer, taunter);
        rig.TickUntil(() => rig.Of<AggroLost>().Count > 0, 8, "giving up");

        rig.Of<AggroLost>().Single().ShouldBe(new AggroLost(monster, taunter, AggroReasons.TargetGone));
        Ai(rig).TaunterOf(monster).ShouldBeNull();
    }

    [Fact]
    public void A_taunt_ends_when_the_taunter_leaves_the_map_instance()
    {
        var other = MapGrid.Create(new MapGridFile
        {
            MapId = OtherMap, Width = 6, Height = 6, Cells = Convert.ToBase64String(Enumerable.Repeat(CellFlagBits.Walkable, 36).ToArray()),
        });
        var (rig, monster, first, taunter) = Fight(more: [other]);
        Use(rig, taunter, "skill.a_taunt", monster, level: 60);
        Target(rig, monster).ShouldBe(taunter);

        Use(rig, taunter, "skill.a_away", taunter);
        rig.Ticks(2);

        rig.Has(taunter).ShouldBeFalse();
        Ai(rig).TaunterOf(monster).ShouldBeNull();
        rig.Of<AggroGained>().Last().ShouldBe(new AggroGained(monster, first, AggroReasons.TauntEnded));
        Target(rig, monster).ShouldBe(first);
    }

    [Fact]
    public void A_taunt_does_nothing_to_a_player_or_to_a_players_summon_and_a_summon_can_taunt()
    {
        var rig = Rig();
        var monster = Spawn(rig, Dummy, Home);
        var owner = Player(rig, Home.X + 2, Home.Y);
        Use(rig, owner, "skill.a_bolt", monster);   // the monster is on the owner before the pet joins in
        rig.Instance.Events.Publish(new SummonRequested(owner, Pet.Id, 1, new GridCell(Home.X + 3, Home.Y), null));
        rig.TickUntil(() => rig.Of<MonsterSummoned>().Count > 0, 5, "the summon");
        var pet = rig.Of<MonsterSummoned>().Single().Monster;
        rig.Ticks(2);
        var before = Target(rig, pet);

        // A monster taunts the player and the pet: neither is a monster of the wild side.
        var events = Use(rig, (monster, "skill.a_taunt", owner, 5), (monster, "skill.a_taunt", pet, 5));
        events.OfType<SkillUsed>().Count().ShouldBe(2);
        events.OfType<TauntRequested>().ShouldBeEmpty();
        // Even asked directly, the AI does not taunt a player's summon.
        rig.Instance.Events.Publish(new TauntRequested(monster, pet, 5000));
        rig.Ticks(3);
        Ai(rig).TaunterOf(pet).ShouldBeNull();
        rig.Of<AggroGained>().ShouldNotContain(g => g.Monster == pet && g.Reason == AggroReasons.Taunted);
        Target(rig, pet).ShouldBe(before);

        // The other way round a summon is on the players' side: its taunt lands.
        Use(rig, pet, "skill.a_taunt", monster, level: 5).OfType<TauntRequested>().Single().ShouldBe(new TauntRequested(pet, monster, 5000));
        Ai(rig).TaunterOf(monster).ShouldBe(pet);
        rig.Of<AggroGained>().ShouldContain(new AggroGained(monster, pet, AggroReasons.Taunted));
    }

    // ---- threat ---------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Without_threat_a_monster_keeps_its_first_target_however_hard_the_others_hit()
    {
        var (rig, monster, first, second) = Fight();

        for (var i = 0; i < 5; i++) Use(rig, (second, "skill.a_bolt", monster, 50), (first, "skill.a_bolt", monster, 1));

        rig.Of<AggroGained>().ShouldBe([new AggroGained(monster, first, AggroReasons.Attacked)]);
        Target(rig, monster).ShouldBe(first);
        Ai(rig).ThreatOf(monster, first).ShouldBe(0);
        Ai(rig).ThreatOf(monster, second).ShouldBe(0);
    }

    [Fact]
    public void An_attacker_with_threat_takes_the_monster_from_one_without()
    {
        var (rig, monster, first, tank) = Fight(secondThreat: 50);

        var events = Use(rig, tank, "skill.a_bolt", monster);

        Gained(events).ShouldBe([new AggroGained(monster, tank, AggroReasons.Threat)]);
        Target(rig, monster).ShouldBe(tank);
        Ai(rig).ThreatOf(monster, tank).ShouldBe(50);   // 100 damage × 50 / 100
        rig.Of<AggroLost>().ShouldBeEmpty();

        // And keeps it: damage without threat counts for nothing.
        Use(rig, first, "skill.a_bolt", monster, level: 90).OfType<AggroGained>().ShouldBeEmpty();
        Target(rig, monster).ShouldBe(tank);
    }

    [Fact]
    public void The_monster_turns_exactly_when_an_attackers_threat_is_strictly_above_its_targets()
    {
        var (rig, monster, first, second) = Fight(firstThreat: 100, secondThreat: 100);   // first: 100
        Use(rig, first, "skill.a_bolt", monster);                                         // first: 200

        Use(rig, second, "skill.a_bolt", monster, level: 2).OfType<AggroGained>().ShouldBeEmpty();   // second: 200, equal
        Target(rig, monster).ShouldBe(first);

        Gained(Use(rig, second, "skill.a_bolt", monster)).ShouldBe([new AggroGained(monster, second, AggroReasons.Threat)]);   // 300 > 200
        Gained(Use(rig, first, "skill.a_bolt", monster)).ShouldBeEmpty();                                                       // 300 = 300
        Gained(Use(rig, first, "skill.a_bolt", monster)).ShouldBe([new AggroGained(monster, first, AggroReasons.Threat)]);     // 400 > 300
    }

    [Fact]
    public void Negative_threat_hands_the_monster_to_another_attacker()
    {
        var (rig, monster, sneak, second) = Fight(firstThreat: -50);
        Ai(rig).ThreatOf(monster, sneak).ShouldBe(-50);
        Target(rig, monster).ShouldBe(sneak);   // nobody else has attacked it

        // Any hit makes the other one a known attacker, at 0: above the sneak.
        Gained(Use(rig, second, "skill.a_bolt", monster)).ShouldBe([new AggroGained(monster, second, AggroReasons.Threat)]);
    }

    [Fact]
    public void An_idle_monster_hit_by_two_in_one_tick_takes_the_one_with_threat_instead_of_the_latest()
    {
        var rig = Rig();
        var monster = Spawn(rig, Dummy, Home);
        var tank = Player(rig, Home.X - 1, Home.Y, threat: 50);
        var other = Player(rig, Home.X + 1, Home.Y);

        var events = Use(rig, (tank, "skill.a_bolt", monster, 1), (other, "skill.a_bolt", monster, 1));

        Gained(events).ShouldBe([new AggroGained(monster, tank, AggroReasons.Attacked)]);

        // Without threat it is the latest attacker of the tick, as it always was.
        var rig2 = Rig();
        var monster2 = Spawn(rig2, Dummy, Home);
        var a = Player(rig2, Home.X - 1, Home.Y);
        var b = Player(rig2, Home.X + 1, Home.Y);
        Gained(Use(rig2, (a, "skill.a_bolt", monster2, 1), (b, "skill.a_bolt", monster2, 1))).ShouldBe([new AggroGained(monster2, b, AggroReasons.Attacked)]);
    }

    [Fact]
    public void Threat_from_a_status_counts_from_the_hit_after_it_started()
    {
        var (rig, monster, first, tank) = Fight();
        Use(rig, tank, "skill.a_bolt", monster).OfType<AggroGained>().ShouldBeEmpty();   // no stance yet: no threat

        Use(rig, tank, "skill.a_stance", tank);
        rig.Get(tank).Stats!.Get(DerivedStats.Threat).ShouldBe(50);
        Target(rig, monster).ShouldBe(first);   // the stance alone changes nothing

        Gained(Use(rig, tank, "skill.a_bolt", monster, level: 3)).ShouldBe([new AggroGained(monster, tank, AggroReasons.Threat)]);
        Ai(rig).ThreatOf(monster, tank).ShouldBe(150);
    }

    [Fact]
    public void A_dead_attacker_is_forgotten_and_a_monster_that_went_home_remembers_nobody()
    {
        var rig = Rig();
        var monster = Spawn(rig, Homebody, Home);
        var tank = Player(rig, Home.X - 1, Home.Y, threat: 100);
        var weak = Player(rig, Home.X + 1, Home.Y, threat: 100, maxHp: 50);
        var killer = rig.AddMonster(Killer, new GridCell(Home.X + 2, Home.Y));
        rig.Ticks();
        Use(rig, tank, "skill.a_bolt", monster, level: 3);
        Use(rig, weak, "skill.a_bolt", monster, level: 2);
        Ai(rig).ThreatOf(monster, tank).ShouldBe(300);
        Ai(rig).ThreatOf(monster, weak).ShouldBe(200);

        Kill(rig, killer, weak);
        rig.Ticks();
        Ai(rig).ThreatOf(monster, weak).ShouldBe(0);
        Ai(rig).ThreatOf(monster, tank).ShouldBe(300);

        rig.Send(new MoveTo(tank, new GridCell(Home.X + 25, Home.Y)));
        rig.TickUntil(() => rig.Of<MonsterReturned>().Count > 0, 400, "the monster going home");
        Ai(rig).ThreatOf(monster, tank).ShouldBe(0);
    }

    [Fact]
    public void The_threat_table_is_bounded_and_keeps_the_target_and_the_highest_entries()
    {
        var rig = Rig();
        var monster = Spawn(rig, Dummy, Home);
        var tank = Player(rig, Home.X - 1, Home.Y, threat: 100);
        Use(rig, tank, "skill.a_bolt", monster, level: 5);
        var crowd = Enumerable.Range(0, MonsterAiSystem.ThreatSlots + 4).Select(i => Player(rig, Home.X - 6 + i, Home.Y + 2, threat: 1)).ToList();

        foreach (var player in crowd) Use(rig, player, "skill.a_bolt", monster);
        foreach (var player in crowd) Use(rig, player, "skill.a_bolt", monster);

        Target(rig, monster).ShouldBe(tank);
        Ai(rig).ThreatOf(monster, tank).ShouldBe(500);
        crowd.Count(p => Ai(rig).ThreatOf(monster, p) > 0).ShouldBe(MonsterAiSystem.ThreatSlots - 1);   // the tank's slot is never given away
        rig.Of<AggroGained>().Count.ShouldBe(1);
    }

    // ---- cost -----------------------------------------------------------------------------------------------------------------------------

    /// <summary>Counts what one system's tick allocates.</summary>
    private sealed class Counted(ITickSystem inner) : ITickSystem, IWrappedSystem
    {
        public bool Measure;
        public long Bytes;

        public ITickSystem Inner => inner;

        public string Name => inner.Name;

        public IReadOnlyCollection<Type> IntentTypes => inner.IntentTypes;

        public void Tick(TickContext context)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            inner.Tick(context);
            var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            if (Measure) Bytes += bytes;
        }
    }

    [Fact]
    public void A_taunted_monster_with_a_full_threat_table_that_is_hit_every_tick_allocates_nothing_in_the_AI()
    {
        Counted? ai = null;
        var rig = Rig(wrap: s =>
        {
            if (s is not MonsterAiSystem) return s;
            return ai = new Counted(s);
        });
        // Monsters that stand and never attack (aspd 0), so the AI raises no event of its own: whatever it allocates would be the table's or the taunt's.
        var monsters = Enumerable.Range(0, 5).Select(i => Spawn(rig, Still, new GridCell(Home.X - 2 + i, Home.Y))).ToList();
        var players = Enumerable.Range(0, MonsterAiSystem.ThreatSlots + 2).Select(i => Player(rig, Home.X - 5 + i, Home.Y + 1, threat: i == 0 ? 500 : 10)).ToList();
        foreach (var monster in monsters) Use(rig, players[0], "skill.a_bolt", monster, level: 50);
        foreach (var monster in monsters)
        foreach (var player in players.Skip(1))
            rig.Instance.Events.Publish(new DamageDealt(player, monster, 10, HitResults.Hit, 1000));
        rig.Ticks(3);
        foreach (var monster in monsters) Use(rig, players[0], "skill.a_taunt", monster, level: 100);
        foreach (var monster in monsters) Ai(rig).TaunterOf(monster).ShouldBe(players[0]);
        rig.Ticks(40);   // every monster has walked up to its target and stands
        var gained = rig.Of<AggroGained>().Count;

        ai!.Measure = true;
        for (var t = 0; t < 200; t++)
        {
            // Every monster is hit every tick, by a different attacker each time: the table is read and rewritten all the time.
            foreach (var monster in monsters)
                rig.Instance.Events.Publish(new DamageDealt(players[1 + t % (players.Count - 1)], monster, 10, HitResults.Hit, 1000));
            rig.Ticks();
        }
        ai.Measure = false;

        ai.Bytes.ShouldBe(0);
        rig.Of<AggroGained>().Count.ShouldBe(gained);
        foreach (var monster in monsters) Target(rig, monster).ShouldBe(players[0]);

        // The same without the taunt: the table alone decides every tick, and still nothing is allocated.
        rig.TickUntil(() => monsters.All(m => Ai(rig).TaunterOf(m) is null), 1200, "the taunts running out");
        ai.Measure = true;
        for (var t = 0; t < 200; t++)
        {
            foreach (var monster in monsters)
                rig.Instance.Events.Publish(new DamageDealt(players[1 + t % (players.Count - 1)], monster, 10, HitResults.Hit, 1000));
            rig.Ticks();
        }
        ai.Bytes.ShouldBe(0);
        foreach (var monster in monsters) Target(rig, monster).ShouldBe(players[0]);
    }
}
