using Game.Server.Events;
using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Server.World.Party;
using Game.Server.World.Triggers;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Progression;
using Game.Shared.Protocol;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.World;
using static Game.Tests.Server.TriggerFixture;

namespace Game.Tests.Server;

/// <summary>
/// T-1006: triggers on the server (the trigger system fed from the event bus, combat running the effects), the effect <c>reduce_cooldown</c>, the
/// stats <c>cooldown_mod</c> and <c>sp_cost_mod</c>, and the variables <c>event_amount</c> / <c>event_sp_cost</c>. Everything runs on the YAML of
/// <see cref="TriggerFixture"/>, which also holds the nine passives of the request. A trigger's effects run two ticks after its event: the event is
/// heard at the end of its tick, decided on the next and run by combat on the one after.
/// </summary>
public class TriggerTests
{
    private const string Probe = "skill.t_probe";
    private const string Jab = "skill.t_jab";
    private const string Poke = "skill.t_poke";

    private static readonly MonsterDef Dummy = TestCombat.Monster("monster.g_dummy", maxHp: 1_000_000, aspd: 0.001);
    private static readonly MonsterDef Windy = TestCombat.Monster("monster.g_windy", maxHp: 1_000_000, aspd: 0.001, element: Elements.Wind);
    private static readonly MonsterDef Frail = TestCombat.Monster("monster.g_frail", maxHp: 1, aspd: 0.001);

    private static CombatRig Rig(BalanceDef? balance = null, PartyRoster? parties = null, ulong seed = 1, MapGrid? grid = null, MapGrid[]? moreMaps = null,
        bool auras = false) =>
        new(grid ?? TestCombat.Open(40, 8), [Dummy, Windy, Frail], balance ?? Balance(), effects: Effects, seed: seed, parties: parties, triggers: true,
            content: Db, moreMaps: moreMaps, auras: auras);

    /// <summary>The fixture's own balance (its <c>triggers</c> and <c>skills</c> blocks are the sample's) with the combat rig's test numbers.</summary>
    private static BalanceDef Balance(TriggerBalanceDef? triggers = null, SkillBalanceDef? skills = null)
    {
        var balance = TestCombat.Balance();
        return balance with { Triggers = triggers ?? balance.Triggers, Skills = skills ?? balance.Skills };
    }

    /// <summary>1000 HP, 200 SP, no regeneration, and 200 magic attack on top of its own, so a hit is large enough to take a share of.</summary>
    private static StatSheet Sheet()
    {
        var sheet = TestCombat.PlayerSheet(maxHp: 1000, hpRegen: 0, spRegen: 0, maxSp: 200);
        sheet.Modifiers.Add("test", DerivedStats.Matk, ModifierOp.Flat, 200);
        return sheet;
    }

    /// <summary>
    /// A player that has learned <paramref name="skills"/> before it enters: its progression is in the store first, as a loaded character's is.
    /// It stands with 50 of 200 SP and 500 of 1000 HP once it is in, so a restore shows its whole amount.
    /// </summary>
    private static EntityId Player(CombatRig rig, GridCell cell, params (string Skill, int Level)[] skills)
    {
        var id = rig.AddPlayer(cell, Sheet());
        var state = rig.Progressions.GetOrCreate(id, () => new ProgressionRules(rig.Content.Balance, rig.Content.Progression).NewCharacter(rig.Content.Balance.NewCharacter.StartJobId));
        foreach (var (skill, level) in skills) state.Skills[skill] = level;
        return id;
    }

    private static void Drain(CombatRig rig, params EntityId[] players)
    {
        foreach (var player in players)
        {
            rig.Get(player).Vitals!.Sp = 50;
            rig.Get(player).Vitals!.Hp = 500;
        }
    }

    /// <summary>A resolved skill and what it sets off: dispatched, resolved, the triggers decided, their effects run.</summary>
    private static void Cast(CombatRig rig, EntityId caster, string skill, EntityId? target = null, int level = 1, int spCost = 0)
    {
        rig.Instance.Events.Publish(new SkillRequested(caster, skill, level, target, null, rig.Now, spCost));
        rig.Ticks(4);
        rig.Of<SkillRefused>().ShouldBeEmpty();
    }

    private static int Stacks(CombatRig rig, EntityId id, string status) => rig.Get(id).Statuses?.Find(status)?.Stacks ?? 0;

    /// <summary>The SP amounts restored to <paramref name="player"/> since event number <paramref name="from"/>, sorted.</summary>
    private static int[] Restored(CombatRig rig, EntityId player, int from = 0) =>
        rig.Events.Skip(from).Select(e => e.Event).OfType<SpRestored>().Where(e => e.Target == player).Select(e => e.Amount).OrderBy(a => a).ToArray();

    // ---- the fixture is content a server accepts ----

    [Fact]
    public void The_nine_passives_of_the_request_are_valid_content()
    {
        Report.Errors.ShouldBeEmpty(string.Join("\n", Report.Issues));

        foreach (var passive in new[] { "commission_driven", "compound_interest", "stack_overflow", "root_cause", "zero_variance", "milestone_bonus", "thick_skin" })
            Effects.TryGetSkill("skill.t_" + passive, out var skill).ShouldBeTrue(passive);
        Effects.TryGetSkill("skill.t_stack_overflow", out var overflow).ShouldBeTrue();
        overflow.Triggers.Select(t => (t.On, t.Target, t.StacksOf, t.Always)).ShouldBe([
            (TriggerOn.SkillUsed, TriggerTarget.Self, Overflow, false), (TriggerOn.SkillUsed, TriggerTarget.Self, Overflow, false)]);
        Effects.TryGetStatus(UatLink, out var link).ShouldBeTrue();
        link.Triggers.Single().FromStatus.ShouldBeTrue();
    }

    [Fact]
    public void A_trigger_never_reaches_the_client_bundle()
    {
        var json = System.Text.Encoding.UTF8.GetString(Game.Content.ClientExport.ClientBundleExporter.Export(Db).FileBytes);

        json.ShouldContain("skill.t_commission_driven");   // the passive is there, as a name and an icon
        json.ShouldNotContain("triggers");
        json.ShouldNotContain("reduce_cooldown");
        json.ShouldNotContain("event_amount");
    }

