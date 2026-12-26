using Game.Content.Loading;
using Game.Content.Simulation;
using Game.Shared.Definitions;

namespace Game.Tests.Golden;

/// <summary>
/// T-1071: the two gear tiers (22-35 and 35-50) measured with the seeded duel of <see cref="RooftopBalanceTests"/> (2,000 fights, seed 1, skills by the duel
/// rotation), with its five archetypes and their real kits (job level = base level - 6, skill points down the job's list five at a time, the weapon +3):
/// the tank (Customer Service), melee (Sales and Marketing), ranged (Procurement), caster (Software Developer) and healer (Company Nurse).
/// <para><b>The tier's gear.</b> The tier's weapon of the job's type at +3, its requisition body at +3, its hat, garment, goggles or visor, shoes and
/// accessory, the empty-slot mask (T-1041) for <c>head_low</c> (the tier's own masks are rare drops, not counted on), the tier's shield for the tank and
/// the job's level-10 accessory for the others. The level-10 kit of <see cref="RooftopBalanceTests"/> is the comparison.</para>
/// <para><b>Level 28</b> fights the rooftop's monsters of its window (25 to 28) with their map mechanic as RooftopBalanceTests puts it in (the Water Tank's
/// Soaked within two cells). <b>Level 42</b> has no map yet (#1069): it fights <b>stand-ins</b>, the rooftop's own monsters moved up 14 levels along the
/// rooftop ladder's own curve (see <see cref="Raised"/>), so the dish, the compressor and the tank arrive at 39, 41 and 42, keeping their skills and mechanic.</para>
/// <para><b>The bands</b> are the archetype bands of BALANCING §15: the tank wins 60% or more and the melee job 40% or more of every fight of its window,
/// the blows of the tank, melee and ranged take at most 25 seconds, the ranged job and the caster each have a fight of 40% or better, the healer wins none
/// alone. On top: a won fight still costs the tank a third of its HP or more (the gear is an upgrade, not a free win), the tier is at least as good as the
/// gear below it for every archetype, and at 42 the level-10 kit misses the tank band, which is why the tier exists. Numbers: BALANCING.md §16.</para>
/// </summary>
public class GearTierBalanceTests
{
    private const int Fights = 2000;
    private const ulong Seed = 1;
    private const string StandIn = "standin:t1071";

    /// <summary>How far the stand-ins are moved up: the rooftop's 22 to 34 become 36 to 48, inside the 35-50 tier.</summary>
    private const int StandInLevels = 14;

    private const string Tank = "job.warden", Melee = "job.sales_marketing", Ranged = "job.procurement", Caster = "job.spellbinder", Healer = "job.company_nurse";
    private static readonly string[] Jobs = [Tank, Melee, Ranged, Caster, Healer];

