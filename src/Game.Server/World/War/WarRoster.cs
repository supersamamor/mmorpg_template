using System.Collections.Concurrent;
using Game.Content.Registry;
using Game.Shared.Definitions;
using Game.Shared.Quests;
using Game.Shared.Vocabulary;
using Game.Shared.War;
using Game.Shared.World;

namespace Game.Server.World.War;

/// <summary>
/// One war as the server reads it (T-1026, ARCHITECTURE §6.19): its definition, the name of its map, the two bases' cells and the capture points, all read
/// from the map's grid, the map's exit, and its rewards split by who pays them. Immutable.
/// </summary>
public sealed class WarSpec
{
    private readonly GridCell[][] _bases;

    internal WarSpec(WarDef def, string mapName, GridCell[] firstBase, GridCell[] secondBase, IReadOnlyList<GridRect> points, string exitMapId, GridCell exitCell)
    {
        Def = def;
        MapName = mapName;
        _bases = [firstBase, secondBase];
        Points = points;
        ExitMapId = exitMapId;
        ExitCell = exitCell;
        QuestRules.Split(def.Rewards.Winner, Winner);
        QuestRules.Split(def.Rewards.Loser, Loser);
    }

    /// <summary>The definition.</summary>
    public WarDef Def { get; }

    /// <summary>The war's id.</summary>
    public string Id => Def.Id;

    /// <summary>The map each pair fights on.</summary>
    public string MapId => Def.MapId;

    /// <summary>The map's display name.</summary>
    public string MapName { get; }

    /// <summary>The capture points: the map's <c>capture</c> zones in the grid's order (the order the client's bundle lists them, so point 1 is the same on both sides).</summary>
    public IReadOnlyList<GridRect> Points { get; }

    /// <summary>Where a fighter that leaves is put: the map's exit.</summary>
    public string ExitMapId { get; }

    /// <summary>The exit's cell.</summary>
    public GridCell ExitCell { get; }

    /// <summary>What each fighter of the winning team is paid.</summary>
    public QuestRewardSplit Winner { get; } = new();

    /// <summary>What each fighter of the losing team, and of both teams of a tie, is paid.</summary>
    public QuestRewardSplit Loser { get; } = new();

    /// <summary>The walkable cells of <paramref name="team"/>'s base, west to east and north to south; empty for anything but the two teams.</summary>
    public IReadOnlyList<GridCell> Base(int team) => WarTeams.IsTeam(team) ? _bases[team - 1] : [];

    /// <summary>The cell of <paramref name="team"/>'s base its <paramref name="slot"/>-th arrival stands on (they are spread over the base, and share cells once it is full).</summary>
    public GridCell BaseCell(int team, int slot)
    {
        var cells = Base(team);
        return cells[(int)((uint)slot % (uint)cells.Count)];
    }
}

/// <summary>Every war as the server reads it (T-1026), in id order, and the <c>war</c> section of <c>balance.yaml</c>. Immutable, so shared by every instance and the war service.</summary>
public sealed class WarContent
{
    private readonly Dictionary<string, WarSpec> _byId = new(StringComparer.Ordinal);

    /// <summary>Creates the content. Throws for a war or a section <see cref="WarRules"/> reports, and for a war whose map has no base for a team or no capture point.</summary>
    public WarContent(IEnumerable<WarSpec> wars, WarBalanceDef balance)
    {
        ArgumentNullException.ThrowIfNull(wars);
        Balance = balance ?? throw new ArgumentNullException(nameof(balance));
        foreach (var problem in WarRules.Problems(balance)) throw new ArgumentException($"{problem.Path} {problem.Message}", nameof(balance));
        Wars = wars.OrderBy(w => w.Id, StringComparer.Ordinal).ToArray();
        foreach (var war in Wars)
        {
            foreach (var problem in WarRules.Problems(war.Def)) throw new ArgumentException($"{war.Id} {problem.Path}: {problem.Message}", nameof(wars));
            if (war.Base(WarTeams.First).Count == 0 || war.Base(WarTeams.Second).Count == 0)
                throw new ArgumentException($"{war.Id}: {war.MapId} has no {ZoneKinds.TeamBase} zone with a walkable cell for each team.", nameof(wars));
            if (war.Points.Count == 0) throw new ArgumentException($"{war.Id}: {war.MapId} has no {ZoneKinds.Capture} zone.", nameof(wars));
            _byId.Add(war.Id, war);
        }
    }

