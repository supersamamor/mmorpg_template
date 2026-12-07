using Game.Content.Loading;
using Game.Content.Simulation;
using Game.Shared.Definitions;

namespace Game.Tests.Golden;

/// <summary>
/// T-1018: the boss roster (levels 15 to 30), measured with the same seeded duel as the skywalk's ladder (<see cref="SkywalkBalanceTests"/>): 2,000 fights, seed 1,
/// the same three on-level characters (a Customer Service tank, a Sales and Marketing damage job, a Company Nurse) in the same gear: what the first maps drop
/// and the store sells, since the game has no equipment tier above it yet. What is asserted: no on-level character wins any boss alone; a boss is a party's
/// fight. Numbers: docs/BALANCING.md section 8.
/// <para><b>The stand-in for a party, and what it is not.</b> A duel is one character against one monster, so a party cannot be fought. As the skywalk's elite is
/// measured against a copy with half its HP for two attackers, a boss is measured against a copy with a quarter of its HP for four (a fifth, for the dragon's
/// five): the tank still takes every hit and nobody heals it. That is harsher than a party in one way (no nurse, no potion, no shield from an accountant) and
/// kinder in three: the duel runs **no phases** (no enrage stack, no summoned monster, no phase skill), a skill unlocked by a phase is never cast, and everything
/// that needs a second player or a map is outside it (a chain, a pull, a zone to step out of, an aura on those near, a blink away, a taunt that fails, the hit back
/// on a second melee attacker). So these numbers say that the plain exchange of blows is a fight four on-level characters can win and three usually cannot;
/// they do not say how hard the mechanics make it. Those are tested one by one on the server (<c>BossRosterTests</c>).</para>
/// </summary>
public class BossBalanceTests
{
    private const int Fights = 2000;
    private const ulong Seed = 1;
    private const string Tank = "job.warden", Damage = "job.sales_marketing", Support = "job.company_nurse";

