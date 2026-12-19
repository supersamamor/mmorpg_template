using System;
using System.Collections.Generic;

namespace Game.Shared.Effects
{
    /// <summary>What an <c>apply_status</c> did to the bearer's statuses (<see cref="StatusSet.Apply"/>).</summary>
    public enum StatusChange
    {
        /// <summary>The status was not there: it starts with one stack.</summary>
        Applied,

        /// <summary>It was there below <c>max_stacks</c>: one more stack, and its end time refreshed.</summary>
        Stacked,

        /// <summary>It was there at <c>max_stacks</c>: only its end time refreshed.</summary>
        Refreshed,
    }

    /// <summary>One status on one bearer. Mutable; owned by its <see cref="StatusSet"/> and changed only through it and the runner.</summary>
    public sealed class ActiveStatus
    {
        internal ActiveStatus(CompiledStatus status) => Status = status;

        /// <summary>The status.</summary>
        public CompiledStatus Status { get; }

        /// <summary>Its id.</summary>
        public string Id => Status.Id;

        /// <summary>Stacks, 1..<c>max_stacks</c>.</summary>
        public int Stacks { get; internal set; }

        /// <summary>Simulated time it started.</summary>
        public long StartedAtMs { get; internal set; }

        /// <summary>Simulated time it ends (it expires on the first tick at or after it).</summary>
        public long EndsAtMs { get; internal set; }

        /// <summary>Simulated time its next <c>on_tick</c> is due; <see cref="long.MaxValue"/> for a status that does not tick.</summary>
        public long NextTickMs { get; internal set; }

        /// <summary>
        /// Who applied it (the latest applier when re-applied): its numbers feed the <c>on_tick</c> formulas, and its id gets the kill credit and
        /// the EXP share for tick damage.
        /// </summary>
        public EffectActor Source { get; internal set; }

        /// <summary>The formula variable <c>level</c> of the skill (or item: 1) that applied it, for its <c>on_apply</c> and <c>on_tick</c> formulas.</summary>
        public int Level { get; internal set; }

        /// <summary>
        /// What is left of its <c>absorb</c> pool (T-1002); 0 for a status without one. Server-side only: never sent to a client.
        /// </summary>
        public long AbsorbLeft { get; internal set; }

        /// <summary>
        /// True for a status an aura holds (T-1007): it has no timer (<see cref="EndsAtMs"/> is <see cref="StatusSet.NoEnd"/>), its
        /// <see cref="Source"/> is the aura's bearer, and it ends only when the aura system lets go of it, or with its bearer's death or change
        /// of map. A <c>remove_status</c> and a timed <c>apply_status</c> leave it alone.
        /// </summary>
        public bool Held { get; internal set; }

        /// <summary>Its <c>redirect</c> share, 0–1, as evaluated when it was last applied (T-1002); 0 for a status without one.</summary>
        public double RedirectShare { get; internal set; }
    }

    /// <summary>
    /// The statuses on one entity (ARCHITECTURE §6.3) and the stacking rule, with no I/O: every time is simulated milliseconds from the caller (the
    /// instance's tick clock). Kept in application order. <see cref="Revision"/> changes whenever something a client sees changes (a status
    /// added or removed, a stack, a new end time), so views know when to resend. Not thread-safe: one bearer, one instance thread.
    /// </summary>
    /// <remarks>
    /// <para><b>Stacking rule.</b> Applying a status the bearer does not have starts it with one stack, ending <c>duration</c> from now, first
    /// tick one <c>tick_interval_ms</c> from now. Applying it again adds a stack while below <c>max_stacks</c> (its <c>on_apply</c> runs again for
    /// that stack, so a stacked <c>modify_stat</c> counts once per stack), else only refreshes. Either way the end time becomes the later of the
    /// current end and now + the new duration (a shorter re-application never shortens it), the tick schedule stays as it was, and the newest
    /// applier becomes the <see cref="ActiveStatus.Source"/>. All stacks share one timer and end together.</para>
    /// <para><b>Lethal cooldowns</b> (T-1002). The cooldown of a status's <c>on_lethal</c> is kept here by status id, not on the
    /// <see cref="ActiveStatus"/>, because the set stays with its bearer when a status ends: expiry, removal, re-application and death keep the
    /// cooldown. Times are the map's clock; a bearer that changes map goes through <see cref="SuspendCooldowns"/> and <see cref="ResumeCooldowns"/>
    /// (as skill cooldowns do), so a warp neither resets nor lengthens one.</para>
    /// <para><b>Held statuses</b> (T-1007, <see cref="Hold"/>). A status an aura keeps on its bearer has no timer: it ends at
    /// <see cref="NoEnd"/>, which no tick clock reaches, so it never expires; its <c>on_tick</c> schedule runs as for any status. It never
    /// stacks. Holding a status that is already there takes it over (a timed one loses its timer) and makes the new holder its source.</para>
    /// </remarks>
    public sealed class StatusSet
    {
        private readonly List<ActiveStatus> _active = new List<ActiveStatus>();
        private Dictionary<string, long>? _lethalReady;   // status id -> the map time on_lethal is ready again (the time left while suspended)
        private bool _cooldownsSuspended;

