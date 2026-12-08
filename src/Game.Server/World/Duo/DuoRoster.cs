using System.Collections.Concurrent;
using Game.Content.Registry;
using Game.Server.Events;
using Game.Shared.Definitions;
using Game.Shared.Duo;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World.Duo;

/// <summary>
/// The duo bond's rules and names as the server reads them (T-1019): the <c>duo</c> section of <c>balance.yaml</c>, the names of what the levels unlock (the
/// status's and the skill's, from their definitions) and how near a caster must stand to revive (the revive skill's <c>target.range</c>). Immutable, so shared by
/// every instance and the duo service.
/// </summary>
public sealed class DuoContent
{
    /// <summary>Creates the content. Throws for a section <see cref="DuoRules.Problems"/> reports.</summary>
    public DuoContent(DuoBalanceDef balance, string? expStatusName = null, string? reviveName = null, int reviveRange = 0)
    {
        Balance = balance ?? throw new ArgumentNullException(nameof(balance));
        foreach (var problem in DuoRules.Problems(balance)) throw new ArgumentException($"{problem.Path}: {problem.Message}", nameof(balance));
        ExpStatusName = expStatusName ?? string.Empty;
        ReviveName = reviveName ?? string.Empty;
        ReviveRange = Math.Max(0, reviveRange);
    }

    /// <summary>The loaded database's duo rules.</summary>
    public static DuoContent From(ContentDatabase content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var duo = content.Balance.Duo;
        var status = duo.ExpStatus is { } exp && content.Statuses.TryGet(exp.StatusId, out var statusDef) ? statusDef.Name : null;
        SkillDef? skill = null;
        if (duo.Revive is { } revive) content.Skills.TryGet(revive.SkillId, out skill);
        return new DuoContent(duo, status, skill?.Name, skill?.Target.Range ?? 0);
    }

    /// <summary>No duo rules at all: nothing unlocks.</summary>
    public static DuoContent None { get; } = new(new DuoBalanceDef());

    /// <summary>The <c>duo</c> section.</summary>
    public DuoBalanceDef Balance { get; }

    /// <summary>The shared-EXP status's display name (empty without one).</summary>
    public string ExpStatusName { get; }

    /// <summary>The revive skill's display name (empty without one).</summary>
    public string ReviveName { get; }

    /// <summary>How many cells (Chebyshev) from its dead partner a caster may stand to revive it.</summary>
    public int ReviveRange { get; }
}

/// <summary>
/// One side of a bond as the tick threads see it (T-1019): the bond's number, the character's permanent key (cooldowns are kept by it, so a new login does not
/// clear them), its partner's entity (null while the partner does not play here) and the bond's level. Immutable: a change makes a new one.
/// </summary>
public sealed record DuoView(long Bond, Guid Self, EntityId? Partner, int Level);

/// <summary>Where a bonded player is, as its instance last reported it (T-1019): map instance, cell, dead or not.</summary>
public sealed record DuoStatus(string MapId, GridCell Cell, bool Dead);

/// <summary>
/// Points a bond earned on a tick (T-1019), for the duo service to count: the game day they were earned on (0 while the calendar is unknown), the points before
/// any bonus, the live events' <c>affinity</c> bonus at that moment, and for a check-in who pressed it.
/// </summary>
public readonly record struct DuoEarned(long Bond, long GameDay, int Points, int BonusPercent, bool CheckIn, EntityId By);

/// <summary>
/// The duo data the tick threads and the duo service share (T-1019, ARCHITECTURE §6.16), like <see cref="Party.PartyRoster"/>: plain data, nobody calls another
/// system through it (hard rule 7). The service (off the tick) writes who is bonded with whom and at which level; each instance's <see cref="DuoSystem"/>
/// writes where its bonded players are, what their bonds earned, and when a teleport or a revive was used. Thread-safe; lock-free for readers.
/// </summary>
public sealed class DuoRoster
{
    private readonly ConcurrentDictionary<long, DuoView> _byMember = new();
    private readonly ConcurrentDictionary<long, DuoStatus> _status = new();
    private readonly ConcurrentQueue<DuoEarned> _earned = new();
    private readonly ConcurrentDictionary<(Guid Character, string Kind), long> _readyAt = new();
    private readonly ConcurrentQueue<EntityId> _touched = new();

    /// <summary>The bond of <paramref name="member"/>, or null when it has none.</summary>
    public DuoView? Of(EntityId member) => _byMember.TryGetValue(member.Value, out var view) ? view : null;

