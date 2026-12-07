using Game.Content.Registry;
using Game.Server.Events;
using Game.Server.World.Combat;
using Game.Server.World.Dialogue;
using Game.Server.World.Inventory;
using Game.Server.World.Quests;
using Game.Shared.Definitions;
using Game.Shared.Items;
using Game.Shared.Progression;
using Game.Shared.Protocol;
using Game.Shared.Quests;
using Game.Shared.Tracks;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World.Tracks;

/// <summary>
/// A player asks to claim the milestone at <c>Points</c> of the daily track <c>TrackId</c> for today, or, with <c>Voucher</c>, to use a catch-up voucher on the
/// track's missed day (<c>track_claim</c>, T-1016).
/// </summary>
public sealed record ClaimTrack(EntityId Entity, string TrackId, int Points, bool Voucher) : IIntent;

/// <summary>
/// <c>TrackChanged</c> (T-1016): <c>Player</c>'s daily tracks changed (an entry done, a milestone claimed, a voucher granted or used, a new day);
/// <c>Message</c> is everything its owner is shown, as it stands now.
/// </summary>
public sealed record TrackChanged(EntityId Player, TrackMessage Message) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.TrackChanged;
}

/// <summary><c>TrackRefused</c> (T-1016): <c>Player</c>'s claim or voucher on <c>TrackId</c> was refused for a <see cref="TrackReasons"/> term; nothing changed.</summary>
public sealed record TrackRefused(EntityId Player, string TrackId, string Reason) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.TrackRefused;
}

/// <summary>The daily tracks as the tick reads them (T-1016). Immutable, so shared by every instance.</summary>
public sealed class TrackContent
{
    /// <summary>Creates the content. Throws for a definition <see cref="TrackRules.Problems"/> reports.</summary>
    public TrackContent(IEnumerable<TrackDef> tracks)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        Rules = new TrackRules(tracks);
        foreach (var track in Rules.All)
            foreach (var problem in TrackRules.Problems(track))
                throw new ArgumentException($"{track.Id} {problem.Path}: {problem.Message}", nameof(tracks));
    }

    /// <summary>The loaded database's tracks.</summary>
    public static TrackContent From(ContentDatabase content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return new TrackContent(content.Tracks.All);
    }

    /// <summary>The rules over every track (they keep no state of their own).</summary>
    public TrackRules Rules { get; }
}

/// <summary>
/// What one instance can say about a player's daily tracks (T-1016): set by the instance's <see cref="TrackSystem"/>, read by the gateway on this instance's tick
/// for the <c>track</c> message of a fresh view. Without that system in the pipeline there is nothing to say.
/// </summary>
public sealed class InstanceTracks
{
    internal Func<EntityId, TrackMessage?>? Source { get; set; }

    /// <summary>The player's <c>track</c> message as it stands, or null when the content has no track or the player no progression.</summary>
    public TrackMessage? MessageFor(EntityId player) => Source?.Invoke(player);
}

/// <summary>
/// Daily tracks (T-1016, ARCHITECTURE §6.14): a checklist of daily quests worth points, milestones that pay once a day, and vouchers for a missed day. Driven
/// by the event bus only (hard rule 7): it hears the quest system's <see cref="QuestCompleted"/> and <see cref="DailyQuestsReset"/>, asks the inventory to pay a
/// claim with the quests' own turn-in request (<see cref="QuestItemsRequested"/> / <see cref="QuestItemsResolved"/>) and leaves the other rewards to the
/// progression host (<see cref="QuestRewardsRequested"/>). Owns <see cref="ClaimTrack"/>. Runs right after the quest system. The rules are pure,
/// <see cref="TrackRules"/>.
/// </summary>
/// <remarks>
/// <para><b>State</b> is in the shared progression store (<see cref="ProgressionState.Tracks"/>; saved with the character), changed only on the tick thread of the
/// instance that holds the player.</para>
/// <para><b>The day</b> is the quest system's: a track follows <see cref="ProgressionState.DailyQuestDay"/>, so a daily quest's completed mark and its points are
/// always of the same game day. The week of that day (the calendar's) grants the vouchers.</para>
/// <para><b>A claim is paid exactly once (hard rule 10).</b> A claim with items or currency takes a turn-in number (<see cref="ProgressionState.TurnInSequence"/>)
/// and is <i>pending</i> until the bag has paid it; the bag keeps the number in the step that pays (<c>InventoryState.SettledTurnIns</c>). The milestone is marked
/// when the answer comes, or, when the answer was lost (a warp, a save and a crash in between), on the next arrival: paid means claimed, not paid means never asked.
/// While a claim is pending another one is refused (<c>busy</c>) and the day does not roll. EXP and the other rewards are owed in the progression
/// (<see cref="ProgressionState.OwedRewards"/>) from the step that marks the claim. A bag without room refuses the whole claim and nothing changed.</para>
/// </remarks>
public sealed class TrackSystem : ITickSystem, Reload.IContentReloadable
{
    private static readonly IReadOnlyCollection<Type> Owned = [typeof(ClaimTrack)];
    private const int AnswerTicks = 4;   // the inventory answers within two; only an instance without one (tests) never does