    private static readonly Lazy<BalanceSimulator> Content = new(() =>
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Game.sln"))) dir = dir.Parent;
        if (dir == null) throw new InvalidOperationException("Game.sln not found above " + AppContext.BaseDirectory);
        var result = ContentLoader.Load(Path.Combine(dir.FullName, "content"));
        result.Errors.ShouldBeEmpty(string.Join("\n", result.Errors));
        return new BalanceSimulator(result.Database!);
    });

    /// <summary>The stat weights and skill lists of <see cref="RooftopBalanceTests"/>, and the job's level-10 accessory (the tank carries a shield instead).</summary>
    private sealed record Build(IReadOnlyDictionary<string, int> Weights, string[] SkillOrder, string? JobAccessory);

    private static readonly IReadOnlyDictionary<string, Build> Builds = new Dictionary<string, Build>
    {
        [Tank] = new(new Dictionary<string, int> { ["str"] = 2, ["vit"] = 1 }, ["skill.twin_strike", "skill.tough_body", "skill.thick_skin"], null),
        [Melee] = new(new Dictionary<string, int> { ["str"] = 2, ["agi"] = 1, ["vit"] = 1 }, ["skill.cold_call", "skill.commission_driven", "skill.overpromise"], "item.megaphone"),
        [Ranged] = new(new Dictionary<string, int> { ["dex"] = 2, ["str"] = 1, ["vit"] = 1 }, ["skill.canvass_and_bid", "skill.bulk_order_barrage", "skill.wholesale_master"], "item.crate_backpack"),
        [Caster] = new(new Dictionary<string, int> { ["int"] = 2, ["dex"] = 1, ["vit"] = 2 }, ["skill.ember_bolt", "skill.infinite_loop", "skill.mana_font"], "item.dual_monitor_cape"),
        [Healer] = new(new Dictionary<string, int> { ["int"] = 2, ["vit"] = 1 }, ["skill.gamot_bless", "skill.iv_drip_tether", "skill.bedside_manner"], "item.first_aid_kit"),
    };

    /// <summary>A kit: each archetype's weapon, the tank's off-hand, the body piece (worn at +3) and the other worn pieces.</summary>
    private sealed record Kit(string Name, IReadOnlyDictionary<string, string> Weapons, string Shield, string Body, string[] Worn);

    /// <summary>What <see cref="RooftopBalanceTests"/> dresses its characters in: the level-10 weapons and off-hand, the store's armour and the empty-slot pieces.</summary>
    private static readonly Kit Level10 = new("level-10 kit",
        new Dictionary<string, string> { [Tank] = "item.iron_blade", [Melee] = "item.ring_light_daggers", [Ranged] = "item.purchase_order_cannon", [Caster] = "item.oak_staff", [Healer] = "item.giant_thermometer" },
        "item.noise_headset", "item.padded_vest",
        ["item.leather_cap", "item.office_blanket", "item.blue_light_glasses", "item.desk_tsinelas", "item.commute_mask"]);

    private static readonly Kit Tier22 = new("tier 22-35",
        new Dictionary<string, string> { [Tank] = "item.rack_rail_blade", [Melee] = "item.twin_box_cutters", [Ranged] = "item.label_gun_crossbow", [Caster] = "item.ergonomic_keyboard", [Healer] = "item.ergonomic_keyboard" },
        "item.rack_panel_shield", "item.cold_aisle_parka",
        ["item.facilities_hard_hat", "item.anti_static_drape", "item.safety_goggles", "item.safety_shoes", "item.commute_mask", "item.server_room_keycard"]);

    private static readonly Kit Tier35 = new("tier 35-50",
        new Dictionary<string, string> { [Tank] = "item.track_gauge_blade", [Melee] = "item.ticket_punch_daggers", [Ranged] = "item.fare_scanner_bow", [Caster] = "item.signal_lamp_staff", [Healer] = "item.signal_lamp_staff" },
        "item.barrier_gate_shield", "item.night_line_overcoat",
        ["item.conductor_cap", "item.commuter_poncho", "item.signal_lens_visor", "item.platform_boots", "item.commute_mask", "item.stored_value_card"]);

    private static SimCharacter Character(string job, int level, Kit kit)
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
        var gear = new List<GearPiece> { new(sim.Db.Items.Get(kit.Body), 3) };
        gear.AddRange(kit.Worn.Select(id => new GearPiece(sim.Db.Items.Get(id), 0)));
        gear.Add(new GearPiece(sim.Db.Items.Get(job == Tank ? kit.Shield : build.JobAccessory!), 0));
        foreach (var piece in gear) piece.Item.Equip!.MinBaseLevel.ShouldBeLessThanOrEqualTo(level, piece.Item.Id + " at " + level);
        return sim.Character(job, level, weights: build.Weights, weaponId: kit.Weapons[job], refine: 3, gear: gear, jobLevel: jobLevel, skills: skills);
    }

    /// <summary>The rooftop's nine monsters that are no elite, in level order: the ladder the stand-ins extend.</summary>
    private static readonly string[] Ladder = ["monster.rooftop_crow", "monster.drip_tray", "monster.satellite_dish", "monster.aircon_compressor", "monster.tank_overflow",
        "monster.feral_lan_cable", "monster.server_rack", "monster.ticket_queue", "monster.blue_screen_bot"];

    private static double Slope(IEnumerable<(double X, double Y)> points)
    {
        var p = points.ToList();
        var mx = p.Average(q => q.X);
        var my = p.Average(q => q.Y);
        return p.Sum(q => (q.X - mx) * (q.Y - my)) / p.Sum(q => (q.X - mx) * (q.X - mx));
    }

    /// <summary>
    /// A stand-in for a monster of the 35-50 maps: a rooftop monster moved up <paramref name="levels"/> levels along the rooftop ladder's own curve, read from
    /// the content. HP and ATK grow by the ladder's growth per level (a least-squares fit of their logarithm against the level over the nine monsters), DEF and
    /// MDEF by its average step per level (a straight-line fit); its level, hence its HIT and FLEE, rises with it. Skills, element, speed and mechanic stay.
    /// </summary>
    private static MonsterDef Raised(MonsterDef m, int levels)
    {
        var ladder = Ladder.Select(Content.Value.Db.Monsters.Get).ToList();
        double Growth(string stat) => Math.Exp(Slope(ladder.Select(x => ((double)x.Level, Math.Log(x.Stats[stat])))));
        double Step(string stat) => Slope(ladder.Select(x => ((double)x.Level, x.Stats[stat])));
        var stats = new Dictionary<string, double>(m.Stats)
        {
            ["max_hp"] = Math.Round(m.Stats["max_hp"] * Math.Pow(Growth("max_hp"), levels)),
            ["atk"] = Math.Round(m.Stats["atk"] * Math.Pow(Growth("atk"), levels)),
            ["def"] = Math.Round(m.Stats["def"] + Step("def") * levels),
            ["mdef"] = Math.Round(m.Stats["mdef"] + Step("mdef") * levels),
        };
        return m with { Level = m.Level + levels, Stats = stats };
    }

    /// <summary>The monster a character of that level fights: the rooftop's own at 28; at 42 the station's own, or a rooftop monster's stand-in.</summary>
    private static MonsterDef Opponent(int level, string monsterId)
    {
        var m = Content.Value.Db.Monsters.Get(monsterId);
        // T-1069: a monster of the 35-50 tier's own map (the station) is itself; a rooftop monster at 42 is its stand-in, as before.
        return level >= 35 && m.Level < 35 ? Raised(m, StandInLevels) : m;
    }

    private static int AuraRadius(string monsterId)
    {
        var db = Content.Value.Db;
        var radius = 0;
        foreach (var entry in db.Monsters.Get(monsterId).Ai.Skills)
            foreach (var effect in db.Skills.Get(entry.SkillId).Effects.OfType<ApplyStatusEffect>())
                foreach (var aura in db.Statuses.Get(effect.StatusId).Auras)
                    radius = Math.Max(radius, aura.Radius);
        return radius;
    }

    /// <summary>A duel with the map mechanic of the window's monsters put in as RooftopBalanceTests does: the Water Tank's Soaked on whoever fights within its aura.</summary>
    private static (DuelResult Result, double HpLeftOfFullHp) Fight(string job, int level, Kit kit, string monsterId)
    {
        var c = Character(job, level, kit);
        var full = c.Sheet.GetInt("max_hp");
        if (monsterId == "monster.tank_overflow" && (c.Weapon?.Equip?.AttackRange ?? 1) <= AuraRadius(monsterId))
            c.Sheet.Modifiers.Add(StandIn, "damage_taken", ModifierOp.Flat, 15);
        c.Sheet.Refresh();
        var r = Duel.Run(Content.Value, c, Opponent(level, monsterId), Fights, Seed);
        return (r, r.MeanHpLeftFractionOnWin * r.PlayerHp / full);
    }

    /// <summary>The level windows: a character of the level, its tier, and the monsters (rooftop or stand-in) within three levels below it.</summary>
    private static readonly (int Level, Kit Kit, string[] Monsters)[] Windows =
    [
        (28, Tier22, ["monster.satellite_dish", "monster.aircon_compressor", "monster.tank_overflow"]),
        // T-1069: the station's real monsters of 39 to 42 replace the stand-ins here (BALANCING §16 said they would): the Closing Train Door, the Overstuffed
        // Backpack and the Platform Rat. The stand-ins stay below as the curve they were tuned from.
        (42, Tier35, ["monster.closing_door", "monster.overstuffed_backpack", "monster.platform_rat"]),
    ];

    public static TheoryData<int, string, double, double, double, double, double, double> Rows => new()
    {
        // level, monster; win rates of the tank, melee, ranged, caster and healer in the tier's gear; the tank's HP left on a win
        { 28, "monster.satellite_dish", 1, 0.9925, 1, 1, 0, 0.585955 },
        { 28, "monster.aircon_compressor", 0.9995, 0.993, 1, 0, 0, 0.529195 },
        { 28, "monster.tank_overflow", 0.9995, 1, 1, 0, 0, 0.518878 },
        // T-1069: the station's own monsters, tuned so the tier's tank wins 80-90 % on level (BALANCING §16, the retune); before, the stand-in dish, compressor
        // and tank gave 1, 0.9995, 1, 1, 0, 0.643758 / 1, 0.9995, 1, 0, 0, 0.592922 / 1, 1, 1, 0, 0, 0.589235.
        { 42, "monster.closing_door", 0.9825, 0.9155, 0.9835, 0, 0, 0.236032 },
        { 42, "monster.overstuffed_backpack", 0.9035, 0.6735, 0.884, 0, 0, 0.152441 },
        { 42, "monster.platform_rat", 0.8685, 0.679, 1, 1, 0, 0.344526 },
    };

    /// <summary>
    /// A level 28 character in the 22-35 tier against the rooftop, and a level 42 one in the 35-50 tier against the station (T-1069; before it the stand-ins), each archetype, pinned, inside the
    /// archetype bands of BALANCING §15: the tank 60%+, the melee job 40%+, the blows of the tank, melee and ranged at most 25 s, the healer none alone; and a won
    /// fight still costs the tank a third of its HP.
    /// </summary>
    [Theory]
    [MemberData(nameof(Rows))]
    public void In_its_tier_s_gear_each_archetype_meets_the_bands_of_its_level(int level, string monster, double tank, double melee, double ranged, double caster,
        double healer, double tankHpLeft)
    {
        var kit = Windows.Single(w => w.Level == level).Kit;
        Opponent(level, monster).Level.ShouldBeInRange(level - 3, level);
        var expected = new Dictionary<string, double> { [Tank] = tank, [Melee] = melee, [Ranged] = ranged, [Caster] = caster, [Healer] = healer };
        var results = Jobs.ToDictionary(job => job, job => Fight(job, level, kit, monster));
        foreach (var (job, rate) in expected) results[job].Result.WinRate.ShouldBe(rate, 1e-9, job);
        results[Tank].HpLeftOfFullHp.ShouldBe(tankHpLeft, 1e-4);

        results[Tank].Result.WinRate.ShouldBeGreaterThanOrEqualTo(0.60);
        results[Melee].Result.WinRate.ShouldBeGreaterThanOrEqualTo(0.40);
        foreach (var job in new[] { Tank, Melee, Ranged }) results[job].Result.ExpectedSeconds.ShouldBeLessThanOrEqualTo(25, job + ": its blows take that long");
        results[Healer].Result.WinRate.ShouldBe(0, "a healer is not a solo hunter");
        results[Tank].HpLeftOfFullHp.ShouldBeLessThanOrEqualTo(0.65, "a won fight still costs the tank a third of its HP: the tier is an upgrade, not a free win");
    }

    /// <summary>The ranged job and the caster each have a fight of 40% or better in both windows (the caster's fire is for the dish; the plated ones drain its SP).</summary>
    [Fact]
    public void The_ranged_job_and_the_caster_have_a_fight_of_their_own_in_each_tier()
    {
        foreach (var (level, kit, monsters) in Windows)
        {
            monsters.Max(m => Fight(Ranged, level, kit, m).Result.WinRate).ShouldBeGreaterThanOrEqualTo(0.40, "ranged at " + level);
            monsters.Max(m => Fight(Caster, level, kit, m).Result.WinRate).ShouldBeGreaterThanOrEqualTo(0.40, "caster at " + level);
        }
    }

    /// <summary>
    /// Why the tiers exist. At 28 the 22-35 tier is at least as good as the level-10 kit for every archetype in every fight of the window (the rooftop stays
    /// as it was tuned: the level-10 kit already meets its bands). At 42 the level-10 kit loses: against the station's door, backpack and rats (T-1069) the tank
    /// wins 0%, 0% and 2.5%, the melee job none; the 22-35 tier loses too (the tank 7%, 0.1% and 34%); the 35-50 tier puts every archetype back in its bands.
    /// The stand-ins (the rooftop's curve continued) are still measured for the ranged job in the 22-35 tier: 84% against the plated tank, from range (T-1083).
    /// </summary>
    [Fact]
    public void Each_tier_is_an_upgrade_and_the_35_50_tier_is_what_makes_level_42_fair()
    {
        foreach (var job in Jobs)
            foreach (var monster in Windows[0].Monsters)
                Fight(job, 28, Tier22, monster).Result.WinRate.ShouldBeGreaterThanOrEqualTo(Fight(job, 28, Level10, monster).Result.WinRate, job + " / " + monster + " at 28");

        var old = Windows[1].Monsters.Select(m => Fight(Tank, 42, Level10, m).Result.WinRate).ToList();
        old.ShouldBe([0, 0, 0.0245], tolerance: 1e-9);   // T-1069: the station's door, backpack and rats (the stand-ins gave 0.6345, 0.2575, 0.0165)
        old.Count(r => r < 0.60).ShouldBeGreaterThanOrEqualTo(2, "without the tier, level 42 is unfair to the tank");
        Windows[1].Monsters.Select(m => Fight(Melee, 42, Level10, m).Result.WinRate).ShouldAllBe(r => r < 0.40, "and to the melee job");

        foreach (var monster in Windows[1].Monsters)
        {
            var first = Fight(Tank, 42, Tier22, monster);
            var second = Fight(Tank, 42, Tier35, monster);
            second.HpLeftOfFullHp.ShouldBeGreaterThan(first.HpLeftOfFullHp, monster + ": the 35-50 tier costs the tank less");
            foreach (var job in Jobs)
                Fight(job, 42, Tier35, monster).Result.WinRate.ShouldBeGreaterThanOrEqualTo(Fight(job, 42, Tier22, monster).Result.WinRate, job + " / " + monster + " at 42");
        }
        // T-1083 (BALANCING §17): 0.103 before the duel opened at range; the bow now gets six shots in while the tank walks four cells at 1.5 a second.
        Fight(Ranged, 42, Tier22, "monster.tank_overflow").Result.WinRate.ShouldBe(0.838, 1e-9);
    }

    /// <summary>The stand-ins: the rooftop's ladder moved up fourteen levels into the 35-50 tier, each stronger than its original by the ladder's own growth.</summary>
    [Fact]
    public void The_stand_ins_continue_the_rooftop_ladder_into_the_35_50_tier()
    {
        var db = Content.Value.Db;
        var raised = Ladder.Select(id => (Original: db.Monsters.Get(id), StandIn: Raised(db.Monsters.Get(id), StandInLevels))).ToList();
        raised.Select(r => r.StandIn.Level).ShouldBe([36, 38, 39, 41, 42, 43, 45, 46, 48]);
        foreach (var (original, standIn) in raised)
        {
            standIn.Id.ShouldBe(original.Id, "the same monster, so its skills and mechanic stay");
            standIn.Stats["max_hp"].ShouldBeGreaterThan(original.Stats["max_hp"]);
            standIn.Stats["atk"].ShouldBeGreaterThan(original.Stats["atk"]);
            standIn.Stats["def"].ShouldBeGreaterThan(original.Stats["def"]);
            standIn.Stats["agi"].ShouldBe(original.Stats["agi"]);
        }
        var tank = raised.Single(r => r.Original.Id == "monster.tank_overflow").StandIn;
        (tank.Stats["max_hp"], tank.Stats["atk"], tank.Stats["def"]).ShouldBe((1585, 40, 35));
    }
}
