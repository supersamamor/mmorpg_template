using Game.Server.World.Combat;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World.Instances;

/// <summary>
/// The life of a private instance (T-1020, ARCHITECTURE §5.3.1), on its own tick. On a shared map it does nothing (one comparison a tick). On a private one:
/// <list type="bullet">
/// <item><b>Cleared</b>: it hears <see cref="EntityDied"/>; when every monster of the map's <c>clear_monster_ids</c> has died here at least once it raises
/// <see cref="DungeonCleared"/> for the players inside (the quest system counts their <c>clear_dungeon</c> objectives) and, with <c>lockout: daily</c>, writes the
/// game day into each one's <c>DungeonClears</c>. T-1021: with a <c>clear_reward</c> each player inside is paid its currency then (<see cref="Inventory.CurrencyRewardRequested"/>).</item>
/// <item><b>Closing</b>: when the lifetime is over, when it has been cleared for the cleared grace, or when nobody has been inside (or on the way in) for the empty
/// grace, it asks the world to take nobody in any more, raises <see cref="InstanceClosing"/> and warps every player to the exit. Once nobody is left the world
/// drops the instance and its tick thread ends.</item>
/// </list>
/// It draws no random number.
/// </summary>
public sealed class InstanceSystem : ITickSystem
{
    private readonly IPlayerProgressionStore _progressions;
    private readonly List<string> _died = new();
    private readonly HashSet<string> _dead = new(StringComparer.Ordinal);
    private MapInstance? _instance;
    private long _emptySince = -1;
    private bool _completed;   // T-1026: InstanceCompleted was heard

    /// <summary>Creates the system; <paramref name="progressions"/> is where a clear's game day is written.</summary>
    public InstanceSystem(IPlayerProgressionStore progressions) => _progressions = progressions ?? throw new ArgumentNullException(nameof(progressions));

    /// <inheritdoc />
    public string Name => "instances";

    /// <inheritdoc />
    public IReadOnlyCollection<Type> IntentTypes => [];

    /// <inheritdoc />
    public void Tick(TickContext context)
    {
        var instance = context.Instance;
        if (instance.Private is not { } lease) return;
        if (_instance is null)
        {
            _instance = instance;
            instance.Events.Subscribe<EntityDied>(e =>
            {
                if (e.Kind == EntityKind.Monster && e.DefinitionId is { } id) _died.Add(id);
            });
            instance.Events.Subscribe<InstanceCompleted>(_ => _completed = true);
        }
        if (lease.Closing)
        {
            // Whoever is still here (it arrived in the tick the instance closed, or its warp out was refused) is sent out again; then the world lets go.
            var left = instance.Players;
            for (var i = 0; i < left.Count; i++) context.Warp(left[i].Id, lease.Rules.ExitMapId, lease.Rules.ExitCell);
            if (left.Count == 0) instance.World.Drop(instance);
            return;
        }

        var rules = lease.Rules;
        // T-1026: something other than a clear finished the instance (a war's match ended): the cleared grace runs from here.
        if (_completed && lease.ClearedAtTick < 0) lease.ClearedAtTick = context.TickNumber;
        if (_died.Count > 0)
        {
            if (lease.ClearedAtTick < 0 && rules.ClearMonsterIds.Count > 0)
            {
                for (var i = 0; i < _died.Count; i++) _dead.Add(_died[i]);
                var all = true;
                for (var i = 0; i < rules.ClearMonsterIds.Count && all; i++) all = _dead.Contains(rules.ClearMonsterIds[i]);
                if (all) Clear(context, lease);
            }
            _died.Clear();
        }

        var tick = context.TickNumber;
        if (tick - lease.OpenedAtTick >= rules.LifetimeTicks)
        {
            Close(context, lease, InstanceCloseReasons.Expired);
            return;
        }
        if (lease.ClearedAtTick >= 0 && tick - lease.ClearedAtTick >= rules.ClearedGraceTicks)
        {
            Close(context, lease, InstanceCloseReasons.Cleared);
            return;
        }
        if (instance.Players.Count > 0)
        {
            _emptySince = -1;
            return;
        }
        if (_emptySince < 0) _emptySince = tick;
        if (tick - _emptySince >= rules.EmptyGraceTicks) Close(context, lease, InstanceCloseReasons.Empty);
    }

    private void Clear(TickContext context, PrivateInstance lease)
    {
        lease.ClearedAtTick = context.TickNumber;
        var players = context.Instance.Players;
        var present = new EntityId[players.Count];
        for (var i = 0; i < players.Count; i++)
        {
            present[i] = players[i].Id;
            if (lease.Rules.DailyLockout && context.Calendar.Known && _progressions.TryGet(players[i].Id, out var state))
                state.DungeonClears[lease.Rules.MapId] = context.Calendar.GameDay;
        }
        context.Publish(new DungeonCleared(lease.Rules.MapId, present) { Mode = lease.Rules.Mode });
        // T-1021: the clear reward, to each player inside, with the currency bonuses that hold for that player now (the live events', and the short-role
        // bonus of a player who carries it on this run). The inventory, which alone keeps the bags, adds it.
        if (lease.Rules.ClearCurrency <= 0) return;
        for (var i = 0; i < players.Count; i++)
        {
            var percent = DungeonQueue.RunBonus.Total(players[i], context.Instance, BonusKinds.Currency, context.Bonuses.Currency);
            context.Publish(new Inventory.CurrencyRewardRequested(players[i].Id, Game.Shared.LiveEvents.LiveEventRules.Apply(lease.Rules.ClearCurrency, percent)));
        }
    }

    private static void Close(TickContext context, PrivateInstance lease, string reason)
    {
        // An instance someone is on the way into is not closed for being empty: the world says no, and the next tick asks again.
        if (!context.Instance.World.BeginClose(context.Instance, onlyIfEmpty: reason == InstanceCloseReasons.Empty)) return;
        lease.CloseReason = reason;
        var players = context.Instance.Players;
        var sent = new EntityId[players.Count];
        for (var i = 0; i < players.Count; i++)
        {
            sent[i] = players[i].Id;
            context.Warp(players[i].Id, lease.Rules.ExitMapId, lease.Rules.ExitCell);
        }
        context.Publish(new InstanceClosing(lease.Rules.MapId, reason, sent));
    }
}
