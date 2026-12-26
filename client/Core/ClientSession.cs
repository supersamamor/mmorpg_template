using Game.Client.Core.Accounts;
using Game.Client.Core.Autopilot;
using Game.Client.Core.Bundle;
using Game.Client.Core.Combat;
using Game.Client.Core.Dialogue;
using Game.Client.Core.Items;
using Game.Client.Core.Net;
using Game.Client.Core.Outfits;
using Game.Client.Core.Quests;
using Game.Client.Core.Skills;
using Game.Client.Core.Stats;
using Game.Client.Core.Ui;
using Game.Client.Core.World;
using Game.Server.Net;
using Game.Shared.Protocol;
using Game.Shared.Random;
using Game.Shared.World;

namespace Game.Client.Core;

/// <summary>
/// The whole client without an engine: socket events go in, the machine, view and UI state change, intents go out. It sends only intents
/// (CLAUDE.md rule 1). It runs on the main thread, and time comes in as parameters: <c>wallNow</c> keeps running while the app is suspended and
/// drives the connection; <c>viewNow</c> is smooth and drives the view.
/// </summary>
public sealed class ClientSession
{
    private readonly ClientConfig _config;
    private readonly DisplayBundle _bundle;
    private readonly IClientSocket _socket;

    /// <summary>Creates a session on the login screen. Without <paramref name="accounts"/> only the dev login works.</summary>
    public ClientSession(ClientConfig config, DisplayBundle bundle, IClientSocket socket, IRandom random, IAccountTransport? accounts = null)
    {
        Accounts = new AccountFlow(config, accounts, new CharacterCreator(bundle.Appearance, random));
        _config = config;
        _bundle = bundle;
        _socket = socket;
        Connection = new ConnectionMachine(config, random);
        World = new WorldView(config);
        Ui = new UiState(config, bundle) { StartedBattle = () => Autopilot.StartedBattle, StartedSupport = () => Autopilot.StartedSupport };   // T-811, T-1097: a refused start is told as its mode's
        Skills = new SkillBook(bundle, config.HotbarSlots);
        Stats = new StatBook();
        Wardrobe = new WardrobeBook(bundle);
        Events = new Game.Client.Core.Events.EventBook();
        Tracks = new Game.Client.Core.Tracks.TrackBook();
        Hotbar = new HotbarModel(config.HotbarSlots, config.HotbarPageSlots);   // T-1082: pages of the arc's slots
        var activator = new SkillActivator(this);
        Hotbar.Bind(Skills, activator, activator);
        Numbers = new DamageNumberPool(config.MaxDamageNumbers, config.DamageNumberSeconds, config.DamageNumberLaneSeconds);
        World.Combat.Impact += Numbers.OnImpact;
    }

    /// <summary>Signing in and picking a character (T-701).</summary>
    public AccountFlow Accounts { get; }

    /// <summary>The own inventory and equipment, as the server last said, and the panel's selection.</summary>
    public InventoryView Inventory { get; } = new InventoryView();

    /// <summary>Raised for each inventory change applied (after <see cref="Inventory"/> took it): the audio hooks listen here.</summary>
    public event Action<InventoryChangedMessage>? InventoryChanged;

    /// <summary>The dialogue the server runs with the player and the NPC service it opened (T-601). The server decides every step; this only holds what it sent.</summary>
    public DialogueView Dialogue { get; } = new DialogueView();

    /// <summary>Raised for each <c>service_opened</c> (after <see cref="Dialogue"/> took it): the HUD opens the service's panel.</summary>
    public event Action<ServiceOpenedMessage>? ServiceOpened;

    /// <summary>The shop the server opened (T-603): its stock and prices, what it pays, the tab, pick and quantity the panel shows. The server prices and decides every trade.</summary>
    public Game.Client.Core.Shop.ShopBook Shop { get; } = new Game.Client.Core.Shop.ShopBook();

    /// <summary>The account's personal storage while a storage service is open (T-818).</summary>
    public Game.Client.Core.Storage.StorageBook Storage { get; } = new Game.Client.Core.Storage.StorageBook();

    /// <summary>The quest log, the tracked quest and the NPC markers (T-602). The server decides every count and step; this only holds what it sent.</summary>
    public QuestBook Quests { get; } = new QuestBook();

    /// <summary>The autopilot (T-605): the ticked quests and their order, and the server's last word on the run. The server decides every step of a run; this only holds what it said.</summary>
    public AutopilotModel Autopilot { get; } = new AutopilotModel();

    /// <summary>Raised for each <c>quest</c> change (after <see cref="Quests"/> took it).</summary>
    public event Action<QuestMessage>? QuestChanged;

    /// <summary>The floating damage numbers, started at each hit's impact moment.</summary>
    public DamageNumberPool Numbers { get; }

    /// <summary>The connection.</summary>
    public ConnectionMachine Connection { get; }

    /// <summary>The world as last told by the server.</summary>
    public WorldView World { get; }

    /// <summary>What the player's actions put on screen.</summary>
    public UiState Ui { get; }

    /// <summary>The hotbar's slots. Empty until T-502 binds skills; the client sends no skill intent yet.</summary>
    public HotbarModel Hotbar { get; }

    /// <summary>The player's own skills, cooldowns and skill tree rows (T-502).</summary>
    public SkillBook Skills { get; }

    /// <summary>The player's own stat points, stats and derived stats (T-503).</summary>
    public StatBook Stats { get; }

    /// <summary>The player's own outfits and what shows of them (T-708).</summary>
    public WardrobeBook Wardrobe { get; }

    /// <summary>
    /// The account's premium currency as the server last said (T-1053, <c>premium_balance</c>), or null before it said: display only. The client never sends an amount or a price
    /// (ADR-008 R12); the premium shop (T-1055) shows it.
    /// </summary>
    public long? PremiumBalance { get; private set; }

    /// <summary>The live events that are on (T-1015), for the HUD's marks.</summary>
    public Game.Client.Core.Events.EventBook Events { get; }

    /// <summary>The character's daily tracks (T-1016), for the checklist in the quest log.</summary>
    public Game.Client.Core.Tracks.TrackBook Tracks { get; }

    private readonly List<ActiveEventRecord> _foundEvents = new List<ActiveEventRecord>();

    /// <summary>The chat of this session (T-901): in memory only, emptied at every new login and back on the login screen.</summary>
    public Game.Client.Core.Chat.ChatBook Chat { get; } = new Game.Client.Core.Chat.ChatBook();

    /// <summary>The party of this session (T-902): what the server last said, in memory only, emptied at every new login and back on the login screen.</summary>
    public Game.Client.Core.Party.PartyBook Party { get; } = new Game.Client.Core.Party.PartyBook();

    /// <summary>Vending stalls (T-1024): the own stall and the rules, another player's stall being looked at, and the list being put together.</summary>
    public Game.Client.Core.Vending.StallBook Stalls { get; } = new Game.Client.Core.Vending.StallBook();

    /// <summary>The channels of the map the character stands on, as the server last told them (T-1025); empty on a map without channels.</summary>
    public Game.Client.Core.Channels.ChannelBook Channels { get; } = new Game.Client.Core.Channels.ChannelBook();

    /// <summary>Guild wars as the server last told them (T-1026).</summary>
    public Game.Client.Core.War.WarBook War { get; } = new Game.Client.Core.War.WarBook();

    /// <summary>The risk mode and its pouch as the server last told them (T-1023).</summary>
    public Game.Client.Core.Risk.RiskBook Risk { get; } = new Game.Client.Core.Risk.RiskBook();

    /// <summary>The dungeon queue as the server last told it (T-1021).</summary>
    public Game.Client.Core.DungeonQueue.QueueBook DungeonQueue { get; } = new Game.Client.Core.DungeonQueue.QueueBook();

    /// <summary>The duo bond of this session (T-1019): what the server last said and the card being edited, in memory only, emptied at every new login and back on the login screen.</summary>
    public Game.Client.Core.Duo.DuoBook Duo { get; } = new Game.Client.Core.Duo.DuoBook();

    /// <summary>The guild of this session (T-904): what the server last said, in memory only, emptied at every new login and back on the login screen.</summary>
    public Game.Client.Core.Guild.GuildBook Guild { get; } = new Game.Client.Core.Guild.GuildBook();

    /// <summary>The trade (T-903): the ask, both offers as the server holds them, how the last one ended.</summary>
    public Game.Client.Core.Trade.TradeBook Trade { get; } = new Game.Client.Core.Trade.TradeBook();

    private readonly List<string> _gainedOutfits = new();

    /// <summary>Server messages applied so far (for measuring).</summary>
    public long MessagesApplied { get; private set; }

    /// <summary>Starts a login with the dev name (development servers only).</summary>
    public void Login(string name, double wallNow)
    {
        if (CanStart) PlayUrl = _config.ServerUrl;
        Start(name, null, wallNow);
    }

    /// <summary>
    /// Enters the chosen world with one of the account's characters (T-701, T-820): the game socket goes to that world's address (<see cref="AccountFlow.PlayAddress"/>), and a
    /// resume goes back to it. Does nothing unless signed in with a world entered whose address this build may use, and the world is kept as the last one played on the device.
    /// </summary>
    public void Play(string characterId, double wallNow)
    {
        if (!Accounts.SignedIn || Accounts.World is null || !CanStart) return;
        if (TransportPolicy.Check(Accounts.PlayAddress, _config.AllowCleartext) != TransportVerdict.Allowed) return;   // the flow refused it at the select already; the second lock
        PlayUrl = Accounts.PlayAddress;
        Accounts.RememberPlayed();
        Start(string.Empty, characterId, wallNow);
    }

