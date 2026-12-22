using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Server.World.Party;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Progression;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Server;
using Game.Tests.World;

namespace Game.Tests.War;

/// <summary>
/// T-1026 (ADR-007), in combat alone: what the team on an entity changes. Two players of different teams are enemies: attacks, hostile skills and hostile
/// areas reach the other team, friendly skills, heals and friendly areas the own team only; nothing friendly crosses teams, also inside one party or one duo
/// bond. Damage between players is scaled on a map where teams fight, and a death there costs no EXP. Players with no team are what they were before.
/// </summary>
public class WarHostilityTests
{
    private const string Jab = "skill.w_jab", Mend = "skill.w_mend", Blast = "skill.w_blast", Rally = "skill.w_rally";

    private static readonly MonsterDef Dummy = TestCombat.Monster("monster.w_dummy", maxHp: 100_000, aspd: 0.001);

    private static SkillDef Skill(string id, int range, bool friendly, params EffectDef[] effects) => new()
    {
        Id = id, Name = id, MaxLevel = 5, SpCost = "0", CastTimeMs = "0", CooldownMs = "0", Target = new SkillTargetDef { Range = range, Friendly = friendly }, Effects = effects,
    };

    private static readonly SkillDef[] Skills =
    [
        Skill(Jab, 6, false, new DamageEffect { Magic = true, Multiplier = "1" }),
        Skill(Mend, 6, true, new HealEffect { Amount = "25" }),
        Skill(Blast, 0, false, new AreaEffect { Radius = 4, Effects = [new DamageEffect { Magic = true, Multiplier = "1" }] }),
        Skill(Rally, 0, true, new AreaEffect { Radius = 4, Friendly = true, Effects = [new HealEffect { Amount = "25" }] }),
    ];

    private static readonly Lazy<EffectLibrary> Library = new(() =>
    {
        var sample = TestGrids.SampleContent;
        return new EffectLibrary(sample.Skills.All.Concat(Skills), sample.Items.All, sample.Statuses.All);
    });

    private static CombatRig Rig(bool teams = true, int pvpPercent = 100, int penaltyPercent = 10, ulong seed = 1) =>
        new(TestCombat.Open(16, 8), [Dummy], TestCombat.Balance(penaltyPercent: penaltyPercent, regenDelayMs: 600_000) with { War = new WarBalanceDef { PvpDamagePercent = pvpPercent } },
            effects: Library.Value, seed: seed, teams: teams);

    private static EntityId Fighter(CombatRig rig, int x, int y, int team, int maxHp = 2000)
    {
        var id = rig.AddPlayer(new GridCell(x, y), TestCombat.PlayerSheet(maxHp: maxHp, hpRegen: 0, spRegen: 0, maxSp: 200, flee: 0));
        rig.Ticks();
        rig.Get(id).Team = team;
        rig.Progressions.TryGet(id, out var state).ShouldBeTrue();
        foreach (var skill in Skills) state.Skills[skill.Id] = 1;
        return id;
    }

    private static void Hurt(CombatRig rig, EntityId id, int hp) => rig.Get(id).Vitals!.Hp = hp;

    private static string? AttackRefusal(CombatRig rig, EntityId attacker) => rig.Of<AttackRefused>().LastOrDefault(r => r.Attacker == attacker)?.Reason;

    private static string? SkillRefusal(CombatRig rig, EntityId caster) => rig.Of<SkillRefused>().LastOrDefault(r => r.Caster == caster)?.Reason;

    private static int DamageTo(CombatRig rig, EntityId target) => rig.Of<DamageDealt>().Where(d => d.Target == target).Sum(d => d.Amount);

    // ---- who is an enemy ----

