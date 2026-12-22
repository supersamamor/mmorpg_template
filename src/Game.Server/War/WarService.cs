using Game.Server.Chat;
using Game.Server.Net;
using Game.Server.Party;
using Game.Server.World;
using Game.Server.World.Calendar;
using Game.Server.World.War;
using Game.Shared.Calendar;
using Game.Shared.Protocol;
using Game.Shared.Time;
using Game.Shared.Vocabulary;
using Game.Shared.War;

namespace Game.Server.War;

/// <summary>A character's guild as the war needs it (T-1026): its number, its name, and whether the character may sign it up (its leader).</summary>
public sealed record WarGuildView(long Guild, string Name, bool Leader);

/// <summary>
/// Who is in which guild, as the war service asks it (T-1026, ADR-007): the one seam between wars and guilds. The guild service answers it in a server with a
/// database; a development server without one may be given guilds for a run (<see cref="MemoryWarGuilds"/>). Thread-safe; nothing here reads the database.
/// </summary>
public interface IWarGuilds
{
    /// <summary>The guild of a character that plays here now, or null: it is in none.</summary>
    WarGuildView? Of(EntityId character);

    /// <summary>The members of <paramref name="guild"/> who play here now.</summary>
    IReadOnlyList<EntityId> Members(long guild);
}

/// <summary>How the war service runs (T-1026): server settings, not game rules (those are <c>content/wars/</c> and <c>balance.yaml</c> <c>war</c>).</summary>
public sealed record WarOptions
{
    /// <summary>How many war messages an account may send a minute, after the burst (the open panel looks every few seconds).</summary>
    public double RequestsPerMinute { get; init; } = 30;

    /// <summary>How many may go at once.</summary>
    public int RequestBurst { get; init; } = 10;

    /// <summary>How often the service looks at the wars, in milliseconds.</summary>
    public int PulseMs { get; init; } = 250;

    /// <summary>How long a fighter given a place has to be sent in (it may be between two maps), in milliseconds; then the place is free again.</summary>
    public int EnterWaitMs { get; init; } = 5_000;

    /// <summary>How long after a match's time the service waits for the match's own instance to end it before it ends it itself, in milliseconds.</summary>
    public int ConcludeSlackMs { get; init; } = 3_000;

    /// <summary>How often the fighters' guilds are read again (a member who left or was kicked is taken out), in pulses.</summary>
    public int MembershipEveryPulses { get; init; } = 8;
}

/// <summary>
/// Guild wars (T-1026, ADR-007, ARCHITECTURE §6.19), beside the dungeon queue and like it: in this server process's memory only, never stored, ended by a
/// restart; the server decides everything.
/// <list type="bullet">
/// <item><b>The schedule</b>: when a war's schedule becomes active (the calendar's wall time), its sign-up opens for <c>signup_seconds</c>; then the guilds are
/// paired and the matches run for <c>match_seconds</c>. A war that began runs to its end whatever the schedule does; the next begins the next time the
/// schedule becomes active.</item>
/// <item><b>Sign-up</b> (<c>war_signup</c>, <c>war_withdraw</c>): the guild's leader, while the sign-up is open. Nothing is paid or held.</item>
/// <item><b>Pairing</b>: <see cref="WarRules.Pair"/> over the sign-ups in order; two guilds that met this game day are paired only when no other pairing is
/// left, and such a match is marked a rematch (its rewards are cut). An odd guild out is told and has no match.</item>
/// <item><b>Join</b> (<c>war_join</c>): a member whose guild has a running match is given a place, first come first in, up to the war's <c>team_size</c>, and
/// handed to the tick to be sent in; the tick may still refuse it (dead, in combat, a stall, a risk mode). <c>war_leave</c> and a member no longer in the
/// guild are put out by the tick.</item>
/// <item><b>The match</b>: the tick writes scores and points to the match; the fighters inside are sent them when they change, once a pulse at most. A match
/// nobody is inside when its time is over is ended here. Each match is one log line, with ids only.</item>
/// </list>
/// All of it runs off the tick, under one lock; messages are posted after the lock is let go. Thread-safe.
/// </summary>
public sealed class WarService : IAsyncDisposable
{
    private readonly WarContent _content;
    private readonly WarOptions _options;
    private readonly WarRoster _roster;
    private readonly IWarGuilds _guilds;
    private readonly IPartyDirectory _directory;
    private readonly GameCalendar _calendar;
    private readonly WorldTime _worldTime;
    private readonly TimeProvider _time;
    private readonly IClock _clock;
    private readonly IServerLog _log;
    private readonly ChatLimits _limits;
    private readonly object _lock = new();
    private readonly List<Run> _runs = new();
    private readonly HashSet<(long Day, long A, long B)> _met = new();
    private readonly CancellationTokenSource _stop = new();
    private long _nextMatch;
    private long _pulses;
    private Task? _loop;
    private int _disposed;

