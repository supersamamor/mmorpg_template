using System.Collections.Generic;
using Game.Shared.Formulas;

namespace Game.Shared.Definitions
{
    /// <summary>
    /// The root of <c>content/balance.yaml</c>: tuning numbers and small formulas that are not per-entity stats
    /// (ARCHITECTURE §6.5). A single set per game, so it has no id. Progression and combat code reads its numbers
    /// from here instead of hardcoding them.
    /// </summary>
    public sealed record BalanceDef
    {
        /// <summary>Optional editor-facing name.</summary>
        public string? Name { get; init; }

        /// <summary>Display name of the currency (engine id <c>currency</c>), as the client shows it. Cosmetic: no code reads it as logic.</summary>
        public string CurrencyName { get; init; } = "crowns";

        /// <summary>
        /// Display name of the premium currency (engine id <c>premium_currency</c>, T-1053, ADR-008 R9-R11): the account's currency bought at a store or earned, never pesos. Cosmetic: no code
        /// reads it as logic.
        /// </summary>
        public string PremiumCurrencyName { get; init; } = "credits";

        /// <summary>Stat point, skill point and level cap numbers.</summary>
        public ProgressionBalanceDef Progression { get; init; } = new ProgressionBalanceDef();

        /// <summary>Damage and chance clamps applied after the combat formulas.</summary>
        public CombatBalanceDef Combat { get; init; } = new CombatBalanceDef();

        /// <summary>Limits on path searches (grid movement, ARCHITECTURE §4).</summary>
        public MovementBalanceDef Movement { get; init; } = new MovementBalanceDef();

        /// <summary>Area of interest: which entities each observer is sent (ARCHITECTURE §3).</summary>
        public AoiBalanceDef Aoi { get; init; } = new AoiBalanceDef();

        /// <summary>Where and as what a newly created character starts (the server's player join, T-205).</summary>
        public NewCharacterBalanceDef NewCharacter { get; init; } = new NewCharacterBalanceDef();

        /// <summary>Monster behavior timings shared by every monster (ARCHITECTURE §6.6); per-monster ranges are in <see cref="MonsterAiDef"/>.</summary>
        public AiBalanceDef Ai { get; init; } = new AiBalanceDef();

        /// <summary>What happens when a player dies and respawns (the server's combat loop).</summary>
        public DeathBalanceDef Death { get; init; } = new DeathBalanceDef();

        /// <summary>Ground items a monster drops: where they land, who may take them and how long they stay.</summary>
        public LootBalanceDef Loot { get; init; } = new LootBalanceDef();

        /// <summary>Natural HP and SP regeneration.</summary>
        public RegenBalanceDef Regen { get; init; } = new RegenBalanceDef();

        /// <summary>A character's inventory: entry count, weight thresholds, pick-up range, dropped items and two-handed weapons (ARCHITECTURE §6.8).</summary>
        public InventoryBalanceDef Inventory { get; init; } = new InventoryBalanceDef();

        /// <summary>Talking to NPCs and the services they open (T-601, ARCHITECTURE §6.4).</summary>
        public DialogueBalanceDef Dialogue { get; init; } = new DialogueBalanceDef();

        /// <summary>Quests (T-602, ARCHITECTURE §6.4).</summary>
        public QuestBalanceDef Quests { get; init; } = new QuestBalanceDef();

        /// <summary>Shops (T-603, ARCHITECTURE §6.8).</summary>
        public ShopBalanceDef Shop { get; init; } = new ShopBalanceDef();

        /// <summary>Character slots and what a character may be called (T-701, ARCHITECTURE §10).</summary>
        public CharactersBalanceDef Characters { get; init; } = new CharactersBalanceDef();

        /// <summary>Quest autopilot (T-604, ARCHITECTURE §6.4.2).</summary>
        public AutopilotBalanceDef Autopilot { get; init; } = new AutopilotBalanceDef();

        /// <summary>Auto-battle, the autopilot's second mode (T-811, ARCHITECTURE §6.4.3).</summary>
        public AutoBattleBalanceDef AutoBattle { get; init; } = new AutoBattleBalanceDef();

        /// <summary>Support mode, the autopilot's third mode: follow a party member, heal and buff the party (T-1097, ARCHITECTURE §6.4.4).</summary>
        public SupportBalanceDef Support { get; init; } = new SupportBalanceDef();

        /// <summary>Parties (T-902, ARCHITECTURE §6.9).</summary>
        public PartyBalanceDef Party { get; init; } = new PartyBalanceDef();

        /// <summary>Player trade (T-903, ARCHITECTURE §6.10).</summary>
        public TradeBalanceDef Trade { get; init; } = new TradeBalanceDef();

        /// <summary>Guilds (T-904, ARCHITECTURE §6.11).</summary>
        public GuildBalanceDef Guild { get; init; } = new GuildBalanceDef();

        /// <summary>Personal storage at an NPC (T-818, ARCHITECTURE §6.8.1).</summary>
        public StorageBalanceDef Storage { get; init; } = new StorageBalanceDef();

