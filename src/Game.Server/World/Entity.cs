using Game.Server.World.Combat;
using Game.Server.World.Inventory;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World;

/// <summary>Server-run-unique entity id. Allocated by <see cref="EntityIdAllocator"/>; never reused within a run.</summary>
public readonly record struct EntityId(long Value)
{
    /// <inheritdoc />
    public override string ToString() => "#" + Value;
}

/// <summary>What an entity is. Engine-level categories, not content ids.</summary>
public enum EntityKind
{
    /// <summary>A player character.</summary>
    Player,

    /// <summary>A monster.</summary>
    Monster,

    /// <summary>A non-player character.</summary>
    Npc,

    /// <summary>
    /// An item lying on the ground (a monster's drop): <see cref="Entity.DefinitionId"/> is the item id and <see cref="Entity.GroundItem"/> the
    /// quantity, loot priority and expiry. Observers see it as kind <c>item</c> with its quantity and whether they may pick it up.
    /// </summary>
    Item,
}

/// <summary>
/// One thing in a map instance. A plain mutable class owned by exactly one <see cref="MapInstance"/> and touched only
/// on that instance's tick. This is deliberately not an ECS: systems that need more state (path, HP, AI) add fields
/// here or keep their own per-entity tables keyed by <see cref="Id"/>, which is enough at our entity counts and keeps
/// the code obvious. Structural changes (add, remove, map change) go through <see cref="TickContext"/> and are applied
/// in tick phase 3; systems may change <see cref="Cell"/> and <see cref="Facing"/> directly.
/// </summary>
public sealed class Entity
{
    internal Entity(EntityId id, EntityKind kind, string mapId, GridCell cell, string facing)
    {
        Id = id;
        Kind = kind;
        MapId = mapId;
        Cell = cell;
        Facing = facing;
    }

    /// <summary>Unique id for this server run.</summary>
    public EntityId Id { get; }

    /// <summary>Player, monster or NPC.</summary>
    public EntityKind Kind { get; }

    /// <summary>The map whose instance owns this entity (the target map while a warp is in flight).</summary>
    public string MapId { get; internal set; }

    /// <summary>Current cell on the map's logic grid.</summary>
    public GridCell Cell { get; set; }

    /// <summary>Facing, a <c>Directions</c> term.</summary>
    public string Facing { get; set; }

    /// <summary>
    /// Set by game systems when the entity can no longer act (e.g. died). Intents for a dead entity are dropped.
    /// Being dead does not remove it; despawning does.
    /// </summary>
    public bool Dead { get; set; }

    /// <summary>
    /// The entity's stats, or null for an entity that has none (it then has no <c>move_speed</c> and cannot walk). Set by whoever
    /// creates the entity, on the instance's tick; systems read derived values from it (movement reads <c>move_speed</c>).
    /// </summary>
    public StatSheet? Stats { get; set; }

    /// <summary>
    /// The body's radius in cells (T-1043, ARCHITECTURE §4 "Hit radius"): <c>MonsterDef.hit_radius</c> for a monster, 0 for everything else. Set by
    /// whoever creates the entity, on the instance's tick. Ranges to and from the entity are counted to the edge of the square this far around
    /// <see cref="Cell"/> (<see cref="ReachTo(Entity)"/>); movement, pathing and what the entity stands on know only <see cref="Cell"/>.
    /// </summary>
    public int HitRadius { get; set; }

    /// <summary>Cells between this entity's body and <paramref name="other"/>'s, edge to edge (<c>GridDistance.Reach</c>): what an attack, skill, area or aura range is compared with.</summary>
    public int ReachTo(Entity other) => Game.Shared.World.GridDistance.Reach(Cell, HitRadius, other.Cell, other.HitRadius);

    /// <summary>Cells between <paramref name="cell"/> and this entity's body (<c>GridDistance.Reach</c>): what a range around a cell is compared with.</summary>
    public int ReachFrom(Game.Shared.World.GridCell cell) => Game.Shared.World.GridDistance.Reach(cell, Cell, HitRadius);

    /// <summary>
    /// The content id the client shows this entity as (a <c>monster.*</c> or <c>npc.*</c> id it looks up in its display bundle), or null
    /// when there is none (players, for now). Sent to observers in the entity's view record; set by whoever creates the entity, on the
    /// instance's tick.
    /// </summary>
    public string? DefinitionId { get; set; }