    /// <summary>The address the game socket goes to: the chosen world's (T-820), or the configured one for a dev login and before any login.</summary>
    public string PlayUrl { get; private set; } = string.Empty;

    private bool CanStart => Connection.Phase == ConnectionPhase.LoginScreen || Connection.Phase == ConnectionPhase.Stopped;

    /// <summary>Leaves a stop for the login screen.</summary>
    public void BackToLogin() => Connection.BackToLogin();

    private string? _characterId;   // the character of an account's login, or null for a dev login
    private string? _barKey;        // T-815: whose skill bar order this is, on this device
    private int _barStored;

    /// <summary>
    /// Where the skill bar's order is kept on this device (T-815), per character; null keeps it for this session only. Set before the first login. The server never
    /// sees the order: quest autopilot and auto-battle get the skills in slot order from <see cref="Skills"/>, so they follow it.
    /// </summary>
    public ISkillBarStore? SkillBarStore { get; set; }

    /// <summary>
    /// The key of a character's skill bar order on the device (T-815): its id for an account's character, its name for a dev login. Pure, for the tests and the store.
    /// </summary>
    public static string SkillBarKey(string name, string? characterId) => characterId is { Length: > 0 } ? "character:" + characterId : "dev:" + name;

    /// <summary>
    /// A drag on the skill bar (T-815): swaps two slots or moves a skill onto an empty one, and stores the new order on the device. False when nothing changed. The
    /// cooldowns stay with their skills.
    /// </summary>
    public bool MoveSkillOnBar(int from, int to)
    {
        if (!Skills.MoveOnBar(from, to)) return false;
        StoreBar();
        return true;
    }

    /// <summary>
    /// T-816: a skill lifted from the Skills panel and dropped on bar slot <paramref name="to"/>: it takes the slot (the skill there goes to its old place, or off the
    /// bar), and the new order is stored on the device. False when nothing changed or the skill is passive or not learned.
    /// </summary>
    public bool PlaceSkillOnBar(string skillId, int to)
    {
        if (!Skills.PlaceOnBar(skillId, to)) return false;
        StoreBar();
        return true;
    }

    /// <summary>T-816: the skill on bar slot <paramref name="slot"/> comes off the bar (it stays learned and can be put back from the panel); stored on the device.</summary>
    public bool TakeSkillOffBar(int slot)
    {
        if (!Skills.TakeOffBar(slot)) return false;
        StoreBar();
        return true;
    }

    /// <summary>A drag on the skill bar started (T-815): a skill waiting for its target tap stops waiting first, so the drop cannot be taken for that tap.</summary>
    public void SkillDragStarted()
    {
        if (Ui.PendingSkill is not null) Ui.ClearPending();
    }

    /// <summary>Stores the bar's order when it moved since it was last stored or restored (a drag, a learned or forgotten skill).</summary>
    private void StoreBar()
    {
        if (_barKey is null || Skills.BarVersion == _barStored || !Skills.Known) return;
        _barStored = Skills.BarVersion;
        SkillBarStore?.Save(_barKey, Skills.Bar.Slots, Skills.Bar.Off);
    }

    private void Start(string name, string? characterId, double wallNow)
    {
        if (!CanStart) return;
        _characterId = characterId;
        OwnName = name;
        if (characterId is not null)
            foreach (var character in Accounts.Characters)
                if (character.Id == characterId) OwnName = character.Name;
        World.Reset();
        _ownWalkSpeed = 0;   // T-1063: another character's speed is not this one's
        Ui.Reset();
        Inventory.Reset();
        Dialogue.Reset();
        Shop.Reset();
        Storage.Reset();
        Quests.Reset();
        Autopilot.Reset();
        Skills.Reset();
        _barKey = SkillBarKey(name, characterId);
        Skills.RestoreBar(SkillBarStore?.Load(_barKey), SkillBarStore?.LoadOff(_barKey));
        _barStored = Skills.BarVersion;
        Hotbar.ShowPage(0);   // T-1082: another character starts on the first page of its bar
        Stats.Reset();
        Wardrobe.Reset();
        PremiumBalance = null;   // T-1053: another account's, or told again
        Events.Reset();
        Tracks.Reset();
        Chat.Clear();
        Party.Clear();
        DungeonQueue.Clear();
        War.Clear();
        Risk.Clear();
        Stalls.Clear();
        Channels.Clear();
        Guild.Clear();
        Duo.Clear();
        Trade.Clear();
        Numbers.Clear();
        Connection.Login(name, wallNow);
        RunCommands();
    }

    private int _noticeVersion;

    /// <summary>Back on the login screen after playing an account's character: the list may have changed, or the server may have refused the session.</summary>
    private void WatchLogin()
    {
        if (Connection.Version == _noticeVersion) return;
        _noticeVersion = Connection.Version;
        if (Connection.Phase is ConnectionPhase.LoginScreen or ConnectionPhase.Stopped)
        {
            Autopilot.Reset();   // a run belongs to the session that ended
            Chat.Clear();        // T-901: no chat outlives its session on the device
            Party.Clear();       // T-902: nor a party
            DungeonQueue.Clear(); // T-1021: nor a place in the dungeon queue
            War.Clear();          // T-1026: nor the copy of a war and a match (the server has them)
            Risk.Clear();         // T-1023: nor the copy of a risk mode and its pouch (the server has them)
            Stalls.Clear();       // T-1024: nor the copy of a stall (the server has it, and it stands on)
            Channels.Clear();     // T-1025: nor the list of a map's channels
            Guild.Clear();       // T-904: nor a guild
            Duo.Clear();         // T-1019: nor a duo bond's copy
            Trade.Clear();       // T-903: nor a trade
        }
        if (_characterId is null || Connection.Phase != ConnectionPhase.LoginScreen) return;
        // T-820: a character of another world, or the account now playing elsewhere (perhaps on another world): back to the server select. Any other end: the same world's list.
        if (Connection.Notice is ConnectionNotice.WrongWorld or ConnectionNotice.Replaced) Accounts.OpenWorlds();
        else Accounts.Refresh();
    }

    /// <summary>Asks to leave (§10 step 6).</summary>
    public void Logout(double wallNow)
    {
        Connection.Logout(wallNow);
        RunCommands();
    }

    /// <summary>The app went to the background.</summary>
    public void OnBackgrounded() => Connection.OnBackgrounded();

    /// <summary>The app came back.</summary>
    public void OnForegrounded(double wallNow)
    {
        Connection.OnForegrounded(wallNow);
        RunCommands();
    }

    /// <summary>A ground tap: ask to walk. The server may refuse; the client checks nothing.</summary>
    public void TapGround(GridCell cell, double viewNow)
    {
        if (Connection.Phase != ConnectionPhase.Online || Ui.Dead) return;
        if (Ui.PendingSkill is { } pending)
        {
            if (_bundle.Skill(pending) is { Ground: true })
            {
                CastSkill(pending, null, cell);
                return;
            }
            Ui.ClearPending();   // a ground tap is not the target the skill waits for: it is a walk
        }
        Send(new MoveMessage(cell));
        Ui.OnMoveSent(cell, viewNow);
        PredictWalk(cell, viewNow, 0, 0);   // T-1063: the own character starts walking now; the server's steps confirm or correct it
    }

    /// <summary>
    /// T-1064: a held direction (the stick, a held finger, the WASD keys) walks to <paramref name="cell"/>, a few cells ahead along it: the same <c>move</c> a
    /// tap sends, predicted the same way, without the tap's marker. A skill waiting for its target stops waiting (a walk is not its aim).
    /// </summary>
    public void Steer(GridCell cell, double viewNow)
    {
        if (Connection.Phase != ConnectionPhase.Online || Ui.Dead) return;
        if (Ui.PendingSkill is not null) Ui.ClearPending();
        Send(new MoveMessage(cell));
        Ui.OnSteered();
        PredictWalk(cell, viewNow, 0, 0);
    }

    /// <summary>
    /// T-1064: the held direction was let go: the walk stops within a cell. The drawn walk finishes the step it is on (<see cref="WorldView.PredictStop"/>),
    /// and a <c>move</c> to that cell stops the server there (a <c>move</c> to the cell it stands on stops it where it is).
    /// </summary>
    public void StopSteer(double viewNow)
    {
        if (Connection.Phase != ConnectionPhase.Online || Ui.Dead) return;
        if (World.PredictStop(viewNow) is { } cell) Send(new MoveMessage(cell));
    }

    /// <summary>T-1064: the cells a held direction walks on (the current map's walkable cells from the bundle), or null before a map is known.</summary>
    public MapGrid? SteerGrid => PredictionGrid();

    // ---- T-1063: the own character's predicted walk (ARCHITECTURE §7). Presentation only: the order above is what the server acts on. ----

    private MapGrid? _predictionGrid;
    private double _ownWalkSpeed;

    /// <summary>
    /// Draws the own character walking toward <paramref name="goal"/> at once (<see cref="WorldView.PredictWalk"/>), on this map's walkable cells from the
    /// bundle, at the speed the server last walked it at (else the stats panel's move speed). Does nothing when prediction is off or the speed is not known yet.
    /// </summary>
    private bool PredictWalk(GridCell goal, double viewNow, int reach, long target)
    {
        if (!_config.PredictOwnMovement || PredictionGrid() is not { } grid) return false;
        var speed = OwnWalkSpeed();
        if (!(speed > 0)) return false;
        return World.PredictWalk(grid, goal, speed, new PathLimits(_config.PredictMaxPathCells, grid.Width * grid.Height), viewNow, reach, target);
    }

