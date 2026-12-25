using Game.Content.Loading;
using Game.Content.Simulation;
using Game.Shared.Definitions;

namespace Game.Tests.Golden;

/// <summary>
/// T-1065: Sinag Tower Rooftop and Server Room (levels 22 to 35), measured with the seeded duel of <see cref="SkywalkBalanceTests"/> (2,000 fights, seed 1, skills by
/// the duel rotation). Five on-level characters stand for the map's players, one per archetype, each in its job's real kit (job level = base level - 6, a skill
/// point a job level spent five at a time down the job's list, the job's own weapon at +3), in what the earlier maps drop and the shops sell: Aircon Jacket +3,
/// Company Cap, the job's level-10 off-hand or accessory, and the four pieces of the empty slots (T-1041), since the game has no gear tier above that yet.
/// <list type="bullet">
/// <item>the tank: Customer Service (str/vit, Steel Ruler);</item>
/// <item>melee: Sales and Marketing (str/agi/vit, Ring-Light Daggers);</item>
/// <item>ranged: Procurement (dex/str/vit, Purchase-Order Cannon, a bow);</item>
/// <item>caster: Software Developer (int/dex/vit, Loud Keyboard; Hotfix and Infinite Loop);</item>
/// <item>healer: Company Nurse (int/vit, Giant Thermometer; Gamot Bless).</item>
/// </list>
/// What the duel cannot see is put in as a stand-in where it is a number: a Soaked player takes the aura's extra damage the whole fight, the Ticket Queue's
/// target fights with five stacks of Micromanaged, and the Hot Aisle's burn takes, before the fight, what its stacks would take over the fight's length. A pull,
/// a blink, a knockback, a zone to step out of, a chain's second target, a stun that the next hit wakes and a second player are outside it; the server tests of
/// <c>RooftopMapTests</c> run those. Numbers: docs/BALANCING.md section 15.
/// </summary>
public class RooftopBalanceTests
{

    private const int Fights = 2000;
    private const ulong Seed = 1;
    private const double Overhead = 8, DeathSeconds = 30;   // as in T-404's time to level 10
    private const string StandIn = "standin:t1065";

