using Game.Server.Chat;
using Game.Server.Net;
using Game.Server.Party;
using Game.Server.World;
using Game.Server.World.DungeonQueue;
using Game.Server.World.Party;
using Game.Shared.DungeonQueue;
using Game.Shared.Protocol;
using Game.Shared.Time;
using Game.Shared.Vocabulary;

namespace Game.Server.DungeonQueue;

/// <summary>How the queue service runs (T-1021): server settings, not game rules (those are <c>balance.yaml</c> <c>queue</c> and each map's <c>queue</c>).</summary>
public sealed record QueueOptions
{
    /// <summary>How many <c>queue_join</c> and <c>queue_look</c> an account may send a minute, after the burst.</summary>
    public double RequestsPerMinute { get; init; } = 30;

    /// <summary>How many may go at once.</summary>
    public int RequestBurst { get; init; } = 10;

    /// <summary>How often the service looks at the queue, in milliseconds: profiles are read, groups are formed, confirmations expire.</summary>
    public int PulseMs { get; init; } = 250;

    /// <summary>How long the service waits for the world to say who a character is (it may be between two maps), in milliseconds; then the request is refused <c>unavailable</c>.</summary>
    public int ProfileWaitMs { get; init; } = 3_000;
}

/// <summary>
/// The dungeon queue (T-1021, ARCHITECTURE §5.3.2), beside the party service and like it: in this server process's memory only, never stored, ended by a
/// restart; the server decides everything.
/// <list type="bullet">
/// <item><b>Join</b> (<c>queue_join</c>): a character alone, or a party through its leader, for the dungeons named or for any. The world is asked who each
/// member is (its job's role, base level, lockouts, whether it stands in an instance); then the unit is queued for every dungeon asked for that all its members
/// may enter, or refused with the reason. Each member's role is marked "short" per dungeon as the queue stood when it joined (<see cref="QueueRules.IsShort"/>).</item>
/// <item><b>Matching</b>: per dungeon, in id order, <see cref="QueueRules.Fill"/> over the waiting units in arrival order; two characters either of whom blocks
/// the other (chat's blocks) are never grouped; a unit one of whose members is away (in its disconnect grace period) waits.</item>
/// <item><b>Confirm</b> (<c>queue_match</c>, <c>queue_answer</c>): every member has <c>queue.confirm_timeout_ms</c>. A decline, or no answer in time, takes that
/// member's unit out of the queue; the other units go back to where they stood (a unit keeps its arrival number), and are matched again at once if they can be.</item>
/// <item><b>Entering</b>: when all confirmed, the party service makes them one party (<see cref="PartyService.Assemble"/>), and each is handed to the tick to be
/// sent in (<see cref="QueueTravel"/>), a member that queued as a short role with the bonus.</item>
/// <item><b>Leaving</b>: <c>queue_leave</c> (the leader's, for a party); leaving the world; the party changing; a job change; walking into an instance.</item>
/// </list>
/// All of it runs off the tick, under one lock; messages are posted after the lock is let go. Thread-safe.
/// </summary>
public sealed class QueueService : IAsyncDisposable
{
    private readonly QueueContent _content;
    private readonly QueueOptions _options;
    private readonly QueueRoster _roster;
    private readonly PartyRoster _parties;
    private readonly PartyService? _party;
    private readonly IPartyDirectory _directory;
    private readonly TimeProvider _time;
    private readonly IClock _clock;
    private readonly IServerLog _log;
    private readonly ChatLimits _limits;
    private readonly object _lock = new();
    private readonly List<Unit> _units = new();                                 // in arrival order
    private readonly Dictionary<EntityId, Unit> _of = new();
    private readonly Dictionary<EntityId, Pending> _pending = new();            // by who asked
    private readonly List<Match> _matches = new();
    private readonly Dictionary<EntityId, QueueProfile> _seen = new();          // the last profile of each character that asked
    private readonly HashSet<EntityId> _carrying = new();                       // who carries the bonus on a run now
    private readonly CancellationTokenSource _stop = new();
    private long _nextSeq;
    private Task? _loop;
    private int _disposed;

