using Game.Content.Registry;
using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Server.World.Monsters;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Formulas;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.World;

namespace Game.Tests.Server;

/// <summary>
/// T-1030: a status's flat and percent modifiers count on a monster's <b>listed</b> stats (<c>max_hp</c>, <c>atk</c>, <c>def</c>, <c>mdef</c>,
/// <c>move_speed</c> in the sample content), and on the ones its formulas give (<c>hit</c>, <c>flee</c>, <c>aspd</c>). The monsters are the sample content's
/// own, with the sheets the server gives them (<see cref="MonsterCatalog"/>). Nothing here defines game content: the probe skills and statuses below are the
/// debuff kinds the game's brief asks for (an armour shred, a slow, an attack cut, an attack speed cut, a blind), each as one modifier with a round number.
/// </summary>
public class MonsterDebuffTests
{
    private const string Boar = "monster.thornback_boar";   // listed: max_hp 240, atk 26, def 10, mdef 4, move_speed 3; level 10, agi 9, dex 14

    private const string Strike = "skill.d_strike";
    private const string Bolt = "skill.d_bolt";
    private const int Power = 100;
    private const int Hp = 1000;

    private const string Shred = "status.d_shred";
    private const string Rust = "status.d_rust";
    private const string Slow = "status.d_slow";
    private const string Mud = "status.d_mud";
    private const string Weak = "status.d_weak";
    private const string Blunt = "status.d_blunt";
    private const string Drowsy = "status.d_drowsy";
    private const string Blind = "status.d_blind";
    private const string Frail = "status.d_frail";
    private const string Rooted = "status.d_rooted";

    private static StatusDef Debuff(string id, string stat, ModifierOp op, string value, params (string Stat, ModifierOp Op, string Value)[] more) => new()
    {
        Id = id, Name = id, Debuff = true, Tags = ["debuff"],
        OnApply = more.Prepend((stat, op, value))
            .Select(m => (EffectDef)new ModifyStatEffect { Modifier = new ModifierDef { Stat = m.Item1, Op = m.Item2, Value = m.Item3 } }).ToArray(),
    };

    private static readonly StatusDef[] Statuses =
    [
        Debuff(Shred, DerivedStats.Def, ModifierOp.Percent, "-50", (DerivedStats.Mdef, ModifierOp.Percent, "-50")),
        Debuff(Rust, DerivedStats.Def, ModifierOp.Flat, "-4"),
        Debuff(Slow, DerivedStats.MoveSpeed, ModifierOp.Percent, "-50"),
        Debuff(Mud, DerivedStats.MoveSpeed, ModifierOp.Flat, "-1"),
        Debuff(Weak, DerivedStats.Atk, ModifierOp.Percent, "-50"),
        Debuff(Blunt, DerivedStats.Atk, ModifierOp.Flat, "-10"),
        Debuff(Drowsy, DerivedStats.Aspd, ModifierOp.Percent, "-50"),
        Debuff(Blind, DerivedStats.Hit, ModifierOp.Percent, "-50"),
        Debuff(Frail, DerivedStats.MaxHp, ModifierOp.Percent, "-25"),
        Debuff(Rooted, DerivedStats.MoveSpeed, ModifierOp.Override, "0"),
    ];

    private static SkillDef Skill(string id, params EffectDef[] effects) =>
        new() { Id = id, Name = id, MaxLevel = 5, Target = new SkillTargetDef { Range = 30 }, Effects = effects };

    private static string Cast(string status) => "skill.cast_" + status;

    private static readonly SkillDef[] Skills =
    [
        Skill(Strike, new DamageEffect { Multiplier = "1" }),
        Skill(Bolt, new DamageEffect { Magic = true, Multiplier = "1" }),
        Skill(Cast("status.poison"), TestEffects.Apply("status.poison", "60000")),
        .. Statuses.Select(s => Skill(Cast(s.Id), TestEffects.Apply(s.Id, "60000"))),
        Skill("skill.d_brief_shred", TestEffects.Apply(Shred, "1000")),
    ];

    private static ContentDatabase Db => TestGrids.SampleContent;