    /// <summary>Creates the service over the shared <paramref name="roster"/> (every instance's war system reads and answers it).</summary>
    public WarService(WarContent content, WarOptions options, WarRoster roster, IWarGuilds guilds, IPartyDirectory directory, GameCalendar calendar, WorldTime worldTime,
        TimeProvider time, IClock clock, IServerLog log)
    {
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _roster = roster ?? throw new ArgumentNullException(nameof(roster));
        _guilds = guilds ?? throw new ArgumentNullException(nameof(guilds));
        _directory = directory ?? throw new ArgumentNullException(nameof(directory));
        _calendar = calendar ?? throw new ArgumentNullException(nameof(calendar));
        _worldTime = worldTime ?? throw new ArgumentNullException(nameof(worldTime));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _limits = new ChatLimits(new ChatOptions { LinesPerMinute = options.RequestsPerMinute, Burst = options.RequestBurst }, time);
        foreach (var war in content.Wars) _runs.Add(new Run(war));
    }

    /// <summary>Starts the pulse.</summary>
    public void Start() => _loop ??= Task.Run(() => LoopAsync(_stop.Token));

    /// <summary>The phase of war <paramref name="warId"/> (a "War phases" term), or null for an unknown war (tests, status).</summary>
    public string? PhaseOf(string warId)
    {
        lock (_lock) return _runs.FirstOrDefault(r => r.Spec.Id == warId)?.Phase;
    }

    /// <summary>The matches of war <paramref name="warId"/> as they stand (tests, status). A copy of the list.</summary>
    public IReadOnlyList<WarMatch> MatchesOf(string warId)
    {
        lock (_lock) return _runs.FirstOrDefault(r => r.Spec.Id == warId)?.Matches.Select(m => m.Match).ToArray() ?? [];
    }

    // ---- what the gateway calls --------------------------------------------------------------------------------------------------------------

    /// <summary>Handles one war message of <paramref name="peer"/> (a character that plays now). Never throws for what a client sent.</summary>
    public void Handle(ChatPeer peer, ClientMessage message)
    {
        var outbox = new Outbox();
        try
        {
            lock (_lock)
            {
                if (!_limits.TryTake(LimitKey(peer), out var wait)) outbox.Refuse(peer.Character, message.Type, WarReasons.RateLimited, wait);
                else
                    switch (message)
                    {
                        case WarLookMessage: outbox.Add(peer.Character, StatusOf(peer.Character)); break;
                        case WarSignUpMessage signUp: SignUp(peer, signUp.War, outbox); break;
                        case WarWithdrawMessage withdraw: Withdraw(peer, withdraw.War, outbox); break;
                        case WarJoinMessage join: Join(peer, join.War, outbox); break;
                        case WarLeaveMessage: Leave(peer, outbox); break;
                    }
            }
        }
        catch (Exception e)
        {
            _log.Error($"[war] {message.Type} of {peer.Character} failed.", e);
        }
        Send(outbox);
    }