    /// <summary>Creates the service over the shared <paramref name="roster"/> (every instance's queue system reads and answers it).</summary>
    public QueueService(QueueContent content, QueueOptions options, QueueRoster roster, PartyRoster parties, PartyService? party, IPartyDirectory directory, TimeProvider time,
        IClock clock, IServerLog log)
    {
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _roster = roster ?? throw new ArgumentNullException(nameof(roster));
        _parties = parties ?? throw new ArgumentNullException(nameof(parties));
        _party = party;
        _directory = directory ?? throw new ArgumentNullException(nameof(directory));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _limits = new ChatLimits(new ChatOptions { LinesPerMinute = options.RequestsPerMinute, Burst = options.RequestBurst }, time);
    }

    /// <summary>Characters in the queue now (those asked to confirm included).</summary>
    public int QueuedCount
    {
        get
        {
            lock (_lock) return _of.Count;
        }
    }

    /// <summary>Starts the pulse.</summary>
    public void Start() => _loop ??= Task.Run(() => LoopAsync(_stop.Token));

    // ---- what the gateway calls --------------------------------------------------------------------------------------------------------------

    /// <summary>Handles one queue message of <paramref name="peer"/> (a character that plays now). Never throws for what a client sent.</summary>
    public void Handle(ChatPeer peer, ClientMessage message)
    {
        var outbox = new Outbox();
        try
        {
            lock (_lock)
            {
                switch (message)
                {
                    case QueueJoinMessage join: Join(peer, join.Dungeons, outbox); break;
                    case QueueLeaveMessage: Leave(peer, outbox); break;
                    case QueueAnswerMessage answer: Answer(peer, answer.Accept, outbox); break;
                    case QueueLookMessage: Look(peer, outbox); break;
                }
            }
        }
        catch (Exception e)
        {
            _log.Error($"[queue] {message.Type} of {peer.Character} failed.", e);
        }
        Send(outbox);
    }

    /// <summary>A session (re)took <paramref name="character"/> and had its welcome: it gets its place in the queue, a group it is asked to confirm and a bonus it carries again.</summary>
    public void Welcomed(EntityId character)
    {
        var outbox = new Outbox();
        lock (_lock)
        {
            _of.TryGetValue(character, out var unit);
            if (unit is null && !_carrying.Contains(character)) return;
            outbox.Add(character, StatusOf(character));
            if (unit?.Match is { } match && !match.Accepted.Contains(character)) outbox.Add(character, MatchFor(match, unit, character));
        }
        Send(outbox);
    }

    // ---- intents -----------------------------------------------------------------------------------------------------------------------------

    private void Join(ChatPeer peer, IReadOnlyList<string> wanted, Outbox outbox)
    {
        const string intent = MessageTypes.QueueJoin;
        if (!_limits.TryTake(LimitKey(peer), out var wait))
        {
            outbox.Refuse(peer.Character, intent, QueueReasons.RateLimited, wait);
            return;
        }
        if (_content.Dungeons.Count == 0 || wanted.Any(id => !_content.TryGet(id, out _)))
        {
            outbox.Refuse(peer.Character, intent, QueueReasons.NoDungeon);
            return;
        }
        var members = new List<ChatPeer>();
        if (_parties.Of(peer.Character) is { } party)
        {
            if (party.Leader != peer.Character)
            {
                outbox.Refuse(peer.Character, intent, QueueReasons.NotLeader);
                return;
            }
            foreach (var id in party.Members)
            {
                if (_directory.Playing(id) is { } member) members.Add(member);
                else
                {
                    outbox.Refuse(peer.Character, intent, QueueReasons.MemberAway);
                    return;
                }
            }
        }
        else members.Add(peer);
        if (members.Any(m => _of.ContainsKey(m.Character)) || (_pending.TryGetValue(peer.Character, out var before) && !before.Look))
        {
            outbox.Refuse(peer.Character, intent, QueueReasons.AlreadyQueued);
            return;
        }
        Wait(new Pending(peer, members, wanted.Distinct(StringComparer.Ordinal).ToArray(), false, Now.AddMilliseconds(_options.ProfileWaitMs)));
    }

