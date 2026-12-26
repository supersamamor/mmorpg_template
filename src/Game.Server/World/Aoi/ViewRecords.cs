using Game.Shared.World;

namespace Game.Server.World.Aoi;

/// <summary>
/// What one observer is told about one entity it can see (ARCHITECTURE §10): enough to place, orient and animate it, and to
/// interpolate a walk between ticks, plus an HP bar and the dead flag. Nothing the client must not know (§11): no AI state, no exact HP
/// (only a percentage), no path beyond the next cell, no spawn data, no loot timers.
/// </summary>
/// <param name="Id">Which entity; the key of every later change and disappearance.</param>
/// <param name="Kind">Player, monster or NPC: picks the client's presentation rules (nameplate, tap action).</param>
/// <param name="DisplayKey">The content id the client looks up in its display bundle (model, name), or null when there is none.</param>
/// <param name="Cell">The last cell the entity fully reached.</param>
/// <param name="Facing">A <c>Directions</c> term; while walking it points at <paramref name="Next"/>.</param>
/// <param name="Next">The cell being walked to, or null when standing. The only part of the path that is ever sent.</param>
/// <param name="Speed">Cells per second while walking (0 when standing), so the client can time the step from <paramref name="Cell"/> to <paramref name="Next"/>.</param>
/// <param name="HpPercent">HP as a whole percentage of max HP (<see cref="HpBar"/>), or -1 for an entity without <see cref="Entity.Vitals"/>.</param>
/// <param name="Dead"><see cref="Entity.Dead"/>.</param>
/// <param name="Quantity">A ground item's quantity; 0 for every other kind.</param>
/// <param name="LootOwner">A ground item's loot-priority holder while the priority lasts, else null. Server side only: the writer turns it
/// into a per-observer "may I pick it up" flag and never sends the id.</param>
/// <param name="Look">A player's weapon type and worn item ids (<see cref="Entity.Look"/>), or null for every other kind. Display data only.</param>
/// <param name="Statuses">Its statuses (<see cref="Entity.StatusLook"/>, T-501): ids, stacks, end times and the debuff flag only; null when it never had one.</param>
/// <param name="Appearance">A player's looks (<see cref="Entity.Appearance"/>, T-705): ids only, fixed while it is in the world, so no <see cref="ViewFields"/> flag exists for it
/// and a change record never carries it. Null for every other kind.</param>
/// <param name="Outfit">The outfits a player shows (<see cref="Entity.Outfit"/>, T-708): ids by slot, display data only; null when it has shown none.</param>
/// <param name="Stall">A player's open vending stall (<see cref="Entity.StallLook"/>, T-1024): its sign only; null when it has none open.</param>
/// <param name="Phase">How many of a monster's phases have begun in this fight (T-1046), from <c>BossPhaseChanged</c>; 0 for none and for everything else. The
/// number only: never a threshold, never how many are to come.</param>
public readonly record struct EntityView(EntityId Id, EntityKind Kind, string? DisplayKey, GridCell Cell, string Facing, GridCell? Next, double Speed,
    int HpPercent = -1, bool Dead = false, int Quantity = 0, EntityId? LootOwner = null, Inventory.WornLook? Look = null, Effects.StatusLook? Statuses = null,
    Game.Shared.Protocol.AppearanceRecord? Appearance = null, Outfits.OutfitLook? Outfit = null, Vending.StallLook? Stall = null, int Phase = 0);

/// <summary>The HP bar others see: a whole percentage, so exact HP never leaks, that reads 0 only at 0 HP and 100 only at full HP.</summary>
public static class HpBar
{
    /// <summary>The percentage of <paramref name="hp"/> out of <paramref name="maxHp"/>: rounded, then kept within 1..99 while alive and hurt.</summary>
    public static int Percent(int hp, int maxHp)
    {
        if (hp <= 0 || maxHp <= 0) return 0;
        if (hp >= maxHp) return 100;
        return Math.Clamp((int)Math.Round(100.0 * hp / maxHp, MidpointRounding.AwayFromZero), 1, 99);
    }
}

/// <summary>An observer's own exact HP and SP (only it is told these).</summary>
public readonly record struct OwnVitals(int Hp, int MaxHp, int Sp, int MaxSp);

/// <summary>One resolved attack (a <c>DamageDealt</c>), as observers who see its attacker or its target are told.</summary>
/// <param name="Attacker">The attacker.</param>
/// <param name="Target">The target.</param>
/// <param name="Amount">Damage dealt.</param>
/// <param name="Result">A <c>HitResults</c> term.</param>
/// <param name="Skill">The skill that dealt it (T-1092), or null for an auto-attack, a status tick or a zone.</param>
public readonly record struct HitView(EntityId Attacker, EntityId Target, int Amount, string Result, string? Skill = null);

