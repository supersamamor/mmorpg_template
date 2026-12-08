using Game.Server.World.Combat;
using Game.Server.World.Instances;
using Game.Shared.Progression;
using Game.Shared.Time;
using Game.Shared.Vocabulary;

namespace Game.Server.World.DungeonQueue;

/// <summary>
/// The dungeon queue's part of each map instance's tick (T-1021, ARCHITECTURE §5.3.2). Who is queued, who is matched and who confirmed is decided off the tick,
/// by the queue service; this system does what needs the world, through the shared <see cref="QueueRoster"/>:
/// <list type="bullet">
/// <item><b>Profiles</b>: for each of its players the service asks about, the job's role, the base level, whether this is a private instance and the dungeons
/// the player is locked out of today (the instance policy's rule, with this instance's calendar).</item>
/// <item><b>The way in</b>: a confirmed member is warped to the dungeon's arrival cell as soon as it is alive and out of combat: once, through the world's
/// admission like any warp (T-1020), which finds the party's instance or makes it. With the short-role bonus it is given the <see cref="RunBonus"/> then. When
/// the time to enter is over, a member not yet sent is not sent any more, and a bonus that was never carried inside is taken back.</item>
/// <item><b>The bonus's run</b>: it hears arrivals. A carrier that arrives in a private instance of the bonus's map has it bound to that instance; one that
/// arrives anywhere else afterwards loses it: the bonus is for that run only.</item>
/// <item><b>Job changes</b>: a place in the queue and the bonus belong to a role: a queued player that changes job is reported (the service takes it out),
/// and a bonus it carries or is about to carry is gone.</item>
/// <item><b>Walking in</b>: a queued player that arrives in a private instance is reported (the service takes it out).</item>
/// </list>
/// It calls no other system (hard rule 7), draws no random number, and a tick with nothing asked and nobody to send costs two comparisons.
/// </summary>
public sealed class QueueSystem : ITickSystem, Reload.IContentReloadable
{
    private readonly QueueRoster _roster;
    private readonly IPlayerProgressionStore _progressions;
    private readonly InstanceContent _maps;
    private readonly IInstancePolicy? _policy;
    private readonly IClock _clock;
    private QueueContent _content;
    private MapInstance? _instance;

    /// <summary>Creates the system over the shared <paramref name="roster"/>; <paramref name="clock"/> is the server's monotonic clock, which times the way in.</summary>
    public QueueSystem(QueueRoster roster, QueueContent content, IPlayerProgressionStore progressions, IClock clock, InstanceContent? maps = null, IInstancePolicy? policy = null)
    {
        _roster = roster ?? throw new ArgumentNullException(nameof(roster));
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _progressions = progressions ?? throw new ArgumentNullException(nameof(progressions));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _maps = maps ?? InstanceContent.None;
        _policy = policy;
    }

    /// <inheritdoc />
    public string Name => "dungeon_queue";

    /// <inheritdoc />
    public IReadOnlyCollection<Type> IntentTypes => [];

    /// <summary>T-801: the new queue content (the queue service outside the tick keeps its own until a restart, as the party service does).</summary>
    public void Reload(Reload.ServerContent next) => _content = next.Queue;

    /// <inheritdoc />
    public void Tick(TickContext context)
    {
        if (!ReferenceEquals(_instance, context.Instance))
        {
            _instance = context.Instance;
            _instance.Events.Subscribe<EntityEnteredMap>(OnEntered);
            _instance.Events.Subscribe<PlayerProgressed>(OnProgressed);
        }
        if (_roster.AnyAsked) Answer(context);
        if (_roster.AnyTravel) Send(context);
    }

    private void Answer(TickContext context)
    {
        var instance = _instance!;
        var players = instance.Players;
        for (var i = 0; i < players.Count; i++)
        {
            var player = players[i];
            if (!_roster.TakeAsk(player.Id)) continue;
            _progressions.TryGet(player.Id, out var state);
            List<string>? locked = null;
            if (_policy is not null)
                foreach (var dungeon in _content.Dungeons)
                    if (_maps.TryGet(dungeon.MapId, out var rules) && _policy.LockedOut(player, rules, context.Calendar)) (locked ??= new List<string>()).Add(dungeon.MapId);
            _roster.Report(new QueueProfile(player.Id, _content.RoleOf(state?.JobId), state?.BaseLevel ?? 1, instance.Private is not null, (IReadOnlyList<string>?)locked ?? []));
        }
    }

    private void Send(TickContext context)
    {
        var instance = _instance!;
        var players = instance.Players;
        var now = _clock.NowMilliseconds;
        for (var i = 0; i < players.Count; i++)
        {
            var player = players[i];
            if (_roster.TravelOf(player.Id) is not { } travel) continue;
            if (instance.Private is { } here && string.Equals(here.Rules.MapId, travel.MapId, StringComparison.Ordinal))
            {
                _roster.EndTravel(player.Id);   // it is inside (sent, or it walked in)
                continue;
            }
            if (travel.ExpiresAtMs <= now)
            {
                _roster.EndTravel(player.Id);
                if (player.RunBonus is { Bound: false })
                {
                    player.RunBonus = null;
                    _roster.Note(player.Id, QueueNotices.BonusLost);
                }
                else if (!travel.Sent) _roster.Note(player.Id, travel.Bonus ? QueueNotices.BonusLost : QueueNotices.NotEntered);
                continue;
            }
            if (travel.Sent || player.Dead || player.InCombatUntilMs > context.SimTimeMs) continue;
            if (!_content.TryGet(travel.MapId, out var dungeon))
            {
                _roster.EndTravel(player.Id);   // the queue went with a reload
                continue;
            }
            travel.Sent = true;
            if (travel.Bonus) player.RunBonus = _content.NewBonus(travel.MapId);
            context.Warp(player.Id, dungeon.MapId, dungeon.Arrival);
        }
    }

    private void OnEntered(EntityEnteredMap e)
    {
        if (e.Kind != EntityKind.Player || !_instance!.TryGetEntity(e.Entity, out var player)) return;
        var lease = _instance.Private;
        if (lease is not null && _roster.IsQueued(player.Id)) _roster.Note(player.Id, QueueNotices.InInstance);
        if (player.RunBonus is not { } bonus) return;
        if (!bonus.Bound)
        {
            if (lease is null || !string.Equals(lease.Rules.MapId, bonus.MapId, StringComparison.Ordinal)) return;   // still on its way
            bonus.Lease = lease;
            _roster.Note(player.Id, QueueNotices.BonusOn);
        }
        else if (!bonus.HoldsOn(_instance))
        {
            player.RunBonus = null;   // the run is over for it
            _roster.Note(player.Id, QueueNotices.BonusOff);
        }
    }

    private void OnProgressed(PlayerProgressed e)
    {
        if (e.Change is not JobChanged) return;
        if (_roster.IsQueued(e.Player)) _roster.Note(e.Player, QueueNotices.JobChanged);
        var lost = false;
        if (_roster.TravelOf(e.Player) is { Bonus: true } travel)
        {
            travel.Bonus = false;
            lost = true;
        }
        if (_instance!.TryGetEntity(e.Player, out var player) && player.RunBonus is not null)
        {
            player.RunBonus = null;
            lost = true;
        }
        if (lost) _roster.Note(e.Player, QueueNotices.BonusLost);
    }
}