    private TrackRules _rules;
    private readonly IPlayerProgressionStore _progressions;
    private readonly IInventoryStore? _inventories;
    private readonly SortedSet<long> _changed = new();
    private readonly SortedSet<long> _waiting = new();   // players with a pending claim asked on this instance
    private readonly List<long> _settled = new();
    private List<IGameEvent> _events = new();
    private List<IGameEvent> _handling = new();
    private MapInstance? _instance;
    private TickContext? _context;

    /// <summary>
    /// Creates the track system for one instance. <paramref name="progressions"/> is shared by every instance (track state lives there);
    /// <paramref name="inventories"/> is read (never changed) to see whether the bag has paid a pending claim.
    /// </summary>
    public TrackSystem(TrackContent content, IPlayerProgressionStore progressions, IInventoryStore? inventories = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        _rules = content.Rules;
        _progressions = progressions ?? throw new ArgumentNullException(nameof(progressions));
        _inventories = inventories;
    }

    /// <summary>T-801: the reloaded tracks. A character's standing is kept by track id; points already earned stay as they are.</summary>
    public void Reload(Reload.ServerContent next) => _rules = next.Tracks.Rules;

    /// <inheritdoc />
    public string Name => "tracks";

    /// <inheritdoc />
    public IReadOnlyCollection<Type> IntentTypes => Owned;

    /// <summary>The rules this system runs.</summary>
    public TrackRules Rules => _rules;

    /// <inheritdoc />
    public void Tick(TickContext context)
    {
        _context = context;
        if (!ReferenceEquals(_instance, context.Instance)) Setup(context);

        var intents = context.Intents;
        for (var i = 0; i < intents.Count; i++)
            if (intents[i] is ClaimTrack claim) Claim(claim);

        if (_events.Count > 0)
        {
            (_events, _handling) = (_handling, _events);
            for (var i = 0; i < _handling.Count; i++) Handle(_handling[i]);
            _handling.Clear();
        }
        if (_waiting.Count > 0) CheckWaiting();

        if (_changed.Count == 0) return;
        foreach (var value in _changed)
            if (MessageFor(new EntityId(value)) is { } message) context.Publish(new TrackChanged(new EntityId(value), message));
        _changed.Clear();
    }

    private void Setup(TickContext context)
    {
        _instance = context.Instance;
        _instance.TrackState.Source = MessageFor;
        var events = _instance.Events;
        events.Subscribe<DailyQuestsReset>(e => Hear(e));
        events.Subscribe<QuestCompleted>(e => Hear(e));
        events.Subscribe<QuestItemsResolved>(e => Hear(e));
        events.Subscribe<EntityEnteredMap>(e =>
        {
            if (e.Kind == EntityKind.Player) Hear(e);
        });
        events.Subscribe<EntityLeftMap>(e =>
        {
            if (e.Kind != EntityKind.Player || _instance!.TryGetEntity(e.Entity, out _)) return;   // a same-map warp comes straight back
            _changed.Remove(e.Entity.Value);
            _waiting.Remove(e.Entity.Value);
        });
    }

    private void Hear(IGameEvent e)
    {
        if (_rules.All.Count > 0) _events.Add(e);
    }

    // ---- events -------------------------------------------------------------------------------------------------------------------------