        /// <summary>The world list (ADR-004, T-819, ARCHITECTURE §10.2 "Worlds").</summary>
        public WorldsBalanceDef Worlds { get; init; } = new WorldsBalanceDef();

        /// <summary>Triggers (T-1006, ARCHITECTURE §6.3): how many may fire per tick and how far a <c>party</c> target reaches.</summary>
        public TriggerBalanceDef Triggers { get; init; } = new TriggerBalanceDef();

        /// <summary>Player skills (T-1006, ARCHITECTURE §6.5): the bounds of <c>cooldown_mod</c> and <c>sp_cost_mod</c>.</summary>
        public SkillBalanceDef Skills { get; init; } = new SkillBalanceDef();

        /// <summary>Auras (T-1007, ARCHITECTURE §6.3): how often coverage is refreshed and the two caps.</summary>
        public AuraBalanceDef Auras { get; init; } = new AuraBalanceDef();

        /// <summary>Ground zones (T-1008, ARCHITECTURE §6.3): how many may lie on a map and how big and long-lived one may be.</summary>
        public ZoneBalanceDef Zones { get; init; } = new ZoneBalanceDef();

        /// <summary>The server's calendar (T-1014, ARCHITECTURE §6.12): its time zone, when a game day and a game week begin, and how often the wall clock is looked at.</summary>
        public CalendarBalanceDef Calendar { get; init; } = new CalendarBalanceDef();

        /// <summary>Live events (T-1015, ARCHITECTURE §6.13): how much the bonuses of the events active at once may add up to.</summary>
        public LiveEventBalanceDef Events { get; init; } = new LiveEventBalanceDef();

        /// <summary>The duo bond (T-1019): profile cards, the bond, affinity and what its levels unlock.</summary>
        public DuoBalanceDef Duo { get; init; } = new DuoBalanceDef();

        /// <summary>The dungeon queue (T-1021, ARCHITECTURE §5.3.2): the confirm and enter times, and the bonus of the roles in short supply.</summary>
        public QueueBalanceDef Queue { get; init; } = new QueueBalanceDef();

        /// <summary>Vending stalls (T-1024, ARCHITECTURE §6.18): who may open one, how much it may list and for how much, the fee and the tax, and how long it stands without its owner.</summary>
        public VendingBalanceDef Vending { get; init; } = new VendingBalanceDef();

        /// <summary>Channels of hub maps (T-1025, ARCHITECTURE §5.3.3): how soon a player may switch again, when an empty extra channel closes, how long a channel is remembered.</summary>
        public ChannelsBalanceDef Channels { get; init; } = new ChannelsBalanceDef();

        /// <summary>Guild wars (T-1026, ARCHITECTURE §6.19): the one PvP damage scale and what a rematch pays. The wars themselves are <c>content/wars/</c>.</summary>
        public WarBalanceDef War { get; init; } = new WarBalanceDef();
    }

    /// <summary>
    /// Channels (T-1025): the <c>channels</c> section of <c>balance.yaml</c>. Which maps have channels, how many and how full is on each map
    /// (<c>MapDef.channels</c>).
    /// </summary>
    public sealed record ChannelsBalanceDef
    {
        /// <summary>The longest any of the three times may be, in seconds: a day.</summary>
        public const int LongestSeconds = 86_400;

        /// <summary>Seconds between two channel switches of one character (0 to <see cref="LongestSeconds"/>). Default 30.</summary>
        public int SwitchCooldownSeconds { get; init; } = 30;

        /// <summary>How long a channel other than the first stays open with nobody in it, in seconds (1 to <see cref="LongestSeconds"/>). Default 300.</summary>
        public int EmptyCloseSeconds { get; init; } = 300;

        /// <summary>
        /// How long the channel a character left the world on is remembered, in seconds (0 to <see cref="LongestSeconds"/>): a login within that time goes back
        /// to it when it is still open and has room. 0: never. Default 1800.
        /// </summary>
        public int RememberSeconds { get; init; } = 1800;
    }

    /// <summary>
    /// Vending stalls (T-1024): the <c>vending</c> section of <c>balance.yaml</c>. The rules a player meets; how often an account may open stalls and buy is server
    /// configuration (<c>GAME_VENDING_*</c>). Where stalls may stand is the maps' (<c>stall</c> zones).
    /// </summary>
    public sealed record VendingBalanceDef
    {
        /// <summary>The largest <see cref="MaxUnitPrice"/> and <see cref="MaxStallValue"/> a content set may ask for: what a shop's price may be.</summary>
        public const long LargestPrice = Game.Shared.Shop.ShopRules.MaxUnitPrice;

        /// <summary>The base level a character needs to open a stall. At least 1.</summary>
        public int MinBaseLevel { get; init; } = 1;

        /// <summary>Most listings (bag entries, whole or part of a stack) one stall holds. At least 1.</summary>
        public int MaxListings { get; init; } = 12;

        /// <summary>The highest unit price of a listing: a limit on what one sale can move between two characters. From 1 to <see cref="LargestPrice"/>.</summary>
        public long MaxUnitPrice { get; init; } = 10_000_000;

