using Game.Content.Registry;
using Game.Server.World;
using Game.Server.World.Autopilot;
using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Server.World.Instances;
using Game.Server.World.Quests;
using Game.Shared.Autopilot;
using Game.Shared.Definitions;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Instances;
using Game.Tests.World;
using static Game.Tests.Autopilot.AutopilotContentKit;

namespace Game.Tests.Autopilot;

/// <summary>
/// Support mode (T-1097, ARCHITECTURE §6.4.4) on the whole pipeline: a follower keeps within <c>support.follow_distance_cells</c> of its leader through turns and same-map warps, ends
/// with a reason when the leader leaves the map or the party or dies or the player takes over, heals the most hurt member in reach within cooldowns and SP, casts buffs again before they
/// end, assists only when nobody needs a heal, runs in party dungeons only, shares the party's EXP only after a recent heal or buff, stops at its daily cap, and shares the per-tick
/// search budget. The kit's map alpha with no tame spawn unless a test asks; monsters placed by hand.
/// </summary>
public class SupportModeTests
{
    private const string Mend = "skill.test_mend";     // the sample's Second Wind with a range of 5: a heal that can be cast on another
    private const string Guard = "skill.test_guard";   // the sample's Deep Breath with a range of 5, a one-second cooldown and a cost of 2 SP: a buff of 20 s that can be cast on another
    private const string SelfGuard = "skill.test_self_guard";   // the same buff on the caster only (range 0): it helps nobody else
    private const string Skin = "status.iron_skin";

    private static readonly GridCell WarpCell = new(13, 6);    // alpha's same-map warp, west of the wall ...
    private static readonly GridCell WarpTarget = new(18, 6);  // ... to east of it

    private static ContentDatabase Content(Func<SupportBalanceDef, SupportBalanceDef>? support = null, IReadOnlyDictionary<string, MapGrid>? grids = null, int tameHp = 100_000,
        Func<AutopilotBalanceDef, AutopilotBalanceDef>? autopilot = null)
    {
        var wind = TestGrids.SampleContent.Skills.Get("skill.second_wind");
        var breath = TestGrids.SampleContent.Skills.Get("skill.iron_guard");
        return Build(grids: grids ?? Grids(tame: 0), tameHp: tameHp, autopilot: autopilot,
            extraSkills: [wind with { Id = Mend, Target = wind.Target with { Range = 5 } }, breath with { Id = Guard, Target = breath.Target with { Range = 5 }, CooldownMs = "1000", SpCost = "2" },
                breath with { Id = SelfGuard, Target = breath.Target with { Range = 0 }, CooldownMs = "1000", SpCost = "2" }],
            balance: b => b with { Support = (support ?? (x => x))(b.Support) });
    }

    /// <summary>Alpha cut in two by a wall at x 15 with a same-map warp from the west half to the east half; beta and gamma as the kit's.</summary>
    private static IReadOnlyDictionary<string, MapGrid> Walled()
    {
        var grids = new Dictionary<string, MapGrid>(Grids(tame: 0), StringComparer.Ordinal);
        const int width = 30, height = 12;
        var cells = new byte[width * height];
        Array.Fill(cells, CellFlagBits.Walkable);
        for (var y = 0; y < height; y++) cells[y * width + 15] = CellFlagBits.BlocksLos;
        grids[Alpha] = MapGrid.Create(new MapGridFile
        {
            MapId = Alpha, Width = width, Height = height, Cells = Convert.ToBase64String(cells), Spawns = [], Npcs = [],
            Warps = [new GridWarp { Cell = WarpCell, TargetMapId = Alpha, TargetCell = WarpTarget }, new GridWarp { Cell = new GridCell(29, 6), TargetMapId = Beta, TargetCell = new GridCell(1, 6) }],
        });
        return grids;
    }

    /// <summary>Players with enough HP not to die by accident, whose hits do not kill a tough monster in a test's time, all in one party in this order.</summary>
    private static EntityId[] Party(AutopilotRig rig, params GridCell[] cells)
    {
        var players = cells.Select(c => rig.Join(c, boost: false)).ToArray();
        foreach (var player in players) rig.Boost(player, atk: 50);
        rig.Party(1, players);
        return players;
    }

    private static void Hurt(AutopilotRig rig, EntityId player, int percent) => rig.Get(player).Vitals!.Hp = (int)((long)rig.Get(player).Vitals!.MaxHp * percent / 100);

