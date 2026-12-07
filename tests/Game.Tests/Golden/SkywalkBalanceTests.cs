using Game.Content.Loading;
using Game.Content.Simulation;
using Game.Shared.Definitions;

namespace Game.Tests.Golden;

/// <summary>
/// T-1033: the Sinag Skywalk's eight monsters (levels 12 to 22), each tuned through the same seeded duel as the Hollow's (<see cref="HollowBalanceTests"/>): 2,000
/// fights, seed 1, skills used by the duel rotation. Two on-level characters stand for the map's players: a Customer Service (the tank: points by the str/vit
/// rule, Steel Ruler +3) and a Sales and Marketing (a damage job: str/agi/vit, Ring-Light Daggers +3), both in what the first maps drop and the store sells
/// (Aircon Jacket +3, Company Cap, and the job's level-10 off-hand or accessory), job level = base level - 6 as in the Hollow's tests, skill points down the
/// job's tree in order. Targets: every on-level fight is winnable but not trivial for the tank (60 to 85%) and harder for the damage job (40 to 65%, never
/// above the tank); a pigeon alone is no fight for either, because pigeons are met three at a time; the elite is nobody's solo fight. EXP per minute by the
/// T-404 arithmetic (<see cref="LevelingEstimate"/>) rises with the level and starts above the Hollow's best. Numbers: docs/BALANCING.md section 7.
/// What a duel cannot show is said where it matters: it is one character against one monster standing still, so a pack, a slow, a root, a knockback, a
/// taunt, an interrupt and a second player are outside it (the server tests of <c>SkywalkMapTests</c> cover the mechanics).
/// </summary>
public class SkywalkBalanceTests
{
    private const int Fights = 2000;
    private const ulong Seed = 1;
    private const double Overhead = 8, DeathSeconds = 30;   // as in T-404's time to level 10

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

    /// <summary>An on-level character of the job: job level = base level - 6, one skill point a job level above the first, spent down the build's list five at a time.</summary>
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

    private static DuelResult Fight(SimCharacter c, string monster) => Fight(c, Content.Value.Db.Monsters.Get(monster));

    /// <summary>EXP per minute of killing one monster, by the T-404 arithmetic: seconds per kill = (8 + p (fight + rest) + (1 - p) 30) / p.</summary>
    private static double ExpPerMinute(SimCharacter c, string monster)
    {
        var sim = Content.Value;
        var m = sim.Db.Monsters.Get(monster);
        var r = Fight(c, monster);
        var regen = c.Sheet.Get("hp_regen");
        var lost = (1 - r.MeanHpLeftFractionOnWin) * c.Sheet.GetInt("max_hp");
        var rest = lost > 0.5 && regen > 0 ? sim.Db.Balance.Regen.OutOfCombatDelayMs / 1000.0 + lost / regen : 0;
        var seconds = (Overhead + r.WinRate * (r.MeanSecondsOnWin + rest) + (1 - r.WinRate) * DeathSeconds) / r.WinRate;
        return m.BaseExp * 60 / seconds;
    }

    public static TheoryData<string, int, double, double, double, double, double, double> Ladder => new()
    {
        // monster, level; the tank's win rate, HP left on a win and EXP per minute; the damage job's
        { "monster.stray_umbrella", 12, 0.681, 0.435281, 777.39, 0.6065, 0.556781, 831.15 },
        { "monster.wet_floor_sign", 15, 0.8465, 0.240085, 1041.38, 0.5505, 0.20777, 711.82 },
        { "monster.exhaust_cloud", 16, 0.8205, 0.330669, 1130.55, 0.6305, 0.317997, 793.82 },
        { "monster.runaway_trolley", 17, 0.704, 0.254429, 1228.68, 0.5005, 0.201399, 794.08 },
        { "monster.cable_tangle", 19, 0.7965, 0.302344, 1435.89, 0.4425, 0.193496, 856.84 },
        { "monster.broken_turnstile", 20, 0.725, 0.156552, 1512.77, 0.447, 0.155255, 1081.04 },
    };

