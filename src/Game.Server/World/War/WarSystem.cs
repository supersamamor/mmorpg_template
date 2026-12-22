using Game.Server.Events;
using Game.Server.World.Combat;
using Game.Server.World.Instances;
using Game.Server.World.Quests;
using Game.Shared.Quests;
using Game.Shared.Time;
using Game.Shared.Vocabulary;
using Game.Shared.War;
using Game.Shared.World;

namespace Game.Server.World.War;

/// <summary><c>WarPointChanged</c> (T-1026): capture point <c>Point</c> (from 1) of match <c>Match</c> is held by <c>Holder</c> now (a team, or 0: nobody).</summary>
public sealed record WarPointChanged(long Match, int Point, int Holder) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.WarPointChanged;
}

/// <summary>
/// <c>WarMatchEnded</c> (T-1026): match <c>Match</c> of war <c>WarId</c> ended on this instance: <c>Winner</c> (a team, or 0: a tie), the two scores and who was
/// inside, dead or alive.
/// </summary>
public sealed record WarMatchEnded(long Match, string WarId, int Winner, long First, long Second, IReadOnlyList<EntityId> Players) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.WarMatchEnded;
}

/// <summary>
/// The guild war's part of each map instance's tick (T-1026, ADR-007, ARCHITECTURE §6.19). Who signed up, who is paired with whom and who has a place is
/// decided off the tick, by the war service; this system does what needs the world, through the shared <see cref="WarRoster"/>.
/// <list type="bullet">
/// <item><b>The way in</b> (on whatever instance the fighter stands): a fighter with a place is sent to its team's base through the world's admission like any
/// warp (T-1020), unless it is dead, in combat, has a stall open, has a risk mode on or a pouch to lose, or stands in a private instance: then it is refused
/// and its place is free.</item>
/// <item><b>Teams</b>: a fighter that arrives in its match's instance gets its team (<see cref="Entity.Team"/>), its base as its respawn cell and the respawn
/// protection; one that arrives anywhere else has them taken away.</item>
/// <item><b>Capture and score</b> (once a second): each <c>capture</c> zone is held by the team with more living fighters standing in it, and gives its holder
/// the war's <c>capture_score_per_second</c>. The scores are kept on the match, not here.</item>
/// <item><b>Death</b>: a dead fighter is put back at its base after <c>respawn_seconds</c> (the respawn itself is combat's: it is asked with the intent a
/// player's own respawn uses) and protected for <c>respawn_protection_seconds</c> by the war's status, which combat holds and lets go on request.</item>
/// <item><b>The end</b>: by score or by time (the calendar's wall time against the match's). The fighters inside are paid once, through the bag's transaction
/// with a number of the character's own, every fighter's team is taken away (nobody is an enemy any more), and <see cref="InstanceCompleted"/> starts the
/// instance's cleared grace.</item>
/// <item><b>Leaving</b>: a fighter the service wants out (it asked, or it is no longer in the guild) is sent to the map's exit; whoever leaves the instance,
/// however, gives its place up.</item>
/// </list>
/// It calls no other system (hard rule 7), draws no random number, and on an instance with no war and nobody to send it costs three comparisons a tick.
/// </summary>
public sealed class WarSystem : ITickSystem, Reload.IContentReloadable
{
    private const int AskEveryTicks = 2;   // a hold asked in tick N is done by combat in tick N + 1 and seen here in N + 1 or N + 2

    private readonly WarRoster _roster;
    private readonly IPlayerProgressionStore _progressions;
    private readonly IClock _clock;
    private readonly Dictionary<long, long> _respawnAt = new();        // dead fighters: the sim time their respawn is asked
    private readonly Dictionary<long, Protection> _protected = new();  // fighters under the respawn protection
    private readonly Dictionary<(long Fighter, long Token), Pending> _pending = new();   // reward transactions asked of the bag, by the fighter and its own number
    private readonly List<long> _scratch = new();
    private WarContent _content;
    private MapInstance? _instance;
    private WarMatch? _match;
    private bool _war, _ended;
    private long _nextSecondMs;