    private void Look(ChatPeer peer, Outbox outbox)
    {
        if (!_limits.TryTake(LimitKey(peer), out var wait))
        {
            outbox.Refuse(peer.Character, MessageTypes.QueueLook, QueueReasons.RateLimited, wait);
            return;
        }
        if (_of.ContainsKey(peer.Character))
        {
            outbox.Add(peer.Character, StatusOf(peer.Character));   // queued: what it is was read when it joined
            return;
        }
        if (_pending.ContainsKey(peer.Character)) return;           // an answer is on its way
        Wait(new Pending(peer, [peer], [], true, Now.AddMilliseconds(_options.ProfileWaitMs)));
    }

    /// <summary>
    /// Asks the world who the members are. What was known of them is forgotten first, so a profile that is there when the pulse looks was read after this
    /// asking: a job changed or a dungeon cleared a moment ago is in it.
    /// </summary>
    private void Wait(Pending pending)
    {
        _pending[pending.Leader.Character] = pending;
        foreach (var member in pending.Members)
        {
            _seen.Remove(member.Character);
            _roster.Ask(member.Character);
        }
    }

    private void Leave(ChatPeer peer, Outbox outbox)
    {
        if (!_of.TryGetValue(peer.Character, out var unit))
        {
            if (_pending.TryGetValue(peer.Character, out var pending) && !pending.Look)
            {
                Drop(pending);
                outbox.Add(peer.Character, new QueueNoticeMessage(QueueNotices.Left));
                return;
            }
            outbox.Refuse(peer.Character, MessageTypes.QueueLeave, QueueReasons.NotQueued);
            return;
        }
        if (unit.Seats.Count > 1 && unit.Leader != peer.Character)
        {
            outbox.Refuse(peer.Character, MessageTypes.QueueLeave, QueueReasons.NotLeader);
            return;
        }
        Remove(unit, QueueNotices.Left, outbox);
    }

    private void Answer(ChatPeer peer, bool accept, Outbox outbox)
    {
        if (!_of.TryGetValue(peer.Character, out var unit) || unit.Match is not { } match)
        {
            outbox.Refuse(peer.Character, MessageTypes.QueueAnswer, QueueReasons.NoMatch);
            return;
        }
        if (!accept)
        {
            Remove(unit, QueueNotices.Dropped, outbox);
            Form(outbox);   // the others are matched again at once if they can be
            return;
        }
        match.Accepted.Add(peer.Character);
        if (match.Units.All(u => u.Seats.All(s => match.Accepted.Contains(s.Id)))) Launch(match, outbox);
    }

    // ---- the pulse ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// One pulse (every <see cref="QueueOptions.PulseMs"/>): the profiles the tick read are taken and the joins and looks waiting for them answered; what the
    /// tick noted (a job change, a walk into an instance, a bonus begun, ended or lost) is acted on and told; units whose members left the world or whose party
    /// changed leave; groups nobody confirmed in time fall through; then every dungeon's queue is matched.
    /// </summary>
    public void Pulse()
    {
        var outbox = new Outbox();
        try
        {
            lock (_lock)
            {
                var now = Now;
                while (_roster.TryTakeProfile(out var profile)) _seen[profile.Entity] = profile;
                foreach (var pending in _pending.Values.ToList()) Settle(pending, now, outbox);
                while (_roster.TryTakeNote(out var note)) Noted(note, outbox);
                foreach (var unit in _units.ToList())
                {
                    if (!_units.Contains(unit)) continue;
                    if (unit.Seats.Any(s => !_directory.Holds(s.Id))) Remove(unit, unit.Seats.Count > 1 ? QueueNotices.PartyChanged : QueueNotices.Left, outbox);
                    else if (!SameParty(unit)) Remove(unit, QueueNotices.PartyChanged, outbox);
                }
                foreach (var match in _matches.ToList())
                    if (match.ExpiresAt <= now) Expire(match, outbox);
                Form(outbox);
                _carrying.RemoveWhere(id => !_directory.Holds(id));
                foreach (var id in _seen.Keys.Where(id => !_directory.Holds(id)).ToList()) _seen.Remove(id);
                _roster.Sweep(_clock.NowMilliseconds, _content.Balance.EnterTimeoutMs);
            }
        }
        catch (Exception e)
        {
            _log.Error("[queue] the pulse failed.", e);
        }
        Send(outbox);
    }

