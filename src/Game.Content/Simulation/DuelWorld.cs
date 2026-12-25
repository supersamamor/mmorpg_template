using Game.Shared.Combat;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Stats;
using Game.Shared.World;

namespace Game.Content.Simulation;

/// <summary>
/// The two fighters of a <see cref="Duel"/> as an <see cref="IEffectWorld"/>, so monster skills and the statuses they apply run through the real
/// <see cref="EffectRunner"/>. No geometry: knockback, pull, teleport and summon do nothing here; an area holds the caster (friendly) or the other
/// fighter (hostile). HP is tracked here; damage taken from skills and from status ticks is counted for the report. T-1083: the gap between the two bodies
/// (<see cref="Reach"/>) is the one geometry: the monster stands that many cells east of the player, so the formula variable <c>distance</c> and a status's
/// range read it; and every resolved hit pauses natural regeneration as the server's combat does (<see cref="RegenResumeMs"/>).
/// </summary>
internal sealed class DuelWorld : IEffectWorld
{
    public const long PlayerId = 1;
    public const long MonsterId = 2;

    private readonly EffectActor[] _actors = new EffectActor[3];
    private readonly StatusSet[] _statuses = [new(), new(), new()];
    private readonly int[] _hp = new int[3];
    private readonly int[] _maxHp = new int[3];
    private readonly long[] _regenResumeMs = new long[3];

    public DuelWorld(StatSheet player, int weaponAtk, int refine, string? weaponElement, StatSheet monster, MonsterDef def)
    {
        _actors[PlayerId] = new EffectActor(PlayerId, player, new GridCell(0, 0), "e", false, true, weaponElement, weaponAtk: weaponAtk, refine: refine);
        _actors[MonsterId] = new EffectActor(MonsterId, monster, new GridCell(1, 0), "w", false, false, def.Element, def.Element, def.Race, def.Size);
    }

    public long NowMs { get; set; }

    /// <summary><c>regen.out_of_combat_delay_ms</c>: how long after a resolved hit dealt or taken a fighter does not regenerate (T-1083).</summary>
    public int RegenDelayMs { get; set; }

    /// <summary>Cells between the two bodies, edge to edge (T-1083): 1 is melee. Moves the monster's actor; set it with <see cref="SetReach"/>.</summary>
    public int Reach { get; private set; } = 1;

    /// <summary>No natural regeneration for <paramref name="id"/> before this time (the out-of-combat delay after its last resolved hit, as the server).</summary>
    public long RegenResumeMs(long id) => _regenResumeMs[id];

    /// <summary>Puts the monster <paramref name="reach"/> cells (at least 0) from the player.</summary>
    public void SetReach(int reach)
    {
        Reach = Math.Max(0, reach);
        var a = _actors[MonsterId];
        _actors[MonsterId] = new EffectActor(a.Id, a.Stats, new GridCell(Reach, 0), a.Facing, false, a.Player, a.AttackElement, a.DefenseElement, a.Race, a.Size,
            a.WeaponAtk, a.Refine);
    }

    /// <summary>Sets a living fighter's HP from natural regeneration (the caller keeps it at or below max).</summary>
    public void Regenerated(long id, int hp)
    {
        if (_hp[id] > 0) _hp[id] = Math.Min(_maxHp[id], hp);
    }

    public int MaxHp(long id) => _maxHp[id];

    public MapGrid? Grid => null;

    /// <summary>HP damage the player took from monster skill hits this fight.</summary>
    public long SkillDamage { get; private set; }

    /// <summary>HP damage the player took from status ticks this fight.</summary>
    public long StatusDamage { get; private set; }

    /// <summary>Statuses the player received (started, stacked or refreshed) this fight.</summary>
    public int StatusesApplied { get; private set; }

    public int Hp(long id) => _hp[id];

    /// <summary>The fight's runner, for the damage intake (T-1002); without one damage goes straight to HP.</summary>
    public EffectRunner? Runner { get; set; }

    /// <summary>An auto-attack on <paramref name="id"/> by the other fighter.</summary>
    public void Hit(long id, int damage) => Take(id == PlayerId ? MonsterId : PlayerId, id, damage, fromStatus: false, redirected: false, attack: damage > 0);

    /// <summary>Damage through the intake (shields, immunity, redirect, cheat death), then HP, then the reactions, as the server's combat does it.</summary>
    private void Take(long attacker, long target, int damage, bool fromStatus, bool redirected, bool attack)
    {
        // As the server's combat (CombatSystem.Land): any resolved hit, a miss too, is combat for both; a status tick only for its bearer.
        var resume = NowMs + RegenDelayMs;
        if (!fromStatus) _regenResumeMs[attacker] = resume;
        _regenResumeMs[target] = resume;
        var runner = Runner;
        var intake = runner is null ? new DamageIntake(damage) : runner.TakeDamage(attacker, target, damage, fromStatus, redirected);
        var before = _hp[target];
        _hp[target] = Math.Max(0, before - intake.Damage);
        if (runner is null) return;
        if (_hp[target] < before && _hp[target] > 0) runner.BreakOnDamage(target);   // T-1003: a sleep ends when its bearer loses HP
        if (intake.Prevented is { } saved) runner.RunLethal(attacker, target, saved);
        if (attack && _hp[target] > 0) runner.RunStruck(attacker, target);
    }