        /// <summary>The most all listings of one stall may be worth together (price × quantity, summed). From <see cref="MaxUnitPrice"/> to <see cref="LargestPrice"/>.</summary>
        public long MaxStallValue { get; init; } = 50_000_000;

        /// <summary>Currency taken when a stall opens, whatever it lists: a currency sink. 0 or more.</summary>
        public long OpenFee { get; init; }

        /// <summary>The share of every sale that is destroyed, in whole percent of the price, rounded down: the seller is credited the rest. 0 to 100.</summary>
        public int TaxPercent { get; init; }

        /// <summary>A buyer reads and buys from a stall while at most this many cells from it (Chebyshev), on the same map instance. At least 1.</summary>
        public int Range { get; init; } = 3;

        /// <summary>How long a stall stands while its owner is away (its session ended), in seconds; then it closes and the character leaves the world. Above 0.</summary>
        public int OfflineLimitSeconds { get; init; } = 28_800;
    }

    /// <summary>
    /// The dungeon queue's numbers (T-1021): the <c>queue</c> section of <c>balance.yaml</c>. Which maps have a queue and what a group is made of is on each map
    /// (<c>MapDef.queue</c>).
    /// </summary>
    public sealed record QueueBalanceDef
    {
        /// <summary>How long every member of a found group has to confirm, in milliseconds (5000 to 300000). Default 30000.</summary>
        public int ConfirmTimeoutMs { get; init; } = 30000;

        /// <summary>
        /// How long a confirmed member has to be taken in, in milliseconds (5000 to 600000): it is sent as soon as it is alive and out of combat; after this it
        /// is not sent any more (it may walk in), and a short-role bonus it has not carried inside by then is lost. Default 60000.
        /// </summary>
        public int EnterTimeoutMs { get; init; } = 60000;

        /// <summary>What a character that queued as a role in short supply carries on the run it is matched into, or null (default): nothing.</summary>
        public ShortRoleBonusDef? ShortRoleBonus { get; init; }
    }

    /// <summary>
    /// The bonus of the roles in short supply (T-1021, <c>queue.short_role_bonus</c>). A role is short in a dungeon's queue while its share of the characters
    /// queued for that dungeon is below its share of the composition (always while none of it is queued). The bonuses are live-event bonuses for one character
    /// on one run: added to the events' and cut at the same <c>events.max_bonus_percent</c>.
    /// </summary>
    public sealed record ShortRoleBonusDef
    {
        /// <summary>Display name, shown on the queue's role marks and on the carrier's screen.</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>One line telling the player what it is.</summary>
        public string? Description { get; init; }

        /// <summary>The bonuses: <c>currency</c> and <c>drop_rate</c> only ("Bonus kinds"), each once, 1 to 1000 percent.</summary>
        public System.Collections.Generic.IReadOnlyList<LiveEventBonusDef> Bonuses { get; init; } = System.Array.Empty<LiveEventBonusDef>();
    }

    /// <summary>
    /// Ground zones (T-1008): the <c>zones</c> section of <c>balance.yaml</c>, the limits of what the effect <c>zone</c> leaves on a map. The
    /// two counts are a safety net at run time (past one, the oldest zone ends); the radius and the duration are checked at load and clamped
    /// when a formula goes over.
    /// </summary>
    public sealed record ZoneBalanceDef
    {
        /// <summary>Most ground zones one caster has lying on a map instance; placing one more ends its oldest (<c>replaced</c>). At least 1.</summary>
        public int MaxPerCaster { get; init; } = 3;

        /// <summary>Most ground zones on one map instance; placing one more ends the instance's oldest (<c>replaced</c>). At least 1.</summary>
        public int MaxPerInstance { get; init; } = 64;

        /// <summary>The largest <c>radius</c> a <c>zone</c> effect may have, in cells. 0 or more.</summary>
        public int MaxRadius { get; init; } = 6;

        /// <summary>The longest a ground zone stays once armed, and the longest <c>arm_delay_ms</c>, in milliseconds. At least 1.</summary>
        public int MaxDurationMs { get; init; } = 60000;
    }

    /// <summary>
    /// Auras (T-1007): the <c>auras</c> section of <c>balance.yaml</c>. The caps are a safety net, not a rule a player meets: what is over a cap
    /// is left out, in the fixed order the aura system works in.
    /// </summary>
    public sealed record AuraBalanceDef
    {
        /// <summary>Coverage is worked out again every this many ticks (and on the tick after a bearer died, left, learned or lost an aura). At least 1.</summary>
        public int RefreshTicks { get; init; } = 5;

        /// <summary>Most auras one bearer has active, its learned skills' first, then its statuses'. At least 1.</summary>
        public int MaxPerBearer { get; init; } = 4;

        /// <summary>Most entities one aura covers, the bearer first (a <c>party</c> aura), then the nearest. At least 1.</summary>
        public int MaxTargets { get; init; } = 32;
    }

    /// <summary>
    /// Triggers (T-1006): the <c>triggers</c> section of <c>balance.yaml</c>. The caps are a safety net, not a rule a player meets: a trigger past
    /// a cap is dropped for that tick (never queued), in the fixed order the trigger system fires in.
    /// </summary>
    public sealed record TriggerBalanceDef
    {
        /// <summary>Most triggers one owner fires in one tick. At least 1.</summary>
        public int MaxPerOwnerPerTick { get; init; } = 8;