    /// <summary>
    /// Where this entity's view of the world goes, or null for an entity nobody watches through. An entity with a sink is an
    /// <em>observer</em>: the AOI phase sends it a snapshot when the sink is set (or changes, or the entity arrives on a map) and a delta
    /// after every tick in which something it sees changed. The sink travels with the entity across warps. Set it on the instance's
    /// tick only (from another thread, send an <see cref="Aoi.AttachView"/> intent).
    /// </summary>
    public Aoi.IViewSink? View { get; set; }

    /// <summary>
    /// Current HP and SP of a combat-capable entity (player, monster), or null for one that cannot fight. Set and changed only by combat, on
    /// the instance's tick; it lives on the entity so it travels with it across warps and any system (the AOI, later regen) can read it.
    /// </summary>
    public Vitals? Vitals { get; set; }

    /// <summary>Quantity, loot priority and expiry of an <see cref="EntityKind.Item"/> entity; null for every other kind. Set by combat.</summary>
    public GroundItem? GroundItem { get; set; }

    /// <summary>A player's equipped weapon as combat needs it (attack, refine, range, element), or null when unarmed. Set by the inventory.</summary>
    public EquippedWeapon? Weapon { get; set; }

    /// <summary>
    /// What others see a player wear (weapon type and worn item ids), or null for every other kind and for a player the inventory has not seen yet.
    /// Set by the inventory, read by the AOI; a new object means a change.
    /// </summary>
    public WornLook? Look { get; set; }

    /// <summary>
    /// A player's looks as ids (T-705): chosen at creation and checked by the server, set once when the character enters and never changed while it is in the world
    /// (a warp keeps it). Cosmetic only: no rule reads it. Null for every other kind. Sent in snapshot and appeared entries, never in a change.
    /// </summary>
    public Game.Shared.Protocol.AppearanceRecord? Appearance { get; set; }

    /// <summary>
    /// The outfits a player shows (T-708), or null for one that has shown none and for every other kind. Set by the outfit system, read by the AOI; a new object means a change. Cosmetic
    /// only: no rule reads it.
    /// </summary>
    public Outfits.OutfitLook? Outfit { get; set; }

    /// <summary>
    /// A player's <see cref="WeightStates"/> term: <c>burdened</c> stops natural regeneration, <c>overweight</c> also stops attacks (ARCHITECTURE §6.8).
    /// Set by the inventory, read by combat. <c>normal</c> for everything else.
    /// </summary>
    public string Load { get; set; } = WeightStates.Normal;

    /// <summary>
    /// The weight a player carries (T-1001): the formula variable <c>carried_weight</c>. Set by the inventory with <see cref="Load"/>, read by combat.
    /// 0 for everything else.
    /// </summary>
    public int CarriedWeight { get; set; }

    /// <summary>
    /// The currency a player carries (T-1009), as of the inventory's last tick. Set by the inventory with <see cref="Load"/>, read by combat for the check
    /// of a skill's <c>currency_cost</c>; the bag itself stays the inventory's, which alone takes the cost. 0 for everything else.
    /// </summary>
    public long Currency { get; set; }

    /// <summary>
    /// The entity's active statuses (T-501), or null before its first one. Changed only by the effect runner's host (combat) on the instance's tick;
    /// movement, the AI and combat read its <c>prevents_*</c> flags through <see cref="CannotMove"/>, <see cref="CannotAttack"/> and
    /// <see cref="CannotUseSkills"/>.
    /// </summary>
    public Game.Shared.Effects.StatusSet? Statuses { get; set; }

    /// <summary>What observers see of <see cref="Statuses"/> (set by combat when they change, read by the AOI); null when it never had one.</summary>
    public Effects.StatusLook? StatusLook { get; set; }

    /// <summary>The entity that summoned this monster (a <c>summon</c> effect), or null for everything else. Set by the spawner.</summary>
    public EntityId? Owner { get; set; }

    /// <summary>True for a monster summoned by a player (T-502): it is on the players' side (ARCHITECTURE §6.3), whoever owns it later.</summary>
    public bool SummonedByPlayer { get; set; }

    /// <summary>The players' side: a player or a player's summon. Everything else is the monsters' side.</summary>
    public bool OnPlayerSide => Kind == EntityKind.Player || SummonedByPlayer;