    /// <summary>Each solo monster at its own level: winnable but not trivial for the tank, harder for the damage job, and never a walk-over or a wall.</summary>
    [Theory]
    [MemberData(nameof(Ladder))]
    public void An_on_level_fight_is_winnable_for_the_tank_and_harder_for_the_damage_job(string monster, int level, double tankWin, double tankHpLeft, double tankRate,
        double damageWin, double damageHpLeft, double damageRate)
    {
        Content.Value.Db.Monsters.Get(monster).Level.ShouldBe(level);
        var tank = Character(Tank, level);
        var damage = Character(Damage, level);
        tank.Weapon!.Id.ShouldBe("item.iron_blade");
        damage.Weapon!.Id.ShouldBe("item.ring_light_daggers");

        var t = Fight(tank, monster);
        t.WinRate.ShouldBeInRange(0.60, 0.85);
        t.WinRate.ShouldBe(tankWin, 1e-9);
        t.MeanHpLeftFractionOnWin.ShouldBe(tankHpLeft, 1e-4);
        t.MeanHpLeftFractionOnWin.ShouldBeLessThan(0.6, "a won fight costs the tank a good part of its HP");
        ExpPerMinute(tank, monster).ShouldBe(tankRate, 0.01);

        var d = Fight(damage, monster);
        d.WinRate.ShouldBeInRange(0.40, 0.65);
        d.WinRate.ShouldBe(damageWin, 1e-9);
        d.WinRate.ShouldBeLessThan(t.WinRate, "the tank has the easier time of it");
        d.MeanHpLeftFractionOnWin.ShouldBe(damageHpLeft, 1e-4);
        ExpPerMinute(damage, monster).ShouldBe(damageRate, 0.01);
    }

    /// <summary>
    /// The pigeon (L13, 100 HP, atk 13) is weak alone on purpose: both characters win every duel with most of their HP. It is never met alone: six share one
    /// stretch of the lane and attack on sight, and three at once deal what one on-level monster does (3 x its hit is about a Runaway Trolley's). A duel is
    /// one monster, so the pack itself is not measured here; the spawn test of the map holds the six together.
    /// </summary>
    [Fact]
    public void A_pigeon_alone_is_no_fight_and_three_hit_like_one_on_level_monster()
    {
        foreach (var job in new[] { Tank, Damage })
        {
            var r = Fight(Character(job, 13), "monster.rush_pigeon");
            r.WinRate.ShouldBe(1);
            r.MeanHpLeftFractionOnWin.ShouldBeGreaterThan(0.8);
            r.MeanSecondsOnWin.ShouldBeLessThan(3, "one or two hits");
        }
        var tank = Character(Tank, 13);
        var pigeon = Fight(tank, "monster.rush_pigeon");
        var trolley = Fight(tank, "monster.runaway_trolley");
        double PerSecond(DuelResult r) => r.MonsterAspd * r.MonsterHitChance * r.MonsterAvgHit;
        (3 * PerSecond(pigeon)).ShouldBeInRange(0.9 * PerSecond(trolley), 1.5 * PerSecond(trolley));
        Content.Value.Db.Monsters.Get("monster.rush_pigeon").Ai.Aggressive.ShouldBeTrue();
    }

    /// <summary>
    /// The Stuck Escalator (L22, 900 HP, Safety Cover and Step Slam) is the map's elite: a party fight. What the duel shows honestly: no on-level character wins
    /// it alone, not the tank, not the damage job, and a support job (a Company Nurse with its heals) would need over a minute of hitting it and does not live
    /// that long. What it cannot show is two characters at once. Its stand-in: two attackers halve the fight, so the tank is put against a copy with half the
    /// HP while still taking every hit; it wins most of those, the damage job fewer. A taunt holding the escalator on the tank, the slam hitting both, heals
    /// and potions are outside the duel, as is the Analyst's strip of the shield (the server test of the map covers that one).
    /// </summary>
    [Fact]
    public void The_elite_is_nobody_s_solo_fight_and_is_one_for_two()
    {
        var elite = Content.Value.Db.Monsters.Get("monster.stuck_escalator");
        (elite.Level, elite.Boss, elite.Immovable).ShouldBe((22, false, true));
        foreach (var job in new[] { Tank, Damage, Support })
        {
            var solo = Fight(Character(job, 22), elite);
            solo.WinRate.ShouldBe(0, job + " alone");
            solo.MeanSkillCasts.ShouldBeGreaterThan(1.5, "it really casts its shield and its slam");
        }
        Fight(Character(Support, 22), elite).ExpectedSeconds.ShouldBeGreaterThan(60, "a support job's hits alone would take over a minute");

        var half = elite with { Stats = new Dictionary<string, double>(elite.Stats) { ["max_hp"] = elite.Stats["max_hp"] / 2 } };
        var tank = Fight(Character(Tank, 22), half);
        tank.WinRate.ShouldBe(0.782, 1e-9);
        tank.MeanHpLeftFractionOnWin.ShouldBe(0.209565, 1e-4);
        var damage = Fight(Character(Damage, 22), half);
        damage.WinRate.ShouldBe(0.465, 1e-9);
        Fight(Character(Support, 22), half).WinRate.ShouldBe(0, "two support jobs are still not a party for it");
    }