    private static int Apart(AutopilotRig rig, EntityId a, EntityId b) => GridDistance.Chebyshev(rig.Get(a).Cell, rig.Get(b).Cell);

    /// <summary>Walks the leader to <paramref name="to"/> by hand and ticks until it stands there, noting the farthest the follower fell behind.</summary>
    private static int Lead(AutopilotRig rig, EntityId leader, EntityId follower, GridCell to)
    {
        rig.Send(new MoveTo(leader, to));
        var farthest = 0;
        for (var i = 0; i < 300 && !rig.Get(leader).Cell.Equals(to); i++)
        {
            rig.Ticks();
            farthest = Math.Max(farthest, Apart(rig, leader, follower));
        }
        rig.Get(leader).Cell.ShouldBe(to);
        return farthest;
    }

    // ---- following --------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_follower_keeps_within_the_follow_distance_through_turns()
    {
        var rig = new AutopilotRig(Content());
        var (leader, follower) = (Party(rig, new GridCell(4, 3), new GridCell(3, 3)) is var p ? (p[0], p[1]) : default);
        rig.Support(follower, leader);
        rig.Ticks(3);
        rig.Status(follower).ShouldBe(new AutopilotStatus(AutopilotModes.Running, null, AutopilotActivities.Following, null));

        var distance = rig.Content.Balance.Support.FollowDistanceCells;
        var behind = new List<int>();
        foreach (var turn in new GridCell[] { new(20, 3), new(20, 9), new(6, 9), new(6, 4) })
        {
            behind.Add(Lead(rig, leader, follower, turn));
            rig.Ticks(30);   // the follower catches up and stops
            Apart(rig, leader, follower).ShouldBeLessThanOrEqualTo(distance, $"at {turn}");
        }
        behind.Max().ShouldBeLessThanOrEqualTo(distance + 4, "it walks after the leader while they walk");
        rig.Get(follower).Autopilot!.Active.ShouldBeTrue();
    }

    [Fact]
    public void A_follower_takes_the_same_map_warp_its_leader_took()
    {
        var rig = new AutopilotRig(Content(grids: Walled()));
        var (leader, follower) = (Party(rig, new GridCell(10, 6), new GridCell(8, 6)) is var p ? (p[0], p[1]) : default);
        rig.Support(follower, leader);
        rig.Ticks(3);

        rig.Send(new MoveTo(leader, WarpCell));
        rig.TickUntil(() => rig.Get(leader).Cell.X > 15, 100, "the leader through the warp");
        rig.Send(new MoveTo(leader, new GridCell(24, 6)));
        rig.TickUntil(() => rig.Get(follower).Cell.X > 15 && Apart(rig, leader, follower) <= rig.Content.Balance.Support.FollowDistanceCells, 300, "the follower beside it again");
        rig.Get(follower).Autopilot!.Active.ShouldBeTrue();
        rig.Status(follower).Mode.ShouldBe(AutopilotModes.Running);
    }

    public static TheoryData<string, string> Ends => new()
    {
        { "leader_warped_away", AutopilotStops.LeaderLeftMap },
        { "leader_left_party", AutopilotStops.LeftParty },
        { "follower_left_party", AutopilotStops.LeftParty },
        { "leader_died", AutopilotStops.LeaderDied },
        { "follower_died", AutopilotStops.Died },
        { "follower_warped_away", AutopilotStops.LeftArea },
        { "player_order", AutopilotStops.ManualInput },
        { "player_stop", AutopilotStops.Stopped },
    };

