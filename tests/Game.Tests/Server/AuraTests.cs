using Game.Server.Events;
using Game.Server.World;
using Game.Server.World.Auras;
using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Server.World.Party;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Progression;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.World;
using static Game.Tests.Server.TriggerFixture;

namespace Game.Tests.Server;

/// <summary>
/// T-1007: auras on the server (the aura system working out who is covered, combat holding and ending the statuses through the one runner).
/// Everything runs on the YAML of <see cref="TriggerFixture"/>, which holds the aura parts of the three passives of the request ("BIR Tax
/// Exemption", "Compliance Aura", "Zero Variance": the last one runs in <see cref="TriggerTests"/>). The rigs refresh coverage every 2 ticks
/// unless a test says otherwise; a change is applied by combat one tick after the refresh that saw it.
/// </summary>
public class AuraTests
{
    private const string TaxExemption = "skill.t_tax_exemption";
    private const string Compliance = "skill.t_compliance_aura";
    private const string Spotlight = "skill.t_spotlight";
    private const string OtherMapId = "map.other";

    private static readonly MonsterDef Dummy = TestCombat.Monster("monster.g_dummy", maxHp: 1_000_000, aspd: 0.001);

    private static CombatRig Rig(PartyRoster? parties = null, AuraBalanceDef? auras = null, MapGrid? grid = null, MapGrid[]? moreMaps = null, ulong seed = 1) =>
        new(grid ?? TestCombat.Open(40, 12), [Dummy], TestCombat.Balance() with { Auras = auras ?? new AuraBalanceDef { RefreshTicks = 2 } }, effects: Effects,
            seed: seed, parties: parties, triggers: true, auras: true, content: Db, moreMaps: moreMaps);

    private static MapGrid OtherMap() => MapGrid.Create(new MapGridFile
    {
        MapId = OtherMapId, Width = 8, Height = 8, Cells = Convert.ToBase64String(Enumerable.Repeat(CellFlagBits.Walkable, 64).ToArray()), Spawns = [],
    });

    private static StatSheet Sheet() => TestCombat.PlayerSheet(maxHp: 1000, hpRegen: 0, spRegen: 0, maxSp: 200);

    /// <summary>A player that has learned <paramref name="skills"/> before it enters, as a loaded character has.</summary>
    private static EntityId Player(CombatRig rig, GridCell cell, params (string Skill, int Level)[] skills)
    {
        var id = rig.AddPlayer(cell, Sheet());
        var state = rig.Progressions.GetOrCreate(id, () => new ProgressionRules(rig.Content.Balance, rig.Content.Progression).NewCharacter(rig.Content.Balance.NewCharacter.StartJobId));
        foreach (var (skill, level) in skills) state.Skills[skill] = level;
        return id;
    }

    /// <summary>Long enough for a refresh (every 2 ticks) to see a change and for combat to apply it, with room to spare.</summary>
    private static void Settle(CombatRig rig) => rig.Ticks(6);

    private static void Move(CombatRig rig, EntityId id, int x, int y) => rig.Get(id).Cell = new GridCell(x, y);

    private static ActiveStatus? Status(CombatRig rig, EntityId id, string status) => rig.Get(id).Statuses?.Find(status);

    private static bool Has(CombatRig rig, EntityId id, string status) => Status(rig, id, status) is not null;

    private static double Stat(CombatRig rig, EntityId id, string stat) => rig.Get(id).Stats!.Get(stat);

    private static EffectActor Actor(CombatRig rig, EntityId id)
    {
        var e = rig.Get(id);
        return new EffectActor(id.Value, e.Stats!, e.Cell, e.Facing, e.Dead, e.OnPlayerSide);
    }

    /// <summary>Runs <paramref name="effects"/> through combat's runner with <paramref name="caster"/> as caster, on <paramref name="target"/>.</summary>
    private static void Run(CombatRig rig, EntityId caster, EntityId target, int level, params EffectDef[] effects) =>
        rig.Combat.Runner!.Run(CompiledEffect.CompileList(effects), Actor(rig, caster), target.Value, null, level);

    private static void Cast(CombatRig rig, EntityId caster, string skill, EntityId? target = null, int level = 1)
    {
        rig.Instance.Events.Publish(new SkillRequested(caster, skill, level, target, null, rig.Now));
        rig.Ticks(2);
        rig.Of<SkillRefused>().ShouldBeEmpty();
    }

    private static List<StatusRemoved> Ended(CombatRig rig, EntityId id, string status) =>
        rig.Of<StatusRemoved>().Where(s => s.Target == id && s.StatusId == status).ToList();

    private static List<StatusApplied> Applied(CombatRig rig, EntityId id, string status) =>
        rig.Of<StatusApplied>().Where(s => s.Target == id && s.StatusId == status).ToList();

    // ---- the fixture is content a server accepts ----

    [Fact]
    public void The_aura_parts_of_the_three_passives_are_valid_content()
    {
        Report.Errors.ShouldBeEmpty(string.Join("\n", Report.Issues));

        Effects.TryGetSkill(TaxExemption, out var tax).ShouldBeTrue();
        tax.Auras.Select(a => (a.Side, a.Radius, a.StatusId, a.OnlyDebuffed, a.FromStatus, a.Index)).ShouldBe([(AuraSide.Party, 6, TaxExemptionBuff, false, false, 0)]);
        Effects.TryGetSkill(Compliance, out var compliance).ShouldBeTrue();
        compliance.Auras.Select(a => (a.Side, a.Radius, a.StatusId, a.OnlyDebuffed)).ShouldBe([(AuraSide.Enemies, 5, NonCompliant, true)]);
        Effects.TryGetSkill("skill.t_zero_variance", out var variance).ShouldBeTrue();
        variance.Auras.Single().StatusId.ShouldBe(ZeroVarianceBuff);
        variance.Triggers.ShouldBeEmpty();   // the stand-in of T-1006 (the owner's own cast gave the status) is gone
        Effects.TryGetStatus(Menace, out var menace).ShouldBeTrue();
        menace.Auras.Select(a => (a.Side, a.FromStatus, a.Index)).ShouldBe([(AuraSide.Party, true, 0), (AuraSide.Enemies, true, 1)]);
        Effects.HasStatusAuras.ShouldBeTrue();
        EffectLibrary.Empty.HasStatusAuras.ShouldBeFalse();
    }