    // ---- each event ----

    public static TheoryData<string, string[]> EventCases => new()
    {
        { "jab", ["hit", "skill_used"] },
        { "crit", ["hit", "crit", "skill_used"] },
        { "weakness", ["hit", "weakness_hit", "skill_used"] },
        { "kill", ["hit", "kill", "skill_used"] },
        { "interrupt", ["interrupted_other"] },
        { "boss", ["boss_phase"] },
        { "struck", ["damaged"] },
        { "idle", [] },
    };

    [Theory]
    [MemberData(nameof(EventCases))]
    public void Each_event_fires_the_triggers_that_listen_to_it_and_no_other(string action, string[] expected)
    {
        var rig = Rig();
        var player = Player(rig, new GridCell(2, 2), (Probe, 1));
        var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
        var windy = rig.AddMonster(Windy, new GridCell(5, 4));
        var frail = rig.AddMonster(Frail, new GridCell(5, 6));
        rig.Ticks();
        Drain(rig, player);

        switch (action)
        {
            case "jab": Cast(rig, player, Poke, dummy); break;
            case "crit": Cast(rig, player, "skill.t_crit", dummy); break;
            case "weakness": Cast(rig, player, "skill.t_fire", windy); break;   // fire on wind: 1.5 in the element table
            case "kill": Cast(rig, player, Poke, frail); break;
            case "interrupt":
                rig.Instance.Events.Publish(new SkillInterrupted(player, dummy, Jab));   // what combat or the monster AI raises for an interrupt that ended a cast
                rig.Ticks(3);
                break;
            case "boss":
                rig.Triggers.BossPhaseChanged(dummy);   // the reserved event's subscription point: nothing raises it yet
                rig.Ticks(2);
                break;
            case "struck": Cast(rig, dummy, Poke, player); break;
            default: rig.Ticks(4); break;
        }

        Restored(rig, player).ShouldBe(expected.Select(on => ProbeSp[on]).OrderBy(a => a).ToArray());
        rig.Of<TriggerFired>().Select(f => f.SourceId).Distinct().ShouldBe(expected.Length == 0 ? Array.Empty<string>() : new[] { Probe });
    }

    [Fact]
    public void A_weakness_hit_is_marked_on_the_damage_event_and_fire_on_a_neutral_target_is_not_one()
    {
        var rig = Rig();
        var player = Player(rig, new GridCell(2, 2), (Probe, 1));
        var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
        var windy = rig.AddMonster(Windy, new GridCell(5, 4));
        rig.Ticks();
        Drain(rig, player);

        Cast(rig, player, "skill.t_fire", dummy);
        Cast(rig, player, "skill.t_fire", windy);

        rig.Of<DamageDealt>().Where(d => d.Source == player).Select(d => (d.Target, d.Weakness)).ShouldBe([(dummy, false), (windy, true)]);
        Restored(rig, player).Count(a => a == ProbeSp["weakness_hit"]).ShouldBe(1);
    }

    [Fact]
    public void A_status_tick_fires_for_the_one_who_applied_the_status_once_per_damaging_tick()
    {
        var rig = Rig();
        var player = Player(rig, new GridCell(2, 2), (Probe, 1));
        var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
        rig.Ticks();
        Drain(rig, player);

        Cast(rig, player, "skill.t_ignite", dummy);   // 600 ms of burn, a tick every 200 ms
        rig.Ticks(12);

        var ticks = rig.Of<DamageDealt>().Count(d => d.Source == player && d.Result == HitResults.Status);
        ticks.ShouldBe(3);
        Restored(rig, player).ShouldBe([ProbeSp["skill_used"], ProbeSp["status_tick"], ProbeSp["status_tick"], ProbeSp["status_tick"]]);
    }

    [Fact]
    public void Effects_run_two_ticks_after_the_event_between_the_run_markers()
    {
        var rig = Rig();
        var player = Player(rig, new GridCell(2, 2), ("skill.t_echo", 1));
        var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
        rig.Ticks();

        Cast(rig, player, Poke, dummy);

        var hit = rig.TimedOf<DamageDealt>().Single(d => d.Event.Result == HitResults.Hit);
        var fired = rig.TimedOf<TriggerFired>().Single();
        var echo = rig.TimedOf<DamageDealt>().Single(d => d.Event.Result == HitResults.Status);
        fired.Tick.ShouldBe(hit.Tick + 1);
        echo.Tick.ShouldBe(hit.Tick + 2);
        fired.Event.ShouldBe(new TriggerFired(player, "skill.t_echo", false, 0, 1, dummy, hit.Event.Amount, 0));
        echo.Event.Amount.ShouldBe(5);

        var order = rig.Events.Select(e => e.Event).Where(e => e is TriggerRunStarted or TriggerRunEnded || ReferenceEquals(e, echo.Event)).ToList();
        order.Select(e => e.GetType()).ShouldBe([typeof(TriggerRunStarted), typeof(DamageDealt), typeof(TriggerRunEnded)]);
        rig.Combat.TriggersRun.ShouldBe(1);
        rig.Triggers.Fired.ShouldBe(1);
    }

    // ---- chance and the internal cooldown ----

    [Fact]
    public void A_chance_between_0_and_1_rolls_with_the_instances_random_source()
    {
        var rig = Rig(seed: 7);
        var player = Player(rig, new GridCell(2, 2), ("skill.t_lucky", 3));   // 0.3
        var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
        rig.Ticks();
        Drain(rig, player);

        for (var i = 0; i < 300; i++)
        {
            rig.Get(player).Vitals!.Sp = 50;
            Cast(rig, player, Poke, dummy);
        }

        rig.Of<TriggerFired>().Count.ShouldBeInRange(60, 120);   // 300 tries at 0.3: 90 expected, more than three standard deviations each way
    }

