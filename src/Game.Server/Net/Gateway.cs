using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using Game.Server.Hosting;
using Game.Server.Accounts;
using Game.Server.Chat;
using Game.Server.World;
using Game.Server.World.Aoi;
using Game.Server.World.Autopilot;
using Game.Server.World.Combat;
using Game.Server.World.Dialogue;
using Game.Server.World.Effects;
using Game.Server.World.Inventory;
using Game.Server.World.Quests;
using Game.Server.World.Saving;
using Game.Shared.Progression;
using Game.Shared.Protocol;
using Game.Shared.Time;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Server.World.Outfits;

namespace Game.Server.Net;

/// <summary>Gateway-wide counters. Thread-safe; read them any time.</summary>
public sealed class GatewayStats
{
    private readonly ConcurrentDictionary<string, long> _byes = new(StringComparer.Ordinal);
    private long _accepted, _bytesIn, _messagesIn, _bytesOut, _messagesOut, _rateLimited, _intentsRefused, _sinkTicks, _sinkCalls, _wireOut;

    /// <summary>Connections accepted.</summary>
    public long Accepted => Interlocked.Read(ref _accepted);

    /// <summary>Client message bytes received.</summary>
    public long BytesIn => Interlocked.Read(ref _bytesIn);

    /// <summary>Client messages received.</summary>
    public long MessagesIn => Interlocked.Read(ref _messagesIn);

    /// <summary>Message bytes handed to sockets.</summary>
    public long BytesOut => Interlocked.Read(ref _bytesOut);

    /// <summary>Messages handed to sockets.</summary>
    public long MessagesOut => Interlocked.Read(ref _messagesOut);

    /// <summary>
    /// Bytes written to client sockets: TLS records or WebSocket frames (compressed when permessage-deflate is on), HTTP upgrade responses
    /// included. What a phone actually downloads; compare with <see cref="BytesOut"/> (JSON payloads).
    /// </summary>
    public long WireBytesOut => Interlocked.Read(ref _wireOut);

    /// <summary>Client messages dropped by the rate limit.</summary>
    public long RateLimited => Interlocked.Read(ref _rateLimited);

    /// <summary>Intents the world refused (instance queue full, or the entity is gone).</summary>
    public long IntentsRefused => Interlocked.Read(ref _intentsRefused);

    /// <summary>Calls of the sessions' view sinks (snapshots and deltas).</summary>
    public long SinkCalls => Interlocked.Read(ref _sinkCalls);

    /// <summary>Total time spent in the view sinks on tick threads.</summary>
    public TimeSpan SinkTime => Stopwatch.GetElapsedTime(0, Interlocked.Read(ref _sinkTicks));

    /// <summary>Byes sent, by reason.</summary>
    public IReadOnlyDictionary<string, long> Byes => _byes;

    internal void CountAccepted() => Interlocked.Increment(ref _accepted);

    internal void CountInbound(int bytes)
    {
        Interlocked.Increment(ref _messagesIn);
        Interlocked.Add(ref _bytesIn, bytes);
    }

    internal void CountOutbound(int bytes)
    {
        Interlocked.Increment(ref _messagesOut);
        Interlocked.Add(ref _bytesOut, bytes);
    }

    internal void CountWireOut(int bytes) => Interlocked.Add(ref _wireOut, bytes);

    internal void CountRateLimited() => Interlocked.Increment(ref _rateLimited);

    internal void CountIntentRefused() => Interlocked.Increment(ref _intentsRefused);

    internal void CountBye(string reason) => _byes.AddOrUpdate(reason, 1, (_, n) => n + 1);

    internal void AddSinkTime(long stopwatchTicks)
    {
        Interlocked.Increment(ref _sinkCalls);
        Interlocked.Add(ref _sinkTicks, stopwatchTicks);
    }
}

/// <summary>
/// The network gateway (ARCHITECTURE §3, §10): turns WebSocket connections into <see cref="ClientSession"/>s, logs them in, puts their
/// characters into the world through the thread-safe <see cref="GameWorld.Spawn(EntityKind, string, GridCell, string, Action{Entity})"/>,
/// forwards their intents to the instance that holds the character, keeps a character whose connection dropped for the grace period so a
/// resume token can hand it to a new session, and removes it on <c>logout</c>, at the end of the grace period, or at shutdown (T-1024: a character whose vending
/// stall is open stays instead, as its stall, with no session and no grace period, until the stall closes or its player is back: <c>StartOfflineStall</c>). Owns no
/// socket listener: <see cref="GatewayHost"/> accepts connections and calls <see cref="RunSessionAsync"/>.
/// </summary>
/// <remarks>
/// Create it before the instances start ticking: the constructor subscribes to every instance's event bus (<c>MoveRejected</c> and a
/// player's <c>AttackRefused</c> → <c>rejected</c>; the owner-only combat messages from <c>AttackStopped</c>, <c>EntityDied</c>,
/// <c>PlayerRespawned</c>, <c>ExpGained</c>, <c>ExpLost</c> and <c>PlayerProgressed</c>; <c>EntityEnteredMap</c> / <c>EntityLeftMap</c> to track
/// characters). Those handlers run on tick threads and only look up a session, read its character's progression, queue bytes or queue intents.
/// <para>Every change to which session plays a character (join, resume and takeover, drop, logout, end of the grace period, shutdown)
/// happens under one lock, so a character never has two sessions and a resume never races its own expiry.</para>
/// </remarks>
public sealed class Gateway : IChatDirectory
{
    private readonly GameWorld _world;
    private readonly NewCharacters _start;
    private readonly ConcurrentDictionary<ClientSession, byte> _sessions = new();
    private readonly object _linkLock = new();
    private readonly ConcurrentDictionary<EntityId, CharacterLink> _links = new();
    private readonly ConcurrentDictionary<EntityId, IReadOnlyList<DerivedRecord>> _lastDerived = new();
    private readonly Dictionary<Guid, ClientSession> _accountSessions = new();   // the session each account last logged in with, while it is connected; under the link lock
    private readonly CharacterKeeper? _keeper;   // T-702: loads and saves the account's characters; null when they live in memory only
    private int _joining;   // logins accepted whose character is not linked yet (each holds a slot); under the link lock
    private readonly ResumeGuard _resumeGuard;
    private readonly CancellationTokenSource _stop = new();
    private Task? _sweeper;
    private volatile bool _shuttingDown;