    [Fact]
    public void An_aura_never_reaches_the_client_bundle()
    {
        var json = System.Text.Encoding.UTF8.GetString(Game.Content.ClientExport.ClientBundleExporter.Export(Db).FileBytes);

        json.ShouldContain(TaxExemption);   // the passive is there, as a name and an icon
        json.ShouldNotContain("auras");
        json.ShouldNotContain("only_debuffed");
    }

    // ---- BIR Tax Exemption: a party aura ----

    [Fact]
    public void A_party_aura_holds_its_status_on_members_in_range_without_a_timer_and_ends_it_when_they_leave()
    {
        var roster = new PartyRoster();
        var rig = Rig(roster);
        var owner = Player(rig, new GridCell(2, 2), (TaxExemption, 3));
        var member = Player(rig, new GridCell(20, 2));
        rig.Ticks();
        roster.Set(new PartyView(1, owner, [owner, member]));
        var atk = Stat(rig, member, DerivedStats.Atk);
        Settle(rig);
        Has(rig, owner, TaxExemptionBuff).ShouldBeTrue();    // the bearer is covered by its own aura
        Has(rig, member, TaxExemptionBuff).ShouldBeFalse();  // 18 cells away

        Move(rig, member, 8, 2);   // 6 cells: the radius
        Settle(rig);

        var held = Status(rig, member, TaxExemptionBuff).ShouldNotBeNull();
        held.Held.ShouldBeTrue();
        held.EndsAtMs.ShouldBe(StatusSet.NoEnd);
        held.Source.Id.ShouldBe(owner.Value);   // the bearer is its applier
        held.Level.ShouldBe(3);                 // at the level the passive is learned at
        held.Stacks.ShouldBe(1);
        Stat(rig, member, DerivedStats.Atk).ShouldBe(atk + 12);   // level * 4
        Applied(rig, member, TaxExemptionBuff).ShouldBe([new StatusApplied(owner, member, TaxExemptionBuff, StatusChange.Applied, 1, long.MaxValue)]);
        rig.Get(member).StatusLook!.Icons.Single().Id.ShouldBe(TaxExemptionBuff);   // observers see it like any status

        // Standing there, nothing is applied again and nothing runs out: one event for as long as it is covered.
        var events = rig.Events.Count;
        rig.Ticks(100);
        rig.Events.Skip(events).Select(e => e.Event).ShouldNotContain(e => e is StatusApplied || e is StatusRemoved || e is StatusExpired || e is AuraCovered || e is AuraUncovered);
        Has(rig, member, TaxExemptionBuff).ShouldBeTrue();

        Move(rig, member, 9, 2);   // 7 cells
        Settle(rig);

        Has(rig, member, TaxExemptionBuff).ShouldBeFalse();
        Ended(rig, member, TaxExemptionBuff).ShouldBe([new StatusRemoved(member, TaxExemptionBuff, StatusEndReasons.AuraEnded)]);
        Stat(rig, member, DerivedStats.Atk).ShouldBe(atk);
        Has(rig, owner, TaxExemptionBuff).ShouldBeTrue();
        rig.Of<StatusExpired>().ShouldBeEmpty();
    }

    [Fact]
    public void A_bearer_without_a_party_covers_only_itself_and_a_party_is_read_as_it_is_now()
    {
        var roster = new PartyRoster();
        var rig = Rig(roster);
        var owner = Player(rig, new GridCell(2, 2), (TaxExemption, 1));
        var near = Player(rig, new GridCell(3, 2));
        var fallen = Player(rig, new GridCell(3, 3));
        rig.Ticks();
        rig.Get(fallen).Dead = true;
        Settle(rig);
        Has(rig, owner, TaxExemptionBuff).ShouldBeTrue();
        Has(rig, near, TaxExemptionBuff).ShouldBeFalse();   // in range, in no party

        roster.Set(new PartyView(1, owner, [owner, near, fallen]));   // joins
        Settle(rig);
        Has(rig, near, TaxExemptionBuff).ShouldBeTrue();
        Has(rig, fallen, TaxExemptionBuff).ShouldBeFalse();   // a dead member is not covered

        roster.Set(new PartyView(1, owner, [owner, fallen]));   // leaves (kicked)
        roster.Remove(near);
        Settle(rig);
        Has(rig, near, TaxExemptionBuff).ShouldBeFalse();
        Ended(rig, near, TaxExemptionBuff).Single().Reason.ShouldBe(StatusEndReasons.AuraEnded);
        Has(rig, owner, TaxExemptionBuff).ShouldBeTrue();
    }