        /// <summary>Most triggers one map instance fires in one tick, all owners together. At least 1.</summary>
        public int MaxPerInstancePerTick { get; init; } = 256;

        /// <summary>
        /// A trigger with <c>target: party</c> reaches the owner's party members who are alive, on its map instance and at most this many cells
        /// (Chebyshev) from the owner. 0 or more.
        /// </summary>
        public int PartyRange { get; init; } = 12;
    }

    /// <summary>
    /// Player skills (T-1006): the <c>skills</c> section of <c>balance.yaml</c>. The stats <c>cooldown_mod</c> and <c>sp_cost_mod</c> are percent
    /// points on a skill's cooldown and SP cost; they count only within these bounds, so neither can go below 0 or grow without end.
    /// </summary>
    public sealed record SkillBalanceDef
    {
        /// <summary>The lowest <c>cooldown_mod</c> that counts, in percent points: -100 (a cooldown of 0) to 0.</summary>
        public int CooldownModMin { get; init; } = -100;

        /// <summary>The highest <c>cooldown_mod</c> that counts, in percent points: 0 or more.</summary>
        public int CooldownModMax { get; init; } = 1000;

        /// <summary>The lowest <c>sp_cost_mod</c> that counts, in percent points: -100 (free) to 0.</summary>
        public int SpCostModMin { get; init; } = -100;

        /// <summary>The highest <c>sp_cost_mod</c> that counts, in percent points: 0 or more.</summary>
        public int SpCostModMax { get; init; } = 1000;
    }

    /// <summary>
    /// The world list (ADR-004, T-819): the <c>worlds</c> section of <c>balance.yaml</c>. What a player reads on the server select: each world's status term (VOCABULARY.md "World statuses"),
    /// and the name of a world started without <c>--world-name</c>. Which worlds exist, their ids, addresses and player limits are operations configuration (<c>--world-*</c>,
    /// <c>--net-max-sessions</c>), never content.
    /// </summary>
    public sealed record WorldsBalanceDef
    {
        /// <summary>The name players see for a world started without <c>--world-name</c> (world <c>main</c> of a single-world deployment). 1 to 20 characters.</summary>
        public string DefaultName { get; init; } = "Main";

        /// <summary>A world with players at or above this percent of its player limit is <c>busy</c> (below the limit). 1 to 99.</summary>
        public int BusyPercent { get; init; } = 75;

        /// <summary>
        /// A world whose row the database has not seen refreshed for this long is <c>offline</c>, in milliseconds; a world refreshes it every <c>--world-heartbeat-ms</c>, which must stay below
        /// it. Also how long a second process with the same world id waits for the first one's row to go stale. 2,000 to 600,000.
        /// </summary>
        public int OfflineAfterMs { get; init; } = 15_000;
    }

    /// <summary>
    /// Personal storage (T-818): the <c>storage</c> section of <c>balance.yaml</c>. The storage is the account's, opened at an NPC's <c>storage</c> service. It counts entries, never weight:
    /// a stack is one entry (stacks by the bag's rules: <c>max_stack</c>, cards and refine level), and what it holds weighs nothing until it is back in a bag.
    /// </summary>
    public sealed record StorageBalanceDef
    {
        /// <summary>Most entries the storage holds (moves under way count). At least 1, at most 500.</summary>
        public int MaxEntries { get; init; } = 100;

        /// <summary>Most currency the storage holds (deposits under way count). At least 0.</summary>
        public long MaxCurrency { get; init; } = 1_000_000_000;

        /// <summary>Currency taken each time a storage service opens (0 for free), in the same transaction as the dialogue choice that opens it. At least 0.</summary>
        public long OpenFee { get; init; }
    }

    /// <summary>
    /// Guilds (T-904): the <c>guild</c> section of <c>balance.yaml</c>. The rules a player meets: what a name may be, what founding costs, how many fit, how long an invite waits, the ranks a
    /// new guild starts with, and which of the theme's asset keys are emblems. How long the notice may be and how often guild intents may come are server configuration (<c>--guild-</c>).
    /// </summary>
    public sealed record GuildBalanceDef
    {
        /// <summary>Shortest guild name, at least 1. The letters are those of character names (<c>characters.name_letters</c>).</summary>
        public int NameMinLength { get; init; } = 3;

        /// <summary>Longest guild name, at least <see cref="NameMinLength"/> and at most 32 (the database column).</summary>
        public int NameMaxLength { get; init; } = 20;

        /// <summary>Separators a guild name may use besides those of character names (<c>characters.name_separators</c>): single characters between two letters, such as a space.</summary>
        public IReadOnlyList<string> NameSeparators { get; init; } = Empty.List<string>();

        /// <summary>What founding costs, or null for nothing.</summary>
        public GuildCostDef? FoundCost { get; init; }

        /// <summary>Most members of one guild, the leader included. At least 2.</summary>
        public int MaxMembers { get; init; } = 30;

