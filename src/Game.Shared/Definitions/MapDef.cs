using Game.Shared.Vocabulary;

namespace Game.Shared.Definitions
{
    /// <summary>
    /// Map metadata (ARCHITECTURE §5.3). The logic grid (cells, spawns, warps, NPCs, zones) is a separate
    /// generated file named by <see cref="GridFile"/>; it is not a definition.
    /// </summary>
    public sealed record MapDef : IDefinition
    {
        /// <summary>Id namespace for maps.</summary>
        public const string IdPrefix = IdPrefixes.Map;

        /// <summary>Map id, e.g. <c>map.starter_town</c>.</summary>
        public string Id { get; init; } = string.Empty;

        /// <summary>Display name.</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>Godot visual scene (<c>scene.*</c>), e.g. <c>scene.map.starter_town</c>.</summary>
        public string SceneAssetKey { get; init; } = string.Empty;

        /// <summary>Background music (<c>music.*</c>).</summary>
        public string? MusicAssetKey { get; init; }

        /// <summary>Ambience loop (<c>ambience.*</c>), played under the music.</summary>
        public string? AmbienceAssetKey { get; init; }

        /// <summary>
        /// File name of the logic grid in <c>content/maps/</c>, e.g. <c>starter_town.grid.json</c>.
        /// A content file name, not an asset path.
        /// </summary>
        public string GridFile { get; init; } = string.Empty;

        /// <summary>
        /// Where a player who dies on this map comes back (a walkable cell of this map's grid). Optional: without it the player returns to
        /// the first warp of any map that arrives here, then to the <c>new_character</c> start (<c>balance.yaml</c>).
        /// </summary>
        public CellDef? Respawn { get; init; }

        /// <summary>
        /// What happens to a monster that enters a <c>safe</c> zone of this map (T-1017; a "Safe zone monster rules" term). <c>ignore</c> (default): nothing.
        /// <c>slay</c>: it dies at once, credited to no one (no EXP, no drops, no quest credit), so nobody gains by leading monsters into the zone. A monster
        /// summoned by a player is never slain. With <c>slay</c> no spawn area of the map may overlap a safe zone (validated at load).
        /// </summary>
        public string SafeZoneMonsters { get; init; } = SafeZoneMonsterRules.Ignore;

        /// <summary>
        /// The NPC that is shown dealing with a slain monster (<c>npc.*</c>, T-1017): the nearest one of this id standing on the map then. Looks only: the monster
        /// dies with or without it. Null (default): nobody. It must be placed on this map and needs <c>safe_zone_monsters: slay</c> (validated at load).
        /// </summary>
        public string? SafeZoneGuardNpcId { get; init; }

        /// <summary>
        /// Who shares an instance of this map (T-1020; a "Map instance modes" term). <c>shared</c> (default): one instance for the whole world. <c>party</c>: a
        /// private instance per party, made when its first member walks in through a warp and closed by the rules below; a player in no party gets one alone.
        /// <c>duo</c> (T-1021): a private instance per duo bond: only two bonded characters who both play now may enter (<c>max_players</c> must be 2).
        /// <c>war</c> (T-1026): a private instance per match of a guild war: only fighters the war gave a place enter, and the match's end starts the cleared grace.
        /// The fields below are read only on a private map and are refused on a shared map (validated at load).
        /// </summary>
        public string Instance { get; init; } = MapInstanceModes.Shared;

        /// <summary>The most characters one instance holds, and the largest party that may enter (1 to 50). Default 5.</summary>
        public int MaxPlayers { get; init; } = 5;

        /// <summary>How long an instance lives from its making, in seconds (60 or more). Then everyone inside is sent to <see cref="Exit"/> and it closes. Default 1800.</summary>
        public int LifetimeSeconds { get; init; } = 1800;

        /// <summary>How long an instance waits with nobody inside before it closes, in seconds (0 or more). Default 120.</summary>
        public int EmptyGraceSeconds { get; init; } = 120;

        /// <summary>How long a cleared instance stays open (to pick up the drops), in seconds (0 or more). Then everyone inside is sent to <see cref="Exit"/>. Default 60.</summary>
        public int ClearedGraceSeconds { get; init; } = 60;

        /// <summary>
        /// The completion rule: the instance is cleared when every monster listed (<c>monster.*</c>, each placed on this map) has died in it at least once. Then
        /// <c>DungeonCleared</c> is raised for the players inside. Empty (default): the map is never cleared and has no lockout.
        /// </summary>
        public System.Collections.Generic.IReadOnlyList<string> ClearMonsterIds { get; init; } = System.Array.Empty<string>();

        /// <summary>
        /// When a character that was inside at a clear may enter an instance it is not yet part of (an "Instance lockouts" term). <c>daily</c> (default): from
        /// the next game day. <c>none</c>: at once.
        /// </summary>
        public string Lockout { get; init; } = InstanceLockouts.Daily;