    [Fact]
    public void A_bearer_that_dies_or_leaves_the_map_stops_covering_on_the_next_refresh()
    {
        var roster = new PartyRoster();
        var rig = Rig(roster, auras: new AuraBalanceDef { RefreshTicks = 50 }, moreMaps: [OtherMap()]);   // only an event can bring a refresh this soon
        var owner = Player(rig, new GridCell(2, 2), (TaxExemption, 2));
        var second = Player(rig, new GridCell(4, 4), (TaxExemption, 2));
        var member = Player(rig, new GridCell(3, 2));
        var monster = rig.AddMonster(Dummy, new GridCell(30, 10));
        rig.Ticks();
        roster.Set(new PartyView(1, owner, [owner, member]));
        rig.Ticks(52);
        Status(rig, member, TaxExemptionBuff)!.Source.Id.ShouldBe(owner.Value);

        rig.Get(owner).Vitals!.Hp = 1;
        Run(rig, monster, owner, 1, new DamageEffect { Amount = "50" });   // the bearer dies
        rig.Ticks(3);   // heard, refreshed, applied
        rig.Of<EntityDied>().Single().Entity.ShouldBe(owner);

        Has(rig, member, TaxExemptionBuff).ShouldBeFalse();
        Ended(rig, member, TaxExemptionBuff).Single().Reason.ShouldBe(StatusEndReasons.AuraEnded);
        Ended(rig, owner, TaxExemptionBuff).Single().Reason.ShouldBe(StatusEndReasons.Died);   // its own went with every status it had

        // The other bearer leaves the map: what it held here on its party goes too.
        roster.Set(new PartyView(2, second, [second, member]));
        rig.Ticks(52);
        Status(rig, member, TaxExemptionBuff)!.Source.Id.ShouldBe(second.Value);
        rig.World.Warp(second, OtherMapId, new GridCell(2, 2)).ShouldBeTrue();
        rig.Ticks(4);

        rig.Has(second).ShouldBeFalse();
        Has(rig, member, TaxExemptionBuff).ShouldBeFalse();
        Ended(rig, member, TaxExemptionBuff).Count.ShouldBe(2);
        rig.Auras.Bearers.ShouldBe(1);   // the dead one stays on the list (it still has the skill); the one that left is forgotten
        rig.Auras.Held.ShouldBe(0);
    }

    [Fact]
    public void A_covered_entity_that_leaves_the_map_is_forgotten_and_one_that_dies_loses_it_like_every_status()
    {
        var roster = new PartyRoster();
        var rig = Rig(roster, moreMaps: [OtherMap()]);
        var owner = Player(rig, new GridCell(2, 2), (TaxExemption, 1));
        var leaver = Player(rig, new GridCell(3, 2));
        var victim = Player(rig, new GridCell(2, 3));
        var monster = rig.AddMonster(Dummy, new GridCell(30, 10));
        rig.Ticks();
        roster.Set(new PartyView(1, owner, [owner, leaver, victim]));
        Settle(rig);
        rig.Auras.Held.ShouldBe(3);

        rig.World.Warp(leaver, OtherMapId, new GridCell(2, 2)).ShouldBeTrue();
        rig.Get(victim).Vitals!.Hp = 1;
        Run(rig, monster, victim, 1, new DamageEffect { Amount = "50" });
        Settle(rig);

        rig.Auras.Held.ShouldBe(1);   // the owner's own
        Ended(rig, victim, TaxExemptionBuff).Single().Reason.ShouldBe(StatusEndReasons.Died);
        rig.Of<AuraUncovered>().ShouldBeEmpty();   // nothing was left to end
    }

    [Fact]
    public void Learning_gives_the_aura_at_the_learned_level_a_new_level_takes_the_status_over_and_a_skill_reset_ends_it()
    {
        var roster = new PartyRoster();
        var rig = Rig(roster);
        var owner = Player(rig, new GridCell(2, 2));
        var member = Player(rig, new GridCell(4, 2));
        rig.Ticks();
        roster.Set(new PartyView(1, owner, [owner, member]));
        rig.Progressions.TryGet(owner, out var state).ShouldBeTrue();
        state.SkillPoints = 3;
        var atk = Stat(rig, member, DerivedStats.Atk);
        Settle(rig);
        rig.Get(owner).Auras.ShouldBeNull();
        rig.Auras.Bearers.ShouldBe(0);
        rig.Auras.Refreshes.ShouldBe(0);   // nobody has an aura: the system has done nothing at all

        rig.Send(new LearnSkill(owner, TaxExemption));
        Settle(rig);
        rig.Of<SkillLearnRefused>().ShouldBeEmpty();
        rig.Get(owner).Auras!.Levels.ShouldBe([1]);
        Stat(rig, member, DerivedStats.Atk).ShouldBe(atk + 4);

        rig.Send(new LearnSkill(owner, TaxExemption));   // level 2: the same status, at the new level, without ending in between
        Settle(rig);
        rig.Get(owner).Auras!.Levels.ShouldBe([2]);
        Status(rig, member, TaxExemptionBuff)!.Level.ShouldBe(2);
        Stat(rig, member, DerivedStats.Atk).ShouldBe(atk + 8);
        Applied(rig, member, TaxExemptionBuff).Select(s => s.Change).ShouldBe([StatusChange.Applied, StatusChange.Refreshed]);
        Ended(rig, member, TaxExemptionBuff).ShouldBeEmpty();

        Run(rig, owner, owner, 1, new ResetSkillsEffect());   // reset_skills, as a reset item runs it
        Settle(rig);
        rig.Of<SkillsReset>().Count.ShouldBe(1);
        rig.Get(owner).Auras.ShouldBeNull();
        Has(rig, member, TaxExemptionBuff).ShouldBeFalse();
        Has(rig, owner, TaxExemptionBuff).ShouldBeFalse();
        Ended(rig, member, TaxExemptionBuff).Single().Reason.ShouldBe(StatusEndReasons.AuraEnded);
        Stat(rig, member, DerivedStats.Atk).ShouldBe(atk);
        rig.Auras.Bearers.ShouldBe(0);
    }

    // ---- two bearers of one aura ----

