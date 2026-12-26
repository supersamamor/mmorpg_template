using System;
using System.Collections.Generic;
using Game.Client.Core.World;
using Game.Shared.Protocol;

namespace Game.Client.Core.Combat;

/// <summary>
/// Turns a delta's <c>hits</c> into timed presentation (ARCHITECTURE §7.6). A hit that arrives at view time <c>t</c> swings the attacker at <c>t + render delay</c>
/// (so it lines up with the movement on screen and never shows before the attacker has reached range) and lands at the swing plus the attacker's impact delay
/// (theme data, with a safe default). At the landing the target flinches (not on a miss) and <see cref="Impact"/> fires once. Hits that are late by more than
/// <c>StaleHitSeconds</c> when the clock gets to them (a stall, a resume) are dropped, never replayed, and a snapshot forgets everything pending (ADR-002 row 101).
/// Pending hits sit in a list that stops growing once warm, so nothing allocates per hit.
/// </summary>
public sealed class CombatTimeline
{
    private const int MaxPending = 256;

    private readonly WorldView _world;
    private readonly ClientConfig _config;
    private readonly List<Pending> _pending = new List<Pending>(64);
    private readonly List<PendingUse> _uses = new List<PendingUse>(16);   // T-1092
    private long _lastTick = long.MinValue;
    private long _lastUseTick = long.MinValue;
    private long _expectedAttacker;
    private long _expectedTarget;
    private double _expectedUntil = double.NegativeInfinity;

    internal CombatTimeline(WorldView world, ClientConfig config)
    {
        _world = world;
        _config = config;
    }

    /// <summary>Fires once per hit at the moment it lands on screen. The one timing source for numbers, effects and audio.</summary>
    public event ImpactHandler? Impact;

    /// <summary>T-1092: fires once per skill hit when its attacker swings (not for a stale one): where a bolt sets off.</summary>
    public event SkillSwingHandler? Swing;

    /// <summary>T-1092: fires once per skill use that hit nothing, when render time reaches it.</summary>
    public event SkillUseHandler? Used;

    /// <summary>T-1092: skill uses waiting for their moment.</summary>
    public int PendingUses => _uses.Count;

    /// <summary>Hits waiting for their moment.</summary>
    public int PendingCount => _pending.Count;

    /// <summary>Hits dropped because they were stale, a duplicate tick, or the queue was full (for measuring).</summary>
    public long Dropped { get; private set; }

    /// <summary>How long the attacker's impact takes after the swing starts, in seconds. Set by the theme layer; null means the config default for everyone.</summary>
    public Func<EntityView, double>? ImpactDelay { get; set; }

    /// <summary>Queues this delta's hits. <paramref name="tick"/> below 0 means unknown; a tick not newer than the last one is a duplicate and ignored.</summary>
    internal void Apply(IReadOnlyList<HitRecord> hits, double now, long tick)
    {
        if (tick >= 0)
        {
            if (tick <= _lastTick)
            {
                Dropped += hits.Count;
                return;
            }
            _lastTick = tick;
        }
        var swingAt = now + _world.RenderDelay;
        for (var i = 0; i < hits.Count; i++)
        {
            var hit = hits[i];
            var attacker = _world.Find(hit.Attacker);
            var target = _world.Find(hit.Target);
            if (attacker is null && target is null) continue;
            if (_pending.Count >= MaxPending)
            {
                _pending.RemoveAt(0);
                Dropped++;
            }
            var kind = HitKinds.Of(hit.Result);
            var delay = attacker is not null && ImpactDelay is { } source ? source(attacker) : _config.ImpactDelaySeconds;
            delay = Math.Max(0, Math.Min(_config.MaxImpactDelaySeconds, double.IsNaN(delay) ? _config.ImpactDelaySeconds : delay));
            if (kind == HitKind.Status) delay = 0;   // no swing to wait for
            _pending.Add(new Pending
            {
                Attacker = hit.Attacker,
                Target = hit.Target,
                Amount = hit.Amount,
                Kind = kind,
                Skill = hit.Skill,
                SwingAt = swingAt,
                ImpactAt = swingAt + delay,
                X = target?.X ?? attacker!.X,
                Z = target?.Z ?? attacker!.Z,
            });
        }
    }

    /// <summary>
    /// T-1063: <paramref name="attacker"/> was already shown swinging at <paramref name="target"/> (a predicted swing): its first hit on that target whose swing
    /// comes before <paramref name="until"/> lands without a second swing.
    /// </summary>
    internal void ExpectSwing(long attacker, long target, double until)
    {
        _expectedAttacker = attacker;
        _expectedTarget = target;
        _expectedUntil = until;
    }

    /// <summary>The latest moment a pending hit lands on <paramref name="target"/>, or <paramref name="fallback"/> if none is later (a death waits for its killing blow).</summary>
    internal double LatestImpactOn(long target, double fallback)
    {
        var latest = fallback;
        for (var i = 0; i < _pending.Count; i++)
            if (_pending[i].Target == target && _pending[i].ImpactAt > latest) latest = _pending[i].ImpactAt;
        return latest;
    }