        /// <summary>
        /// Where a character is put when its instance closes, and where it is saved while inside (so a logout inside comes back here): a walkable cell of a
        /// shared map. Required with <c>party</c>.
        /// </summary>
        public MapExitDef? Exit { get; init; }

        /// <summary>
        /// What each player inside gets when the instance is cleared (T-1021), or null (default): nothing. Paid once per instance, at the clear, to the players
        /// present; needs <c>clear_monster_ids</c>. The currency is raised by the <c>currency</c> bonuses that hold for the player then.
        /// </summary>
        public InstanceRewardDef? ClearReward { get; init; }

        /// <summary>
        /// The dungeon queue of this map (T-1021, ARCHITECTURE §5.3.2), or null (default): it is entered on foot only. Only with <c>instance: party</c>.
        /// </summary>
        public MapQueueDef? Queue { get; init; }

        /// <summary>
        /// Channels (T-1025, ARCHITECTURE §5.3.3), or null (default): the whole world shares one instance of this map. With it, a shared map runs as several
        /// full copies ("channels") so that a busy hub stays lively and not packed: channel 1 always, more as players arrive, each a world of its own
        /// (monsters, NPCs, stalls, map chat). Only with <c>instance: shared</c> (validated at load).
        /// </summary>
        public MapChannelsDef? Channels { get; init; }

        /// <summary>
        /// Who is hostile to whom on this map (T-1026, ADR-007; a "Map hostility" term). <c>none</c> (default): players never fight players. <c>teams</c>:
        /// players of different teams are enemies (a team is given by what runs on the map: a guild war), damage between players is scaled by
        /// <c>war.pvp_damage_percent</c>, and a death costs no EXP. Only on a private map, which then may have no <c>safe</c> and no <c>stall</c> zone
        /// (validated at load).
        /// </summary>
        public string Hostility { get; init; } = MapHostility.None;
    }

    /// <summary>A shared map's channels (T-1025, <c>MapDef.channels</c>). When an empty extra channel closes and how soon a player may switch again are
    /// <c>balance.yaml</c> <c>channels</c>.</summary>
    public sealed record MapChannelsDef
    {
        /// <summary>
        /// How many characters a channel holds before arrivals go to another (1 to 1000). A soft number: when <see cref="Max"/> channels are open and all hold it, the least full
        /// one takes the next arrival, so nobody is refused entry to a hub. A switch to a channel that holds it is refused.
        /// </summary>
        public int Players { get; init; }

        /// <summary>The most channels of this map open at once (2 to 20): each is a tick thread and a full copy of the map's monsters and NPCs.</summary>
        public int Max { get; init; }
    }

    /// <summary>What a cleared instance pays each player inside (T-1021, <c>MapDef.clear_reward</c>).</summary>
    public sealed record InstanceRewardDef
    {
        /// <summary>Currency, 1 or more.</summary>
        public long Currency { get; init; }
    }

    /// <summary>
    /// A private map's queue (T-1021, <c>MapDef.queue</c>): what a full group is made of and who may queue. The queue forms a group when every slot can be
    /// filled, first come first served within a role, makes it a party and sends it in.
    /// </summary>
    public sealed record MapQueueDef
    {
        /// <summary>
        /// The slots of a full group: each a role (a "Queue slot roles" term: a job role, or <c>any</c>) and how many. No role twice; the counts add up to no
        /// more than the map's <c>max_players</c> and the party size.
        /// </summary>
        public System.Collections.Generic.IReadOnlyList<QueueSlotDef> Composition { get; init; } = System.Array.Empty<QueueSlotDef>();

        /// <summary>The lowest base level that may queue. Default 1.</summary>
        public int MinLevel { get; init; } = 1;

        /// <summary>The highest base level that may queue; 0 (default): no upper end.</summary>
        public int MaxLevel { get; init; }
    }

    /// <summary>One line of a queue's composition (T-1021).</summary>
    public sealed record QueueSlotDef
    {
        /// <summary>A "Queue slot roles" term.</summary>
        public string Role { get; init; } = string.Empty;

        /// <summary>How many of it a full group has, 1 or more.</summary>
        public int Count { get; init; } = 1;
    }
}

namespace Game.Shared.Definitions
{
    /// <summary>A cell of another map (T-1020, <c>MapDef.exit</c>).</summary>
    public sealed record MapExitDef
    {
        /// <summary>The map (<c>map.*</c>): a shared one.</summary>
        public string MapId { get; init; } = string.Empty;

        /// <summary>Column, counted from the west edge.</summary>
        public int X { get; init; }

        /// <summary>Row, counted from the north edge.</summary>
        public int Y { get; init; }
    }

    /// <summary>A cell position in content (<c>x</c>, <c>y</c>; <c>(0, 0)</c> is the north-west corner of the map's grid).</summary>
    public sealed record CellDef
    {
        /// <summary>Column, counted from the west edge.</summary>
        public int X { get; init; }

        /// <summary>Row, counted from the north edge.</summary>
        public int Y { get; init; }
    }
}