    [Theory]
    [InlineData(10, 20)]   // level 10: a chance of exactly 1 always fires
    [InlineData(0, 0)]     // learned at no level: not a trigger at all
    public void A_chance_of_1_always_fires_and_draws_no_roll(int level, int expected)
    {
        double After(bool withPassive)
        {
            var rig = Rig(seed: 3);
            var player = withPassive ? Player(rig, new GridCell(2, 2), ("skill.t_lucky", level)) : Player(rig, new GridCell(2, 2));
            var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
            rig.Ticks();
            for (var i = 0; i < 20; i++) Cast(rig, player, Poke, dummy);
            if (withPassive) rig.Of<TriggerFired>().Count.ShouldBe(expected);
            return rig.Instance.Random.NextDouble();
        }

        After(true).ShouldBe(After(false));   // the random stream is where it would be without the passive
    }

    [Fact]
    public void An_internal_cooldown_holds_a_trigger_back_per_owner_on_the_tick_clock()
    {
        var rig = Rig();
        var first = Player(rig, new GridCell(2, 2), ("skill.t_patient", 1));
        var second = Player(rig, new GridCell(2, 4), ("skill.t_patient", 1));
        var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
        rig.Ticks();

        var fired = new List<int>();
        for (var i = 0; i < 4; i++)
        {
            Cast(rig, first, Poke, dummy);   // one every 400 ms
            fired.Add(rig.Of<TriggerFired>().Count(f => f.Owner == first));
        }
        fired.ShouldBe([1, 1, 1, 2]);   // 1000 ms: the hits at 400 and 800 ms come too early, the one at 1200 ms fires again
        rig.Triggers.CooldownLeftMs(first, "skill.t_patient", 0).ShouldBe(900);   // it fired one tick before the last one

        Cast(rig, second, Poke, dummy);   // another owner's cooldown is its own
        rig.Of<TriggerFired>().Count(f => f.Owner == second).ShouldBe(1);
    }

    // ---- safety: depth and caps ----

    [Fact]
    public void Effects_run_by_a_trigger_fire_no_trigger()
    {
        var rig = Rig();
        // The echo's damage is status damage by the player on the monster: it would be a status_tick for the probe and a kill for it, were it not a trigger's own doing.
        var player = Player(rig, new GridCell(2, 2), ("skill.t_echo", 1), (Probe, 1));
        var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
        var victim = rig.AddMonster(Dummy, new GridCell(5, 4));
        rig.Ticks();
        Drain(rig, player);
        Cast(rig, player, "skill.t_provoke", dummy, level: 60);   // the monster now answers whoever hurts it (a status with damaged triggers)
        var before = rig.Events.Count;

        Cast(rig, player, Poke, dummy);
        rig.Ticks(6);

        var damage = rig.Events.Skip(before).Select(e => e.Event).OfType<DamageDealt>().ToList();
        damage.Count(d => d.Source == player && d.Target == dummy && d.Result == HitResults.Status && d.Amount == 5).ShouldBe(1);   // the echo ran, once
        // No status_tick for the echo, and no damaged for what the monster's grudge did to the player: both are a trigger's own doing.
        Restored(rig, player, before).ShouldBe([ProbeSp["hit"], ProbeSp["skill_used"]]);
        // The monster's grudge answered the poke (3 damage to the player, one stack of fury), not the echo that followed it.
        damage.Count(d => d.Source == dummy && d.Target == player && d.Amount == 3).ShouldBe(1);
        Stacks(rig, dummy, Fury).ShouldBe(1);

        // A kill by a trigger's damage is not a kill for the triggers either.
        rig.Get(victim).Vitals!.Hp = rig.Of<DamageDealt>().First(d => d.Result == HitResults.Hit).Amount + 1;
        before = rig.Events.Count;
        Cast(rig, player, Poke, victim);
        rig.Ticks(4);
        rig.Get(victim).Dead.ShouldBeTrue();   // the poke left 1 HP, the echo took it
        Restored(rig, player, before).ShouldNotContain(ProbeSp["kill"]);
    }

    [Fact]
    public void The_caps_drop_what_is_over_them_per_owner_and_per_instance_each_tick()
    {
        var rig = Rig(Balance(triggers: new TriggerBalanceDef { MaxPerOwnerPerTick = 2, MaxPerInstancePerTick = 3, PartyRange = 12 }));
        var first = Player(rig, new GridCell(2, 2), ("skill.t_many", 1));    // four triggers on one hit
        var second = Player(rig, new GridCell(2, 4), ("skill.t_many", 1));
        var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
        rig.Ticks();

        for (var round = 1; round <= 2; round++)
        {
            rig.Instance.Events.Publish(new SkillRequested(second, Poke, 1, dummy, null, rig.Now));
            rig.Instance.Events.Publish(new SkillRequested(first, Poke, 1, dummy, null, rig.Now));
            rig.Ticks(4);

            // The lower entity id goes first and gets its two; the instance has room for one more.
            rig.Of<TriggerFired>().Count(f => f.Owner == first).ShouldBe(2 * round);
            rig.Of<TriggerFired>().Count(f => f.Owner == second).ShouldBe(1 * round);
            rig.Triggers.Capped.ShouldBe(5 * round);
            rig.Triggers.Pending.ShouldBe(0);   // dropped, not queued
        }
        rig.Of<TriggerFired>().Where(f => f.Owner == first).Select(f => f.Index).Take(2).ShouldBe([0, 1]);
    }

    // ---- order and determinism ----

    [Fact]
    public void Triggers_fire_by_owner_then_source_then_list_order_whatever_order_the_events_came_in()
    {
        var rig = Rig();
        var first = Player(rig, new GridCell(2, 2), ("skill.t_many", 1), (Probe, 1));
        var second = Player(rig, new GridCell(2, 4), (Probe, 1), ("skill.t_echo", 1));
        var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
        rig.Ticks();
        Cast(rig, first, "skill.t_uat", null);   // a status with a hit trigger on both players
        Stacks(rig, second, UatLink).ShouldBe(1);
        var before = rig.Of<TriggerFired>().Count;

        rig.Instance.Events.Publish(new SkillRequested(second, Poke, 1, dummy, null, rig.Now));   // the higher id's event first
        rig.Instance.Events.Publish(new SkillRequested(first, Poke, 1, dummy, null, rig.Now));
        rig.Ticks(4);

        rig.Of<TriggerFired>().Skip(before).Select(f => (f.Owner, f.SourceId, f.Index)).ShouldBe([
            (first, "skill.t_many", 0), (first, "skill.t_many", 1), (first, "skill.t_many", 2), (first, "skill.t_many", 3),
            (first, Probe, 0), (first, Probe, 3),                    // a passive skill's before a status's, by skill id, then list order
            (first, UatLink, 0),
            (second, "skill.t_echo", 0), (second, Probe, 0), (second, Probe, 3), (second, UatLink, 0),
        ]);
    }