    /// <summary>Creates the gateway for <paramref name="world"/> and subscribes to its instances' events.</summary>
    public Gateway(GameWorld world, NewCharacters start, GatewayOptions options, IClock clock, IServerLog log, string contentHash, ILoginService? login = null,
        ResumeTokens? tokens = null, OwnProgress? progress = null, OwnInventory? inventory = null, CharacterKeeper? keeper = null)
    {
        _world = world;
        _start = start;
        Options = options;
        Clock = clock;
        Log = log;
        ContentHash = contentHash;
        Tokens = tokens ?? new ResumeTokens();
        Login = login ?? new DevLogin(options.Development, options.MaxNameLength, Tokens);
        Progress = progress;
        Inventory = inventory;
        _keeper = keeper;
        _playerLimit = options.MaxSessions;
        if (keeper is not null) keeper.Saves.Lost += OnLost;
        _resumeGuard = new ResumeGuard(options);
        if (!world.TryGetInstance(start.MapId, out _)) throw new ArgumentException($"No instance for the start map '{start.MapId}'.", nameof(start));
        // T-1020: every instance there is, and every private instance made later (before its first tick).
        world.OnInstance(instance =>
        {
            var events = instance.Events;
            // T-1020, owner only: a warp into a private instance that was refused for a reason the player can act on (party too large, full, locked out, in combat, busy).
            events.Subscribe<WarpRejected>(e =>
            {
                if (Game.Shared.Vocabulary.InstanceReasons.All.Contains(e.Reason)) Owner(e.Entity)?.Post(new RejectedMessage(MessageTypes.Move, e.Reason, e.TargetCell));
            });
            events.Subscribe<MoveRejected>(OnMoveRejected);
            events.Subscribe<EntityEnteredMap>(OnEnteredMap);
            events.Subscribe<EntityLeftMap>(OnLeftMap);
            // Combat, owner only (ARCHITECTURE §10): what happened to the player's own character.
            events.Subscribe<AttackRefused>(e => Owner(e.Attacker)?.Post(new RejectedMessage(MessageTypes.Attack, e.Reason, null, e.Target.Value)));
            events.Subscribe<AttackStopped>(e => Owner(e.Attacker)?.Post(new AttackStoppedMessage(e.Target.Value, e.Reason)));
            events.Subscribe<EntityDied>(e =>
            {
                if (e.Kind == EntityKind.Player) Owner(e.Entity)?.Post(new YouDiedMessage(e.Killer?.Value));
            });
            events.Subscribe<PlayerRespawned>(e => Owner(e.Player)?.Post(new RespawnedMessage(e.MapId, e.Cell, e.Hp)));
            events.Subscribe<ExpGained>(e => PostExp(e.Player));
            events.Subscribe<ExpLost>(e => PostExp(e.Player));
            events.Subscribe<PlayerProgressed>(e => OnProgressed(instance.MapId, e));
            // Skills, owner only (T-502): refusals as rejected, the cooldown that starts, and the whole list after anything that changes it.
            events.Subscribe<SkillRefused>(e => Owner(e.Caster)?.Post(new RejectedMessage(MessageTypes.UseSkill, e.Reason, null, e.Target?.Value, Skill: e.SkillId)));
            events.Subscribe<SkillLearnRefused>(e => Owner(e.Player)?.Post(new RejectedMessage(MessageTypes.LearnSkill, e.Reason, null, Skill: e.SkillId)));
            events.Subscribe<JobChangeRefused>(e => Owner(e.Player)?.Post(new RejectedMessage(MessageTypes.ChangeJob, e.Reason, null, Skill: e.JobId)));
            // Stats (T-503), owner only: a refused raise as rejected, and the whole stats message after anything that changes it.
            events.Subscribe<StatRaiseRefused>(e => Owner(e.Player)?.Post(new RejectedMessage(MessageTypes.RaiseStat, e.Reason, null, Stat: e.Stat)));
            events.Subscribe<StatRaised>(e => PostStats(instance.MapId, e.Player));
            events.Subscribe<StatsReset>(e => PostStats(instance.MapId, e.Player));
            var statusPosts = new StatusPosts();
            events.Subscribe<StatusApplied>(e => OnStatusChanged(instance, e.Target, statusPosts));
            events.Subscribe<StatusExpired>(e => OnStatusChanged(instance, e.Target, statusPosts));
            events.Subscribe<StatusRemoved>(e => OnStatusChanged(instance, e.Target, statusPosts));
            events.Subscribe<SkillsReset>(e =>
            {
                PostSkills(instance.MapId, e.Player);
                PostStats(instance.MapId, e.Player);   // passives came off
            });
            events.Subscribe<SkillCooldownStarted>(e => Owner(e.Player)?.Post(new CooldownMessage(e.SkillId, e.Ms)));
            // Inventory, owner only: each change, each refine's outcome (after its change), and each refused item intent as rejected.
            events.Subscribe<InventoryChanged>(e =>
            {
                Owner(e.Player)?.Post(OwnInventory.Message(e, Inventory?.Crafters));
                if (e.Cause is Game.Shared.Vocabulary.InventoryChanges.Equipped or Game.Shared.Vocabulary.InventoryChanges.Unequipped or Game.Shared.Vocabulary.InventoryChanges.CardInserted or Game.Shared.Vocabulary.InventoryChanges.Refined)
                    PostStats(instance.MapId, e.Player);   // gear changes the derived stats
            });
            events.Subscribe<ItemRefined>(e => Owner(e.Player)?.Post(OwnInventory.Message(e)));
            events.Subscribe<ItemRefused>(e => Owner(e.Player)?.Post(new RejectedMessage(e.Intent, e.Reason, null, e.Target, e.EntryId, e.Slot, Item: e.ItemId)));
            // Dialogue (T-601), owner only: the node the player is at, how it ended, a service that opened, and a refused talk or choice as rejected.
            events.Subscribe<DialogueShown>(e => Owner(e.Player)?.Post(new DialogueMessage(e.Npc.Value, e.Speaker, e.Portrait, e.Text, e.Choices, e.More, e.WaitMs)));
            events.Subscribe<DialogueEnded>(e => Owner(e.Player)?.Post(new DialogueEndedMessage(e.Reason)));
            events.Subscribe<ServiceOpened>(e =>
            {
                Owner(e.Player)?.Post(new ServiceOpenedMessage(e.Service, e.Npc.Value));
                // T-818: a storage service's answer is the account's storage, read off the tick (after service_opened: a session's posts keep their order).
                if (e.Service == Game.Shared.Vocabulary.ServiceIds.Storage && Storage is { } storage && Owner(e.Player) is { } owner && ChatPeerOf(owner) is { } peer)
                    _ = Task.Run(() => storage.ShowAsync(peer, CancellationToken.None));
            });
            events.Subscribe<ShopOpened>(e => Owner(e.Player)?.Post(new ShopMessage(e.Npc.Value, e.ShopId, e.MaxQuantity, e.Stock, e.Sell)));
            events.Subscribe<DialogueRefused>(e => Owner(e.Player)?.Post(new RejectedMessage(e.Intent, e.Reason, null, e.Target)));
            // Quests (T-602), owner only: each change of one quest, a refused start or abandon as rejected, the whole log when the NPC markers change, and the
            // levels, points and skills a completed quest's rewards changed.
            events.Subscribe<QuestStarted>(e => Owner(e.Player)?.Post(new QuestMessage(Game.Shared.Vocabulary.QuestChanges.Accepted, e.QuestId, e.Entry)));
            events.Subscribe<QuestProgressed>(e => Owner(e.Player)?.Post(new QuestMessage(Game.Shared.Vocabulary.QuestChanges.Progress, e.QuestId, e.Entry)));
            events.Subscribe<QuestStepCompleted>(e => Owner(e.Player)?.Post(new QuestMessage(Game.Shared.Vocabulary.QuestChanges.StepDone, e.QuestId, e.Entry)));
            events.Subscribe<QuestCompleted>(e => Owner(e.Player)?.Post(new QuestMessage(Game.Shared.Vocabulary.QuestChanges.Completed, e.QuestId, null)));
            events.Subscribe<QuestAbandoned>(e => Owner(e.Player)?.Post(new QuestMessage(Game.Shared.Vocabulary.QuestChanges.Abandoned, e.QuestId, null)));
            events.Subscribe<QuestRefused>(e => Owner(e.Player)?.Post(new RejectedMessage(e.Intent, e.Reason, null, Quest: e.QuestId)));
            events.Subscribe<QuestMarkersChanged>(e => PostQuests(e.Player));
            // Autopilot (T-604), owner only: its status when it changes, and a refused start as rejected.
            events.Subscribe<AutopilotChanged>(e => Owner(e.Player)?.Post(AutopilotStatus(e.Status)));
            events.Subscribe<AutopilotRefused>(e => Owner(e.Player)?.Post(new RejectedMessage(MessageTypes.StartAutopilot, e.Reason, null, Skill: e.SkillId, Quest: e.QuestId)));
            // Outfits (T-708), owner only: the whole wardrobe after anything that changes it, and a refused set_outfit as rejected.
            events.Subscribe<OutfitGranted>(e => PostWardrobe(instance.MapId, e.Player));
            events.Subscribe<WardrobeChanged>(e => PostWardrobe(instance.MapId, e.Player));
            events.Subscribe<OutfitRefused>(e => Owner(e.Player)?.Post(new RejectedMessage(MessageTypes.SetOutfit, e.Reason, null, Slot: e.Slot, Item: e.Outfit)));
            // Trade (T-903): the ask to the asked, news about it, both offers to both sides after every change, how it ended, and a refused trade intent.
            events.Subscribe<Game.Server.World.Trade.TradeAsked>(e =>
                Owner(e.To)?.Post(new TradeAskedMessage(e.From.Value, NameOf(e.From), Math.Max(1, (e.ExpiresInMs + 999) / 1000))));
            events.Subscribe<Game.Server.World.Trade.TradeNoticed>(e => Owner(e.Player)?.Post(new TradeNoticeMessage(e.Notice, NameOf(e.Other))));
            events.Subscribe<Game.Server.World.Trade.TradeChanged>(e =>
            {
                Owner(e.A.Player)?.Post(new TradeMessage(e.B.Player.Value, NameOf(e.B.Player), e.Version, TradeSide(e.A), TradeSide(e.B)));
                Owner(e.B.Player)?.Post(new TradeMessage(e.A.Player.Value, NameOf(e.A.Player), e.Version, TradeSide(e.B), TradeSide(e.A)));
            });
            events.Subscribe<Game.Server.World.Trade.TradeClosed>(e => Owner(e.Player)?.Post(new TradeClosedMessage(e.Reason, NameOf(e.Partner), e.Own)));
            events.Subscribe<Game.Server.World.Trade.TradeRefused>(e => Owner(e.Player)?.Post(new TradeRefusedMessage(e.Intent, e.Reason)));
            // T-1015: the list of live events changed on this instance: every session playing on it gets the new list.
            events.Subscribe<Game.Server.World.LiveEvents.LiveEventStarted>(_ => PostEvents(instance));
            events.Subscribe<Game.Server.World.LiveEvents.LiveEventEnded>(_ => PostEvents(instance));
            // T-1016, owner only: the daily tracks after anything that changes them, and a refused claim or voucher as rejected.
            events.Subscribe<Game.Server.World.Tracks.TrackChanged>(e => Owner(e.Player)?.Post(e.Message));
            events.Subscribe<Game.Server.World.Tracks.TrackRefused>(e => Owner(e.Player)?.Post(new RejectedMessage(MessageTypes.TrackClaim, e.Reason, null)));
            // T-1023: the owner's risk mode and pouch, and a refused toggle (the mode id travels in the rejection's item field)
            events.Subscribe<Game.Server.World.RiskModes.RiskChanged>(e => Owner(e.Player)?.Post(e.Message));
            events.Subscribe<Game.Server.World.RiskModes.RiskModeRefused>(e => Owner(e.Player)?.Post(new RejectedMessage(MessageTypes.RiskToggle, e.Reason, null, Item: e.ModeId)));
            // Vending stalls (T-1024): which characters have one open (a session that ends then leaves the stall standing), the owner's own stall, a stall a buyer
            // looks at, and a refused stall intent as rejected.
            events.Subscribe<Game.Server.World.Vending.StallOpened>(e => OnStall(e.Player, open: true));
            events.Subscribe<Game.Server.World.Vending.StallClosed>(e => OnStall(e.Player, open: false));
            events.Subscribe<Game.Server.World.Vending.StallChanged>(e =>
                Owner(e.Player)?.Post(Game.Server.World.Vending.StallWire.Own(e.Stall, Inventory?.Crafters, e.Notice, e.Reason, e.Amount)));
            events.Subscribe<Game.Server.World.Vending.StallShown>(e =>
                Owner(e.Player)?.Post(Game.Server.World.Vending.StallWire.Shown(e.Seller, NameOf(e.Seller), e.Stall, Inventory?.Crafters)));
            events.Subscribe<Game.Server.World.Vending.StallRefused>(e => Owner(e.Player)?.Post(new RejectedMessage(e.Intent, e.Reason, null, e.Target, e.EntryId)));
            // Channels (T-1025), owner only: the list it asked for (or that follows a refused switch), and a refused channel intent as rejected.
            events.Subscribe<Game.Server.World.Channels.ChannelsShown>(e => Owner(e.Player)?.Post(e.Message));
            events.Subscribe<Game.Server.World.Channels.ChannelRefused>(e => Owner(e.Player)?.Post(new RejectedMessage(e.Intent, e.Reason, null)));
            // The duo bond (T-1019): a check-in, a teleport or a revive the tick refused, to its owner. Everything else of a bond is the duo service's to say.
            events.Subscribe<Game.Server.World.Duo.DuoRefused>(e =>
                Owner(e.Player)?.Post(new DuoRefusedMessage(e.Intent, e.Reason, e.RetryMs > 0 ? Math.Max(1, (e.RetryMs + 999) / 1000) : null)));
            events.Subscribe<QuestRewarded>(e =>
            {
                PostExp(e.Player);
                PostSkills(instance.MapId, e.Player);   // skill points, and a job the unlock opened
                PostStats(instance.MapId, e.Player);    // stat points
            });
        });
    }