    /// <summary>A session (re)took <paramref name="character"/> and had its welcome: a fighter inside a match gets the match again.</summary>
    public void Welcomed(EntityId character)
    {
        var outbox = new Outbox();
        lock (_lock)
        {
            if (_roster.MatchOf(character) is { } match && match.TeamOf(character) is not WarTeams.None and var team && _roster.TravelOf(character) is null)
                outbox.Add(character, MatchFor(match, team, true));
        }
        Send(outbox);
    }

    // ---- intents -----------------------------------------------------------------------------------------------------------------------------

    private void SignUp(ChatPeer peer, string warId, Outbox outbox)
    {
        const string intent = MessageTypes.WarSignUp;
        if (Leading(peer, warId, intent, outbox) is not { } lead) return;
        var (run, guild) = lead;
        if (run.Phase != WarPhases.SignUp)
        {
            outbox.Refuse(peer.Character, intent, WarReasons.NotOpen);
            return;
        }
        if (run.SignUps.Contains(guild.Guild))
        {
            outbox.Refuse(peer.Character, intent, WarReasons.AlreadySignedUp);
            return;
        }
        run.SignUps.Add(guild.Guild);
        run.Names[guild.Guild] = guild.Name;
        Tell(guild.Guild, new WarNoticeMessage(WarNotices.SignedUp, run.Spec.Id, run.Spec.Def.Name), outbox);
        _log.Info($"[war] guild {guild.Guild} signed up for {run.Spec.Id}; {run.SignUps.Count} signed up.");
    }

    private void Withdraw(ChatPeer peer, string warId, Outbox outbox)
    {
        const string intent = MessageTypes.WarWithdraw;
        if (Leading(peer, warId, intent, outbox) is not { } lead) return;
        var (run, guild) = lead;
        if (run.Phase != WarPhases.SignUp)
        {
            outbox.Refuse(peer.Character, intent, WarReasons.NotOpen);
            return;
        }
        if (!run.SignUps.Remove(guild.Guild))
        {
            outbox.Refuse(peer.Character, intent, WarReasons.NotSignedUp);
            return;
        }
        Tell(guild.Guild, new WarNoticeMessage(WarNotices.Withdrawn, run.Spec.Id, run.Spec.Def.Name), outbox);
        _log.Info($"[war] guild {guild.Guild} withdrew from {run.Spec.Id}; {run.SignUps.Count} signed up.");
    }

    /// <summary>The war and the guild of a leader's intent, or null after a refusal: an unknown war, no guild, not the leader.</summary>
    private (Run Run, WarGuildView Guild)? Leading(ChatPeer peer, string warId, string intent, Outbox outbox)
    {
        var reason = Find(warId) is null ? WarReasons.UnknownWar : _guilds.Of(peer.Character) is not { } guild ? WarReasons.NoGuild : !guild.Leader ? WarReasons.NotLeader : null;
        if (reason is null) return (Find(warId)!, _guilds.Of(peer.Character)!);
        outbox.Refuse(peer.Character, intent, reason);
        return null;
    }

    private void Join(ChatPeer peer, string warId, Outbox outbox)
    {
        const string intent = MessageTypes.WarJoin;
        var run = Find(warId);
        var guild = _guilds.Of(peer.Character);
        var match = run is not null && guild is not null ? run.Matches.FirstOrDefault(m => m.Match.TeamOfGuild(guild.Guild) != WarTeams.None)?.Match : null;
        var reason = run is null ? WarReasons.UnknownWar
            : guild is null ? WarReasons.NoGuild
            : run.Phase != WarPhases.Match && match is null ? WarReasons.NotRunning
            : match is null ? WarReasons.NoMatch
            : match.Over ? WarReasons.MatchOver
            : _roster.MatchOf(peer.Character) is not null ? WarReasons.AlreadyInside
            : null;
        if (reason is null && !_roster.TryEnter(peer.Character, match!, match!.TeamOfGuild(guild!.Guild), _clock.NowMilliseconds + _options.EnterWaitMs))
            reason = match.Over ? WarReasons.MatchOver : _roster.MatchOf(peer.Character) is not null ? WarReasons.AlreadyInside : WarReasons.TeamFull;
        if (reason is not null)
        {
            outbox.Refuse(peer.Character, intent, reason);
            return;
        }
        outbox.Add(peer.Character, new WarNoticeMessage(WarNotices.Entering, run!.Spec.Id, run.Spec.MapName));
    }

