using Game.Content.Registry;
using Game.Server.World;
using Game.Server.World.Autopilot;
using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Server.World.Inventory;
using Game.Server.World.Quests;
using Game.Tests.World;
using Game.Shared.Definitions;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using static Game.Tests.Autopilot.AutopilotContentKit;

namespace Game.Tests.Autopilot;

/// <summary>
/// Party-aware auto-battle (T-817) on the whole pipeline: party members on auto-battle near each other prefer the monster most of them are on, fight back what hits a partner, and
/// cast ranged friendly skills on a hurt partner, each within its own area. The kit's map alpha with no tame spawn unless a test asks; monsters placed by hand.
/// </summary>
public class PartyBattleTests
{
    private const string Mend = "skill.test_mend";   // the sample's Second Wind with a range of 5: a heal that can be cast on another

    private static ContentDatabase Battle(Func<AutoBattleBalanceDef, AutoBattleBalanceDef>? battle = null, IReadOnlyDictionary<string, MapGrid>? grids = null, int tameHp = 100_000,
        Func<MonsterDef, MonsterDef>? monster = null)
    {
        var mend = TestGrids.SampleContent.Skills.Get("skill.second_wind") is var wind ? wind with { Id = Mend, Target = wind.Target with { Range = 5 } } : null;
        return Build(grids: grids ?? Grids(tame: 0), tameHp: tameHp, monster: monster, extraSkills: [mend!],
            balance: b => b with { AutoBattle = (battle ?? (x => x))(b.AutoBattle) });
    }

    /// <summary>Players that fight for a while (their hits do not kill a tame monster in the test's time).</summary>
    private static EntityId[] Members(AutopilotRig rig, params GridCell[] cells)
    {
        var players = cells.Select(c => rig.Join(c, boost: false)).ToArray();
        foreach (var player in players) rig.Boost(player, atk: 50);
        return players;
    }

    /// <summary>The fierce one lives through the whole test.</summary>
    private static MonsterDef Tough(MonsterDef m) => m.Id == Fierce ? m with { Stats = new Dictionary<string, double>(m.Stats) { [DerivedStats.MaxHp] = 100_000 } } : m;

    private static List<EntityId> Targets(AutopilotRig rig, EntityId player) => rig.Of<AttackStarted>().Where(e => e.Attacker == player).Select(e => e.Target).ToList();

    private static int Watch(AutopilotRig rig, EntityId player, GridCell anchor, int ticks)
    {
        var farthest = 0;
        for (var i = 0; i < ticks; i++)
        {
            rig.Ticks();
            farthest = Math.Max(farthest, GridDistance.Chebyshev(anchor, rig.Get(player).Cell));
        }
        return farthest;
    }

    // ---- the shared target ------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void Members_side_by_side_fight_the_same_monster_over_a_nearer_free_one(int size)
    {
        var rig = new AutopilotRig(Battle());
        GridCell[] cells = [new(6, 4), new(6, 8), new(7, 6), new(8, 4), new(8, 8)];
        var players = Members(rig, cells.Take(size).ToArray());
        var north = rig.SpawnMonster(Tame, new GridCell(4, 4), Alpha);   // the nearest of the first member
        var south = rig.SpawnMonster(Tame, new GridCell(4, 9), Alpha);   // the nearest of the second
        rig.Party(1, players);
        foreach (var player in players) rig.Battle(player);
        rig.Ticks(150);

        var all = players.SelectMany(p => Targets(rig, p)).Distinct().ToList();
        all.Count.ShouldBe(1, "one monster for the whole party");
        all[0].ShouldBeOneOf(north, south);
        players.ShouldAllBe(p => Targets(rig, p).Count > 0);
        rig.Of<DamageDealt>().Where(d => d.Target == all[0]).Select(d => d.Source).Distinct().Count().ShouldBe(size);   // every member hit it
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]   // auto_battle.party_enabled off: each its own nearest, as in T-811
    [InlineData(false, true, false)]   // not in a party
    public void Sharing_is_on_for_parties_unless_content_turns_it_off(bool party, bool enabled, bool shared)
    {
        var rig = new AutopilotRig(Battle(b => b with { PartyEnabled = enabled }));
        var players = Members(rig, new GridCell(6, 4), new GridCell(6, 8));
        var north = rig.SpawnMonster(Tame, new GridCell(4, 4), Alpha);
        var south = rig.SpawnMonster(Tame, new GridCell(4, 9), Alpha);
        if (party) rig.Party(1, players);
        foreach (var player in players) rig.Battle(player);
        rig.Ticks(100);

        if (shared) Targets(rig, players[0]).Concat(Targets(rig, players[1])).Distinct().Count().ShouldBe(1);
        else
        {
            Targets(rig, players[0]).ShouldAllBe(t => t == north);
            Targets(rig, players[1]).ShouldAllBe(t => t == south);
        }
    }

