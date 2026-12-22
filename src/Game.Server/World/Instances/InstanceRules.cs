using Game.Content.Registry;
using Game.Server.World.Combat;
using Game.Server.World.Party;
using Game.Shared.Definitions;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World.Instances;

/// <summary>
/// The rules of one private map (T-1020, ARCHITECTURE §5.3.1), compiled from its <see cref="MapDef"/> (<c>instance: party</c>): times in ticks, the exit as a cell.
/// Immutable.
/// </summary>
public sealed record InstanceRules(string MapId, int MaxPlayers, long LifetimeTicks, long EmptyGraceTicks, long ClearedGraceTicks, IReadOnlyList<string> ClearMonsterIds,
    bool DailyLockout, string ExitMapId, GridCell ExitCell)
{
    /// <summary>The map's <c>instance</c> (a "Map instance modes" term other than <c>shared</c>): <c>party</c>, or T-1021's <c>duo</c>.</summary>
    public string Mode { get; init; } = MapInstanceModes.Party;

    /// <summary>True for a duo's map (T-1021): its group is the two of a bond.</summary>
    public bool ForDuo => Mode == MapInstanceModes.Duo;

    /// <summary>True for a guild war's map (T-1026): its group is a match's fighters.</summary>
    public bool ForWar => Mode == MapInstanceModes.War;

    /// <summary>T-1021: the currency each player inside is paid at the clear (<c>clear_reward.currency</c>), before any bonus; 0 for none.</summary>
    public long ClearCurrency { get; init; }

    /// <summary>The rules of <paramref name="map"/>; throws when it is not a private map or has no exit (the load checks refuse such content first).</summary>
    public static InstanceRules From(MapDef map)
    {
        ArgumentNullException.ThrowIfNull(map);
        if (map.Instance != MapInstanceModes.Party && map.Instance != MapInstanceModes.Duo && map.Instance != MapInstanceModes.War)
            throw new ArgumentException($"{map.Id} is not a map with instance: {MapInstanceModes.Party}, {MapInstanceModes.Duo} or {MapInstanceModes.War}.", nameof(map));
        var exit = map.Exit ?? throw new ArgumentException($"{map.Id} has no exit.", nameof(map));
        return new InstanceRules(map.Id, Math.Max(1, map.MaxPlayers), Ticks(map.LifetimeSeconds), Ticks(map.EmptyGraceSeconds), Ticks(map.ClearedGraceSeconds),
            map.ClearMonsterIds.ToArray(), map.Lockout == InstanceLockouts.Daily, exit.MapId, new GridCell(exit.X, exit.Y))
        {
            Mode = map.Instance,
            ClearCurrency = Math.Max(0, map.ClearReward?.Currency ?? 0),
        };
    }

    private static long Ticks(int seconds) => Math.Max(0, (long)seconds) * TickRate.Hz;
}

/// <summary>Every private map's rules (T-1020), by map id; built with the rest of <see cref="Reload.ServerContent"/>. Immutable.</summary>
public sealed class InstanceContent
{
    /// <summary>No private maps.</summary>
    public static readonly InstanceContent None = new(new Dictionary<string, InstanceRules>(StringComparer.Ordinal));

    private readonly IReadOnlyDictionary<string, InstanceRules> _rules;

    /// <summary>Creates the set from rules by map id.</summary>
    public InstanceContent(IReadOnlyDictionary<string, InstanceRules> rules) => _rules = rules ?? throw new ArgumentNullException(nameof(rules));

    /// <summary>The private maps of <paramref name="database"/>.</summary>
    public static InstanceContent From(ContentDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        var rules = new Dictionary<string, InstanceRules>(StringComparer.Ordinal);
        foreach (var map in database.Maps.All)
            if (map.Instance != MapInstanceModes.Shared) rules.Add(map.Id, InstanceRules.From(map));
        return rules.Count == 0 ? None : new InstanceContent(rules);
    }

    /// <summary>The private maps' ids.</summary>
    public IEnumerable<string> MapIds => _rules.Keys;

    /// <summary>True when <paramref name="mapId"/> is a private map.</summary>
    public bool IsPrivate(string mapId) => _rules.ContainsKey(mapId);