    /// <summary>Chat (T-901): set once, before sessions arrive; null when the server has none (then chat messages are ignored).</summary>
    public ChatService? Chat { get; set; }

    /// <summary>The trade ask gate (T-903): set once, before sessions arrive; null asks go to the tick with no rate limit or block check (tests).</summary>
    public Game.Server.Trade.TradeGate? Trade { get; set; }

    /// <summary>The stall gate (T-1024): set once, before sessions arrive; null: stall intents go to the tick with no rate limit or block check (tests).</summary>
    public Game.Server.Vending.StallGate? Stalls { get; set; }

    /// <summary>The channel gate (T-1025): set once, before sessions arrive; null: channel intents go to the tick with no rate limit (tests).</summary>
    public Game.Server.Channels.ChannelGate? Channels { get; set; }

    /// <summary>Guilds (T-904): set once, before sessions arrive; null when the server has none (no database: then guild messages are ignored).</summary>
    public Game.Server.Guild.GuildService? Guild { get; set; }

    /// <summary>Personal storage (T-818): set once, before sessions arrive; null when the server has none (no database: then storage moves are ignored).</summary>
    public Game.Server.Storage.PersonalStorage? Storage { get; set; }

    /// <summary>Parties (T-902): set once, before sessions arrive; null when the server has none (then party messages are ignored).</summary>
    public Game.Server.Party.PartyService? Party { get; set; }

    /// <summary>
    /// The premium currency (T-1053): set once, before sessions arrive; null when the server has none. A game that starts has its account's balance read and sent (display only; the
    /// wallet's <c>PremiumBalanceChanged</c> comes back through <see cref="PostPremiumBalance"/>).
    /// </summary>
    public Game.Server.Premium.PremiumWallet? Premium { get; set; }

    /// <summary>The duo bond (T-1019): set once, before sessions arrive; null when the server has none (then duo messages are ignored).</summary>
    public Game.Server.Duo.DuoService? Duo { get; set; }

    /// <summary>The dungeon queue (T-1021): set once, before sessions arrive; null when the server has none (then queue messages are ignored).</summary>
    public Game.Server.DungeonQueue.QueueService? DungeonQueue { get; set; }

    /// <summary>Guild wars (T-1026): set once, before sessions arrive; null when the server has none (then war messages are ignored).</summary>
    public Game.Server.War.WarService? War { get; set; }

    /// <summary>
    /// The account's presence across worlds (T-819): set once, before sessions arrive, on a server with a database. A login writes it before its character is claimed, so the account's game
    /// on another world ends there; null (tests, no database) skips it.
    /// </summary>
    public Game.Server.Worlds.WorldPresence? Presence { get; set; }

    private int _playerLimit;   // T-819: the live player limit; written under the link lock, read anywhere

    /// <summary>
    /// The player limit in effect (ADR-004 point 10): <see cref="GatewayOptions.MaxSessions"/> at start, then whatever <see cref="SetPlayerLimit"/> made it. A new login on a server whose
    /// <see cref="SlotsInUse"/> has reached it gets <c>server_full</c>; a resume always gets in. Any thread.
    /// </summary>
    public int PlayerLimit => Volatile.Read(ref _playerLimit);

    /// <summary>
    /// Changes the player limit while the world runs (T-819; the admin API calls it, T-821). Zero or more; lowering it never ends a game: logins wait until the players held fall below it.
    /// Published in the world's row at the next heartbeat. Any thread.
    /// </summary>
    public void SetPlayerLimit(int limit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        int before;
        lock (_linkLock)
        {
            before = _playerLimit;
            Volatile.Write(ref _playerLimit, limit);
        }
        if (before != limit) Log.Info($"[net] the player limit is now {limit} (was {before}); {SlotsInUse} slot(s) in use.");
    }

    /// <summary>Where players' <c>exp</c> messages come from, or null when the gateway sends none (tests without combat).</summary>
    public OwnProgress? Progress { get; }

    /// <summary>Where players' own <c>inventory</c> messages come from, or null when the gateway sends none (tests without an inventory).</summary>
    public OwnInventory? Inventory { get; }

    /// <summary>The options it runs with.</summary>
    public GatewayOptions Options { get; }

    /// <summary>The clock for timeouts and rate limits.</summary>
    public IClock Clock { get; }

    /// <summary>The log.</summary>
    public IServerLog Log { get; }

    /// <summary>The server's content hash (ARCHITECTURE §5.4): sent in <c>welcome</c>; a client with another hash is told to update.</summary>
    public string ContentHash { get => Volatile.Read(ref _contentHash); private set => Volatile.Write(ref _contentHash, value); }

    private string _contentHash = "";

    /// <summary>The login in use (the dev stub unless one was given).</summary>
    public ILoginService Login { get; }

    /// <summary>The live resume tokens (in memory: a restart invalidates them all).</summary>
    public ResumeTokens Tokens { get; }

    /// <summary>Characters the gateway holds: played by a session or waiting in their grace period.</summary>
    public int CharacterCount => _links.Count;

    /// <summary>
    /// Slots in use for <see cref="PlayerLimit"/> (ADR-002 #56): characters held (played or in their grace period) plus logins
    /// still joining. A new login on a full server is refused; a resume is always let in (it reuses its character's slot).
    /// </summary>
    public int SlotsInUse
    {
        get { lock (_linkLock) return PlayersHeld() + _joining; }
    }

    /// <summary>Characters that hold a player slot: every one the gateway holds but the stalls whose owners are away (T-1024). Under the link lock.</summary>
    private int PlayersHeld()
    {
        var held = 0;
        foreach (var link in _links.Values)
            if (!link.OfflineStall) held++;
        return held;
    }

    /// <summary>Characters waiting in their grace period.</summary>
    public int CharactersInGrace => _links.Values.Count(l => l.InGrace && !l.OfflineStall);

    /// <summary>T-1024: characters that stand in the world as a vending stall with nobody playing them. They hold no player slot and count as online for nothing.</summary>
    public int OfflineStalls => _links.Values.Count(l => l.OfflineStall);

    /// <summary>True while the gateway holds the account's character with this permanent id: played, or in its grace period. Any thread.</summary>
    public bool HoldsCharacter(Guid characterId) => _links.Values.Any(l => l.CharacterId == characterId);

    /// <summary>T-1050: the gateway's link for the character with this permanent id (played, in its grace period, or standing as its stall), or null. Any thread.</summary>
    public CharacterLink? LinkOfCharacter(Guid characterId) => _links.Values.FirstOrDefault(l => l.CharacterId == characterId);

    /// <summary>The gateway's link for <paramref name="character"/>, or null when it does not hold it.</summary>
    public CharacterLink? LinkOf(EntityId character) => _links.TryGetValue(character, out var link) ? link : null;