    [Fact]
    public void Two_bearers_hold_the_status_once_the_higher_level_wins_and_the_other_takes_over_when_it_goes()
    {
        var roster = new PartyRoster();
        var rig = Rig(roster);
        var low = Player(rig, new GridCell(2, 2), (TaxExemption, 2));
        var high = Player(rig, new GridCell(4, 2), (TaxExemption, 4));
        var member = Player(rig, new GridCell(3, 2));
        rig.Ticks();
        roster.Set(new PartyView(1, low, [low, high, member]));
        var atk = Stat(rig, member, DerivedStats.Atk);
        Settle(rig);

        var held = Status(rig, member, TaxExemptionBuff).ShouldNotBeNull();
        held.Stacks.ShouldBe(1);                     // once, not twice
        held.Level.ShouldBe(4);                      // the higher level wins
        held.Source.Id.ShouldBe(high.Value);
        Stat(rig, member, DerivedStats.Atk).ShouldBe(atk + 16);
        Status(rig, low, TaxExemptionBuff)!.Level.ShouldBe(4);   // the lower bearer is covered by the higher one's too
        rig.Get(member).Statuses!.Active.Count.ShouldBe(1);

        Move(rig, high, 30, 2);   // the higher bearer walks off: the status stays, now the other's
        Settle(rig);

        held = Status(rig, member, TaxExemptionBuff).ShouldNotBeNull();
        held.Level.ShouldBe(2);
        held.Source.Id.ShouldBe(low.Value);
        held.Held.ShouldBeTrue();
        Stat(rig, member, DerivedStats.Atk).ShouldBe(atk + 8);
        Ended(rig, member, TaxExemptionBuff).ShouldBeEmpty();   // it never ended
        Applied(rig, member, TaxExemptionBuff).Select(s => (s.Caster, s.Change)).ShouldBe([(high, StatusChange.Applied), (low, StatusChange.Refreshed)]);

        Move(rig, low, 30, 10);   // the last bearer goes
        Settle(rig);
        Has(rig, member, TaxExemptionBuff).ShouldBeFalse();
        Ended(rig, member, TaxExemptionBuff).Single().Reason.ShouldBe(StatusEndReasons.AuraEnded);
        Stat(rig, member, DerivedStats.Atk).ShouldBe(atk);
    }

    [Fact]
    public void Between_equal_levels_the_bearer_that_holds_it_keeps_it_and_from_nothing_the_lowest_entity_id_holds_it()
    {
        var roster = new PartyRoster();
        var rig = Rig(roster);
        var first = Player(rig, new GridCell(30, 2), (TaxExemption, 2));    // the lower entity id, out of range for now
        var second = Player(rig, new GridCell(4, 2), (TaxExemption, 2));
        var member = Player(rig, new GridCell(3, 2));
        var other = Player(rig, new GridCell(30, 10));
        rig.Ticks();
        first.Value.ShouldBeLessThan(second.Value);
        roster.Set(new PartyView(1, first, [first, second, member, other]));
        Settle(rig);
        Status(rig, member, TaxExemptionBuff)!.Source.Id.ShouldBe(second.Value);

        Move(rig, first, 2, 2);   // a bearer with a lower id and the same level arrives: nothing changes hands
        Settle(rig);
        Status(rig, member, TaxExemptionBuff)!.Source.Id.ShouldBe(second.Value);
        Applied(rig, member, TaxExemptionBuff).Count.ShouldBe(1);

        Move(rig, other, 3, 3);   // somebody new, covered by both at once: the lowest bearer id
        Settle(rig);
        Status(rig, other, TaxExemptionBuff)!.Source.Id.ShouldBe(first.Value);
        Applied(rig, other, TaxExemptionBuff).Count.ShouldBe(1);
    }

    // ---- Compliance Aura: enemies, only the debuffed ----

    [Fact]
    public void Compliance_Aura_a_debuffed_enemy_in_range_takes_twelve_percent_more_until_the_debuff_or_the_range_is_gone()
    {
        var rig = Rig();
        var owner = Player(rig, new GridCell(2, 2), (Compliance, 1));
        var near = rig.AddMonster(Dummy, new GridCell(7, 2));    // 5 cells: the radius
        var far = rig.AddMonster(Dummy, new GridCell(8, 2));     // 6 cells
        rig.Ticks();
        Settle(rig);
        Has(rig, near, NonCompliant).ShouldBeFalse();   // in range, but it has no debuff
        Has(rig, owner, NonCompliant).ShouldBeFalse();  // an enemies aura never covers its bearer

        Cast(rig, owner, "skill.t_audit", near, level: 3);   // three seconds of a debuff from another source
        Cast(rig, owner, "skill.t_audit", far, level: 3);
        Settle(rig);

        var held = Status(rig, near, NonCompliant).ShouldNotBeNull();
        held.Held.ShouldBeTrue();
        held.Source.Id.ShouldBe(owner.Value);
        Stat(rig, near, DerivedStats.DamageTaken).ShouldBe(12);
        Has(rig, far, NonCompliant).ShouldBeFalse();   // debuffed, out of range
        Stat(rig, far, DerivedStats.DamageTaken).ShouldBe(0);

        rig.TickUntil(() => rig.Of<StatusExpired>().Any(s => s.Target == near && s.StatusId == Audit), 60, "the debuff runs out");
        Settle(rig);

        Has(rig, near, NonCompliant).ShouldBeFalse();   // its own status is a debuff too, but one an aura holds: it does not keep itself up
        Ended(rig, near, NonCompliant).Single().Reason.ShouldBe(StatusEndReasons.AuraEnded);
        Stat(rig, near, DerivedStats.DamageTaken).ShouldBe(0);

        Cast(rig, owner, "skill.t_audit", near, level: 30);
        Settle(rig);
        Has(rig, near, NonCompliant).ShouldBeTrue();
        Move(rig, near, 20, 2);   // still debuffed, but it left the range
        Settle(rig);
        Has(rig, near, NonCompliant).ShouldBeFalse();
        Has(rig, near, Audit).ShouldBeTrue();
    }