    /// <summary>The rules of a private map.</summary>
    public bool TryGet(string mapId, out InstanceRules rules) => _rules.TryGetValue(mapId, out rules!);
}

/// <summary>
/// Who shares a private instance and who is kept out (T-1020). The world asks it on the tick thread of the instance the entering character stands on, in phase 3,
/// so it may read that character; it must not block. The world itself keeps the cap, the instances and who is inside.
/// </summary>
public interface IInstancePolicy
{
    /// <summary>
    /// Why <paramref name="entity"/> may not enter <paramref name="rules"/>' map at all, whoever is inside (an "Instance reasons" term), or null. T-1021: a duo's
    /// map needs a bond whose other half plays now.
    /// </summary>
    string? Refusal(Entity entity, InstanceRules rules);

    /// <summary>The key of the group whose instance of <paramref name="rules"/>' map <paramref name="entity"/> enters: the same for everyone who shares one.</summary>
    string OwnerOf(Entity entity, InstanceRules rules);

    /// <summary>Everyone in that group, <paramref name="entity"/> included (itself only when it is alone), wherever they are.</summary>
    IReadOnlyList<EntityId> GroupOf(Entity entity, InstanceRules rules);

    /// <summary>True when <paramref name="entity"/> may not start <paramref name="rules"/>' map again yet; <paramref name="calendar"/> is the view of the instance it stands on.</summary>
    bool LockedOut(Entity entity, InstanceRules rules, Calendar.ICalendarView calendar);
}

/// <summary>
/// The game's policy (T-1020): an instance per party (a character in no party is alone), and with <c>lockout: daily</c> a character that was inside at a clear
/// starts no other instance of that map before the next game day. Without a known calendar there is no day to compare, so nobody is locked out. T-1021: on a
/// map with <c>instance: duo</c> the group is the two of a duo bond, whatever party they are in; a character without a bond, or whose partner does not play
/// now, is refused.
/// </summary>
public sealed class PartyInstancePolicy : IInstancePolicy
{
    private readonly PartyRoster _parties;
    private readonly IPlayerProgressionStore _progressions;
    private readonly Duo.DuoRoster? _duos;

    /// <summary>Creates the policy over the shared party roster and progression store, and the duo roster when the world has duo maps.</summary>
    public PartyInstancePolicy(PartyRoster parties, IPlayerProgressionStore progressions, Duo.DuoRoster? duos = null)
    {
        _parties = parties ?? throw new ArgumentNullException(nameof(parties));
        _progressions = progressions ?? throw new ArgumentNullException(nameof(progressions));
        _duos = duos;
    }

    /// <inheritdoc />
    public string? Refusal(Entity entity, InstanceRules rules)
    {
        if (!rules.ForDuo) return null;
        if (_duos?.Of(entity.Id) is not { } bond) return InstanceReasons.NoBond;
        return bond.Partner is null ? InstanceReasons.PartnerAway : null;
    }

    /// <inheritdoc />
    public string OwnerOf(Entity entity, InstanceRules rules)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        if (rules.ForDuo && _duos?.Of(entity.Id) is { } bond) return "duo:" + bond.Bond.ToString(culture);
        return _parties.Of(entity.Id) is { } party ? "party:" + party.Id.ToString(culture) : "solo:" + entity.Id.Value.ToString(culture);
    }

    /// <inheritdoc />
    public IReadOnlyList<EntityId> GroupOf(Entity entity, InstanceRules rules)
    {
        if (rules.ForDuo) return _duos?.Of(entity.Id) is { Partner: { } partner } ? [entity.Id, partner] : [entity.Id];
        return _parties.Of(entity.Id)?.Members ?? [entity.Id];
    }

    /// <inheritdoc />
    public bool LockedOut(Entity entity, InstanceRules rules, Calendar.ICalendarView calendar) =>
        rules.DailyLockout && calendar.Known && _progressions.TryGet(entity.Id, out var state) && state.DungeonClears.TryGetValue(rules.MapId, out var day) && day == calendar.GameDay;
}

/// <summary>What a <see cref="SystemPipeline"/> tells the world about private maps (T-1020): their rules and the policy. <see cref="GameWorld"/> reads it when it is built.</summary>
public sealed class Instancing
{
    /// <summary>How many private instances a world runs at once unless told otherwise: each has a tick thread of its own.</summary>
    public const int DefaultMaxOpen = 64;