    [Theory]
    [MemberData(nameof(Ends))]
    public void A_run_ends_with_its_reason(string what, string reason)
    {
        var rig = new AutopilotRig(Content());
        var (leader, follower) = (Party(rig, new GridCell(6, 6), new GridCell(4, 6)) is var p ? (p[0], p[1]) : default);
        var third = rig.Join(new GridCell(4, 8), boost: false);
        rig.Support(follower, leader);
        rig.Ticks(5);
        rig.Get(follower).Autopilot!.Active.ShouldBeTrue();
        switch (what)
        {
            case "leader_warped_away": rig.World.Warp(leader, Beta, new GridCell(3, 3)); break;
            case "leader_left_party": rig.Roster.Set(new Game.Server.World.Party.PartyView(1, follower, [follower, third])); break;
            case "follower_left_party":
                rig.Roster.Remove(follower);
                rig.Roster.Set(new Game.Server.World.Party.PartyView(1, leader, [leader, third]));
                break;
            case "leader_died": rig.Get(leader).Dead = true; break;
            case "follower_died": rig.Get(follower).Dead = true; break;
            case "follower_warped_away": rig.World.Warp(follower, Beta, new GridCell(3, 3)); break;
            case "player_order": rig.Send(new ManualInput(follower, true)); break;
            case "player_stop": rig.Send(new StopAutopilot(follower, AutopilotStops.Stopped)); break;
        }
        rig.RunsTo(follower, reason, 10);
    }

    // ---- healing --------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void It_heals_the_most_hurt_member_in_range_first_and_never_one_out_of_range()
    {
        var rig = new AutopilotRig(Content());
        // the healer at (6, 6); the leader two cells east at half HP; another two west at 30%; the worst off six east, beyond the range of 5
        var players = Party(rig, new GridCell(8, 6), new GridCell(6, 6), new GridCell(4, 6), new GridCell(12, 6));
        var (leader, healer, hurt, far) = (players[0], players[1], players[2], players[3]);
        rig.Learn(healer, Mend);
        Hurt(rig, leader, 50);
        Hurt(rig, hurt, 30);
        Hurt(rig, far, 10);
        rig.Support(healer, leader, null, false, Mend);

        rig.TickUntil(() => rig.Of<SkillRequested>().Any(e => e.Caster == healer), 50, "the first heal");
        rig.Of<SkillRequested>().First(e => e.Caster == healer).Target.ShouldBe(hurt);
        rig.Activities(healer).ShouldContain(AutopilotActivities.Healing);
        rig.Ticks(200);
        rig.Of<SkillRequested>().Where(e => e.Caster == healer).ShouldNotContain(e => e.Target == far);
        rig.Get(healer).Cell.ShouldBe(new GridCell(6, 6), "within the follow distance it does not walk");
    }

    [Fact]
    public void Heals_wait_for_the_cooldown_and_never_spend_SP_it_does_not_have()
    {
        var rig = new AutopilotRig(Content());
        var (leader, healer) = (Party(rig, new GridCell(8, 6), new GridCell(6, 6)) is var p ? (p[0], p[1]) : default);
        rig.Learn(healer, Mend);
        Hurt(rig, leader, 20);
        rig.Support(healer, leader, null, false, Mend);
        rig.Ticks(300);   // 30 s

        var heals = rig.Events.Where(e => e.Event is SkillRequested { } r && r.Caster == healer).Select(e => e.Tick).ToList();
        heals.Count.ShouldBeGreaterThanOrEqualTo(2);
        var cooldownTicks = 7500 / 100;   // second_wind at level 1: 8000 - 500 ms
        heals.Zip(heals.Skip(1), (a, b) => b - a).ShouldAllBe(gap => gap >= cooldownTicks);

        var broke = new AutopilotRig(Content());
        var (leader2, healer2) = (Party(broke, new GridCell(8, 6), new GridCell(6, 6)) is var q ? (q[0], q[1]) : default);
        broke.Learn(healer2, Mend);
        Hurt(broke, leader2, 20);
        broke.Support(healer2, leader2, null, false, Mend);
        for (var i = 0; i < 100; i++)
        {
            broke.Get(healer2).Vitals!.Sp = 0;
            broke.Ticks();
        }
        broke.Of<SkillRequested>().ShouldNotContain(e => e.Caster == healer2);
        broke.Of<SkillRefused>().ShouldNotContain(e => e.Caster == healer2, "it never asks for a cast it cannot pay for");
        broke.Get(healer2).Autopilot!.Active.ShouldBeTrue();
    }