    /// <summary>Starts a fight: full HP, no statuses (the caller ends the last fight's statuses first, which removes their modifiers).</summary>
    public void Reset(int playerHp, int monsterHp)
    {
        _hp[PlayerId] = _maxHp[PlayerId] = playerHp;
        _hp[MonsterId] = _maxHp[MonsterId] = monsterHp;
        NowMs = 0;
        Array.Clear(_regenResumeMs);
        SetReach(1);
        SkillDamage = 0;
        StatusDamage = 0;
        StatusesApplied = 0;
        _statuses[PlayerId].ClearCooldowns();   // each fight is a fresh one: no on_lethal cooldown left from the last
        _statuses[MonsterId].ClearCooldowns();
    }

    /// <summary>The earliest time a status of <paramref name="id"/> ticks or ends, or <see cref="long.MaxValue"/>.</summary>
    public long NextStatusEvent(long id)
    {
        var next = long.MaxValue;
        foreach (var s in _statuses[id].Active) next = Math.Min(next, Math.Min(s.NextTickMs, s.EndsAtMs));
        return next;
    }

    public EffectActor Actor(long id) => _actors[id];

    public bool TryGetActor(long id, out EffectActor actor)
    {
        if (id is not (PlayerId or MonsterId))
        {
            actor = default;
            return false;
        }
        var a = _actors[id];
        actor = new EffectActor(a.Id, a.Stats, a.Cell, a.Facing, _hp[id] <= 0, a.Player, a.AttackElement, a.DefenseElement, a.Race, a.Size, a.WeaponAtk, a.Refine);
        return true;
    }

    public StatusSet? StatusesOf(long id, bool create) => id is PlayerId or MonsterId ? _statuses[id] : null;

    public void CollectArea(in EffectActor caster, GridCell center, int radius, bool friendly, List<long> into)
    {
        into.Clear();
        var id = friendly ? caster.Id : caster.Id == PlayerId ? MonsterId : PlayerId;
        if (_hp[id] > 0) into.Add(id);
    }

    public int Damage(in EffectActor caster, long target, AttackResult result, bool fromStatus)
    {
        var before = _hp[target];
        Take(caster.Id, target, result.Damage, fromStatus, redirected: false, attack: !fromStatus && result.Hit);
        var lost = Math.Max(0, before - _hp[target]);
        if (target != PlayerId) return lost;
        if (fromStatus) StatusDamage += before - _hp[target];
        else SkillDamage += before - _hp[target];
        return lost;
    }

    /// <summary>A duel ends at the first death: a <c>revive</c> does nothing in a simulated fight (T-1019).</summary>
    public void Revive(long caster, long target, int hpPercent)
    {
    }

    /// <summary>The duel keeps its casts in its own loop (<see cref="Duel"/>), not in this world: an <c>interrupt</c> does nothing in a simulated fight (T-1003).</summary>
    public void Interrupt(long caster, long target)
    {
    }

    /// <summary>A duel has one monster and one player: there is no target to choose, so a <c>taunt</c> does nothing in a simulated fight (T-1004).</summary>
    public void Taunt(long caster, long target, long durationMs)
    {
    }

    /// <summary>The duel keeps its skill timers in its own loop (<see cref="Duel"/>), not in this world: a <c>reduce_cooldown</c> does nothing in a simulated fight (T-1006).</summary>
    public void ReduceCooldown(long caster, long target, string? skillId, long ms, double percent)
    {
    }

    public int HpOf(long id) => id is PlayerId or MonsterId ? _hp[id] : 0;

    public bool Redirect(long attacker, long bearer, long protector, ActiveStatus status, int amount, bool fromStatus)
    {
        if (protector is not (PlayerId or MonsterId) || _hp[protector] <= 0) return false;
        Take(attacker, protector, amount, fromStatus, redirected: true, attack: false);
        return true;
    }

    public void Absorbed(long attacker, long bearer, ActiveStatus status, int amount)
    {
    }

    public void DeathPrevented(long attacker, long bearer, ActiveStatus status, long readyAtMs)
    {
    }

    public void Heal(long caster, long target, int amount)
    {
        if (_hp[target] > 0) _hp[target] = Math.Min(_maxHp[target], _hp[target] + amount);
    }

    public void RestoreSp(long caster, long target, int amount)
    {
    }

    public void StatusStarted(long caster, long target, ActiveStatus status, StatusChange change)
    {
        if (target == PlayerId) StatusesApplied++;
    }

    public void StatusEnded(long target, ActiveStatus status, string? reason)
    {
    }

    public void Knockback(long caster, long target, GridCell from, GridCell to)
    {
    }

    public void Pull(long caster, long target, GridCell from, GridCell to)
    {
    }

    public void Blink(long caster, GridCell from, GridCell to)
    {
    }

    public void Teleport(long caster, TeleportEffect effect)
    {
    }

    public void Summon(long caster, SummonEffect effect, GridCell near)
    {
    }

    public void ResetStats(long caster, long target)
    {
    }

    public void ResetSkills(long caster, long target)
    {
    }

    /// <summary>A duel has no services: an <c>open_service</c> does nothing in a simulated fight (T-1022).</summary>
    public void OpenService(long caster, string service)
    {
    }

    /// <summary>A duel has no ground and nobody walks: a <c>zone</c> places nothing in a simulated fight (T-1008).</summary>
    public void PlaceZone(in EffectActor caster, CompiledZone zone, GridCell center, int level, long durationMs)
    {
    }

    public void AreaApplied(long caster, GridCell center, int radius, int targets)
    {
    }
}
