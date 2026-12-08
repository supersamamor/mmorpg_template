using System.Collections.Concurrent;
using Game.Content.Registry;
using Game.Server.World.Instances;
using Game.Shared.Definitions;
using Game.Shared.DungeonQueue;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World.DungeonQueue;

/// <summary>One map with a queue as the server reads it (T-1021): its name, what a full group is made of, who may queue and where a group arrives (the map's respawn cell).</summary>
public sealed record QueueDungeon(string MapId, string Name, MapQueueDef Queue, GridCell Arrival)
{
    /// <summary>How many characters a full group has.</summary>
    public int Size { get; } = QueueRules.Size(Queue.Composition);
}

/// <summary>
/// The dungeon queue's content (T-1021, ARCHITECTURE §5.3.2): the maps with a queue in id order, the <c>queue</c> section of <c>balance.yaml</c>, each job's
/// role, and the short-role bonus with the cap it shares with the live events (<c>events.max_bonus_percent</c>). Immutable, so shared by every instance and
/// the queue service.
/// </summary>
public sealed class QueueContent
{
    private readonly IReadOnlyDictionary<string, string> _roles;
    private readonly int[] _bonus = new int[BonusKinds.All.Count];

    /// <summary>Creates the content. Throws for a section or a queue <see cref="QueueRules"/> reports.</summary>
    public QueueContent(IEnumerable<QueueDungeon> dungeons, QueueBalanceDef balance, IReadOnlyDictionary<string, string> jobRoles, int maxBonusPercent)
    {
        ArgumentNullException.ThrowIfNull(dungeons);
        Balance = balance ?? throw new ArgumentNullException(nameof(balance));
        _roles = jobRoles ?? throw new ArgumentNullException(nameof(jobRoles));
        Dungeons = dungeons.OrderBy(d => d.MapId, StringComparer.Ordinal).ToArray();
        foreach (var problem in QueueRules.Problems(balance)) throw new ArgumentException($"{problem.Path} {problem.Message}", nameof(balance));
        foreach (var dungeon in Dungeons)
            foreach (var problem in QueueRules.Problems(dungeon.Queue, int.MaxValue))
                throw new ArgumentException($"{dungeon.MapId} {problem.Path}: {problem.Message}", nameof(dungeons));
        MaxBonusPercent = Math.Clamp(maxBonusPercent, 0, Game.Shared.LiveEvents.LiveEventRules.MaxPercent);
        if (balance.ShortRoleBonus is { } bonus)
            foreach (var one in bonus.Bonuses)
                if (BonusKinds.IndexOf(one.Kind) is >= 0 and var index) _bonus[index] = Math.Max(0, one.Percent);
    }

    /// <summary>The loaded database's queues.</summary>
    public static QueueContent From(ContentDatabase content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var dungeons = new List<QueueDungeon>();
        foreach (var map in content.Maps.All)
            if (map.Queue is { } queue && map.Instance == MapInstanceModes.Party && map.Respawn is { } arrival)
                dungeons.Add(new QueueDungeon(map.Id, map.Name, queue, new GridCell(arrival.X, arrival.Y)));
        var roles = content.Jobs.All.ToDictionary(j => j.Id, j => j.Role, StringComparer.Ordinal);
        return new QueueContent(dungeons, content.Balance.Queue, roles, content.Balance.Events.MaxBonusPercent);
    }

    /// <summary>No queue at all.</summary>
    public static QueueContent None { get; } = new([], new QueueBalanceDef(), new Dictionary<string, string>(), 0);

    /// <summary>Every map with a queue, in id order.</summary>
    public IReadOnlyList<QueueDungeon> Dungeons { get; }

    /// <summary>The <c>queue</c> section.</summary>
    public QueueBalanceDef Balance { get; }

    /// <summary><c>events.max_bonus_percent</c>: what a character's bonuses of one kind add up to at most, the events' and its own together.</summary>
    public int MaxBonusPercent { get; }

    /// <summary>The short-role bonus, or null when the content has none.</summary>
    public ShortRoleBonusDef? Bonus => Balance.ShortRoleBonus;

    /// <summary>The role of a job (a "Job roles" term); <c>damage</c> for a job the content does not know.</summary>
    public string RoleOf(string? jobId) => jobId is not null && _roles.TryGetValue(jobId, out var role) ? role : JobRoles.Damage;