    private void Leave(ChatPeer peer, Outbox outbox)
    {
        if (_roster.MatchOf(peer.Character) is null)
        {
            outbox.Refuse(peer.Character, MessageTypes.WarLeave, WarReasons.NotInside);
            return;
        }
        if (_roster.TravelOf(peer.Character) is { Sent: false }) _roster.Release(peer.Character);   // not sent yet: it simply stays where it is
        else _roster.Evict(peer.Character);
        outbox.Add(peer.Character, new WarNoticeMessage(WarNotices.Left));
    }

    // ---- the pulse ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// One pulse (every <see cref="WarOptions.PulseMs"/>): what the tick noted is acted on and told; places of characters that left the world are given up; then
    /// every war is moved on by the calendar's wall time: a sign-up opens or closes, guilds are paired, matches are told to their fighters, ended and logged.
    /// </summary>
    public void Pulse()
    {
        var outbox = new Outbox();
        try
        {
            lock (_lock)
            {
                _pulses++;
                while (_roster.TryTakeNote(out var note)) Noted(note, outbox);
                _roster.Sweep(_directory.Holds, _clock.NowMilliseconds);
                if (_worldTime.TryGet(out var utc))
                    foreach (var run in _runs)
                        Step(run, utc, outbox);
            }
        }
        catch (Exception e)
        {
            _log.Error("[war] the pulse failed.", e);
        }
        Send(outbox);
    }

    private void Noted(WarNote note, Outbox outbox)
    {
        switch (note.Kind)
        {
            case WarNoteKind.Refused:
                if (_roster.Release(note.Entity)) outbox.Refuse(note.Entity, MessageTypes.WarJoin, note.Reason ?? WarReasons.Unavailable);
                break;
            case WarNoteKind.Arrived:
                if (_roster.MatchOf(note.Entity) is { } match && match.TeamOf(note.Entity) is not WarTeams.None and var team) outbox.Add(note.Entity, MatchFor(match, team, true));
                break;
            case WarNoteKind.Left:
                outbox.Add(note.Entity, StatusOf(note.Entity));
                break;
        }
    }

    private void Step(Run run, long utc, Outbox outbox)
    {
        var spec = run.Spec;
        var active = _calendar.IsActive(spec.Def.ScheduleId, utc);
        switch (run.Phase)
        {
            case WarPhases.Idle:
                if (active && !run.WasActive)
                {
                    run.Phase = WarPhases.SignUp;
                    run.PhaseEndsUtcMs = utc + spec.Def.SignupSeconds * 1000L;
                    run.SignUps.Clear();
                    run.Names.Clear();
                    run.Matches.Clear();
                    run.Bye = 0;
                    _log.Info($"[war] {spec.Id}: the sign-up is open for {spec.Def.SignupSeconds} s.");
                }
                break;
            case WarPhases.SignUp:
                if (utc >= run.PhaseEndsUtcMs) Pair(run, utc, outbox);
                break;
            case WarPhases.Match:
            case WarPhases.Over:
                foreach (var state in run.Matches) Follow(run, state, utc, outbox);
                if (run.Phase == WarPhases.Match && run.Matches.All(m => m.Reported))
                {
                    run.Phase = WarPhases.Over;
                    run.PhaseEndsUtcMs = utc + OverHoldMs;
                }
                // The matches are kept a moment after the last has ended: what its fighters were paid reaches the match a tick or two after its end.
                if (run.Phase == WarPhases.Over && !active && utc >= run.PhaseEndsUtcMs)
                {
                    run.Phase = WarPhases.Idle;   // the matches' fighters keep their places until they have left the instance
                    run.Matches.Clear();
                    run.SignUps.Clear();
                    run.Bye = 0;
                }
                break;
        }
        run.WasActive = active;
    }