    /// <summary>A join or a look whose profiles are all in is answered; one that waited too long is refused.</summary>
    private void Settle(Pending pending, DateTime now, Outbox outbox)
    {
        var leader = pending.Leader.Character;
        var profiles = new List<QueueProfile>();
        foreach (var member in pending.Members)
            if (_seen.TryGetValue(member.Character, out var profile)) profiles.Add(profile);
        if (profiles.Count < pending.Members.Count)
        {
            if (pending.Deadline > now) return;
            Drop(pending);
            outbox.Refuse(leader, pending.Look ? MessageTypes.QueueLook : MessageTypes.QueueJoin, QueueReasons.Unavailable);
            return;
        }
        _pending.Remove(leader);
        if (pending.Look)
        {
            outbox.Add(leader, StatusOf(leader));
            return;
        }
        const string intent = MessageTypes.QueueJoin;
        // What was true when it asked may not be now: the party is read again.
        var party = _parties.Of(leader);
        var still = party is null
            ? pending.Members.Count == 1
            : party.Leader == leader && party.Members.Count == pending.Members.Count && pending.Members.All(m => party.Members.Contains(m.Character));
        if (!still || pending.Members.Any(m => _of.ContainsKey(m.Character)))
        {
            outbox.Refuse(leader, intent, QueueReasons.Unavailable);
            return;
        }
        string? NameOf(int i) => pending.Members[i].Character == leader ? null : pending.Members[i].Name;
        for (var i = 0; i < profiles.Count; i++)
        {
            if (!profiles[i].InInstance) continue;
            outbox.Refuse(leader, intent, QueueReasons.InInstance, name: NameOf(i));
            return;
        }
        var seats = pending.Members.Select((m, i) => new Seat(m.Character, m.Name, profiles[i].Role, profiles[i].Level)).ToList();
        var asSeats = seats.Select(s => new QueueSeat(s.Id.Value, s.Role)).ToArray();
        var open = new List<QueueDungeon>();
        string? reason = null, about = null;
        foreach (var dungeon in _content.Dungeons)
        {
            if (pending.Wanted.Count > 0 && !pending.Wanted.Contains(dungeon.MapId)) continue;
            var why = Closed(dungeon, profiles, out var who);
            if (why is null && !QueueRules.Fits(dungeon.Queue.Composition, asSeats)) why = QueueReasons.PartyTooLarge;
            if (why is null) open.Add(dungeon);
            else if (reason is null) (reason, about) = (why, who >= 0 ? NameOf(who) : null);
        }
        if (open.Count == 0)
        {
            outbox.Refuse(leader, intent, reason ?? QueueReasons.NoDungeon, name: about);
            return;
        }
        var unit = new Unit(++_nextSeq, leader, seats, open.Select(d => d.MapId).ToArray(), now, party?.Id);
        // Which of its roles are short, per dungeon, as the queue stands before it joins: that is what the marks said when it chose to queue.
        foreach (var dungeon in open)
            foreach (var seat in seats)
                if (QueueRules.IsShort(dungeon.Queue.Composition, seat.Role, Queued(dungeon, seat.Role), Queued(dungeon, null))) unit.Short.Add((seat.Id, dungeon.MapId));
        _units.Add(unit);
        foreach (var seat in seats)
        {
            _of[seat.Id] = unit;
            _roster.SetQueued(seat.Id, true);
            outbox.Add(seat.Id, new QueueNoticeMessage(QueueNotices.Queued));
            outbox.Add(seat.Id, StatusOf(seat.Id));
        }
        _log.Info($"[queue] {seats.Count} queued for {string.Join(", ", unit.Dungeons)} as {string.Join(", ", seats.Select(s => s.Role))}; {_of.Count} in the queue.");
    }

    /// <summary>Why the characters of <paramref name="profiles"/> may not queue for <paramref name="dungeon"/> (a "Queue reasons" term) and which of them it is about, or null.</summary>
    private static string? Closed(QueueDungeon dungeon, IReadOnlyList<QueueProfile> profiles, out int who)
    {
        for (who = 0; who < profiles.Count; who++)
        {
            if (!QueueRules.LevelFits(dungeon.Queue, profiles[who].Level)) return QueueReasons.Level;
            if (profiles[who].LockedOut.Contains(dungeon.MapId)) return QueueReasons.LockedOut;
        }
        who = -1;
        return null;
    }