    /// <summary>The map's queue, if it has one.</summary>
    public bool TryGet(string mapId, out QueueDungeon dungeon)
    {
        foreach (var one in Dungeons)
        {
            if (!string.Equals(one.MapId, mapId, StringComparison.Ordinal)) continue;
            dungeon = one;
            return true;
        }
        dungeon = null!;
        return false;
    }

    /// <summary>A fresh short-role bonus for one character's run of <paramref name="mapId"/>, or null when the content has none.</summary>
    public RunBonus? NewBonus(string mapId) => Bonus is { } bonus ? new RunBonus(mapId, bonus.Name, _bonus, MaxBonusPercent) : null;
}

/// <summary>
/// A bonus one character carries on one dungeon run (T-1021): the dungeon queue's short-role bonus. It is given for a map, bound to the private instance of
/// that map the character first arrives in, and counts only there; the queue system takes it away when the character leaves. Percent points per "Bonus kinds"
/// term, added to the live events' and cut at <c>events.max_bonus_percent</c>. Touched only on the tick thread of the instance the character stands on.
/// </summary>
public sealed class RunBonus
{
    private readonly int[] _percent;

    /// <summary>Creates an unbound bonus for a run of <paramref name="mapId"/>; <paramref name="percent"/> holds one value per "Bonus kinds" term, in order.</summary>
    public RunBonus(string mapId, string name, int[] percent, int cap)
    {
        MapId = mapId ?? throw new ArgumentNullException(nameof(mapId));
        Name = name ?? string.Empty;
        _percent = percent ?? throw new ArgumentNullException(nameof(percent));
        Cap = Math.Max(0, cap);
    }

    /// <summary>The map it is for.</summary>
    public string MapId { get; }

    /// <summary>Its display name.</summary>
    public string Name { get; }

    /// <summary>The cap it shares with the live events.</summary>
    public int Cap { get; }

    /// <summary>The instance it counts in, once its carrier has arrived there.</summary>
    internal PrivateInstance? Lease { get; set; }

    /// <summary>True once it is bound to an instance.</summary>
    public bool Bound => Lease is not null;

    /// <summary>True when it counts on <paramref name="instance"/>.</summary>
    public bool HoldsOn(MapInstance instance) => Lease is not null && ReferenceEquals(Lease, instance.Private);

    /// <summary>
    /// The percent points of <paramref name="kind"/> that hold for <paramref name="entity"/> on <paramref name="instance"/>: the live events'
    /// (<paramref name="eventPercent"/>) plus the bonus the entity carries there, cut at the cap. Without a bonus that counts here: the events' alone.
    /// </summary>
    public static int Total(Entity? entity, MapInstance instance, string kind, int eventPercent)
    {
        if (entity?.RunBonus is not { } bonus || !bonus.HoldsOn(instance)) return eventPercent;
        var index = BonusKinds.IndexOf(kind);
        if (index < 0 || bonus._percent[index] <= 0) return eventPercent;
        return (int)Math.Max(eventPercent, Math.Min(bonus.Cap, (long)eventPercent + bonus._percent[index]));
    }

    /// <summary>What the carried bonus adds to the events' <paramref name="eventPercent"/> under the cap: 0 without one that counts here.</summary>
    public static int Extra(Entity? entity, MapInstance instance, string kind, int eventPercent) => Total(entity, instance, kind, eventPercent) - eventPercent;
}

/// <summary>Who a queued character is, as its instance read it for the queue service (T-1021): its job's role, its base level, whether it stands in a private instance, and the dungeons it is locked out of today.</summary>
public sealed record QueueProfile(EntityId Entity, string Role, int Level, bool InInstance, IReadOnlyList<string> LockedOut);

/// <summary>
/// A confirmed member's way into its dungeon (T-1021): the map, whether it carries the short-role bonus, and until when (the server's monotonic clock) it is
/// sent. The queue system of the instance it stands on sends it once it is alive and out of combat.
/// </summary>
public sealed class QueueTravel(string mapId, bool bonus, long expiresAtMs)
{
    /// <summary>The dungeon (<c>map.*</c>).</summary>
    public string MapId { get; } = mapId;