    [Theory]
    [InlineData("in_party", true)]
    [InlineData("left_party", false)]
    [InlineData("partner_left_map", false)]
    public void A_member_who_leaves_the_party_or_the_map_is_not_followed(string what, bool joins)
    {
        var rig = new AutopilotRig(Battle());
        var players = Members(rig, new GridCell(6, 4), new GridCell(6, 8));
        var north = rig.SpawnMonster(Tame, new GridCell(4, 4), Alpha);
        var south = rig.SpawnMonster(Tame, new GridCell(4, 9), Alpha);
        rig.Party(1, players);
        rig.Battle(players[0]);
        rig.TickUntil(() => Targets(rig, players[0]).Contains(north), 50, "the first member on its nearest");
        switch (what)
        {
            case "left_party":
                rig.Roster.Remove(players[1]);
                rig.Roster.Set(new Game.Server.World.Party.PartyView(1, players[0], [players[0]]));
                break;
            case "partner_left_map":
                rig.World.Warp(players[0], Beta, new GridCell(3, 3));
                rig.Ticks(3);
                break;
        }
        rig.Battle(players[1]);
        rig.TickUntil(() => Targets(rig, players[1]).Count > 0, 50, "the second member fighting");
        Targets(rig, players[1])[0].ShouldBe(joins ? north : south);
    }

