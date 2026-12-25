using Game.Shared.Combat;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Formulas;
using Game.Shared.Random;
using Game.Shared.Vocabulary;
using Game.Shared.Stats;

namespace Game.Content.Simulation;

/// <summary>Outcome of one matchup: the expected-value model and a seeded simulation of many fights.</summary>
/// <param name="PlayerHp">Player max HP.</param>
/// <param name="MonsterHp">Monster max HP.</param>
/// <param name="PlayerAspd">Player attacks per second.</param>
/// <param name="MonsterAspd">Monster attacks per second.</param>
/// <param name="PlayerHitChance">Chance a player swing lands.</param>
/// <param name="PlayerAvgHit">Expected damage of a landed player hit (crit-weighted).</param>
/// <param name="MonsterHitChance">Chance a monster swing lands.</param>
/// <param name="MonsterAvgHit">Expected damage of a landed monster hit (crit-weighted).</param>
/// <param name="ExpectedSwings">Expected player swings to kill the monster: hits to kill / hit chance.</param>
/// <param name="ExpectedSeconds">ExpectedSwings / player aspd.</param>
/// <param name="ExpectedHpLeftFraction">1 − expected damage taken during that time / player max HP, floored at 0.</param>
/// <param name="Fights">Fights simulated.</param>
/// <param name="WinRate">Share of simulated fights where the monster died first.</param>
/// <param name="MeanSwingsOnWin">Mean player swings in the won fights (0 when none).</param>
/// <param name="MeanHpLeftFractionOnWin">Mean player HP fraction left in the won fights (0 when none).</param>
/// <param name="MeanSkillCasts">Mean monster skill casts per simulated fight (T-501).</param>
/// <param name="MeanSkillDamage">Mean HP the player lost to monster skill hits per fight.</param>
/// <param name="MeanStatusDamage">Mean HP the player lost to status ticks (poison) per fight.</param>
/// <param name="MeanStatusesApplied">Mean statuses the player received (started, stacked or refreshed) per fight.</param>
/// <param name="MeanPlayerSkillCasts">Mean player skill casts per simulated fight (T-404).</param>
/// <param name="MeanSecondsOnWin">Mean fight length in seconds in the won fights (T-404; 0 when none).</param>
/// <param name="OpeningReach">Cells between the two bodies when the fight starts (T-1083): the player's longest attack range; 1 is melee.</param>
/// <param name="MeanActionsBeforeContact">Mean player swings and casts per fight made before the monster first stood within its attack range (T-1083).</param>
/// <param name="MeanSpSpent">Mean SP the player spent on skills per fight (T-1083).</param>
/// <param name="MeanSpRegenerated">Mean SP the player regenerated per fight (T-1083; only outside the out-of-combat delay, as on the server).</param>
public sealed record DuelResult(int PlayerHp, int MonsterHp, double PlayerAspd, double MonsterAspd, double PlayerHitChance,
    double PlayerAvgHit, double MonsterHitChance, double MonsterAvgHit, double ExpectedSwings, double ExpectedSeconds,
    double ExpectedHpLeftFraction, int Fights, double WinRate, double MeanSwingsOnWin, double MeanHpLeftFractionOnWin,
    double MeanSkillCasts = 0, double MeanSkillDamage = 0, double MeanStatusDamage = 0, double MeanStatusesApplied = 0,
    double MeanPlayerSkillCasts = 0, double MeanSecondsOnWin = 0, int OpeningReach = 1, double MeanActionsBeforeContact = 0,
    double MeanSpSpent = 0, double MeanSpRegenerated = 0);

/// <summary>What a duel may be told beyond the content (T-1083). Each null takes the model's own value.</summary>
public sealed record DuelOptions
{
    /// <summary>The model as documented on <see cref="Duel"/>.</summary>
    public static readonly DuelOptions Default = new();

    /// <summary>Cells between the bodies at the start instead of the player's longest attack range.</summary>
    public int? OpeningReach { get; init; }

    /// <summary>The out-of-combat delay of natural regeneration in ms instead of <c>regen.out_of_combat_delay_ms</c> (a test of the regeneration itself).</summary>
    public int? RegenDelayMs { get; init; }
}