    /// <summary>
    /// An attack order on a monster (T-1063): out of reach, the own character starts walking toward it at once, to the first cell within the weapon's range;
    /// within reach and standing, it swings at once (look only; the hit and its number are the server's). Nothing when the reach is not known.
    /// </summary>
    private void PredictAttack(long id, double viewNow)
    {
        if (!_config.PredictOwnMovement || World.Own is not { } own || World.Find(id) is not { Kind: EntityKinds.Monster, Dead: false } target) return;
        var reach = OwnAttackRange();
        if (reach <= 0) return;
        if (PredictWalk(target.Cell, viewNow, reach, id)) return;
        if (!own.IsWalking && GridDistance.Chebyshev(own.Cell, target.Cell) <= reach && !InSafeZone(own.Cell)) World.PredictSwing(id, viewNow);
    }

    /// <summary>The own weapon's range, else the unarmed range, from the bundle; 0 when it does not say.</summary>
    private int OwnAttackRange()
    {
        if (Inventory.InSlot(Game.Shared.Vocabulary.EquipSlots.Weapon) is { } weapon) return _bundle.Item(weapon.Item)?.AttackRange ?? 0;
        return _bundle.UnarmedAttackRange;
    }

    private double OwnWalkSpeed()
    {
        if (World.Own is { Speed: > 0 } own) return own.Speed;
        if (_ownWalkSpeed > 0) return _ownWalkSpeed;
        foreach (var derived in Stats.Derived)
            if (derived.Stat == Game.Shared.Vocabulary.DerivedStats.MoveSpeed) return derived.Value;   // floored by the server; the first walk's own speed replaces it
        return 0;
    }

    private bool InSafeZone(GridCell cell)
    {
        if (World.MapId is not { } id || !_bundle.TryGetMap(id, out var map) || map is null) return false;
        foreach (var zone in map.Zones)
        {
            var area = zone.Area;
            if (zone.Kind == Game.Shared.Vocabulary.ZoneKinds.Safe && cell.X >= area.X && cell.Y >= area.Y && cell.X < area.X + area.W && cell.Y < area.Y + area.H) return true;
        }
        return false;
    }

    /// <summary>The current map's walkable cells as a grid for the shared path search, made once per map from the bundle's cell flags.</summary>
    private MapGrid? PredictionGrid()
    {
        if (World.MapId is not { } id) return null;
        if (_predictionGrid is { } grid && grid.MapId == id) return grid;
        if (!_bundle.TryGetMap(id, out var map) || map is null) return null;
        _predictionGrid = MapGrid.Create(new MapGridFile { MapId = id, Width = map.Width, Height = map.Height, Cells = Convert.ToBase64String(map.Cells) });
        return _predictionGrid;
    }

    /// <summary>
    /// A tap on the full map (T-812): always a walk, never a skill's ground target (a far cell picked on a small map is no aim). The same <c>move</c> as a ground tap, checked by the
    /// server like any other (a path longer than it allows is refused, and said on the flash line).
    /// </summary>
    public void WalkTo(GridCell cell, double viewNow)
    {
        if (Connection.Phase != ConnectionPhase.Online || Ui.Dead) return;
        if (Ui.PendingSkill is not null) Ui.ClearPending();
        TapGround(cell, viewNow);
    }

    /// <summary>A monster tap: ask to attack. The server may refuse; the client checks nothing.</summary>
    public void TapEntity(long id)
    {
        if (Connection.Phase != ConnectionPhase.Online || Ui.Dead) return;
        if (Ui.PendingSkill is { } pending && _bundle.Skill(pending) is { } waiting)
        {
            if (waiting.Ground && World.Find(id) is { } at) CastSkill(pending, null, at.Cell);
            else CastSkill(pending, id, null);
            return;
        }
        Send(new AttackMessage(id));
        Ui.OnAttackSent(id);
        PredictAttack(id, _lastViewNow);   // T-1063
    }

    /// <summary>
    /// The Attack button (T-1046): ask to attack <paramref name="id"/>, exactly as a tap on it does while no skill waits for a target (a waiting skill stops waiting:
    /// the button means the plain attack). The server may refuse; the client checks nothing.
    /// </summary>
    public void Attack(long id)
    {
        if (Connection.Phase != ConnectionPhase.Online || Ui.Dead) return;
        if (Ui.PendingSkill is not null) Ui.ClearPending();
        Send(new AttackMessage(id));
        Ui.OnAttackSent(id);
        PredictAttack(id, _lastViewNow);   // T-1063
    }

    /// <summary>The name of the character being played (T-1046: the HUD's ID card): the account's character, or the dev login's name. Empty before a login.</summary>
    public string OwnName { get; private set; } = string.Empty;

    /// <summary>A ground item tap: ask to walk there and pick it up. The server checks range, loot priority, weight and room.</summary>
    public void TapItem(long id)
    {
        if (Connection.Phase != ConnectionPhase.Online || Ui.Dead) return;
        Send(new PickUpMessage(id));
        Ui.OnPickUpSent();
    }

    /// <summary>An NPC tap (T-601): ask to walk up and talk. The server checks range, view and that it has something to say; the client checks nothing.</summary>
    public void TapNpc(long id)
    {
        if (Connection.Phase != ConnectionPhase.Online || Ui.Dead) return;
        Send(new TalkMessage(id));
    }

    /// <summary>A dialogue choice button: <paramref name="index"/> is the index the server showed (0 at a node without choices). The server decides where it leads.</summary>
    public void ChooseDialogue(int index) => SendItem(new DialogueChoiceMessage(index));

    /// <summary>The dialogue panel's Close button: end the dialogue and any service it opened. The panel closes when the server says it ended.</summary>
    public void CloseDialogue() => SendItem(new DialogueCloseMessage());

    /// <summary>
    /// The quest log's Start button (T-605): <c>start_autopilot</c> with the ticked quests in run order and the skill bar's skills in slot order. Does nothing with nothing ticked,
    /// while dead or offline; the server still decides and a refusal comes back as a flash line. Returns true when it was sent. Replaces a run in progress.
    /// </summary>
    public bool StartAutopilot()
    {
        if (Connection.Phase != ConnectionPhase.Online || Ui.Dead) return false;
        Autopilot.Prune(Quests);
        // T-1082: the skills of the bar's first page, in slot order, as the six-slot bar sent before pages (the server takes at most max_skills).
        if (Autopilot.BuildStart(Skills, Hotbar.PageSize) is not { } start) return false;
        Send(start);
        return true;
    }

    /// <summary>
    /// The HUD's Auto toggle (T-811): starts auto-battle where the character stands, with the skill bar and the fight choice. Replaces a quest run in progress. Does nothing
    /// offline; the server decides everything else (a refusal comes back as a flash line). Returns true when it was sent.
    /// </summary>
    public bool StartAutoBattle()
    {
        if (Connection.Phase != ConnectionPhase.Online) return false;
        Send(Autopilot.BuildBattleStart(Skills, Hotbar.PageSize));   // T-1082: the first page, as a quest run
        return true;
    }

    /// <summary>
    /// The support sheet's Follow (T-1097): support mode after the party member <paramref name="leader"/>, with the skill bar's switched-on skills, the heal share and assist the
    /// player chose. Replaces any run in progress. Only start, stop and options go out: the server decides whom to heal, when to buff and where to walk (CLAUDE.md rule 1).
    /// Returns true when it was sent.
    /// </summary>
    public bool StartSupport(long leader)
    {
        if (Connection.Phase != ConnectionPhase.Online || leader == 0) return false;
        Send(Autopilot.BuildSupportStart(leader, Skills, Hotbar.PageSize));
        return true;
    }

    /// <summary>T-1097: an option changed on the support sheet: while support mode runs, the same start again carries the new options (the server keeps the follower's record).</summary>
    public bool UpdateSupport() => Autopilot.On && Autopilot.Support && StartSupport(Autopilot.SupportLeader);

    /// <summary>The HUD indicator's tap and the log's Stop button (T-605): <c>stop_autopilot</c>. Does nothing while no run is on (the server would ignore it).</summary>
    public bool StopAutopilot()
    {
        if (Connection.Phase != ConnectionPhase.Online || !Autopilot.On) return false;
        Send(new StopAutopilotMessage());
        return true;
    }

    /// <summary>The shop panel's Buy button (T-603): <paramref name="quantity"/> units of the stock item <paramref name="item"/>. Sends the item and the count, never a price; the server answers with the new bag and balance, or a refusal.</summary>
    public void ShopBuy(string item, int quantity) => SendItem(new ShopBuyMessage(item, quantity));

    /// <summary>The shop panel's Sell button (T-603): <paramref name="quantity"/> units of the carried entry <paramref name="entry"/> at the shop's price.</summary>
    public void ShopSell(long entry, int quantity) => SendItem(new ShopSellMessage(entry, quantity));

    /// <summary>The checklist's Claim button (T-1016): the milestone at <paramref name="points"/> of a daily track. The server decides and answers with the track, or a refusal.</summary>
    public void ClaimTrack(string trackId, int points) => SendItem(new TrackClaimMessage(trackId, points));

    /// <summary>The checklist's voucher button (T-1016): one catch-up voucher on the track's missed day.</summary>
    public void UseTrackVoucher(string trackId) => SendItem(new TrackClaimMessage(trackId, 0, Voucher: true));