    [Fact]
    public void A_member_never_leaves_its_own_area_to_help()
    {
        // The partner fights a fierce one far east of the first member's area (x 20-21; the first member's radius ends at x 12, its retaliation bound at x 15).
        var rig = new AutopilotRig(Battle(grids: Grids(tame: 0, fierce: 1), monster: Tough));
        var anchor = new GridCell(6, 6);
        var players = Members(rig, anchor, new GridCell(17, 6));
        var fierce = rig.World.GetInstance(Alpha).Entities.Single(e => e.DefinitionId == Fierce).Id;
        rig.Party(1, players);
        rig.Battle(players[0]);
        rig.Battle(players[1]);

        Watch(rig, players[0], anchor, 300).ShouldBe(0);
        rig.Of<DamageDealt>().ShouldContain(d => d.Source == fierce && d.Target == players[1]);   // the partner was hit
        Targets(rig, players[1]).ShouldContain(fierce);
        Targets(rig, players[0]).ShouldBeEmpty();
        rig.Status(players[0]).Doing.ShouldBe(AutopilotActivities.Waiting);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_hits_a_partner_is_fought_back_within_the_retaliation_bound(bool party)
    {
        // Under "attackers" the first member fights only what hit it or, in a party, a partner. The fierce one (x 20-21) goes for the partner, who plays by hand and never hits back;
        // it stands 7-8 cells from the first member's anchor: outside its radius (6), inside the retaliation bound (9).
        var rig = new AutopilotRig(Battle(grids: Grids(tame: 0, fierce: 1), monster: Tough));
        var anchor = new GridCell(13, 6);
        var players = Members(rig, anchor, new GridCell(18, 6));
        var fierce = rig.World.GetInstance(Alpha).Entities.Single(e => e.DefinitionId == Fierce).Id;
        if (party) rig.Party(1, players);
        rig.Battle(players[0], AutoBattleFilters.Attackers);

        var farthest = Watch(rig, players[0], anchor, 300);
        rig.Of<DamageDealt>().ShouldContain(d => d.Source == fierce && d.Target == players[1]);
        if (party)
        {
            Targets(rig, players[0]).ShouldContain(fierce);
            var started = rig.Events.First(e => e.Event is AttackStarted a && a.Attacker == players[0]).Tick;
            rig.Events.Where(e => e.Tick < started).Select(e => e.Event).OfType<DamageDealt>().ShouldNotContain(d => d.Target == players[0]);   // for the partner, not for itself
            farthest.ShouldBeLessThanOrEqualTo(rig.Content.Balance.AutoBattle.RadiusCells + rig.Content.Balance.AutoBattle.RetaliateExtraCells + 1);
        }
        else
        {
            Targets(rig, players[0]).ShouldBeEmpty();
            farthest.ShouldBe(0);
        }
    }

    // ---- helping ------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_ranged_heal_goes_to_the_hurt_partner_and_not_to_a_full_one()
    {
        var rig = new AutopilotRig(Battle());
        var players = Members(rig, new GridCell(6, 6), new GridCell(8, 6), new GridCell(4, 6));
        var (healer, hurt, full) = (players[0], players[1], players[2]);
        rig.Learn(healer, Mend);
        rig.Get(hurt).Vitals!.Hp = rig.Get(hurt).Vitals!.MaxHp / 3;
        rig.Party(1, players);
        rig.Battle(healer, AutoBattleFilters.Nearby, Mend);

        rig.TickUntil(() => rig.Of<HpRestored>().Any(e => e.Source == healer), 100, "the heal");
        rig.Of<SkillRequested>().Where(e => e.Caster == healer).ShouldAllBe(e => e.Target == hurt);
        rig.Of<HpRestored>().Where(e => e.Source == healer).ShouldAllBe(e => e.Target == hurt);
        rig.Of<HpRestored>().ShouldNotContain(e => e.Target == full || e.Target == healer);
        rig.Get(healer).Autopilot!.Active.ShouldBeTrue();
    }

    [Theory]
    [InlineData(true, false)]   // the caster first when it needs the heal itself
    [InlineData(false, true)]   // full partners: no cast at all
    public void A_heal_picks_the_caster_first_and_never_a_full_partner(bool casterHurt, bool none)
    {
        var rig = new AutopilotRig(Battle());
        var players = Members(rig, new GridCell(6, 6), new GridCell(8, 6));
        var (healer, partner) = (players[0], players[1]);
        rig.Learn(healer, Mend);
        if (casterHurt)
        {
            rig.Get(healer).Vitals!.Hp = rig.Get(healer).Vitals!.MaxHp / 2;
            rig.Get(partner).Vitals!.Hp = rig.Get(partner).Vitals!.MaxHp / 3;   // worse off, but the caster's own HP ends its run
        }
        rig.Party(1, players);
        rig.Battle(healer, AutoBattleFilters.Nearby, Mend);
        rig.Ticks(60);

        var heals = rig.Of<HpRestored>().Where(e => e.Source == healer).ToList();
        if (none) heals.ShouldBeEmpty();
        else heals.First().Target.ShouldBe(healer);
    }

    [Fact]
    public void A_partner_out_of_the_skills_range_is_not_walked_to()
    {
        var rig = new AutopilotRig(Battle());
        var anchor = new GridCell(6, 6);
        var players = Members(rig, anchor, new GridCell(12, 6));   // six away: beyond the range of 5
        rig.Learn(players[0], Mend);
        rig.Get(players[1]).Vitals!.Hp = rig.Get(players[1]).Vitals!.MaxHp / 3;
        rig.Party(1, players);
        rig.Battle(players[0], AutoBattleFilters.Nearby, Mend);
        Watch(rig, players[0], anchor, 60).ShouldBe(0);
        rig.Of<SkillRequested>().ShouldNotContain(e => e.Caster == players[0]);
    }

    // ---- loot -----------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Each_member_picks_up_only_the_drops_the_loot_priority_gives_it()
    {
        // A few hits per kill, so both members hit most monsters; the drop goes to the top damage dealer (combat's rule), whoever struck last.
        var rig = new AutopilotRig(Battle(grids: Grids(tame: 3), tameHp: 400));
        var players = Members(rig, new GridCell(10, 4), new GridCell(10, 8));
        rig.Party(1, players);
        foreach (var player in players) rig.Battle(player);
        rig.TickUntil(() => rig.Of<MonsterKilled>().Count >= 6, 900, "six kills");
        rig.Ticks(100);

        var owners = rig.Of<ItemDropped>().ToDictionary(d => d.Item, d => d.Owner);
        var picked = rig.Of<ItemAcquired>().Where(e => players.Contains(e.Player) && owners.ContainsKey(e.Source)).ToList();
        picked.ShouldNotBeEmpty();
        picked.ShouldAllBe(e => owners[e.Source] == e.Player);
        rig.Of<MonsterKilled>().Count(k => k.Credited.Count == 2).ShouldBeGreaterThan(0);   // they did fight together
    }
}
