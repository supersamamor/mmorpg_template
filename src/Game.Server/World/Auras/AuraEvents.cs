using Game.Server.Events;
using Game.Shared.Vocabulary;

namespace Game.Server.World.Auras;

/// <summary>
/// <c>AuraCovered</c> (T-1007): the aura system decided that an aura of <c>Bearer</c> covers <c>Target</c> with the status <c>StatusId</c> at
/// <c>Level</c>, and the target does not have it held by that bearer at that level yet. Combat holds the status on its next tick (a new one
/// starts; one held by another bearer or at another level is taken over). Server-side only (hard rule 11).
/// </summary>
public sealed record AuraCovered(EntityId Bearer, EntityId Target, string StatusId, int Level) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.AuraCovered;
}

/// <summary>
/// <c>AuraUncovered</c> (T-1007): no aura covers <c>Target</c> with the status <c>StatusId</c> any more; combat ends it on its next tick
/// (<c>StatusRemoved</c> with the reason <c>aura_ended</c>).
/// </summary>
public sealed record AuraUncovered(EntityId Target, string StatusId) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.AuraUncovered;
}

/// <summary>
/// The auras a player has from its learned passive skills (T-1007), on <see cref="Entity.Auras"/>: kept by the aura system, null when the
/// player has none, so an entity without auras costs nothing. Immutable: a change makes a new one. In working order (skill id, then the
/// skill's list order).
/// </summary>
public sealed class EntityAuras
{
    internal EntityAuras(Game.Shared.Effects.CompiledAura[] auras, int[] levels)
    {
        Auras = auras;
        Levels = levels;
    }

    /// <summary>The auras, by skill id (ordinal), then by their place in the skill's list.</summary>
    public IReadOnlyList<Game.Shared.Effects.CompiledAura> Auras { get; }

    /// <summary>The learned level of each aura's skill.</summary>
    public IReadOnlyList<int> Levels { get; }
}