    /// <summary>Creates the system over the shared <paramref name="roster"/>; <paramref name="clock"/> is the server's monotonic clock, which times a way in.</summary>
    public WarSystem(WarRoster roster, WarContent content, IPlayerProgressionStore progressions, IClock clock)
    {
        _roster = roster ?? throw new ArgumentNullException(nameof(roster));
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _progressions = progressions ?? throw new ArgumentNullException(nameof(progressions));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <inheritdoc />
    public string Name => "war";

    /// <inheritdoc />
    public IReadOnlyCollection<Type> IntentTypes => [];

    /// <summary>The match this instance runs, once its first fighter has arrived (tests, status).</summary>
    public WarMatch? Match => _match;

    /// <summary>T-801: the new wars. A running match keeps the war it was made with.</summary>
    public void Reload(Reload.ServerContent next) => _content = next.Wars;

    /// <inheritdoc />
    public void Tick(TickContext context)
    {
        if (!ReferenceEquals(_instance, context.Instance)) Setup(context);
        if (_roster.AnyTravel) Send(context);
        if (!_war) return;
        if (_roster.AnyEviction) Evict(context);
        if (_match is not { } match) return;
        Respawns(context);
        Protections(context);
        if (_ended) return;
        if (match.Over)
        {
            End(context, match);   // the service ended it (its time was over while this instance had no wall time to see it)
            return;
        }
        var now = context.SimTimeMs;
        if (now < _nextSecondMs) return;
        _nextSecondMs = now + 1000;
        Capture(context, match);
        var timeOver = context.Calendar.Known && context.Calendar.UtcNowMs >= match.EndsAtUtcMs;
        if (WarRules.IsOver(match.First, match.Second, match.Spec.Def.ScoreToWin, timeOver, out var winner) && match.TryFinish(winner)) End(context, match);
    }

    private void Setup(TickContext context)
    {
        _instance = context.Instance;
        _war = _instance.Private is { Rules.ForWar: true };
        var events = _instance.Events;
        events.Subscribe<EntityEnteredMap>(OnEntered);
        events.Subscribe<WarpRejected>(OnWarpRejected);
        if (!_war) return;
        events.Subscribe<EntityLeftMap>(OnLeft);
        events.Subscribe<EntityDied>(OnDied);
        events.Subscribe<QuestItemsResolved>(OnResolved);
    }

    // ---- the way in --------------------------------------------------------------------------------------------------------------------------

    private void Send(TickContext context)
    {
        var instance = _instance!;
        var players = instance.Players;
        for (var i = 0; i < players.Count; i++)
        {
            var player = players[i];
            if (_roster.TravelOf(player.Id) is not { Sent: false } travel) continue;
            var reason = travel.Match.Over ? WarReasons.MatchOver
                : player.Dead ? WarReasons.Dead
                : player.InCombatUntilMs > context.SimTimeMs ? WarReasons.InCombat
                : player.IsVending ? WarReasons.StallOpen
                : player.Risk is { } risk && (risk.ModeId is not null || risk.Pouch.Count > 0) ? WarReasons.RiskOn
                : instance.Private is not null ? WarReasons.InInstance
                : null;
            if (reason is not null)
            {
                Refuse(player.Id, reason);
                continue;
            }
            travel.Sent = true;
            context.Warp(player.Id, travel.Match.Spec.MapId, travel.Match.Spec.BaseCell(travel.Team, travel.Slot));
        }
    }

    private void Refuse(EntityId fighter, string reason)
    {
        _roster.EndTravel(fighter);
        _roster.Note(new WarNote(fighter, WarNoteKind.Refused, reason));
    }

    /// <summary>The world did not take a fighter in (its instance cap, a fight that began in the tick between): the place is free again.</summary>
    private void OnWarpRejected(WarpRejected e)
    {
        if (_roster.TravelOf(e.Entity) is not { Sent: true } travel || !string.Equals(e.TargetMapId, travel.Match.Spec.MapId, StringComparison.Ordinal)) return;
        Refuse(e.Entity, string.Equals(e.Reason, InstanceReasons.InCombat, StringComparison.Ordinal) ? WarReasons.InCombat : WarReasons.Unavailable);
    }

    // ---- teams -------------------------------------------------------------------------------------------------------------------------------

    private void OnEntered(EntityEnteredMap e)
    {
        if (e.Kind != EntityKind.Player || !_instance!.TryGetEntity(e.Entity, out var player)) return;
        if (!_war)
        {
            // Anywhere but in a match nobody has a team, a base or a respawn delay: what a fighter carried out of one ends here.
            if (player.Team != WarTeams.None || player.RespawnOverride is not null || player.RespawnNotBeforeMs != 0) Disarm(player);
            return;
        }
        var match = _roster.MatchOf(player.Id);
        var team = match?.TeamOf(player.Id) ?? WarTeams.None;
        var lease = _instance.Private!;
        if (match is null || team == WarTeams.None || !string.Equals(lease.Owner, match.Owner, StringComparison.Ordinal))
        {
            // Nobody without a place of this match is let in by the world's admission; whoever stands here all the same goes to the exit.
            Disarm(player);
            _roster.Evict(player.Id);
            return;
        }
        _match ??= match;
        _roster.EndTravel(player.Id);
        if (e.Reason is MapChangeReason.Warp && player.Team == team) return;   // a respawn at the base, a knockback: it is where it was
        player.Team = match.Over ? WarTeams.None : team;
        var travel = match.Spec.Base(team);
        player.RespawnOverride = travel.Count > 0 ? Nearest(travel, player.Cell) : null;
        player.RespawnNotBeforeMs = 0;
        match.Fought(player.Id, team);
        Protect(player, match);
        _roster.Note(new WarNote(player.Id, WarNoteKind.Arrived));
    }

    private static GridCell Nearest(IReadOnlyList<GridCell> cells, GridCell from)
    {
        var best = cells[0];
        var bestDistance = int.MaxValue;
        for (var i = 0; i < cells.Count; i++)
        {
            var distance = GridDistance.Chebyshev(cells[i], from);
            if (distance >= bestDistance) continue;
            (best, bestDistance) = (cells[i], distance);
        }
        return best;
    }

    private static void Disarm(Entity player)
    {
        player.Team = WarTeams.None;
        player.RespawnOverride = null;
        player.RespawnNotBeforeMs = 0;
    }

    private void OnLeft(EntityLeftMap e)
    {
        // A same-map warp (a respawn at the base, a knockback) leaves and re-enters at once: only a fighter really gone gives its place up.
        if (e.Kind != EntityKind.Player || _instance!.TryGetEntity(e.Entity, out _)) return;
        _respawnAt.Remove(e.Entity.Value);
        _protected.Remove(e.Entity.Value);
        if (_roster.Release(e.Entity)) _roster.Note(new WarNote(e.Entity, WarNoteKind.Left));
    }

    private void Evict(TickContext context)
    {
        var players = _instance!.Players;
        var rules = _instance.Private!.Rules;
        for (var i = 0; i < players.Count; i++)
            if (_roster.TakeEviction(players[i].Id)) context.Warp(players[i].Id, rules.ExitMapId, rules.ExitCell);
    }

    // ---- capture and score -------------------------------------------------------------------------------------------------------------------

    private void Capture(TickContext context, WarMatch match)
    {
        var spec = match.Spec;
        var players = _instance!.Players;
        long first = 0, second = 0;
        for (var p = 0; p < spec.Points.Count; p++)
        {
            var area = spec.Points[p];
            int one = 0, two = 0;
            for (var i = 0; i < players.Count; i++)
            {
                var player = players[i];
                if (player.Dead || player.Team == WarTeams.None) continue;
                var cell = player.Cell;
                if (cell.X < area.X || cell.Y < area.Y || cell.X >= area.X + area.W || cell.Y >= area.Y + area.H) continue;
                if (player.Team == WarTeams.First) one++;
                else two++;
            }
            var holder = WarRules.Holder(one, two);
            var before = match.PointStates()[p].Holder;
            if (match.SetPoint(p, holder, one > 0 && two > 0) && before != holder) context.Publish(new WarPointChanged(match.Id, p + 1, holder));
            if (holder == WarTeams.First) first += spec.Def.CaptureScorePerSecond;
            else if (holder == WarTeams.Second) second += spec.Def.CaptureScorePerSecond;
        }
        match.Score(first, second);
    }

    // ---- death, respawn and protection -------------------------------------------------------------------------------------------------------

    private void OnDied(EntityDied e)
    {
        if (e.Kind != EntityKind.Player || _match is not { } match || !_instance!.TryGetEntity(e.Entity, out var player)) return;
        _protected.Remove(e.Entity.Value);   // the status ended with the death, like every status
        var at = _instance.TickNumber * TickRate.IntervalMs + Math.Max(0, match.Spec.Def.RespawnSeconds) * 1000L;
        player.RespawnNotBeforeMs = at;
        _respawnAt[e.Entity.Value] = at;
    }

    private void Respawns(TickContext context)
    {
        if (_respawnAt.Count == 0) return;
        _scratch.Clear();
        foreach (var (id, at) in _respawnAt)
            if (at <= context.SimTimeMs) _scratch.Add(id);
        foreach (var id in _scratch)
        {
            var entity = new EntityId(id);
            if (!_instance!.TryGetEntity(entity, out var player) || !player.Dead)
            {
                _respawnAt.Remove(id);
                if (_match is { Over: false } match && _instance.TryGetEntity(entity, out var back)) Protect(back, match);   // it is back at its base
                continue;
            }
            _instance.TryEnqueue(new Respawn(entity));   // combat's own respawn, at the fighter's base; asked again while it is still dead
        }
    }

    private void Protect(Entity player, WarMatch match)
    {
        var def = match.Spec.Def;
        if (def.RespawnProtectionSeconds <= 0 || string.IsNullOrEmpty(def.ProtectionStatusId) || player.Dead || match.Over) return;
        _protected[player.Id.Value] = new Protection(def.ProtectionStatusId!, _instance!.TickNumber * TickRate.IntervalMs + def.RespawnProtectionSeconds * 1000L);
    }

    private void Protections(TickContext context)
    {
        if (_protected.Count == 0) return;
        _scratch.Clear();
        foreach (var (id, protection) in _protected)
        {
            var entity = new EntityId(id);
            if (!_instance!.TryGetEntity(entity, out var player))
            {
                _scratch.Add(id);
                continue;
            }
            var held = player.Statuses is { IsEmpty: false } set && string.Equals(set.MapId, player.MapId, StringComparison.Ordinal) && set.Find(protection.StatusId) is { Held: true };
            if (context.SimTimeMs >= protection.UntilMs || _ended)
            {
                if (held) context.Publish(new Auras.AuraUncovered(entity, protection.StatusId));
                _scratch.Add(id);
            }
            else if (!held && !player.Dead && context.TickNumber % AskEveryTicks == 0)
            {
                context.Publish(new Effects.StatusHoldRequested(entity, protection.StatusId, 1));
            }
        }
        foreach (var id in _scratch) _protected.Remove(id);
    }

    // ---- the end -----------------------------------------------------------------------------------------------------------------------------

    private void End(TickContext context, WarMatch match)
    {
        _ended = true;
        var spec = match.Spec;
        var players = _instance!.Players;
        var present = new EntityId[players.Count];
        var percent = WarRules.RewardPercent(spec.Def.MinFighters, match.Turnout(WarTeams.First), match.Turnout(WarTeams.Second), spec.Def.LowTurnoutRewardPercent,
            match.Rematch, _content.Balance.RematchRewardPercent);
        for (var i = 0; i < players.Count; i++)
        {
            var player = players[i];
            present[i] = player.Id;
            var team = match.TeamOf(player.Id);
            player.Team = WarTeams.None;   // the fight is over: nobody is an enemy any more
            if (team != WarTeams.None) Pay(context, match, player, team, percent);
        }
        context.Publish(new WarMatchEnded(match.Id, spec.Id, match.Winner, match.First, match.Second, present));
        context.Publish(new InstanceCompleted(_instance.MapId));
    }

    /// <summary>
    /// One fighter's reward, once: the content's list for its outcome at <paramref name="percent"/>, as one transaction in the bag under a number of the
    /// character's own (the quests' turn-in path, which pays once however often it is asked). A bag that cannot take the items is paid the currency alone.
    /// </summary>
    private void Pay(TickContext context, WarMatch match, Entity player, int team, int percent)
    {
        var outcome = WarRules.OutcomeFor(team, match.Winner);
        var split = outcome == WarOutcomes.Win ? match.Spec.Winner : match.Spec.Loser;
        var currency = WarRules.Scale(split.Currency, percent);
        var items = new List<KeyValuePair<string, int>>();
        foreach (var (item, count) in split.Items)
            if (WarRules.Scale(count, percent) is > 0 and var scaled) items.Add(new KeyValuePair<string, int>(item, (int)scaled));
        var state = percent >= 100 ? WarRewardStates.Full : currency > 0 || items.Count > 0 ? WarRewardStates.Reduced : WarRewardStates.Withheld;
        if (split.Currency == 0 && split.Items.Count == 0) state = WarRewardStates.Full;   // the content pays nothing for this outcome: nothing was cut
        var who = player.CrafterId is { } character ? character.ToString("N") : player.Id.ToString();
        if (currency == 0 && items.Count == 0)
        {
            match.Paid(new WarPayout(player.Id, team, outcome, state, 0, []));
            context.Log.Info($"[war] reward: match {match.Id} character {who} team {team} {outcome}: nothing ({percent}%).");
            return;
        }
        if (!_progressions.TryGet(player.Id, out var progression))
        {
            // No number to pay under: the currency cannot fail, the items are not given.
            if (currency > 0) context.Publish(new Inventory.CurrencyRewardRequested(player.Id, currency));
            match.Paid(new WarPayout(player.Id, team, outcome, items.Count > 0 ? WarRewardStates.BagFull : state, currency, []));
            return;
        }
        var token = ++progression.TurnInSequence;
        _pending[(player.Id.Value, token)] = new Pending(match, player.Id, team, outcome, state, currency, items, who, percent);
        context.Publish(new QuestItemsRequested(player.Id, token, [], items.Select(i => new Dialogue.ItemQuantity(i.Key, i.Value)).ToList(), currency));
    }

    private void OnResolved(QuestItemsResolved e)
    {
        if (!_pending.Remove((e.Player.Value, e.Token), out var pending)) return;
        if (e.Reason is null)
        {
            pending.Match.Paid(new WarPayout(pending.Fighter, pending.Team, pending.Outcome, pending.State, pending.Currency, pending.Items));
            _instance!.Log.Info($"[war] reward: match {pending.Match.Id} character {pending.Who} team {pending.Team} {pending.Outcome}: currency {pending.Currency}, items {pending.Items.Sum(i => i.Value)} ({pending.Percent}%).");
            return;
        }
        // The bag could not take the items (full, too heavy): nothing changed, and the currency alone is paid.
        if (pending.Currency > 0) _instance!.Events.Publish(new Inventory.CurrencyRewardRequested(pending.Fighter, pending.Currency));
        pending.Match.Paid(new WarPayout(pending.Fighter, pending.Team, pending.Outcome, WarRewardStates.BagFull, pending.Currency, []));
        _instance!.Log.Info($"[war] reward: match {pending.Match.Id} character {pending.Who} team {pending.Team} {pending.Outcome}: currency {pending.Currency}, items 0, bag full ({pending.Percent}%).");
    }

    private readonly record struct Protection(string StatusId, long UntilMs);

    private sealed record Pending(WarMatch Match, EntityId Fighter, int Team, string Outcome, string State, long Currency, List<KeyValuePair<string, int>> Items, string Who, int Percent);
}