        /// <summary>Most ranks, the leader's included. At least 2 (the leader and one more).</summary>
        public int MaxRanks { get; init; } = 6;

        /// <summary>Longest rank name. At least 1, at most 32.</summary>
        public int RankNameMaxLength { get; init; } = 16;

        /// <summary>How long an invite waits for an answer, in milliseconds. Above 0.</summary>
        public int InviteTimeoutMs { get; init; } = 30_000;

        /// <summary>The ranks a new guild starts with, the leader's first; at least two, at most <see cref="MaxRanks"/>. New members join at the last.</summary>
        public IReadOnlyList<GuildRankDef> DefaultRanks { get; init; } = Empty.List<GuildRankDef>();

        /// <summary>The emblems a founder chooses from: asset keys of the theme (rule 3), at least one. Never uploaded.</summary>
        public IReadOnlyList<string> Emblems { get; init; } = Empty.List<string>();

        /// <summary>The guild's shared storage (T-905).</summary>
        public GuildStorageDef Storage { get; init; } = new GuildStorageDef();
    }

    /// <summary>A guild's shared storage (T-905, ARCHITECTURE §6.11): how many entries and how much currency it holds, and how long its log keeps a move.</summary>
    public sealed record GuildStorageDef
    {
        /// <summary>Most entries the storage holds (moves under way count). At least 1, at most 500.</summary>
        public int MaxEntries { get; init; } = 50;

        /// <summary>Most currency the storage holds (deposits under way count). At least 0.</summary>
        public long MaxCurrency { get; init; } = 1_000_000_000;

        /// <summary>Days a move stays in the log. At least 1.</summary>
        public int LogDays { get; init; } = 30;

        /// <summary>Most log lines one storage message carries, newest first. At least 1, at most 200.</summary>
        public int LogShown { get; init; } = 50;
    }

    /// <summary>What founding a guild costs (T-904): currency, units of one item, or both; taken in the same transaction that makes the guild.</summary>
    public sealed record GuildCostDef
    {
        /// <summary>Currency taken; 0 or more.</summary>
        public long Currency { get; init; }

        /// <summary>An item taken, or null.</summary>
        public string? ItemId { get; init; }

        /// <summary>Units of <see cref="ItemId"/> taken; at least 1 when it is set.</summary>
        public int Quantity { get; init; } = 1;
    }

    /// <summary>One rank of a new guild (T-904): its name and its "Guild permissions" terms.</summary>
    public sealed record GuildRankDef
    {
        /// <summary>The rank's name, as members see it.</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>What it may do ("Guild permissions"); the leader's holds all whatever it lists.</summary>
        public IReadOnlyList<string> Permissions { get; init; } = Empty.List<string>();
    }

    /// <summary>
    /// Player trade (T-903): the <c>trade</c> section of <c>balance.yaml</c>. The rules a player meets: how near two must stand, how long an ask waits, how much one side may offer. How often
    /// an account may ask is server configuration (<c>--trade-</c>).
    /// </summary>
    public sealed record TradeBalanceDef
    {
        /// <summary>Two may trade while at most this many cells apart (Chebyshev), on the same map instance; farther, the trade ends <c>too_far</c>. At least 1.</summary>
        public int Range { get; init; } = 4;

        /// <summary>How long an ask waits for an answer, in milliseconds; then it expires and both are told. Above 0.</summary>
        public int AskTimeoutMs { get; init; } = 20_000;

        /// <summary>Most inventory entries one side may offer (whole entries or parts of stacks; currency does not count). At least 1.</summary>
        public int MaxEntries { get; init; } = 10;
    }

    /// <summary>
    /// Parties (T-902): the <c>party</c> section of <c>balance.yaml</c>. The game rules a player meets: how many may share, how long an invite waits, who shares a kill. How the EXP is
    /// split is <c>formulas.yaml</c> <c>party_exp</c>; how often invites may be sent and members' bars refresh is server configuration (<c>--party-</c>).
    /// </summary>
    public sealed record PartyBalanceDef
    {
        /// <summary>Most members of one party, the leader included. At least 2.</summary>
        public int MaxMembers { get; init; } = 5;

        /// <summary>How long an invite waits for an answer, in milliseconds; then it expires and the inviter is told. Above 0.</summary>
        public int InviteTimeoutMs { get; init; } = 30_000;

        /// <summary>
        /// A member shares a monster's EXP when it is alive, on the map instance of the kill and at most this many cells (Chebyshev) from the death cell. 0 or more.
        /// </summary>
        public int ExpRange { get; init; } = 12;

        /// <summary>A member's <c>kill</c> quest objectives count a party member's kill when it is alive, on the map instance and at most this many cells from the death cell. 0 or more.</summary>
        public int KillCreditRange { get; init; } = 12;

        /// <summary>
        /// The level-gap rule: when the base levels of the members who would share differ by more than this, the party does not share that kill: its damage dealers split their part by
        /// damage, as without a party. 0 or more.
        /// </summary>
        public int ExpLevelGap { get; init; } = 15;
    }