    [Fact]
    public void The_same_seed_gives_the_same_triggers_on_the_same_ticks()
    {
        List<(long Tick, TriggerFired Fired)> Run(ulong seed)
        {
            var rig = Rig(seed: seed);
            var first = Player(rig, new GridCell(2, 2), ("skill.t_lucky", 5), (Probe, 1));
            var second = Player(rig, new GridCell(2, 4), ("skill.t_lucky", 5), ("skill.t_commission_driven", 2));
            var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
            rig.Ticks();
            for (var i = 0; i < 40; i++)
            {
                rig.Instance.Events.Publish(new SkillRequested(i % 2 == 0 ? first : second, i % 3 == 0 ? "skill.t_crit" : Poke, 1, dummy, null, rig.Now));
                rig.Instance.Events.Publish(new SkillRequested(i % 2 == 0 ? second : first, Poke, 1, dummy, null, rig.Now));
                rig.Ticks(2);
            }
            rig.Ticks(4);
            return rig.TimedOf<TriggerFired>();
        }

        var a = Run(11);
        a.ShouldBe(Run(11));
        a.Count(f => f.Fired.SourceId == "skill.t_lucky").ShouldBeInRange(20, 60);   // 80 tries at 0.5
        a.ShouldNotBe(Run(12));
    }

    // ---- targets ----

    private static MapGrid OtherMap() => MapGrid.Create(new MapGridFile
    {
        MapId = "map.other", Width = 8, Height = 8, Cells = Convert.ToBase64String(Enumerable.Repeat(CellFlagBits.Walkable, 64).ToArray()), Spawns = [],
    });

    [Fact]
    public void A_party_target_is_the_owner_and_its_living_members_in_range_on_the_same_instance()
    {
        var roster = new PartyRoster();
        var rig = Rig(parties: roster, moreMaps: [OtherMap()]);
        var owner = Player(rig, new GridCell(2, 2), ("skill.t_root_cause", 1));
        var near = Player(rig, new GridCell(14, 2));       // 12 cells: triggers.party_range
        var far = Player(rig, new GridCell(15, 2));        // 13 cells
        var fallen = Player(rig, new GridCell(3, 3));
        var stranger = Player(rig, new GridCell(3, 2));    // in range, in no party
        var away = rig.World.Spawn(EntityKind.Player, "map.other", new GridCell(2, 2), Directions.S, e => e.Stats = Sheet());   // a member on another map
        var windy = rig.AddMonster(Windy, new GridCell(4, 4));
        rig.Ticks();
        rig.World.Instances.First(i => i.MapId == "map.other").Tick();
        rig.Content.Balance.Triggers.PartyRange.ShouldBe(12);
        roster.Set(new PartyView(1, near, [near, owner, far, fallen, away]));
        rig.Get(fallen).Dead = true;

        Cast(rig, owner, "skill.t_fire", windy);   // a hit on a weakness: Root Cause Analysis stacks the party's crit damage

        Stacks(rig, owner, Insight).ShouldBe(1);
        Stacks(rig, near, Insight).ShouldBe(1);
        Stacks(rig, far, Insight).ShouldBe(0);
        Stacks(rig, fallen, Insight).ShouldBe(0);
        Stacks(rig, stranger, Insight).ShouldBe(0);
        rig.Of<StatusApplied>().Where(s => s.StatusId == Insight).Select(s => s.Target).ShouldBe([owner, near]);   // the owner first, then party order
        rig.Of<StatusApplied>().ShouldAllBe(s => s.Caster == owner);
        rig.Get(near).Stats!.Get(DerivedStats.CritDamage).ShouldBe(5);

        // In no party, the owner is its whole party.
        roster.Remove(owner);
        Cast(rig, owner, "skill.t_fire", windy);
        Stacks(rig, owner, Insight).ShouldBe(2);
        Stacks(rig, near, Insight).ShouldBe(1);
    }

    [Fact]
    public void Self_and_other_are_the_owner_and_the_events_other_party()
    {
        var rig = Rig();
        var player = Player(rig, new GridCell(2, 2), ("skill.t_echo", 1), ("skill.t_thick_skin", 1));
        var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
        var bystander = rig.AddMonster(Dummy, new GridCell(5, 4));
        rig.Ticks();

        Cast(rig, player, Poke, dummy);          // other: the entity hit
        Cast(rig, dummy, Poke, player);          // self: the one who lost HP

        rig.Of<DamageDealt>().Where(d => d.Result == HitResults.Status).Select(d => (d.Source, d.Target)).ShouldBe([(player, dummy)]);
        Stacks(rig, player, ThickSkinStack).ShouldBe(1);
        rig.Hp(bystander).ShouldBe(1_000_000);
    }

    [Fact]
    public void The_other_party_of_a_kill_is_the_place_it_died_for_an_area()
    {
        var rig = Rig();
        var player = Player(rig, new GridCell(2, 2), ("skill.t_wake", 1));
        var frail = rig.AddMonster(Frail, new GridCell(8, 2));
        var beside = rig.AddMonster(Dummy, new GridCell(9, 3));
        var apart = rig.AddMonster(Dummy, new GridCell(12, 2));   // four cells from the death: outside the area
        rig.Ticks();

        Cast(rig, player, Poke, frail);

        rig.Get(frail).Dead.ShouldBeTrue();
        rig.Of<DamageDealt>().Where(d => d.Result == HitResults.Status).ShouldBe([new DamageDealt(player, beside, 7, HitResults.Status, 1_000_000 - 7)]);
        rig.Hp(apart).ShouldBe(1_000_000);
        rig.Of<TriggerFired>().Single().Other.ShouldBe(frail);
    }