/// <summary>
/// One player against one monster: both sides auto-attack at their <c>aspd</c> (the server's Ready() cadence, ignoring tick rounding). The expected-value
/// part models auto-attacks only, with the resolver's exact hit/crit chances, and no range. The simulation draws every swing through the real
/// <see cref="CombatResolver"/> with a seeded <see cref="Pcg32Random"/>, and models the monster's <c>ai.skills</c> as the server's AI does (T-501, ADR-002
/// row 118): when its attack is due, the first skill off cooldown, in range, whose chance roll wins is cast instead (cast time = <c>cast_time_ms</c> ×
/// <c>cast_time_mod</c>, cooldown from the end of the cast), and its effects and the statuses they apply (poison ticks, its DEF modifier) run through the
/// real <see cref="EffectRunner"/>. A monster's <c>phases</c> (T-1018) are not modelled: none fires, and an <c>ai.skills</c> entry with a <c>from_phase</c>
/// above 0 is never cast.
/// <para>
/// <b>Range</b> (T-1083, BALANCING §17). One number of geometry: the cells between the two bodies, edge to edge (the server's <c>Reach</c>, so a monster's
/// <c>hit_radius</c> is in it). The fight starts at the player's longest attack range: its weapon's <c>attack_range</c> (unarmed
/// <c>combat.player_attack_range</c>) or the range of an attack skill of its rotation it can pay for. The monster walks at its <c>move_speed</c> (a cell
/// each 1 / move_speed s, not while a <c>prevents_move</c> status holds it) until it stands within its <c>attack_range</c>; its attack cadence starts
/// then. The player does not walk away (no kiting): while the monster comes it casts what reaches and auto-attacks when the weapon reaches; with nothing in
/// reach it waits, and walks in itself only when the monster does not come (it stopped at a longer range, or is held). A <c>teleport</c> with mode
/// <c>behind_target</c> in a player skill puts it next to the monster. Knockback and pull still move nobody. At one moment, in order: status ticks, the
/// player's cast that ends, a step, the player's swing, a monster cast that ends, the monster's action.
/// </para>
/// <para>
/// <b>Regeneration</b> (T-1083). Both fighters regenerate HP (<c>hp_regen</c>) and the player SP (<c>sp_regen</c>) as the server does
/// (<see cref="Regeneration"/>), paused for <c>regen.out_of_combat_delay_ms</c> after every resolved hit dealt or taken (a miss too; a status tick
/// pauses its bearer only). In a fight of steady blows that pause never ends, so SP is in practice the full pool at the start: as in the game.
/// </para>
/// </summary>
public static class Duel
{
    private const double Epsilon = 1e-9;

    public static DuelResult Run(BalanceSimulator sim, SimCharacter player, MonsterDef monster, int fights, ulong seed) =>
        Run(sim, player, monster, fights, seed, DuelOptions.Default);