    /// <summary>Character slots and names (T-701): the <c>characters</c> section of <c>balance.yaml</c>. Whether a name is free is decided by the database.</summary>
    public sealed record CharactersBalanceDef
    {
        /// <summary>Most characters an account has at once (deleted ones do not count). At least 1.</summary>
        public int MaxSlots { get; init; } = 3;

        /// <summary>Shortest name, at least 1.</summary>
        public int NameMinLength { get; init; } = 3;

        /// <summary>Longest name, at least <see cref="NameMinLength"/> and at most 32.</summary>
        public int NameMaxLength { get; init; } = 16;

        /// <summary>Letters a name may use: single characters (<c>x</c>) and ranges (<c>a-z</c>). Names that differ only in letter case are the same name.</summary>
        public IReadOnlyList<string> NameLetters { get; init; } = new[] { "a-z", "A-Z" };

        /// <summary>Single characters allowed between two letters only: never first, last, or two in a row.</summary>
        public IReadOnlyList<string> NameSeparators { get; init; } = Empty.List<string>();
    }

    /// <summary>Quests (T-602): the <c>quests</c> section of <c>balance.yaml</c>.</summary>
    public sealed record QuestBalanceDef
    {
        /// <summary>Most quests a character may have active at once; a start beyond it is refused <c>too_many_active</c>. At least 1.</summary>
        public int MaxActive { get; init; } = 10;
    }

    /// <summary>Player death and respawn. Percentages are whole-number percents (50 means half).</summary>
    public sealed record DeathBalanceDef
    {
        /// <summary>Share of <c>max_hp</c> a player respawns with, in percent (1–100). Rounded down, at least 1 HP.</summary>
        public int RespawnHpPercent { get; init; }

        /// <summary>
        /// Base EXP lost on death, in percent of the current base level's requirement (0 = no penalty). Rounded down; never takes EXP below
        /// 0, so a character never loses a level. Nothing is lost at the max level, where EXP is always 0.
        /// </summary>
        public int ExpPenaltyPercent { get; init; }

        /// <summary>
        /// How long a dead monster stays in the world (<c>Dead</c>, not targetable) before it is despawned, so clients can play its death
        /// animation. Simulated milliseconds from the tick it died in; 0 despawns it on the next tick. The monster's respawn timer counts
        /// from the death, not from the despawn.
        /// </summary>
        public int CorpseMs { get; init; }
    }

    /// <summary>
    /// Natural regeneration of HP and SP. The rates are the derived stats <c>hp_regen</c> and <c>sp_regen</c> (points per second,
    /// <c>formulas.yaml</c>); this is only when it pauses.
    /// </summary>
    public sealed record RegenBalanceDef
    {
        /// <summary>
        /// An entity that deals or takes damage does not regenerate for this many simulated milliseconds afterwards (and the dead never do).
        /// </summary>
        public int OutOfCombatDelayMs { get; init; }
    }

    /// <summary>Ground items. Times are simulated milliseconds; distances are cells (Chebyshev).</summary>
    public sealed record LootBalanceDef
    {
        /// <summary>How long after the drop only the top damager may pick an item up; after that anyone may.</summary>
        public int PriorityMs { get; init; }

        /// <summary>How long a ground item stays before it disappears.</summary>
        public int LifetimeMs { get; init; }

        /// <summary>
        /// Drops land on a random walkable cell within this many cells of the death cell (0 = always the death cell). Never on a blocked cell.
        /// </summary>
        public int SpreadRadius { get; init; }
    }

    /// <summary>
    /// Monster AI timings and distances that are the same for every monster. Times are simulated milliseconds (the 10 Hz tick rounds them up
    /// to whole ticks), distances are cells. Per-monster numbers (aggressive, aggro and chase range, attack range, aspd) are monster data.
    /// </summary>
    public sealed record AiBalanceDef
    {
        /// <summary>How often an awake aggressive monster looks for a player to attack.</summary>
        public int ThinkIntervalMs { get; init; }

        /// <summary>Shortest pause an idle monster waits before it wanders again.</summary>
        public int WanderPauseMinMs { get; init; }

        /// <summary>Longest pause an idle monster waits before it wanders again (picked uniformly between min and max).</summary>
        public int WanderPauseMaxMs { get; init; }

        /// <summary>How far from its home cell (Chebyshev, in cells) a wandering monster may walk.</summary>
        public int WanderRadius { get; init; }

        /// <summary>Shortest time between two path searches of a chasing or returning monster.</summary>
        public int RepathIntervalMs { get; init; }

        /// <summary>A returning monster that is not home after this long is put back on its home cell.</summary>
        public int ReturnTimeoutMs { get; init; }

        /// <summary>
        /// A monster that gave up a chase and arrives home is healed to full HP when true (the damage-share table resets either way).
        /// Defaults to true: otherwise a monster could be worn down by hit-and-run.
        /// </summary>
        public bool HealOnReturn { get; init; } = true;
    }

    /// <summary>
    /// A new character's starting place and job. Its stats come from <see cref="ProgressionBalanceDef"/> (starting stat value and
    /// points, level 1/1) plus the job's stat bonuses; the job id is also what observers are shown it as (its display key).
    /// </summary>
    public sealed record NewCharacterBalanceDef
    {
        /// <summary>Map (<c>map.*</c>) a new character appears on.</summary>
        public string StartMapId { get; init; } = string.Empty;