    [Fact]
    public void It_heals_itself_and_stops_below_its_own_low_HP_line_with_no_heal_to_cast()
    {
        var rig = new AutopilotRig(Content());
        var (leader, follower) = (Party(rig, new GridCell(8, 6), new GridCell(6, 6)) is var p ? (p[0], p[1]) : default);
        Hurt(rig, follower, 10);   // below support.stop_below_hp_percent (20), no heal on its bar
        rig.Support(follower, leader);
        rig.RunsTo(follower, AutopilotStops.LowHp, 10);

        var rig2 = new AutopilotRig(Content());
        var (leader2, healer) = (Party(rig2, new GridCell(8, 6), new GridCell(6, 6)) is var q ? (q[0], q[1]) : default);
        rig2.Learn(healer, Mend);
        Hurt(rig2, healer, 10);
        Hurt(rig2, leader2, 50);
        rig2.Support(healer, leader2, null, false, Mend);
        rig2.TickUntil(() => rig2.Of<SkillRequested>().Any(e => e.Caster == healer), 20, "a heal");
        (rig2.Of<SkillRequested>().First(e => e.Caster == healer).Target ?? healer).ShouldBe(healer, "itself first: it is the most hurt");

        // Below its own low-HP line it heals itself first even when a partner is more hurt (as auto-battle's caster comes first).
        var rig3 = new AutopilotRig(Content());
        var (leader3, healer3) = (Party(rig3, new GridCell(8, 6), new GridCell(6, 6)) is var r ? (r[0], r[1]) : default);
        rig3.Learn(healer3, Mend);
        Hurt(rig3, healer3, 15);
        Hurt(rig3, leader3, 5);
        rig3.Support(healer3, leader3, null, false, Mend);
        rig3.TickUntil(() => rig3.Of<SkillRequested>().Any(e => e.Caster == healer3), 20, "a heal");
        (rig3.Of<SkillRequested>().First(e => e.Caster == healer3).Target ?? healer3).ShouldBe(healer3, "its own low HP comes first");
        rig3.Get(healer3).Autopilot.ShouldNotBeNull();
    }

    // ---- buffs --------------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_buff_is_cast_again_before_it_ends_and_not_before_the_refresh_margin()
    {
        var rig = new AutopilotRig(Content());
        var (leader, buffer) = (Party(rig, new GridCell(8, 6), new GridCell(6, 6)) is var p ? (p[0], p[1]) : default);
        rig.Learn(buffer, Guard);
        rig.Support(buffer, leader, null, false, Guard);
        rig.TickUntil(() => rig.Get(leader).Statuses?.Find(Skin) is not null, 50, "the leader buffed");
        rig.Activities(buffer).ShouldContain(AutopilotActivities.Buffing);

        for (var i = 0; i < 600; i++)   // a minute: three buffs of 20 s
        {
            rig.Ticks();
            rig.Get(leader).Statuses!.Find(Skin).ShouldNotBeNull($"never without it (tick {i})");
            rig.Get(buffer).Statuses!.Find(Skin).ShouldNotBeNull($"nor the buffer (tick {i})");
        }
        var onLeader = rig.Of<StatusApplied>().Where(e => e.Target == leader && e.StatusId == Skin).ToList();
        onLeader.Count.ShouldBeInRange(3, 5);   // once on, then about every 17 s: not at every thought
        var margin = rig.Content.Balance.Support.BuffRefreshMs;
        for (var i = 1; i < onLeader.Count; i++)
        {
            var at = rig.Events.First(e => ReferenceEquals(e.Event, onLeader[i])).Tick * 100;
            (onLeader[i - 1].EndsAtMs - at).ShouldBeInRange(0, margin + 100, "cast again within the refresh margin, before the end");
        }
    }

    // ---- assist ---------------------------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(true, false, true)]    // assist on, everyone well: it fights the leader's target
    [InlineData(true, true, false)]    // assist on, a member below the heal share: it does not
    [InlineData(false, false, false)]  // assist off (the default): never
    public void It_assists_only_when_asked_and_nobody_needs_a_heal(bool assist, bool somebodyHurt, bool fights)
    {
        var rig = new AutopilotRig(Content());
        var players = Party(rig, new GridCell(8, 6), new GridCell(6, 6), new GridCell(6, 8));
        var (leader, follower, other) = (players[0], players[1], players[2]);
        if (somebodyHurt) Hurt(rig, other, 50);
        var monster = rig.SpawnMonster(Tame, new GridCell(10, 6), Alpha);
        rig.Support(follower, leader, null, assist);
        rig.Ticks(3);
        rig.Send(new AttackTarget(leader, monster));
        rig.Ticks(60);

        var attacked = rig.Of<AttackStarted>().Any(e => e.Attacker == follower && e.Target == monster);
        attacked.ShouldBe(fights);
        if (fights) rig.Activities(follower).ShouldContain(AutopilotActivities.Assisting);
        else rig.Activities(follower).ShouldNotContain(AutopilotActivities.Assisting);
    }