    public static DuelResult Run(BalanceSimulator sim, SimCharacter player, MonsterDef monster, int fights, ulong seed, DuelOptions options)
    {
        var monsterSheet = sim.Monster(monster);
        var playerAttack = Profile(sim, player.Sheet, monsterSheet, player.Weapon?.Equip?.WeaponAtk ?? 0, player.Refine,
            player.Weapon?.Equip?.Element, monster.Element, monster.Size, monster.Race);
        var monsterAttack = Profile(sim, monsterSheet, player.Sheet, 0, 0, monster.Element, null, null, null);

        var playerHp = player.Sheet.GetInt("max_hp");
        var monsterHp = monsterSheet.GetInt("max_hp");
        var pAspd = player.Sheet.Get("aspd");
        var mAspd = monsterSheet.Get("aspd");

        var hits = playerAttack.Avg > 0 ? (int)Math.Ceiling(monsterHp / playerAttack.Avg - Epsilon) : 0;
        var swings = playerAttack.Avg > 0 && playerAttack.Hit > 0 ? hits / playerAttack.Hit : double.PositiveInfinity;
        var seconds = pAspd > 0 ? swings / pAspd : double.PositiveInfinity;
        var taken = seconds * mAspd * monsterAttack.Hit * monsterAttack.Avg;
        var hpLeft = Math.Max(0, 1 - taken / playerHp);

        var rng = new Pcg32Random(seed);
        var resolver = new CombatResolver(sim.Combat, rng);
        var world = new DuelWorld(player.Sheet, player.Weapon?.Equip?.WeaponAtk ?? 0, player.Refine, player.Weapon?.Equip?.Element, monsterSheet, monster);
        var runner = new EffectRunner(sim.Combat, sim.Effects, world, rng);
        var skills = MonsterSkills(sim.Effects, monster, monsterSheet);
        var ready = new double[skills.Length];
        const long P = DuelWorld.PlayerId, M = DuelWorld.MonsterId;
        var pSkills = PlayerSkills(sim, player, world, monster, playerHp);
        world.Runner = runner;   // the damage intake (T-1002) runs on the fight's own runner and random source
        world.RegenDelayMs = options.RegenDelayMs ?? sim.Db.Balance.Regen.OutOfCombatDelayMs;
        var pReady = new double[pSkills.Length];
        var maxSp = player.Sheet.GetInt("max_sp");
        var pRange = player.Weapon?.Equip is { } weapon ? Math.Max(1, weapon.AttackRange) : sim.Db.Balance.Combat.PlayerAttackRange;
        var mRange = Math.Max(0, monster.AttackRange);
        var opening = options.OpeningReach ?? OpeningReach(pSkills, pRange, maxSp);
        var wins = 0;
        long playerCasts = 0;
        double winSeconds = 0;
        long winSwings = 0, casts = 0, skillDamage = 0, statusDamage = 0, statuses = 0, beforeContact = 0, spSpent = 0, spRegenerated = 0;
        double winHp = 0;
        for (var i = 0; i < fights; i++)
        {
            world.Reset(playerHp, monsterHp);
            world.SetReach(opening);
            Array.Clear(ready);
            Array.Clear(pReady);
            var sp = maxSp;
            var pCasting = -1;
            var pCastEnd = double.PositiveInfinity;
            var pNext = 0.0;
            var mNext = 0.0;
            var castEnd = double.PositiveInfinity;
            var casting = -1;
            var pSwings = 0;
            var endT = 0.0;
            var contact = double.PositiveInfinity;   // when the monster first stood within its attack range
            var mStep = double.PositiveInfinity;     // when the monster's step in progress ends
            var pStep = double.PositiveInfinity;     // when the player's step in progress ends (it walks in only when the monster does not come)
            var waiting = false;                     // the player has nothing in reach: no swing is due until something changes
            long lastMs = 0;
            double pHpFraction = 0, pSpFraction = 0, mHpFraction = 0;
            Refresh(0);
            while (world.Hp(P) > 0 && world.Hp(M) > 0)
            {
                var statusMs = Math.Min(world.NextStatusEvent(P), world.NextStatusEvent(M));
                var statusAt = statusMs == long.MaxValue ? double.PositiveInfinity : statusMs / 1000.0;
                var monsterAct = casting < 0 && world.Reach <= mRange ? mNext : double.PositiveInfinity;
                var t = Math.Min(Math.Min(Math.Min(pNext, pCastEnd), castEnd), Math.Min(Math.Min(monsterAct, statusAt), Math.Min(mStep, pStep)));
                if (double.IsPositiveInfinity(t)) break;   // nobody can act or move any more: no winner
                var nowMs = (long)Math.Floor(t * 1000 + Epsilon);
                world.NowMs = nowMs;
                Regenerate(nowMs);
                endT = t;
                if (statusAt <= t)
                {
                    runner.TickStatuses(P);
                    runner.TickStatuses(M);
                }
                else if (pCastEnd <= t && pNext > t)
                {
                    var ps = pSkills[pCasting];
                    runner.Run(ps.Skill.Effects, world.Actor(P), ps.Self ? P : M, null, ps.Level);
                    if (ps.Closes) world.SetReach(Math.Min(world.Reach, 1));
                    pReady[pCasting] = t + ps.CooldownS;
                    sp -= ps.SpCost;
                    spSpent += ps.SpCost;
                    pCasting = -1;
                    pCastEnd = double.PositiveInfinity;
                    pNext = t + 1.0 / pAspd;
                }
                else if (mStep <= t || pStep <= t)
                {
                    world.SetReach(world.Reach - 1);
                    if (mStep <= t) mStep = double.PositiveInfinity;
                    else pStep = double.PositiveInfinity;
                }
                else if (pNext <= t && PickPlayerSkill(pSkills, pReady, t, sp, world.Hp(P), playerHp, world.Reach) is var pick and >= 0)
                {
                    pSwings++;
                    playerCasts++;
                    if (t < contact) beforeContact++;
                    var ps = pSkills[pick];
                    if (ps.CastS > 0)
                    {
                        pCasting = pick;
                        pCastEnd = t + ps.CastS;
                        pNext = double.PositiveInfinity;
                    }
                    else
                    {
                        runner.Run(ps.Skill.Effects, world.Actor(P), ps.Self ? P : M, null, ps.Level);
                        if (ps.Closes) world.SetReach(Math.Min(world.Reach, 1));
                        pReady[pick] = t + ps.CooldownS;
                        sp -= ps.SpCost;
                        spSpent += ps.SpCost;
                        pNext = t + 1.0 / pAspd;
                    }
                }
                else if (pNext <= t && world.Reach <= pRange)
                {
                    pSwings++;
                    if (t < contact) beforeContact++;
                    world.Hit(M, resolver.Resolve(Context(player.Sheet, monsterSheet, player.Weapon?.Equip?.WeaponAtk ?? 0, player.Refine,
                        player.Weapon?.Equip?.Element, monster.Element, monster.Size, monster.Race)).Damage);
                    pNext += 1.0 / pAspd;
                }
                else if (pNext <= t)
                {
                    waiting = true;   // nothing reaches: the swing stays due and comes as soon as something does (Refresh)
                    pNext = double.PositiveInfinity;
                }
                else if (castEnd <= t)
                {
                    var skill = skills[casting];
                    runner.Run(skill.Skill.Effects, world.Actor(M), skill.Self ? M : P, null, skill.Level);
                    ready[casting] = castEnd + skill.CooldownS;
                    castEnd = double.PositiveInfinity;
                    casting = -1;
                    if (mNext < t) mNext = t;   // as the AI: an attack that fell due during the cast comes at once
                }
                else
                {
                    mNext += 1.0 / mAspd;
                    casting = PickSkill(skills, ready, t, rng, world.Reach);
                    if (casting >= 0)
                    {
                        casts++;
                        castEnd = t + skills[casting].CastS;
                    }
                    else
                    {
                        world.Hit(P, resolver.Resolve(Context(monsterSheet, player.Sheet, 0, 0, monster.Element, null, null, null)).Damage);
                    }
                }
                Refresh(t);
            }
            if (world.Hp(M) <= 0)
            {
                wins++;
                winSwings += pSwings;
                winSeconds += endT;
                winHp += world.Hp(P) / (double)playerHp;
            }
            skillDamage += world.SkillDamage;
            statusDamage += world.StatusDamage;
            statuses += world.StatusesApplied;
            runner.EndAll(P, StatusEndReasons.Died);   // takes the statuses' modifiers off the shared player sheet for the next fight
            runner.EndAll(M, StatusEndReasons.Died);

            // After each moment: the monster's arrival, who walks, and whether a waiting player has something in reach again.
            void Refresh(double now)
            {
                var inRange = world.Reach <= mRange;
                if (inRange && double.IsPositiveInfinity(contact))
                {
                    contact = now;
                    if (mNext < now) mNext = now;   // as the AI: its attack cadence starts when it is in range, nothing banked from the walk
                }
                var mSpeed = monsterSheet.Get(DerivedStats.MoveSpeed);
                var mWalks = !inRange && casting < 0 && mSpeed > 0 && world.StatusesOf(M, false) is not { PreventsMove: true };
                if (!mWalks) mStep = double.PositiveInfinity;
                else if (double.IsPositiveInfinity(mStep)) mStep = now + 1.0 / mSpeed;
                if (!waiting)
                {
                    pStep = double.PositiveInfinity;
                    return;
                }
                if (world.Reach <= pRange || PickPlayerSkill(pSkills, pReady, now, sp, world.Hp(P), playerHp, world.Reach) >= 0)
                {
                    waiting = false;
                    pNext = now;
                    pStep = double.PositiveInfinity;
                    return;
                }
                pNext = NextReady(pSkills, pReady, now, sp, world.Reach);   // a cooldown that ends may bring a skill that reaches
                var pSpeed = player.Sheet.Get(DerivedStats.MoveSpeed);
                var pWalks = mWalks == false && world.Reach > 0 && pSpeed > 0 && world.StatusesOf(P, false) is not { PreventsMove: true };
                if (!pWalks) pStep = double.PositiveInfinity;
                else if (double.IsPositiveInfinity(pStep)) pStep = now + 1.0 / pSpeed;
            }

            // Natural regeneration from the last moment to this one, outside each fighter's out-of-combat delay.
            void Regenerate(long nowMs)
            {
                var from = Math.Max(lastMs, world.RegenResumeMs(P));
                if (nowMs > from)
                {
                    world.Regenerated(P, Regeneration.Step(ref pHpFraction, player.Sheet.Get(DerivedStats.HpRegen), nowMs - from, world.Hp(P), playerHp));
                    var before = sp;
                    sp = Regeneration.Step(ref pSpFraction, player.Sheet.Get(DerivedStats.SpRegen), nowMs - from, sp, maxSp);
                    spRegenerated += sp - before;
                }
                from = Math.Max(lastMs, world.RegenResumeMs(M));
                if (nowMs > from)
                    world.Regenerated(M, Regeneration.Step(ref mHpFraction, monsterSheet.Get(DerivedStats.HpRegen), nowMs - from, world.Hp(M), monsterHp));
                lastMs = nowMs;
            }
        }

        double PerFight(long total) => fights > 0 ? total / (double)fights : 0;
        return new DuelResult(playerHp, monsterHp, pAspd, mAspd, playerAttack.Hit, playerAttack.Avg, monsterAttack.Hit, monsterAttack.Avg,
            swings, seconds, hpLeft, fights, fights > 0 ? wins / (double)fights : 0,
            wins > 0 ? winSwings / (double)wins : 0, wins > 0 ? winHp / wins : 0,
            PerFight(casts), PerFight(skillDamage), PerFight(statusDamage), PerFight(statuses), PerFight(playerCasts), wins > 0 ? winSeconds / wins : 0,
            opening, PerFight(beforeContact), PerFight(spSpent), PerFight(spRegenerated));
    }

