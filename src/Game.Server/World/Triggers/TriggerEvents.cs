using Game.Server.Events;
using Game.Shared.Vocabulary;

namespace Game.Server.World.Triggers;

/// <summary>
/// <c>TriggerFired</c> (T-1006): the trigger system decided that the trigger number <c>Index</c> of <c>SourceId</c> (a passive skill, or with
/// <c>FromStatus</c> a status) fires for <c>Owner</c>: its event came, its chance and internal cooldown let it and the caps had room. Combat runs
/// its effects on its next tick, at <c>Level</c>, with <c>Other</c> as the event's other party (null when it had none) and the event's numbers as
/// the formula variables <c>event_amount</c> and <c>event_sp_cost</c>. Server-side only (hard rule 11).
/// </summary>
public sealed record TriggerFired(EntityId Owner, string SourceId, bool FromStatus, int Index, int Level, EntityId? Other, int EventAmount, int EventSpCost)
    : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.TriggerFired;
}

/// <summary>
/// <c>TriggerRunStarted</c> (T-1006): combat starts running the effects of trigger <c>Index</c> of <c>SourceId</c> for <c>Owner</c>. Every event
/// raised from here to the matching <see cref="TriggerRunEnded"/> is the doing of those effects: the trigger system fires nothing for them, which
/// is the depth rule (effects run by a trigger never fire triggers).
/// </summary>
public sealed record TriggerRunStarted(EntityId Owner, string SourceId, int Index) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.TriggerRunStarted;
}

/// <summary><c>TriggerRunEnded</c> (T-1006): the effects announced by the last <see cref="TriggerRunStarted"/> have run.</summary>
public sealed record TriggerRunEnded(EntityId Owner, string SourceId, int Index) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.TriggerRunEnded;
}

/// <summary>
/// The triggers a player has from its learned passive skills (T-1006), on <see cref="Entity.Triggers"/>: kept by the trigger system, null when
/// the player has none, so an entity without triggers costs one null check per event. Immutable: a change makes a new one. In firing order
/// (skill id, then the skill's list order).
/// </summary>
public sealed class EntityTriggers
{
    internal EntityTriggers(Game.Shared.Effects.CompiledTrigger[] triggers, int[] levels)
    {
        Triggers = triggers;
        Levels = levels;
        var events = 0;
        foreach (var trigger in triggers) events |= 1 << (int)trigger.On;
        Events = events;
    }

    /// <summary>The triggers, by skill id (ordinal), then by their place in the skill's list.</summary>
    public IReadOnlyList<Game.Shared.Effects.CompiledTrigger> Triggers { get; }

    /// <summary>The learned level of each trigger's skill.</summary>
    public IReadOnlyList<int> Levels { get; }

    /// <summary>One bit per <see cref="Game.Shared.Effects.TriggerOn"/> some trigger listens to.</summary>
    public int Events { get; }
}