    [Fact]
    public void Twelve_percent_more_damage_is_what_a_hit_on_the_covered_enemy_deals()
    {
        var rig = Rig();
        var owner = Player(rig, new GridCell(2, 2), (Compliance, 1));
        var stranger = Player(rig, new GridCell(3, 3));   // in no party with the owner
        var monster = rig.AddMonster(Dummy, new GridCell(4, 2));
        rig.Ticks();
        rig.Get(owner).Stats!.Modifiers.Add("test", DerivedStats.Matk, ModifierOp.Flat, 400);
        rig.Get(stranger).Stats!.Modifiers.Add("test", DerivedStats.Matk, ModifierOp.Flat, 400);
        int Hit(EntityId by)
        {
            var before = rig.Hp(monster);
            Run(rig, by, monster, 1, new DamageEffect { Magic = true });   // magic damage: no hit roll, no crit roll
            return before - rig.Hp(monster);
        }
        var plain = Hit(owner);
        plain.ShouldBeGreaterThan(100);
        Hit(stranger).ShouldBe(plain);

        Cast(rig, owner, "skill.t_audit", monster, level: 30);
        Settle(rig);

        // damage_taken +12: the unrounded damage times 1.12, floored. From whoever hits it: the stat is the target's, not the party's.
        Hit(owner).ShouldBeInRange((int)Math.Floor(plain * 1.12), (int)Math.Ceiling((plain + 1) * 1.12));
        Hit(stranger).ShouldBe(Hit(owner));
    }

    [Fact]
    public void A_debuff_an_aura_holds_does_not_count_for_only_debuffed()
    {
        var rig = Rig();
        var owner = Player(rig, new GridCell(2, 2), (Compliance, 1), (Spotlight, 1));
        var monster = rig.AddMonster(Dummy, new GridCell(4, 2));
        rig.Ticks();
        Settle(rig);
        Settle(rig);

        Status(rig, monster, Marked)!.Held.ShouldBeTrue();   // a debuff, held by the other aura
        Has(rig, monster, NonCompliant).ShouldBeFalse();
    }

    // ---- safe zones ----

    [Fact]
    public void An_enemies_aura_never_covers_a_player_in_a_safe_zone_and_a_player_in_one_covers_no_enemy()
    {
        var rig = Rig(grid: TestCombat.Open(40, 12, safe: [new GridRect(0, 0, 4, 12)]));   // x 0..3 is safe
        var safe = Player(rig, new GridCell(3, 2));
        var open = Player(rig, new GridCell(8, 2));
        var bearer = Player(rig, new GridCell(2, 6), (Spotlight, 1));   // a player bearer, standing in the safe zone
        var monster = rig.AddMonster(Dummy, new GridCell(6, 2));
        var bystander = rig.AddMonster(Dummy, new GridCell(5, 6));
        rig.Ticks();
        Run(rig, monster, monster, 5, new ApplyStatusEffect { StatusId = Menace, DurationMs = "600000" });   // the monster frightens players within 3 cells
        Settle(rig);

        Has(rig, open, Dread).ShouldBeTrue();
        Has(rig, safe, Dread).ShouldBeFalse();        // 3 cells away, but safe
        Has(rig, bystander, Marked).ShouldBeFalse();  // 3 cells from a bearer who stands in a safe zone

        Move(rig, safe, 4, 2);     // steps out
        Move(rig, bearer, 4, 6);
        Settle(rig);
        Has(rig, safe, Dread).ShouldBeTrue();
        Has(rig, bystander, Marked).ShouldBeTrue();

        Move(rig, safe, 3, 2);     // and back in: the status ends
        Settle(rig);
        Has(rig, safe, Dread).ShouldBeFalse();
        Ended(rig, safe, Dread).Single().Reason.ShouldBe(StatusEndReasons.AuraEnded);
    }

    // ---- a monster bearer, through a status ----

    [Fact]
    public void A_monster_bears_an_aura_through_a_status_covers_itself_on_the_party_side_and_players_on_the_enemies_side()
    {
        var rig = Rig();
        var player = Player(rig, new GridCell(5, 2));      // 3 cells from the monster
        var distant = Player(rig, new GridCell(10, 2));
        var monster = rig.AddMonster(Dummy, new GridCell(2, 2));
        var packmate = rig.AddMonster(Dummy, new GridCell(3, 2));
        rig.Ticks();
        var def = Stat(rig, player, DerivedStats.Def);

        Cast(rig, player, "skill.t_menace", monster, level: 4);   // four seconds of the status that carries the two auras
        Settle(rig);

        var own = Status(rig, monster, Emboldened).ShouldNotBeNull();
        own.Held.ShouldBeTrue();
        own.Level.ShouldBe(4);   // the level the carrying status was applied with
        Stat(rig, monster, DerivedStats.DamageDealt).ShouldBe(8);   // level * 2
        Has(rig, packmate, Emboldened).ShouldBeFalse();   // v1: a monster has no party; its party aura covers itself
        Status(rig, player, Dread)!.Source.Id.ShouldBe(monster.Value);
        Stat(rig, player, DerivedStats.Def).ShouldBe(def - 3);
        Has(rig, distant, Dread).ShouldBeFalse();
        Has(rig, packmate, Dread).ShouldBeFalse();        // its own side is no enemy
        rig.Get(monster).Auras.ShouldBeNull();            // a monster has no learned auras: these are its status's
        rig.Auras.Bearers.ShouldBe(1);

        rig.TickUntil(() => rig.Of<StatusExpired>().Any(s => s.StatusId == Menace), 60, "the carrying status runs out");
        rig.Ticks(3);   // heard, refreshed, applied

        Has(rig, monster, Emboldened).ShouldBeFalse();
        Has(rig, player, Dread).ShouldBeFalse();
        Ended(rig, monster, Emboldened).Single().Reason.ShouldBe(StatusEndReasons.AuraEnded);
        Ended(rig, player, Dread).Single().Reason.ShouldBe(StatusEndReasons.AuraEnded);
        Stat(rig, monster, DerivedStats.DamageDealt).ShouldBe(0);
        Stat(rig, player, DerivedStats.Def).ShouldBe(def);
        Settle(rig);
        rig.Auras.Bearers.ShouldBe(0);
    }