/// <summary>
/// A skill used this tick that hit nothing (T-1092, a <c>SkillUsed</c> with no <c>DamageDealt</c> of its own): seen by whoever sees its caster or its target.
/// </summary>
/// <param name="Caster">The caster.</param>
/// <param name="Skill">The skill id.</param>
/// <param name="Target">The entity it was used on (the caster for a self skill), or null for a ground skill.</param>
/// <param name="Cell">The ground cell, or the target's cell.</param>
public readonly record struct UseView(EntityId Caster, string Skill, EntityId? Target, GridCell Cell);

/// <summary>A cast that began (<c>Ms</c> above 0) or, with a <c>Result</c>, ended (T-502); seen by whoever sees the caster.</summary>
public readonly record struct CastView(EntityId Caster, string Skill, int Ms, string? Result);

/// <summary>
/// A ground zone (T-1008) as one observer is told of it when it comes into view (T-1081): where it lies, how large, whose side it is from the observer's
/// point of view, how long it has left and what shows it. Nothing else: never its effects, triggers, numbers or caster. A hidden zone never becomes one.
/// </summary>
/// <param name="Id">The zone's id on its map instance.</param>
/// <param name="Center">Its centre cell.</param>
/// <param name="Radius">Cells from the centre (Chebyshev).</param>
/// <param name="Friend">Its caster is on the observer's side.</param>
/// <param name="Ms">Milliseconds left until it ends by time, at the message's tick.</param>
/// <param name="ArmMs">Milliseconds until it arms; 0 once armed.</param>
/// <param name="Vfx">Its <c>vfx_asset_key</c>, or null.</param>
public readonly record struct ZoneView(long Id, GridCell Center, int Radius, bool Friend, int Ms, int ArmMs, string? Vfx);

/// <summary>The parts of an <see cref="EntityView"/> that changed (VOCABULARY "View fields").</summary>
[Flags]
public enum ViewFields
{
    /// <summary>Nothing changed.</summary>
    None = 0,

    /// <summary><c>cell</c>: <see cref="EntityView.Cell"/>.</summary>
    Cell = 1,

    /// <summary><c>facing</c>: <see cref="EntityView.Facing"/>.</summary>
    Facing = 2,

    /// <summary><c>next</c>: <see cref="EntityView.Next"/> (a step began, or the walk started or stopped).</summary>
    Next = 4,

    /// <summary><c>speed</c>: <see cref="EntityView.Speed"/> (the walk started or stopped, or the speed changed at a cell).</summary>
    Speed = 8,

    /// <summary><c>display_key</c>: <see cref="EntityView.DisplayKey"/>.</summary>
    DisplayKey = 16,

    /// <summary><c>hp</c>: <see cref="EntityView.HpPercent"/>.</summary>
    Hp = 32,

    /// <summary><c>dead</c>: <see cref="EntityView.Dead"/>.</summary>
    Dead = 64,

    /// <summary><c>mine</c>: <see cref="EntityView.LootOwner"/> (the loot priority ended, so who may pick the item up changed).</summary>
    Mine = 128,

    /// <summary><c>weapon</c> and <c>worn</c>: <see cref="EntityView.Look"/> (a player put something on or took it off).</summary>
    Look = 256,

    /// <summary><c>statuses</c>: <see cref="EntityView.Statuses"/> (a status started, stacked, was refreshed or ended).</summary>
    Statuses = 512,

    /// <summary><c>outfit</c>: <see cref="EntityView.Outfit"/> (a player shows another outfit, or none; T-708).</summary>
    Outfit = 1024,

    /// <summary><c>stall</c>: <see cref="EntityView.Stall"/> (a player opened or closed a vending stall; T-1024).</summary>
    Stall = 2048,

    /// <summary><c>phase</c>: <see cref="EntityView.Phase"/> (a monster's phase began, or its fight started over; T-1046).</summary>
    Phase = 4096,
}

/// <summary>
/// An entity the observer already knows that changed this tick. <see cref="View"/> holds the whole current record so a sink never has
/// to keep state; <see cref="Fields"/> says which parts changed, and a serializer should send only those (plus the id).
/// </summary>
public readonly record struct EntityChange(ViewFields Fields, EntityView View);

/// <summary>
/// Everything an observer sees, sent when it starts observing, arrives on a map, or asks (<see cref="RequestSnapshot"/>). It replaces
/// whatever the client had: later deltas are relative to it. Valid only during the <see cref="IViewSink"/> call; the instance reuses it.
/// </summary>
public sealed class ViewSnapshot
{
    internal readonly List<EntityView> EntityList = new();
    internal readonly List<ZoneView> ZoneList = new();

    internal ViewSnapshot()
    {
    }

    /// <summary>The instance tick this describes.</summary>
    public long Tick { get; internal set; }

    /// <summary>The map the observer is on.</summary>
    public string MapId { get; internal set; } = string.Empty;