    private void Noted(QueueNote note, Outbox outbox)
    {
        switch (note.Notice)
        {
            case QueueNotices.JobChanged or QueueNotices.InInstance:
                if (_of.TryGetValue(note.Entity, out var unit)) Remove(unit, note.Notice, outbox);
                break;
            case QueueNotices.BonusOn:
                _carrying.Add(note.Entity);
                outbox.Add(note.Entity, new QueueNoticeMessage(QueueNotices.BonusOn, _content.Bonus?.Name));
                outbox.Add(note.Entity, StatusOf(note.Entity));
                break;
            case QueueNotices.BonusOff:
                if (!_carrying.Remove(note.Entity)) break;
                outbox.Add(note.Entity, new QueueNoticeMessage(QueueNotices.BonusOff, _content.Bonus?.Name));
                outbox.Add(note.Entity, StatusOf(note.Entity));
                break;
            case QueueNotices.BonusLost:
                var carried = _carrying.Remove(note.Entity);
                outbox.Add(note.Entity, new QueueNoticeMessage(QueueNotices.BonusLost, _content.Bonus?.Name));
                if (carried) outbox.Add(note.Entity, StatusOf(note.Entity));
                break;
            case QueueNotices.NotEntered:
                outbox.Add(note.Entity, new QueueNoticeMessage(QueueNotices.NotEntered));
                break;
        }
    }

    /// <summary>True while the unit's party is what it queued as: the same members under the same leader, or a character still in no party.</summary>
    private bool SameParty(Unit unit)
    {
        var party = _parties.Of(unit.Leader);
        if (unit.Party is null) return party is null;
        return party is not null && party.Id == unit.Party && party.Leader == unit.Leader && party.Members.Count == unit.Seats.Count && unit.Seats.All(s => party.Members.Contains(s.Id));
    }

    /// <summary>Groups for every dungeon, in id order, for as long as one can be filled.</summary>
    private void Form(Outbox outbox)
    {
        foreach (var dungeon in _content.Dungeons)
        {
            while (true)
            {
                var waiting = _units.Where(u => u.Match is null && u.Dungeons.Contains(dungeon.MapId) && u.Seats.All(s => _directory.Playing(s.Id) is not null)).ToList();
                if (waiting.Count == 0) break;
                var seats = waiting.Select(u => (IReadOnlyList<QueueSeat>)u.Seats.Select(s => new QueueSeat(s.Id.Value, s.Role)).ToArray()).ToArray();
                if (QueueRules.Fill(dungeon.Queue.Composition, seats, Blocked) is not { } chosen) break;
                var match = new Match(dungeon, chosen.Select(i => waiting[i]).ToList(), Now.AddMilliseconds(_content.Balance.ConfirmTimeoutMs));
                _matches.Add(match);
                foreach (var unit in match.Units)
                {
                    unit.Match = match;
                    foreach (var seat in unit.Seats)
                    {
                        outbox.Add(seat.Id, MatchFor(match, unit, seat.Id));
                        outbox.Add(seat.Id, StatusOf(seat.Id));
                    }
                }
                _log.Info($"[queue] a group of {dungeon.Size} was found for {dungeon.MapId}; waiting for its members to confirm.");
            }
        }
    }

    private bool Blocked(long a, long b) =>
        _directory.Playing(new EntityId(a)) is { } listener && _directory.Playing(new EntityId(b)) is { } speaker && _directory.Blocks(listener, speaker);

    /// <summary>Nobody answered for some of its members in time: their units leave the queue, the others wait again where they stood.</summary>
    private void Expire(Match match, Outbox outbox)
    {
        var late = match.Units.Where(u => u.Seats.Any(s => !match.Accepted.Contains(s.Id))).ToList();
        _matches.Remove(match);
        foreach (var unit in match.Units) unit.Match = null;
        foreach (var unit in match.Units)
        {
            if (late.Contains(unit))
            {
                Remove(unit, QueueNotices.Dropped, outbox);
                continue;
            }
            foreach (var seat in unit.Seats)
            {
                outbox.Add(seat.Id, new QueueNoticeMessage(QueueNotices.Requeued));
                outbox.Add(seat.Id, StatusOf(seat.Id));
            }
        }
    }