    private static readonly Lazy<BalanceSimulator> Content = new(() =>
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Game.sln"))) dir = dir.Parent;
        if (dir == null) throw new InvalidOperationException("Game.sln not found above " + AppContext.BaseDirectory);
        var result = ContentLoader.Load(Path.Combine(dir.FullName, "content"));
        result.Errors.ShouldBeEmpty(string.Join("\n", result.Errors));
        return new BalanceSimulator(result.Database!);
    });

    private sealed record Build(IReadOnlyDictionary<string, int> Weights, string Weapon, string Extra, string[] SkillOrder);

    private static readonly IReadOnlyDictionary<string, Build> Builds = new Dictionary<string, Build>
    {
        [Tank] = new(new Dictionary<string, int> { ["str"] = 2, ["vit"] = 1 }, "item.iron_blade", "item.noise_headset", ["skill.twin_strike", "skill.tough_body", "skill.thick_skin"]),
        [Damage] = new(new Dictionary<string, int> { ["str"] = 2, ["agi"] = 1, ["vit"] = 1 }, "item.ring_light_daggers", "item.megaphone",
            ["skill.cold_call", "skill.commission_driven", "skill.overpromise"]),
        [Support] = new(new Dictionary<string, int> { ["int"] = 2, ["vit"] = 1 }, "item.giant_thermometer", "item.first_aid_kit",
            ["skill.gamot_bless", "skill.iv_drip_tether", "skill.bedside_manner"]),
    };

    /// <summary>An on-level character of the job, built as the skywalk's tests build it: job level = base level - 6, skill points down the build's list five at a time.</summary>
    private static SimCharacter Character(string job, int level)
    {
        var sim = Content.Value;
        var build = Builds[job];
        var jobLevel = level - 6;
        var points = jobLevel - 1;
        var skills = new Dictionary<string, int>();
        foreach (var skill in build.SkillOrder)
        {
            var learned = Math.Min(5, points);
            if (learned > 0) skills[skill] = learned;
            points -= learned;
        }
        GearPiece[] gear =
        [
            new(sim.Db.Items.Get("item.padded_vest"), 3), new(sim.Db.Items.Get("item.leather_cap"), 0), new(sim.Db.Items.Get(build.Extra), 0),
        ];
        return sim.Character(job, level, weights: build.Weights, weaponId: build.Weapon, refine: 3, gear: gear, jobLevel: jobLevel, skills: skills);
    }

    private static DuelResult Fight(SimCharacter c, MonsterDef monster) => Duel.Run(Content.Value, c, monster, Fights, Seed);

    /// <summary>The boss as one of <paramref name="party"/> attackers meets it: that share of its HP, everything else its own.</summary>
    private static MonsterDef Share(MonsterDef boss, int party) =>
        boss with { Stats = new Dictionary<string, double>(boss.Stats) { ["max_hp"] = Math.Floor(boss.Stats["max_hp"] / party) } };

    public static TheoryData<string, int, int, double, int, double, double, double, double> Roster => new()
    {
        // boss, level, HP; seconds the tank alone would need; the party's size; the tank against its share: win rate and HP left; the damage job's win rate; the tank against the share of a party one smaller
        { "monster.ghosting_trainee", 15, 1300, 44.9, 4, 0.557, 0.220, 0.511, 0.1995 },
        { "monster.marites", 17, 1600, 45.6, 4, 0.6865, 0.204, 0.3055, 0.23 },
        { "monster.unmuted_micromanager", 19, 2000, 57.5, 4, 0.745, 0.257, 0.4705, 0.2375 },
        { "monster.karen", 20, 2200, 63.8, 4, 0.6595, 0.158, 0.2465, 0.086 },
        { "monster.per_my_last_email", 22, 2400, 59.8, 4, 0.74, 0.238, 0.387, 0.106 },
        { "monster.urgent_revision", 24, 2700, 81.0, 4, 0.637, 0.200, 0.197, 0.0785 },
        { "monster.sudden_scope_creep", 25, 3000, 80.7, 4, 0.689, 0.141, 0.1425, 0.059 },
        { "monster.gridlock_leviathan", 27, 3600, 101.4, 4, 0.915, 0.204, 0.331, 0.1235 },
        { "monster.tax_season_dragon", 30, 4000, 117.1, 5, 0.6745, 0.170, 0.125, 0.1405 },
    };

    /// <summary>No on-level character wins a boss alone, whatever its job; against its share of a party's work the tank wins more often than not, and a party one smaller mostly loses.</summary>
    [Theory]
    [MemberData(nameof(Roster))]
    public void A_boss_is_nobody_s_solo_fight_and_is_one_for_a_party(string id, int level, int hp, double soloSeconds, int party, double tankWin, double tankHpLeft,
        double damageWin, double smallerPartyWin)
    {
        var boss = Content.Value.Db.Monsters.Get(id);
        (boss.Level, boss.Boss, (int)boss.Stats["max_hp"]).ShouldBe((level, true, hp));

        foreach (var job in new[] { Tank, Damage, Support })
        {
            var solo = Fight(Character(job, level), boss);
            solo.WinRate.ShouldBe(0, job + " alone");
            solo.MeanSkillCasts.ShouldBeGreaterThan(0.9, id + " really uses its skills in the duel");
        }
        var alone = Fight(Character(Tank, level), boss);
        alone.ExpectedSeconds.ShouldBe(soloSeconds, 0.06);
        alone.ExpectedSeconds.ShouldBeGreaterThan(40, "auto-attacks alone would take the tank most of a minute or more, and it does not live a quarter of that");
        Fight(Character(Support, level), boss).ExpectedSeconds.ShouldBeGreaterThan(2 * alone.ExpectedSeconds, "a support job's hits are no way to kill a boss");

        var share = Share(boss, party);
        var tank = Fight(Character(Tank, level), share);
        tank.WinRate.ShouldBeInRange(0.55, 0.92, "winnable for a party, not a walk-over");
        tank.WinRate.ShouldBe(tankWin, 1e-9);
        tank.MeanHpLeftFractionOnWin.ShouldBe(tankHpLeft, 6e-4);
        tank.MeanHpLeftFractionOnWin.ShouldBeLessThan(0.3, "a won fight leaves the tank little: the party's healer has work");
        var damage = Fight(Character(Damage, level), share);
        damage.WinRate.ShouldBe(damageWin, 1e-9);
        damage.WinRate.ShouldBeLessThan(tank.WinRate, "whoever the boss turns on, the tank is the one to take it");
        Fight(Character(Support, level), share).WinRate.ShouldBeLessThan(0.05, "a party of support jobs is not a party for it");

        var smaller = Fight(Character(Tank, level), Share(boss, party - 1));
        smaller.WinRate.ShouldBe(smallerPartyWin, 1e-9);
        smaller.WinRate.ShouldBeLessThan(0.25, "one member short, the same fight is mostly lost");
    }

    /// <summary>
    /// Higher bosses have more HP while the characters' damage hardly grows (the gear is the same from 15 to 30), so the fights get longer with the level:
    /// about 11 seconds of four tanks' blows at level 15, 25 at level 27. HP, EXP and the trophy's price all rise with the level.
    /// </summary>
    [Fact]
    public void Hp_exp_and_fight_length_rise_with_the_level()
    {
        var db = Content.Value.Db;
        double lastHp = 0, lastExp = 0, first = 0, last = 0;
        foreach (var row in Roster)
        {
            var (id, level, party) = ((string)row[0], (int)row[1], (int)row[4]);
            var boss = db.Monsters.Get(id);
            boss.Stats["max_hp"].ShouldBeGreaterThan(lastHp, id);
            ((double)boss.BaseExp).ShouldBeGreaterThan(lastExp, id);
            (lastHp, lastExp) = (boss.Stats["max_hp"], boss.BaseExp);
            var seconds = Fight(Character(Tank, level), boss).ExpectedSeconds / party;
            seconds.ShouldBeInRange(10, 27, id + ": seconds of a party's blows, by the stand-in");
            if (first == 0) first = seconds;
            last = seconds;
        }
        first.ShouldBe(44.9 / 4, 0.02);
        last.ShouldBe(117.1 / 5, 0.02);
        last.ShouldBeGreaterThan(2 * first);
    }

    /// <summary>
    /// An inaanak alone is no fight (110 HP, a hit of 8): both characters win every duel with over 85% of their HP. The horde is fifteen that attack on sight,
    /// and fifteen deal 15 x 9.8 = about 147 HP a second to whoever stands among them at level 15 (192 HP): the pack is the boss. A duel is one monster, so the
    /// pack is not measured; the spawn test holds the fifteen together and the server test their slow.
    /// </summary>
    [Fact]
    public void An_inaanak_alone_is_no_fight_and_fifteen_at_once_are_a_tank_s_whole_hp_in_two_seconds()
    {
        var inaanak = Content.Value.Db.Monsters.Get("monster.christmas_inaanak");
        foreach (var job in new[] { Tank, Damage })
        {
            var r = Fight(Character(job, 15), inaanak);
            r.WinRate.ShouldBe(1);
            r.MeanHpLeftFractionOnWin.ShouldBeGreaterThan(0.85);
        }
        var tank = Character(Tank, 15);
        var one = Fight(tank, inaanak);
        var perSecond = one.MonsterAspd * one.MonsterHitChance * one.MonsterAvgHit;
        (15 * perSecond).ShouldBeInRange(0.6 * tank.Sheet.GetInt("max_hp"), 0.9 * tank.Sheet.GetInt("max_hp"));
        (inaanak.Ai.Aggressive, inaanak.Boss).ShouldBe((true, true));
        // The Manager on Duty, who is only ever met beside Karen, is no fight alone either: its work is the healing.
        Fight(Character(Tank, 20), Content.Value.Db.Monsters.Get("monster.manager_on_duty")).WinRate.ShouldBe(1);
    }
}