    /// <summary>The loaded database's wars. A war whose map or grid is missing is left out: the load checks refuse such content first.</summary>
    public static WarContent From(ContentDatabase content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var wars = new List<WarSpec>();
        foreach (var def in content.Wars.All)
            if (content.Maps.TryGet(def.MapId, out var map) && content.Grids.TryGetValue(def.MapId, out var grid) && map.Exit is { } exit)
                wars.Add(Spec(def, map.Name, grid, exit.MapId, new GridCell(exit.X, exit.Y)));
        return new WarContent(wars, content.Balance.War);
    }

    /// <summary>One war's spec from its definition and its map's grid.</summary>
    public static WarSpec Spec(WarDef def, string mapName, MapGrid grid, string exitMapId, GridCell exitCell)
    {
        ArgumentNullException.ThrowIfNull(def);
        ArgumentNullException.ThrowIfNull(grid);
        return new WarSpec(def, mapName, Cells(grid, WarTeams.First), Cells(grid, WarTeams.Second),
            grid.Zones.Where(z => z.Kind == ZoneKinds.Capture).Select(z => z.Area).ToArray(), exitMapId, exitCell);
    }

    private static GridCell[] Cells(MapGrid grid, int team)
    {
        var cells = new List<GridCell>();
        foreach (var zone in grid.Zones)
        {
            if (zone.Kind != ZoneKinds.TeamBase || zone.Team != team) continue;
            for (var y = zone.Area.Y; y < zone.Area.Y + zone.Area.H; y++)
            for (var x = zone.Area.X; x < zone.Area.X + zone.Area.W; x++)
                if (grid.IsWalkable(x, y)) cells.Add(new GridCell(x, y));
        }
        return cells.ToArray();
    }

    /// <summary>No war at all.</summary>
    public static WarContent None { get; } = new([], new WarBalanceDef());

    /// <summary>Every war, in id order.</summary>
    public IReadOnlyList<WarSpec> Wars { get; }

    /// <summary>The <c>war</c> section.</summary>
    public WarBalanceDef Balance { get; }

    /// <summary>The war <paramref name="id"/>, if the content has it.</summary>
    public bool TryGet(string? id, out WarSpec war) => _byId.TryGetValue(id ?? string.Empty, out war!);
}

/// <summary>What one fighter was paid when its match ended (T-1026), for the war service to tell it: a "War outcomes" term, a "War reward states" term, and the reward.</summary>
public sealed record WarPayout(EntityId Entity, int Team, string Outcome, string Reward, long Currency, IReadOnlyList<KeyValuePair<string, int>> Items);

/// <summary>
/// One match of a war (T-1026): two guilds, who of them has a place inside, and how it stands. The data the war service (off the tick) and the war system of
/// the match's instance (on its tick) share, like <see cref="Party.PartyRoster"/>: plain data, nobody calls another system through it (hard rule 7). The
/// service makes it and gives the places; the tick writes the scores, the points and the end. The scores live here and not in an instance, so a match whose
/// instance closed for being empty goes on in the next one. Thread-safe.
/// </summary>
public sealed class WarMatch
{
    private readonly object _lock = new();
    private readonly Dictionary<EntityId, int> _places = new();
    private readonly HashSet<EntityId>[] _fought = [new(), new()];
    private readonly int[] _slots = new int[2];
    private readonly int[] _holders;
    private readonly bool[] _contested;
    private readonly ConcurrentQueue<WarPayout> _payouts = new();
    private long _first, _second, _version;
    private int _over, _winner;

    /// <summary>Creates a match of <paramref name="spec"/> between <paramref name="firstGuild"/> (team 1) and <paramref name="secondGuild"/> (team 2) that ends at <paramref name="endsAtUtcMs"/> at the latest.</summary>
    public WarMatch(long id, WarSpec spec, long firstGuild, long secondGuild, bool rematch, long endsAtUtcMs)
    {
        Id = id;
        Spec = spec ?? throw new ArgumentNullException(nameof(spec));
        FirstGuild = firstGuild;
        SecondGuild = secondGuild;
        Rematch = rematch;
        EndsAtUtcMs = endsAtUtcMs;
        _holders = new int[spec.Points.Count];
        _contested = new bool[spec.Points.Count];
    }