    [Fact]
    public void A_hostile_trigger_does_not_reach_a_player_who_stands_in_a_safe_zone()
    {
        var rig = Rig(grid: TestCombat.Open(40, 8, safe: [new GridRect(0, 0, 4, 8)]));
        var player = Player(rig, new GridCell(2, 2));
        var dummy = rig.AddMonster(Dummy, new GridCell(8, 2));
        rig.Ticks();
        Effects.TryGetSkill("skill.t_provoke", out var provoke).ShouldBeTrue();
        Effects.TryGetSkill(Poke, out var poke).ShouldBeTrue();
        rig.Combat.Runner!.Run(provoke.Effects, Actor(rig, player), dummy.Value, null, 60);
        Drain(rig, player);

        // Damage credited to the player takes the monster's HP while the player is safe: the grudge answers with damage, which must not land.
        rig.Combat.Runner.Run(poke.Effects, Actor(rig, player), dummy.Value, null, 1);
        rig.Ticks(4);

        rig.Of<TriggerFired>().Count(f => f.SourceId == Grudge).ShouldBe(2);
        rig.Hp(player).ShouldBe(500);
        Stacks(rig, dummy, Fury).ShouldBe(1);   // its own side of the trigger still ran
    }

    private static EffectActor Actor(CombatRig rig, EntityId id)
    {
        var e = rig.Get(id);
        return new EffectActor(id.Value, e.Stats!, e.Cell, e.Facing, e.Dead, e.OnPlayerSide);
    }

    // ---- who has triggers: learning, resetting, statuses, monsters ----

    [Fact]
    public void Learning_a_passive_gives_its_triggers_at_the_learned_level_and_a_skill_reset_takes_them_away()
    {
        var rig = Rig();
        var player = Player(rig, new GridCell(2, 2));
        var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
        rig.Ticks();
        rig.Progressions.TryGet(player, out var state).ShouldBeTrue();
        state.SkillPoints = 3;
        rig.Get(player).Triggers.ShouldBeNull();
        Cast(rig, player, "skill.t_crit", dummy);
        rig.Of<TriggerFired>().ShouldBeEmpty();

        rig.Send(new LearnSkill(player, "skill.t_commission_driven"));
        rig.Ticks(2);
        rig.Of<SkillLearnRefused>().ShouldBeEmpty();
        rig.Get(player).Triggers!.Levels.ShouldBe([1, 1]);
        rig.Send(new LearnSkill(player, "skill.t_commission_driven"));
        rig.Ticks(2);
        rig.Get(player).Triggers!.Levels.ShouldBe([2, 2]);

        Cast(rig, player, "skill.t_crit", dummy);
        rig.Of<TriggerFired>().Single().ShouldBe(new TriggerFired(player, "skill.t_commission_driven", false, 0, 2, dummy,
            rig.Of<DamageDealt>().Last(d => d.Result == HitResults.Crit).Amount, 0));

        // reset_skills, as a reset item runs it.
        rig.Combat.Runner!.Run(CompiledEffect.CompileList([new ResetSkillsEffect()]), Actor(rig, player), player.Value, null, 1);
        rig.Ticks(2);
        rig.Of<SkillsReset>().Count.ShouldBe(1);
        rig.Get(player).Triggers.ShouldBeNull();
        Cast(rig, player, "skill.t_crit", dummy);
        rig.Of<TriggerFired>().Count.ShouldBe(1);
    }

    [Fact]
    public void A_statuss_triggers_last_as_long_as_the_status_and_a_monster_has_them_through_it()
    {
        var rig = Rig();
        var player = Player(rig, new GridCell(2, 2));
        var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
        rig.Ticks();
        Drain(rig, player);

        Cast(rig, player, "skill.t_provoke", dummy, level: 2);   // two seconds of grudge on the monster
        Cast(rig, player, Poke, dummy);

        // The monster is the owner: it stacks its own fury (self) and hurts the one who hit it (other), at the level the status was applied with.
        var fired = rig.Of<TriggerFired>();
        fired.Select(f => (f.Owner, f.SourceId, f.FromStatus, f.Index, f.Level, f.Other)).ShouldBe([(dummy, Grudge, true, 0, 2, player), (dummy, Grudge, true, 1, 2, player)]);
        Stacks(rig, dummy, Fury).ShouldBe(1);
        rig.Hp(player).ShouldBe(497);
        rig.Of<DamageDealt>().Last().ShouldBe(new DamageDealt(dummy, player, 3, HitResults.Status, 497));

        rig.TickUntil(() => rig.Of<StatusExpired>().Any(s => s.StatusId == Grudge), 30, "the grudge ends");
        Cast(rig, player, Poke, dummy);
        rig.Of<TriggerFired>().Count.ShouldBe(2);   // no status, no triggers
        Stacks(rig, dummy, Fury).ShouldBe(1);
    }

    // ---- the request's passives, running ----

    [Fact]
    public void Commission_Driven_a_crit_shortens_cooldowns_and_a_kill_restores_sp()
    {
        var rig = Rig();
        var player = Player(rig, new GridCell(2, 2), ("skill.t_commission_driven", 2), (Jab, 1), ("skill.t_crit", 1), (Poke, 1));
        var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
        var frail = rig.AddMonster(Frail, new GridCell(5, 4));
        rig.Ticks();

        rig.Send(new UseSkill(player, Jab, 0, dummy, null));   // starts jab's 5000 ms cooldown
        rig.Ticks(2);
        var started = rig.TimedOf<SkillCooldownStarted>().Single();
        started.Event.ShouldBe(new SkillCooldownStarted(player, Jab, 5000));
        Cast(rig, player, "skill.t_crit", dummy);

        var shortened = rig.TimedOf<SkillCooldownStarted>().Last();
        shortened.Event.Ms.ShouldBe(5000 - (int)(shortened.Tick - started.Tick) * TickRate.IntervalMs - 2000);   // 1000 * level off what was left
        rig.Combat.CooldownLeftMs(player, Jab).ShouldBe(shortened.Event.Ms);

        Drain(rig, player);
        Cast(rig, player, Poke, frail);
        rig.Get(frail).Dead.ShouldBeTrue();
        Restored(rig, player).ShouldBe([15]);   // 5 + level * 5
    }