    private void Pair(Run run, long utc, Outbox outbox)
    {
        var spec = run.Spec;
        var day = _calendar.GameDay(utc);
        _met.RemoveWhere(m => m.Day != day);
        var pairs = WarRules.Pair(run.SignUps, (a, b) => _met.Contains((day, Math.Min(a, b), Math.Max(a, b))), out var bye);
        run.Phase = WarPhases.Match;
        run.PhaseEndsUtcMs = utc + spec.Def.MatchSeconds * 1000L;
        run.Bye = bye;
        foreach (var pair in pairs)
        {
            var match = new WarMatch(++_nextMatch, spec, pair.First, pair.Second, pair.Rematch, run.PhaseEndsUtcMs);
            run.Matches.Add(new MatchState(match));
            _met.Add((day, Math.Min(pair.First, pair.Second), Math.Max(pair.First, pair.Second)));
            Tell(pair.First, new WarNoticeMessage(WarNotices.Paired, spec.Id, run.Names.GetValueOrDefault(pair.Second)), outbox);
            Tell(pair.Second, new WarNoticeMessage(WarNotices.Paired, spec.Id, run.Names.GetValueOrDefault(pair.First)), outbox);
            _log.Info($"[war] {spec.Id}: match {match.Id}, guild {pair.First} against guild {pair.Second}{(pair.Rematch ? " (a rematch today)" : string.Empty)}, {spec.Def.MatchSeconds} s.");
        }
        if (bye != 0)
        {
            Tell(bye, new WarNoticeMessage(WarNotices.Bye, spec.Id, spec.Def.Name), outbox);
            _log.Info($"[war] {spec.Id}: guild {bye} has no match (an odd number signed up).");
        }
        if (pairs.Count == 0) _log.Info($"[war] {spec.Id}: no match ({run.SignUps.Count} signed up).");
    }

    /// <summary>One match for one pulse: members no longer in the guild are put out, a match past its time with nobody to end it is ended, an end is logged and told, payouts are told, and the fighters get the state when it changed.</summary>
    private void Follow(Run run, MatchState state, long utc, Outbox outbox)
    {
        var match = state.Match;
        var spec = match.Spec;
        var fighters = match.Fighters();
        if (!match.Over && _pulses % Math.Max(1, _options.MembershipEveryPulses) == 0)
            foreach (var (fighter, team) in fighters)
            {
                if (!_directory.Holds(fighter) || _guilds.Of(fighter)?.Guild == match.GuildOf(team) || !state.Removed.Add(fighter)) continue;
                if (_roster.TravelOf(fighter) is { Sent: false }) _roster.Release(fighter);
                else _roster.Evict(fighter);
                outbox.Add(fighter, new WarNoticeMessage(WarNotices.Removed, spec.Id, spec.Def.Name));
            }
        if (!match.Over && utc >= match.EndsAtUtcMs + _options.ConcludeSlackMs)
        {
            WarRules.IsOver(match.First, match.Second, spec.Def.ScoreToWin, true, out var winner);
            match.TryFinish(winner);   // no instance saw the time: nobody is inside, or its calendar stands still
        }
        while (match.TryTakePayout(out var payout))
            outbox.Add(payout.Entity, new WarResultMessage(spec.Id, payout.Outcome, payout.Team, match.First, match.Second, payout.Reward, payout.Currency,
                payout.Items.Select(i => new WarRewardItemRecord(i.Key, i.Value)).ToArray()));
        if (match.Over && !state.Reported)
        {
            state.Reported = true;
            var result = match.Winner == WarTeams.None ? "a tie" : $"guild {match.GuildOf(match.Winner)} won";
            _log.Info($"[war] {spec.Id}: match {match.Id} ended, {result}; guild {match.FirstGuild} {match.First}, guild {match.SecondGuild} {match.Second}; fighters {match.Turnout(WarTeams.First)} and {match.Turnout(WarTeams.Second)}.");
            Tell(match.FirstGuild, new WarNoticeMessage(WarNotices.Ended, spec.Id, spec.Def.Name), outbox);
            Tell(match.SecondGuild, new WarNoticeMessage(WarNotices.Ended, spec.Id, spec.Def.Name), outbox);
        }
        var version = match.Version;
        var roster = match.RosterVersion;
        if (version == state.SentVersion && roster == state.SentRoster) return;
        var withFighters = roster != state.SentRoster;
        (state.SentVersion, state.SentRoster) = (version, roster);
        foreach (var (fighter, team) in fighters)
            if (_roster.TravelOf(fighter) is null) outbox.Add(fighter, MatchFor(match, team, withFighters));
    }