    /// <summary>The longest of the weapon's range and the ranges of the rotation's attack skills that a full SP pool pays for.</summary>
    private static int OpeningReach(PlayerSkill[] skills, int weaponRange, int maxSp)
    {
        var reach = weaponRange;
        foreach (var s in skills)
            if (!s.Self && !s.Heal && s.SpCost <= maxSp) reach = Math.Max(reach, s.Range);
        return reach;
    }

    /// <summary>The earliest time after <paramref name="t"/> a skill the player can pay for and that reaches comes off cooldown, or infinity.</summary>
    private static double NextReady(PlayerSkill[] skills, double[] ready, double t, int sp, int reach)
    {
        var next = double.PositiveInfinity;
        for (var i = 0; i < skills.Length; i++)
        {
            var s = skills[i];
            if (ready[i] > t + Epsilon && s.SpCost <= sp && (s.Self || s.Range >= reach)) next = Math.Min(next, ready[i]);
        }
        return next;
    }

    private sealed record PlayerSkill(CompiledSkill Skill, int Level, double CastS, double CooldownS, int SpCost, bool Self, bool Heal, double Estimate,
        int Range, bool Closes);

    /// <summary>
    /// The player's usable active skills, in the order the rotation tries them: attack skills by estimated damage per cast, highest first (the
    /// estimate is the mean of 200 real casts at a huge-HP dummy of the monster's sheet), then heals. A skill is usable when its weapon type is worn.
    /// </summary>
    private static PlayerSkill[] PlayerSkills(BalanceSimulator sim, SimCharacter player, DuelWorld world, MonsterDef monster, int playerHp)
    {
        var list = new List<PlayerSkill>();
        if (player.Skills == null) return [];
        var f = new FormulaContext();
        var weaponType = player.Weapon?.Equip?.WeaponType ?? WeaponTypes.Unarmed;
        foreach (var pair in player.Skills.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (pair.Value < 1 || !sim.Effects.TryGetSkill(pair.Key, out var skill) || skill.Def.Passive) continue;
            if (!Game.Shared.Skills.SkillRules.WeaponAllowed(skill.Def, weaponType)) continue;
            var damaging = HasEffect(skill.Effects, "damage");
            var heals = HasEffect(skill.Effects, "heal");
            if (!damaging && !heals) continue;
            f.Clear();
            player.Sheet.WriteTo(f);
            f[FormulaVariables.SkillLevel] = pair.Value;
            var cast = Math.Max(0, Math.Floor(skill.CastTimeMs.Evaluate(f) * player.Sheet.Get(DerivedStats.CastTimeMod) + Epsilon));
            var cooldown = Math.Max(0, Math.Floor(skill.CooldownMs.Evaluate(f) + Epsilon));
            var cost = (int)Math.Max(0, Math.Floor(skill.SpCost.Evaluate(f) + Epsilon));
            var self = (!skill.Def.Target.Ground && skill.Def.Target.Range <= 0) || skill.Def.Target.Friendly;
            var estimate = 0.0;
            if (damaging)
            {
                const int Samples = 200;
                const int Huge = int.MaxValue / 2;
                var dry = new Pcg32Random(12345);
                var dryRunner = new EffectRunner(sim.Combat, sim.Effects, world, dry);
                world.Runner = dryRunner;
                long total = 0;
                for (var i = 0; i < Samples; i++)
                {
                    world.Reset(playerHp, Huge);
                    dryRunner.Run(skill.Effects, world.Actor(DuelWorld.PlayerId), self ? DuelWorld.PlayerId : DuelWorld.MonsterId, null, pair.Value);
                    total += Huge - world.Hp(DuelWorld.MonsterId);
                    dryRunner.EndAll(DuelWorld.PlayerId, StatusEndReasons.Died);
                    dryRunner.EndAll(DuelWorld.MonsterId, StatusEndReasons.Died);
                }
                estimate = total / (double)Samples;
            }
            list.Add(new PlayerSkill(skill, pair.Value, cast / 1000, cooldown / 1000, cost, self, !damaging, estimate,
                Game.Shared.Skills.SkillRules.Range(skill.Def.Target, player.Sheet), HasTeleportBehind(skill.Effects)));
        }
        return list.OrderBy(s => s.Heal).ThenByDescending(s => s.Estimate).ToArray();
    }