    /// <summary>Moving up to the skywalk pays from the first monster on, and each step up the ladder pays the tank more per minute than the one before.</summary>
    [Fact]
    public void Exp_per_minute_starts_above_the_hollow_s_best_and_rises_with_every_step()
    {
        var hollow = ExpPerMinute(Character(Tank, 12), "monster.duskwing_moth");
        hollow.ShouldBe(717.52, 0.01);
        var last = hollow;
        var table = Content.Value.Db.ExpTables.Get(Content.Value.Db.Balance.Progression.BaseExpTableId);
        var minutes = new List<double>();
        foreach (var row in Ladder)
        {
            var (monster, level) = ((string)row[0], (int)row[1]);
            var rate = ExpPerMinute(Character(Tank, level), monster);
            rate.ShouldBeGreaterThan(last, monster);
            last = rate;
            minutes.Add(table.Exp[level - 1] / rate);
        }
        // Minutes for the level each monster stands at, by killing only it: 8.2, 9.9, 10.4, 10.9, 11.9, 12.6. A level takes a little longer each time, never a wall.
        minutes[0].ShouldBeInRange(7, 10);
        minutes[^1].ShouldBeInRange(11, 15);
        for (var i = 1; i < minutes.Count; i++) minutes[i].ShouldBeInRange(minutes[i - 1], minutes[i - 1] * 1.3);
    }

    /// <summary>The ladder's EXP, the one material each monster drops, the shared supplies, and the map's spawns (the grid is generated from the authoring scene).</summary>
    [Fact]
    public void The_skywalk_ladder_drops_and_spawns()
    {
        var db = Content.Value.Db;
        var ladder = new (string Monster, int Level, long Exp, string Material)[]
        {
            ("monster.stray_umbrella", 12, 1750, "item.umbrella_rib"), ("monster.rush_pigeon", 13, 600, "item.pigeon_feather"), ("monster.wet_floor_sign", 15, 2500, "item.mop_head"),
            ("monster.exhaust_cloud", 16, 2300, "item.sooty_filter"), ("monster.runaway_trolley", 17, 2900, "item.trolley_caster"), ("monster.cable_tangle", 19, 3300, "item.tangled_earphones"),
            ("monster.broken_turnstile", 20, 4400, "item.turnstile_arm"), ("monster.stuck_escalator", 22, 6000, "item.escalator_step"),
        };
        var grid = db.GetGrid("map.skywalk");
        // T-1018: the map also holds the boss roster (BossBalanceTests); the ladder is its eight monsters that are no boss.
        grid.Spawns.Select(s => s.MonsterId).Where(id => !db.Monsters.Get(id).Boss).Distinct().ShouldBe(ladder.Select(l => l.Monster), ignoreOrder: true);
        foreach (var (id, level, exp, material) in ladder)
        {
            var monster = db.Monsters.Get(id);
            (monster.Level, monster.BaseExp).ShouldBe((level, exp), id);
            monster.JobExp.ShouldBe((long)Math.Round(exp * 0.65 / 5) * 5, id + ": job EXP keeps its ratio to base EXP (about 0.65)");
            monster.DropTableIds.Count.ShouldBe(2, id);
            monster.DropTableIds.ShouldContain("drop.tier3_supplies", id + ": the consumables of the shared table");
            var own = db.Drops.Get(monster.DropTableIds[0]);
            own.Entries[0].ItemId.ShouldBe(material, id);
            var item = db.Items.Get(material);
            (item.Kind, item.SellPrice > 0, item.BuyPrice).ShouldBe((ItemKind.Material, true, 0L), material + ": a material to sell, in no shop");
            db.Drops.All.Where(d => d.Entries.Any(e => e.ItemId == material)).Select(d => d.Id).ShouldBe([own.Id], material + " drops from its monster only");
            own.Entries.Select(e => e.ItemId).ShouldAllBe(i => db.Items.Get(i).Kind != ItemKind.Equip, id + ": no new equipment tier on this map");
        }
        // A material is worth more the higher its monster, and the refine material (the Upgrade Chip) is a small extra on four of them besides the shared table's.
        ladder.Select(l => db.Items.Get(l.Material).SellPrice).ShouldBeInOrder();
        db.Drops.All.Where(d => ladder.Any(l => "drop." + l.Monster["monster.".Length..] == d.Id) && d.Entries.Any(e => e.ItemId == "item.temper_shard")).Count().ShouldBe(4);
        ladder.ShouldAllBe(l => !db.Monsters.Get(l.Monster).Boss, "the elite is not a boss: auto-battle fights it like anything else within its level limit");
    }
}