    /// <summary>
    /// T-1026 (ADR-007): the team of a fighter on a map where teams fight (<c>hostility: teams</c>): 1 or 2; 0 everywhere else. Set by the war system when the
    /// player arrives in its match's instance and cleared when it arrives anywhere else; a player's summon gets its owner's. Not saved.
    /// </summary>
    public int Team { get; set; }

    /// <summary>
    /// The side every friendly / hostile question compares (T-1026): 0 for the monsters' side; for the players' side 1 plus <see cref="Team"/>. Outside a
    /// match every player's team is 0, so all players are one side, as before teams existed; inside one the two teams are two sides.
    /// </summary>
    public int Side => OnPlayerSide ? 1 + Team : 0;

    /// <summary>
    /// T-1026: where a player who dies inside a private instance comes back, in place of the map's respawn cell (its team's base), or null. Set and cleared
    /// with <see cref="Team"/>.
    /// </summary>
    public GridCell? RespawnOverride { get; set; }

    /// <summary>
    /// T-1026: the simulated time (of its map instance) before which a dead player is not put back (a war's respawn delay); 0: at once. Set by the war system
    /// when the player dies and cleared with <see cref="Team"/>.
    /// </summary>
    public long RespawnNotBeforeMs { get; set; }

    /// <summary>
    /// The simulated time (of its map instance) until which a player counts as in combat: it dealt or took damage within <c>regen.out_of_combat_delay_ms</c>
    /// (T-503). Set by combat; the inventory reads it for the reset rule <c>progression.reset.refuse_in_combat</c>. 0 before any fight.
    /// </summary>
    public long InCombatUntilMs { get; set; }

    /// <summary>
    /// T-1020: where a saved character is written as standing while it is inside a private instance (or on its way into one): the instance's exit. Null on a
    /// shared map: there it is saved where it stands. Set by the instance it leaves when a warp is applied.
    /// </summary>
    public (string MapId, GridCell Cell)? SavedAt { get; internal set; }

    /// <summary>
    /// T-1021: the bonus a player carries on one dungeon run (the dungeon queue's short-role bonus), or null. Set and cleared by the queue system on the tick of
    /// the instance the player stands on; it counts only inside the instance it was given for (<see cref="DungeonQueue.RunBonus.Total"/>). It travels with the entity.
    /// </summary>
    public DungeonQueue.RunBonus? RunBonus { get; set; }

    /// <summary>
    /// T-1023: a player's risk mode, the stacks it is owed and its pouch, or null for one that never touched a mode (and for every other kind). The risk system
    /// writes the mode and empties the pouch on death; the inventory adds to the pouch and banks it. It travels with the entity and is saved with the character.
    /// </summary>
    public RiskModes.RiskState? Risk { get; set; }

    /// <summary>
    /// T-1024: a player's vending stall and the proceeds held for it, or null for one that never had a stall (and for every other kind). The inventory alone
    /// changes it; it travels with the entity and its proceeds are saved with the character.
    /// </summary>
    public Vending.StallState? Stall { get; set; }

    /// <summary>What observers see of an open stall (T-1024: its sign), or null. Set by the inventory, read by the AOI; a new object means a change.</summary>
    public Vending.StallLook? StallLook { get; set; }

    /// <summary>True while the player's vending stall is open (T-1024): it does not walk, attack or cast, and its bag is held.</summary>
    public bool IsVending => Stall is { Open: true };

    /// <summary>
    /// T-1025: the clock time (ms) from which this player's next channel switch is taken; 0: at once. Set by the instance that lets a switch through; it travels
    /// with the entity, so the cooldown holds on every channel. Not saved: a new login starts without one.
    /// </summary>
    public long ChannelReadyAtMs { get; set; }

    /// <summary>
    /// T-1025: the channel this player last stood on, per channeled map (the channel's serial, which no other channel of this run has), or null when it has left
    /// none yet. Written by the world as the player leaves a channel; an arrival on that map goes back to it while it is open and has room.
    /// </summary>
    internal Dictionary<string, long>? LastChannels { get; set; }

    /// <summary>
    /// T-1025: what the world remembers this player's channels by when it leaves the world (the character's permanent id), or null: nothing is remembered. Set
    /// at the spawn.
    /// </summary>
    internal string? ReturnKey { get; set; }