    /// <summary>A <c>teleport</c> with mode <c>behind_target</c>: the skill puts its caster next to the target (T-1083).</summary>
    private static bool HasTeleportBehind(IReadOnlyList<CompiledEffect> effects)
    {
        foreach (var e in effects)
        {
            if (e.Def is TeleportEffect { Mode: TeleportModes.BehindTarget }) return true;
            if (e is CompiledArea area && HasTeleportBehind(area.Children)) return true;
        }
        return false;
    }

    private static bool HasEffect(IReadOnlyList<CompiledEffect> effects, string type)
    {
        foreach (var e in effects)
        {
            if (e.Type == type) return true;
            if (e is CompiledArea area && HasEffect(area.Children, type)) return true;
        }
        return false;
    }

    /// <summary>
    /// The rotation: the first attack skill that is off cooldown, affordable and reaches <paramref name="reach"/> (T-1083); a heal only below half HP; else
    /// -1 (auto-attack).
    /// </summary>
    private static int PickPlayerSkill(PlayerSkill[] skills, double[] ready, double t, int sp, int hp, int maxHp, int reach)
    {
        for (var i = 0; i < skills.Length; i++)
        {
            var s = skills[i];
            if (t + Epsilon < ready[i] || s.SpCost > sp || (!s.Self && s.Range < reach)) continue;
            if (s.Heal && hp * 2 >= maxHp) continue;
            return i;
        }
        return -1;
    }