    /// <summary>Creates it.</summary>
    public Instancing(InstanceContent rules, IInstancePolicy policy)
    {
        Rules = rules ?? throw new ArgumentNullException(nameof(rules));
        Policy = policy ?? throw new ArgumentNullException(nameof(policy));
    }

    /// <summary>The private maps' rules.</summary>
    public InstanceContent Rules { get; }

    /// <summary>Who shares an instance and who is kept out.</summary>
    public IInstancePolicy Policy { get; }

    /// <summary>The most private instances open at once; one more is refused with <c>instances_busy</c>.</summary>
    public int MaxOpen { get; init; } = DefaultMaxOpen;
}

/// <summary>
/// What makes a <see cref="MapInstance"/> a private one (T-1020): whose it is, when it was made and who is inside or on the way in. <see cref="Inside"/> and
/// <see cref="Members"/> are the world's, under its lock; the rest is touched only on the instance's own tick thread, by its <see cref="InstanceSystem"/>.
/// </summary>
public sealed class PrivateInstance
{
    internal PrivateInstance(InstanceRules rules, string owner, int ordinal, long openedAtTick)
    {
        Rules = rules;
        Owner = owner;
        Ordinal = ordinal;
        OpenedAtTick = openedAtTick;
    }

    /// <summary>The map's rules as they were when the instance was made.</summary>
    public InstanceRules Rules { get; }

    /// <summary>
    /// The group's key (<see cref="IInstancePolicy.OwnerOf"/>). It changes when the group does: a player who entered alone and then formed a party inside brings the
    /// instance along (see <c>GameWorld.Admit</c>). Written under the world's lock.
    /// </summary>
    public string Owner { get; internal set; }

    /// <summary>The number of this instance among its map's since the server started, from 0: with the world's seed it selects the instance's random stream.</summary>
    public int Ordinal { get; }

    /// <summary>The instance's first tick number (it starts at the tick number of the instance its first character came from).</summary>
    public long OpenedAtTick { get; }

    /// <summary>The tick the map was cleared in, or -1.</summary>
    public long ClearedAtTick { get; internal set; } = -1;

    /// <summary>True once the instance takes nobody in any more: everyone inside is on the way to the exit.</summary>
    public bool Closing => Volatile.Read(ref _closing) != 0;

    /// <summary>Why it closes (an "Instance close reasons" term), once <see cref="Closing"/>.</summary>
    public string? CloseReason { get; internal set; }

    internal int _closing;

    /// <summary>Who is inside or was let in and has not arrived yet. Under the world's lock.</summary>
    internal HashSet<EntityId> Inside { get; } = new();

    /// <summary>Everyone who was ever let in. Under the world's lock.</summary>
    internal HashSet<EntityId> Members { get; } = new();
}

/// <summary><c>DungeonCleared</c> (T-1020): every monster of the map's <c>clear_monster_ids</c> has died in this instance. <c>Players</c>: who was inside, dead or alive.</summary>
public sealed record DungeonCleared(string MapId, IReadOnlyList<EntityId> Players) : Game.Server.Events.IGameEvent
{
    /// <summary>The map's <c>instance</c> mode (T-1021): a duo's map, cleared, is the duo's check-in and no "any dungeon" run.</summary>
    public string Mode { get; init; } = MapInstanceModes.Party;

    /// <inheritdoc />
    public string Name => EventNames.DungeonCleared;
}

/// <summary>
/// <c>InstanceCompleted</c> (T-1026): what this private instance was made for is done without a monster having to die (a guild war's match ended). The
/// instance system starts the cleared grace on hearing it, as for a clear; no <c>DungeonCleared</c> is raised, no lockout is written and nothing is paid.
/// </summary>
public sealed record InstanceCompleted(string MapId) : Game.Server.Events.IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.InstanceCompleted;
}

/// <summary><c>InstanceClosing</c> (T-1020): this private instance closes for <c>Reason</c> (an "Instance close reasons" term); <c>Players</c> are sent to its exit.</summary>
public sealed record InstanceClosing(string MapId, string Reason, IReadOnlyList<EntityId> Players) : Game.Server.Events.IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.InstanceClosing;
}