    private void Handle(IGameEvent e)
    {
        switch (e)
        {
            case EntityEnteredMap entered: Arrived(entered.Entity); break;
            case DailyQuestsReset reset:
                if (TryPlayer(reset.Player, out var state) && !Sync(reset.Player, state)) _events.Add(e);   // a claim is being paid: the day waits for it
                break;
            case QuestCompleted completed:
                if (!TryPlayer(completed.Player, out state)) break;
                if (!Sync(completed.Player, state))
                {
                    _events.Add(e);
                    break;
                }
                foreach (var def in _rules.All)
                    if (_rules.Credit(TrackRules.Of(state, def), def, completed.QuestId)) _changed.Add(completed.Player.Value);
                break;
            case QuestItemsResolved resolved: Resolved(resolved); break;
        }
    }

    /// <summary>The player's progression, when the player is on this instance.</summary>
    private bool TryPlayer(EntityId id, out ProgressionState state)
    {
        state = null!;
        return _instance!.TryGetEntity(id, out var player) && player.Kind == EntityKind.Player && _progressions.TryGet(id, out state);
    }

    /// <summary>
    /// Brings every track of the character to the game day of its daily quests (and that day's week). False when a track could not follow yet because a claim of
    /// it is being paid: whoever asked tries again next tick. A character whose daily quests never saw a day (no calendar) keeps its tracks as they are.
    /// </summary>
    private bool Sync(EntityId id, ProgressionState state)
    {
        var day = state.DailyQuestDay;
        if (day == 0) return true;
        var calendar = _context!.Calendar;
        var done = true;
        foreach (var def in _rules.All)
        {
            var progress = TrackRules.Of(state, def);
            if (progress.Day == day) continue;
            if (progress.Pending is not null)
            {
                done = false;
                continue;
            }
            if (!calendar.Known) continue;   // this instance has not seen the time yet: the track follows at the next event or arrival
            if (_rules.Roll(progress, def, day, calendar.Calendar.WeekOf(day))) _changed.Add(id.Value);
        }
        return done;
    }

    /// <summary>
    /// A player arrived (join, warp, load). A claim its bag has paid, but whose answer was lost on the way, is marked now; one that was never paid is forgotten
    /// (nothing was given). Then the tracks follow the day.
    /// </summary>
    private void Arrived(EntityId id)
    {
        if (!TryPlayer(id, out var state)) return;
        foreach (var def in _rules.All)
        {
            if (!state.Tracks.TryGetValue(def.Id, out var progress) || progress.Pending is not { } pending) continue;
            if (IsPaid(id, pending.Token)) Finish(id, state, progress, def, pending.Voucher, pending.Points, null);
            else if (_waiting.Contains(id.Value)) continue;   // asked here a moment ago (a same-map warp): the bag's answer is still on its way
            else progress.Pending = null;                     // asked on a map it has left, where its bag is no longer: never paid
            _changed.Add(id.Value);
        }
        Sync(id, state);
    }

    private bool IsPaid(EntityId id, long token) => _inventories is not null && _inventories.TryGet(id, out var bag) && bag.SettledTurnIns.Contains(token);

    // ---- claiming -----------------------------------------------------------------------------------------------------------------------

    private void Claim(ClaimTrack claim)
    {
        var id = claim.Entity;
        if (!TryPlayer(id, out var state)) return;
        if (!_rules.TryGet(claim.TrackId, out var def))
        {
            Refuse(id, claim.TrackId ?? string.Empty, TrackReasons.UnknownTrack);
            return;
        }
        if (!Sync(id, state))
        {
            Refuse(id, def.Id, TrackReasons.Busy);
            return;
        }
        var progress = TrackRules.Of(state, def);
        var reason = claim.Voucher ? _rules.CheckVoucher(progress, def) : _rules.CheckClaim(progress, def, claim.Points);
        if (reason is not null)
        {
            Refuse(id, def.Id, reason);
            return;
        }
        var points = claim.Voucher ? 0 : claim.Points;
        var rewards = claim.Voucher ? _rules.VoucherRewards(progress, def) : _rules.ClaimRewards(def, points);
        if (rewards.Items.Count == 0 && rewards.Currency == 0)
        {
            Finish(id, state, progress, def, claim.Voucher, points, rewards);   // nothing for the bag: nothing can refuse it
            return;
        }
        // One transaction in the bag, under a number of its own: paid once however often it is asked, and found again after a warp or a load.
        progress.Pending = new TrackPending(++state.TurnInSequence, claim.Voucher, points) { AskedAt = _context!.TickNumber };
        _waiting.Add(id.Value);
        _context.Publish(new QuestItemsRequested(id, progress.Pending.Token, [], rewards.Items.Select(p => new ItemQuantity(p.Key, p.Value)).ToList(), rewards.Currency));
    }