    private sealed record DuelSkill(CompiledSkill Skill, int Level, double Chance, double CastS, double CooldownS, bool Self, int Range);

    /// <summary>The monster's <c>ai.skills</c> with their cast time and cooldown worked out once (they depend on the skill level and the monster's stats only).</summary>
    private static DuelSkill[] MonsterSkills(EffectLibrary effects, MonsterDef monster, Game.Shared.Stats.StatSheet sheet)
    {
        var list = new List<DuelSkill>();
        var f = new FormulaContext();
        foreach (var entry in monster.Ai.Skills)
        {
            if (entry.FromPhase > 0) continue;   // T-1018: the duel runs no phases, so a skill a phase unlocks is never cast in it
            if (!effects.TryGetSkill(entry.SkillId, out var skill)) continue;
            var level = Math.Max(1, entry.Level);
            f.Clear();
            sheet.WriteTo(f);
            f[FormulaVariables.SkillLevel] = level;
            var cast = Math.Max(0, Math.Floor(skill.CastTimeMs.Evaluate(f) * sheet.Get(DerivedStats.CastTimeMod) + Epsilon));
            var cooldown = Math.Max(0, Math.Floor(skill.CooldownMs.Evaluate(f) + Epsilon));
            var self = !skill.Def.Target.Ground && skill.Def.Target.Range <= 0;
            list.Add(new DuelSkill(skill, level, entry.Chance, cast / 1000, cooldown / 1000, self, Game.Shared.Skills.SkillRules.Range(skill.Def.Target, sheet)));
        }
        return list.ToArray();
    }