    /// <summary>The match's number: unique for the run of the server.</summary>
    public long Id { get; }

    /// <summary>The war it is a match of.</summary>
    public WarSpec Spec { get; }

    /// <summary>The guild that is team 1.</summary>
    public long FirstGuild { get; }

    /// <summary>The guild that is team 2.</summary>
    public long SecondGuild { get; }

    /// <summary>True when the two guilds had met already that game day.</summary>
    public bool Rematch { get; }

    /// <summary>The wall time (ms since the Unix epoch) at which the match's time is over.</summary>
    public long EndsAtUtcMs { get; }

    /// <summary>The key of the match's private instance (<see cref="Instances.IInstancePolicy.OwnerOf"/>).</summary>
    public string Owner => "war:" + Id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The guild of <paramref name="team"/>; 0 for anything but the two teams.</summary>
    public long GuildOf(int team) => team == WarTeams.First ? FirstGuild : team == WarTeams.Second ? SecondGuild : 0;

    /// <summary>The team of <paramref name="guild"/> in this match; 0 when it is neither.</summary>
    public int TeamOfGuild(long guild) => guild == FirstGuild ? WarTeams.First : guild == SecondGuild ? WarTeams.Second : WarTeams.None;

    /// <summary>Team 1's score.</summary>
    public long First => Interlocked.Read(ref _first);

    /// <summary>Team 2's score.</summary>
    public long Second => Interlocked.Read(ref _second);

    /// <summary>True once the match has ended.</summary>
    public bool Over => Volatile.Read(ref _over) != 0;

    /// <summary>The winning team once <see cref="Over"/>; 0: a tie.</summary>
    public int Winner => Volatile.Read(ref _winner);

    /// <summary>Moves on whenever a score, a point or the end changes: what the service compares to know that the fighters need the state again.</summary>
    public long Version => Interlocked.Read(ref _version);

    /// <summary>Moves on whenever somebody takes or gives up a place.</summary>
    public long RosterVersion { get; private set; }

    /// <summary>
    /// Gives <paramref name="fighter"/> a place on <paramref name="team"/> while the team has fewer than the war's <c>team_size</c>: first come, first in. False
    /// when the team is full, the match is over or the fighter has a place already. <paramref name="slot"/> is its number among its team's arrivals.
    /// </summary>
    public bool TryReserve(EntityId fighter, int team, out int slot)
    {
        slot = 0;
        if (!WarTeams.IsTeam(team)) return false;
        lock (_lock)
        {
            if (Over || _places.ContainsKey(fighter) || CountLocked(team) >= Spec.Def.TeamSize) return false;
            _places.Add(fighter, team);
            slot = _slots[team - 1]++;
            RosterVersion++;
            return true;
        }
    }

    /// <summary>Takes <paramref name="fighter"/>'s place back; false when it had none.</summary>
    public bool Release(EntityId fighter)
    {
        lock (_lock)
        {
            if (!_places.Remove(fighter)) return false;
            RosterVersion++;
            return true;
        }
    }

    /// <summary>The team <paramref name="fighter"/> has a place on; 0 when it has none.</summary>
    public int TeamOf(EntityId fighter)
    {
        lock (_lock) return _places.TryGetValue(fighter, out var team) ? team : WarTeams.None;
    }

    /// <summary>How many places of <paramref name="team"/> are taken.</summary>
    public int Count(int team)
    {
        lock (_lock) return CountLocked(team);
    }

    private int CountLocked(int team)
    {
        var count = 0;
        foreach (var taken in _places.Values)
            if (taken == team) count++;
        return count;
    }

    /// <summary>Everybody with a place and its team, by entity id. A copy.</summary>
    public IReadOnlyList<(EntityId Fighter, int Team)> Fighters()
    {
        lock (_lock) return _places.OrderBy(p => p.Key.Value).Select(p => (p.Key, p.Value)).ToArray();
    }