        /// <summary>Start cell X on that map's logic grid; the cell must be walkable.</summary>
        public int StartX { get; init; }

        /// <summary>Start cell Y on that map's logic grid; the cell must be walkable.</summary>
        public int StartY { get; init; }

        /// <summary>Facing at the start, a <c>Directions</c> term (<c>n</c>, <c>ne</c>, ... <c>nw</c>).</summary>
        public string StartFacing { get; init; } = string.Empty;

        /// <summary>Job (<c>job.*</c>) a new character starts in.</summary>
        public string StartJobId { get; init; } = string.Empty;

        /// <summary>What a new character carries (and wears) when it first joins. Ids are validated at load. Empty means nothing.</summary>
        public IReadOnlyList<StartItemDef> StartItems { get; init; } = Empty.List<StartItemDef>();
    }

    /// <summary>One item a new character starts with.</summary>
    public sealed record StartItemDef
    {
        /// <summary>The item (<c>item.*</c>).</summary>
        public string ItemId { get; init; } = string.Empty;

        /// <summary>How many, at least 1. An equipment item becomes that many entries.</summary>
        public int Quantity { get; init; } = 1;

        /// <summary>True to wear it from the start (equipment only; the usual equip rules for the start job apply).</summary>
        public bool Equipped { get; init; }
    }

    /// <summary>
    /// The inventory (ARCHITECTURE §6.8). Weight is the sum of <c>weight × quantity</c> of every entry, worn ones included; the limit is the derived
    /// stat <c>weight_limit</c>. Percentages are whole-number percents of that limit.
    /// </summary>
    public sealed record InventoryBalanceDef
    {
        /// <summary>Most entries a character can hold (a stack counts once, each equipment item once, worn ones included).</summary>
        public int MaxEntries { get; init; }

        /// <summary>At or above this share of the weight limit natural HP and SP regeneration stops (<c>burdened</c>). 1–100.</summary>
        public int BurdenedPercent { get; init; }

        /// <summary>At or above this share the character also cannot attack (<c>overweight</c>). From <c>burdened_percent</c> to 100.</summary>
        public int OverweightPercent { get; init; }

        /// <summary>A player picks up a ground item within this many cells (Chebyshev) of it, walking there first. 0 or more.</summary>
        public int PickupRange { get; init; }

        /// <summary>How long an item a player dropped stays on the ground, in simulated milliseconds. Above 0.</summary>
        public int DroppedLifetimeMs { get; init; }

        /// <summary>
        /// Weapon types held in both hands (<c>WeaponTypes</c> terms): such a weapon in <c>weapon</c> also takes the <c>shield</c> slot, so equipping
        /// it takes a shield off, and equipping a shield takes it off.
        /// </summary>
        public IReadOnlyList<string> TwoHandedWeaponTypes { get; init; } = Empty.List<string>();

        /// <summary>The lowest <c>item_cooldown_mod</c> that counts, in percent points (T-1009): -100 (no cooldown) to 0.</summary>
        public int ItemCooldownModMin { get; init; } = -100;

        /// <summary>The highest <c>item_cooldown_mod</c> that counts, in percent points (T-1009): 0 or more.</summary>
        public int ItemCooldownModMax { get; init; } = 1000;
    }

    /// <summary>Progression numbers. The max base level is not stored here: it is the length of the base EXP table plus one.</summary>
    public sealed record ProgressionBalanceDef
    {
        /// <summary>EXP table (<c>exp.*</c>) for base levels. Its length sets the max base level (<see cref="ExpTableDef.Exp"/>).</summary>
        public string BaseExpTableId { get; init; } = string.Empty;

        /// <summary>Stat points awarded on reaching a base level. Variable: <c>base_level</c> (the level just reached).</summary>
        [Formula]
        public string StatPointsPerBaseLevel { get; init; } = string.Empty;

        /// <summary>Skill points awarded on reaching a job level. Variable: <c>job_level</c> (the level just reached).</summary>
        [Formula]
        public string SkillPointsPerJobLevel { get; init; } = string.Empty;

        /// <summary>Stat points a new character starts with.</summary>
        public int StartingStatPoints { get; init; }

        /// <summary>Value every primary stat starts at.</summary>
        public int StartingStatValue { get; init; }

        /// <summary>Highest value a primary stat can be raised to (by points, before equipment and buffs).</summary>
        public int MaxStatValue { get; init; }

        /// <summary>Stat points needed to raise a stat by one. Variable: <c>stat_value</c> (the stat's current value, before the raise).</summary>
        [Formula]
        public string StatPointCost { get; init; } = string.Empty;

        /// <summary>When a stat or skill reset (<c>reset_stats</c>, <c>reset_skills</c>) is free or refused (T-503).</summary>
        public ResetBalanceDef Reset { get; init; } = new ResetBalanceDef();
    }

