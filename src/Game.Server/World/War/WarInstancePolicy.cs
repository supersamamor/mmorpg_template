using Game.Server.World.Instances;
using Game.Shared.Vocabulary;

namespace Game.Server.World.War;

/// <summary>
/// Who shares an instance of a guild war's map (T-1026, <c>instance: war</c>): the fighters of one match, whatever party or duo bond they are in. A character
/// without a place in a running match on that map is refused (<c>no_match</c>): the door is the war service's <c>war_join</c>, which gives the places first
/// come, first in. Every other map is <paramref name="inner"/>'s (the game's party and duo rules).
/// </summary>
public sealed class WarInstancePolicy(IInstancePolicy inner, WarRoster roster) : IInstancePolicy
{
    private readonly IInstancePolicy _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    private readonly WarRoster _roster = roster ?? throw new ArgumentNullException(nameof(roster));

    /// <inheritdoc />
    public string? Refusal(Entity entity, InstanceRules rules)
    {
        if (!rules.ForWar) return _inner.Refusal(entity, rules);
        return _roster.MatchOf(entity.Id) is { Over: false } match && string.Equals(match.Spec.MapId, rules.MapId, StringComparison.Ordinal) ? null : InstanceReasons.NoMatch;
    }

    /// <inheritdoc />
    public string OwnerOf(Entity entity, InstanceRules rules) =>
        !rules.ForWar ? _inner.OwnerOf(entity, rules) : _roster.MatchOf(entity.Id)?.Owner ?? "war:none:" + entity.Id.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <inheritdoc />
    public IReadOnlyList<EntityId> GroupOf(Entity entity, InstanceRules rules) => rules.ForWar ? [entity.Id] : _inner.GroupOf(entity, rules);

    /// <inheritdoc />
    public bool LockedOut(Entity entity, InstanceRules rules, Calendar.ICalendarView calendar) => !rules.ForWar && _inner.LockedOut(entity, rules, calendar);
}