    /// <summary>The observing entity (it is always among <see cref="Entities"/>).</summary>
    public EntityId Observer { get; internal set; }

    /// <summary>Every visible entity, by entity id.</summary>
    public IReadOnlyList<EntityView> Entities => EntityList;

    /// <summary>The observer's own HP and SP, or null when it has no <see cref="Entity.Vitals"/>.</summary>
    public OwnVitals? Vitals { get; internal set; }

    /// <summary>Every ground zone in view (T-1081), by zone id.</summary>
    public IReadOnlyList<ZoneView> Zones => ZoneList;
}

/// <summary>
/// What changed for one observer in one tick, relative to its last snapshot or delta. Sent only when at least one list is non-empty or its
/// own <see cref="Vitals"/> changed.
/// Each list is ordered by entity id. Valid only during the <see cref="IViewSink"/> call; the instance reuses it.
/// </summary>
public sealed class ViewDelta
{
    internal readonly List<EntityView> AppearedList = new();
    internal readonly List<EntityChange> ChangedList = new();
    internal readonly List<EntityId> DisappearedList = new();
    internal readonly List<HitView> HitList = new();
    internal readonly List<CastView> StartList = new();
    internal readonly List<CastView> EndList = new();
    internal readonly List<ZoneView> ZoneList = new();
    internal readonly List<long> ZoneGoneList = new();
    internal readonly List<UseView> UseList = new();

    internal ViewDelta()
    {
    }

    /// <summary>The instance tick this describes.</summary>
    public long Tick { get; internal set; }

    /// <summary>The map the observer is on.</summary>
    public string MapId { get; internal set; } = string.Empty;

    /// <summary>The observing entity.</summary>
    public EntityId Observer { get; internal set; }

    /// <summary>Entities that came into view (spawned, walked in, warped in), as full records.</summary>
    public IReadOnlyList<EntityView> Appeared => AppearedList;

    /// <summary>Entities still in view whose cell, facing, next cell, speed or display key changed.</summary>
    public IReadOnlyList<EntityChange> Changed => ChangedList;

    /// <summary>Entities that went out of view (walked out, despawned, warped away).</summary>
    public IReadOnlyList<EntityId> Disappeared => DisappearedList;

    /// <summary>This tick's attacks whose attacker or target the observer sees (after this delta), in the order combat resolved them.</summary>
    public IReadOnlyList<HitView> Hits => HitList;

    /// <summary>Casts that began this tick whose caster the observer sees.</summary>
    public IReadOnlyList<CastView> Casts => StartList;

    /// <summary>Casts that ended this tick whose caster the observer sees.</summary>
    public IReadOnlyList<CastView> CastEnds => EndList;

    /// <summary>The observer's own HP and SP when one of them changed this tick, else null.</summary>
    public OwnVitals? Vitals { get; internal set; }

    /// <summary>Ground zones that came into view this tick (T-1081): placed, or the observer came near; by zone id.</summary>
    public IReadOnlyList<ZoneView> Zones => ZoneList;

    /// <summary>Ids of ground zones that ended or went out of view this tick (T-1081), ascending.</summary>
    public IReadOnlyList<long> ZonesGone => ZoneGoneList;

    /// <summary>Skills used this tick that hit nothing (T-1092), whose caster or target the observer sees, in the order they resolved.</summary>
    public IReadOnlyList<UseView> Uses => UseList;

    internal bool IsEmpty => AppearedList.Count == 0 && ChangedList.Count == 0 && DisappearedList.Count == 0 && HitList.Count == 0 && StartList.Count == 0 && EndList.Count == 0 && Vitals is null
        && ZoneList.Count == 0 && ZoneGoneList.Count == 0 && UseList.Count == 0;

    internal void Clear()
    {
        AppearedList.Clear();
        ChangedList.Clear();
        DisappearedList.Clear();
        HitList.Clear();
        StartList.Clear();
        EndList.Clear();
        ZoneList.Clear();
        ZoneGoneList.Clear();
        UseList.Clear();
        Vitals = null;
    }
}

/// <summary>
/// Receives one observer's view (implemented by the gateway, T-205). Called on the owning instance's tick thread, in tick phase 5, so an
/// implementation must not block it: copy or serialize the message and queue it for sending; never do I/O inline. The message objects and
/// their lists are reused after the call returns, so do not keep them. Calls for one observer come from one instance at a time; after a
/// warp they come from the target instance's thread. A sink that throws is logged and detached (<see cref="Entity.View"/> is cleared);
/// the tick goes on.
/// </summary>
public interface IViewSink
{
    /// <summary>A full view that replaces the client's current one.</summary>
    void OnSnapshot(ViewSnapshot snapshot);

    /// <summary>The changes of one tick.</summary>
    void OnDelta(ViewDelta delta);
}
