using Game.Content.Loading;
using Game.Content.Simulation;
using Game.Shared.Definitions;
using Game.Shared.Effects;

namespace Game.Tests.Golden;

/// <summary>
/// T-1069: Sinag Central Station and Train Depot (levels 35 to 50), measured with the seeded duel of <see cref="RooftopBalanceTests"/> (2,000 fights, seed 1,
/// skills by the duel rotation). Five on-level characters stand for the map's players, one per archetype, each in its job's real kit (job level = base level - 6,
/// a skill point a job level spent five at a time down the job's list), dressed as <see cref="GearTierBalanceTests"/> dresses the 35-50 tier (T-1071): the
/// tier's weapon of the job's type at +3, the Night Line Overcoat +3, the tier's cap, poncho, visor, boots and card, the empty-slot mask, the tier's shield for
/// the tank and the job's level-10 accessory for the others. The station is the tier's map, so this is the gear its players have.
/// <para>What the duel cannot see is put in as a stand-in where it is a number: the Signal Light's Stop, once a hit has thrown it to red, holds Red Signal on
/// every player within its aura (damage dealt lower, read from the status), and a duel's player stands within it unless its weapon shoots from farther (the
/// bow). A blink, a knockback, a pull, a chain's second target, a stun that the next hit breaks, a zone to step out of, the SP the pass drains from a pool a
/// duel does not empty, and a second player are outside it; the server tests of <c>StationMapTests</c> run those. Numbers: docs/BALANCING.md section 18.</para>
/// </summary>
public class StationBalanceTests
{
    private const int Fights = 2000;
    private const ulong Seed = 1;
    private const double Overhead = 8, DeathSeconds = 30;   // as in T-404's time to level 10
    private const string StandIn = "standin:t1069";

    private const string Tank = "job.warden", Melee = "job.sales_marketing", Ranged = "job.procurement", Caster = "job.spellbinder", Healer = "job.company_nurse";
    private static readonly string[] Jobs = [Tank, Melee, Ranged, Caster, Healer];

    private const string Signal = "monster.signal_light", Coach = "monster.derailed_coach", LastTrip = "monster.last_trip";