    /// <summary>
    /// As the AI: the first skill off cooldown that reaches <paramref name="reach"/> (a self skill always does) and whose chance roll wins (a roll only for a
    /// chance strictly between 0 and 1), or -1.
    /// </summary>
    private static int PickSkill(DuelSkill[] skills, double[] ready, double t, IRandom rng, int reach)
    {
        for (var i = 0; i < skills.Length; i++)
        {
            if (t + Epsilon < ready[i] || (!skills[i].Self && skills[i].Range < reach)) continue;
            var chance = skills[i].Chance;
            if (!(chance > 0) || (chance < 1 && rng.NextDouble() >= chance)) continue;
            return i;
        }
        return -1;
    }

    private static AttackContext Context(StatSheet attacker, StatSheet defender, int weaponAtk, int refine, string? attackerElement,
        string? defenderElement, string? defenderSize, string? defenderRace) => new()
    {
        Attacker = attacker,
        Defender = defender,
        WeaponAtk = weaponAtk,
        Refine = refine,
        AttackerElement = attackerElement,
        DefenderElement = defenderElement,
        DefenderSize = defenderSize,
        DefenderRace = defenderRace,
    };

    /// <summary>Exact hit chance and crit-weighted average damage of a landed hit (rolls forced, as in <see cref="DamageProfiler"/>).</summary>
    private static (double Hit, double Avg) Profile(BalanceSimulator sim, StatSheet attacker, StatSheet defender, int weaponAtk, int refine,
        string? attackerElement, string? defenderElement, string? defenderSize, string? defenderRace)
    {
        var breakdown = new DamageBreakdown();
        AttackContext Ctx()
        {
            var c = Context(attacker, defender, weaponAtk, refine, attackerElement, defenderElement, defenderSize, defenderRace);
            c.Breakdown = breakdown;
            return c;
        }
        var crit = new CombatResolver(sim.Combat, new Fixed(0, 0)).Resolve(Ctx());
        var hit = breakdown.TryGet(BreakdownSteps.HitChance, out var h) ? h : 1;
        var critChance = breakdown.TryGet(BreakdownSteps.CritChance, out var c2) ? c2 : 0;
        var normal = new CombatResolver(sim.Combat, new Fixed(0, 1 - Epsilon)).Resolve(Ctx());
        var avg = critChance > 0 ? (1 - critChance) * normal.Damage + critChance * crit.Damage : normal.Damage;
        return (hit, avg);
    }

    private sealed class Fixed : IRandom
    {
        private readonly double[] _values;
        private int _next;

        public Fixed(params double[] values) => _values = values;

        public double NextDouble() => _values[Math.Min(_next++, _values.Length - 1)];

        public uint NextUInt() => throw new NotSupportedException();

        public int Next(int maxExclusive) => throw new NotSupportedException();
    }
}