    /// <summary>
    /// T-1092: queues a delta's <c>uses</c>; each shows when render time reaches it (now + the render delay, as a swing). A tick not newer than the last is a duplicate
    /// and ignored; uses whose caster and target are both out of view show nothing.
    /// </summary>
    internal void ApplyUses(IReadOnlyList<UseRecord> uses, double now, long tick)
    {
        if (tick >= 0)
        {
            if (tick <= _lastUseTick) return;
            _lastUseTick = tick;
        }
        var at = now + _world.RenderDelay;
        for (var i = 0; i < uses.Count; i++)
        {
            var use = uses[i];
            if (_uses.Count >= MaxPending)
            {
                _uses.RemoveAt(0);
                Dropped++;
            }
            _uses.Add(new PendingUse { Caster = use.Caster, Skill = use.Skill, Target = use.Target, CellX = use.Cell.X, CellY = use.Cell.Y, At = at });
        }
    }

    /// <summary>A snapshot replaces state, not history: nothing pending survives it.</summary>
    internal void Clear(long tick)
    {
        _pending.Clear();
        _uses.Clear();
        _lastUseTick = tick;
        _lastTick = tick;
        _expectedUntil = double.NegativeInfinity;
    }

    /// <summary>
    /// Plays what is due at view time <paramref name="now"/>, in the order the hits came (T-1092 batch b: a chain's hops land in the server's order). Costs one
    /// comparison when nothing is pending.
    /// </summary>
    internal void Advance(double now)
    {
        if (_uses.Count > 0) AdvanceUses(now);
        if (_pending.Count == 0) return;
        var stale = _config.StaleHitSeconds;
        var kept = 0;
        var count = _pending.Count;
        for (var i = 0; i < count; i++)
        {
            var pending = _pending[i];
            if (now >= pending.SwingAt && !pending.Swung)
            {
                pending.Swung = true;
                if (pending.Attacker == _expectedAttacker && pending.Target == _expectedTarget && pending.SwingAt <= _expectedUntil && pending.Kind != HitKind.Status)
                    _expectedUntil = double.NegativeInfinity;   // T-1063: this swing was shown at the tap
                else if (now - pending.SwingAt <= stale && pending.Kind != HitKind.Status) _world.Find(pending.Attacker)?.MarkAttack();
                if (pending.Skill is not null && pending.Kind != HitKind.Status && now - pending.SwingAt <= stale) SwingOf(in pending, now);
            }
            if (now < pending.ImpactAt)
            {
                _pending[kept++] = pending;
                continue;
            }
            if (now - pending.ImpactAt > stale)
            {
                Dropped++;
                continue;
            }
            Land(in pending, now);
        }
        if (kept < count) _pending.RemoveRange(kept, count - kept);
    }

    private void Land(in Pending pending, double now)
    {
        var target = _world.Find(pending.Target);
        double x = pending.X, z = pending.Z;
        if (target is not null)
        {
            x = target.X;
            z = target.Z;
            if (pending.Kind is HitKind.Hit or HitKind.Crit) target.MarkHit();
        }
        var side = SideOf(pending.Attacker, pending.Target);
        var impact = new HitImpact(pending.Attacker, pending.Target, pending.Amount, pending.Kind, side, x, z, now, pending.Skill);
        Impact?.Invoke(in impact);
    }

    private HitSide SideOf(long attacker, long? target) =>
        attacker == _world.OwnId ? HitSide.Dealt : target == _world.OwnId ? HitSide.Taken : HitSide.Other;

    /// <summary>T-1092: a skill hit's swing, with where its attacker and target stand now.</summary>
    private void SwingOf(in Pending pending, double now)
    {
        if (Swing is null) return;
        var attacker = _world.Find(pending.Attacker);
        var target = _world.Find(pending.Target);
        double toX = target?.X ?? pending.X, toZ = target?.Z ?? pending.Z;
        var swing = new SkillSwing(pending.Attacker, pending.Target, pending.Skill!, SideOf(pending.Attacker, pending.Target), attacker?.X ?? toX, attacker?.Z ?? toZ,
            toX, toZ, now, Math.Max(now, pending.ImpactAt));
        Swing.Invoke(in swing);
    }

    /// <summary>T-1092: shows the uses whose moment has come (in arrival order); a stale one is dropped, never replayed.</summary>
    private void AdvanceUses(double now)
    {
        var stale = _config.StaleHitSeconds;
        var shown = 0;
        while (shown < _uses.Count && _uses[shown].At <= now) shown++;
        for (var i = 0; i < shown; i++)
        {
            var use = _uses[i];
            if (now - use.At > stale)
            {
                Dropped++;
                continue;
            }
            var caster = _world.Find(use.Caster);
            var target = use.Target is { } id ? _world.Find(id) : null;
            if (caster is null && target is null && use.Target is not null) continue;   // nobody left in view to show it on
            double x = target?.X ?? use.CellX + 0.5, z = target?.Z ?? use.CellY + 0.5;
            var shownUse = new SkillUseShown(use.Caster, use.Skill, use.Target, SideOf(use.Caster, use.Target), caster?.X ?? x, caster?.Z ?? z, x, z, now,
                use.CellX + 0.5, use.CellY + 0.5);
            Used?.Invoke(in shownUse);
        }
        if (shown > 0) _uses.RemoveRange(0, shown);
    }

    private struct Pending
    {
        public long Attacker;
        public long Target;
        public int Amount;
        public HitKind Kind;
        public string? Skill;
        public double SwingAt;
        public double ImpactAt;
        public double X;
        public double Z;
        public bool Swung;
    }

    private struct PendingUse
    {
        public long Caster;
        public string Skill;
        public long? Target;
        public int CellX;
        public int CellY;
        public double At;
    }
}