    /// <summary>The quest log's Abandon confirmation (T-602): the server drops the quest and its progress, or refuses.</summary>
    public void AbandonQuest(string questId) => SendItem(new AbandonQuestMessage(questId));

    /// <summary>
    /// A skill bar press (T-502). A skill on the caster goes out at once; one that needs an enemy goes out on the current target if there is a living one,
    /// else waits for a tap on one; a ground skill waits for a tap on the ground. A second press of a waiting skill cancels it. The server checks everything.
    /// </summary>
    public void PressSkill(string skillId, double viewNow)
    {
        if (Connection.Phase != ConnectionPhase.Online || Ui.Dead || _bundle.Skill(skillId) is not { Passive: false } skill) return;
        if (Ui.PendingSkill == skillId)
        {
            Ui.ClearPending();
            return;
        }
        if (skill.OnSelf || (skill.Friendly && !skill.Ground))
        {
            CastSkill(skillId, null, null);
            return;
        }
        if (!skill.Ground && Ui.Target is { } target && World.Find(target) is { Dead: false })
        {
            CastSkill(skillId, target, null);
            return;
        }
        Ui.SetPending(skillId, skill.Ground ? UiText.TapGround(skill.Name) : UiText.TapTarget(skill.Name), viewNow);
    }

    private void CastSkill(string skillId, long? target, GridCell? cell)
    {
        Send(new UseSkillMessage(skillId, null, target, cell));
        Ui.OnSkillSent(target);
    }

    /// <summary>Spends a skill point on a skill (T-502); the server answers with the new list or a refusal.</summary>
    public void LearnSkill(string skillId) => SendItem(new LearnSkillMessage(skillId));

    /// <summary>Spends stat points on one primary stat (T-503); the server prices the step and answers with the new stats or a refusal.</summary>
    public void RaiseStat(string statId, int amount = 1) => SendItem(new RaiseStatMessage(statId, amount));

    /// <summary>The wardrobe panel's choice (T-708): show an outfit in a slot, or nothing (null). Looks only, so also while dead. The server decides and answers with the new wardrobe.</summary>
    public void SetOutfit(string slot, string? outfit)
    {
        if (Connection.Phase == ConnectionPhase.Online) Send(new SetOutfitMessage(slot, outfit));
    }

    /// <summary>The wardrobe panel's switch (T-708): hide every outfit, or show the choices again.</summary>
    public void HideOutfits(bool hidden)
    {
        if (Connection.Phase == ConnectionPhase.Online) Send(new SetOutfitMessage(null, null, hidden));
    }

    /// <summary>Asks to change job (T-502).</summary>
    public void ChangeJob(string jobId) => SendItem(new ChangeJobMessage(jobId));

    /// <summary>The panel's Use button.</summary>
    public void UseItem(long entry) => SendItem(new UseItemMessage(entry));

    /// <summary>The panel's Equip button (the server picks the slot).</summary>
    public void EquipItem(long entry) => SendItem(new EquipMessage(entry));

    /// <summary>The panel's Unequip button, or a tap on a worn slot.</summary>
    public void UnequipSlot(string slot) => SendItem(new UnequipMessage(slot));

    /// <summary>The panel's Drop button.</summary>
    public void DropItem(long entry, int quantity) => SendItem(new DropItemMessage(entry, quantity));

    /// <summary>The panel's socket choice: put the card in entry <paramref name="card"/> into equipment entry <paramref name="equipment"/>.</summary>
    public void InsertCard(long equipment, long card) => SendItem(new InsertCardMessage(equipment, card));

    /// <summary>The refine confirmation: try to refine equipment entry <paramref name="entry"/> by one level (the server rolls).</summary>
    public void Refine(long entry) => SendItem(new RefineMessage(entry));

    /// <summary>Raised for each <c>refine_result</c> (after the flash line took it).</summary>
    public event Action<RefineResultMessage>? RefineResultReceived;

    private void SendItem(ClientMessage message)
    {
        if (Connection.Phase != ConnectionPhase.Online || Ui.Dead) return;
        Send(message);
    }

    /// <summary>The death screen's button.</summary>
    public void Respawn()
    {
        if (Connection.Phase == ConnectionPhase.Online) Send(new RespawnMessage());
    }

    /// <summary>Raised when a <c>level_up</c> arrived.</summary>
    public event Action<LevelUpMessage>? LevelUpReceived;

    /// <summary>One frame: applies what arrived, runs timers, moves the view. Allocates nothing when nothing arrived and no timer fired.</summary>
    public void Update(double wallNow, double viewNow)
    {
        while (_socket.TryDequeue(out var socketEvent))
        {
            switch (socketEvent.Kind)
            {
                case SocketEventKind.Opened:
                    Connection.OnSocketOpened();
                    break;
                case SocketEventKind.Message:
                    Connection.OnHeard(wallNow);
                    Apply(socketEvent.Message!, wallNow, viewNow);
                    break;
                case SocketEventKind.UnknownType:
                    Connection.OnHeard(wallNow);
                    break;
                case SocketEventKind.Malformed:
                    _socket.Close();
                    Connection.OnSocketClosed(wallNow);
                    break;
                case SocketEventKind.Closed:
                    Connection.OnSocketClosed(wallNow);
                    break;
            }
            RunCommands();
        }
        Connection.Tick(wallNow);
        RunCommands();
        WatchLogin();
        Party.Expire(wallNow);   // T-902: an invite past its end is no longer offered
        DungeonQueue.Expire(wallNow);   // T-1021: nor a found group
        Guild.Expire(wallNow);   // T-904: nor a guild's
        Duo.Expire(wallNow);     // T-1019: nor a duo ask
        if (Connection.Phase == ConnectionPhase.Online && Guild.StorageRenewalDue(wallNow)) Send(new GuildStorageOpenMessage());   // T-810
        Trade.Expire(wallNow);   // T-903: nor an ask
        Accounts.Update();
        Accounts.Tick(wallNow);   // T-820: the server select's own refresh
        _lastViewNow = viewNow;
        World.Advance(viewNow);
        Skills.Update(viewNow);
        Ui.Tick(World, viewNow);
    }

    private double _lastViewNow;

