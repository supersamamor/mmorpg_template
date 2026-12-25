using Game.Content.Loading;
using Game.Content.Simulation;
using Game.Shared.Definitions;
using Game.Shared.Stats;

namespace Game.Tests.Golden;

/// <summary>
/// T-1083: the duel's range and regeneration model (docs/BALANCING.md section 17). The fight opens at the player's longest attack range, the monster walks in at
/// its <c>move_speed</c>, and natural regeneration runs as the server's does, paused by every hit for <c>regen.out_of_combat_delay_ms</c>.
/// </summary>
public class DuelModelTests
{
    private static readonly Lazy<BalanceSimulator> Content = new(() =>
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Game.sln"))) dir = dir.Parent;
        if (dir == null) throw new InvalidOperationException("Game.sln not found above " + AppContext.BaseDirectory);
        var result = ContentLoader.Load(Path.Combine(dir.FullName, "content"));
        result.Errors.ShouldBeEmpty(string.Join("\n", result.Errors));
        return new BalanceSimulator(result.Database!);
    });

    /// <summary>A copy of the monster with other HP and ATK: a long fight that measures time, not the outcome.</summary>
    private static MonsterDef Sturdy(string id, double hp, double? atk = null)
    {
        var m = Content.Value.Db.Monsters.Get(id);
        var stats = new Dictionary<string, double>(m.Stats) { ["max_hp"] = hp };
        if (atk is { } a) stats["atk"] = a;
        return m with { Stats = stats };
    }

    private static SimCharacter Bowman(IReadOnlyDictionary<string, int>? skills = null) =>
        Content.Value.Character("job.procurement", 20, weights: new Dictionary<string, int> { ["dex"] = 2, ["str"] = 1, ["vit"] = 1 },
            weaponId: "item.purchase_order_cannon", skills: skills);

    private static SimCharacter Caster(int level = 20) =>
        Content.Value.Character("job.spellbinder", level, weights: new Dictionary<string, int> { ["int"] = 2, ["vit"] = 1 }, weaponId: "item.oak_staff",
            skills: new Dictionary<string, int> { ["skill.ember_bolt"] = 5 });

    [Fact]
    public void A_bow_user_lands_its_shots_while_a_melee_monster_walks_in()
    {
        var bow = Bowman();
        var monster = Sturdy("monster.rock_beetle", 100_000);
        var range = bow.Weapon!.Equip!.AttackRange;
        range.ShouldBe(4);
        monster.AttackRange.ShouldBe(1);
        var speed = Content.Value.Monster(monster).Get("move_speed");
        speed.ShouldBe(2);
        var aspd = bow.Sheet.Get("aspd");

        // Three cells to walk at two a second: the beetle stands in reach after 1.5 s. The bow shoots at 0, 1 / aspd, 2 / aspd, ... until then.
        var walk = (range - monster.AttackRange) / speed;
        (walk * aspd % 1).ShouldBeInRange(1e-6, 1 - 1e-6, "no shot falls on the moment of arrival");
        var expected = (int)Math.Ceiling(walk * aspd);
        expected.ShouldBeGreaterThanOrEqualTo(2);

        var r = Duel.Run(Content.Value, bow, monster, 5, 1);
        r.OpeningReach.ShouldBe(range, "no skill: the fight opens at the weapon's range");
        r.MeanActionsBeforeContact.ShouldBe(expected);
        r.MeanPlayerSkillCasts.ShouldBe(0);
    }

    [Fact]
    public void A_slower_monster_gives_more_shots_and_a_monster_that_outranges_the_bow_gives_none()
    {
        var bow = Bowman();
        var aspd = bow.Sheet.Get("aspd");
        var slow = Sturdy("monster.tank_overflow", 100_000);   // move_speed 1.5, melee
        var slowSpeed = Content.Value.Monster(slow).Get("move_speed");
        slowSpeed.ShouldBeLessThan(2);
        var r = Duel.Run(Content.Value, bow, slow, 5, 1);
        r.MeanActionsBeforeContact.ShouldBe(Math.Ceiling((4 - slow.AttackRange) / slowSpeed * aspd - 1e-9));
        r.MeanActionsBeforeContact.ShouldBeGreaterThan(Duel.Run(Content.Value, bow, Sturdy("monster.rock_beetle", 100_000), 5, 1).MeanActionsBeforeContact);

        var dish = Content.Value.Db.Monsters.Get("monster.satellite_dish");
        dish.AttackRange.ShouldBeGreaterThanOrEqualTo(4);
        Duel.Run(Content.Value, bow, dish, 50, 1).MeanActionsBeforeContact.ShouldBe(0, "it shoots back from where it stands");
    }

    [Fact]
    public void A_melee_character_opens_in_melee_and_a_ranged_skill_opens_at_its_range()
    {
        var melee = Content.Value.Character("job.warden", 10, weaponId: "item.iron_blade");
        var r = Duel.Run(Content.Value, melee, Content.Value.Db.Monsters.Get("monster.rock_beetle"), 50, 1);
        (r.OpeningReach, r.MeanActionsBeforeContact).ShouldBe((1, 0.0));

        var withSkill = Bowman(new Dictionary<string, int> { ["skill.canvass_and_bid"] = 3 });
        var skillRange = Content.Value.Db.Skills.Get("skill.canvass_and_bid").Target.Range;
        skillRange.ShouldBeGreaterThan(4);
        Duel.Run(Content.Value, withSkill, Sturdy("monster.rock_beetle", 100_000), 5, 1).OpeningReach.ShouldBe(skillRange);
        Duel.Run(Content.Value, withSkill, Sturdy("monster.rock_beetle", 100_000), 5, 1, new DuelOptions { OpeningReach = 1 }).MeanActionsBeforeContact.ShouldBe(0);
    }

    [Fact]
    public void Sp_regeneration_follows_the_formula_over_time()
    {
        var caster = Caster();
        var sheet = caster.Sheet;
        // formulas.yaml: sp_regen = 0.1 + int * 0.03 + base_level * 0.01
        var rate = sheet.Get("sp_regen");
        rate.ShouldBe(0.1 + sheet.Get("int") * 0.03 + 20 * 0.01, 1e-9);
        foreach (var seconds in new[] { 1, 7, 60 })
        {
            double fraction = 0;
            var sp = 0;
            for (var ms = 0; ms < seconds * 1000; ms += 100) sp = Regeneration.Step(ref fraction, rate, 100, sp, 100_000);
            sp.ShouldBe((int)Math.Floor(rate * seconds + 1e-6), seconds + " s");
        }
        double f = 0;
        Regeneration.Step(ref f, rate, 600_000, 10, 50).ShouldBe(50, "never above max");
        f.ShouldBe(0);
        Regeneration.Step(ref f, 0, 600_000, 10, 50).ShouldBe(10, "no rate, no regeneration");
    }

    [Fact]
    public void In_a_fight_of_steady_blows_the_out_of_combat_delay_keeps_sp_from_regenerating_as_on_the_server()
    {
        var caster = Caster();
        var maxSp = caster.Sheet.GetInt("max_sp");
        var r = Duel.Run(Content.Value, caster, Sturdy("monster.rock_beetle", 1500, atk: 1), 10, 1);
        r.WinRate.ShouldBe(1);
        r.MeanSecondsOnWin.ShouldBeGreaterThan(Content.Value.Db.Balance.Regen.OutOfCombatDelayMs / 1000.0 * 4, "a long fight");
        r.MeanSpRegenerated.ShouldBe(0);
        r.MeanSpSpent.ShouldBeLessThanOrEqualTo(maxSp, "it casts only what its starting SP pays for");
    }

    [Fact]
    public void A_caster_casts_more_over_a_long_fight_than_its_starting_sp_allows_when_regeneration_runs()
    {
        var caster = Caster();
        var maxSp = caster.Sheet.GetInt("max_sp");
        var rate = caster.Sheet.Get("sp_regen");
        var monster = Sturdy("monster.rock_beetle", 1500, atk: 1);
        var paused = Duel.Run(Content.Value, caster, monster, 10, 1);
        var running = Duel.Run(Content.Value, caster, monster, 10, 1, new DuelOptions { RegenDelayMs = 0 });

        running.WinRate.ShouldBe(1);
        running.MeanSpSpent.ShouldBeGreaterThan(maxSp, "regeneration paid for casts beyond the starting pool");
        running.MeanPlayerSkillCasts.ShouldBeGreaterThan(paused.MeanPlayerSkillCasts);
        running.MeanSecondsOnWin.ShouldBeLessThan(paused.MeanSecondsOnWin);
        // What came back is what the formula gives over the fight, less what could not be banked while the pool was full.
        running.MeanSpRegenerated.ShouldBeGreaterThan(0);
        running.MeanSpRegenerated.ShouldBeLessThanOrEqualTo(rate * running.MeanSecondsOnWin + 1);
        (maxSp - running.MeanSpSpent + running.MeanSpRegenerated).ShouldBeInRange(0, maxSp, "the pool never goes below 0 or above max");
    }

    [Fact]
    public void The_same_seed_gives_the_same_fights()
    {
        var bow = Bowman(new Dictionary<string, int> { ["skill.canvass_and_bid"] = 3, ["skill.bulk_order_barrage"] = 2 });
        var monster = Content.Value.Db.Monsters.Get("monster.aircon_compressor");
        var a = Duel.Run(Content.Value, bow, monster, 300, 7);
        var b = Duel.Run(Content.Value, bow, monster, 300, 7);
        b.ShouldBe(a);
        a.MeanActionsBeforeContact.ShouldBeGreaterThan(0);
        var c = Duel.Run(Content.Value, Caster(), monster, 300, 7, new DuelOptions { RegenDelayMs = 0 });
        Duel.Run(Content.Value, Caster(), monster, 300, 7, new DuelOptions { RegenDelayMs = 0 }).ShouldBe(c);
    }
}
