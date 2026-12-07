using Game.Server.World.Combat;
using Game.Shared.Progression;
using Game.Shared.Wardrobe;

namespace Game.Server.World.Outfits;

/// <summary>
/// The wardrobe (T-708, ARCHITECTURE §7.5.2): what a player shows of the outfits it owns. Owns <see cref="SetOutfit"/>, <see cref="HideOutfits"/> and <see cref="GrantOutfit"/>. Every
/// check is <see cref="WardrobeRules"/>'; the state is the character's (<see cref="ProgressionState.Wardrobe"/>), so it travels and is saved with it.
/// </summary>
/// <remarks>
/// It sets <see cref="Entity.Outfit"/> for the AOI and nothing else. <b>It must stay that way:</b> no stat, effect, speed or rule may come from an outfit. A quest's outfit rewards are
/// granted where its other rewards are paid (combat, the progression host), through the same <see cref="WardrobeRules.Grant"/>.
/// <para><b>Statuses that show an outfit</b> (T-1017, <c>StatusDef.shown_outfit</c>): the look is worked out again when a status starts or ends on a player
/// (<c>StatusApplied</c>, <c>StatusExpired</c>, <c>StatusRemoved</c>), with the player's active statuses given to <see cref="WardrobeRules.Shown(WardrobeState, string, IReadOnlyList{string})"/>.
/// The wardrobe is never written, so nothing of it is saved: the look ends with the status (its time, a death, a warp, a logout).</para>
/// </remarks>
public sealed class OutfitSystem(WardrobeRules rules, IPlayerProgressionStore progressions) : ITickSystem, Reload.IContentReloadable
{
    private WardrobeRules _rules = rules;

    /// <summary>T-801: the new outfits; a returning player's look is shown again from them.</summary>
    public void Reload(Reload.ServerContent next) => _rules = next.Outfits;

    private static readonly IReadOnlyCollection<Type> Owned = [typeof(SetOutfit), typeof(HideOutfits), typeof(GrantOutfit)];
    private MapInstance? _instance;

    /// <inheritdoc />
    public string Name => "outfits";

    /// <inheritdoc />
    public IReadOnlyCollection<Type> IntentTypes => Owned;

    /// <inheritdoc />
    public void Tick(TickContext context)
    {
        if (!ReferenceEquals(_instance, context.Instance)) Setup(context);
        var intents = context.Intents;
        for (var i = 0; i < intents.Count; i++)
        {
            if (!_instance!.TryGetEntity(intents[i].Entity, out var player) || player.Kind != EntityKind.Player || !progressions.TryGet(player.Id, out var state)) continue;
            switch (intents[i])
            {
                case SetOutfit set: Set(context, player, state.Wardrobe, set); break;
                case HideOutfits hide:
                    if (state.Wardrobe.Hidden == hide.Hidden) break;
                    state.Wardrobe.Hidden = hide.Hidden;
                    Refresh(player, state.Wardrobe);
                    context.Publish(new WardrobeChanged(player.Id));
                    break;
                case GrantOutfit grant:
                    if (!WardrobeRules.Grant(state.Wardrobe, grant.Outfit)) break;
                    if (player.Save is { } ticket) ticket.SaveSoon = true;   // whoever granted it waits for it to land
                    context.Publish(new OutfitGranted(player.Id, grant.Outfit));
                    break;
            }
        }
    }

    private void Set(TickContext context, Entity player, WardrobeState wardrobe, SetOutfit set)
    {
        wardrobe.Chosen.TryGetValue(set.Slot, out var before);
        if (_rules.Choose(wardrobe, set.Slot, set.Outfit, player.Appearance?.Gender) is { } reason)
        {
            context.Publish(new OutfitRefused(player.Id, set.Slot, set.Outfit, reason));
            return;
        }
        if (string.Equals(before, set.Outfit, StringComparison.Ordinal)) return;   // what shows already
        Refresh(player, wardrobe);
        context.Publish(new WardrobeChanged(player.Id));
    }

    private void Setup(TickContext context)
    {
        _instance = context.Instance;
        // A character that enters (a join, a load, a warp): its look is set before the AOI first tells anyone about it.
        _instance.Events.Subscribe<EntityEnteredMap>(e =>
        {
            if (_instance.TryGetEntity(e.Entity, out var player) && player.Kind == EntityKind.Player && progressions.TryGet(player.Id, out var state)) Refresh(player, state.Wardrobe);
        });
        // T-1017: a status that shows an outfit started or ended. Events are delivered after combat changed the entity's statuses, so the look is read from them as they are now.
        _instance.Events.Subscribe<Effects.StatusApplied>(e => OnStatus(e.Target, e.StatusId));
        _instance.Events.Subscribe<Effects.StatusExpired>(e => OnStatus(e.Target, e.StatusId));
        _instance.Events.Subscribe<Effects.StatusRemoved>(e => OnStatus(e.Target, e.StatusId));
    }

    private void OnStatus(EntityId target, string statusId)
    {
        if (_rules.OutfitOfStatus(statusId) is null) return;
        if (_instance!.TryGetEntity(target, out var player) && player.Kind == EntityKind.Player && progressions.TryGet(player.Id, out var state)) Refresh(player, state.Wardrobe);
    }

    /// <summary>The player's active statuses that show an outfit, in the order they were applied; empty for most players, and then nothing is allocated.</summary>
    private IReadOnlyList<string> StatusOutfits(Entity player)
    {
        // Statuses are timed by one map's clock: a set that still names another map is about to be ended by combat and counts as empty (StatusSet.MapId).
        if (!_rules.AnyStatusOutfit || player.Statuses is not { IsEmpty: false } statuses || !string.Equals(statuses.MapId, player.MapId, StringComparison.Ordinal)) return [];
        List<string>? ids = null;
        var active = statuses.Active;
        for (var i = 0; i < active.Count; i++)
            if (_rules.OutfitOfStatus(active[i].Id) is not null) (ids ??= new List<string>()).Add(active[i].Id);
        return ids is null ? [] : ids;
    }

    /// <summary>Works out what others see; the object stays the same while it is the same, so the AOI sends a change once.</summary>
    private void Refresh(Entity player, WardrobeState wardrobe)
    {
        var shown = _rules.Shown(wardrobe, player.Appearance?.Gender, StatusOutfits(player));
        if (shown.Count == 0)
        {
            if (player.Outfit is { Shown.Count: > 0 }) player.Outfit = OutfitLook.None;
            return;
        }
        var look = new OutfitLook(shown);
        if (!look.Equals(player.Outfit)) player.Outfit = look;
    }
}