    private void Apply(ServerMessage message, double wallNow, double viewNow)
    {
        _lastViewNow = viewNow;
        MessagesApplied++;
        switch (message)
        {
            case DeltaMessage delta:
                if (delta.Hits is { Count: > 0 } hits)
                {
                    Ui.OnHits(hits, World, viewNow); // before the deltas: a target that died here is still named
                    World.ApplyHits(hits, viewNow, delta.Tick);
                }
                if (delta.Uses is { Count: > 0 } uses) World.ApplyUses(uses, viewNow, delta.Tick);   // T-1092
                World.ApplyDelta(delta, viewNow);
                if (World.Own is { Speed: > 0 } walker) _ownWalkSpeed = walker.Speed;   // T-1063: the speed a predicted walk starts at
                if (delta.Appeared.Count > 0) Ui.OnAppeared(delta.Appeared, viewNow);
                if (delta.Vitals is { } vitals) Ui.OnVitals(vitals);
                break;
            case SnapshotMessage snapshot:
                World.ApplySnapshot(snapshot, viewNow);
                Channels.OnView(snapshot.MapId);   // T-1025: another map's channels are not this one's; a channeled map's list follows its view
                if (snapshot.Vitals is { } own) Ui.OnVitals(own);
                break;
            case WelcomeMessage welcome:
                Connection.OnWelcome(welcome, wallNow);
                World.ApplyWelcome(welcome);
                Chat.OwnId = welcome.Id;
                Party.OwnId = welcome.Id;
                Trade.Clear();   // T-903: a new session never finds a trade under way (the server ended it)
                break;
            case ExpMessage exp:
                World.ApplyExp(exp);
                break;
            case SkillsMessage skills:
                Skills.Apply(skills, viewNow);
                StoreBar();   // T-815: a learned or forgotten skill changed the bar
                break;
            case StatsMessage stats:
                Stats.Apply(stats);
                break;
            case WardrobeMessage wardrobe:
                Wardrobe.Apply(wardrobe, _gainedOutfits);
                foreach (var outfit in _gainedOutfits) Ui.OnOutfitGained(outfit, viewNow);
                break;
            case EventsMessage live:   // T-1015
                Events.Apply(live, _foundEvents, wallNow);
                foreach (var found in _foundEvents) Chat.Announcement(UiText.EventOn(found.Name, found.Text));   // on before this login: the log says what the marks stand for
                break;
            case CooldownMessage cooldown:
                Skills.ApplyCooldown(cooldown, viewNow);
                break;
            case InventoryMessage inventory:
                Inventory.Apply(inventory);
                break;
            case InventoryChangedMessage change:
                if (Inventory.Apply(change))
                {
                    Ui.OnInventoryChanged(change, viewNow);
                    InventoryChanged?.Invoke(change);
                }
                break;
            case RefineResultMessage refined:
                Ui.OnRefineResult(refined, viewNow);
                RefineResultReceived?.Invoke(refined);
                break;
            case DialogueMessage dialogue:
                Dialogue.Apply(dialogue);
                break;
            case TrackMessage tracks:   // T-1016
                Tracks.Apply(tracks, wallNow);
                break;
            case QuestLogMessage log:
                Quests.Apply(log);
                Autopilot.Prune(Quests);
                break;
            case QuestMessage quest:
                Quests.Apply(quest);
                Autopilot.Prune(Quests);
                Ui.OnQuest(quest, viewNow);
                QuestChanged?.Invoke(quest);
                break;
            case DialogueEndedMessage ended:
                Dialogue.Ended(ended.Reason);
                if (Dialogue.Service != Game.Shared.Vocabulary.ServiceIds.Shop) Shop.Close();   // a finished graph leaves its service open; anything else ends it
                if (Dialogue.Service != Game.Shared.Vocabulary.ServiceIds.Storage) Storage.Close();   // T-818: the same for the storage
                break;
            case ShopMessage shop:
                Shop.Apply(shop);
                break;
            case StorageMessage storage:   // T-818: only while its service is open (one that arrives after the window closed is old news)
                if (Dialogue.Service == Game.Shared.Vocabulary.ServiceIds.Storage) Storage.Apply(storage);
                break;
            case ServiceOpenedMessage service:
                Dialogue.ServiceOpened(service.Service, bySkill: service.Npc == 0);   // T-1022: a service with no NPC is the player's own skill's
                if (service.Service == Game.Shared.Vocabulary.ServiceIds.Vending) Stalls.BeginSetup();   // T-1024: the stall window, to put the list together
                ServiceOpened?.Invoke(service);
                break;
            case AutopilotMessage autopilot:
                if (Autopilot.Apply(autopilot)) Ui.OnAutopilotEnded(autopilot.Reason, viewNow, Autopilot.Battle, Autopilot.Support);
                break;
            case RejectedMessage rejected:
                if (rejected.Intent == MessageTypes.Refine && rejected.Reason == Game.Shared.Vocabulary.ItemReasons.ServiceRequired) Dialogue.ServiceClosed();
                if (rejected.Intent is MessageTypes.ShopBuy or MessageTypes.ShopSell
                    && rejected.Reason is Game.Shared.Vocabulary.ItemReasons.ServiceRequired or Game.Shared.Vocabulary.ItemReasons.OutOfRange)
                {
                    Dialogue.ServiceClosed();   // the server says no shop is open or in reach: the panel closes
                    Shop.Close();
                }
                else if (rejected.Intent is MessageTypes.ShopBuy or MessageTypes.ShopSell)
                {
                    Shop.Refused(UiText.ItemRefused(rejected.Reason));   // T-1046: the refusal in words beside the Buy or Sell button; nothing changed
                }
                if (rejected.Intent is MessageTypes.StorageDeposit or MessageTypes.StorageWithdraw) Storage.Refused(UiText.StorageRefused(rejected.Reason));   // T-818
                if (rejected.Intent is MessageTypes.StorageDeposit or MessageTypes.StorageWithdraw
                    && rejected.Reason is Game.Shared.Vocabulary.StorageReasons.ServiceRequired or Game.Shared.Vocabulary.StorageReasons.OutOfRange
                    && Dialogue.Service == Game.Shared.Vocabulary.ServiceIds.Storage)
                {
                    Dialogue.ServiceClosed();   // T-818: no storage is open or in reach: the window closes
                    Storage.Close();
                }
                if (rejected.Intent == MessageTypes.Move) World.RefusedMove(rejected.Cell, viewNow);   // T-1063: a predicted walk the server refused goes back
                if (rejected.Intent == MessageTypes.Attack && rejected.Target is { } refusedTarget) World.RefusedAttack(refusedTarget, viewNow);
                Ui.OnRejected(rejected, viewNow);
                break;
            case AttackStoppedMessage stopped:
                World.RefusedAttack(stopped.Target, viewNow);   // T-1063
                Ui.OnAttackStopped(stopped);
                break;
            case YouDiedMessage:
                Ui.OnYouDied();
                break;
            case RespawnedMessage:
                Ui.OnRespawned();
                break;
            case LevelUpMessage level:
                Ui.OnLevelUp(level, viewNow);
                LevelUpReceived?.Invoke(level);
                break;
            case PremiumBalanceMessage premium:   // T-1053: display only
                PremiumBalance = premium.Balance;
                break;
            case ContentChangedMessage changed:
                Ui.OnContentChanged(changed, _bundle.ContentHash);   // T-801: a development server reloaded its content
                ContentChangedReceived?.Invoke(changed);
                break;
            case AnnouncementMessage announcement:
                Ui.OnAnnouncement(announcement, viewNow);   // T-806
                Chat.Announcement(Ui.Announcement);   // T-901: the log keeps it under "Server" after the banner is gone
                AnnouncementReceived?.Invoke(announcement);
                break;
            case ChatLineMessage chatLine:
                Chat.Apply(chatLine);
                ChatLineReceived?.Invoke(chatLine);
                break;
            case ChatStateMessage chatState:
                Chat.Apply(chatState);
                break;
            case ChatRefusedMessage chatRefused:
                Chat.Apply(chatRefused);
                ChatRefusedReceived?.Invoke(chatRefused);
                break;
            case PartyMessage party:
                Party.Apply(party);
                if (!Party.InParty && Chat.Channel == Game.Shared.Vocabulary.ChatChannels.Party) Chat.SetChannel(Game.Shared.Vocabulary.ChatChannels.Map);
                PartyReceived?.Invoke(party);
                break;
            case PartyMembersMessage partyMembers:
                Party.Apply(partyMembers);
                PartyMembersReceived?.Invoke(partyMembers);
                break;
            case PartyInvitedMessage invited:
                Party.Apply(invited, wallNow);
                PartyInvitedReceived?.Invoke(invited);
                break;
            case PartyNoticeMessage partyNotice:
                Party.Apply(partyNotice);
                Ui.OnParty(UiText.PartyNotice(partyNotice.Notice, partyNotice.Name), viewNow);
                PartyNoticeReceived?.Invoke(partyNotice);
                break;
            case PartyRefusedMessage partyRefused:
                Party.Apply(partyRefused);
                Ui.OnParty(UiText.PartyRefused(partyRefused.Reason, partyRefused.RetryAfterSeconds, partyRefused.Name), viewNow, refused: true);
                PartyRefusedReceived?.Invoke(partyRefused);
                break;
            case StallMessage stall:   // T-1024: the own stall
                Stalls.Apply(stall);
                if (stall.Notice is { } stallNotice && UiText.StallNotice(stallNotice, stall.Reason, stall.Amount, _bundle.CurrencyName) is { Length: > 0 } stallWords)
                    Ui.OnParty(stallWords, viewNow);
                StallReceived?.Invoke(stall);
                break;
            case StallShownMessage shown:   // T-1024: another player's stall
                Stalls.Apply(shown);
                StallShownReceived?.Invoke(shown);
                break;
            case ChannelsMessage channels:   // T-1025: the channels of the map the character stands on
                if (Channels.Apply(channels, wallNow)) Ui.OnParty(UiText.ChannelNotice(channels.Current), viewNow);
                ChannelsReceived?.Invoke(channels);
                break;
            case RiskMessage risk:   // T-1023
                Risk.Apply(risk, wallNow);
                if (risk.Notice is { } riskNotice && UiText.RiskNotice(riskNotice, risk.Reason, Risk.Shown) is { Length: > 0 } riskWords) Ui.OnParty(riskWords, viewNow);
                RiskReceived?.Invoke(risk);
                break;
            case WarMessage war:   // T-1026
                War.Apply(war, wallNow);
                WarReceived?.Invoke(war);
                break;
            case WarMatchMessage warMatch:
                War.Apply(warMatch, wallNow);
                WarMatchReceived?.Invoke(warMatch);
                break;
            case WarResultMessage warResult:
                War.Apply(warResult);
                WarResultReceived?.Invoke(warResult);
                break;
            case WarNoticeMessage warNotice:
                War.Apply(warNotice);
                Ui.OnParty(War.Notice!, viewNow);
                WarNoticeReceived?.Invoke(warNotice);
                break;
            case WarRefusedMessage warRefused:
                War.Apply(warRefused);
                Ui.OnParty(War.Notice!, viewNow, refused: true);
                WarRefusedReceived?.Invoke(warRefused);
                break;
            case QueueMessage queue:   // T-1021
                DungeonQueue.Apply(queue, wallNow);
                QueueReceived?.Invoke(queue);
                break;
            case QueueMatchMessage queueMatch:
                DungeonQueue.Apply(queueMatch, wallNow);
                QueueMatchReceived?.Invoke(queueMatch);
                break;
            case QueueNoticeMessage queueNotice:
                DungeonQueue.Apply(queueNotice);
                Ui.OnParty(DungeonQueue.Notice!, viewNow);
                QueueNoticeReceived?.Invoke(queueNotice);
                break;
            case QueueRefusedMessage queueRefused:
                DungeonQueue.Apply(queueRefused);
                Ui.OnParty(DungeonQueue.Notice!, viewNow, refused: true);
                QueueRefusedReceived?.Invoke(queueRefused);
                break;
            case DuoProfileMessage duoProfile:   // T-1019
                Duo.Apply(duoProfile);
                break;
            case DuoMessage duo:
                Duo.Apply(duo, wallNow);
                DuoReceived?.Invoke(duo);
                break;
            case DuoListMessage duoList:
                Duo.Apply(duoList);
                DuoListReceived?.Invoke(duoList);
                break;
            case DuoAskedMessage duoAsked:
                Duo.Apply(duoAsked, wallNow);
                DuoAskedReceived?.Invoke(duoAsked);
                break;
            case DuoNoticeMessage duoNotice:
                Duo.Apply(duoNotice);
                Ui.OnParty(Duo.Notice!, viewNow);
                DuoNoticeReceived?.Invoke(duoNotice);
                break;
            case DuoRefusedMessage duoRefused:
                Duo.Apply(duoRefused);
                Ui.OnParty(Duo.Notice!, viewNow, refused: true);
                DuoRefusedReceived?.Invoke(duoRefused);
                break;
            case GuildMessage guild:   // T-904
                if (Guild.Apply(guild) is { } notice) Ui.OnParty(notice, viewNow);   // the notice once, at sign-in and when it changed
                if (!Guild.InGuild && Chat.Channel == Game.Shared.Vocabulary.ChatChannels.Guild) Chat.SetChannel(Game.Shared.Vocabulary.ChatChannels.Map);
                GuildReceived?.Invoke(guild);
                break;
            case GuildInvitedMessage guildInvited:
                Guild.Apply(guildInvited, wallNow);
                GuildReceived?.Invoke(guildInvited);
                break;
            case GuildNewsMessage guildNews:
                Ui.OnParty(Guild.Apply(guildNews), viewNow);
                GuildReceived?.Invoke(guildNews);
                break;
            case GuildRefusedMessage guildRefused:
                Ui.OnParty(Guild.Apply(guildRefused), viewNow, refused: true);
                GuildReceived?.Invoke(guildRefused);
                break;
            case GuildStorageMessage guildStorage:   // T-905
                Guild.Apply(guildStorage);
                GuildReceived?.Invoke(guildStorage);
                break;
            case GuildTagsMessage guildTags:
                Guild.Apply(guildTags);
                break;
            case TradeAskedMessage tradeAsked:
                Trade.Apply(tradeAsked, wallNow);
                TradeReceived?.Invoke(tradeAsked);
                break;
            case TradeMessage trade:
                Trade.Apply(trade);
                TradeReceived?.Invoke(trade);
                break;
            case TradeNoticeMessage tradeNotice:
                Trade.Apply(tradeNotice);
                Ui.OnParty(Trade.Notice!, viewNow);
                TradeReceived?.Invoke(tradeNotice);
                break;
            case TradeClosedMessage tradeClosed:
                Trade.Apply(tradeClosed);
                Ui.OnParty(Trade.Notice!, viewNow);
                TradeReceived?.Invoke(tradeClosed);
                break;
            case TradeRefusedMessage tradeRefused:
                Trade.Apply(tradeRefused);
                Ui.OnParty(Trade.Notice!, viewNow, refused: true);
                TradeReceived?.Invoke(tradeRefused);
                break;
            case ChatReportedMessage chatReported:
                Chat.Apply(chatReported);
                ChatReportedReceived?.Invoke(chatReported);
                break;
            case ByeMessage bye:
                Connection.OnBye(bye.Reason, wallNow, bye.RetryAfterSeconds);
                break;
        }
    }