    // ---- what a character is told ------------------------------------------------------------------------------------------------------------

    /// <summary>A notice to every member of <paramref name="guild"/> who plays, each followed by the wars as they stand for it.</summary>
    private void Tell(long guild, WarNoticeMessage notice, Outbox outbox)
    {
        foreach (var member in _guilds.Members(guild))
        {
            outbox.Add(member, notice);
            outbox.Add(member, StatusOf(member));
        }
    }

    private WarMessage StatusOf(EntityId who)
    {
        var guild = _guilds.Of(who);
        _worldTime.TryGet(out var utc);
        var wars = new List<WarRecord>(_runs.Count);
        foreach (var run in _runs)
        {
            var spec = run.Spec;
            var state = guild is null ? null : run.Matches.FirstOrDefault(m => m.Match.TeamOfGuild(guild.Guild) != WarTeams.None);
            WarMatchRecord? record = null;
            if (state is not null)
            {
                var match = state.Match;
                var team = match.TeamOfGuild(guild!.Guild);
                record = new WarMatchRecord(run.Names.GetValueOrDefault(match.GuildOf(WarTeams.Other(team))) ?? string.Empty, team, match.Count(team), match.Count(WarTeams.Other(team)),
                    ReferenceEquals(_roster.MatchOf(who), match), match.Over);
            }
            long seconds = run.Phase switch
            {
                WarPhases.SignUp or WarPhases.Match => Seconds(run.PhaseEndsUtcMs - utc),
                WarPhases.Idle when _calendar.NextChange(spec.Def.ScheduleId, utc) is var next && next != GameCalendar.Never && !_calendar.IsActive(spec.Def.ScheduleId, utc) => Seconds(next - utc),
                _ => 0,
            };
            wars.Add(new WarRecord(spec.Id, spec.Def.Name, spec.Def.Description, spec.MapName, run.Phase, seconds, spec.Def.TeamSize,
                run.Phase == WarPhases.SignUp ? run.SignUps.Count : run.Matches.Count * 2, guild is not null && run.Phase == WarPhases.SignUp && run.SignUps.Contains(guild.Guild), record));
        }
        return new WarMessage(guild?.Name, guild?.Leader ?? false, wars);
    }

    private WarMatchMessage MatchFor(WarMatch match, int team, bool withFighters)
    {
        _worldTime.TryGet(out var utc);
        var states = match.PointStates();
        var points = new WarPointRecord[states.Length];
        for (var i = 0; i < points.Length; i++) points[i] = new WarPointRecord(i + 1, states[i].Holder, states[i].Contested);
        return new WarMatchMessage(match.Spec.Id, team, match.First, match.Second, match.Spec.Def.ScoreToWin, match.Over ? 0 : Seconds(match.EndsAtUtcMs - utc), points,
            withFighters ? match.Fighters().Where(f => _roster.TravelOf(f.Fighter) is null).Select(f => new WarFighterRecord(f.Fighter.Value, f.Team)).ToArray() : null);
    }

    // ---- helpers -----------------------------------------------------------------------------------------------------------------------------

    /// <summary>How long an ended war keeps its matches, in milliseconds of wall time: long enough for the fighters' payouts to be told.</summary>
    private const int OverHoldMs = 5_000;

    private static long Seconds(long ms) => ms <= 0 ? 0 : (ms + 999) / 1000;

    private Run? Find(string? warId) => _runs.FirstOrDefault(r => string.Equals(r.Spec.Id, warId, StringComparison.Ordinal));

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