    /// <summary>Counters.</summary>
    public GatewayStats Stats { get; } = new();

    /// <summary>Sessions currently connected (any state).</summary>
    public int SessionCount => _sessions.Count;

    /// <summary>The connected sessions right now.</summary>
    public IReadOnlyCollection<ClientSession> Sessions => _sessions.Keys.ToList();

    /// <summary>Starts the timeout sweeper (and the periodic stats log).</summary>
    public void Start()
    {
        if (_sweeper is not null) throw new InvalidOperationException("Already started.");
        _sweeper = SweepLoopAsync(_stop.Token);
    }

    /// <summary>
    /// Runs one connection to its end: the session's receive and send loops, then removal of its character. The caller owns accepting
    /// the socket and disposes nothing; the session closes and disposes it.
    /// </summary>
    public async Task RunSessionAsync(WebSocket socket, string peer)
    {
        Stats.CountAccepted();
        var session = new ClientSession(this, socket, peer, Clock.NowMilliseconds);
        _sessions[session] = 0;
        if (_shuttingDown) session.Bye(ByeReasons.Shutdown);
        // Only a flood of connections that have not said hello is refused here; whether a login fits is decided at its hello (a resume must
        // always get in, and characters in their grace period hold slots).
        else if (_sessions.Keys.Count(s => s.State == SessionState.AwaitingHello) > Math.Max(Options.MaxSessions, PlayerLimit)) session.Bye(ByeReasons.ServerFull);
        try
        {
            await session.RunAsync().ConfigureAwait(false);
        }
        finally
        {
            _sessions.TryRemove(session, out _);
            OnSessionEnded(session);
        }
    }