    private void RunCommands()
    {
        while (Connection.TryNextCommand(out var command))
        {
            switch (command)
            {
                case ConnectionCommandKind.OpenSocket:
                    // Main refuses a bad URL at start-up with a screen; this stays as the second lock. Nothing is opened, so the attempt times out into "could not reach".
                    // T-820: the chosen world's address, checked exactly as the configured one; a resume goes to the same world.
                    var url = PlayUrl.Length > 0 ? PlayUrl : _config.ServerUrl;
                    if (TransportPolicy.Check(url, _config.AllowCleartext) == TransportVerdict.Allowed) _socket.Open(url);
                    break;
                case ConnectionCommandKind.CloseSocket:
                    _socket.Close();
                    break;
                case ConnectionCommandKind.SendLogin:
                    // An account's login names the session and the character. A session that has ended meanwhile is refused by the server like any other.
                    Send(_characterId is null
                        ? new HelloMessage(ProtocolVersion.Current, Connection.LoginName, _bundle.ContentHash)
                        : new HelloMessage(ProtocolVersion.Current, null, _bundle.ContentHash, null, Accounts.SessionToken ?? string.Empty, _characterId));
                    break;
                case ConnectionCommandKind.SendResume:
                    Send(new HelloMessage(ProtocolVersion.Current, null, _bundle.ContentHash, Connection.ResumeToken));
                    break;
                case ConnectionCommandKind.SendPing:
                    Send(new PingMessage(MessagesApplied));
                    break;
                case ConnectionCommandKind.SendLogout:
                    Send(new LogoutMessage());
                    break;
            }
        }
    }

    private void Send(ClientMessage message) => _socket.Send(ProtocolJson.ToBytes(message));

    // ---- chat (T-901): intents only; a line shows when the server sends it back ----

    /// <summary>Raised for every chat line the server sends (for the scripted run).</summary>
    public event Action<ChatLineMessage>? ChatLineReceived;

    /// <summary>Raised for every chat refusal (for the scripted run).</summary>
    public event Action<ChatRefusedMessage>? ChatRefusedReceived;

    /// <summary>Raised when a report is stored (for the scripted run).</summary>
    public event Action<ChatReportedMessage>? ChatReportedReceived;

    /// <summary>Raised for every <c>content_changed</c> (T-801, for the scripted run).</summary>
    public event Action<ContentChangedMessage>? ContentChangedReceived;

    /// <summary>Raised for every announcement (for the scripted run).</summary>
    public event Action<AnnouncementMessage>? AnnouncementReceived;

    /// <summary>
    /// Sends what the player typed on the chosen channel, or puts the reason it cannot go into the log (nothing typed, too long, no whisper target). True when it went to the server. Nothing
    /// is shown until the server sends the line back.
    /// </summary>
    public bool Say(string typed)
    {
        if (Connection.Phase != ConnectionPhase.Online) return false;
        if (Chat.Outgoing(typed, out var why) is not { } text)
        {
            if (why is not null) Chat.Note(why);
            return false;
        }
        Send(new ChatMessage(Chat.Channel, Chat.Channel == Game.Shared.Vocabulary.ChatChannels.Whisper ? Chat.WhisperTo : null, text));
        return true;
    }

    /// <summary>Blocks a character by name.</summary>
    public void Block(string name)
    {
        if (Connection.Phase == ConnectionPhase.Online && name.Length > 0) Send(new BlockMessage(name));
    }

    /// <summary>Takes a block back.</summary>
    public void Unblock(string name)
    {
        if (Connection.Phase == ConnectionPhase.Online && name.Length > 0) Send(new UnblockMessage(name));
    }

    /// <summary>Reports a line this client received, by its number: the server keeps what was said.</summary>
    public void Report(long line)
    {
        if (Connection.Phase == ConnectionPhase.Online && line > 0) Send(new ReportMessage(line));
    }

    // ---- party (T-902): intents only; the server decides and says ----

    /// <summary>Raised for every <c>party</c> message (for the scripted run).</summary>
    public event Action<PartyMessage>? PartyReceived;

    /// <summary>Raised for every <c>party_members</c> message (for the scripted run).</summary>
    public event Action<PartyMembersMessage>? PartyMembersReceived;

    /// <summary>Raised for every invite (for the scripted run).</summary>
    public event Action<PartyInvitedMessage>? PartyInvitedReceived;

    /// <summary>Raised for every party notice (for the scripted run).</summary>
    public event Action<PartyNoticeMessage>? PartyNoticeReceived;

    /// <summary>Raised for every party refusal (for the scripted run).</summary>
    public event Action<PartyRefusedMessage>? PartyRefusedReceived;