        /// <summary>The end time of a status that has none (T-1007: one an aura holds). No tick clock reaches it.</summary>
        public const long NoEnd = long.MaxValue;

        /// <summary>The statuses, in application order.</summary>
        public IReadOnlyList<ActiveStatus> Active => _active;

        /// <summary>Changes whenever a status starts, stacks, is refreshed or ends.</summary>
        public int Revision { get; private set; }

        /// <summary>
        /// The map whose instance clock times these statuses (set by the host when the first one starts). Statuses end when the bearer moves to
        /// another map, so a reader seeing a different map on the entity treats the set as empty until the host clears it.
        /// </summary>
        public string? MapId { get; set; }

        /// <summary>Some status has <c>prevents_move</c>.</summary>
        public bool PreventsMove { get; private set; }

        /// <summary>Some status has <c>prevents_attack</c>.</summary>
        public bool PreventsAttack { get; private set; }

        /// <summary>Some status has <c>prevents_skills</c>.</summary>
        public bool PreventsSkills { get; private set; }

        /// <summary>Some status has <c>immune</c> (T-1002).</summary>
        public bool Immune { get; private set; }

        /// <summary>Some status has <c>redirect</c> (T-1002).</summary>
        public bool Redirects { get; private set; }

        /// <summary>Some status acts in the damage intake: <c>immune</c>, <c>redirect</c>, <c>absorb</c> or <c>on_lethal</c> (T-1002).</summary>
        public bool Intakes { get; private set; }

        /// <summary>Some status has <c>on_struck</c> (T-1002).</summary>
        public bool Strikes { get; private set; }

        /// <summary>Some status has <c>breaks_on_damage</c> (T-1003).</summary>
        public bool BreaksOnDamage { get; private set; }

        /// <summary>Some status has <c>triggers</c> (T-1006).</summary>
        public bool HasTriggers { get; private set; }

        /// <summary>Some status has <c>auras</c> (T-1007).</summary>
        public bool HasAuras { get; private set; }

        /// <summary>No status is active.</summary>
        public bool IsEmpty => _active.Count == 0;

        /// <summary>The active status <paramref name="id"/>, or null.</summary>
        public ActiveStatus? Find(string id)
        {
            for (var i = 0; i < _active.Count; i++)
                if (string.Equals(_active[i].Id, id, StringComparison.Ordinal)) return _active[i];
            return null;
        }

        /// <summary>
        /// Applies <paramref name="status"/> for <paramref name="durationMs"/> (above 0) at <paramref name="nowMs"/> by the stacking rule (class
        /// remarks). Returns the active status and what changed; the caller runs <c>on_apply</c> for <see cref="StatusChange.Applied"/> and
        /// <see cref="StatusChange.Stacked"/>.
        /// </summary>
        public ActiveStatus Apply(CompiledStatus status, EffectActor source, int level, long nowMs, long durationMs, out StatusChange change)
        {
            if (status == null) throw new ArgumentNullException(nameof(status));
            if (durationMs <= 0) throw new ArgumentOutOfRangeException(nameof(durationMs), durationMs, "A status needs a duration above 0.");
            var endsAt = nowMs + durationMs;
            var active = Find(status.Id);
            if (active == null)
            {
                var interval = status.Def.TickIntervalMs;
                active = new ActiveStatus(status)
                {
                    Stacks = 1,
                    StartedAtMs = nowMs,
                    EndsAtMs = endsAt,
                    NextTickMs = interval > 0 && status.OnTick.Count > 0 ? nowMs + interval : long.MaxValue,
                };
                _active.Add(active);
                change = StatusChange.Applied;
            }
            else
            {
                var max = Math.Max(1, status.Def.MaxStacks);
                change = active.Stacks < max ? StatusChange.Stacked : StatusChange.Refreshed;
                if (change == StatusChange.Stacked) active.Stacks++;
                active.EndsAtMs = Math.Max(active.EndsAtMs, endsAt);
            }
            active.Source = source;
            active.Level = level;
            Changed();
            return active;
        }

        /// <summary>
        /// Holds <paramref name="status"/> without a timer at <paramref name="nowMs"/> (T-1007, class remarks) for <paramref name="source"/>,
        /// an aura's bearer. <see cref="StatusChange.Applied"/> when it was not there (the caller runs <c>on_apply</c>), else
        /// <see cref="StatusChange.Refreshed"/>: the status stays as it is but for its source, its level and its end (the caller works its
        /// modifiers out again). Never <see cref="StatusChange.Stacked"/> for an aura. With <paramref name="stacks"/> above 0 (T-1023: a status a system holds at
        /// a count, such as a risk mode's) it has that many stacks afterwards, from 1 to the status's <c>max_stacks</c>, and a count that changed on a status that
        /// was there is <see cref="StatusChange.Stacked"/> (the caller works its modifiers out again, once per stack).
        /// </summary>
        public ActiveStatus Hold(CompiledStatus status, EffectActor source, int level, long nowMs, out StatusChange change, int stacks = 0)
        {
            if (status == null) throw new ArgumentNullException(nameof(status));
            var active = Find(status.Id);
            if (active == null)
            {
                var interval = status.Def.TickIntervalMs;
                active = new ActiveStatus(status)
                {
                    Stacks = 1,
                    StartedAtMs = nowMs,
                    NextTickMs = interval > 0 && status.OnTick.Count > 0 ? nowMs + interval : long.MaxValue,
                };
                _active.Add(active);
                change = StatusChange.Applied;
            }
            else
            {
                change = StatusChange.Refreshed;
            }
            if (stacks > 0)
            {
                var count = Math.Min(stacks, Math.Max(1, status.Def.MaxStacks));
                if (change == StatusChange.Refreshed && count != active.Stacks) change = StatusChange.Stacked;
                active.Stacks = count;
            }
            active.EndsAtMs = NoEnd;
            active.Held = true;
            active.Source = source;
            active.Level = level;
            Changed();
            return active;
        }