    private sealed class Run(WarSpec spec)
    {
        public WarSpec Spec { get; } = spec;
        public string Phase { get; set; } = WarPhases.Idle;
        public long PhaseEndsUtcMs { get; set; }
        public bool WasActive { get; set; }
        public List<long> SignUps { get; } = new();                    // guilds, in sign-up order
        public Dictionary<long, string> Names { get; } = new();        // the names they signed up under
        public List<MatchState> Matches { get; } = new();
        public long Bye { get; set; }
    }

    private sealed class MatchState(WarMatch match)
    {
        public WarMatch Match { get; } = match;
        public long SentVersion { get; set; } = -1;
        public long SentRoster { get; set; } = -1;
        public bool Reported { get; set; }
        public HashSet<EntityId> Removed { get; } = new();
    }

    private sealed class Outbox
    {
        public List<(EntityId To, ServerMessage Message)> Items { get; } = new();

        public void Add(EntityId to, ServerMessage message) => Items.Add((to, message));

        public void Refuse(EntityId to, string intent, string reason, long? retryAfter = null) => Items.Add((to, new WarRefusedMessage(intent, reason, retryAfter)));
    }
}

/// <summary>
/// Guilds for a development server without a database (T-1026): a list given at start (<c>--war-dev-guilds "Night Owls=Ada,Bo;Day Shift=Cy,Di"</c>), so two
/// development logins can be guild mates and a war can be played and scripted. The first name of a guild leads it. Nothing is stored; a server with a
/// database never uses it (its guilds are the guild service's).
/// </summary>
public sealed class MemoryWarGuilds : IWarGuilds
{
    private readonly IPartyDirectory _directory;
    private readonly List<(long Id, string Name, string[] Keys)> _guilds = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<EntityId, string> _seen = new();   // who was last seen under which name: a member in its disconnect grace period is still a member

    private MemoryWarGuilds(IPartyDirectory directory) => _directory = directory;

    /// <summary>The guilds of <paramref name="spec"/> (<c>Guild=Name,Name;Guild=Name</c>), or null with what is wrong with it.</summary>
    public static MemoryWarGuilds? Parse(string spec, IPartyDirectory directory, out string? error)
    {
        ArgumentNullException.ThrowIfNull(directory);
        var guilds = new MemoryWarGuilds(directory);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        error = null;
        foreach (var part in (spec ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var at = part.IndexOf('=');
            var name = at > 0 ? part[..at].Trim() : string.Empty;
            var keys = at > 0 ? part[(at + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(ChatNames.Key).ToArray() : [];
            if (name.Length == 0 || keys.Length == 0 || keys.Any(k => k is null))
            {
                error = $"'{part}' is not Guild=Name,Name";
                return null;
            }
            foreach (var key in keys)
                if (!seen.Add(key!))
                {
                    error = $"'{key}' is in two guilds";
                    return null;
                }
            guilds._guilds.Add((guilds._guilds.Count + 1, name, keys.Select(k => k!).ToArray()));
        }
        if (guilds._guilds.Count == 0) error = "no guild given";
        return error is null ? guilds : null;
    }

    /// <inheritdoc />
    public WarGuildView? Of(EntityId character)
    {
        string? key;
        if (_directory.Playing(character) is { } peer)
        {
            key = ChatNames.Key(peer.Name);
            if (key is not null) _seen[character] = key;
        }
        else if (!_directory.Holds(character) || !_seen.TryGetValue(character, out key))
        {
            _seen.TryRemove(character, out _);
            return null;
        }
        if (key is null) return null;
        foreach (var (id, name, keys) in _guilds)
        {
            var at = Array.IndexOf(keys, key);
            if (at >= 0) return new WarGuildView(id, name, at == 0);
        }
        return null;
    }

    /// <inheritdoc />
    public IReadOnlyList<EntityId> Members(long guild)
    {
        var members = new List<EntityId>();
        foreach (var (id, _, keys) in _guilds)
            if (id == guild)
                foreach (var key in keys)
                    if (_directory.Online(key) is { } peer) members.Add(peer.Character);
        return members;
    }
}