    /// <summary>Instance tick thread: <paramref name="fighter"/> stood inside the match as one of <paramref name="team"/>; counted once, for the turnout.</summary>
    public void Fought(EntityId fighter, int team)
    {
        if (!WarTeams.IsTeam(team)) return;
        lock (_lock) _fought[team - 1].Add(fighter);
    }

    /// <summary>How many different fighters of <paramref name="team"/> have stood inside.</summary>
    public int Turnout(int team)
    {
        if (!WarTeams.IsTeam(team)) return 0;
        lock (_lock) return _fought[team - 1].Count;
    }

    /// <summary>Instance tick thread: one second's score for the two teams.</summary>
    public void Score(long first, long second)
    {
        if (first == 0 && second == 0) return;
        Interlocked.Add(ref _first, first);
        Interlocked.Add(ref _second, second);
        Interlocked.Increment(ref _version);
    }

    /// <summary>Instance tick thread: who holds point <paramref name="index"/> (from 0) now and whether both teams stand in it. True when that changed.</summary>
    public bool SetPoint(int index, int holder, bool contested)
    {
        lock (_lock)
        {
            if (_holders[index] == holder && _contested[index] == contested) return false;
            _holders[index] = holder;
            _contested[index] = contested;
        }
        Interlocked.Increment(ref _version);
        return true;
    }

    /// <summary>Who holds each point and whether it is contested. A copy.</summary>
    public (int Holder, bool Contested)[] PointStates()
    {
        lock (_lock)
        {
            var states = new (int, bool)[_holders.Length];
            for (var i = 0; i < states.Length; i++) states[i] = (_holders[i], _contested[i]);
            return states;
        }
    }

    /// <summary>
    /// Ends the match with <paramref name="winner"/> (0: a tie). Only the first call counts (the tick that saw the score or the time, or the service for a
    /// match nobody is inside); true for that one. Nobody gets a place afterwards.
    /// </summary>
    public bool TryFinish(int winner)
    {
        lock (_lock)
        {
            if (_over != 0) return false;
            Volatile.Write(ref _winner, winner);
            Volatile.Write(ref _over, 1);
            for (var i = 0; i < _holders.Length; i++) (_holders[i], _contested[i]) = (WarTeams.None, false);
        }
        Interlocked.Increment(ref _version);
        return true;
    }

    /// <summary>Instance tick thread: what a fighter was paid, for the service to tell it.</summary>
    public void Paid(WarPayout payout) => _payouts.Enqueue(payout);

    /// <summary>War service: the next payout to tell.</summary>
    public bool TryTakePayout(out WarPayout payout) => _payouts.TryDequeue(out payout!);
}

/// <summary>A fighter's way into its match (T-1026): given by the service with the place, used once by the war system of the instance the fighter stands on.</summary>
public sealed class WarTravel(WarMatch match, int team, int slot, long expiresAtMs)
{
    /// <summary>The match.</summary>
    public WarMatch Match { get; } = match;

    /// <summary>The fighter's team.</summary>
    public int Team { get; } = team;

    /// <summary>Its number among its team's arrivals: which cell of the base it is sent to.</summary>
    public int Slot { get; } = slot;

    /// <summary>When (the server's monotonic clock) the way in is given up.</summary>
    public long ExpiresAtMs { get; } = expiresAtMs;

    /// <summary>True once the warp was asked for.</summary>
    public bool Sent { get; set; }
}

/// <summary>What the tick tells the war service about a fighter (T-1026).</summary>
/// <param name="Entity">The fighter.</param>
/// <param name="Kind">What happened.</param>
/// <param name="Reason">For <see cref="WarNoteKind.Refused"/>: a "War reasons" term.</param>
public readonly record struct WarNote(EntityId Entity, WarNoteKind Kind, string? Reason = null);

/// <summary>What a <see cref="WarNote"/> is about.</summary>
public enum WarNoteKind
{
    /// <summary>The fighter could not be sent in; its place is free again.</summary>
    Refused,

    /// <summary>The fighter arrived in its match's instance.</summary>
    Arrived,