    /// <summary>True when anybody playing here has a bond (the quick way past the duo rules).</summary>
    public bool Any => !_byMember.IsEmpty;

    /// <summary>Duo service: <paramref name="member"/> has this bond now.</summary>
    public void Set(EntityId member, DuoView view) => _byMember[member.Value] = view;

    /// <summary>Duo service: <paramref name="member"/> has no bond now, or left the world.</summary>
    public void Remove(EntityId member)
    {
        _byMember.TryRemove(member.Value, out _);
        _status.TryRemove(member.Value, out _);
    }

    /// <summary>The last status <paramref name="member"/>'s instance reported, or null (none yet, or not bonded).</summary>
    public DuoStatus? StatusOf(EntityId member) => _status.TryGetValue(member.Value, out var status) ? status : null;

    /// <summary>Instance tick thread: <paramref name="member"/>'s status now. Ignored for a character without a bond.</summary>
    public void Report(EntityId member, DuoStatus status)
    {
        if (_byMember.ContainsKey(member.Value)) _status[member.Value] = status;
    }

    /// <summary>Instance tick thread: a bond earned points.</summary>
    public void Earn(DuoEarned earned) => _earned.Enqueue(earned);

    /// <summary>Duo service: the next earning not counted yet.</summary>
    public bool TryTakeEarned(out DuoEarned earned) => _earned.TryDequeue(out earned);

    /// <summary>
    /// When <paramref name="character"/> may use <paramref name="kind"/> (a "Duo unlocks" term) again, on the server's monotonic clock; 0 when it never used it
    /// (or the process started since: cooldowns are kept in memory).
    /// </summary>
    public long ReadyAt(Guid character, string kind) => _readyAt.TryGetValue((character, kind), out var at) ? at : 0;

    /// <summary>Instance tick thread: <paramref name="member"/> used <paramref name="kind"/>; it is ready again at <paramref name="readyAtMs"/>. The service tells the player.</summary>
    public void StartCooldown(EntityId member, Guid character, string kind, long readyAtMs)
    {
        _readyAt[(character, kind)] = readyAtMs;
        _touched.Enqueue(member);
    }

    /// <summary>Duo service: the next player whose cooldowns changed.</summary>
    public bool TryTakeTouched(out EntityId member) => _touched.TryDequeue(out member);

    /// <summary>Duo service, now and then: forgets the cooldowns that ended before <paramref name="nowMs"/>.</summary>
    public void Sweep(long nowMs)
    {
        foreach (var (key, at) in _readyAt)
            if (at <= nowMs) _readyAt.TryRemove(new KeyValuePair<(Guid, string), long>(key, at));
    }
}

/// <summary>A player asks to check in with its duo partner (T-1019). Routed although the entity is dead, so it can be told why not.</summary>
public sealed record DuoCheckIn(EntityId Entity) : IDeadEntityIntent;

/// <summary>A player asks to teleport to its duo partner (T-1019). Routed although the entity is dead, so it can be told why not.</summary>
public sealed record DuoTeleport(EntityId Entity) : IDeadEntityIntent;

/// <summary>A player asks to revive its dead duo partner (T-1019). Routed although the entity is dead, so it can be told why not.</summary>
public sealed record DuoRevive(EntityId Entity) : IDeadEntityIntent;

/// <summary>
/// <c>DuoCheckedIn</c> (T-1019): <c>Player</c> checked in with its partner <c>Partner</c>: the two are bonded, alive and near each other on this instance. Raised for
/// every accepted check-in (affinity counts only the first of a game day: the duo service's). The quest system counts both players' <c>duo_check_in</c> objectives.
/// </summary>
public sealed record DuoCheckedIn(EntityId Player, EntityId Partner) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.DuoCheckedIn;
}

/// <summary>
/// <c>DuoRefused</c> (T-1019): the duo system refused <c>Player</c>'s <c>Intent</c> (a <c>duo_*</c> message type) for a "Duo reasons" term; <c>RetryMs</c> is how long
/// a cooldown still runs, when that is why.
/// </summary>
public sealed record DuoRefused(EntityId Player, string Intent, string Reason, long RetryMs = 0) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.DuoRefused;
}

/// <summary>
/// <c>DuoSkillRequested</c> (T-1019): the duo system checked that <c>Caster</c> may use <c>SkillId</c> on its partner <c>Target</c> (the bond, its level, the cooldown,
/// the range) and asks combat, which alone runs effects, to run the skill's on it at level 1 on its next tick.
/// </summary>
public sealed record DuoSkillRequested(EntityId Caster, EntityId Target, string SkillId) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.DuoSkillRequested;
}