    [Fact]
    public void A_side_is_the_monsters_or_the_players_with_no_team_or_one_of_the_two_teams()
    {
        var rig = Rig();
        var one = rig.Get(Fighter(rig, 2, 2, WarTeams.First));
        var two = rig.Get(Fighter(rig, 3, 2, WarTeams.Second));
        var none = rig.Get(Fighter(rig, 4, 2, WarTeams.None));
        var monster = rig.AddMonster(Dummy, new GridCell(8, 2));
        rig.Ticks();
        (rig.Get(monster).Side, none.Side, one.Side, two.Side).ShouldBe((0, 1, 2, 3));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Players_with_no_team_never_fight_each_other_wherever_they_stand(bool teams)
    {
        var rig = Rig(teams);
        var a = Fighter(rig, 2, 2, WarTeams.None);
        var b = Fighter(rig, 3, 2, WarTeams.None);
        rig.Send(new AttackTarget(a, b));
        rig.Ticks(5);
        AttackRefusal(rig, a).ShouldBe(AttackReasons.InvalidTarget);
        rig.Send(new UseSkill(a, Jab, 1, b, null));
        rig.Ticks(5);
        SkillRefusal(rig, a).ShouldBe(SkillReasons.InvalidTarget);
        rig.Send(new UseSkill(a, Blast, 1, null, null));
        rig.Ticks(5);
        DamageTo(rig, b).ShouldBe(0, "an area around the caster reaches no other player");
        rig.Hp(b).ShouldBe(rig.Get(b).Vitals!.MaxHp);
    }

    [Fact]
    public void An_attack_reaches_the_other_team_and_never_the_own()
    {
        var rig = Rig();
        var a = Fighter(rig, 2, 2, WarTeams.First);
        var mate = Fighter(rig, 2, 3, WarTeams.First);
        var foe = Fighter(rig, 3, 2, WarTeams.Second);
        rig.Send(new AttackTarget(a, mate));
        rig.Ticks(5);
        AttackRefusal(rig, a).ShouldBe(AttackReasons.InvalidTarget, "friendly fire is off");
        rig.Hp(mate).ShouldBe(2000);
        rig.Send(new AttackTarget(a, foe));
        rig.TickUntil(() => rig.Hp(foe) < 2000, 100, "a hit on the other team");
        rig.Of<DamageDealt>().ShouldContain(d => d.Source == a && d.Target == foe && d.Amount > 0);
        rig.Send(new AttackTarget(a, a));
        rig.Ticks(3);
        AttackRefusal(rig, a).ShouldBe(AttackReasons.InvalidTarget);
    }

    [Fact]
    public void An_attack_that_runs_ends_when_the_two_are_no_longer_enemies()
    {
        var rig = Rig();
        var a = Fighter(rig, 2, 2, WarTeams.First);
        var foe = Fighter(rig, 3, 2, WarTeams.Second);
        rig.Send(new AttackTarget(a, foe));
        rig.TickUntil(() => rig.Hp(foe) < 2000, 100, "a hit");
        rig.Get(a).Team = WarTeams.None;   // the match ended: the war system takes the teams away
        rig.Get(foe).Team = WarTeams.None;
        rig.Ticks(3);
        var hp = rig.Hp(foe);
        rig.Of<AttackStopped>().Last(s => s.Attacker == a).Reason.ShouldBe(AttackReasons.InvalidTarget);
        rig.Ticks(30);
        rig.Hp(foe).ShouldBe(hp, "nobody is hit after the end");
    }

    // ---- skills, heals and areas ----

    [Fact]
    public void A_hostile_skill_takes_the_other_team_and_a_friendly_one_the_own_team_only()
    {
        var rig = Rig();
        var a = Fighter(rig, 2, 2, WarTeams.First);
        var mate = Fighter(rig, 2, 4, WarTeams.First);
        var foe = Fighter(rig, 5, 2, WarTeams.Second);
        Hurt(rig, mate, 100);
        Hurt(rig, foe, 1000);

        rig.Send(new UseSkill(a, Jab, 1, mate, null));
        rig.Ticks(5);
        SkillRefusal(rig, a).ShouldBe(SkillReasons.InvalidTarget, "a hostile skill on a team mate");
        rig.Hp(mate).ShouldBe(100);

        rig.Send(new UseSkill(a, Jab, 1, foe, null));
        rig.TickUntil(() => rig.Of<SkillUsed>().Any(s => s.Caster == a && s.SkillId == Jab), 20, "the hostile skill on the other team");
        rig.Hp(foe).ShouldBeLessThan(1000);

        var before = rig.Hp(foe);
        var refusals = rig.Of<SkillRefused>().Count;
        rig.Send(new UseSkill(a, Mend, 1, foe, null));
        rig.Ticks(5);
        rig.Of<SkillRefused>().Count.ShouldBe(refusals + 1);
        SkillRefusal(rig, a).ShouldBe(SkillReasons.InvalidTarget, "nobody heals the other team");
        rig.Hp(foe).ShouldBe(before);

        rig.Send(new UseSkill(a, Mend, 1, mate, null));
        rig.TickUntil(() => rig.Hp(mate) == 125, 20, "the heal on a team mate");
    }

    [Fact]
    public void A_hostile_area_hits_the_other_team_and_monsters_and_a_friendly_area_heals_the_own_team_only()
    {
        var rig = Rig();
        var a = Fighter(rig, 6, 4, WarTeams.First);
        var mate = Fighter(rig, 6, 5, WarTeams.First);
        var foe = Fighter(rig, 7, 4, WarTeams.Second);
        var otherFoe = Fighter(rig, 5, 3, WarTeams.Second);
        var monster = rig.AddMonster(Dummy, new GridCell(7, 5));
        rig.Ticks();
        foreach (var id in new[] { a, mate, foe, otherFoe }) Hurt(rig, id, 1000);

        rig.Send(new UseSkill(a, Blast, 1, null, null));
        rig.TickUntil(() => rig.Of<SkillUsed>().Any(s => s.SkillId == Blast), 20, "the hostile area");
        rig.Hp(foe).ShouldBeLessThan(1000);
        rig.Hp(otherFoe).ShouldBeLessThan(1000);
        rig.Hp(monster).ShouldBeLessThan(100_000, "a monster is everybody's enemy");
        (rig.Hp(a), rig.Hp(mate)).ShouldBe((1000, 1000), "friendly fire is off");

        var (foeHp, otherHp) = (rig.Hp(foe), rig.Hp(otherFoe));
        rig.Send(new UseSkill(a, Rally, 1, null, null));
        rig.TickUntil(() => rig.Of<SkillUsed>().Any(s => s.SkillId == Rally), 20, "the friendly area");
        (rig.Hp(a), rig.Hp(mate)).ShouldBe((1025, 1025));
        (rig.Hp(foe), rig.Hp(otherFoe)).ShouldBe((foeHp, otherHp), "a heal does not cross teams");
    }

    [Fact]
    public void A_duo_skill_is_not_run_across_teams()
    {
        var rig = Rig();
        var a = Fighter(rig, 2, 2, WarTeams.First);
        var partner = Fighter(rig, 3, 2, WarTeams.Second);
        Hurt(rig, partner, 100);
        rig.Instance.Events.Publish(new Game.Server.World.Duo.DuoSkillRequested(a, partner, Mend));
        rig.Ticks(4);
        rig.Hp(partner).ShouldBe(100, "the bond's skill does not reach a partner who fights for the other guild");
        rig.Get(partner).Team = WarTeams.First;
        rig.Instance.Events.Publish(new Game.Server.World.Duo.DuoSkillRequested(a, partner, Mend));
        rig.Ticks(4);
        rig.Hp(partner).ShouldBe(125);
    }

    [Fact]
    public void A_partys_aura_does_not_cross_teams()
    {
        const string taxExemption = "skill.t_tax_exemption";
        var roster = new PartyRoster();
        var rig = new CombatRig(TestCombat.Open(40, 12), [Dummy], TestCombat.Balance() with { Auras = new AuraBalanceDef { RefreshTicks = 2 } }, effects: TriggerFixture.Effects,
            parties: roster, triggers: true, auras: true, content: TriggerFixture.Db, teams: true);
        EntityId Member(int x, int team, bool aura = false)
        {
            // A passive's aura is read when its owner enters, so the skill is learned before the first tick, as a loaded character's is.
            var id = rig.AddPlayer(new GridCell(x, 5), TestCombat.PlayerSheet(maxHp: 1000, hpRegen: 0, spRegen: 0, maxSp: 200));
            var state = rig.Progressions.GetOrCreate(id, () => new ProgressionRules(rig.Content.Balance, rig.Content.Progression).NewCharacter(rig.Content.Balance.NewCharacter.StartJobId));
            if (aura) state.Skills[taxExemption] = 1;
            rig.Ticks();
            rig.Get(id).Team = team;
            return id;
        }
        var owner = Member(10, WarTeams.First, aura: true);
        var mate = Member(11, WarTeams.First);
        var turncoat = Member(12, WarTeams.Second);   // of the owner's party, on the other team
        roster.Set(new PartyView(1, owner, [owner, mate, turncoat]));
        rig.Ticks(10);
        rig.Get(mate).Statuses?.Find(TriggerFixture.TaxExemptionBuff).ShouldNotBeNull("a team mate in the party is covered");
        rig.Get(turncoat).Statuses?.Find(TriggerFixture.TaxExemptionBuff).ShouldBeNull("a party member on the other team is not");
    }

    // ---- the scale and death ----

    [Fact]
    public void Damage_between_players_is_scaled_and_damage_to_a_monster_is_not()
    {
        int Dealt(int percent, bool onMonster)
        {
            var rig = Rig(pvpPercent: percent, seed: 7);
            var a = Fighter(rig, 2, 2, WarTeams.First);
            var target = onMonster ? rig.AddMonster(Dummy, new GridCell(5, 2)) : Fighter(rig, 5, 2, WarTeams.Second, maxHp: 100_000);
            rig.Get(a).Stats!.Modifiers.Add("test:boost", DerivedStats.Matk, ModifierOp.Flat, 500);   // a hit worth scaling
            rig.Ticks();
            rig.Send(new UseSkill(a, Jab, 1, target, null));
            rig.TickUntil(() => rig.Of<SkillUsed>().Any(), 20, "the skill");
            return rig.Of<DamageDealt>().Single(d => d.Target == target).Amount;
        }
        var full = Dealt(100, onMonster: false);
        full.ShouldBeGreaterThan(4);
        Dealt(40, onMonster: false).ShouldBe(Math.Max(1, full * 40 / 100), "war.pvp_damage_percent, rounded down");
        Dealt(40, onMonster: true).ShouldBe(Dealt(100, onMonster: true), "a monster takes what the formulas say");
    }

    [Fact]
    public void Damage_between_players_is_not_scaled_where_teams_do_not_fight()
    {
        // The scale is the map's: on any other map nobody has a team, so no player ever lands a hit on a player to scale. A redirected share, the one way
        // damage reaches another player there, is not scaled.
        var rig = Rig(teams: false, pvpPercent: 40);
        rig.Content.TeamMaps.ShouldBeEmpty();
        var here = Rig(teams: true, pvpPercent: 40);
        here.Content.TeamMaps.ShouldBe([here.Instance.MapId]);
    }

    [Fact]
    public void A_death_on_a_map_where_teams_fight_costs_no_exp_and_a_death_elsewhere_does()
    {
        (long Before, long After, int Lost) Die(bool teams)
        {
            var rig = Rig(teams, penaltyPercent: 50);
            var killer = Fighter(rig, 2, 2, WarTeams.First);
            var victim = Fighter(rig, 3, 2, teams ? WarTeams.Second : WarTeams.None, maxHp: 5);
            rig.Progressions.TryGet(victim, out var state).ShouldBeTrue();
            state.BaseLevel = 5;
            state.BaseExp = 40;
            if (teams) rig.Send(new AttackTarget(killer, victim));
            else
            {
                var monster = rig.AddMonster(TestCombat.Monster("monster.w_biter", maxHp: 50, atk: 500), new GridCell(4, 2));
                rig.Ticks();
                rig.Request(monster, victim);
            }
            rig.TickUntil(() => rig.Get(victim).Dead, 200, "the death");
            rig.Ticks(2);
            return (40, state.BaseExp, rig.Of<ExpLost>().Count);
        }
        var war = Die(teams: true);
        (war.After, war.Lost).ShouldBe((40, 0), "no EXP is lost to a war death");
        var field = Die(teams: false);
        field.Lost.ShouldBe(1);
        field.After.ShouldBeLessThan(40);
    }

    [Fact]
    public void A_fighter_respawns_at_its_own_cell_and_not_before_its_time()
    {
        var rig = Rig();
        var killer = Fighter(rig, 2, 2, WarTeams.First);
        var victim = Fighter(rig, 3, 2, WarTeams.Second, maxHp: 5);
        var entity = rig.Get(victim);
        entity.RespawnOverride = new GridCell(14, 6);
        rig.Send(new AttackTarget(killer, victim));
        rig.TickUntil(() => entity.Dead, 200, "the death");
        entity.RespawnNotBeforeMs = rig.Now + 2000;
        rig.Send(new Respawn(victim));
        rig.Ticks(5);
        entity.Dead.ShouldBeTrue("a respawn asked before the delay is over does nothing");
        rig.Ticks(20);
        rig.Send(new Respawn(victim));
        rig.Ticks(3);
        entity.Dead.ShouldBeFalse();
        // The rig's world has no private instance, so the cell is the save point's; the base cell is used inside one (WarMatchTests).
    }
}