    /// <summary>
    /// Rules for using a reset item (an item whose consumable effects include <c>reset_stats</c> or <c>reset_skills</c>). A refused use changes
    /// nothing and uses nothing up. There is no currency yet, so a reset costs the item itself.
    /// </summary>
    public sealed record ResetBalanceDef
    {
        /// <summary>
        /// A character below this base level resets for free: the item is not used up (its cooldown still runs). 0 means never free.
        /// </summary>
        public int FreeBelowBaseLevel { get; init; }

        /// <summary>True to refuse a reset while the character dealt or took damage within <c>regen.out_of_combat_delay_ms</c>.</summary>
        public bool RefuseInCombat { get; init; }

        /// <summary>True to refuse a reset while the character is dead.</summary>
        public bool RefuseWhenDead { get; init; }
    }

    /// <summary>
    /// Limits that keep one path search cheap. Both are in cells/nodes, never time, so they behave the same on every device.
    /// </summary>
    public sealed record MovementBalanceDef
    {
        /// <summary>Longest path, in cells (steps), a search may return; a longer route counts as "no path".</summary>
        public int MaxPathLength { get; init; }

        /// <summary>Most nodes a single search may expand before it gives up.</summary>
        public int MaxNodesExpanded { get; init; }
    }

    /// <summary>
    /// Area-of-interest numbers. The map is split into square buckets of <see cref="BucketSize"/> cells; an observer sees every entity
    /// whose bucket is within <see cref="ViewRadius"/> buckets (Chebyshev) of its own, so it sees at least
    /// <c>view_radius * bucket_size</c> cells in every direction.
    /// </summary>
    public sealed record AoiBalanceDef
    {
        /// <summary>Side of one AOI bucket, in cells.</summary>
        public int BucketSize { get; init; }

        /// <summary>How many buckets around its own an observer sees (Chebyshev distance in buckets).</summary>
        public int ViewRadius { get; init; }

        /// <summary>
        /// Most entities one observer sees from its window, itself included: the nearest, plus those always visible (itself, its attack
        /// target, its attackers), which are never cut.
        /// </summary>
        public int MaxVisible { get; init; }

        /// <summary>
        /// Ranks an entity already shown may slip before it is cut. A new entity enters at rank <c>max_visible - cap_hysteresis</c> or
        /// better; one already shown stays until it ranks past <c>max_visible</c> (nearest first, then lowest id). From 0 to below <c>max_visible</c>.
        /// </summary>
        public int CapHysteresis { get; init; }

        /// <summary>Slots of <c>max_visible</c> kept for the nearest monsters while there are that many. Slots a kind does not use go back to the others.</summary>
        public int CapReservedMonsters { get; init; }

        /// <summary>Slots of <c>max_visible</c> kept for the nearest NPCs while there are that many.</summary>
        public int CapReservedNpcs { get; init; }

        /// <summary>Slots of <c>max_visible</c> kept for the nearest ground items while there are that many; items the observer may pick up come first.</summary>
        public int CapReservedItems { get; init; }

        /// <summary>
        /// Ranks an entity already shown may slip past its kind's reservation, or past <c>cap_pinned_chasers</c>, and keep its slot. 0 or more.
        /// All three reservations together must leave at least one slot below the cutoff (<c>max_visible - cap_hysteresis</c>), for the observer itself.
        /// </summary>
        public int CapReservedMargin { get; init; }

        /// <summary>
        /// How many monsters chasing an observer, nearest first, are always visible to it before they have hit it. The others rank like any monster,
        /// so a long train cannot bypass the cap. 0 or more; with <c>cap_reserved_margin</c>, below <c>max_visible</c>.
        /// </summary>
        public int CapPinnedChasers { get; init; }
    }

    /// <summary>
    /// Combat clamps. Chances are probabilities on a 0–1 scale, the same scale as the hit and crit
    /// formulas of <see cref="FormulaSetDef"/>.
    /// </summary>
    public sealed record CombatBalanceDef
    {
        /// <summary>Lowest damage a hit that lands can deal.</summary>
        public int MinDamage { get; init; }

        /// <summary>Highest damage a single hit can deal.</summary>
        public int MaxDamage { get; init; }

        /// <summary>Lowest hit probability (0–1).</summary>
        public double MinHitChance { get; init; }

        /// <summary>Highest hit probability (0–1).</summary>
        public double MaxHitChance { get; init; }

        /// <summary>Lowest critical probability (0–1).</summary>
        public double MinCritChance { get; init; }

        /// <summary>Highest critical probability (0–1).</summary>
        public double MaxCritChance { get; init; }

        /// <summary>
        /// Damage multiplier on a critical hit, as a formula. Caster and <c>t_</c> variables are allowed
        /// (e.g. <c>1.5 + luk * 0.005</c>); a constant is fine.
        /// </summary>
        [Formula]
        public string CritMultiplier { get; init; } = string.Empty;

        /// <summary>A player's auto-attack range in cells (Chebyshev) while unarmed. An equipped weapon uses its own <c>attack_range</c> instead.</summary>
        public int PlayerAttackRange { get; init; }

        /// <summary>Shortest time between two path searches of a player walking into attack range of its target.</summary>
        public int PlayerRepathIntervalMs { get; init; }
    }
}