    /// <summary>True while it will carry the bonus (a job change takes it away).</summary>
    public bool Bonus { get; set; } = bonus;

    /// <summary>When the sending stops.</summary>
    public long ExpiresAtMs { get; } = expiresAtMs;

    /// <summary>True once the warp was asked for; it is asked once.</summary>
    public bool Sent { get; set; }
}

/// <summary>Something the tick tells the queue service about a character (T-1021): a "Queue notices" term.</summary>
public readonly record struct QueueNote(EntityId Entity, string Notice);

/// <summary>
/// The queue data the tick threads and the queue service share (T-1021, ARCHITECTURE §5.3.2), like <see cref="Party.PartyRoster"/>: plain data, nobody calls
/// another system through it (hard rule 7). The service (off the tick) writes whom it wants to know about, who is queued and who is to be sent in; each
/// instance's <see cref="QueueSystem"/> answers with profiles and notes. Thread-safe.
/// </summary>
public sealed class QueueRoster
{
    private readonly ConcurrentDictionary<long, byte> _asked = new();
    private readonly ConcurrentDictionary<long, byte> _queued = new();
    private readonly ConcurrentDictionary<long, QueueTravel> _travels = new();
    private readonly ConcurrentQueue<QueueProfile> _profiles = new();
    private readonly ConcurrentQueue<QueueNote> _notes = new();

    /// <summary>Queue service: the instance <paramref name="character"/> stands on is asked for its profile.</summary>
    public void Ask(EntityId character) => _asked[character.Value] = 0;

    /// <summary>Queue service: nobody wants <paramref name="character"/>'s profile any more.</summary>
    public void Forget(EntityId character) => _asked.TryRemove(character.Value, out _);

    /// <summary>True while a profile is wanted (the quick way past the queue's work on a tick).</summary>
    public bool AnyAsked => !_asked.IsEmpty;

    /// <summary>Instance tick thread: true, once, when <paramref name="character"/>'s profile is wanted.</summary>
    public bool TakeAsk(EntityId character) => _asked.TryRemove(character.Value, out _);

    /// <summary>Instance tick thread: a profile for the service.</summary>
    public void Report(QueueProfile profile) => _profiles.Enqueue(profile);

    /// <summary>Queue service: the next profile.</summary>
    public bool TryTakeProfile(out QueueProfile profile) => _profiles.TryDequeue(out profile!);

    /// <summary>Queue service: <paramref name="character"/> is in the queue (or asked to confirm) now, or not.</summary>
    public void SetQueued(EntityId character, bool queued)
    {
        if (queued) _queued[character.Value] = 0;
        else _queued.TryRemove(character.Value, out _);
    }

    /// <summary>True while <paramref name="character"/> is in the queue.</summary>
    public bool IsQueued(EntityId character) => _queued.ContainsKey(character.Value);

    /// <summary>Queue service: <paramref name="character"/> is to be sent into its dungeon.</summary>
    public void Send(EntityId character, QueueTravel travel) => _travels[character.Value] = travel;

    /// <summary>True while anybody is to be sent.</summary>
    public bool AnyTravel => !_travels.IsEmpty;

    /// <summary>The way in of <paramref name="character"/>, or null.</summary>
    public QueueTravel? TravelOf(EntityId character) => _travels.TryGetValue(character.Value, out var travel) ? travel : null;

    /// <summary>Instance tick thread, or the service for a character that left the world: the way in is done with.</summary>
    public void EndTravel(EntityId character) => _travels.TryRemove(character.Value, out _);

    /// <summary>Queue service, now and then: forgets the ways in that ended before <paramref name="nowMs"/> less <paramref name="slackMs"/> (their characters left the world).</summary>
    public void Sweep(long nowMs, long slackMs)
    {
        foreach (var (id, travel) in _travels)
            if (travel.ExpiresAtMs + slackMs <= nowMs) _travels.TryRemove(new KeyValuePair<long, QueueTravel>(id, travel));
    }

    /// <summary>Instance tick thread: something the service should know and tell.</summary>
    public void Note(EntityId character, string notice) => _notes.Enqueue(new QueueNote(character, notice));

    /// <summary>Queue service: the next note.</summary>
    public bool TryTakeNote(out QueueNote note) => _notes.TryDequeue(out note);
}