    // ---- what a held status is ----

    [Fact]
    public void A_held_status_ticks_like_any_status_with_the_bearer_as_its_source()
    {
        var rig = Rig();
        var owner = Player(rig, new GridCell(2, 2), ("skill.t_heat", 1));
        var monster = rig.AddMonster(Dummy, new GridCell(4, 2));
        rig.Ticks();
        Settle(rig);
        Has(rig, monster, Scorch).ShouldBeTrue();

        rig.Ticks(30);   // three seconds: a tick every 300 ms

        var ticks = rig.Of<DamageDealt>().Where(d => d.Target == monster).ToList();
        ticks.Count.ShouldBeInRange(9, 11);
        ticks.ShouldAllBe(d => d.Source == owner && d.Amount == 3 && d.Result == HitResults.Status);

        Move(rig, monster, 20, 2);
        Settle(rig);
        var count = rig.Of<DamageDealt>().Count;
        rig.Ticks(20);
        rig.Of<DamageDealt>().Count.ShouldBe(count);
    }

    [Fact]
    public void A_cleanse_and_a_timed_application_leave_a_held_status_alone_and_a_timed_one_is_taken_over()
    {
        var roster = new PartyRoster();
        var rig = Rig(roster);
        var owner = Player(rig, new GridCell(2, 2), (TaxExemption, 3));
        var member = Player(rig, new GridCell(30, 2));
        rig.Ticks();
        roster.Set(new PartyView(1, owner, [owner, member]));
        var atk = Stat(rig, member, DerivedStats.Atk);
        Settle(rig);

        Cast(rig, owner, "skill.t_cleanse");   // remove_status of every buff
        Has(rig, owner, TaxExemptionBuff).ShouldBeTrue();
        Ended(rig, owner, TaxExemptionBuff).ShouldBeEmpty();

        Cast(rig, owner, "skill.t_exempt", level: 1);   // the same status, timed, at level 1: nothing to do
        var mine = Status(rig, owner, TaxExemptionBuff).ShouldNotBeNull();
        mine.Held.ShouldBeTrue();
        mine.Level.ShouldBe(3);
        mine.EndsAtMs.ShouldBe(StatusSet.NoEnd);
        Applied(rig, owner, TaxExemptionBuff).Count.ShouldBe(1);

        // The member has the status from a skill, for two seconds; then it walks into the aura, which takes the status over.
        Cast(rig, member, "skill.t_exempt", level: 1);
        var timed = Status(rig, member, TaxExemptionBuff).ShouldNotBeNull();
        timed.Held.ShouldBeFalse();
        Stat(rig, member, DerivedStats.Atk).ShouldBe(atk + 4);
        Move(rig, member, 4, 2);
        Settle(rig);

        var held = Status(rig, member, TaxExemptionBuff).ShouldNotBeNull();
        ReferenceEquals(held, timed).ShouldBeTrue();
        held.Held.ShouldBeTrue();
        held.Level.ShouldBe(3);
        held.Source.Id.ShouldBe(owner.Value);
        Stat(rig, member, DerivedStats.Atk).ShouldBe(atk + 12);   // worked out again, not added on top
        rig.Ticks(30);   // past its two seconds
        Has(rig, member, TaxExemptionBuff).ShouldBeTrue();
        rig.Of<StatusExpired>().ShouldBeEmpty();

        Move(rig, member, 30, 2);
        Settle(rig);
        Has(rig, member, TaxExemptionBuff).ShouldBeFalse();
        Stat(rig, member, DerivedStats.Atk).ShouldBe(atk);
    }

    [Fact]
    public void Releasing_ends_only_a_status_an_aura_holds()
    {
        var rig = Rig();
        var player = Player(rig, new GridCell(2, 2));
        rig.Ticks();
        Run(rig, player, player, 1, new ApplyStatusEffect { StatusId = TaxExemptionBuff, DurationMs = "5000" });
        var runner = rig.Combat.Runner!;

        runner.Release(player.Value, TaxExemptionBuff).ShouldBeFalse();   // timed: not an aura's to end
        runner.Release(player.Value, Pep).ShouldBeFalse();                // not there
        Has(rig, player, TaxExemptionBuff).ShouldBeTrue();

        Effects.TryGetStatus(Pep, out var pep).ShouldBeTrue();
        runner.Hold(pep, Actor(rig, player), player.Value, 1).ShouldBeTrue();
        runner.Hold(pep, Actor(rig, player), 999_999, 1).ShouldBeFalse();   // nobody there
        runner.Release(player.Value, Pep).ShouldBeTrue();
        Has(rig, player, Pep).ShouldBeFalse();
        rig.Ticks(2);
        Ended(rig, player, Pep).Single().Reason.ShouldBe(StatusEndReasons.AuraEnded);
    }

    // ---- the refresh: cadence, caps, order ----