    // ---- where it may run ---------------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(MapInstanceModes.Party, true)]
    [InlineData(MapInstanceModes.Duo, false)]
    public void It_runs_inside_a_party_dungeon_and_no_other_private_instance(string mode, bool allowed)
    {
        var rig = new InstanceRig(InstanceKit.Build(dungeon: d => d with { Instance = mode }));
        var (leader, follower) = (rig.Join(), rig.Join());
        rig.Party(1, leader, follower);
        if (mode == MapInstanceModes.Duo)
        {
            rig.Duos.Set(leader, new Game.Server.World.Duo.DuoView(7, Guid.NewGuid(), follower, 4));
            rig.Duos.Set(follower, new Game.Server.World.Duo.DuoView(7, Guid.NewGuid(), leader, 4));
        }
        rig.Enter(leader).ShouldBeNull();
        rig.Enter(follower).ShouldBeNull();
        rig.InstanceOf(follower).ShouldBeSameAs(rig.InstanceOf(leader));

        rig.Send(new StartAutopilot(follower, [], [], null, new SupportOptions(leader, null, false)));
        rig.Ticks(3);
        if (allowed)
        {
            rig.Of<AutopilotRefused>().ShouldBeEmpty();
            rig.Of<AutopilotChanged>().Last(e => e.Player == follower).Status.ShouldBe(new AutopilotStatus(AutopilotModes.Running, null, AutopilotActivities.Following, null));
        }
        else rig.Of<AutopilotRefused>().ShouldHaveSingleItem().Reason.ShouldBe(AutopilotReasons.Instance);

        // The other modes stay refused in a party dungeon too.
        rig.Send(new StartAutopilot(leader, [], [], AutoBattleFilters.Nearby));
        rig.Ticks(3);
        rig.Of<AutopilotRefused>().Last().ShouldBe(new AutopilotRefused(leader, AutopilotReasons.Instance, null, null));
    }