    /// <summary>
    /// Sends <c>bye</c> <c>shutdown</c> to every session, waits (up to the close timeout) for them to end, then removes every character
    /// it still holds, those in their grace period included; each is saved as it leaves (T-702: the host then waits for the saves). No resume is accepted from here on.
    /// </summary>
    public async Task ShutdownAsync()
    {
        _shuttingDown = true;
        foreach (var session in _sessions.Keys) session.Bye(ByeReasons.Shutdown);
        var deadline = Stopwatch.GetTimestamp();
        while (!_sessions.IsEmpty && Stopwatch.GetElapsedTime(deadline).TotalMilliseconds < Options.CloseTimeoutMs * 2)
            await Task.Delay(20).ConfigureAwait(false);
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_sweeper is not null) await _sweeper.ConfigureAwait(false);
        lock (_linkLock)
            foreach (var link in _links.Values.ToList())
                Release(link, "server shutdown");
    }

    /// <summary>Queues an intent for the session's character on whatever instance holds it now (warps included); counts refusals.</summary>
    internal EnqueueResult Enqueue(IIntent intent)
    {
        var result = _world.TryEnqueue(intent);
        if (result != EnqueueResult.Accepted) Stats.CountIntentRefused();
        return result;
    }

    /// <summary>The grid of the map the entity is on (or warping to), or null when it is not in the world.</summary>
    internal MapGrid? GridOf(EntityId id) =>
        _world.TryGetInstanceOf(id, out var instance) ? instance.Grid : null;

    /// <summary>The instance of <paramref name="mapId"/> that holds <paramref name="player"/> (T-1020: a private map has one per party, so the map id alone does not say which).</summary>
    private bool InstanceOf(string mapId, EntityId player, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out MapInstance? instance) =>
        _world.TryGetInstanceOf(player, out instance) && string.Equals(instance.MapId, mapId, StringComparison.Ordinal);

    /// <summary>
    /// An account's login (T-701): an account plays one character at a time, so whatever it was playing ends by the <c>replaced</c> rule. If the gateway already
    /// holds the character it asks for (played elsewhere, or in its grace period), the session takes it over where it stands, exactly as a resume would, and true
    /// is returned. Any other character of the account leaves the world, and false is returned: the caller spawns the one asked for.
    /// </summary>
    internal bool ClaimAccount(ClientSession session, LoginResult login)
    {
        if (login.AccountId is not { } account) return ClaimOfflineStall(session, login); // the dev login has no account: it only finds a stall it left standing
        ClientSession? replaced;
        CharacterLink? taken = null;
        var token = string.Empty;
        lock (_linkLock)
        {
            if (session.State == SessionState.Closing) return false;   // its account session ended while the login was pending (T-710): it takes nothing over
            _accountSessions.TryGetValue(account, out replaced);
            _accountSessions[account] = session;
            // Closing it here, before anything else, also ends a login of the account that is still joining: its character is never linked and leaves.
            replaced?.Bye(ByeReasons.Replaced);
            foreach (var link in _links.Values.Where(l => l.AccountId == account).ToList())
            {
                if (link.CharacterId == login.CharacterId && taken is null && !_shuttingDown && _world.LocationOf(link.Character) is { } map)
                {
                    taken = link;
                    link.Session?.Bye(ByeReasons.Replaced);
                    link.Session = session;
                    link.SessionKey = session.SessionKey;
                    token = Tokens.Issue(link.Character); // the replaced session's token stops working
                    session.OnResumed(link.Character, link.DisplayName, map, token);
                    PostChatState(session, link.AccountId);   // T-901
                    Party?.Welcomed(link.Character);           // T-902: its party and invite again
                    Guild?.Welcomed(link.Character);           // T-904: its guild and invite again
                    Duo?.Welcomed(link.Character);             // T-1019: its card, its bond and any ask again
                    DungeonQueue?.Welcomed(link.Character);   // T-1021: its place in the dungeon queue, a group to confirm, a bonus it carries
                    War?.Welcomed(link.Character);   // T-1026: the match it is inside
                    Enqueue(new Game.Server.World.Trade.TradeCancel(link.Character, Game.Shared.Vocabulary.TradeEnds.Disconnected));   // T-903: two clients never share a trade
                    Enqueue(new StopAutopilot(link.Character, AutopilotStops.Disconnected));   // T-604: the new session has not asked for it
                    BackAtStall(link);   // T-1024: its stall, if one stood without it, has its owner again
                    Enqueue(new AttachView(link.Character, session));
                    Enqueue(new RequestSnapshot(link.Character));
                }
                else
                {
                    link.Session?.Bye(ByeReasons.Replaced);
                    Release(link, "its account plays another character");
                }
            }
        }
        if (taken is not null)
            Log.Info($"[net] {session.Peer} took over '{taken.DisplayName}' ({taken.Character}) with its account; new token {ResumeTokens.Fingerprint(token)}");
        return taken is not null;
    }

    /// <summary>
    /// T-1024, development logins only (they have no account to find a character by): a dev login whose name is that of a character standing as a stall with nobody
    /// playing it takes that character over where it stands, as an account's login does. True when it did.
    /// </summary>
    private bool ClaimOfflineStall(ClientSession session, LoginResult login)
    {
        if (login.DisplayName is not { } name) return false;
        CharacterLink? taken = null;
        var token = string.Empty;
        lock (_linkLock)
        {
            if (session.State == SessionState.Closing || _shuttingDown) return false;
            foreach (var link in _links.Values)
            {
                if (!link.OfflineStall || link.AccountId is not null || !string.Equals(link.DisplayName, name, StringComparison.Ordinal)) continue;
                if (_world.LocationOf(link.Character) is not { } map) continue;
                taken = link;
                link.Session = session;
                token = Tokens.Issue(link.Character);
                session.OnResumed(link.Character, link.DisplayName, map, token);
                PostChatState(session, null);
                Party?.Welcomed(link.Character);
                Duo?.Welcomed(link.Character);
                DungeonQueue?.Welcomed(link.Character);
                War?.Welcomed(link.Character);   // T-1026: the match it is inside
                BackAtStall(link);
                Enqueue(new AttachView(link.Character, session));
                Enqueue(new RequestSnapshot(link.Character));
                break;
            }
        }
        if (taken is not null) Log.Info($"[net] {session.Peer} is back at the stall of '{taken.DisplayName}' ({taken.Character}); new token {ResumeTokens.Fingerprint(token)}");
        return taken is not null;
    }

    /// <summary>
    /// T-1024: a session took the character over (a login or a resume). If it stood as a stall with nobody playing it, it is a played character again; either way the
    /// inventory is told that the owner is here, so held proceeds are collected and it hears what its stall did meanwhile. Under the link lock.
    /// </summary>
    private void BackAtStall(CharacterLink link)
    {
        link.OfflineStall = false;
        Enqueue(new Game.Server.World.Vending.StallOwnerPresence(link.Character, Away: false));
    }

    /// <summary>
    /// T-1024, tick thread: the instance says a character's stall opened or closed. A stall that closes while its owner is away (sold out, the time limit, anything)
    /// leaves nothing to stand for: the character leaves the world, saved, like at the end of a grace period.
    /// </summary>
    private void OnStall(EntityId player, bool open)
    {
        lock (_linkLock)
        {
            if (!_links.TryGetValue(player, out var link)) return;
            link.Vending = open;
            if (open || !link.OfflineStall) return;
            link.OfflineStall = false;
            Release(link, "its stall closed while its owner was away");
        }
    }

    /// <summary>
    /// T-1024: the session of a character whose stall is open ended (a logout, the app closed, the connection dropped): the character stays in the world as its
    /// stall, with its view detached, for as long as the stall stands (<c>vending.offline_limit_seconds</c> at most; the inventory keeps that time). No grace period
    /// runs and it holds no player slot. After a logout its resume token is dead; after a drop a resume still finds it. Under the link lock.
    /// </summary>
    private void StartOfflineStall(CharacterLink link, bool loggedOut)
    {
        link.Session = null;
        link.GraceEndsMs = long.MaxValue;
        link.OfflineStall = true;
        if (loggedOut) Tokens.Revoke(link.Character);
        Enqueue(new StopAutopilot(link.Character, AutopilotStops.Disconnected));
        Enqueue(new Game.Server.World.Trade.TradeCancel(link.Character, Game.Shared.Vocabulary.TradeEnds.Disconnected));
        Enqueue(new Game.Server.World.Vending.StallOwnerPresence(link.Character, Away: true));
        Enqueue(new AttachView(link.Character, null));
        Log.Info($"[net] '{link.DisplayName}' ({link.Character}) stays in the world as its stall: {(loggedOut ? "logout" : "its connection ended")}.");
    }

    /// <summary>
    /// T-1024: the stall of the account's character <paramref name="characterId"/> that stands with nobody playing it is closed and the character leaves the world,
    /// saved (a character is deleted: nothing of it stays behind). Returns true when there was one. Any thread.
    /// </summary>
    public bool EndOfflineStall(Guid characterId)
    {
        lock (_linkLock)
        {
            if (_links.Values.FirstOrDefault(l => l.OfflineStall && l.CharacterId == characterId) is not { } link) return false;
            link.OfflineStall = false;
            Release(link, "its character is being deleted");
            return true;
        }
    }

    /// <summary>T-1024: whether the seller's account blocks the buyer's character or the buyer's account the seller's (T-901's lists, in memory). The seller may be away. Any thread.</summary>
    public bool StallBlocked(ChatPeer buyer, EntityId seller)
    {
        if (Chat is not { } chat || !_links.TryGetValue(seller, out var link)) return false;
        var other = new ChatPeer(seller, link.DisplayName ?? string.Empty, link.AccountId, link.CharacterId, null, buyer.Sink);
        return chat.Blocks(other, buyer) || chat.Blocks(buyer, other);
    }

    /// <summary>
    /// The saved character of a login (T-702): claimed and loaded, or refused with a <see cref="ByeReasons"/> term. Null for a dev login and on a server without a database: those
    /// characters live in memory only. Runs on the session's receive loop, never on a tick.
    /// </summary>
    internal async Task<EnterResult?> LoadCharacterAsync(LoginResult login, CancellationToken stop) =>
        _keeper is not null && login.CharacterId is { } character ? await _keeper.Saves.EnterAsync(character, stop).ConfigureAwait(false) : null;

    /// <summary>A loaded character that never enters: it is given up unchanged.</summary>
    internal void GiveUp(EnterResult? entered)
    {
        if (entered?.Ticket is { } ticket) _keeper!.Saves.GiveUp(ticket);
    }

    /// <summary>
    /// Account sessions were ended (T-710): whatever plays with one gets <c>bye</c> <c>session_ended</c>, and its character, in its grace period too, leaves the world (saved like on any
    /// other leave), so its resume token stops working. A login that is still pending with one ends as well: it named its session before it was checked. Called after the database has the
    /// sessions ended, on the request's thread; nothing is looked up while playing. Sessions ended on another server do not reach this one.
    /// </summary>
    public void EndSessions(EndedSessions ended) => EndSessions(ended, ByeReasons.SessionEnded, "its account session ended");

    /// <summary>
    /// The same, with another <c>bye</c> reason: <c>kicked</c> when staff ended the account's game through the admin API (T-804). <paramref name="why"/> is for the log only.
    /// </summary>
    public void EndSessions(EndedSessions ended, string byeReason, string why) => EndSessions(ended, byeReason, why, null);

    /// <summary>The same, with how long is left for <c>bye banned</c> (T-806: seconds, or null when the ban never ends).</summary>
    public void EndSessions(EndedSessions ended, string byeReason, string why, long? retryAfterSeconds)
    {
        lock (_linkLock)
        {
            foreach (var session in _sessions.Keys)
                if (session.SessionKey is { } key && ended.Keys.Contains(key)) session.Bye(byeReason, retryAfterSeconds);
            foreach (var link in _links.Values.ToList())
            {
                if (link.SessionKey is not { } key || !(ended.Keys.Contains(key) || (ended.All && link.AccountId == ended.Account))) continue;
                link.Session?.Bye(byeReason, retryAfterSeconds);
                Release(link, why);
            }
        }
    }

    // ---- moderation and maintenance (T-806) -------------------------------------------------------------------------------------------------

    private volatile bool _maintenance;

    /// <summary>
    /// Maintenance mode (T-806): while it is on, a new login is refused at its <c>hello</c> with <c>bye maintenance</c>; a resume still gets back in until <see cref="EndGames"/> ends the
    /// games. This server only: another process with the same database has its own (ADR-002 row 320). Any thread.
    /// </summary>
    public bool InMaintenance
    {
        get => _maintenance;
        set => _maintenance = value;
    }

    /// <summary>The accounts playing here now (in the world, in a grace period, or logging in): what a ban watch checks. Any thread.</summary>
    public IReadOnlyCollection<Guid> PlayingAccounts()
    {
        lock (_linkLock)
            return _links.Values.Where(l => l.AccountId is not null).Select(l => l.AccountId!.Value).Concat(_accountSessions.Keys).Distinct().ToList();
    }

    /// <summary>
    /// Ends whatever the account plays here (T-806: a ban this server learnt of from the database): its connection gets <paramref name="byeReason"/>, and its character, in its grace period
    /// too, leaves the world saved, its resume token dead. Returns how many characters left.
    /// </summary>
    public int EndAccount(Guid account, string byeReason, long? retryAfterSeconds, string why)
    {
        var ended = 0;
        lock (_linkLock)
        {
            if (_accountSessions.TryGetValue(account, out var session)) session.Bye(byeReason, retryAfterSeconds);
            foreach (var link in _links.Values.Where(l => l.AccountId == account).ToList())
            {
                link.Session?.Bye(byeReason, retryAfterSeconds);
                Release(link, why);
                ended++;
            }
        }
        return ended;
    }

    /// <summary>
    /// A server-wide <c>announcement</c> (T-806): queued to every session that plays (its welcome sent). Returns how many got it. A session in its grace period has no connection and
    /// misses it, as it misses everything else.
    /// </summary>
    public int Announce(AnnouncementMessage message)
    {
        var sent = 0;
        foreach (var session in _sessions.Keys)
        {
            if (session.State != SessionState.Joined) continue;   // one still joining has not had its welcome: nothing comes before it
            session.Post(message);
            sent++;
        }
        return sent;
    }

    /// <summary>
    /// T-801 (development servers with hot reload only): the content was reloaded and the display bundle's hash is now <paramref name="contentHash"/>. From now on a
    /// client must have that bundle to sign in (<c>update_required</c> otherwise, as at boot), and every session that plays is told with one <c>content_changed</c>.
    /// Returns how many were told. Throws on a server that is not a development one.
    /// </summary>
    public int ContentChanged(string contentHash)
    {
        if (!Options.Development) throw new InvalidOperationException("Only a development server reloads its content.");
        ArgumentException.ThrowIfNullOrEmpty(contentHash);
        if (string.Equals(contentHash, ContentHash, StringComparison.Ordinal)) return 0;
        ContentHash = contentHash;
        var message = new ContentChangedMessage(contentHash);
        var sent = 0;
        foreach (var session in _sessions.Keys)
        {
            if (session.State != SessionState.Joined) continue;
            session.Post(message);
            sent++;
        }
        return sent;
    }

    /// <summary>
    /// Ends every game on this server and keeps the server running (T-806, maintenance): every connection gets <paramref name="byeReason"/>, and every character, those in their grace period
    /// too, leaves the world, saved on its way out like on any leave. Returns how many characters left.
    /// </summary>
    public int EndGames(string byeReason, string why)
    {
        lock (_linkLock)
        {
            foreach (var session in _sessions.Keys) session.Bye(byeReason);
            var links = _links.Values.ToList();
            foreach (var link in links) Release(link, why);
            return links.Count;
        }
    }

    /// <summary>
    /// T-1053: <c>premium_balance</c> to every session of <paramref name="account"/> that plays (its welcome sent): the wallet's <c>PremiumBalanceChanged</c>. Any thread. Returns how many got it.
    /// </summary>
    public int PostPremiumBalance(Guid account, long balance)
    {
        var sent = 0;
        foreach (var link in LinksOf(account))
        {
            if (link.Session is not { State: SessionState.Joined } session) continue;
            session.Post(new PremiumBalanceMessage(balance));
            sent++;
        }
        return sent;
    }

    /// <summary>The characters of the account the gateway holds (played, or in their grace period): at most one, as an account plays one at a time. Any thread (T-804: the admin API reads it).</summary>
    public IReadOnlyList<CharacterLink> LinksOf(Guid account) => _links.Values.Where(l => l.AccountId == account).ToList();

    /// <summary>The server can no longer save the character (T-702): its session ends and it leaves at once, as if the server had crashed for it alone.</summary>
    private void OnLost(CharacterTicket ticket)
    {
        lock (_linkLock)
        {
            if (_links.Values.FirstOrDefault(l => ReferenceEquals(l.Save, ticket)) is not { } link) return;
            link.Session?.Bye(ByeReasons.SaveLost);
            Release(link, "its saves are lost to this server");
        }
    }

    /// <summary>
    /// Queues the session's character, a new one on the start map or a loaded one where it was, or returns null when the server is full (<see cref="SlotsInUse"/>): nobody is
    /// evicted to make room. The character joins on that instance's next tick. There, unless the session has already ended, the gateway links
    /// the character to the session (and to the account's character, when <paramref name="login"/> names one), issues its first resume token,
    /// and the session queues <c>welcome</c>.
    /// </summary>
    internal EntityId? SpawnCharacter(ClientSession session, LoginResult login, EnterResult? entered = null)
    {
        lock (_linkLock)
        {
            if (PlayersHeld() + _joining >= _playerLimit)
            {
                Log.Warn($"[net] {session.Peer}: login refused, the server is full ({PlayersHeld()} characters held, " +
                         $"{CharactersInGrace} of them in their grace period; {_joining} joining).");
                return null;
            }
            _joining++;
            session.HoldsSlot = true;
        }
        var loaded = entered?.Loaded;
        var map = loaded?.MapId ?? _start.MapId;
        var id = _world.Spawn(EntityKind.Player, map, loaded?.Cell ?? _start.Cell, loaded?.Facing ?? _start.Facing, entity =>
        {
            entity.Stats = loaded is null ? _start.CreateStats() : _start.CreateStats(loaded.Progression);
            entity.DefinitionId = loaded?.Progression.JobId ?? _start.JobId;
            entity.CrafterId = Inventory?.Crafters.Enter(login.CharacterId, session.DisplayName);   // T-1022: what its refines stamp, and the name that stamp shows
            entity.Appearance = login.Appearance ?? _start.Appearance;   // T-705: from the account's character (stored, as content shows it), else the defaults (dev login); fixed from here
            if (entity.Save is not null) _keeper!.Enter(entity, loaded);   // before any system sees it, and whatever has become of the session: it is saved as it leaves
            string? token = null;
            lock (_linkLock)
            {
                FreeJoiningSlot(session); // from here the link holds the slot, or the character leaves
                if (session.State != SessionState.Closing)
                {
                    _links[entity.Id] = new CharacterLink(entity.Id, session.DisplayName, session, login.AccountId, login.CharacterId, entity.Save, session.SessionKey);
                    token = Tokens.Issue(entity.Id);
                }
            }
            session.OnJoinedOnTick(entity, token);
            PostChatState(session, login.AccountId);   // T-901: right after its welcome
            if (login.CharacterId is not null) Guild?.Welcomed(entity.Id);   // T-904: its guild, with the notice (read in the background)
            Duo?.Welcomed(entity.Id);                  // T-1019: what a card may say, its own card and its bond (read in the background)
            DungeonQueue?.Welcomed(entity.Id);   // T-1021: its place in the dungeon queue, a group to confirm, a bonus it carries
            War?.Welcomed(entity.Id);   // T-1026: the match it is inside
            Premium?.Welcomed(login.AccountId);   // T-1053: the account's premium currency (read in the background)
        }, entered?.Ticket, login.CharacterId?.ToString("N") ?? "name:" + session.DisplayName);   // T-1025: what its channel is remembered by
        Log.Info($"[net] {session.Peer} joined as '{session.DisplayName}' ({id} on {map})");
        return id;
    }

    /// <summary>
    /// <c>hello</c> with <c>resume</c> (version and content hash already checked): if the address is not locked out and the login service
    /// knows the token, the token is redeemed and rotated, the session takes the character over wherever it is now (a session still playing
    /// it gets <c>bye</c> <c>replaced</c>), and gets <c>welcome</c> with the new token, then a full snapshot, then deltas. Otherwise
    /// <c>bye</c> <c>resume_failed</c>, or <c>rate_limit</c> once the address has failed too often. Runs on the session's receive loop.
    /// </summary>
    internal void Resume(ClientSession session, HelloMessage hello)
    {
        var now = Clock.NowMilliseconds;
        if (_resumeGuard.IsLockedOut(session.Address, now))
        {
            Log.Warn($"[net] {session.Peer}: resume refused, the address is locked out after failed resumes.");
            session.Bye(ByeReasons.RateLimit);
            return;
        }

        var check = Login.Resume(hello);
        CharacterLink? taken = null;
        ClientSession? replaced = null;
        string token = string.Empty, map = string.Empty;
        if (check.Character is { } id && !_shuttingDown)
        {
            lock (_linkLock)
            {
                if (_links.TryGetValue(id, out var link) && _world.LocationOf(id) is { } where && Tokens.TryRotate(hello.Resume!, id, out token))
                {
                    replaced = link.Session;
                    link.Session = session;
                    if (link.AccountId is { } account) _accountSessions[account] = session;
                    taken = link;
                    map = where;
                    // Welcome first, then the view: the AOI snapshots a new sink in the tick that attaches it. Inside the lock so that a drop
                    // (grace: detach) or a warp arrival (re-attach) cannot queue its view change between these.
                    session.OnResumed(id, link.DisplayName, map, token);
                    PostChatState(session, link.AccountId);   // T-901
                    Party?.Welcomed(id);                       // T-902: its party and invite again
                    Guild?.Welcomed(id);                       // T-904: its guild and invite again
                    Duo?.Welcomed(id);                         // T-1019: its card, its bond and any ask again
                    DungeonQueue?.Welcomed(id);   // T-1021: its place in the dungeon queue, a group to confirm, a bonus it carries
                    War?.Welcomed(id);   // T-1026: the match it is inside
                    Enqueue(new Game.Server.World.Trade.TradeCancel(id, Game.Shared.Vocabulary.TradeEnds.Disconnected));   // T-903: a resume never finds a trade under way
                    Enqueue(new StopAutopilot(id, AutopilotStops.Disconnected));   // T-604: a resume never plays on (a dropped session's run ended with its grace period's start)
                    BackAtStall(link);   // T-1024
                    Enqueue(new AttachView(id, session));
                    Enqueue(new RequestSnapshot(id));
                }
            }
        }

        if (taken is null)
        {
            var lockedOut = _resumeGuard.Fail(session.Address, now);
            Log.Warn($"[net] {session.Peer}: resume failed ({(check.Character is null ? "unknown, used or expired token" : "token already used or character gone")})" +
                     (lockedOut ? $"; address locked out for {Options.ResumeLockoutMs} ms." : "."));
            session.Bye(lockedOut ? ByeReasons.RateLimit : ByeReasons.ResumeFailed);
            return;
        }
        replaced?.Bye(ByeReasons.Replaced);
        Log.Info($"[net] {session.Peer} resumed '{taken.DisplayName}' ({taken.Character} on {map})" +
                 $"{(replaced is null ? "" : $", replacing {replaced.Peer}")}; new token {ResumeTokens.Fingerprint(token)}");
    }

    /// <summary>The session's join is over (linked, or the session ended first): its reserved slot is given back once. Under the link lock.</summary>
    private void FreeJoiningSlot(ClientSession session)
    {
        if (!session.HoldsSlot) return;
        session.HoldsSlot = false;
        _joining--;
    }

    /// <summary>
    /// A resumed session sent its first message, so its client holds the new token: the token the resume redeemed stops working (ADR-002 #55).
    /// Only while the session still plays the character (a later resume may already have taken it over).
    /// </summary>
    internal void Acknowledge(ClientSession session)
    {
        if (session.Entity is not { } id) return;
        lock (_linkLock)
            if (_links.TryGetValue(id, out var link) && link.Session == session && Tokens.Acknowledge(id))
                Log.Info($"[net] {session.Peer} acknowledged its new token for '{link.DisplayName}' ({id}); the previous one is revoked.");
    }

    /// <summary><c>logout</c>: the character leaves on its instance's next tick, with no grace period; then <c>bye</c> <c>logout</c>.</summary>
    internal void Logout(ClientSession session)
    {
        if (session.Entity is { } id)
        {
            lock (_linkLock)
            {
                if (!_links.TryGetValue(id, out var link)) ReleaseUnlinked(id); // still joining: the link does not exist yet
                else if (link.Session == session && link.Vending) StartOfflineStall(link, loggedOut: true);   // T-1024: the stall stays
                else if (link.Session == session) Release(link, "logout");
            }
        }
        session.Bye(ByeReasons.Logout);
    }

    /// <summary>
    /// The connection ended. A character whose player got its <c>welcome</c> stays in the world for the grace period (stopped, its view
    /// detached, still visible to others) and can be resumed. That holds for every ending (the client closed or vanished, idle timeout,
    /// <c>too_slow</c>, a protocol error, a server error) except <c>logout</c> (already gone), <c>replaced</c> (another session plays it)
    /// and shutdown. A character still joining (no welcome, so no token) is removed at once.
    /// </summary>
    private void OnSessionEnded(ClientSession session)
    {
        lock (_linkLock)
        {
            FreeJoiningSlot(session);
            foreach (var account in _accountSessions.Where(a => a.Value == session).Select(a => a.Key).ToList()) _accountSessions.Remove(account);
        }
        if (session.Entity is { } id)
        {
            lock (_linkLock)
            {
                if (!_links.TryGetValue(id, out var link)) ReleaseUnlinked(id);
                else if (link.Session != session) { } // replaced by a resume: the character is the new session's
                else if (_shuttingDown) Release(link, "server shutdown");
                else if (!session.Welcomed) Release(link, "left before its welcome");
                else if (link.Vending) StartOfflineStall(link, loggedOut: false);   // T-1024: its stall stands on without it
                else StartGrace(link);
            }
        }
        Log.Info($"[net] {session.Peer} left ({session.ByeReason ?? "closed by client"}; sent {session.MessagesSent} messages, {session.BytesSent} bytes)");
    }

    /// <summary>Starts the grace period of a character whose session ended. Under the link lock.</summary>
    private void StartGrace(CharacterLink link)
    {
        link.Session = null;
        link.GraceEndsMs = Clock.NowMilliseconds + Options.GracePeriodMs;
        Enqueue(new StopMove(link.Character));
        Enqueue(new StopAttack(link.Character));   // a dropped player does not farm on: stopped means stopped (it can still be attacked)
        Enqueue(new StopAutopilot(link.Character, AutopilotStops.Disconnected));   // T-604: nothing plays on without its player
        Enqueue(new Game.Server.World.Trade.TradeCancel(link.Character, Game.Shared.Vocabulary.TradeEnds.Disconnected));   // T-903: its ask and trade end; nothing moves
        Enqueue(new AttachView(link.Character, null));
        Log.Info($"[net] '{link.DisplayName}' ({link.Character}) waits {Options.GracePeriodMs} ms for a resume.");
    }

    /// <summary>
    /// The character leaves the world on its instance's next tick and its token stops working. Under the link lock. A saved character (T-702) stays one to a few ticks longer, until
    /// nothing it began is half done; its state is copied on the tick thread as it leaves (<c>CharacterKeeper</c>) and it cannot be entered again before that copy has landed.
    /// </summary>
    private void Release(CharacterLink link, string why)
    {
        _links.TryRemove(link.Character, out _);
        _lastDerived.TryRemove(link.Character, out _);
        ReleaseUnlinked(link.Character);
        Log.Info($"[net] '{link.DisplayName}' ({link.Character}) leaves the world: {why}.");
    }

    /// <summary>
    /// Despawns a character the gateway holds no link for (or no longer). The world keeps the removal even if the character is between maps
    /// (still joining, or warping), so it never turns up again.
    /// </summary>
    private void ReleaseUnlinked(EntityId id)
    {
        Tokens.Revoke(id);
        _world.Despawn(id);
    }

    /// <summary>Removes characters whose grace period is over (gateway sweeper).</summary>
    private void ExpireGrace(long nowMs)
    {
        foreach (var link in _links.Values)
        {
            if (!link.InGrace || nowMs < link.GraceEndsMs) continue;
            lock (_linkLock)
                if (link.InGrace && nowMs >= link.GraceEndsMs && _links.TryGetValue(link.Character, out var current) && current == link)
                    Release(link, "grace period over");
        }
    }

    // ---- chat (T-901): who plays where, read from the links; nothing here touches the tick's state or the database ------------------------------

    /// <summary>Queues <c>chat_state</c> to a session that has had its welcome: the longest line, and the names its account blocks (in memory since its sign-in).</summary>
    private void PostChatState(ClientSession session, Guid? account)
    {
        if (Chat is { } chat && session.Welcomed) session.Post(chat.StateFor(account));
    }

    /// <summary>The chat peer of a session that plays its character now, or null.</summary>
    internal ChatPeer? ChatPeerOf(ClientSession session) =>
        session.Entity is { } id && _links.TryGetValue(id, out var link) && link.Session == session ? PeerOf(link) : null;

    private ChatPeer? PeerOf(CharacterLink link) =>
        link.Session is { State: SessionState.Joined } session
            ? new ChatPeer(link.Character, link.DisplayName ?? string.Empty, link.AccountId, link.CharacterId, _world.LocationOf(link.Character), session)
                { Channel = _world.ChannelOf(link.Character) }   // T-1025: map chat is per channel
            : null;

    /// <inheritdoc />
    IReadOnlyList<ChatPeer> IChatDirectory.OnMap(string mapId)
    {
        var peers = new List<ChatPeer>();
        foreach (var link in _links.Values)
            if (PeerOf(link) is { } peer && peer.MapId == mapId) peers.Add(peer);
        return peers;
    }

    /// <inheritdoc />
    ChatPeer? IChatDirectory.Online(string nameKey)
    {
        foreach (var link in _links.Values)
            if (ChatNames.Key(link.DisplayName) == nameKey && PeerOf(link) is { } peer) return peer;
        return null;
    }

    /// <inheritdoc />
    ChatPeer? IChatDirectory.Find(EntityId character) => _links.TryGetValue(character, out var link) ? PeerOf(link) : null;

    /// <inheritdoc />
    IReadOnlyCollection<Guid> IChatDirectory.PlayingAccounts() => PlayingAccounts();

    private void OnMoveRejected(MoveRejected e) => Owner(e.Entity)?.Post(new RejectedMessage(MessageTypes.Move, e.Reason, e.Target));

    /// <summary>The character name of a character the gateway holds (T-903's messages name the other side), or an empty string.</summary>
    private string NameOf(EntityId character) => _links.TryGetValue(character, out var link) ? link.DisplayName ?? string.Empty : string.Empty;

    /// <summary>One side of a trade as its owner and its partner see it (T-903): every offered entry with its cards, refine level and crafter's name (T-1022), the currency, the flags.</summary>
    private TradeSideRecord TradeSide(Game.Server.World.Trade.TradeSideView side)
    {
        var lines = side.Offer.Lines;
        var items = new TradeItemRecord[lines.Count];
        for (var i = 0; i < items.Length; i++)
        {
            var entry = lines[i].Entry;
            items[i] = new TradeItemRecord(entry.Id, entry.ItemId, lines[i].Quantity, entry.Cards.Count > 0 ? entry.Cards : null, entry.Refine,
                Inventory?.Crafters.NameOf(entry.Crafter));   // T-1022: who refined it, as its owner sees it
        }
        return new TradeSideRecord(items, side.Offer.Currency, side.Locked, side.Confirmed);
    }

    /// <summary>The session playing <paramref name="character"/> right now, or null (not a player, or in its grace period).</summary>
    private ClientSession? Owner(EntityId character) => _links.TryGetValue(character, out var link) ? link.Session : null;

    /// <summary>Tick thread of the player's instance (the only thread that touches its progression).</summary>
    internal void PostExp(EntityId player)
    {
        if (Progress?.For(player) is { } exp) Owner(player)?.Post(exp);
    }

    /// <summary>Tick thread of the player's instance (the only thread that touches its inventory).</summary>
    internal void PostInventory(EntityId player)
    {
        if (Inventory?.For(player) is { } inventory) Owner(player)?.Post(inventory);
    }

    /// <summary>Tick thread of the player's instance (the only thread that touches its quests).</summary>
    internal void PostQuests(EntityId player)
    {
        if (Progress?.QuestsFor(player) is { } quests) Owner(player)?.Post(quests);
    }

    /// <summary>Tick thread of the player's instance: the live events that are on there (T-1015), with every fresh view. Display data only.</summary>
    internal void PostEvents(string mapId, EntityId player)
    {
        if (Owner(player) is { } session && InstanceOf(mapId, player, out var instance)) session.Post(instance.BonusState.ToMessage(instance.Calendar));
    }

    /// <summary>Tick thread of the player's instance: its daily tracks as they stand (T-1016), with every fresh view; nothing when the content has no track.</summary>
    internal void PostTrack(string mapId, EntityId player)
    {
        if (Owner(player) is { } session && InstanceOf(mapId, player, out var instance) && instance.TrackState.MessageFor(player) is { } message) session.Post(message);
    }

    /// <summary>Tick thread of the player's instance: its risk mode and pouch as they stand (T-1023), with every fresh view; nothing when the content has no mode.</summary>
    internal void PostRisk(string mapId, EntityId player)
    {
        if (Owner(player) is { } session && InstanceOf(mapId, player, out var instance) && instance.RiskView.MessageFor(player) is { } message) session.Post(message);
    }

    /// <summary>Tick thread of the player's instance: its own stall as it stands (T-1024), with every fresh view.</summary>
    internal void PostStall(string mapId, EntityId player)
    {
        if (Owner(player) is { } session && InstanceOf(mapId, player, out var instance) && instance.Stalls.For(player) is { } stall)
            session.Post(Game.Server.World.Vending.StallWire.Own(stall, Inventory?.Crafters));
    }

    /// <summary>Tick thread of the player's instance: the channels of its map and the one it is on (T-1025), with every fresh view of a channeled map.</summary>
    internal void PostChannels(string mapId, EntityId player)
    {
        if (Owner(player) is { } session && InstanceOf(mapId, player, out var instance) && instance.ChannelView.MessageFor(player) is { } message) session.Post(message);
    }

    /// <summary>Tick thread of <paramref name="instance"/>: its list of live events changed (T-1015), so every session playing on it is told.</summary>
    private void PostEvents(MapInstance instance)
    {
        var players = instance.Players;
        if (players.Count == 0) return;
        var message = instance.BonusState.ToMessage(instance.Calendar);
        for (var i = 0; i < players.Count; i++) Owner(players[i].Id)?.Post(message);
    }

    /// <summary>Tick thread of the player's instance: the status of the character's last autopilot run (T-604), if it has had one.</summary>
    internal void PostAutopilot(string mapId, EntityId player)
    {
        if (Owner(player) is { } session && InstanceOf(mapId, player, out var instance) && instance.TryGetEntity(player, out var entity) && entity.Autopilot is { } run)
            session.Post(AutopilotStatus(run.Status));
    }

    /// <summary>Tick thread of the player's instance (the only thread that touches its wardrobe).</summary>
    internal void PostWardrobe(string mapId, EntityId player)
    {
        if (Progress is null || Owner(player) is not { } session || !InstanceOf(mapId, player, out var instance) || !instance.TryGetEntity(player, out var entity)) return;
        if (Progress.WardrobeFor(entity) is { } wardrobe) session.Post(wardrobe);
    }

    private static AutopilotMessage AutopilotStatus(AutopilotStatus status) => new(status.Mode, status.QuestId, status.Doing, status.Reason);

    /// <summary>Tick thread of the player's instance (the only thread that touches its skills and cooldowns).</summary>
    internal void PostSkills(string mapId, EntityId player)
    {
        if (Progress is null || Owner(player) is not { } session || !InstanceOf(mapId, player, out var instance) || !instance.TryGetEntity(player, out var entity)) return;
        if (Progress.SkillsFor(entity) is { } skills) session.Post(skills);
    }

    /// <summary>Tick thread of the player's instance (the only thread that touches its progression and sheet).</summary>
    internal void PostStats(string mapId, EntityId player) => PostStats(mapId, player, onlyIfDerivedChanged: false);

    private void PostStats(string mapId, EntityId player, bool onlyIfDerivedChanged)
    {
        if (Progress is null || Owner(player) is not { } session || !InstanceOf(mapId, player, out var instance) || !instance.TryGetEntity(player, out var entity)) return;
        if (Progress.StatsFor(entity) is not { } stats) return;
        // Every post records what the client was last told, so a status can tell whether it changed anything the client shows (T-406).
        var previous = _lastDerived.TryGetValue(player, out var sent) ? sent : null;
        _lastDerived[player] = stats.Derived;
        if (onlyIfDerivedChanged && previous is not null && previous.SequenceEqual(stats.Derived)) return;
        session.Post(stats);
    }

    /// <summary>
    /// A status started, stacked, refreshed, ended or was removed on a player (T-406): re-posts the own <c>stats</c> when its derived stats now differ from
    /// what the client was last sent, at most once per tick per player. Events are dispatched after every system has run (tick phase 4), so the sheet
    /// already holds the status's modifiers (or has lost them); the tick number is the same for the whole dispatch.
    /// </summary>
    private void OnStatusChanged(MapInstance instance, EntityId player, StatusPosts posts)
    {
        if (Progress is null || !_links.ContainsKey(player)) return;
        if (posts.Tick != instance.TickNumber)
        {
            posts.Tick = instance.TickNumber;
            posts.Done.Clear();
        }
        if (!posts.Done.Add(player)) return;
        PostStats(instance.MapId, player, onlyIfDerivedChanged: true);
    }

    /// <summary>The players already checked this tick on one instance (tick thread only).</summary>
    private sealed class StatusPosts
    {
        public long Tick = -1;
        public readonly HashSet<EntityId> Done = new();
    }

    private void OnProgressed(string mapId, PlayerProgressed e)
    {
        if (Owner(e.Player) is not { } session) return;
        if (e.Change is LevelUp up)
        {
            session.Post(new LevelUpMessage(up.NewLevel, null));
            PostSkills(mapId, e.Player);   // a job may have become available
            PostStats(mapId, e.Player);    // new stat points and stats that follow the level
        }
        else if (e.Change is JobLevelUp jobUp)
        {
            session.Post(new LevelUpMessage(null, jobUp.NewLevel));
            PostSkills(mapId, e.Player);   // new points, and maybe a job to change to
            PostStats(mapId, e.Player);    // job bonuses follow the job level
        }
        else if (e.Change is SkillLearned or JobChanged)
        {
            PostSkills(mapId, e.Player);
            PostStats(mapId, e.Player);   // a passive or a job's bonuses change the derived stats
            PostExp(e.Player);   // a new job starts at job level 1
        }
    }

    private void OnEnteredMap(EntityEnteredMap e)
    {
        // A view change queued while the character was between maps was dropped (it was on neither instance): say it again. The AOI ignores
        // a sink that is already set, so this costs nothing when nothing was lost.
        if (e.Reason == MapChangeReason.Warp && _links.ContainsKey(e.Entity))
            lock (_linkLock)
                if (_links.TryGetValue(e.Entity, out var link))
                    Enqueue(new AttachView(e.Entity, link.Session));
    }

    private void OnLeftMap(EntityLeftMap e)
    {
        if (e.Reason != MapChangeReason.Spawn) return;
        if (!_links.ContainsKey(e.Entity)) return;
        lock (_linkLock)
        {
            // Removed by something other than the gateway: forget it, so its token stops working.
            if (_links.TryRemove(e.Entity, out var link))
            {
                _lastDerived.TryRemove(e.Entity, out _);
                Tokens.Revoke(e.Entity);
                Log.Warn($"[net] '{link.DisplayName}' ({e.Entity}) left the world without the gateway; its token is revoked.");
            }
        }
    }

    private async Task SweepLoopAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(Options.SweepIntervalMs));
        var reportStarted = Stopwatch.GetTimestamp();
        var lastOut = 0L;
        var lastWire = 0L;
        var lastSink = TimeSpan.Zero;
        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                var now = Clock.NowMilliseconds;
                foreach (var session in _sessions.Keys) session.Sweep(now);
                ExpireGrace(now);
                _resumeGuard.Prune(now);

                var elapsed = Stopwatch.GetElapsedTime(reportStarted);
                if (elapsed.TotalMilliseconds < InstanceRunner.ReportIntervalMs) continue;
                var joined = _sessions.Keys.Count(s => s.State == SessionState.Joined);
                var bytes = Stats.BytesOut - lastOut;
                var wire = Stats.WireBytesOut - lastWire;
                var sink = Stats.SinkTime - lastSink;
                if (joined > 0 || bytes > 0 || !_links.IsEmpty)
                {
                    var ticks = elapsed.TotalMilliseconds / TickRate.IntervalMs;
                    var perPlayer = joined == 0 ? 0 : 1.0 / elapsed.TotalSeconds / joined / 1024;
                    Log.Info($"[net] {joined} player(s), {CharactersInGrace} in their grace period, {OfflineStalls} stall(s) without their owner, {SlotsInUse}/{PlayerLimit} slots; " +
                             $"out {bytes / elapsed.TotalSeconds / 1024:0.0} KB/s total, {bytes * perPlayer:0.00} KB/s per player, " +
                             $"wire {wire * perPlayer:0.00} KB/s per player{(Options.Compression ? " (permessage-deflate on)" : "")}; " +
                             $"view sinks {sink.TotalMicroseconds / ticks:0.0} us per tick (all instances); rate-limited {Stats.RateLimited}");
                    // Tick cost of the last minute (TickTimings window) and the process's memory, for the load test (T-214) and operators.
                    var stats = _world.Instances.Select(i => i.GetStats());
                    Log.Info($"[net] ticks (last {TickTimings.Capacity / TickRate.Hz} s): " +
                             string.Join("; ", stats.Select(t => $"{t.MapId} p50 {t.Timings.P50Micros / 1000.0:0.00} ms, p99 {t.Timings.P99Micros / 1000.0:0.00} ms, " +
                                                                 $"max {t.Timings.MaxMicros / 1000.0:0.00} ms (since start {t.Timings.LifetimeMaxMicros / 1000.0:0.00} ms)")) +
                             $"; memory: GC heap {GC.GetTotalMemory(false) / 1048576.0:0.0} MB, working set {Environment.WorkingSet / 1048576.0:0.0} MB");
                }
                reportStarted = Stopwatch.GetTimestamp();
                lastOut = Stats.BytesOut;
                lastWire = Stats.WireBytesOut;
                lastSink = Stats.SinkTime;
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