    [Fact]
    public void Coverage_is_refreshed_on_the_cadence_of_the_balance_file()
    {
        var roster = new PartyRoster();
        var rig = Rig(roster, auras: new AuraBalanceDef { RefreshTicks = 5 });
        var owner = Player(rig, new GridCell(2, 2), (TaxExemption, 1));
        var member = Player(rig, new GridCell(30, 2));
        rig.Ticks();
        roster.Set(new PartyView(1, owner, [owner, member]));
        rig.Ticks(20);
        var refreshes = rig.Auras.Refreshes;

        rig.Ticks(50);
        (rig.Auras.Refreshes - refreshes).ShouldBe(10);

        Move(rig, member, 4, 2);
        var from = rig.Instance.TickNumber;
        rig.TickUntil(() => Has(rig, member, TaxExemptionBuff), 10, "the member is covered");
        (rig.Instance.TickNumber - from).ShouldBeLessThanOrEqualTo(6);   // at most refresh_ticks, plus the tick combat applies it on
    }

    [Fact]
    public void A_bearer_has_at_most_max_per_bearer_auras_its_learned_ones_first_by_skill_id_then_list_order()
    {
        var rig = Rig(auras: new AuraBalanceDef { RefreshTicks = 2, MaxPerBearer = 2 });
        // Three learned auras in skill id order: t_double_aura's two (pep on itself, marked on enemies), then t_spotlight's (marked again).
        var owner = Player(rig, new GridCell(2, 2), (Spotlight, 1), ("skill.t_double_aura", 1), (TaxExemption, 1));
        var monster = rig.AddMonster(Dummy, new GridCell(4, 2));
        rig.Ticks();
        Settle(rig);

        Has(rig, owner, Pep).ShouldBeTrue();
        Has(rig, monster, Marked).ShouldBeTrue();
        Has(rig, owner, TaxExemptionBuff).ShouldBeFalse();   // skill.t_tax_exemption sorts last: over the cap
        rig.Auras.Capped.ShouldBeGreaterThan(0);

        // With a cap of one only the first is left: the next refresh lets the other go.
        var one = Rig(auras: new AuraBalanceDef { RefreshTicks = 2, MaxPerBearer = 1 });
        var single = Player(one, new GridCell(2, 2), ("skill.t_double_aura", 1));
        var target = one.AddMonster(Dummy, new GridCell(4, 2));
        one.Ticks();
        Settle(one);
        Has(one, single, Pep).ShouldBeTrue();
        Has(one, target, Marked).ShouldBeFalse();
    }

    [Fact]
    public void An_aura_covers_at_most_max_targets_the_bearer_first_then_the_nearest_then_the_lowest_id()
    {
        var roster = new PartyRoster();
        var rig = Rig(roster, auras: new AuraBalanceDef { RefreshTicks = 2, MaxTargets = 2 });
        var owner = Player(rig, new GridCell(10, 5), (TaxExemption, 1), (Spotlight, 1));
        var farMember = Player(rig, new GridCell(13, 5));
        var nearMember = Player(rig, new GridCell(11, 5));
        var third = rig.AddMonster(Dummy, new GridCell(10, 8));    // 3 cells
        var first = rig.AddMonster(Dummy, new GridCell(10, 6));    // 1 cell
        var tieLow = rig.AddMonster(Dummy, new GridCell(8, 5));    // 2 cells, the lower id of the two
        var tieHigh = rig.AddMonster(Dummy, new GridCell(12, 5));  // 2 cells
        rig.Ticks();
        roster.Set(new PartyView(1, owner, [owner, farMember, nearMember]));
        Settle(rig);

        Has(rig, owner, TaxExemptionBuff).ShouldBeTrue();        // the bearer counts, and comes first
        Has(rig, nearMember, TaxExemptionBuff).ShouldBeTrue();
        Has(rig, farMember, TaxExemptionBuff).ShouldBeFalse();
        Has(rig, first, Marked).ShouldBeTrue();
        Has(rig, tieLow, Marked).ShouldBeTrue();
        Has(rig, tieHigh, Marked).ShouldBeFalse();
        Has(rig, third, Marked).ShouldBeFalse();
    }

    /// <summary>Several bearers and targets at once: what the aura system raises, and what combat makes of it, tick by tick.</summary>
    private static List<string> Scenario(ulong seed)
    {
        var roster = new PartyRoster();
        var rig = Rig(roster, seed: seed);
        var a = Player(rig, new GridCell(5, 5), (TaxExemption, 2), (Spotlight, 1));
        var b = Player(rig, new GridCell(7, 5), (TaxExemption, 2), (Compliance, 1));
        var c = Player(rig, new GridCell(6, 6));
        var m1 = rig.AddMonster(Dummy, new GridCell(6, 3));
        var m2 = rig.AddMonster(Dummy, new GridCell(8, 6));
        rig.Ticks();
        roster.Set(new PartyView(1, a, [c, b, a]));
        Run(rig, m1, m1, 3, new ApplyStatusEffect { StatusId = Menace, DurationMs = "2000" });
        Settle(rig);
        Cast(rig, c, "skill.t_audit", m2, level: 1);
        Move(rig, c, 30, 6);
        rig.Ticks(30);
        return rig.Events.Where(e => e.Event is AuraCovered or AuraUncovered or StatusApplied or StatusRemoved or StatusExpired).Select(e => $"{e.Tick}: {e.Event}").ToList();
    }

    [Fact]
    public void Coverage_is_raised_by_target_then_status_and_the_same_run_gives_the_same_events_on_the_same_ticks()
    {
        var first = Scenario(7);

        first.Count(l => l.Contains(nameof(AuraCovered))).ShouldBeGreaterThan(8);
        first.ShouldContain(l => l.Contains(nameof(AuraUncovered)));
        Scenario(7).ShouldBe(first);
        Scenario(99).ShouldBe(first);   // no random number is drawn: another seed changes nothing

        // Within one refresh: by target entity id, then by status id.
        var roster = new PartyRoster();
        var rig = Rig(roster);
        var a = Player(rig, new GridCell(5, 5), (TaxExemption, 2), ("skill.t_double_aura", 1));
        var b = Player(rig, new GridCell(6, 5));
        var m = rig.AddMonster(Dummy, new GridCell(6, 6));
        rig.Ticks();
        roster.Set(new PartyView(1, a, [b, a]));
        Settle(rig);
        var covered = rig.TimedOf<AuraCovered>();
        covered.Select(c => c.Tick).Distinct().Count().ShouldBe(1);   // one refresh saw it all
        covered.Select(c => (c.Event.Target, c.Event.StatusId)).ShouldBe([(a, Pep), (a, TaxExemptionBuff), (b, Pep), (b, TaxExemptionBuff), (m, Marked)]);
        covered.ShouldAllBe(c => c.Event.Bearer == a);
    }