    /// <summary>Invites a character by name.</summary>
    public void InviteToParty(string name)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (Connection.Phase == ConnectionPhase.Online && trimmed.Length > 0) Send(new PartyInviteMessage(trimmed, null));
    }

    /// <summary>Invites the player tapped in the world, by its entity id (the server checks it is on this map).</summary>
    public void InviteToParty(long entity)
    {
        if (Connection.Phase == ConnectionPhase.Online && entity > 0) Send(new PartyInviteMessage(null, entity));
    }

    /// <summary>Answers the invite this character has.</summary>
    public void AnswerParty(bool accept)
    {
        if (Connection.Phase != ConnectionPhase.Online || Party.Invite is null) return;
        Send(new PartyAnswerMessage(accept));
        Party.Answered();
    }

    /// <summary>Raised for every guild message but the tags (T-904; for the scripted run).</summary>
    public event Action<ServerMessage>? GuildReceived;

    /// <summary>Founds a guild (T-904); the server checks the name, the emblem and the cost.</summary>
    public void FoundGuild(string name, string emblem)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (Connection.Phase == ConnectionPhase.Online && trimmed.Length > 0 && !Guild.InGuild) Send(new GuildFoundMessage(trimmed, emblem));
    }

    /// <summary>Invites a character into the guild by name.</summary>
    public void InviteToGuild(string name)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (Connection.Phase == ConnectionPhase.Online && trimmed.Length > 0 && Guild.InGuild) Send(new GuildInviteMessage(trimmed, null));
    }

    /// <summary>Invites a player tapped in the world.</summary>
    public void InviteToGuild(long entity)
    {
        if (Connection.Phase == ConnectionPhase.Online && entity > 0 && Guild.InGuild) Send(new GuildInviteMessage(null, entity));
    }

    /// <summary>Answers the guild invite.</summary>
    public void AnswerGuild(bool accept)
    {
        if (Connection.Phase != ConnectionPhase.Online || Guild.Invite is null) return;
        Send(new GuildAnswerMessage(accept));
        Guild.Answered();
    }

    /// <summary>Leaves the guild.</summary>
    public void LeaveGuild()
    {
        if (Connection.Phase == ConnectionPhase.Online && Guild.InGuild) Send(new GuildLeaveMessage());
    }

    /// <summary>Takes a member out (the server checks the rank).</summary>
    public void KickFromGuild(long member)
    {
        if (Connection.Phase == ConnectionPhase.Online && Guild.InGuild) Send(new GuildKickMessage(member));
    }

    /// <summary>Gives a member another rank (the server checks both ranks).</summary>
    public void SetGuildRank(long member, int rank)
    {
        if (Connection.Phase == ConnectionPhase.Online && Guild.InGuild) Send(new GuildRankMessage(member, rank));
    }

    /// <summary>The leader names and orders the ranks below its own.</summary>
    public void SetGuildRanks(IReadOnlyList<GuildRankRecord> ranks)
    {
        if (Connection.Phase != ConnectionPhase.Online || !Guild.InGuild) return;
        Guild.AwaitRanks();
        Send(new GuildRanksMessage(ranks));
    }

    /// <summary>The leader hands the leader rank to a member.</summary>
    public void HandGuildLead(long member)
    {
        if (Connection.Phase == ConnectionPhase.Online && Guild.InGuild) Send(new GuildLeadMessage(member));
    }

    /// <summary>Asks for the guild's storage (T-905), and keeps asking while the window stays open so others' moves arrive (T-810).</summary>
    public void OpenGuildStorage()
    {
        if (Connection.Phase != ConnectionPhase.Online || !Guild.InGuild) return;
        Guild.WatchStorage(true);
        Send(new GuildStorageOpenMessage());
    }

    /// <summary>The storage window closed (T-810): no more renewals, so the server's lease runs out.</summary>
    public void CloseGuildStorage() => Guild.WatchStorage(false);

    /// <summary>Puts <paramref name="quantity"/> units of bag entry <paramref name="entry"/> into the guild's storage (the server checks the rank, the room and the bag).</summary>
    public void DepositToGuild(long entry, int quantity)
    {
        if (Connection.Phase == ConnectionPhase.Online && Guild.InGuild && quantity > 0) Send(new GuildDepositMessage(entry, quantity, 0));
    }

    /// <summary>Puts coins into the guild's storage.</summary>
    public void DepositCurrencyToGuild(long amount)
    {
        if (Connection.Phase == ConnectionPhase.Online && Guild.InGuild && amount > 0) Send(new GuildDepositMessage(null, 0, amount));
    }

    /// <summary>Takes <paramref name="quantity"/> units of storage entry <paramref name="entry"/> out.</summary>
    public void WithdrawFromGuild(long entry, int quantity)
    {
        if (Connection.Phase == ConnectionPhase.Online && Guild.InGuild && quantity > 0) Send(new GuildWithdrawMessage(entry, quantity, 0));
    }

    /// <summary>Takes coins out of the guild's storage.</summary>
    public void WithdrawCurrencyFromGuild(long amount)
    {
        if (Connection.Phase == ConnectionPhase.Online && Guild.InGuild && amount > 0) Send(new GuildWithdrawMessage(null, 0, amount));
    }

    // ---- personal storage (T-818): intents only, while a storage service is open; the server checks the service, the room and the bag ----

    /// <summary>Puts <paramref name="quantity"/> units of bag entry <paramref name="entry"/> into the personal storage.</summary>
    public void DepositToStorage(long entry, int quantity)
    {
        if (StorageOpen && quantity > 0) Send(new StorageDepositMessage(entry, quantity, 0));
    }

    /// <summary>Puts coins into the personal storage.</summary>
    public void DepositCurrencyToStorage(long amount)
    {
        if (StorageOpen && amount > 0) Send(new StorageDepositMessage(null, 0, amount));
    }

    /// <summary>Takes <paramref name="quantity"/> units of storage entry <paramref name="entry"/> out.</summary>
    public void WithdrawFromStorage(long entry, int quantity)
    {
        if (StorageOpen && quantity > 0) Send(new StorageWithdrawMessage(entry, quantity, 0));
    }

    /// <summary>Takes coins out of the personal storage.</summary>
    public void WithdrawCurrencyFromStorage(long amount)
    {
        if (StorageOpen && amount > 0) Send(new StorageWithdrawMessage(null, 0, amount));
    }

    /// <summary>The storage window was closed by the player: the dialogue ends (so its service does on the server), and the window does not open again until a new talk.</summary>
    public void CloseStorage()
    {
        if (Dialogue.Service != Game.Shared.Vocabulary.ServiceIds.Storage) return;
        CloseDialogue();
        Dialogue.ServiceClosed();
        Storage.Close();
    }

    private bool StorageOpen => Connection.Phase == ConnectionPhase.Online && Dialogue.Service == Game.Shared.Vocabulary.ServiceIds.Storage;

    /// <summary>Writes the guild's notice (the server cleans it and checks the rank).</summary>
    public void WriteGuildNotice(string text)
    {
        if (Connection.Phase == ConnectionPhase.Online && Guild.InGuild) Send(new GuildNoticeMessage(text ?? string.Empty));
    }

    // ---- duo (T-1019): intents only; the server decides and says ----

    /// <summary>Raised for every <c>duo</c> message (for the scripted run).</summary>
    public event Action<DuoMessage>? DuoReceived;

    /// <summary>Raised for every <c>duo_list</c> message (for the scripted run).</summary>
    public event Action<DuoListMessage>? DuoListReceived;

    /// <summary>Raised for every duo ask (for the scripted run).</summary>
    public event Action<DuoAskedMessage>? DuoAskedReceived;

    /// <summary>Raised for every duo notice (for the scripted run).</summary>
    public event Action<DuoNoticeMessage>? DuoNoticeReceived;

    /// <summary>Raised for every duo refusal (for the scripted run).</summary>
    public event Action<DuoRefusedMessage>? DuoRefusedReceived;

    /// <summary>Sends the card being edited; the server checks it and answers with the card it holds.</summary>
    public void SaveDuoCard()
    {
        if (Connection.Phase == ConnectionPhase.Online && Duo.HasProfile) Send(new DuoCardMessage(Duo.Draft));
    }

    /// <summary>Asks for a page of the characters looking for a duo.</summary>
    public void DiscoverDuo(int page)
    {
        if (Connection.Phase == ConnectionPhase.Online) Send(new DuoDiscoverMessage(Math.Max(0, page)));
    }

    /// <summary>Asks a character by name to be this character's duo.</summary>
    public void AskDuo(string name)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (Connection.Phase == ConnectionPhase.Online && trimmed.Length > 0) Send(new DuoAskMessage(trimmed, null));
    }

    /// <summary>Asks a character of the discover list, by its entity id.</summary>
    public void AskDuo(long entity)
    {
        if (Connection.Phase == ConnectionPhase.Online && entity > 0) Send(new DuoAskMessage(null, entity));
    }

    /// <summary>Answers the ask this character has.</summary>
    public void AnswerDuo(bool accept)
    {
        if (Connection.Phase != ConnectionPhase.Online || Duo.Ask is null) return;
        Send(new DuoAnswerMessage(accept));
        Duo.Answered();
    }

    /// <summary>Breaks the bond (the panel asked once before).</summary>
    public void BreakDuo()
    {
        if (Connection.Phase == ConnectionPhase.Online && Duo.Bonded) Send(new DuoBreakMessage());
    }

    /// <summary>Checks in with the partner; the server decides whether the two are near.</summary>
    public void CheckInDuo()
    {
        if (Connection.Phase == ConnectionPhase.Online && Duo.Bonded) Send(new DuoCheckInMessage());
    }

    /// <summary>Asks to teleport to the partner; the server decides.</summary>
    public void TeleportToDuo()
    {
        if (Connection.Phase == ConnectionPhase.Online && Duo.Bonded) Send(new DuoTeleportMessage());
    }

    /// <summary>Asks to revive the partner; the server decides.</summary>
    public void ReviveDuo()
    {
        if (Connection.Phase == ConnectionPhase.Online && Duo.Bonded) Send(new DuoReviveMessage());
    }

    /// <summary>Raised for every <c>stall</c> message (T-1024; for the scripted run).</summary>
    public event Action<StallMessage>? StallReceived;

    /// <summary>Raised for every <c>stall_shown</c> message (T-1024; for the scripted run).</summary>
    public event Action<StallShownMessage>? StallShownReceived;

    /// <summary>Asks to open a stall with the list put together (T-1024): the entries, quantities and prices as typed. The server checks every one and decides.</summary>
    public void OpenStall()
    {
        if (Connection.Phase != ConnectionPhase.Online) return;
        var offers = Stalls.Offers(Inventory.Entries);
        if (offers.Count > 0) Send(new StallOpenMessage(Stalls.Sign, offers));
    }

    /// <summary>Asks to close the own stall (T-1024).</summary>
    public void CloseStall()
    {
        if (Connection.Phase == ConnectionPhase.Online) Send(new StallCloseMessage());
    }

    /// <summary>Asks for the listings of the stall of the player <paramref name="entity"/> (T-1024); answered with <c>stall_shown</c> or a refusal.</summary>
    public void ViewStall(long entity)
    {
        if (Connection.Phase == ConnectionPhase.Online) Send(new StallViewMessage(entity));
    }

    /// <summary>Asks to buy <paramref name="quantity"/> units of the listing <paramref name="entry"/> of the stall being looked at (T-1024). No price is sent: the server charges its own.</summary>
    public void BuyFromStall(long entry, int quantity)
    {
        if (Connection.Phase == ConnectionPhase.Online && Stalls.Shown is { Open: true } shown && quantity > 0) Send(new StallBuyMessage(shown.Target, shown.Stall, entry, quantity));
    }

    /// <summary>Raised for every <c>channels</c> message (T-1025; for the scripted run).</summary>
    public event Action<ChannelsMessage>? ChannelsReceived;

    /// <summary>Asks for the channels of the map the character stands on (T-1025): the channel panel was opened, or is open and a few seconds have passed.</summary>
    public void LookAtChannels()
    {
        if (Connection.Phase == ConnectionPhase.Online) Send(new ChannelListMessage());
    }

    /// <summary>Asks to stand on channel <paramref name="number"/> of this map (T-1025); the server decides, and answers with a fresh view and <c>channels</c>, or a refusal.</summary>
    public void SwitchChannel(int number)
    {
        if (Connection.Phase == ConnectionPhase.Online) Send(new ChannelSwitchMessage(number));
    }

    /// <summary>Raised for every <c>risk</c> message (T-1023; for the scripted run).</summary>
    public event Action<RiskMessage>? RiskReceived;

    /// <summary>Asks to switch a risk mode on or off (T-1023); the server decides, and answers with <c>risk</c> or a refusal.</summary>
    public void ToggleRisk(string modeId, bool on)
    {
        if (Connection.Phase == ConnectionPhase.Online) Send(new RiskToggleMessage(modeId, on));
    }

    /// <summary>Raised for every <c>war</c> message (T-1026; for the scripted run).</summary>
    public event Action<WarMessage>? WarReceived;

    /// <summary>Raised for every <c>war_match</c> message (T-1026; for the scripted run).</summary>
    public event Action<WarMatchMessage>? WarMatchReceived;

    /// <summary>Raised for every <c>war_result</c> message (T-1026; for the scripted run).</summary>
    public event Action<WarResultMessage>? WarResultReceived;

    /// <summary>Raised for every war notice (T-1026; for the scripted run).</summary>
    public event Action<WarNoticeMessage>? WarNoticeReceived;

    /// <summary>Raised for every war refusal (T-1026; for the scripted run).</summary>
    public event Action<WarRefusedMessage>? WarRefusedReceived;

    /// <summary>Asks how the wars stand (T-1026): the war panel was opened, or is open and a few seconds have passed.</summary>
    public void LookAtWars()
    {
        if (Connection.Phase == ConnectionPhase.Online) Send(new WarLookMessage());
    }

    /// <summary>The leader signs the guild up for a war (T-1026); the server decides.</summary>
    public void SignUpForWar(string war)
    {
        if (Connection.Phase == ConnectionPhase.Online) Send(new WarSignUpMessage(war));
    }

    /// <summary>The leader takes the sign-up back (T-1026).</summary>
    public void WithdrawFromWar(string war)
    {
        if (Connection.Phase == ConnectionPhase.Online) Send(new WarWithdrawMessage(war));
    }

    /// <summary>Asks for a place in the guild's match (T-1026); the server gives the places and sends the character in.</summary>
    public void JoinWar(string war)
    {
        if (Connection.Phase == ConnectionPhase.Online) Send(new WarJoinMessage(war));
    }

    /// <summary>Leaves the match the character is inside (T-1026).</summary>
    public void LeaveWar()
    {
        if (Connection.Phase == ConnectionPhase.Online) Send(new WarLeaveMessage());
    }

    /// <summary>Raised for every <c>queue</c> message (T-1021; for the scripted run).</summary>
    public event Action<QueueMessage>? QueueReceived;

    /// <summary>Raised for every found group (T-1021; for the scripted run).</summary>
    public event Action<QueueMatchMessage>? QueueMatchReceived;

    /// <summary>Raised for every queue notice (T-1021; for the scripted run).</summary>
    public event Action<QueueNoticeMessage>? QueueNoticeReceived;

    /// <summary>Raised for every queue refusal (T-1021; for the scripted run).</summary>
    public event Action<QueueRefusedMessage>? QueueRefusedReceived;

    /// <summary>Asks how the dungeon queue stands (T-1021): the queue panel was opened, or is open and a few seconds have passed.</summary>
    public void LookAtQueue()
    {
        if (Connection.Phase == ConnectionPhase.Online) Send(new QueueLookMessage());
    }

    /// <summary>Queues for one dungeon, or with null for any (T-1021); the server decides.</summary>
    public void JoinQueue(string? dungeon)
    {
        if (Connection.Phase == ConnectionPhase.Online) Send(new QueueJoinMessage(dungeon is null ? Array.Empty<string>() : new[] { dungeon }));
    }

    /// <summary>Leaves the dungeon queue (T-1021).</summary>
    public void LeaveQueue()
    {
        if (Connection.Phase == ConnectionPhase.Online) Send(new QueueLeaveMessage());
    }

    /// <summary>Confirms or declines the found group (T-1021).</summary>
    public void AnswerQueue(bool accept)
    {
        if (Connection.Phase != ConnectionPhase.Online || DungeonQueue.Match is null) return;
        Send(new QueueAnswerMessage(accept));
        DungeonQueue.Answered();
    }

    /// <summary>Leaves the party.</summary>
    public void LeaveParty()
    {
        if (Connection.Phase == ConnectionPhase.Online && Party.InParty) Send(new PartyLeaveMessage());
    }

    /// <summary>The leader takes a member out.</summary>
    public void KickFromParty(long member)
    {
        if (Connection.Phase == ConnectionPhase.Online && Party.Leading) Send(new PartyKickMessage(member));
    }

    /// <summary>The leader hands the leader to a member.</summary>
    public void HandPartyLead(long member)
    {
        if (Connection.Phase == ConnectionPhase.Online && Party.Leading) Send(new PartyLeadMessage(member));
    }

    /// <summary>Raised for every trade message (for the scripted run).</summary>
    public event Action<ServerMessage>? TradeReceived;

    /// <summary>Asks a player in view (tapped, or a party member) to trade, by its entity id; the server decides the rest.</summary>
    public void AskTrade(long entity)
    {
        if (Connection.Phase == ConnectionPhase.Online && entity > 0) Send(new TradeAskMessage(entity));
    }

    /// <summary>Answers the ask this character has.</summary>
    public void AnswerTrade(bool accept)
    {
        if (Connection.Phase != ConnectionPhase.Online || Trade.Ask is null) return;
        Send(new TradeAnswerMessage(accept));
        Trade.Answered();
    }

    /// <summary>Puts <paramref name="quantity"/> units of a carried entry in this side's offer (0 takes it out).</summary>
    public void OfferTrade(long entry, int quantity)
    {
        if (Connection.Phase == ConnectionPhase.Online && Trade.Open is not null) Send(new TradeOfferMessage(entry, Math.Max(0, quantity)));
    }

    /// <summary>The currency in this side's offer.</summary>
    public void OfferTradeCurrency(long amount)
    {
        if (Connection.Phase == ConnectionPhase.Online && Trade.Open is not null) Send(new TradeCurrencyMessage(Math.Max(0, amount)));
    }

    /// <summary>Locks this side's offer, or unlocks both.</summary>
    public void LockTrade(bool locked)
    {
        if (Connection.Phase == ConnectionPhase.Online && Trade.Open is not null) Send(locked ? new TradeLockMessage() : new TradeUnlockMessage());
    }

    /// <summary>Confirms the two offers drawn now (their version): offers that changed since are refused by the server.</summary>
    public void ConfirmTrade()
    {
        if (Connection.Phase == ConnectionPhase.Online && Trade.Open is { } trade && Trade.CanConfirm) Send(new TradeConfirmMessage(trade.Version));
    }

    /// <summary>Ends the ask this character made, or the trade.</summary>
    public void CancelTrade()
    {
        if (Connection.Phase == ConnectionPhase.Online) Send(new TradeCancelMessage());
    }

    /// <summary>A player was tapped in the world: the party panel offers to invite it (nothing goes to the server yet).</summary>
    public void TapPlayer(long entity)
    {
        // T-1024: a tap on a player with a stall looks at the stall; on the own character while its stall is open, it brings the stall window back.
        // T-1026: a tap on a fighter of the other team asks to attack it (or casts the skill that waits for its target), as a tap on a monster does.
        if (War.IsEnemy(entity))
        {
            TapEntity(entity);
            return;
        }
        if (entity == Party.OwnId)
        {
            if (Stalls.IsOpen) Stalls.Ask();
            else if (Dialogue.Service == Game.Shared.Vocabulary.ServiceIds.Vending) Stalls.BeginSetup();   // the service is still open: the list, as it was left
        }
        else if (World.Find(entity) is { Stall: not null })
        {
            ViewStall(entity);
            return;
        }
        Party.Tap(entity);
    }

    /// <summary>Binds the skill bar's slots to <see cref="PressSkill"/>, and a drag between them to <see cref="MoveSkillOnBar"/> (T-815).</summary>
    private sealed class SkillActivator(ClientSession session) : IHotbarActivator, IHotbarArranger
    {
        public void Activate(int index)
        {
            if (session.Skills.SkillAt(index) is { } skill) session.PressSkill(skill, session._lastViewNow);
        }

        public bool Move(int from, int to) => session.MoveSkillOnBar(from, to);

        public bool TakeOff(int index) => session.TakeSkillOffBar(index);

        public void DragStarted() => session.SkillDragStarted();
    }
}