    public static TheoryData<string, string> Refusals => new()
    {
        { "disabled", SupportReasons.SupportDisabled },
        { "mixed", SupportReasons.MixedModes },
        { "self", SupportReasons.LeaderIsSelf },
        { "stranger", SupportReasons.NotInParty },
        { "away", SupportReasons.LeaderAway },
        { "leader_dead", SupportReasons.LeaderDead },
        { "share_low", SupportReasons.HealBelowOutOfRange },
        { "share_high", SupportReasons.HealBelowOutOfRange },
        { "dead", AutopilotReasons.Dead },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public void A_start_that_cannot_be_played_is_refused_with_its_reason(string what, string reason)
    {
        var rig = new AutopilotRig(Content(s => what == "disabled" ? s with { Enabled = false } : s));
        var (leader, follower) = (Party(rig, new GridCell(8, 6), new GridCell(6, 6)) is var p ? (p[0], p[1]) : default);
        var stranger = rig.Join(new GridCell(6, 8));
        var support = rig.Content.Balance.Support;
        var options = new SupportOptions(leader, null, false);
        string? battle = null;
        switch (what)
        {
            case "mixed": battle = AutoBattleFilters.Nearby; break;
            case "self": options = options with { Leader = follower }; break;
            case "stranger": options = options with { Leader = stranger }; break;
            case "away": rig.World.Warp(leader, Beta, new GridCell(3, 3)); rig.Ticks(3); break;
            case "leader_dead": rig.Get(leader).Dead = true; break;
            case "share_low": options = options with { HealBelow = support.HealBelowMinPercent - 1 }; break;
            case "share_high": options = options with { HealBelow = support.HealBelowMaxPercent + 1 }; break;
            case "dead": rig.Get(follower).Dead = true; break;
        }
        rig.Send(new StartAutopilot(follower, [], [], battle, options));
        rig.Ticks(2);
        rig.Of<AutopilotRefused>().ShouldHaveSingleItem().Reason.ShouldBe(reason);
        rig.Get(follower).Autopilot.ShouldBeNull();
    }

    // ---- the anti-leech guard and the daily cap ---------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("hand", true)]         // a member playing by hand shares, as before
    [InlineData("idle", false)]        // in support mode with nothing healed or buffed: no share
    [InlineData("buffed", true)]       // a buff on the leader within the window: a share
    [InlineData("lapsed", false)]      // the window ran out since the last buff: no share
    [InlineData("self_only", false)]   // it only ever buffs itself: no share (it helps nobody else)
    public void A_follower_shares_the_party_EXP_only_after_a_recent_heal_or_buff(string what, bool shares)
    {
        var rig = new AutopilotRig(Content(s => s with { ShareWindowMs = 3000 }, tameHp: 8));
        var (leader, follower) = (Party(rig, new GridCell(8, 6), new GridCell(6, 6)) is var p ? (p[0], p[1]) : default);
        rig.Boost(leader);   // kills a tame one at once
        var buff = what == "self_only" ? SelfGuard : Guard;
        if (what != "hand" && what != "idle") rig.Learn(follower, buff);
        if (what != "hand") rig.Support(follower, leader, null, false, what is "idle" ? [] : [buff]);
        rig.Ticks(25);   // the buffs are cast now, the follower's then the leader's a second later (20 s each: not again within this test)
        if (what == "lapsed") rig.Ticks(40);
        if (what is "buffed" or "lapsed") rig.Of<SkillRequested>().ShouldContain(e => e.Caster == follower && e.Target == leader);
        if (what == "self_only") rig.Of<SkillRequested>().ShouldContain(e => e.Caster == follower);

        var monster = rig.SpawnMonster(Tame, new GridCell(9, 6), Alpha);
        rig.Send(new AttackTarget(leader, monster));
        rig.TickUntil(() => rig.Of<MonsterKilled>().Any(k => k.Monster == monster), 50, "the kill");
        rig.Ticks(2);
        rig.Of<ExpGained>().Any(e => e.Player == follower && e.Monster == monster).ShouldBe(shares);
        rig.Of<ExpGained>().ShouldContain(e => e.Player == leader && e.Monster == monster);
    }

    [Fact]
    public void A_withheld_follower_keeps_the_EXP_of_its_own_damage_and_takes_none_of_the_partys()
    {
        var rig = new AutopilotRig(Content(tameHp: 400));
        var (leader, follower) = (Party(rig, new GridCell(8, 6), new GridCell(6, 6)) is var p ? (p[0], p[1]) : default);
        var monster = rig.SpawnMonster(Tame, new GridCell(10, 6), Alpha);
        rig.Support(follower, leader, null, true);   // assist on, nothing to heal or buff with: withheld
        rig.Ticks(3);
        rig.Send(new AttackTarget(leader, monster));
        rig.TickUntil(() => rig.Of<MonsterKilled>().Any(k => k.Monster == monster), 300, "the kill");
        rig.Ticks(2);
        rig.Of<DamageDealt>().ShouldContain(d => d.Source == follower && d.Target == monster, "it assisted");
        var own = rig.Of<ExpGained>().Single(e => e.Player == follower && e.Monster == monster);
        var lead = rig.Of<ExpGained>().Single(e => e.Player == leader && e.Monster == monster);
        own.Damage.ShouldBeGreaterThan(0);
        lead.Damage.ShouldBeLessThan(own.Damage + lead.Damage);   // the kill was split by damage, as between two players in no party
    }

    [Fact]
    public void The_share_comes_back_when_the_run_ends()
    {
        var rig = new AutopilotRig(Content(tameHp: 8));
        var (leader, follower) = (Party(rig, new GridCell(8, 6), new GridCell(6, 6)) is var p ? (p[0], p[1]) : default);
        rig.Boost(leader);
        rig.Support(follower, leader);
        rig.Ticks(5);
        rig.Of<SupportShareChanged>().ShouldBe([new SupportShareChanged(follower, false)]);
        rig.Send(new StopAutopilot(follower, AutopilotStops.Stopped));
        rig.Ticks(2);
        rig.Of<SupportShareChanged>().Last().ShouldBe(new SupportShareChanged(follower, true));

        var monster = rig.SpawnMonster(Tame, new GridCell(9, 6), Alpha);
        rig.Send(new AttackTarget(leader, monster));
        rig.TickUntil(() => rig.Of<MonsterKilled>().Any(k => k.Monster == monster), 50, "the kill");
        rig.Ticks(2);
        rig.Of<ExpGained>().ShouldContain(e => e.Player == follower && e.Monster == monster);
    }

    [Fact]
    public void Support_mode_stops_at_its_daily_cap_on_the_shared_usage_while_auto_battle_may_go_on()
    {
        var rig = new AutopilotRig(Content(s => s with { DailyLimitMinutes = 1 }));
        var (leader, follower) = (Party(rig, new GridCell(8, 6), new GridCell(6, 6)) is var p ? (p[0], p[1]) : default);
        rig.Support(follower, leader);
        rig.RunsTo(follower, AutopilotStops.TimeLimit, 700);
        rig.Get(follower).AutopilotUsage!.UsedMs.ShouldBeGreaterThanOrEqualTo(60_000);

        rig.Support(follower, leader);
        rig.Ticks(2);
        rig.Of<AutopilotRefused>().ShouldHaveSingleItem().Reason.ShouldBe(AutopilotReasons.TimeLimit);
        rig.Battle(follower);   // autopilot.daily_limit_minutes is 0 (none): the other modes go on with the same usage
        rig.Ticks(2);
        rig.Status(follower).Mode.ShouldBe(AutopilotModes.Running);
    }

    // ---- numbers from data and the search budget -------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void The_follow_distance_is_read_from_content(int cells)
    {
        var rig = new AutopilotRig(Content(s => s with { FollowDistanceCells = cells }));
        var (leader, follower) = (Party(rig, new GridCell(3, 6), new GridCell(2, 6)) is var p ? (p[0], p[1]) : default);
        rig.Support(follower, leader);
        rig.Ticks(3);
        Lead(rig, leader, follower, new GridCell(20, 6));
        rig.Ticks(40);
        var apart = Apart(rig, leader, follower);
        apart.ShouldBeLessThanOrEqualTo(cells);
        apart.ShouldBeGreaterThanOrEqualTo(Math.Max(1, cells - 2), "it stops once within the distance, not on the leader");
    }

    [Theory]
    [InlineData(50, null, false)]   // the content's share: 50% does not heal a member at 60%
    [InlineData(70, null, true)]    // 70% does
    [InlineData(50, 80, true)]      // the player's own share wins
    public void The_heal_share_is_the_contents_unless_the_player_chose_one(int content, int? chosen, bool heals)
    {
        var rig = new AutopilotRig(Content(s => s with { HealBelowPercent = content }));
        var (leader, healer) = (Party(rig, new GridCell(8, 6), new GridCell(6, 6)) is var p ? (p[0], p[1]) : default);
        rig.Learn(healer, Mend);
        Hurt(rig, leader, 60);
        rig.Support(healer, leader, chosen, false, Mend);
        rig.Ticks(30);
        rig.Of<SkillRequested>().Any(e => e.Caster == healer).ShouldBe(heals);
    }

    [Fact]
    public void Many_followers_share_the_search_budget()
    {
        var rig = new AutopilotRig(Content(autopilot: a => a with { SearchesPerTick = 2 }), questSystem: false);
        // Twelve followers after one leader (the roster is written by hand here: the party service's cap of five is not the point).
        var cells = Enumerable.Range(0, 13).Select(i => new GridCell(2 + i % 4, 2 + i / 4)).ToArray();
        var players = Party(rig, cells);
        var followers = players.Skip(1).ToList();
        foreach (var f in followers) rig.Support(f, players[0]);
        rig.Ticks(3);

        long before = rig.Autopilots.Sum(a => a.Searches), most = 0;
        foreach (var to in new GridCell[] { new(25, 3), new(25, 9), new(5, 9) })
        {
            rig.Send(new MoveTo(players[0], to));
            for (var i = 0; i < 120; i++)
            {
                var start = rig.Autopilots.Sum(a => a.Searches);
                rig.Ticks();
                most = Math.Max(most, rig.Autopilots.Sum(a => a.Searches) - start);
            }
        }
        most.ShouldBeLessThanOrEqualTo(2, "every run of the instance shares autopilot.searches_per_tick");
        (rig.Autopilots.Sum(a => a.Searches) - before).ShouldBeGreaterThan(0);
        foreach (var f in followers) Apart(rig, players[0], f).ShouldBeLessThanOrEqualTo(rig.Content.Balance.Support.FollowDistanceCells, "each one still keeps up");
    }
}