        /// <summary>Removes <paramref name="active"/> (the caller removes its modifiers and raises the event). False when it was not here.</summary>
        public bool Remove(ActiveStatus active)
        {
            if (!_active.Remove(active)) return false;
            Changed();
            return true;
        }

        /// <summary>True when <paramref name="active"/> is still in this set.</summary>
        public bool Contains(ActiveStatus active) => _active.Contains(active);

        /// <summary>Copies the active statuses into <paramref name="into"/> (cleared first), so a caller can change the set while walking the copy.</summary>
        public void CopyTo(List<ActiveStatus> into)
        {
            if (into == null) throw new ArgumentNullException(nameof(into));
            into.Clear();
            into.AddRange(_active);
        }

        /// <summary>Milliseconds until the <c>on_lethal</c> of <paramref name="statusId"/> can save this bearer again (0 when ready).</summary>
        public long LethalCooldownLeftMs(string statusId, long nowMs)
        {
            if (_lethalReady == null || !_lethalReady.TryGetValue(statusId, out var ready)) return 0;
            return _cooldownsSuspended ? ready : Math.Max(0, ready - nowMs);
        }

        /// <summary>Starts the <c>on_lethal</c> cooldown of <paramref name="statusId"/> at <paramref name="nowMs"/> (0 or less: none).</summary>
        public void StartLethalCooldown(string statusId, long nowMs, long cooldownMs)
        {
            if (cooldownMs <= 0)
            {
                _lethalReady?.Remove(statusId);
                return;
            }
            _lethalReady ??= new Dictionary<string, long>(StringComparer.Ordinal);
            _lethalReady[statusId] = _cooldownsSuspended ? cooldownMs : nowMs + cooldownMs;
        }

        /// <summary>Forgets every lethal cooldown (a simulated fight starting over).</summary>
        public void ClearCooldowns()
        {
            _lethalReady?.Clear();
            _cooldownsSuspended = false;
        }

        /// <summary>The bearer leaves a map whose clock reads <paramref name="nowMs"/>: the cooldowns become times left (those that are over are dropped).</summary>
        public void SuspendCooldowns(long nowMs)
        {
            if (_cooldownsSuspended) return;
            _cooldownsSuspended = true;
            if (_lethalReady == null || _lethalReady.Count == 0) return;
            foreach (var id in new List<string>(_lethalReady.Keys))
            {
                var left = _lethalReady[id] - nowMs;
                if (left <= 0) _lethalReady.Remove(id);
                else _lethalReady[id] = left;
            }
        }

        /// <summary>The bearer arrives on a map whose clock reads <paramref name="nowMs"/>: the times left count from there. Nothing when not suspended.</summary>
        public void ResumeCooldowns(long nowMs)
        {
            if (!_cooldownsSuspended) return;
            _cooldownsSuspended = false;
            if (_lethalReady == null || _lethalReady.Count == 0) return;
            foreach (var id in new List<string>(_lethalReady.Keys)) _lethalReady[id] += nowMs;
        }

        private void Changed()
        {
            Revision++;
            bool move = false, attack = false, skills = false, immune = false, redirects = false, intakes = false, strikes = false, breaks = false, triggers = false, auras = false;
            for (var i = 0; i < _active.Count; i++)
            {
                var def = _active[i].Status.Def;
                move |= def.PreventsMove;
                attack |= def.PreventsAttack;
                skills |= def.PreventsSkills;
                immune |= def.Immune;
                redirects |= def.Redirect != null;
                intakes |= def.Immune || def.Redirect != null || def.Absorb != null || def.OnLethal.Count > 0;
                strikes |= def.OnStruck.Count > 0;
                breaks |= def.BreaksOnDamage;
                triggers |= _active[i].Status.Triggers.Count > 0;
                auras |= _active[i].Status.Auras.Count > 0;
            }
            PreventsMove = move;
            PreventsAttack = attack;
            PreventsSkills = skills;
            Immune = immune;
            Redirects = redirects;
            Intakes = intakes;
            Strikes = strikes;
            BreaksOnDamage = breaks;
            HasTriggers = triggers;
            HasAuras = auras;
        }
    }
}