    [Fact]
    public void Compound_Interest_each_tick_of_a_status_it_applied_stacks_its_magic_attack()
    {
        var rig = Rig();
        var player = Player(rig, new GridCell(2, 2), ("skill.t_compound_interest", 1));
        var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
        rig.Ticks();
        var matk = rig.Get(player).Stats!.Get(DerivedStats.Matk);

        Cast(rig, player, "skill.t_ignite", dummy);
        rig.Ticks(12);

        Stacks(rig, player, Interest).ShouldBe(3);   // three ticks of burn
        rig.Get(player).Stats!.Get(DerivedStats.Matk).ShouldBe(matk + 12);
    }

    [Fact]
    public void Stack_Overflow_four_casts_stack_and_the_fifth_is_a_blue_screen()
    {
        var rig = Rig();
        var player = Player(rig, new GridCell(2, 2), ("skill.t_stack_overflow", 1), ("skill.t_cantrip", 1));
        rig.Ticks();
        var matk = rig.Get(player).Stats!.Get(DerivedStats.Matk);

        for (var cast = 1; cast <= 4; cast++)
        {
            Cast(rig, player, "skill.t_cantrip");
            Stacks(rig, player, Overflow).ShouldBe(cast);
            rig.Get(player).CannotUseSkills.ShouldBeFalse();
        }
        rig.Get(player).Stats!.Get(DerivedStats.Matk).ShouldBe(matk * 1.2, 1e-9);

        Cast(rig, player, "skill.t_cantrip");   // the fifth

        Stacks(rig, player, Overflow).ShouldBe(0);
        Stacks(rig, player, BlueScreen).ShouldBe(1);
        rig.Get(player).CannotUseSkills.ShouldBeTrue();
        rig.Get(player).Stats!.Get(DerivedStats.Matk).ShouldBe(matk, 1e-9);
        var applied = rig.TimedOf<StatusApplied>().Single(s => s.Event.StatusId == BlueScreen);
        applied.Event.EndsAtMs.ShouldBe(applied.Tick * TickRate.IntervalMs + 1500);

        rig.TickUntil(() => !rig.Get(player).CannotUseSkills, 20, "the blue screen ends");
        Cast(rig, player, "skill.t_cantrip");   // and the count starts over
        Stacks(rig, player, Overflow).ShouldBe(1);
    }

    [Fact]
    public void Root_Cause_Analysis_an_interrupt_stacks_crit_damage_too()
    {
        var rig = Rig();
        var player = Player(rig, new GridCell(2, 2), ("skill.t_root_cause", 1));
        var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
        rig.Ticks();

        rig.Instance.Events.Publish(new SkillInterrupted(player, dummy, Jab));
        rig.Ticks(3);
        rig.Instance.Events.Publish(new SkillInterrupted(player, dummy, Jab));
        rig.Ticks(3);

        Stacks(rig, player, Insight).ShouldBe(2);
        rig.Get(player).Stats!.Get(DerivedStats.CritDamage).ShouldBe(10);
    }

    [Fact]
    public void Zero_Variance_the_partys_skills_cost_nothing_when_the_chance_wins()
    {
        var roster = new PartyRoster();
        var rig = Rig(parties: roster, auras: true);
        var owner = Player(rig, new GridCell(2, 2), ("skill.t_zero_variance", 10));   // level 10: the chance is exactly 1
        var member = Player(rig, new GridCell(4, 2), (Jab, 1));
        var dummy = rig.AddMonster(Dummy, new GridCell(6, 2));
        rig.Ticks();
        roster.Set(new PartyView(1, owner, [owner, member]));
        Drain(rig, owner, member);

        // T-1007: the passive is an aura. It holds the status on the party near its owner, at the level it is learned at; nobody has to cast.
        rig.TickUntil(() => Stacks(rig, member, ZeroVarianceBuff) == 1, 20, "the aura covers the member");
        Stacks(rig, owner, ZeroVarianceBuff).ShouldBe(1);
        rig.Get(member).Statuses!.Find(ZeroVarianceBuff)!.Level.ShouldBe(10);
        rig.Of<StatusApplied>().ShouldAllBe(s => s.Caster == owner);

        rig.Send(new UseSkill(member, Jab, 0, dummy, null));   // 10 SP
        rig.Ticks(1);
        rig.Get(member).Vitals!.Sp.ShouldBe(40);
        rig.Ticks(4);
        rig.Get(member).Vitals!.Sp.ShouldBe(50);   // refunded: event_sp_cost
        rig.Of<SkillUsed>().Single(u => u.Caster == member).SpCost.ShouldBe(10);
        Restored(rig, member).ShouldBe([10]);
    }