    /// <summary>The fighter left its match's instance; its place is free again.</summary>
    Left,
}

/// <summary>
/// The war data the tick threads and the war service share (T-1026, ARCHITECTURE §6.19), like <see cref="DungeonQueue.QueueRoster"/>: who has a place in which
/// match, who is to be sent in, who is to be put out, and what the tick has to tell. Thread-safe.
/// </summary>
public sealed class WarRoster
{
    private readonly ConcurrentDictionary<long, WarMatch> _places = new();
    private readonly ConcurrentDictionary<long, WarTravel> _travels = new();
    private readonly ConcurrentDictionary<long, byte> _evictions = new();
    private readonly ConcurrentQueue<WarNote> _notes = new();

    /// <summary>
    /// War service: gives <paramref name="fighter"/> a place on <paramref name="team"/> of <paramref name="match"/> and a way in that is given up at
    /// <paramref name="expiresAtMs"/>. False when the team is full, the match is over, or the fighter has a place in any match.
    /// </summary>
    public bool TryEnter(EntityId fighter, WarMatch match, int team, long expiresAtMs)
    {
        ArgumentNullException.ThrowIfNull(match);
        if (!_places.TryAdd(fighter.Value, match)) return false;
        if (!match.TryReserve(fighter, team, out var slot))
        {
            _places.TryRemove(new KeyValuePair<long, WarMatch>(fighter.Value, match));
            return false;
        }
        _travels[fighter.Value] = new WarTravel(match, team, slot, expiresAtMs);
        return true;
    }

    /// <summary>The match <paramref name="fighter"/> has a place in, or null.</summary>
    public WarMatch? MatchOf(EntityId fighter) => _places.TryGetValue(fighter.Value, out var match) ? match : null;

    /// <summary>True while anybody has a place: the quick way past the war's work on a tick.</summary>
    public bool Any => !_places.IsEmpty;

    /// <summary>The fighter's place is free again (it left, was refused, or left the world). False when it had none.</summary>
    public bool Release(EntityId fighter)
    {
        _travels.TryRemove(fighter.Value, out _);
        _evictions.TryRemove(fighter.Value, out _);
        return _places.TryRemove(fighter.Value, out var match) && match.Release(fighter);
    }

    /// <summary>True while anybody is to be sent in.</summary>
    public bool AnyTravel => !_travels.IsEmpty;

    /// <summary>The way in of <paramref name="fighter"/>, or null.</summary>
    public WarTravel? TravelOf(EntityId fighter) => _travels.TryGetValue(fighter.Value, out var travel) ? travel : null;

    /// <summary>Instance tick thread: the way in is done with (the fighter arrived, or was refused).</summary>
    public void EndTravel(EntityId fighter) => _travels.TryRemove(fighter.Value, out _);

    /// <summary>War service: <paramref name="fighter"/> is to be put out of its match (it asked to leave, or it is no longer in the guild).</summary>
    public void Evict(EntityId fighter) => _evictions[fighter.Value] = 0;

    /// <summary>True while anybody is to be put out.</summary>
    public bool AnyEviction => !_evictions.IsEmpty;

    /// <summary>Instance tick thread: true, once, when <paramref name="fighter"/> is to be put out.</summary>
    public bool TakeEviction(EntityId fighter) => _evictions.TryRemove(fighter.Value, out _);

    /// <summary>Instance tick thread: something the service should know.</summary>
    public void Note(WarNote note) => _notes.Enqueue(note);

    /// <summary>War service: the next note.</summary>
    public bool TryTakeNote(out WarNote note) => _notes.TryDequeue(out note);

    /// <summary>War service, now and then: places and ways in of fighters the server no longer holds, and ways in whose time is over, are given up.</summary>
    public void Sweep(Func<EntityId, bool> holds, long nowMs)
    {
        ArgumentNullException.ThrowIfNull(holds);
        foreach (var (id, travel) in _travels)
            if (travel.ExpiresAtMs <= nowMs && !travel.Sent) Note(new WarNote(new EntityId(id), WarNoteKind.Refused, WarReasons.Unavailable));
        foreach (var id in _places.Keys)
            if (!holds(new EntityId(id))) Release(new EntityId(id));
    }
}