    /// <summary>
    /// The NPC service (a <c>ServiceIds</c> term) a player has open (T-601), or null. Set by the dialogue system on an <c>open_service</c> action and cleared when the
    /// player leaves talking range, warps, dies or closes; the inventory reads it to gate <c>refine</c>. A skill may open one too (T-1022, <see cref="ServiceBySkill"/>):
    /// that one has no NPC and no range, and ends when the player dies, leaves the map, talks to an NPC, closes it or opens it again.
    /// </summary>
    public string? OpenService { get; set; }

    /// <summary>
    /// True while <see cref="OpenService"/> was opened by the player's own skill (T-1022, the <c>open_service</c> effect) and not by an NPC: then a refine counts the
    /// player's <c>refine_bonus</c> and stamps the item. Set and cleared with <see cref="OpenService"/> by the dialogue system.
    /// </summary>
    public bool ServiceBySkill { get; set; }

    /// <summary>
    /// What a crafter's stamp names this player by (T-1022): its permanent character id, or for a character that is not stored (a dev login) an id that holds for the
    /// run of the server. Null: its refines stamp nothing. Set when it joins the world and fixed from there; it travels with the entity.
    /// </summary>
    public Guid? CrafterId { get; set; }

    /// <summary>The shop (<c>shop.*</c>) the open <c>shop</c> service sells from (T-603), or null. Set and cleared with <see cref="OpenService"/>.</summary>
    public string? OpenShopId { get; set; }

    /// <summary>The NPC entity the open service belongs to (T-603), or null. The shop checks the player is still within talking range of it.</summary>
    public EntityId? OpenServiceNpc { get; set; }

    /// <summary>
    /// A player's last quest autopilot run (T-604), or null before its first. Kept by the autopilot system; it travels with the entity across warps, like <see cref="Vitals"/>.
    /// </summary>
    public Autopilot.AutopilotRun? Autopilot { get; set; }

    /// <summary>How long a player's autopilot runs took today (T-604, saved with the character: T-702), or null before its first run.</summary>
    public Autopilot.AutopilotUsage? AutopilotUsage { get; set; }

    /// <summary>The saved character this player is (T-702), or null for one that lives in memory only (a dev login). Set when it is spawned.</summary>
    public Saving.CharacterTicket? Save { get; internal set; }

    /// <summary>A player's skill cooldowns (T-502), kept by combat; null for everything else.</summary>
    public Game.Shared.Skills.SkillCooldowns? Cooldowns { get; set; }

    /// <summary>
    /// The triggers a player has from its learned passive skills (T-1006), or null when it has none (and for every other kind): kept by the trigger
    /// system. The triggers of statuses are on <see cref="Statuses"/>.
    /// </summary>
    public Triggers.EntityTriggers? Triggers { get; set; }

    /// <summary>
    /// The auras a player has from its learned passive skills (T-1007), or null when it has none (and for every other kind): kept by the aura
    /// system. The auras of statuses are on <see cref="Statuses"/>.
    /// </summary>
    public Auras.EntityAuras? Auras { get; set; }

    /// <summary>An open vending stall (T-1024) or a status with <c>prevents_move</c> holds it (only statuses timed on its current map count: see <see cref="Game.Shared.Effects.StatusSet.MapId"/>).</summary>
    public bool CannotMove => IsVending || Statuses is { PreventsMove: true } s && string.Equals(s.MapId, MapId, StringComparison.Ordinal);

    /// <summary>A status with <c>prevents_attack</c> holds it.</summary>
    public bool CannotAttack => IsVending || Statuses is { PreventsAttack: true } s && string.Equals(s.MapId, MapId, StringComparison.Ordinal);

    /// <summary>A status with <c>prevents_skills</c> holds it.</summary>
    public bool CannotUseSkills => IsVending || Statuses is { PreventsSkills: true } s && string.Equals(s.MapId, MapId, StringComparison.Ordinal);
}

/// <summary>Thread-safe, monotonically increasing id source shared by every instance of one <see cref="GameWorld"/>.</summary>
public sealed class EntityIdAllocator
{
    private long _last;

    /// <summary>Returns a new id; ids start at 1 and are never reused.</summary>
    public EntityId Next() => new(Interlocked.Increment(ref _last));
}