    private static readonly Lazy<EffectLibrary> Library = new(() =>
        new EffectLibrary(Db.Skills.All.Concat(Skills), Db.Items.All, Db.Statuses.All.Concat(Statuses), Db.Dialogue.All, Db.Quests.All));

    /// <summary>
    /// The sample balance without critical hits, so a hit that lands is one number (the sample hit chance never goes above 0.95: the helpers swing again after a
    /// miss). With <paramref name="spawn"/> the monster AI runs, and the spawner puts that monster on that cell.
    /// </summary>
    private static CombatRig Rig(ulong seed = 1, (MonsterDef Def, int X, int Y)? spawn = null)
    {
        var balance = TestCombat.Balance();
        balance = balance with { Combat = balance.Combat with { MaxCritChance = 0 } };
        MonsterDef[] monsters = spawn is { } s ? [.. Db.Monsters.All.Where(m => m.Id != s.Def.Id), s.Def] : [.. Db.Monsters.All];
        var grid = TestCombat.Open(40, 12, spawn is { } at ? [TestMonsters.Spawn(at.Def, at.X, at.Y)] : null);
        return new CombatRig(grid, monsters, balance, ai: spawn is not null, seed: seed, effects: Library.Value, content: Db);
    }

    /// <summary>A player with 1000 HP that hits for exactly 100 before defence, has no defence of its own and is never missed (flee 0) unless told otherwise.</summary>
    private static EntityId Player(CombatRig rig, int x, int y, int flee = 0)
    {
        var sheet = TestCombat.PlayerSheet(flee: flee, maxHp: Hp, hpRegen: 0, spRegen: 0, maxSp: 100);
        sheet.Modifiers.Add("test", DerivedStats.Atk, ModifierOp.Override, Power);
        sheet.Modifiers.Add("test", DerivedStats.Matk, ModifierOp.Override, Power);
        sheet.Modifiers.Add("test", DerivedStats.Hit, ModifierOp.Override, 1000);
        sheet.Modifiers.Add("test", DerivedStats.Def, ModifierOp.Override, 0);
        return rig.AddPlayer(new GridCell(x, y), sheet);
    }

    private static EntityId Monster(CombatRig rig, int x, int y, string id = Boar) => rig.AddMonster(rig.Catalog.TryGet(id, out var def) ? def : throw new InvalidOperationException(id), new GridCell(x, y));

    private static void Afflict(CombatRig rig, EntityId caster, EntityId target, string status, string? skill = null)
    {
        rig.Instance.Events.Publish(new SkillRequested(caster, skill ?? Cast(status), 1, target, null, rig.Now));
        rig.TickUntil(() => rig.Get(target).Statuses?.Find(status) is not null, 5, status + " applied");
    }

    /// <summary>The damage of one skill of <paramref name="caster"/> that lands on <paramref name="target"/> (a miss is swung again).</summary>
    private static int Hit(CombatRig rig, EntityId caster, EntityId target, string skill) =>
        Landed(rig, caster, target, () => rig.Instance.Events.Publish(new SkillRequested(caster, skill, 1, target, null, rig.Now)));

    /// <summary>The damage of one auto-attack of a monster that lands on <paramref name="target"/>, asked for as the monster AI asks.</summary>
    private static int MonsterHit(CombatRig rig, EntityId monster, EntityId target) => Landed(rig, monster, target, () => rig.Request(monster, target));