    /// <summary>The group is off: every unit but <paramref name="gone"/> waits again, at the place its arrival number gives it.</summary>
    private void Dissolve(Match match, Unit? gone, Outbox outbox)
    {
        _matches.Remove(match);
        foreach (var unit in match.Units)
        {
            if (!ReferenceEquals(unit.Match, match)) continue;   // it left with an earlier member of this group
            unit.Match = null;
            if (ReferenceEquals(unit, gone)) continue;
            foreach (var seat in unit.Seats)
            {
                outbox.Add(seat.Id, new QueueNoticeMessage(QueueNotices.Requeued));
                outbox.Add(seat.Id, StatusOf(seat.Id));
            }
        }
    }

    /// <summary>Takes a unit out of the queue (and the group it was asked to confirm falls through); its members are told why.</summary>
    private void Remove(Unit unit, string notice, Outbox outbox)
    {
        if (unit.Match is { } match) Dissolve(match, unit, outbox);
        _units.Remove(unit);
        foreach (var seat in unit.Seats)
        {
            _of.Remove(seat.Id);
            _roster.SetQueued(seat.Id, false);
        }
        foreach (var seat in unit.Seats)
        {
            outbox.Add(seat.Id, new QueueNoticeMessage(notice));
            outbox.Add(seat.Id, StatusOf(seat.Id));
        }
    }

    /// <summary>Everybody confirmed: one party, and each member handed to the tick to be sent in.</summary>
    private void Launch(Match match, Outbox outbox)
    {
        _matches.Remove(match);
        var dungeon = match.Dungeon;
        // The party that queued together first, so the others join it; with none, the longest waiting leads.
        var ordered = match.Units.OrderByDescending(u => u.Seats.Count > 1).ThenBy(u => u.Seq).SelectMany(u => u.Seats.Select(s => (Unit: u, Seat: s))).ToList();
        var peers = ordered.Select(o => _directory.Playing(o.Seat.Id)).ToList();
        var made = peers.All(p => p is not null) && (peers.Count < 2 || (_party is not null && _party.Assemble(peers.Select(p => p!).ToArray())));
        foreach (var unit in match.Units)
        {
            unit.Match = null;
            _units.Remove(unit);
            foreach (var seat in unit.Seats)
            {
                _of.Remove(seat.Id);
                _roster.SetQueued(seat.Id, false);
            }
        }
        var until = _clock.NowMilliseconds + _content.Balance.EnterTimeoutMs;
        var withBonus = 0;
        foreach (var (unit, seat) in ordered)
        {
            if (made)
            {
                var bonus = _content.Bonus is not null && unit.Short.Contains((seat.Id, dungeon.MapId));
                if (bonus) withBonus++;
                _roster.Send(seat.Id, new QueueTravel(dungeon.MapId, bonus, until));
                outbox.Add(seat.Id, new QueueNoticeMessage(QueueNotices.Entering, dungeon.Name));
            }
            else outbox.Add(seat.Id, new QueueNoticeMessage(QueueNotices.PartyChanged));
            outbox.Add(seat.Id, StatusOf(seat.Id));
        }
        if (made) _log.Info($"[queue] a group of {ordered.Count} enters {dungeon.MapId}; {withBonus} with the short-role bonus.");
        else _log.Warn($"[queue] a confirmed group for {dungeon.MapId} could not be made a party; its members are out of the queue.");
    }

    // ---- what a character is told ------------------------------------------------------------------------------------------------------------

    /// <summary>How many characters of <paramref name="role"/> (null: of any) are queued for <paramref name="dungeon"/>.</summary>
    private int Queued(QueueDungeon dungeon, string? role)
    {
        var count = 0;
        foreach (var unit in _units)
        {
            if (!unit.Dungeons.Contains(dungeon.MapId)) continue;
            foreach (var seat in unit.Seats)
                if (role is null || seat.Role == role) count++;
        }
        return count;
    }