    // ---- cost ----

    /// <summary>
    /// A world that runs only the aura system, with a few lines standing in for combat: what the system asks for is held or ended at once on the
    /// entity's own status set, so the next refresh finds the world as it wants it.
    /// </summary>
    private static (GameWorld World, MapInstance Instance, AuraSystem System, PartyRoster Roster, InMemoryProgressionStore Progressions) Bare(int refreshTicks)
    {
        var roster = new PartyRoster();
        var progressions = new InMemoryProgressionStore();
        var system = new AuraSystem(Effects, new AuraBalanceDef { RefreshTicks = refreshTicks }, progressions, roster);
        var world = new GameWorld([TestCombat.Open(64, 64)], new SystemPipeline().Add(() => system), 1, new ManualClock(), new ListLog());
        var instance = world.Instances.Single();
        instance.Events.Subscribe<AuraCovered>(e =>
        {
            instance.TryGetEntity(e.Target, out var target).ShouldBeTrue();
            instance.TryGetEntity(e.Bearer, out var bearer).ShouldBeTrue();
            Effects.TryGetStatus(e.StatusId, out var status).ShouldBeTrue();
            target.Statuses ??= new StatusSet { MapId = instance.MapId };
            target.Statuses.Hold(status, new EffectActor(bearer.Id.Value, bearer.Stats!, bearer.Cell, bearer.Facing, false, bearer.OnPlayerSide), e.Level, 0, out _);
        });
        instance.Events.Subscribe<AuraUncovered>(e =>
        {
            instance.TryGetEntity(e.Target, out var target).ShouldBeTrue();
            target.Statuses!.Remove(target.Statuses.Find(e.StatusId)!).ShouldBeTrue();
        });
        return (world, instance, system, roster, progressions);
    }

    [Fact]
    public void A_refresh_with_fifty_players_and_several_bearers_allocates_nothing()
    {
        var (world, instance, system, roster, progressions) = Bare(refreshTicks: 1);
        var players = new List<EntityId>();
        for (var i = 0; i < 50; i++)
        {
            var id = world.Spawn(EntityKind.Player, instance.MapId, new GridCell(4 + i % 10 * 2, 4 + i / 10 * 2), Directions.S, e => e.Stats = Sheet());
            players.Add(id);
            if (i % 10 != 0) continue;   // five bearers, each with a party aura and two enemies auras
            var state = progressions.GetOrCreate(id, () => new ProgressionState());
            state.Skills[TaxExemption] = 1 + i / 10;
            state.Skills[Spotlight] = 1;
            state.Skills[Compliance] = 1;
        }
        for (var i = 0; i < 20; i++)
            world.Spawn(EntityKind.Monster, instance.MapId, new GridCell(5 + i * 2 % 20, 5 + i / 10 * 4), Directions.S, e => e.Stats = Sheet());
        for (var p = 0; p < 10; p++) roster.Set(new PartyView(p + 1, players[p * 5], players.Skip(p * 5).Take(5).ToList()));
        for (var i = 0; i < 10; i++) instance.Tick();   // everybody arrives, coverage settles
        system.Bearers.ShouldBe(5);
        system.Held.ShouldBeGreaterThan(20);
        var covered = system.Covered;
        var refreshes = system.Refreshes;

        var bytes = AllocationProbe.MinAllocatedBytes(() =>
        {
            for (var round = 0; round < 50; round++) instance.Tick();
        });

        bytes.ShouldBe(0);
        (system.Refreshes - refreshes).ShouldBeGreaterThanOrEqualTo(100);   // a refresh every tick of every run
        system.Covered.ShouldBe(covered);               // nothing changed, so nothing was raised
        system.Uncovered.ShouldBe(0);
    }

    [Fact]
    public void Entities_without_auras_cost_no_refresh_and_no_allocation_whatever_happens_to_them()
    {
        var (world, instance, system, _, _) = Bare(refreshTicks: 1);
        var a = world.Spawn(EntityKind.Player, instance.MapId, new GridCell(1, 1), Directions.S, e => e.Stats = Sheet());
        var b = world.Spawn(EntityKind.Monster, instance.MapId, new GridCell(2, 1), Directions.S, e => e.Stats = Sheet());
        instance.Tick();
        instance.Tick();
        instance.TryGetEntity(a, out var player).ShouldBeTrue();
        player.Auras.ShouldBeNull();
        IGameEvent[] events =
        [
            new EntityDied(b, a, EntityKind.Monster, null, new GridCell(2, 1)), new StatusApplied(a, b, Audit, StatusChange.Applied, 1, 5000),
            new StatusRemoved(b, Audit, StatusEndReasons.Removed), new StatusExpired(b, Audit), new DamageDealt(a, b, 12, HitResults.Hit, 88),
        ];
        var bus = instance.Events;

        var bytes = AllocationProbe.MinAllocatedBytes(() =>
        {
            for (var round = 0; round < 50; round++)
            {
                foreach (var e in events) bus.Publish(e);
                instance.Tick();
            }
        });

        bytes.ShouldBe(0);
        system.Refreshes.ShouldBe(0);
        system.Bearers.ShouldBe(0);
        system.Covered.ShouldBe(0);
    }
}