    private static int Landed(CombatRig rig, EntityId source, EntityId target, Action swing)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var seen = rig.Of<DamageDealt>().Count;
            swing();
            rig.TickUntil(() => rig.Of<DamageDealt>().Count > seen, 5, "the swing resolved");
            var dealt = rig.Of<DamageDealt>().Skip(seen).Single();
            dealt.Source.ShouldBe(source);
            dealt.Target.ShouldBe(target);
            if (dealt.Result == HitResults.Miss) continue;
            dealt.Result.ShouldBe(HitResults.Hit);
            return dealt.Amount;
        }
        throw new ShouldAssertException("50 misses in a row");
    }

    private static double Stat(CombatRig rig, EntityId id, string stat) => rig.Get(id).Stats!.Get(stat);

    // ---- no status: exactly the listed numbers ----

    [Fact]
    public void A_sample_monster_without_a_status_has_exactly_its_listed_numbers_and_every_other_stat_as_before()
    {
        var formulas = DerivedStatFormulas.Compile(Db.Formulas);
        var catalog = MonsterCatalog.From(Db);
        Db.Monsters.All.Count.ShouldBeGreaterThan(0);
        var listedSomewhere = new HashSet<string>(StringComparer.Ordinal);

        foreach (var def in Db.Monsters.All)
        {
            var sheet = catalog.CreateStats(def);

            // What the sheet was before T-1030: the listed derived stats as override modifiers.
            var before = new StatSheet(formulas);
            before.Base.BaseLevel = def.Level;
            foreach (var pair in def.Stats)
            {
                if (PrimaryStats.All.Contains(pair.Key)) before.Base[pair.Key] = (int)pair.Value;
                else before.Modifiers.Add("monster", pair.Key, ModifierOp.Override, pair.Value);
            }

            foreach (var pair in def.Stats)
            {
                BitConverter.DoubleToInt64Bits(sheet.Get(pair.Key)).ShouldBe(BitConverter.DoubleToInt64Bits(pair.Value), def.Id + " " + pair.Key);
                if (!PrimaryStats.All.Contains(pair.Key)) listedSomewhere.Add(pair.Key);
            }
            for (var i = 0; i < StatIndex.Count; i++)
                BitConverter.DoubleToInt64Bits(sheet.Get(i)).ShouldBe(BitConverter.DoubleToInt64Bits(before.Get(i)), def.Id + " " + StatIndex.NameOf(i));
            sheet.Base.BaseLevel.ShouldBe(def.Level);
            sheet.Modifiers.Count.ShouldBe(0, "a listed stat is a base value, not a modifier");
        }

        // What this class relies on: the sample monsters list these, and leave hit, flee and aspd to their formulas.
        // T-1018: the boss roster also lists matk (three bosses hit with magic) and cast_time_mod (1: a boss's cast takes what its skill says).
        listedSomewhere.Order(StringComparer.Ordinal).ShouldBe(new[] { DerivedStats.Atk, DerivedStats.CastTimeMod, DerivedStats.Def, DerivedStats.Matk, DerivedStats.MaxHp, DerivedStats.Mdef, DerivedStats.MoveSpeed }.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_spawned_monster_has_its_listed_numbers_and_full_hit_points()
    {
        var rig = Rig();
        var boar = Monster(rig, 5, 5);
        rig.Ticks();

        Stat(rig, boar, DerivedStats.MaxHp).ShouldBe(240);
        Stat(rig, boar, DerivedStats.Atk).ShouldBe(26);
        Stat(rig, boar, DerivedStats.Def).ShouldBe(10);
        Stat(rig, boar, DerivedStats.Mdef).ShouldBe(4);
        Stat(rig, boar, DerivedStats.MoveSpeed).ShouldBe(3);
        Stat(rig, boar, DerivedStats.Hit).ShouldBe(34);                          // base_level + dex + 10
        Stat(rig, boar, DerivedStats.Aspd).ShouldBe(1 + 9 * 0.01 + 14 * 0.002, 1e-12);   // min(3, 1 + agi * 0.01 + dex * 0.002)
        rig.Hp(boar).ShouldBe(240);
    }

    // ---- armour shred ----

    [Fact]
    public void A_def_and_mdef_percent_shred_raises_the_damage_a_monster_takes_by_the_exact_amount()
    {
        var rig = Rig();
        var player = Player(rig, 5, 5);
        var plain = Monster(rig, 8, 4);
        var shredded = Monster(rig, 8, 6);
        rig.Ticks();

        Afflict(rig, player, shredded, Shred);

        Stat(rig, shredded, DerivedStats.Def).ShouldBe(5);    // 10 listed, -50%
        Stat(rig, shredded, DerivedStats.Mdef).ShouldBe(2);   // 4 listed, -50%
        Stat(rig, plain, DerivedStats.Def).ShouldBe(10);

        // physical_damage: floor(atk * 100 / (100 + t_def * 3)); magic_damage: floor(matk * 100 / (100 + t_mdef * 3))
        Hit(rig, player, plain, Strike).ShouldBe(76);      // 10000 / 130
        Hit(rig, player, shredded, Strike).ShouldBe(86);   // 10000 / 115
        Hit(rig, player, plain, Bolt).ShouldBe(89);        // 10000 / 112
        Hit(rig, player, shredded, Bolt).ShouldBe(94);     // 10000 / 106
    }

    [Fact]
    public void A_flat_def_cut_counts_on_a_listed_def_and_stacks_with_a_percent_one()
    {
        var rig = Rig();
        var player = Player(rig, 5, 5);
        var boar = Monster(rig, 8, 5);
        rig.Ticks();

        Afflict(rig, player, boar, Rust);
        Stat(rig, boar, DerivedStats.Def).ShouldBe(6);
        Hit(rig, player, boar, Strike).ShouldBe(84);   // 10000 / 118

        Afflict(rig, player, boar, Shred);
        Stat(rig, boar, DerivedStats.Def).ShouldBe(3);   // (10 - 4) × 50 / 100
        Hit(rig, player, boar, Strike).ShouldBe(91);     // 10000 / 109
    }

    [Fact]
    public void The_modifier_comes_off_when_the_status_ends()
    {
        var rig = Rig();
        var player = Player(rig, 5, 5);
        var boar = Monster(rig, 8, 5);
        rig.Ticks();

        Afflict(rig, player, boar, Shred, "skill.d_brief_shred");   // 1 s
        Stat(rig, boar, DerivedStats.Def).ShouldBe(5);
        Hit(rig, player, boar, Strike).ShouldBe(86);

        rig.TickUntil(() => rig.Get(boar).Statuses?.Find(Shred) is null, 15, "the shred ran out");
        rig.Of<StatusExpired>().Single(e => e.Target == boar).StatusId.ShouldBe(Shred);

        Stat(rig, boar, DerivedStats.Def).ShouldBe(10);
        Stat(rig, boar, DerivedStats.Mdef).ShouldBe(4);
        Hit(rig, player, boar, Strike).ShouldBe(76);
    }

    [Fact]
    public void The_content_status_Itch_cuts_a_quarter_of_a_monsters_listed_def()
    {
        // status.poison (-25% DEF) did nothing to a monster's DEF before T-1030.
        var rig = Rig();
        var player = Player(rig, 5, 5);
        var boar = Monster(rig, 8, 5);
        var beetle = Monster(rig, 8, 7, "monster.rock_beetle");
        rig.Ticks();

        Afflict(rig, player, boar, "status.poison");
        Afflict(rig, player, beetle, "status.poison");

        Stat(rig, boar, DerivedStats.Def).ShouldBe(7.5);      // 10
        Stat(rig, beetle, DerivedStats.Def).ShouldBe(6.75);   // 9
        Stat(rig, boar, DerivedStats.Mdef).ShouldBe(4);
    }

    // ---- slow ----

    [Fact]
    public void A_move_speed_slow_makes_a_monster_cover_fewer_cells_in_the_same_ticks()
    {
        const int Ticks = 40;   // 4 s
        var rig = Rig();
        var player = Player(rig, 1, 6);
        var plain = Monster(rig, 1, 1);
        var slowed = Monster(rig, 1, 3);
        var muddy = Monster(rig, 1, 9);
        rig.Ticks();

        Afflict(rig, player, slowed, Slow);
        Afflict(rig, player, muddy, Mud);
        Stat(rig, plain, DerivedStats.MoveSpeed).ShouldBe(3);
        Stat(rig, slowed, DerivedStats.MoveSpeed).ShouldBe(1.5);   // 3 listed, -50%
        Stat(rig, muddy, DerivedStats.MoveSpeed).ShouldBe(2);      // 3 listed, -1

        rig.Send(new MoveTo(plain, new GridCell(38, 1)));
        rig.Send(new MoveTo(slowed, new GridCell(38, 3)));
        rig.Send(new MoveTo(muddy, new GridCell(38, 9)));
        rig.Ticks(Ticks + 1);   // the first tick takes the order

        var plainCells = rig.Get(plain).Cell.X - 1;
        var slowedCells = rig.Get(slowed).Cell.X - 1;
        var muddyCells = rig.Get(muddy).Cell.X - 1;
        plainCells.ShouldBeInRange(11, 13);    // 3 cells a second
        slowedCells.ShouldBeInRange(5, 7);     // 1.5
        muddyCells.ShouldBeInRange(7, 9);      // 2
        slowedCells.ShouldBeLessThan(muddyCells);
        muddyCells.ShouldBeLessThan(plainCells);
    }

    [Fact]
    public void An_override_on_a_monsters_listed_move_speed_still_replaces_the_final_value()
    {
        var rig = Rig();
        var player = Player(rig, 1, 6);
        var boar = Monster(rig, 1, 1);
        rig.Ticks();

        Afflict(rig, player, boar, Slow);
        Afflict(rig, player, boar, Rooted);
        Stat(rig, boar, DerivedStats.MoveSpeed).ShouldBe(0);

        rig.Send(new MoveTo(boar, new GridCell(38, 1)));
        rig.Ticks(20);
        rig.Get(boar).Cell.ShouldBe(new GridCell(1, 1));
    }

    // ---- attack cut ----

    [Fact]
    public void An_atk_cut_lowers_a_monsters_hit_on_a_player()
    {
        var rig = Rig();
        var player = Player(rig, 5, 5);
        var plain = Monster(rig, 4, 5);
        var weak = Monster(rig, 6, 5);
        var blunt = Monster(rig, 5, 4);
        rig.Ticks();

        Afflict(rig, player, weak, Weak);
        Afflict(rig, player, blunt, Blunt);

        MonsterHit(rig, plain, player).ShouldBe(26);   // atk 26 listed, against DEF 0
        MonsterHit(rig, weak, player).ShouldBe(13);    // -50%
        MonsterHit(rig, blunt, player).ShouldBe(16);   // -10
    }

    // ---- attack speed cut ----

    [Theory]
    [InlineData(false)]   // the sample boar: aspd from its formula, 1.118 a second
    [InlineData(true)]    // the same boar with a listed aspd of 2 a second
    public void An_aspd_cut_lengthens_a_monsters_attack_interval(bool listed)
    {
        const int Ticks = 200;   // 20 s
        Db.Monsters.Get(Boar).Ai.Aggressive.ShouldBeTrue();
        var quick = Db.Monsters.Get(Boar) with
        {
            Id = "monster.d_quick_boar",
            Stats = new Dictionary<string, double>(Db.Monsters.Get(Boar).Stats) { [DerivedStats.Aspd] = 2 },
        };
        var aspd = listed ? 2 : 1 + 9 * 0.01 + 14 * 0.002;

        int Attacks(bool drowsy)
        {
            var rig = Rig(spawn: (listed ? quick : Db.Monsters.Get(Boar), 6, 5));
            var player = Player(rig, 5, 5);
            rig.Ticks();
            var boar = rig.Instance.Entities.Single(e => e.Kind == EntityKind.Monster).Id;
            if (drowsy)
            {
                Afflict(rig, player, boar, Drowsy);
                Stat(rig, boar, DerivedStats.Aspd).ShouldBe(aspd / 2, 1e-12);
            }
            else
            {
                Stat(rig, boar, DerivedStats.Aspd).ShouldBe(aspd, 1e-12);
            }
            rig.TickUntil(() => rig.Of<AttackRequested>().Any(a => a.Attacker == boar), 20, "first attack");
            var first = rig.Instance.TickNumber;
            for (var i = 0; i < Ticks; i++)
            {
                rig.Get(player).Vitals!.Hp = Hp;   // it only has to stand there
                rig.Ticks();
            }
            return rig.TimedOf<AttackRequested>().Count(a => a.Event.Attacker == boar && a.Tick >= first - 1 && a.Tick < first - 1 + Ticks);
        }

        var plainAttacks = Attacks(drowsy: false);
        var drowsyAttacks = Attacks(drowsy: true);

        var expected = Ticks / 10.0 * aspd;
        ((double)plainAttacks).ShouldBe(expected, 1.01);
        ((double)drowsyAttacks).ShouldBe(expected / 2, 1.01);
    }

    // ---- blind ----

    [Fact]
    public void A_hit_cut_raises_a_monsters_miss_rate()
    {
        const int Swings = 400;

        // The sample hit chance and its limits: clamp((hit - t_flee + 80) / 100, 0.05, 0.95). The boar's hit is 34; the player's flee is set to 34.
        int Misses(bool blind)
        {
            var rig = Rig(seed: 7);
            var player = Player(rig, 5, 5, flee: 34);
            var boar = Monster(rig, 6, 5);
            rig.Ticks();
            if (blind) Afflict(rig, player, boar, Blind);
            Stat(rig, boar, DerivedStats.Hit).ShouldBe(blind ? 17 : 34);

            var seen = rig.Of<DamageDealt>().Count;
            for (var i = 0; i < Swings; i++)
            {
                rig.Get(player).Vitals!.Hp = Hp;
                rig.Request(boar, player);
                rig.Ticks(2);
            }
            var swings = rig.Of<DamageDealt>().Skip(seen).Where(d => d.Source == boar).ToList();
            swings.Count.ShouldBe(Swings);
            return swings.Count(d => d.Result == HitResults.Miss);
        }

        var plain = Misses(blind: false);     // hit chance 0.80: 80 misses expected
        var blinded = Misses(blind: true);    // hit chance 0.63: 148 misses expected

        plain.ShouldBeInRange(55, 105);
        blinded.ShouldBeInRange(118, 178);
        blinded.ShouldBeGreaterThan(plain);
        Misses(blind: true).ShouldBe(blinded, "the same seed gives the same misses");
    }

    // ---- hit points ----

    [Fact]
    public void A_max_hp_percent_cut_counts_on_a_monsters_listed_hit_points_and_comes_off()
    {
        var rig = Rig();
        var player = Player(rig, 5, 5);
        var boar = Monster(rig, 8, 5);
        rig.Ticks();

        Afflict(rig, player, boar, Frail);
        Stat(rig, boar, DerivedStats.MaxHp).ShouldBe(180);   // 240 listed, -25%
        rig.Ticks(2);
        rig.Hp(boar).ShouldBe(180, "its hit points follow the new maximum");

        rig.Get(boar).Stats!.Modifiers.RemoveBySource("status:" + Frail);
        Stat(rig, boar, DerivedStats.MaxHp).ShouldBe(240);
    }

    // ---- players: override is what it was ----

    [Fact]
    public void A_players_override_still_ignores_flat_and_percent_modifiers()
    {
        var rig = Rig();
        var target = Player(rig, 8, 5);
        var boar = Monster(rig, 8, 6);
        rig.Ticks();
        var before = Enumerable.Range(0, StatIndex.Count).Select(rig.Get(target).Stats!.Get).ToArray();
        rig.Get(target).Stats!.Modifiers.Add("test:stone", DerivedStats.Def, ModifierOp.Override, 10);

        Afflict(rig, boar, target, Shred);
        Afflict(rig, boar, target, Rust);

        Stat(rig, target, DerivedStats.Def).ShouldBe(10, "an override replaces the final value: VOCABULARY \"Modifier ops\"");
        MonsterHit(rig, boar, target).ShouldBe(20);   // atk 26: 2600 / 130, as on an unshredded DEF 10

        // The player's own override on DEF (the kit's 0) under the same statuses, and every other stat untouched but MDEF, which the shred halves.
        rig.Get(target).Stats!.Modifiers.RemoveBySource("test:stone");
        Stat(rig, target, DerivedStats.Def).ShouldBe(0);
        MonsterHit(rig, boar, target).ShouldBe(26);
        var mdef = StatIndex.IndexOf(DerivedStats.Mdef);
        for (var i = 0; i < StatIndex.Count; i++)
            rig.Get(target).Stats!.Get(i).ShouldBe(i == mdef ? before[i] / 2 : before[i], StatIndex.NameOf(i));
    }
}