    [Fact]
    public void Critical_Path_cuts_the_partys_cooldowns_and_cast_times_by_a_quarter()
    {
        var rig = Rig();
        var caster = Player(rig, new GridCell(2, 2));
        var ally = Player(rig, new GridCell(4, 2), (Jab, 1), ("skill.t_slow_bolt", 1));
        var dummy = rig.AddMonster(Dummy, new GridCell(6, 2));
        rig.Ticks();
        var castMod = rig.Get(ally).Stats!.Get(DerivedStats.CastTimeMod);

        Cast(rig, caster, "skill.t_critical_path");
        Stacks(rig, ally, CriticalPathBuff).ShouldBe(1);
        rig.Get(ally).Stats!.Get(DerivedStats.CooldownMod).ShouldBe(-25);

        rig.Send(new UseSkill(ally, Jab, 0, dummy, null));
        rig.Ticks(2);
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(ally, Jab, 3750));
        rig.Send(new UseSkill(ally, "skill.t_slow_bolt", 0, dummy, null));
        rig.Ticks(2);
        rig.Of<SkillCastStarted>().Single().CastMs.ShouldBe((int)Math.Floor(2000 * castMod * 0.75 + 1e-9));
    }

    [Fact]
    public void UAT_a_linked_members_hit_echoes_fifteen_percent_as_a_fixed_amount()
    {
        var rig = Rig();
        var caster = Player(rig, new GridCell(2, 2));
        var ally = Player(rig, new GridCell(4, 2));
        var armoured = rig.AddMonster(TestCombat.Monster("monster.g_dummy", maxHp: 1_000_000, aspd: 0.001, def: 500), new GridCell(6, 2));
        rig.Ticks();
        rig.Get(armoured).Stats!.Modifiers.Add("test", DerivedStats.DamageTaken, ModifierOp.Flat, 100);   // a fixed amount ignores it

        Cast(rig, caster, "skill.t_uat");
        Cast(rig, ally, Poke, armoured);

        var hit = rig.Of<DamageDealt>().Single(d => d.Result == HitResults.Hit);
        var echo = rig.Of<DamageDealt>().Single(d => d.Result == HitResults.Status);
        hit.Amount.ShouldBeGreaterThan(20);
        echo.ShouldBe(new DamageDealt(ally, armoured, (int)Math.Floor(hit.Amount * 0.15 + 1e-9), HitResults.Status, hit.HpLeft - (int)Math.Floor(hit.Amount * 0.15 + 1e-9)));
    }

    [Fact]
    public void Milestone_Bonus_a_boss_phase_restores_eight_percent_of_the_partys_hp_and_sp()
    {
        var roster = new PartyRoster();
        var rig = Rig(parties: roster);
        var owner = Player(rig, new GridCell(2, 2), ("skill.t_milestone_bonus", 1));
        var member = Player(rig, new GridCell(4, 2));
        var boss = rig.AddMonster(Dummy, new GridCell(6, 2));
        rig.Ticks();
        roster.Set(new PartyView(1, owner, [owner, member]));
        Drain(rig, owner, member);

        rig.Triggers.BossPhaseChanged(boss);
        rig.Ticks(2);

        foreach (var id in new[] { owner, member })
        {
            rig.Hp(id).ShouldBe(580);                    // 8% of 1000
            rig.Get(id).Vitals!.Sp.ShouldBe(66);         // 8% of 200
        }
        rig.Of<TriggerFired>().Single().Other.ShouldBe(boss);
    }

    [Fact]
    public void Thick_Skin_raises_max_hp_and_stacks_defence_each_time_it_is_hurt()
    {
        var rig = Rig();
        var plain = Player(rig, new GridCell(2, 4));
        var player = Player(rig, new GridCell(2, 2), ("skill.t_thick_skin", 2));
        var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
        rig.Ticks();
        var sheet = TestCombat.PlayerSheet(hpRegen: 0);
        var learned = TestCombat.PlayerSheet(hpRegen: 0);
        Game.Shared.Skills.SkillRules.ApplyPassive(learned, Db.Skills.Get("skill.t_thick_skin"), 2, new Game.Shared.Formulas.FormulaContext());
        learned.Get(DerivedStats.MaxHp).ShouldBe(sheet.Get(DerivedStats.MaxHp) * 1.1, 1e-9);   // + level * 5 percent
        var def = rig.Get(player).Stats!.Get(DerivedStats.Def);

        for (var hit = 1; hit <= 6; hit++)
        {
            Cast(rig, dummy, Poke, player);
            Stacks(rig, player, ThickSkinStack).ShouldBe(Math.Min(hit, 5));
        }

        rig.Get(player).Stats!.Get(DerivedStats.Def).ShouldBe(def + 15);
        Stacks(rig, plain, ThickSkinStack).ShouldBe(0);
    }

    // ---- reduce_cooldown ----

    [Fact]
    public void Reduce_cooldown_shortens_running_cooldowns_never_below_zero_and_tells_the_owner()
    {
        var rig = Rig();
        var player = Player(rig, new GridCell(2, 2), (Jab, 1));
        var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
        rig.Ticks();
        rig.Send(new UseSkill(player, Jab, 0, dummy, null));
        rig.Ticks(2);
        var before = rig.Combat.CooldownLeftMs(player, Jab);
        before.ShouldBe(4900);

        Cast(rig, player, "skill.t_refresh");   // 50 percent of what is left, every skill
        var half = rig.TimedOf<SkillCooldownStarted>().Last();
        half.Event.SkillId.ShouldBe(Jab);
        rig.Combat.CooldownLeftMs(player, Jab).ShouldBe(half.Event.Ms - (int)(rig.Instance.TickNumber - 1 - half.Tick) * TickRate.IntervalMs);
        half.Event.Ms.ShouldBe((5000 - (int)(half.Tick - 1) * TickRate.IntervalMs) / 2);

        Cast(rig, dummy, "skill.t_hurry", player);   // another's effect: 10 percent, then 1000 ms
        var hurried = rig.Of<SkillCooldownStarted>().Last();
        hurried.Ms.ShouldBeLessThan(half.Event.Ms - 1000);

        Cast(rig, player, "skill.t_refresh_jab");   // far more than is left, on this one skill
        rig.Of<SkillCooldownStarted>().Last().ShouldBe(new SkillCooldownStarted(player, Jab, 1));   // a client ignores 0: "ready" is told as 1 ms
        rig.Combat.CooldownLeftMs(player, Jab).ShouldBe(0);
        var told = rig.Of<SkillCooldownStarted>().Count;

        Cast(rig, player, "skill.t_refresh");   // nothing is running: nothing changes, nothing is told, nothing is banked
        rig.Of<SkillCooldownStarted>().Count.ShouldBe(told);
        rig.Send(new UseSkill(player, Jab, 0, dummy, null));
        rig.Ticks(2);
        rig.Of<SkillCooldownStarted>().Last().ShouldBe(new SkillCooldownStarted(player, Jab, 5000));
    }

    [Fact]
    public void Reduce_cooldown_does_nothing_to_a_monster()
    {
        var rig = Rig();
        var player = Player(rig, new GridCell(2, 2));
        var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
        rig.Ticks();

        Cast(rig, player, "skill.t_hurry", dummy);

        rig.Of<SkillUsed>().Count.ShouldBe(1);
        rig.Of<SkillCooldownStarted>().ShouldBeEmpty();
        rig.Log.Lines.ShouldNotContain(l => l.StartsWith("ERROR", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(4000, 0, 50, 2000)]
    [InlineData(4000, 1500, 0, 2500)]
    [InlineData(4000, 500, 25, 2500)]     // the percent first, then the milliseconds
    [InlineData(4000, 9000, 0, 0)]
    [InlineData(4000, 0, 100, 0)]
    [InlineData(4000, 0, 250, 0)]         // clamped to the whole
    [InlineData(4000, 0, 0, -1)]          // nothing to take
    [InlineData(4000, -50, -10, -1)]      // never longer
    [InlineData(999, 0, 50, 499)]         // floored
    public void Skill_cooldowns_reduce(int running, long ms, double percent, long expected)
    {
        var cooldowns = new Game.Shared.Skills.SkillCooldowns();
        cooldowns.Advance(10_000);
        cooldowns.Start("skill.a", running);
        cooldowns.Start("skill.b", 700);

        cooldowns.Reduce("skill.a", ms, percent).ShouldBe(expected);

        cooldowns.LeftMs("skill.a").ShouldBe(expected < 0 ? running : expected);
        cooldowns.IsReady("skill.a").ShouldBe(expected == 0);
        cooldowns.LeftMs("skill.b").ShouldBe(700);
        cooldowns.Reduce("skill.none", 100, 50).ShouldBe(-1);
        var ids = new List<string> { "stale" };
        cooldowns.RunningIds(ids);
        ids.ShouldBe(expected == 0 ? ["skill.b"] : ["skill.a", "skill.b"]);
    }

    // ---- cooldown_mod and sp_cost_mod ----

    [Theory]
    [InlineData(0, 0, 10, 5000)]            // neutral: the skill's own numbers
    [InlineData(-25, -50, 5, 3750)]
    [InlineData(50, 100, 20, 7500)]
    [InlineData(-500, -500, 2, 1000)]       // the sample bounds: never below a fifth (skills.*_mod_min: -80)
    [InlineData(9000, 9000, 50, 25000)]     // nor above five times (skills.*_mod_max: 400)
    public void A_cast_pays_the_sp_cost_and_starts_the_cooldown_with_the_casters_stats(double cooldownMod, double spCostMod, int paid, int cooldownMs)
    {
        var rig = Rig();
        var player = Player(rig, new GridCell(2, 2), (Jab, 1));
        var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
        rig.Ticks();
        rig.Content.Balance.Skills.ShouldBe(new SkillBalanceDef { CooldownModMin = -80, CooldownModMax = 400, SpCostModMin = -80, SpCostModMax = 400 });
        var sheet = rig.Get(player).Stats!;
        sheet.Modifiers.Add("test", DerivedStats.CooldownMod, ModifierOp.Flat, cooldownMod);
        sheet.Modifiers.Add("test", DerivedStats.SpCostMod, ModifierOp.Flat, spCostMod);
        rig.Get(player).Vitals!.Sp = 100;

        rig.Send(new UseSkill(player, Jab, 0, dummy, null));
        rig.Ticks(2);

        rig.Get(player).Vitals!.Sp.ShouldBe(100 - paid);
        rig.Of<SkillCooldownStarted>().Single().ShouldBe(new SkillCooldownStarted(player, Jab, cooldownMs));
        rig.Of<SkillUsed>().Single().SpCost.ShouldBe(paid);
    }

    [Fact]
    public void A_skill_the_caster_cannot_pay_at_its_modified_cost_is_refused()
    {
        var rig = Rig();
        var player = Player(rig, new GridCell(2, 2), (Jab, 1));
        var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
        rig.Ticks();
        rig.Get(player).Stats!.Modifiers.Add("test", DerivedStats.SpCostMod, ModifierOp.Flat, 100);   // 20 SP now
        rig.Get(player).Vitals!.Sp = 15;

        rig.Send(new UseSkill(player, Jab, 0, dummy, null));
        rig.Ticks(2);

        rig.Of<SkillRefused>().Single().Reason.ShouldBe(SkillReasons.NotEnoughSp);
    }

    // ---- the event's numbers ----

    [Fact]
    public void A_triggers_effects_see_the_damage_and_the_sp_cost_of_their_event()
    {
        var rig = Rig();
        var player = Player(rig, new GridCell(2, 2), ("skill.t_meter", 1), (Jab, 1));
        var dummy = rig.AddMonster(Dummy, new GridCell(5, 2));
        rig.Ticks();
        Drain(rig, player);

        rig.Send(new UseSkill(player, Jab, 0, dummy, null));
        rig.Ticks(5);

        var hit = rig.Of<DamageDealt>().Single();
        Restored(rig, player).ShouldBe([(int)Math.Floor(hit.Amount * 0.1 + 1e-9)]);                 // event_amount, on hit
        rig.Of<HpRestored>().Single().Amount.ShouldBe(10);                                          // event_sp_cost, on skill_used
        rig.Of<TriggerFired>().Select(f => (f.Index, f.EventAmount, f.EventSpCost)).ShouldBe([(0, hit.Amount, 0), (1, 0, 10)]);
    }

    // ---- cost: an entity without triggers ----

    [Fact]
    public void An_event_between_entities_without_triggers_allocates_nothing_in_the_trigger_system()
    {
        var system = new TriggerSystem(Effects, new TriggerBalanceDef(), new InMemoryProgressionStore());
        var world = new GameWorld([TestCombat.Open(8, 8)], new SystemPipeline().Add(() => system), 1, new ManualClock(), new ListLog());
        var instance = world.Instances.Single();
        var a = world.Spawn(EntityKind.Player, instance.MapId, new GridCell(1, 1), Directions.S, e => e.Stats = Sheet());
        var b = world.Spawn(EntityKind.Monster, instance.MapId, new GridCell(2, 1), Directions.S, e => e.Stats = Sheet());
        instance.Tick();
        instance.Tick();
        instance.TryGetEntity(a, out var player).ShouldBeTrue();
        player.Triggers.ShouldBeNull();
        IGameEvent[] events =
        [
            new DamageDealt(a, b, 12, HitResults.Crit, 88, Weakness: true), new DamageDealt(b, a, 7, HitResults.Status, 93), new EntityDied(b, a, EntityKind.Monster, null, new GridCell(2, 1)),
            new SkillUsed(a, Jab, 1, b, null, 10), new SkillInterrupted(a, b, Jab),
        ];
        var bus = instance.Events;

        var bytes = AllocationProbe.MinAllocatedBytes(() =>
        {
            for (var round = 0; round < 50; round++)
            {
                foreach (var e in events) bus.Publish(e);
                bus.Dispatch();
            }
        });

        bytes.ShouldBe(0);
        system.Pending.ShouldBe(0);
        system.Fired.ShouldBe(0);
    }
}