    private void Resolved(QuestItemsResolved e)
    {
        if (!TryPlayer(e.Player, out var state)) return;
        foreach (var def in _rules.All)
        {
            if (!state.Tracks.TryGetValue(def.Id, out var progress) || progress.Pending is not { } pending || pending.Token != e.Token) continue;
            if (e.Reason is null)
            {
                Finish(e.Player, state, progress, def, pending.Voucher, pending.Points, null);
                return;
            }
            progress.Pending = null;   // the bag refused: nothing changed, and the player may ask again
            Refuse(e.Player, def.Id, e.Reason == QuestReasons.TooHeavy ? TrackReasons.TooHeavy : TrackReasons.InventoryFull);
            return;
        }
    }

    /// <summary>
    /// The claim's items and currency are in the bag (or it had none): the milestone is claimed, or the voucher spent and the missed day made up for, and the
    /// rewards the bag does not hold are owed to the progression host from this step on.
    /// </summary>
    private void Finish(EntityId id, ProgressionState state, TrackProgress progress, TrackDef def, bool voucher, int points, QuestRewardSplit? rewards)
    {
        rewards ??= voucher ? _rules.VoucherRewards(progress, def) : _rules.ClaimRewards(def, points);   // before the missed day is forgotten
        _rules.Settle(progress, voucher, points);
        if (rewards.BaseExp > 0 || rewards.JobExp > 0 || rewards.StatPoints > 0 || rewards.SkillPoints > 0 || rewards.UnlockJobs.Count > 0 || rewards.Outfits.Count > 0)
        {
            // A milestone's rewards are what the content says: the live events' bonuses (§6.13) are for kills and quests, not for the chests.
            state.OwedRewards.Add(new OwedQuestRewards(def.Id, rewards.BaseExp, rewards.JobExp, rewards.StatPoints, rewards.SkillPoints, rewards.UnlockJobs.ToArray(), [],
                rewards.Outfits.Count > 0 ? rewards.Outfits.ToArray() : null));
            _context!.Publish(new QuestRewardsRequested(id, def.Id));
        }
        _changed.Add(id.Value);
    }

    /// <summary>Pending claims asked here: one whose answer was lost is settled from the bag; one nobody answers (a pipeline without an inventory) is forgotten.</summary>
    private void CheckWaiting()
    {
        foreach (var value in _waiting)
        {
            var id = new EntityId(value);
            var open = false;
            if (TryPlayer(id, out var state))
                foreach (var def in _rules.All)
                {
                    if (!state.Tracks.TryGetValue(def.Id, out var progress) || progress.Pending is not { } pending) continue;
                    if (_context!.TickNumber - pending.AskedAt < AnswerTicks) open = true;
                    else if (IsPaid(id, pending.Token)) Finish(id, state, progress, def, pending.Voucher, pending.Points, null);
                    else
                    {
                        progress.Pending = null;
                        _changed.Add(value);
                    }
                }
            if (!open) _settled.Add(value);
        }
        foreach (var value in _settled) _waiting.Remove(value);
        _settled.Clear();
    }

    private void Refuse(EntityId id, string trackId, string reason) => _context!.Publish(new TrackRefused(id, trackId, reason));

    // ---- what the owner sees ------------------------------------------------------------------------------------------------------------

    /// <summary>The player's <c>track</c> message as it stands: every track of the content, with an empty standing for one the character has not met.</summary>
    private TrackMessage? MessageFor(EntityId player)
    {
        if (_rules.All.Count == 0 || _instance is null || !_progressions.TryGet(player, out var state)) return null;
        var calendar = _instance.Calendar;
        long? resetsAt = calendar.Known ? calendar.Calendar.NextDailyReset(calendar.UtcNowMs) : null;
        var records = new TrackRecord[_rules.All.Count];
        for (var i = 0; i < records.Length; i++)
        {
            var def = _rules.All[i];
            records[i] = _rules.Record(state.Tracks.TryGetValue(def.Id, out var progress) ? progress : new TrackProgress(def.Id), def, resetsAt);
        }
        return new TrackMessage(records, calendar.Known ? calendar.UtcNowMs : 0);
    }
}