    private static readonly Lazy<BalanceSimulator> Content = new(() =>
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Game.sln"))) dir = dir.Parent;
        if (dir == null) throw new InvalidOperationException("Game.sln not found above " + AppContext.BaseDirectory);
        var result = ContentLoader.Load(Path.Combine(dir.FullName, "content"));
        result.Errors.ShouldBeEmpty(string.Join("\n", result.Errors));
        return new BalanceSimulator(result.Database!);
    });

    /// <summary>The stat weights and skill lists of <see cref="RooftopBalanceTests"/>, the tier's weapon for the job, and the job's level-10 accessory (the tank carries the tier's shield).</summary>
    private sealed record Build(IReadOnlyDictionary<string, int> Weights, string[] SkillOrder, string Weapon, string OffHand);

    private static readonly IReadOnlyDictionary<string, Build> Builds = new Dictionary<string, Build>
    {
        [Tank] = new(new Dictionary<string, int> { ["str"] = 2, ["vit"] = 1 }, ["skill.twin_strike", "skill.tough_body", "skill.thick_skin"], "item.track_gauge_blade", "item.barrier_gate_shield"),
        [Melee] = new(new Dictionary<string, int> { ["str"] = 2, ["agi"] = 1, ["vit"] = 1 }, ["skill.cold_call", "skill.commission_driven", "skill.overpromise"], "item.ticket_punch_daggers", "item.megaphone"),
        [Ranged] = new(new Dictionary<string, int> { ["dex"] = 2, ["str"] = 1, ["vit"] = 1 }, ["skill.canvass_and_bid", "skill.bulk_order_barrage", "skill.wholesale_master"], "item.fare_scanner_bow", "item.crate_backpack"),
        [Caster] = new(new Dictionary<string, int> { ["int"] = 2, ["dex"] = 1, ["vit"] = 2 }, ["skill.ember_bolt", "skill.infinite_loop", "skill.mana_font"], "item.signal_lamp_staff", "item.dual_monitor_cape"),
        [Healer] = new(new Dictionary<string, int> { ["int"] = 2, ["vit"] = 1 }, ["skill.gamot_bless", "skill.iv_drip_tether", "skill.bedside_manner"], "item.signal_lamp_staff", "item.first_aid_kit"),
    };

    private const string Body = "item.night_line_overcoat";
    private static readonly string[] Worn = ["item.conductor_cap", "item.commuter_poncho", "item.signal_lens_visor", "item.platform_boots", "item.commute_mask", "item.stored_value_card"];

    /// <summary>An on-level character of the job in the 35-50 tier's gear.</summary>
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
        var gear = new List<GearPiece> { new(sim.Db.Items.Get(Body), 3) };
        gear.AddRange(Worn.Select(id => new GearPiece(sim.Db.Items.Get(id), 0)));
        gear.Add(new GearPiece(sim.Db.Items.Get(build.OffHand), 0));
        return sim.Character(job, level, weights: build.Weights, weaponId: build.Weapon, refine: 3, gear: gear, jobLevel: jobLevel, skills: skills);
    }

    // ---- the stand-in for what a duel does not run (it reads its numbers from the content it stands for) ----

    /// <summary>The Signal Light's red state: the aura of the status its Proceed's trigger puts on it, and the flat damage-dealt change that aura holds.</summary>
    private static (int Radius, double DamageDealt) RedSignal()
    {
        var db = Content.Value.Db;
        var proceed = db.Skills.Get("skill.signal_proceed").Effects.OfType<ApplyStatusEffect>().Single();
        var stop = db.Statuses.Get(proceed.StatusId).Triggers.ShouldHaveSingleItem().Effects.OfType<ApplyStatusEffect>().Single();
        var aura = db.Statuses.Get(stop.StatusId).Auras.ShouldHaveSingleItem();
        var modifier = db.Statuses.Get(aura.StatusId).OnApply.OfType<ModifyStatEffect>().ShouldHaveSingleItem().Modifier;
        (modifier.Stat, modifier.Op).ShouldBe(("damage_dealt", ModifierOp.Flat));
        return (aura.Radius, double.Parse(modifier.Value, System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>A fight against the monster with what its map mechanic does to the player put in as a number (see the class summary).</summary>
    private static (DuelResult Result, double HpLeftOfFullHp) Fight(string job, int level, string monsterId)
    {
        var sim = Content.Value;
        var c = Character(job, level);
        var full = c.Sheet.GetInt("max_hp");
        if (monsterId == Signal)
        {
            var (radius, dealt) = RedSignal();
            if ((c.Weapon?.Equip?.AttackRange ?? 1) <= radius) c.Sheet.Modifiers.Add(StandIn, "damage_dealt", ModifierOp.Flat, dealt);
        }
        c.Sheet.Refresh();
        var r = Duel.Run(sim, c, sim.Db.Monsters.Get(monsterId), Fights, Seed);
        return (r, r.MeanHpLeftFractionOnWin * r.PlayerHp / full);
    }

    /// <summary>EXP per minute of killing one monster, by the T-404 arithmetic: seconds per kill = (8 + p (fight + rest) + (1 - p) 30) / p.</summary>
    private static double ExpPerMinute(string job, int level, string monsterId)
    {
        var sim = Content.Value;
        var c = Character(job, level);
        var m = sim.Db.Monsters.Get(monsterId);
        var (r, hpLeft) = Fight(job, level, monsterId);
        var regen = c.Sheet.Get("hp_regen");
        var lost = (1 - hpLeft) * c.Sheet.GetInt("max_hp");
        var rest = lost > 0.5 && regen > 0 ? sim.Db.Balance.Regen.OutOfCombatDelayMs / 1000.0 + lost / regen : 0;
        var seconds = (Overhead + r.WinRate * (r.MeanSecondsOnWin + rest) + (1 - r.WinRate) * DeathSeconds) / r.WinRate;
        return m.BaseExp * 60 / seconds;
    }

    public static TheoryData<string, int, double, double, double, double, double, double> Ladder => new()
    {
        // monster, level; the tank's win rate, HP left on a win and EXP per minute; the melee job's
        { "monster.demagnetized_pass", 36, 0.892, 0.361018, 3755.74, 0.729, 0.288829, 3198.80 },
        { "monster.ticket_machine", 37, 0.814, 0.150539, 3866.20, 0.5435, 0.178640, 3554.27 },
        { "monster.closing_door", 39, 0.8395, 0.169235, 4197.81, 0.5825, 0.148565, 3828.85 },
        { "monster.overstuffed_backpack", 41, 0.8555, 0.131431, 4558.43, 0.422, 0.119480, 3974.00 },
        { "monster.platform_rat", 42, 0.8685, 0.344526, 4672.41, 0.679, 0.228288, 3946.15 },
        { "monster.maintenance_cart", 44, 0.843, 0.170364, 5046.02, 0.654, 0.170896, 5026.43 },
        { "monster.third_rail_spark", 46, 0.8715, 0.225948, 5398.66, 0.638, 0.201541, 5169.64 },
        { "monster.signal_light", 47, 0.893, 0.162075, 5554.78, 0.491, 0.127574, 5095.96 },
        { "monster.track_switch", 49, 0.895, 0.192609, 5926.74, 0.6015, 0.154418, 5663.95 },
    };

    /// <summary>
    /// Each of the nine monsters that are no elite, at its own level, with its map mechanic's stand-in. The retune (BALANCING §16): a tank in the tier's gear wins
    /// 80 to 90 % and a won fight costs it more than 60 % of its HP; the melee job wins 40 to 80 %, never more than the tank; the tank's blows take 10 to 25
    /// seconds (the rats, a pack of three or four, the least).
    /// </summary>
    [Theory]
    [MemberData(nameof(Ladder))]
    public void An_on_level_fight_in_the_tier_s_gear_is_won_80_to_90_percent_by_the_tank_and_less_often_by_the_melee_job(string monster, int level, double tankWin,
        double tankHpLeft, double tankRate, double meleeWin, double meleeHpLeft, double meleeRate)
    {
        Content.Value.Db.Monsters.Get(monster).Level.ShouldBe(level);
        var (t, tHp) = Fight(Tank, level, monster);
        t.WinRate.ShouldBeInRange(0.80, 0.90, "the owner's retune: not 99-100 %");
        t.WinRate.ShouldBe(tankWin, 1e-9);
        tHp.ShouldBe(tankHpLeft, 1e-4);
        tHp.ShouldBeLessThan(0.4, "a won fight costs the tank most of its HP");
        t.ExpectedSeconds.ShouldBeInRange(10, 25, "the tank's blows alone take that long");
        ExpPerMinute(Tank, level, monster).ShouldBe(tankRate, 0.01);

        var (d, dHp) = Fight(Melee, level, monster);
        d.WinRate.ShouldBeInRange(0.40, 0.80);
        d.WinRate.ShouldBe(meleeWin, 1e-9);
        d.WinRate.ShouldBeLessThan(t.WinRate, "the tank has the easier time of it");
        dHp.ShouldBe(meleeHpLeft, 1e-4);
        ExpPerMinute(Melee, level, monster).ShouldBe(meleeRate, 0.01);
    }

    public static TheoryData<int, string, double, double, double, double, double> Archetypes => new()
    {
        // character level, monster (within three levels below it); win rates of the tank, melee, ranged, caster and healer
        { 36, "monster.demagnetized_pass", 0.892, 0.729, 1, 1, 0 },
        { 43, "monster.overstuffed_backpack", 0.972, 0.781, 0.9, 0, 0 },
        { 43, "monster.platform_rat", 0.9105, 0.7515, 1, 1, 0 },
        { 50, "monster.signal_light", 0.987, 0.8545, 0.9985, 0.4265, 0 },
        { 50, "monster.track_switch", 0.958, 0.7445, 0.9685, 0, 0 },
    };

    /// <summary>
    /// Characters of level 36, 43 and 50 of each archetype against the map's monsters of their level window, pinned. The tank and the melee job win every one of
    /// them (60 % and 40 % at least, the bands of BALANCING §15), and the blows of the tank, the melee and the ranged job take at most 25 seconds. The healer
    /// wins none alone: it is the party's.
    /// </summary>
    [Theory]
    [MemberData(nameof(Archetypes))]
    public void Characters_of_level_36_43_and_50_of_each_archetype_against_the_monsters_of_their_level(int level, string monster, double tank, double melee,
        double ranged, double caster, double healer)
    {
        Content.Value.Db.Monsters.Get(monster).Level.ShouldBeInRange(level - 3, level);
        var expected = new Dictionary<string, double> { [Tank] = tank, [Melee] = melee, [Ranged] = ranged, [Caster] = caster, [Healer] = healer };
        var results = expected.Keys.ToDictionary(job => job, job => Fight(job, level, monster).Result);
        foreach (var (job, rate) in expected) results[job].WinRate.ShouldBe(rate, 1e-9, job);
        results[Tank].WinRate.ShouldBeGreaterThanOrEqualTo(0.60);
        results[Melee].WinRate.ShouldBeGreaterThanOrEqualTo(0.40);
        foreach (var job in new[] { Tank, Melee, Ranged }) results[job].ExpectedSeconds.ShouldBeLessThanOrEqualTo(25, job + ": its blows take that long");
        results[Healer].WinRate.ShouldBe(0, "a healer is not a solo hunter here");
    }

    /// <summary>The ranged job and the caster each have a fair fight (40 % or better) in every level window: the soft and the slow for the bow, the ones its fire suits for the caster.</summary>
    [Fact]
    public void The_ranged_job_and_the_caster_have_a_fight_of_their_own_at_every_level()
    {
        foreach (var level in new[] { 36, 43, 50 })
        {
            var window = Archetypes.Select(row => ((int)row[0], (string)row[1])).Where(r => r.Item1 == level).Select(r => r.Item2).ToList();
            window.ShouldNotBeEmpty();
            window.Max(m => Fight(Ranged, level, m).Result.WinRate).ShouldBeGreaterThanOrEqualTo(0.40, "ranged at " + level);
            window.Max(m => Fight(Caster, level, m).Result.WinRate).ShouldBeGreaterThanOrEqualTo(0.40, "caster at " + level);
        }
    }

    /// <summary>
    /// The two elites are rare and need a party: no on-level character of any archetype wins one alone. The stand-in for a party is the tank against a copy with
    /// its share of the HP, taking every hit: the Derailed Coach Car is a fight for three (the tank wins against a third, never against a half), The Last Trip one
    /// for four. The coach's recharging shield and the death it cheats, and the stacking Fare Evasion on the one The Last Trip fights, run in the duel too; the
    /// charge across the platform and a second player to hand it over to are the server tests'.
    /// </summary>
    [Fact]
    public void The_elites_are_party_fights()
    {
        var db = Content.Value.Db;
        foreach (var (id, level, party) in new[] { (Coach, 48, 3), (LastTrip, 50, 4) })
        {
            var elite = db.Monsters.Get(id);
            (elite.Level, elite.Boss).ShouldBe((level, false), id);
            foreach (var job in Jobs)
                Duel.Run(Content.Value, Character(job, level), elite, Fights, Seed).WinRate.ShouldBe(0, id + ": " + job + " alone");
            Duel.Run(Content.Value, Character(Tank, level), Share(elite, party), Fights, Seed).WinRate.ShouldBeInRange(0.65, 0.9, id + ": a party of " + party);
            Duel.Run(Content.Value, Character(Tank, level), Share(elite, party - 1), Fights, Seed).WinRate.ShouldBeLessThan(0.25, id + ": one member fewer");
        }
        Duel.Run(Content.Value, Character(Tank, 48), Share(db.Monsters.Get(Coach), 3), Fights, Seed).WinRate.ShouldBe(0.837, 1e-9);
        Duel.Run(Content.Value, Character(Tank, 50), Share(db.Monsters.Get(LastTrip), 4), Fights, Seed).WinRate.ShouldBe(0.854, 1e-9);
        db.Monsters.Get(Coach).Immovable.ShouldBeTrue();
        db.Monsters.Get(Coach).HitRadius.ShouldBe(1, "a 3 x 3 body: a coach car about five long");
        db.Monsters.Get(LastTrip).Ai.TauntResist.ShouldBe(0.5);
    }

    private static MonsterDef Share(MonsterDef elite, int party) =>
        elite with { Stats = new Dictionary<string, double>(elite.Stats) { ["max_hp"] = Math.Floor(elite.Stats["max_hp"] / party) } };

    /// <summary>
    /// Moving up from the rooftop pays from the first monster: an L36 tank in the tier's gear earns more a minute from the Demagnetized Pass than the rooftop's
    /// last step paid an L34 tank (its Blue Screen Bot, RooftopBalanceTests' ladder). Each step up the station's ladder pays the tank more than the one before,
    /// and a level takes a little longer each time, never a wall: 18 minutes at 36, 22.4 at 49 (the rooftop's last was 17.6). The levels the curve is checked
    /// at: 40 (the Closing Train Door, 19.6 minutes: 261,700 EXP an hour) and 47 (the Third-Rail Spark, 21.1 minutes: 344,600 an hour).
    /// </summary>
    [Fact]
    public void Exp_per_minute_starts_above_the_rooftop_and_rises_with_every_step()
    {
        var rooftop = RooftopBalanceTests.Ladder.Last();
        ((string)rooftop[0], (int)rooftop[1]).ShouldBe(("monster.blue_screen_bot", 34));
        var last = (double)rooftop[4];
        var table = Content.Value.Db.ExpTables.Get(Content.Value.Db.Balance.Progression.BaseExpTableId);
        var minutes = new List<double>();
        foreach (var row in Ladder)
        {
            var (monster, level) = ((string)row[0], (int)row[1]);
            var rate = ExpPerMinute(Tank, level, monster);
            rate.ShouldBeGreaterThan(last, monster);
            last = rate;
            minutes.Add(table.Exp[level - 1] / rate);
        }
        minutes[0].ShouldBeInRange(15, 20, "the rooftop's last level took 17.6");
        minutes[^1].ShouldBeInRange(18, 25);
        for (var i = 1; i < minutes.Count; i++) minutes[i].ShouldBeInRange(minutes[i - 1], minutes[i - 1] * 1.3);

        foreach (var (level, monster, perHour) in new[] { (40, "monster.closing_door", 261_679.0), (47, "monster.third_rail_spark", 344_558.0) })
        {
            var hour = ExpPerMinute(Tank, level, monster) * 60;
            hour.ShouldBe(perHour, 1);
            (table.Exp[level - 1] / (hour / 60)).ShouldBeInRange(15, 25, "minutes for level " + level);
        }
    }

    /// <summary>
    /// Every monster's own table and the shared tier 5 supplies; its first entry one of the five station materials (T-1071's items, which drop here now), every
    /// material dropped somewhere on the map and worth more the further in it drops; no equipment (the 35-50 gear is the catalogue's and the requisitions').
    /// </summary>
    [Fact]
    public void Drops_resolve_to_the_station_materials_and_the_shared_supplies()
    {
        var db = Content.Value.Db;
        var materials = new[] { "item.punched_ticket", "item.door_seal_rubber", "item.rail_grease", "item.pantograph_shoe", "item.signal_lens" };
        var roster = Ladder.Select(r => (string)r[0]).Concat([Coach, LastTrip]).ToList();
        foreach (var id in roster)
        {
            var monster = db.Monsters.Get(id);
            monster.DropTableIds.ShouldBe(["drop." + id["monster.".Length..], "drop.tier5_supplies"], id);
            monster.JobExp.ShouldBe((long)Math.Round(monster.BaseExp * 0.65 / 5) * 5, id + ": job EXP keeps its ratio to base EXP (about 0.65)");
            var own = db.Drops.Get(monster.DropTableIds[0]);
            materials.ShouldContain(own.Entries[0].ItemId, id + ": its first entry is one of the five materials");
            own.Entries.ShouldAllBe(e => db.Items.Get(e.ItemId).Kind != ItemKind.Equip, id);
        }
        foreach (var material in materials)
        {
            var item = db.Items.Get(material);
            (item.Kind, item.SellPrice > 0, item.BuyPrice).ShouldBe((ItemKind.Material, true, 0L), material);
            item.IconAssetKey.ShouldBe("icon." + material);
            roster.Where(m => db.Drops.Get(db.Monsters.Get(m).DropTableIds[0]).Entries.Any(e => e.ItemId == material)).ShouldNotBeEmpty(material + " drops on this map");
        }
        materials.Select(m => db.Items.Get(m).SellPrice).ShouldBeInOrder();

        // Tier 5 is tier 4 a step up: the same consumables and the refine material, each a little more often.
        var tier4 = db.Drops.Get("drop.tier4_supplies");
        var tier5 = db.Drops.Get("drop.tier5_supplies");
        tier5.Entries.Select(e => e.ItemId).ShouldBe(tier4.Entries.Select(e => e.ItemId));
        foreach (var e in tier5.Entries) e.Chance.ShouldBeGreaterThan(tier4.Entries.Single(t => t.ItemId == e.ItemId).Chance, e.ItemId);
    }

    /// <summary>Every skill a player should react to takes at least 800 ms to cast (the skill's time times the monster's own <c>cast_time_mod</c>), as on the rooftop.</summary>
    [Fact]
    public void Every_skill_to_react_to_winds_up_for_at_least_800_ms()
    {
        var sim = Content.Value;
        foreach (var id in Ladder.Select(r => (string)r[0]).Concat([Coach, LastTrip]))
        {
            var monster = sim.Db.Monsters.Get(id);
            var sheet = sim.Monster(monster);
            foreach (var entry in monster.Ai.Skills)
            {
                var skill = sim.Db.Skills.Get(entry.SkillId);
                if (skill.Target.Range == 0 && skill.Target.Friendly) continue;   // a buff on itself: nothing to react to
                var ms = double.Parse(skill.CastTimeMs, System.Globalization.CultureInfo.InvariantCulture) * sheet.Get("cast_time_mod");
                ms.ShouldBeGreaterThanOrEqualTo(800, id + " " + entry.SkillId);
            }
        }
    }
}