    private const string Tank = "job.warden", Melee = "job.sales_marketing", Ranged = "job.procurement", Caster = "job.spellbinder", Healer = "job.company_nurse";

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
        [Melee] = new(new Dictionary<string, int> { ["str"] = 2, ["agi"] = 1, ["vit"] = 1 }, "item.ring_light_daggers", "item.megaphone",
            ["skill.cold_call", "skill.commission_driven", "skill.overpromise"]),
        [Ranged] = new(new Dictionary<string, int> { ["dex"] = 2, ["str"] = 1, ["vit"] = 1 }, "item.purchase_order_cannon", "item.crate_backpack",
            ["skill.canvass_and_bid", "skill.bulk_order_barrage", "skill.wholesale_master"]),
        [Caster] = new(new Dictionary<string, int> { ["int"] = 2, ["dex"] = 1, ["vit"] = 2 }, "item.oak_staff", "item.dual_monitor_cape",
            ["skill.ember_bolt", "skill.infinite_loop", "skill.mana_font"]),
        [Healer] = new(new Dictionary<string, int> { ["int"] = 2, ["vit"] = 1 }, "item.giant_thermometer", "item.first_aid_kit",
            ["skill.gamot_bless", "skill.iv_drip_tether", "skill.bedside_manner"]),
    };

    private static readonly string[] EmptySlotGear = ["item.blue_light_glasses", "item.commute_mask", "item.office_blanket", "item.desk_tsinelas"];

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
        var gear = new List<GearPiece>
        {
            new(sim.Db.Items.Get("item.padded_vest"), 3), new(sim.Db.Items.Get("item.leather_cap"), 0), new(sim.Db.Items.Get(build.Extra), 0),
        };
        gear.AddRange(EmptySlotGear.Select(id => new GearPiece(sim.Db.Items.Get(id), 0)));
        return sim.Character(job, level, weights: build.Weights, weaponId: build.Weapon, refine: 3, gear: gear, jobLevel: jobLevel, skills: skills);
    }

    // ---- the stand-ins for what a duel does not run (each reads its numbers from the content it stands for) ----

    /// <summary>The Hot Aisle's stacks: one a second up to the burn's <c>max_stacks</c>, each ticking its fixed amount every second.</summary>
    private static int BurnOver(double seconds)
    {
        var db = Content.Value.Db;
        var burn = db.Statuses.Get("status.thermal_buildup");
        burn.OnTick.ShouldHaveSingleItem().ShouldBeOfType<DamageEffect>().Amount.ShouldBe("level", "the stand-in below reads the burn as 1 HP a stack at the aura's level 1");
        var perStack = 1;
        var total = 0;
        for (var t = 1; t <= (int)Math.Floor(seconds); t++) total += Math.Min(t, burn.MaxStacks) * perStack;
        return total;
    }

    /// <summary>How far the monster's aura reaches (0: it has none), read from the status its own skill puts on it.</summary>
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

    /// <summary>A fight against the monster with what its map mechanic does to the player put in as a number (see the class summary).</summary>
    private static (DuelResult Result, double HpLeftOfFullHp) Fight(string job, int level, string monsterId)
    {
        var sim = Content.Value;
        var monster = sim.Db.Monsters.Get(monsterId);
        var c = Character(job, level);
        var full = c.Sheet.GetInt("max_hp");
        // An aura reaches two cells: a character whose weapon shoots from farther (the bow, 4) fights from outside it, and only it does in a duel.
        var inAura = (c.Weapon?.Equip?.AttackRange ?? 1) <= AuraRadius(monsterId);
        switch (monsterId)
        {
            case "monster.tank_overflow" when inAura:   // Soaked, held by the aura on anyone within two cells: damage_taken 10 + 5 x level, at the skill's level 1
                c.Sheet.Modifiers.Add(StandIn, "damage_taken", ModifierOp.Flat, 15);
                break;
            case "monster.ticket_queue":    // whoever it hits (in a duel, everybody): five stacks of Micromanaged, each aspd and move_speed -6%
                c.Sheet.Modifiers.Add(StandIn, "aspd", ModifierOp.Percent, -30);
                c.Sheet.Modifiers.Add(StandIn, "move_speed", ModifierOp.Percent, -30);
                break;
            case "monster.server_rack" when inAura:     // what the Hot Aisle burns over a fight of that length, taken before it starts
                var plain = Duel.Run(sim, Character(job, level), monster, Fights, Seed);
                var seconds = plain.WinRate > 0 ? plain.MeanSecondsOnWin : plain.ExpectedSeconds;
                c.Sheet.Modifiers.Add(StandIn, "max_hp", ModifierOp.Flat, -BurnOver(seconds));
                break;
        }
        c.Sheet.Refresh();
        var r = Duel.Run(sim, c, monster, Fights, Seed);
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
        { "monster.rooftop_crow", 22, 0.837, 0.323592, 1934.37, 0.5545, 0.286604, 1427.33 },
        { "monster.drip_tray", 24, 0.8385, 0.198757, 2068.72, 0.5115, 0.157669, 1532.31 },
        { "monster.satellite_dish", 25, 0.8345, 0.233732, 2216.55, 0.4405, 0.201819, 1610.62 },
        { "monster.aircon_compressor", 27, 0.7435, 0.239506, 2453.91, 0.4505, 0.154933, 1768.88 },
        { "monster.tank_overflow", 28, 0.849, 0.160848, 2584.94, 0.4745, 0.116877, 1987.39 },
        { "monster.feral_lan_cable", 29, 0.822, 0.251257, 2717.81, 0.5035, 0.135278, 1977.18 },
        { "monster.server_rack", 31, 0.846, 0.174359, 2988.37, 0.4435, 0.084902, 2225.76 },
        { "monster.ticket_queue", 32, 0.8375, 0.229443, 3116.19, 0.488, 0.168240, 2417.18 },
        { "monster.blue_screen_bot", 34, 0.8405, 0.202279, 3398.77, 0.4205, 0.101210, 2465.99 },
    };

    /// <summary>
    /// Each of the nine monsters that are no elite, at its own level, with its map mechanic's stand-in: the targets of the skywalk (BALANCING §7). The tank wins 60 to
    /// 85% and a won fight costs it more than 40% of its HP; the melee job wins 40 to 65%, never more than the tank; the blows take 10 to 25 seconds.
    /// </summary>
    [Theory]
    [MemberData(nameof(Ladder))]
    public void An_on_level_fight_is_winnable_for_the_tank_and_harder_for_the_melee_job(string monster, int level, double tankWin, double tankHpLeft, double tankRate,
        double meleeWin, double meleeHpLeft, double meleeRate)
    {
        Content.Value.Db.Monsters.Get(monster).Level.ShouldBe(level);
        var (t, tHp) = Fight(Tank, level, monster);
        t.WinRate.ShouldBeInRange(0.60, 0.85);
        t.WinRate.ShouldBe(tankWin, 1e-9);
        tHp.ShouldBe(tankHpLeft, 1e-4);
        tHp.ShouldBeLessThan(0.6, "a won fight costs the tank a good part of its HP");
        t.ExpectedSeconds.ShouldBeInRange(10, 25, "the tank's blows alone take that long");
        ExpPerMinute(Tank, level, monster).ShouldBe(tankRate, 0.01);

        var (d, dHp) = Fight(Melee, level, monster);
        d.WinRate.ShouldBeInRange(0.40, 0.65);
        d.WinRate.ShouldBe(meleeWin, 1e-9);
        d.WinRate.ShouldBeLessThan(t.WinRate, "the tank has the easier time of it");
        dHp.ShouldBe(meleeHpLeft, 1e-4);
        ExpPerMinute(Melee, level, monster).ShouldBe(meleeRate, 0.01);
    }

    public static TheoryData<int, string, double, double, double, double, double> Archetypes => new()
    {
        // character level, monster (within three levels below it); win rates of the tank, melee, ranged, caster and healer
        // T-1083 (BALANCING §17): the duel opens at range now; the ranged and caster columns moved (before: 0.6715 / 1, 0.675 / 0.9835, 0.2925 / 0,
        // 0.0025 / 0, 0.3955 / 0, 0.7235 / 0.454), the tank, melee and healer columns did not.
        { 22, "monster.rooftop_crow", 0.837, 0.5545, 0.857, 1, 0 },
        { 28, "monster.satellite_dish", 0.959, 0.694, 0.986, 1, 0 },
        { 28, "monster.aircon_compressor", 0.88, 0.559, 0.966, 0, 0 },
        { 28, "monster.tank_overflow", 0.849, 0.4745, 0.768, 0, 0 },
        { 35, "monster.blue_screen_bot", 0.937, 0.619, 0.9845, 0.003, 0 },
        { 35, "monster.ticket_queue", 0.9535, 0.838, 0.9875, 1, 0 },
    };

    /// <summary>
    /// Characters of level 22, 28 and 35 of each archetype against the map's monsters of their level window, pinned. The tank and the melee job win every one of
    /// them (60% and 40% at least), and the blows of the tank, the melee and the ranged job take at most 25 seconds. Since T-1083 the duel opens at the
    /// character's longest attack range and the monster walks in (BALANCING §17): the bow gets two to six shots in first and wins 77% or more everywhere; the
    /// caster gets one or two casts in, which does not change its fights against the ones its fire spells do little to (water, shadow): it still dies with SP
    /// left. Natural regeneration runs as on the server and is paused through a fight of steady blows. The healer wins none alone: it is the party's, as on the
    /// skywalk (BALANCING §7, §8).
    /// </summary>
    [Theory]
    [MemberData(nameof(Archetypes))]
    public void Characters_of_level_22_28_and_35_of_each_archetype_against_the_monsters_of_their_level(int level, string monster, double tank, double melee, double ranged,
        double caster, double healer)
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

    /// <summary>The ranged job and the caster each have a fair fight (40% or better) in every level window: the soft and the evasive for the bow, the ones its element suits for the caster.</summary>
    [Fact]
    public void The_ranged_job_and_the_caster_have_a_fight_of_their_own_at_every_level()
    {
        foreach (var level in new[] { 22, 28, 35 })
        {
            var window = Archetypes.Select(row => ((int)row[0], (string)row[1])).Where(r => r.Item1 == level).Select(r => r.Item2).ToList();
            window.ShouldNotBeEmpty();
            window.Max(m => Fight(Ranged, level, m).Result.WinRate).ShouldBeGreaterThanOrEqualTo(0.40, "ranged at " + level);
            window.Max(m => Fight(Caster, level, m).Result.WinRate).ShouldBeGreaterThanOrEqualTo(0.40, "caster at " + level);
        }
    }

    /// <summary>
    /// The two elites are rare and need a party: no on-level character of any archetype wins one alone. The stand-in for a party (as for the skywalk's elite and the
    /// bosses) is the tank against a copy with its share of the HP, taking every hit: the UPS Battery Bank is a fight for three (the tank wins against a third,
    /// hardly ever against a half), the Legacy Mainframe one for four. Its Backup Tape heals a tenth of that share once; the recharge of the bank's shield and its
    /// Failsafe run in the duel too. The pull, the stacking debt on a tank that does not hand it over and the hit on everyone within two cells need a second player.
    /// </summary>
    [Fact]
    public void The_elites_are_party_fights()
    {
        var db = Content.Value.Db;
        foreach (var (id, level, party) in new[] { ("monster.ups_battery", 33, 3), ("monster.legacy_mainframe", 35, 4) })
        {
            var elite = db.Monsters.Get(id);
            (elite.Level, elite.Boss).ShouldBe((level, false), id);
            foreach (var job in new[] { Tank, Melee, Ranged, Caster, Healer })
            {
                var solo = Duel.Run(Content.Value, Character(job, level), elite, Fights, Seed);
                solo.WinRate.ShouldBe(0, id + ": " + job + " alone");
            }
            Duel.Run(Content.Value, Character(Tank, level), Share(elite, party), Fights, Seed).WinRate.ShouldBeInRange(0.65, 0.9, id + ": a party of " + party);
            Duel.Run(Content.Value, Character(Tank, level), Share(elite, party - 1), Fights, Seed).WinRate.ShouldBeLessThan(0.25, id + ": one member fewer");
        }
        Duel.Run(Content.Value, Character(Tank, 33), Share(db.Monsters.Get("monster.ups_battery"), 3), Fights, Seed).WinRate.ShouldBe(0.8545, 1e-9);
        Duel.Run(Content.Value, Character(Tank, 35), Share(db.Monsters.Get("monster.legacy_mainframe"), 4), Fights, Seed).WinRate.ShouldBe(0.7405, 1e-9);
        db.Monsters.Get("monster.ups_battery").Immovable.ShouldBeTrue();
        db.Monsters.Get("monster.legacy_mainframe").Ai.TauntResist.ShouldBe(0.5);
    }

    private static MonsterDef Share(MonsterDef elite, int party) =>
        elite with { Stats = new Dictionary<string, double>(elite.Stats) { ["max_hp"] = Math.Floor(elite.Stats["max_hp"] / party) } };

    /// <summary>
    /// Moving up from the skywalk pays from the first monster: an L22 tank earns more a minute from a Rooftop Crow than from the skywalk's best for it. Each step up
    /// the ladder pays the tank more than the one before, and a level takes a little longer each time, never a wall: 12 minutes at 22, 17.6 at 34. The levels the
    /// curve is checked at: 25 (the dish, 13.9 minutes: 133,000 EXP an hour) and 32 (the queue, 16.8 minutes: 187,000 an hour).
    /// </summary>
    [Fact]
    public void Exp_per_minute_starts_above_the_skywalk_and_rises_with_every_step()
    {
        var skywalk = Math.Max(ExpPerMinute(Tank, 22, "monster.broken_turnstile"), ExpPerMinute(Tank, 22, "monster.cable_tangle"));
        skywalk.ShouldBe(1824.76, 0.01);
        var table = Content.Value.Db.ExpTables.Get(Content.Value.Db.Balance.Progression.BaseExpTableId);
        var last = skywalk;
        var minutes = new List<double>();
        foreach (var row in Ladder)
        {
            var (monster, level) = ((string)row[0], (int)row[1]);
            var rate = ExpPerMinute(Tank, level, monster);
            rate.ShouldBeGreaterThan(last, monster);
            last = rate;
            minutes.Add(table.Exp[level - 1] / rate);
        }
        minutes[0].ShouldBeInRange(11, 14, "the skywalk's last level took 12.6");
        minutes[^1].ShouldBeInRange(15, 20);
        for (var i = 1; i < minutes.Count; i++) minutes[i].ShouldBeInRange(minutes[i - 1], minutes[i - 1] * 1.3);

        foreach (var (level, monster, perHour) in new[] { (25, "monster.satellite_dish", 132_993.0), (32, "monster.ticket_queue", 186_971.0) })
        {
            var hour = ExpPerMinute(Tank, level, monster) * 60;
            hour.ShouldBe(perHour, 1);
            (table.Exp[level - 1] / (hour / 60)).ShouldBeInRange(12, 20, "minutes for level " + level);
        }
    }

    /// <summary>Every monster's own table and the shared tier 4 supplies, the five materials, their icons, and no equipment but the elites' rare pieces (T-1071).</summary>
    [Fact]
    public void Drops_resolve_to_materials_with_icons_and_the_shared_supplies()
    {
        var db = Content.Value.Db;
        var materials = new[] { "item.rooftop_feather", "item.compressor_coil", "item.copper_patch_cord", "item.thermal_paste", "item.burnt_capacitor" };
        var roster = Ladder.Select(r => (string)r[0]).Concat(["monster.ups_battery", "monster.legacy_mainframe"]).ToList();
        foreach (var id in roster)
        {
            var monster = db.Monsters.Get(id);
            monster.DropTableIds.ShouldBe(["drop." + id["monster.".Length..], "drop.tier4_supplies"], id);
            monster.JobExp.ShouldBe((long)Math.Round(monster.BaseExp * 0.65 / 5) * 5, id + ": job EXP keeps its ratio to base EXP (about 0.65)");
            var own = db.Drops.Get(monster.DropTableIds[0]);
            materials.ShouldContain(own.Entries[0].ItemId, id + ": its first entry is one of the five materials");
            // T-1071: the two elites drop the gear tier's three rare pieces (3% at most); the ordinary monsters drop no equipment.
            var gear = own.Entries.Where(e => db.Items.Get(e.ItemId).Kind == ItemKind.Equip).ToList();
            if (id is "monster.ups_battery" or "monster.legacy_mainframe") gear.ShouldAllBe(e => e.Chance <= 0.03, id + ": rare pieces only");
            else gear.ShouldBeEmpty(id + ": no equipment from the map's ordinary monsters");
        }
        foreach (var material in materials)
        {
            var item = db.Items.Get(material);
            (item.Kind, item.SellPrice > 0, item.BuyPrice).ShouldBe((ItemKind.Material, true, 0L), material + ": a material to sell, in no shop");
            item.IconAssetKey.ShouldBe("icon." + material);
            var from = roster.Where(m => db.Drops.Get(db.Monsters.Get(m).DropTableIds[0]).Entries.Any(e => e.ItemId == material)).ToList();
            from.ShouldNotBeEmpty(material + " drops on this map");
        }
        // A material is worth more the further in it drops.
        materials.Select(m => db.Items.Get(m).SellPrice).ShouldBeInOrder();

        // Tier 4 is tier 3 a step up: the same consumables and the refine material, each a little more often.
        var tier3 = db.Drops.Get("drop.tier3_supplies");
        var tier4 = db.Drops.Get("drop.tier4_supplies");
        tier4.Entries.Select(e => e.ItemId).ShouldBe(tier3.Entries.Select(e => e.ItemId));
        foreach (var e in tier4.Entries) e.Chance.ShouldBeGreaterThan(tier3.Entries.Single(t => t.ItemId == e.ItemId).Chance, e.ItemId);
        tier4.Entries.ShouldAllBe(e => db.Items.Get(e.ItemId).Kind != ItemKind.Equip);
    }

    /// <summary>Every skill a player should react to takes at least 800 ms to cast (the skill's time times the monster's own <c>cast_time_mod</c>), as on the skywalk.</summary>
    [Fact]
    public void Every_skill_to_react_to_winds_up_for_at_least_800_ms()
    {
        var sim = Content.Value;
        foreach (var id in Ladder.Select(r => (string)r[0]).Concat(["monster.ups_battery", "monster.legacy_mainframe"]))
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