    private QueueMessage StatusOf(EntityId who)
    {
        _of.TryGetValue(who, out var unit);
        _seen.TryGetValue(who, out var profile);
        var role = unit?.Seats.FirstOrDefault(s => s.Id == who)?.Role ?? profile?.Role;
        var dungeons = new List<QueueDungeonRecord>(_content.Dungeons.Count);
        foreach (var dungeon in _content.Dungeons)
        {
            var composition = dungeon.Queue.Composition;
            var total = Queued(dungeon, null);
            IReadOnlyList<string> shortRoles = _content.Bonus is null ? [] : JobRoles.All.Ordered.Where(r => QueueRules.IsShort(composition, r, Queued(dungeon, r), total)).ToArray();
            var closed = unit is null && profile is not null ? Closed(dungeon, [profile], out _) : null;
            dungeons.Add(new QueueDungeonRecord(dungeon.MapId, dungeon.Name, composition.Select(s => new QueueSlotRecord(s.Role, s.Count)).ToArray(), dungeon.Queue.MinLevel,
                dungeon.Queue.MaxLevel, shortRoles, unit is not null && unit.Dungeons.Contains(dungeon.MapId), closed));
        }
        var state = unit is null ? QueueStates.Idle : unit.Match is null ? QueueStates.Queued : QueueStates.Matched;
        var offer = _content.Bonus is { } bonus ? new QueueBonusRecord(bonus.Name, bonus.Description) : null;
        return new QueueMessage(state, role, unit is null ? 0 : Math.Max(0, (long)(Now - unit.Since).TotalSeconds), dungeons, offer, _carrying.Contains(who) ? offer : null);
    }

    private QueueMatchMessage MatchFor(Match match, Unit unit, EntityId who) =>
        new(match.Dungeon.MapId, match.Dungeon.Name, Math.Max(1, (long)Math.Ceiling((match.ExpiresAt - Now).TotalSeconds)), match.Dungeon.Size,
            _content.Bonus is not null && unit.Short.Contains((who, match.Dungeon.MapId)));

    // ---- helpers -----------------------------------------------------------------------------------------------------------------------------

    private void Drop(Pending pending)
    {
        _pending.Remove(pending.Leader.Character);
        foreach (var member in pending.Members) _roster.Forget(member.Character);
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    private static string LimitKey(ChatPeer peer) => peer.AccountId is { } account ? ChatLimits.Of(account) : ChatLimits.Of(peer.Character);

    private async Task LoopAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(_options.PulseMs), _time, stop).ConfigureAwait(false);
                Pulse();
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is not null) await _loop.ConfigureAwait(false);
        _stop.Dispose();
    }

    /// <summary>Posts what was decided, after the lock is let go: to characters that play now.</summary>
    private void Send(Outbox outbox)
    {
        foreach (var (to, message) in outbox.Items)
            if (_directory.Playing(to) is { } peer) peer.Sink.Post(message, ProtocolJson.ToBytes(message));
    }

    private sealed record Seat(EntityId Id, string Name, string Role, int Level);

    private sealed class Unit(long seq, EntityId leader, List<Seat> seats, IReadOnlyList<string> dungeons, DateTime since, long? party)
    {
        public long Seq { get; } = seq;
        public EntityId Leader { get; } = leader;
        public List<Seat> Seats { get; } = seats;
        public IReadOnlyList<string> Dungeons { get; } = dungeons;
        public DateTime Since { get; } = since;
        public long? Party { get; } = party;
        public HashSet<(EntityId Who, string MapId)> Short { get; } = new();
        public Match? Match { get; set; }
    }

    private sealed record Pending(ChatPeer Leader, List<ChatPeer> Members, IReadOnlyList<string> Wanted, bool Look, DateTime Deadline);

    private sealed class Match(QueueDungeon dungeon, List<Unit> units, DateTime expiresAt)
    {
        public QueueDungeon Dungeon { get; } = dungeon;
        public List<Unit> Units { get; } = units;
        public DateTime ExpiresAt { get; } = expiresAt;
        public HashSet<EntityId> Accepted { get; } = new();
    }

    private sealed class Outbox
    {
        public List<(EntityId To, ServerMessage Message)> Items { get; } = new();

        public void Add(EntityId to, ServerMessage message) => Items.Add((to, message));

        public void Refuse(EntityId to, string intent, string reason, long? retryAfter = null, string? name = null) =>
            Items.Add((to, new QueueRefusedMessage(intent, reason, retryAfter, name)));
    }
}
