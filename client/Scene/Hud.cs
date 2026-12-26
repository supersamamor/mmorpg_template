using System.Collections.Generic;
using Game.Client.Core.World;
using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Net;
using Game.Client.Core.Quests;
using Game.Client.Core.Theme;
using Game.Client.Core.Ui;
using Game.Client.Core.Ui.Kit;
using Game.Client.Scene.HudParts;
using Game.Client.Scene.Kit;
using Game.Client.Core.Audio;
using Game.Client.Scene.Audio;
using Game.Shared.Vocabulary;
using Game.Shared.Protocol;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// The mobile UI shell (T-211, ARCHITECTURE §7.4), in the game's own look since T-1046 (design D-1045, direction A, arc layout): the ID card with the statuses, the
/// party and the tracker under it; the target or boss frame; Menu, Bag and the corner map; the chat strip with one message line; the skill arc around the Attack
/// button; the long-press info panel; and one full-screen panel (login, death, stops, refusals). Everything sits inside the device's safe area; sizes are in dp
/// times the UI scale, and touch targets never fall below the platform's minimum. Words come from <see cref="UiText"/> or the bundle, never from here.
/// The parts (<c>HudParts</c>) are not nodes: they paint onto two canvases, so the whole HUD's chrome is a handful of draw calls, and they redraw only when a
/// version counter says something changed: a frame with no news costs integer comparisons. Where the parts go is <see cref="HudLayout"/>, pure numbers.
/// </summary>
public sealed partial class Hud
{
    // Layout in dp at UI scale 1 (physical dp after the scale is applied).
    private const double EdgeMarginDp = 8;
    private const double AutopilotMaxWidthDp = 260;   // the longest fixed line of the indicator at scale 1; wider would take the world's taps
    private const double BodyFontDp = 16;
    private const double SlotFontDp = 13;      // the dragged skill's name, before fitting (T-222)
    private const double SlotFontMinDp = 9;
    private const double TrackerFontDp = 13;
    private const double ButtonDp = 48;
    private const double PanelWidthDp = 420;
    private const double InfoWidthDp = 150;

    private readonly ClientConfig _config;
    private readonly ClientSession? _session;
    private readonly DisplayBundle? _bundle;
    private readonly Node _host;
    private readonly Viewport _viewport;
    private readonly Window _window;
    private readonly UserPreferences _prefs;
    private readonly UiSkin _skin;   // T-1046: the game's UI look; its theme is on the root, so every panel takes it
    private Theme _theme => _skin.Theme;   // the skin swaps between two copies on a layout: never kept
    private KitGallery? _gallery;
    private readonly CanvasLayer _layer = new();
    private readonly Control _root = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Control _safe = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly List<Control> _interactive = new();

    // The parts (T-1046): painted on the context's canvases; each owns its lines of text and its touch target.
    private readonly HudContext _hud;
    private readonly IdCardPart _card;
    private readonly StatusRowPart _statuses;
    private readonly LineChipPart _riskChip;
    private readonly PartyBlockPart _party;
    private readonly TrackerPart _tracker;
    private readonly DailyTrackPart _dtr;
    private readonly TargetFramePart _target;
    private readonly LineChipPart _eventChip;
    private readonly MinimapFramePart _mapFrame;
    private readonly HudButtonPart _menuButton;
    private readonly HudButtonPart _bagButton;
    private HudButtonPart? _chatButton;
    private readonly ChatStripPart _strip;
    private readonly SkillArcPart _arc;
    private readonly Control _stripLayer = new() { MouseFilter = Control.MouseFilterEnum.Ignore };   // the chat panel's button and last lines, over the canvases
    private HudLayoutResult _layout = new() { Arc = new SkillArc(default, [], default, 1, 0, 0) };
    private HudLayoutInput _layoutInput;
    private KitMetrics _kit = KitMetrics.Default;
    private LookView? _portraitView;   // the still of the own character on the ID card: rendered when the look changes, never every frame
    private readonly PhaseCue _cue = new();

    // Lines that are real controls: they wrap, and show only now and then.
    private readonly Label _banner = new() { ThemeTypeVariation = KitStyle.World, HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
    // Kit controls are made in the constructor, after the skin: made here they would take the styles of no theme.
    private readonly MessageLine _announcement;   // T-806: staff's announcement, under the target frame
    private readonly MessageLine _message;        // the one message line: a toast or a refusal
    private readonly MenuSheet _menu;
    private readonly StatusSheet _statusSheet;
    private readonly ConfirmSheet _logoutConfirm;
    private string _connectionText = string.Empty;

    /// <summary>What the announcement line shows now (T-801's scripted run reads it).</summary>
    public string AnnouncementText => _announcementShown;

    private string _announcementShown = string.Empty;
    private string _messageShown = string.Empty;
    private readonly Button _uiSize = new();
    private InventoryPanel? _bag;
    private SkillPanel? _skillPanel;
    private StatsPanel? _statsPanel;
    private DialoguePanel? _dialoguePanel;
    private ShopPanel? _shopPanel;
    private QuestPanel? _questPanel;
    private ChatPanel? _chatPanel;   // T-901: the strip at the bottom, and the panel at the top
    private GuildPanel? _guildPanel;   // T-904: the invite prompt
    private PartyPanel? _partyPanel;   // T-902: the invite prompt and the marks of members off the screen
    private SupportPanel? _supportPanel;   // T-1097: support mode's sheet, opened by a member's Follow
    private DuoPanel? _duoPanel;       // T-1019: the ask prompt
    private QueuePanel? _queuePanel;   // T-1021: the match prompt
    private WarPanel? _warPanel;       // T-1026: the score line and the result
    private RiskPanel? _riskPanel;     // T-1023: the risk modes and the pouch
    private MapChannelPanel? _channelPanel;   // T-1025: opened from the full map's heading on a map with channels
    private int _channelShown = -1;           // the channel the connection line last named (0: none)
    private StallPanel? _stallPanel;   // T-1024: the vending stall: opened by the stall skill, by the own open stall, and by a tap on another player's stall
    private TradePanel? _tradePanel;   // T-903: the trade window while a trade is open, and the ask prompt
    private StoragePanel? _guildStoragePanel;   // T-905: opened from the guild panel's Storage button
    private StoragePanel? _storagePanel;        // T-818: the personal storage, opened by a storage NPC's service
    private GuildRanksPanel? _guildRanksPanel;   // T-810: the leader's rank editor, opened from the guild panel
    private MinimapView? _minimap;   // T-812: the corner map inside its frame where it has room, and the full map
    private Rect2? _cornerPlaced;   // where the corner map was put last (null: hidden), in the safe area's coordinates
    private readonly Button _minimapSwitch = new();   // T-812: the corner map on or off, in the options panel
    private readonly Button _stickSwitch = new();     // T-1064: the floating stick on or off
    private readonly Button _stickSideSwitch = new(); // T-1064: the stick on the left or the right (the HUD mirrored)
    private readonly Button _effectsSwitch = new();   // T-1092 batch c: effects full or reduced
    private Func<long, bool>? _onCornerMap;
    private WardrobePanel? _wardrobe;   // T-708
    private int _questVersion = -1;
    private int _trackVersion = -1;
    // The autopilot indicator (T-605): under the target frame, so no other part can cover it and it covers none. It shows only while a run is on or paused: what it
    // does and the quest, or why it waits and what to do about it. A touch target; a tap stops the run. Trimmed to its width with an ellipsis.
    private readonly Button _autopilot = new()
    {
        Visible = false, Alignment = HorizontalAlignment.Left, AutowrapMode = TextServer.AutowrapMode.Off, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
    };
    private int _autopilotVersion = -1;
    private bool _compactCentre;   // T-811: a short screen: the indicator is one line at the touch minimum
    private bool _indicatorWanted;
    private string _indicatorText = string.Empty;
    private int _autopilotQuestVersion = -1;
    private bool _autopilotOnline;
    private string? _pendingShown;
    private readonly CenterContainer _soundCenter = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
    private readonly PanelContainer _soundPanel = new() { MouseFilter = Control.MouseFilterEnum.Stop };
    private readonly GridContainer _soundGrid = new() { Columns = 2, MouseFilter = Control.MouseFilterEnum.Ignore };
    // T-1064: the Options rows scroll on a screen too short for all of them (the stick's two switches made a fifth row).
    private readonly ScrollContainer _soundScroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, MouseFilter = Control.MouseFilterEnum.Pass };
    private readonly Button _soundMute = new();
    private readonly Button _soundClose = new() { Text = UiText.Close };
    private readonly Button[] _soundBus = new Button[BusMixer.Buses.Length];

    private int _slotFontPx = 13, _slotFontMinPx = 9;
    private float _slotPadPx = 6;
    private readonly HotbarModel? _hotbarModel;
    // T-815: a long press on a filled slot, then drag: the skill follows the finger above it, the slot under the finger is lit, a drop outside the bar cancels.
    private readonly HotbarDrag _drag;
    private readonly Button _ghost = new() { MouseFilter = Control.MouseFilterEnum.Ignore, FocusMode = Control.FocusModeEnum.None, Visible = false,
        AutowrapMode = TextServer.AutowrapMode.WordSmart, ClipText = false, ZIndex = 100 };
    private int _dragOver = -1;
    private Tween? _ghostTween;

    private readonly PanelContainer _info = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
    private readonly Label _infoTitle = Wrapped();
    private readonly Label _infoSubtitle = Wrapped();

    private readonly ColorRect _panel = new() { Color = new Color(0, 0, 0, 0.72f) };
    private readonly CenterContainer _panelCenter = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly VBoxContainer _panelBox = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _panelTitle = Wrapped(HorizontalAlignment.Center);
    private AccountPanel? _accountPanel;   // sign-in and character select (T-701), in the full-screen panel
    private readonly Button _panelButton = new();

    private Action? _panelAction;
    private int _uiVersion = -1;
    private int _statsVersion = -1;
    private int _connectionVersion = -1;
    private bool _addressRefused;   // T-820: whether the refusal screen of a world's address shows
    private int _hotbarVersion = -1;
    private int _levelUpSerial;
    private double _levelFlashEnds;
    private int _infoToken;
    private bool _infoPlacePending;
    private int _infoPlaceFrames;
    private Vector2 _infoAnchor;
    private ScreenMetrics _metrics;
    private bool _hasMetrics;
    private double _scale = 1;
    private Vector2 _lastCanvas;
    private Vector2I _lastWindow;
    private Rect2I _lastSafe;
    private bool _online;

    /// <summary>Builds the HUD under <paramref name="parent"/>. Without a session, only <see cref="ShowRefusal"/> makes sense.</summary>
    /// <param name="parent">Where it goes.</param>
    /// <param name="config">Settings.</param>
    /// <param name="session">The client, or null for a refusal screen only.</param>
    /// <param name="bundle">The display bundle, or null.</param>
    /// <param name="looks">Makes a view of a character for the account screens and the ID card (T-706; true: a turning one), or null.</param>
    /// <param name="catalog">The theme, for the UI art (T-1046); without one the UI is drawn flat in the token colours.</param>
    public Hud(Node parent, ClientConfig config, ClientSession? session, DisplayBundle? bundle, Func<bool, LookView>? looks = null, ThemeCatalog? catalog = null)
    {
        // First: the panels built below take their styles from the current skin as they are made.
        _skin = new UiSkin(catalog);
        _config = config;
        _session = session;
        _bundle = bundle;
        _host = parent;
        _viewport = parent.GetViewport();
        _window = parent.GetWindow();
        _hotbarModel = session?.Hotbar;
        _drag = new HotbarDrag(config.LongPressSeconds, 0);
        _prefs = UserPrefsStore.Load();
        _scale = _prefs.EffectiveUiScale(config);

        parent.AddChild(_layer);
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.Theme = _theme;
        _layer.AddChild(_root);
        _root.AddChild(_safe);

        _announcement = new MessageLine(MessageKind.Announcement, string.Empty) { Visible = false };
        _message = new MessageLine(MessageKind.Toast, string.Empty) { Visible = false };
        _menu = new MenuSheet();
        _statusSheet = new StatusSheet();
        _logoutConfirm = new ConfirmSheet();

        // T-1046: the canvases first (everything else lies over them), then the parts in the order they are painted.
        _hud = new HudContext(_safe, _interactive, Tap);
        _card = new IdCardPart(_hud, () => _statsPanel?.SetOpen(!_statsPanel.Open));
        _statuses = new StatusRowPart(_hud, OpenStatusSheet);
        _riskChip = new LineChipPart(_hud, UiKeys.Glyphs.Fire, true, () => _riskPanel?.SetOpen(true));
        _party = new PartyBlockPart(_hud, () => _partyPanel?.SetOpen(true));
        _tracker = new TrackerPart(_hud, () => _questPanel?.SetOpen(!_questPanel.Open));
        _dtr = new DailyTrackPart(_hud, () =>
        {
            _questPanel?.SetOpen(true);
            _questPanel?.ShowChecklist(true);
        });
        _target = new TargetFramePart(_hud);
        _eventChip = new LineChipPart(_hud, UiKeys.Glyphs.Clock, false, null);
        _mapFrame = new MinimapFramePart(_hud);
        _menuButton = new HudButtonPart(_hud, UiKeys.Glyphs.Menu, UiText.Menu, () => SetMenu(!_menu.Open));
        _bagButton = new HudButtonPart(_hud, UiKeys.Glyphs.Bag, UiText.Bag, () => _bag?.SetOpen(!_bag.Open));
        _strip = new ChatStripPart(_hud);
        _arc = new SkillArcPart(_hud, _hotbarModel?.PageSize ?? 0, OnAttack, OnNextPage);   // T-1082: the arc shows one page of the bar
        _arc.SetPage(_hotbarModel?.Page ?? 0, _hotbarModel?.PageCount ?? 1);
        _stick = new StickPart(_hud);   // T-1064
        for (var i = 0; i < _arc.Slots.Count; i++)
        {
            var index = i;
            var slot = _arc.Slots[i];
            slot.Pressed += () => OnSlotPressed(index);
            slot.GuiInput += input => OnSlotInput(index, slot, input);   // T-815: a long press and drag rearranges the bar
            _interactive.Add(slot);
        }
        _stripLayer.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _safe.AddChild(_stripLayer);
        _safe.AddChild(_banner);
        _safe.AddChild(_autopilot);
        _safe.AddChild(_announcement);
        _safe.AddChild(_message);
        _autopilot.Pressed += () => { Tap(); _session?.StopAutopilot(); };
        _interactive.Add(_autopilot);
        if (session is not null && looks is not null)
        {
            _portraitView = looks(false);
            _portraitView.Frame.Visible = false;   // the card paints its texture; the control only gives the view its size
            _safe.AddChild(_portraitView.Frame);
        }
        _menu.TilePressed += OnMenuTile;
        _menu.CloseRequested += () => { Tap(); SetMenu(false); };
        _menu.LogoutPressed += () =>
        {
            Tap();
            SetMenu(false);
            _logoutConfirm.Ask(UiText.LogoutAsk, UiText.LogoutConsequence, UiText.LogoutStay, UiText.LogoutYes, UiKeys.Glyphs.Door);
        };
        _logoutConfirm.Confirmed += () => { Tap(); _session?.Logout(Clocks.Wall()); };
        _logoutConfirm.Cancelled += Tap;
        _safe.AddChild(_menu);
        _safe.AddChild(_statusSheet);
        _interactive.Add(_menu);
        _interactive.Add(_statusSheet);
        foreach (var tile in _menu.Tiles) _interactive.Add(tile);
        _interactive.Add(_menu.CloseButton);
        _interactive.Add(_menu.LogoutButton);

        _uiSize.Pressed += () => { Tap(); CycleScale(); };
        BuildSoundPanel();

        // T-812: before the panels, so every panel opened over the corner map covers it; under the canvases, so its frame and name band are drawn over it.
        if (session is not null && bundle is not null)
        {
            _minimap = new MinimapView(_safe, session, bundle, config, _interactive, Tap);
            _safe.MoveChild(_minimap.Corner, 0);
        }

        if (session is not null && bundle is not null) _bag = new InventoryPanel(_safe, session, bundle, _interactive, Tap) { Portrait = () => _card.Picture };   // T-1046: the doll shows the ID card's still
        if (session is not null && bundle is not null) _skillPanel = new SkillPanel(_safe, session, bundle, _interactive, Tap);
        WireRowDrag(config);   // T-816: a skill lifted from the panel onto the bar (HudSkillDrag.cs)
        if (session is not null && bundle is not null)
        {
            _dialoguePanel = new DialoguePanel(_safe, session, bundle, _interactive, Tap);
            // A service the server opened (refining at a smith) is a panel of its own: the bag, where the refine button lives.
            session.ServiceOpened += opened => { if (opened.Service == ServiceIds.Refine) _bag?.SetOpen(true); };
            _shopPanel = new ShopPanel(_safe, session, bundle, _interactive, Tap);   // the shop service is a panel of its own (T-603)
        }
        if (session is not null && bundle is not null)
        {
            _wardrobe = new WardrobePanel(_safe, session, bundle, looks?.Invoke(true), _interactive, Tap) { BackToBag = () => _bag?.SetOpen(true) };
            _bag!.ShowWardrobe = () => _wardrobe.SetOpen(true);
        }
        if (session is not null && bundle is not null) _questPanel = new QuestPanel(_safe, session, bundle, _interactive, Tap, Clocks.Wall);
        if (session is not null) _partyPanel = new PartyPanel(_safe, session, bundle, _interactive, Tap);
        if (session is not null) _duoPanel = new DuoPanel(_safe, session, bundle, _interactive, Tap);   // T-1019
        if (_partyPanel is not null) _partyPanel.OpenDuo = () => { _partyPanel.SetOpen(false); _duoPanel?.SetOpen(true); };
        if (session is not null) _queuePanel = new QueuePanel(_safe, session, _interactive, Tap);   // T-1021
        if (_partyPanel is not null) _partyPanel.OpenQueue = () => { _partyPanel.SetOpen(false); _queuePanel?.SetOpen(true); };
        if (session is not null) _supportPanel = new SupportPanel(_safe, session, bundle, _interactive, Tap);   // T-1097
        if (_partyPanel is not null) _partyPanel.OpenSupport = (id, name) => { _partyPanel.SetOpen(false); _supportPanel?.ShowFor(id, name); };
        if (session is not null) _riskPanel = new RiskPanel(_safe, session, bundle, _interactive, Tap);   // T-1023
        if (session is not null) _channelPanel = new MapChannelPanel(_safe, session, _interactive, Tap);   // T-1025
        if (_minimap is not null) _minimap.OpenChannels = () => { _minimap.SetOpen(false); _channelPanel?.SetOpen(true); };
        if (_bag is not null) _bag.ShowRisk = () => _riskPanel?.SetOpen(true);
        if (session is not null) _stallPanel = new StallPanel(_safe, session, bundle, _interactive, Tap);   // T-1024
        if (session is not null) _tradePanel = new TradePanel(_safe, session, bundle, _interactive, Tap);
        if (session is not null) _guildPanel = new GuildPanel(_safe, session, bundle?.GuildEmblems ?? [], _interactive, Tap);   // T-904
        if (session is not null) _guildStoragePanel = new StoragePanel(_safe, session, new Game.Client.Core.Storage.GuildStorageSource(session), bundle, _interactive, Tap);   // T-905
        if (session is not null) _storagePanel = new StoragePanel(_safe, session, new Game.Client.Core.Storage.PersonalStorageSource(session), bundle, _interactive, Tap);   // T-818
        if (_guildPanel is not null) _guildPanel.OpenStorage = () => { _guildPanel.SetOpen(false); _guildStoragePanel?.SetOpen(true); };
        if (session is not null) _guildRanksPanel = new GuildRanksPanel(_safe, session, _interactive, Tap);   // T-810
        if (_guildPanel is not null) _guildPanel.OpenRanks = () => { _guildPanel.SetOpen(false); _guildRanksPanel?.SetOpen(true); };
        if (session is not null) _warPanel = new WarPanel(_safe, session, bundle, _interactive, Tap);   // T-1026
        if (_guildPanel is not null) _guildPanel.OpenWar = () => { _guildPanel.SetOpen(false); _warPanel?.SetOpen(true); };
        if (session is not null)
        {
            _chatPanel = new ChatPanel(_safe, _stripLayer, session, _interactive, Tap)
            {
                OpenParty = () => { _chatPanel?.SetOpen(false); _partyPanel?.SetOpen(true); },   // T-902
                OpenGuild = () => { _chatPanel?.SetOpen(false); _guildPanel?.SetOpen(true); },   // T-904
                OpenMap = () => { _chatPanel?.SetOpen(false); _minimap?.SetOpen(true); },   // T-812
            };
            _chatButton = new HudButtonPart(_hud, UiKeys.Glyphs.Chat, string.Empty, null, _chatPanel.OpenButton);
        }
        if (session is not null)
        {
            _statsPanel = new StatsPanel(_safe, session, _interactive, Tap);
            if (_skillPanel is not null)
            {
                _skillPanel.ShowStats = () => _statsPanel.SetOpen(true);
                _statsPanel.BackToSkills = () => _skillPanel.SetOpen(true);
            }
        }

        _infoTitle.HorizontalAlignment = HorizontalAlignment.Left;
        var infoBox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        infoBox.AddChild(_infoTitle);
        infoBox.AddChild(_infoSubtitle);
        _info.AddChild(infoBox);
        _info.ThemeTypeVariation = KitStyle.Chip;
        UiSkin.OnPaper(_info);
        _safe.AddChild(_info);
        _safe.AddChild(_logoutConfirm);   // over everything a player can have open when asking to log out
        _interactive.Add(_logoutConfirm);

        _panel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(_panel);
        _panel.AddChild(_panelCenter);
        _panelCenter.AddChild(_panelBox);
        _panelBox.AddChild(_panelTitle);
        _panelBox.AddChild(_panelButton);
        _panelButton.Pressed += () => _panelAction?.Invoke();
        if (session is not null && bundle is not null) _accountPanel = new AccountPanel(_panel, session, bundle, config, _interactive, Tap, looks);
        _interactive.Add(_uiSize);
        _interactive.Add(_panelButton);

        _root.AddChild(_ghost);   // T-815: last, over everything; never in _interactive (it takes no touch)

        ApplyLayout();
        _viewport.SizeChanged += ApplyLayout;
    }

    /// <summary>The text on screen in the panel, for the scripted run.</summary>
    public string PanelText => !_panel.Visible ? string.Empty : _accountPanel is { Open: true } accounts ? accounts.Text : _panelTitle.Text;

    /// <summary>True when the panel's button shows, for the scripted run.</summary>
    public bool PanelButtonShown => _panel.Visible && _panelCenter.Visible && _panelButton.Visible;

    /// <summary>The sign-in and character-select screens (T-701), or null without a session.</summary>
    public AccountPanel? Accounts => _accountPanel;

    /// <summary>The metrics the layout was last made for.</summary>
    public ScreenMetrics Metrics => _metrics;

    /// <summary>The UI scale in use.</summary>
    public double Scale => _scale;

    /// <summary>Canvas units in one dp, for the input code's thresholds.</summary>
    public double UnitsPerDp => _hasMetrics ? _metrics.UnitsPerDp : 1;

    /// <summary>The info panel shows (for the scripted run).</summary>
    public bool InfoShown => _info.Visible;

    /// <summary>The info panel's two lines (for the scripted run).</summary>
    public string InfoText => _infoTitle.Text + "|" + _infoSubtitle.Text;

    /// <summary>The info panel's size now (for the scripted run).</summary>
    public Vector2 InfoSize => _info.Size;

    /// <summary>
    /// The skill slots' touch targets, in order (for the scripted run). T-1046: they draw nothing themselves; <see cref="SlotText"/> says what a slot shows.
    /// T-1082: the slots of the page shown; <see cref="ShowSlot"/> turns to the page of a bar slot.
    /// </summary>
    public IReadOnlyList<Button> HotbarSlots => _arc.Slots;

    /// <summary>T-1082: the page button (for the scripted runs).</summary>
    public Button PageButton => _arc.PageButton;

    /// <summary>T-1082: the page the arc draws, 0 first, and how many there are (for the scripted runs).</summary>
    public (int Page, int Pages) PageShown => _arc.PageShown;

    /// <summary>T-1082: the number on the page button, as drawn (for the scripted runs).</summary>
    public string PageWords => _arc.PageWords;

    /// <summary>
    /// T-1082, for the scripted runs: shows the page bar slot <paramref name="barIndex"/> is on and returns where it is among <see cref="HotbarSlots"/> (-1: no such slot).
    /// </summary>
    public int ShowSlot(int barIndex)
    {
        if (_hotbarModel is null) return -1;
        var page = _hotbarModel.PageOf(barIndex);
        if (page < 0) return -1;
        if (_hotbarModel.ShowPage(page)) PageChanged();
        return _hotbarModel.ShownIndex(barIndex);
    }

    /// <summary>
    /// What slot <paramref name="index"/> shows, for the scripted runs: its number, the skill's name, the whole seconds of cooldown left, the cost badge and the
    /// words above it, a line each (<see cref="HotbarText.Compose"/> first).
    /// </summary>
    public string SlotText(int index)
    {
        var view = _arc.View(index);
        var text = HotbarText.Compose(_hotbarModel?.BarIndex(index) is >= 0 and var bar ? bar : index, view.Name, view.Seconds);   // T-1082: numbered as the bar
        if (view.Cost.Length > 0 && view.Name is not null) text += "\n" + view.Cost;
        if (_arc.LabelOf(index) is { Length: > 0 } label) text += "\n" + label;
        return text;
    }

    /// <summary>The state slot <paramref name="index"/> is drawn in (for the scripted runs).</summary>
    public SlotState SlotStateOf(int index) => _arc.View(index).State;

    /// <summary>The Attack button (T-1046), for the scripted runs.</summary>
    public Button AttackButton => _arc.AttackButton;

    /// <summary>The Menu button (T-1046), for the scripted runs.</summary>
    public Button MenuButton => _menuButton.Touch;

    /// <summary>The Menu sheet (T-1046), for the scripted runs.</summary>
    public MenuSheet Menu => _menu;

    /// <summary>The UI size button: in the options panel since T-1046 (Menu, Options).</summary>
    public Button UiSizeButton => _uiSize;

    /// <summary>How many times a hotbar slot was pressed, and what the last press came to (for the scripted run).</summary>
    public int HotbarPresses { get; private set; }

    /// <summary>What the last hotbar press came to.</summary>
    public HotbarPress LastHotbarPress { get; private set; }

    /// <summary>How many nodes the HUD is made of (for measuring).</summary>
    public int NodeCount
    {
        get
        {
            var count = 0;
            foreach (var _ in Walk(_layer)) count++;
            return count;
        }
    }

    /// <summary>How many times the HUD's two canvases drew: the static one and the fast one (for measuring: a quiet frame draws neither).</summary>
    public (int Static, int Fast) CanvasDraws => (_hud.Static.Draws, _hud.Fast.Draws);

    private long _tappedShown;

    /// <summary>The duo panel (T-1019), or null without a session.</summary>
    public DuoPanel? Duo => _duoPanel;

    /// <summary>The dungeon queue's panel and match prompt (T-1021), or null without a session.</summary>
    public QueuePanel? Queue => _queuePanel;

    /// <summary>The guild war's panel, score line and result (T-1026), or null without a session.</summary>
    public WarPanel? War => _warPanel;

    /// <summary>The channel list of a hub map (T-1025), or null without a session.</summary>
    public MapChannelPanel? Channels => _channelPanel;

    /// <summary>
    /// The connection in a word or two, or on a map with channels the channel's name (T-1025's scripted run reads the channel off it). T-1046: shown in the Menu
    /// sheet's footer with the world's name; the corner map's band names the channel too.
    /// </summary>
    public string ConnectionText => _connectionText;

    /// <summary>The risk modes' panel with the pouch (T-1023), or null without a session.</summary>
    public RiskPanel? Risk => _riskPanel;

    /// <summary>The vending stall's window (T-1024), or null without a session.</summary>
    public StallPanel? Stall => _stallPanel;

    /// <summary>The guild panel (T-904), or null without a session.</summary>
    public GuildPanel? Guild => _guildPanel;

    /// <summary>The guild storage window (T-905), or null without a session.</summary>
    public StoragePanel? GuildStorage => _guildStoragePanel;

    /// <summary>The personal storage window (T-818).</summary>
    public StoragePanel? Storage => _storagePanel;

    /// <summary>The guild's rank editor (T-810), or null without a session.</summary>
    public GuildRanksPanel? GuildRanks => _guildRanksPanel;

    /// <summary>True while the target frame shows the target's guild emblem (T-904).</summary>
    public bool TargetEmblemShown => _target.EmblemShown;

    /// <summary>The party panel (T-902), or null without a session.</summary>
    public PartyPanel? Party => _partyPanel;

    /// <summary>Support mode's sheet (T-1097), or null without a session.</summary>
    public SupportPanel? Support => _supportPanel;

    /// <summary>The trade window and ask prompt (T-903), or null without a session.</summary>
    public TradePanel? Trade => _tradePanel;

    /// <summary>
    /// The marks of party members off the screen (T-902): after the camera moved, every frame. <paramref name="groundAt"/> gives the ground's height at a point.
    /// </summary>
    public void UpdatePartyMarks(Camera3D camera, Func<double, double, float> groundAt)
    {
        if (_partyPanel is null || _session is null) return;
        _partyPanel.UpdateMarks(camera, _session.Connection.Phase == ConnectionPhase.Online ? _session.World.MapId : null, _safe.GlobalPosition, groundAt, _onCornerMap);
    }

    /// <summary>Draws everything again from the model on the next <see cref="Refresh"/>.</summary>
    public void ForceRefresh()
    {
        _uiVersion = -1;
        _statsVersion = -1;
        _connectionVersion = -1;
        _hotbarVersion = -1;
        _questVersion = -1;
        _trackVersion = -1;
        _autopilotVersion = -1;
        _eventVersion = -1;
        _statusVersion = -1;
        _partyVersion = -1;
        _riskVersion = -1;
        _menuCounts = -1;
        _shownTarget = -2;
        _cardKey = -1;
        _mapShown = null;
        _samples = HudSampleState.None;
        _footerDirty = true;
        if (_chatPanel is not null && !SampleChatLines) _chatPanel.ShowStripSamples(false);
        _menu.Visible = false;
        _statusSheet.Close();
        _layoutDirty = true;
    }

    /// <summary>Presses the panel's button, as a tap on it would.</summary>
    public void PressPanelButton() => _panelAction?.Invoke();

    /// <summary>Shows or hides the whole HUD (only to measure what it costs).</summary>
    public void SetVisible(bool visible) => _layer.Visible = visible;

    /// <summary>A permanent refusal: a bundle this build cannot use (§5.4). There is no way forward from it except an update.</summary>
    public void ShowRefusal(string text) => ShowPanel(text, null, null);

    /// <summary>
    /// True if a canvas position is over something that takes touches (a button, a field, or the full-screen panel). Such a touch never reaches the world.
    /// </summary>
    public bool Blocks(Vector2 position)
    {
        if (_panel.Visible) return true;
        for (var i = 0; i < _interactive.Count; i++)
        {
            var control = _interactive[i];
            if (control.IsVisibleInTree() && control.GetGlobalRect().HasPoint(position)) return true;
        }
        return false;
    }

    /// <summary>Shows the info panel near <paramref name="at"/> (a canvas position), kept inside the safe area, for a few seconds.</summary>
    public void ShowInfo(string title, string subtitle, Vector2 at)
    {
        _infoTitle.Text = title;
        _infoSubtitle.Text = subtitle;
        _infoSubtitle.Visible = subtitle.Length > 0;
        // Its height is only known once the containers have wrapped the text at this width, so it is placed on the next frame (Refresh), invisible until then.
        _info.ResetSize();
        _info.Modulate = new Color(1, 1, 1, 0);
        _info.Visible = true;
        _infoAnchor = at;
        _infoPlacePending = true;
        _infoPlaceFrames = 0;

        var token = ++_infoToken;
        _host.GetTree().CreateTimer(_config.InfoPanelSeconds).Timeout += () =>
        {
            if (token == _infoToken) _info.Visible = false;
        };
    }

    private void PlaceInfo()
    {
        // The first frame lets the labels wrap, the second shrinks the panel to the wrapped text; then it can be placed (and shown).
        if (_infoPlaceFrames++ == 0)
        {
            _info.ResetSize();
            return;
        }
        _infoPlacePending = false;
        var size = _info.Size;
        var safe = _metrics.Safe;
        var gap = (float)(EdgeMarginDp * _scale * UnitsPerDp);
        var x = Mathf.Clamp(_infoAnchor.X + gap - (float)safe.X, 0, Mathf.Max(0, (float)safe.Width - size.X));
        var y = Mathf.Clamp(_infoAnchor.Y - size.Y - gap - (float)safe.Y, 0, Mathf.Max(0, (float)safe.Height - size.Y));
        _info.Position = new Vector2(x, y);
        _info.Modulate = Colors.White;
    }

    /// <summary>Hides the info panel (any touch elsewhere does).</summary>
    public void HideInfo()
    {
        if (!_info.Visible) return;
        _infoToken++;
        _info.Visible = false;
    }

    /// <summary>The inventory panel, or null without a session.</summary>
    public InventoryPanel? Bag => _bag;

    /// <summary>The wardrobe panel (T-708), or null without a session.</summary>
    public WardrobePanel? Wardrobe => _wardrobe;

    /// <summary>The skill tree panel (T-502; for the scripted run).</summary>
    public SkillPanel? Skills => _skillPanel;

    /// <summary>The stats panel (T-503), or null without a session.</summary>
    public StatsPanel? Stats => _statsPanel;

    /// <summary>The shop panel (T-603), or null without a session.</summary>
    public ShopPanel? Shop => _shopPanel;

    /// <summary>The dialogue panel (T-601), or null without a session.</summary>
    public DialoguePanel? Dialogue => _dialoguePanel;

    /// <summary>
    /// The way to the skill panel, for the scripted runs: since T-1046 the Menu sheet's Skills tile (the HUD has no Skills button of its own). A press opens the
    /// panel, a second closes it.
    /// </summary>
    public Button SkillsButton => _menu.Tile(MenuTile.Skills);

    /// <summary>The Bag button: it opens the inventory panel, a second press closes it.</summary>
    public Button BagButton => _bagButton.Touch;

    /// <summary>The minimap and full map (T-812), or null without a session.</summary>
    public MinimapView? Minimap => _minimap;

    /// <summary>The options panel's minimap switch (T-812).</summary>
    public Button MinimapSwitch => _minimapSwitch;

    /// <summary>The player's choice: the corner map shows (T-812), kept in the user preferences.</summary>
    public bool MinimapWanted => _prefs.Minimap;

    /// <summary>Turns the corner map on or off and stores the choice on the device, as the other preferences (T-812).</summary>
    public void SetMinimapWanted(bool on)
    {
        _prefs.Minimap = on;
        var stored = UserPrefsStore.Load();   // the sound settings keep their own copy: write only this choice over what is stored
        stored.Minimap = on;
        UserPrefsStore.Save(stored);
        _minimapSwitch.Text = UiText.MinimapSetting(on);
        _layoutDirty = true;
    }

    /// <summary>T-1092 batch c: the options panel's effects switch (full or reduced).</summary>
    public Button EffectsSwitch => _effectsSwitch;

    /// <summary>T-1092 batch c (D-1091 choice 7): the player chose Reduced effects (others' lasting looks and the zones' accents off), kept on the device.</summary>
    public bool ReducedEffects => _prefs.ReducedEffects;

    /// <summary>Turns Reduced effects on or off and stores the choice on the device, as the other preferences. A look only: nothing is sent to the server.</summary>
    public void SetReducedEffects(bool reduced)
    {
        _prefs.ReducedEffects = reduced;
        var stored = UserPrefsStore.Load();   // the sound settings keep their own copy: write only this choice over what is stored
        stored.ReducedEffects = reduced;
        UserPrefsStore.Save(stored);
        _effectsSwitch.Text = UiText.EffectsSetting(reduced);
    }

    /// <summary>Finds an item icon texture by asset key (set once the theme is loaded).</summary>
    public Func<string, Texture2D?>? IconLoader
    {
        get => _iconLoader;
        set
        {
            _iconLoader = value;
            _statusVersion = -1;   // the status icons can load now
            _statuses.Reload();
            _target.Statuses.Reload();
            _arc.Reload();
            if (_bag is not null) _bag.IconLoader = value;
            if (_shopPanel is not null) _shopPanel.IconLoader = value;
            if (_wardrobe is not null) _wardrobe.IconLoader = value;
            if (_skillPanel is not null) _skillPanel.IconLoader = value;
            if (_dialoguePanel is not null) _dialoguePanel.IconLoader = value;
            if (_guildPanel is not null) _guildPanel.IconLoader = value;   // T-904: emblems
            if (_minimap is not null) _minimap.PictureLoader = value;   // T-812: the map's picture is a theme texture, as an icon is
            _guildTagsShown = -1;
        }
    }

    private Func<string, Texture2D?>? _iconLoader;

    /// <summary>
    /// Says whether a point on the ground is on the screen (set by the scene once the camera exists). The Attack button picks only among monsters in view.
    /// </summary>
    public Func<double, double, bool>? InView { get; set; }

    /// <summary>The audio system, whose volumes the sound panel sets. Null until the world exists.</summary>
    public AudioDriver? Audio { get; set; }

    /// <summary>The sound panel is open.</summary>
    public bool SoundPanelShown => _soundCenter.Visible;

    /// <summary>Opens or closes the sound panel.</summary>
    public void SetSoundPanel(bool open)
    {
        _soundCenter.Visible = open;
        RefreshSoundButtons();
    }

    /// <summary>The sound panel's buttons: the mute switch and one volume button per bus (for the scripted run).</summary>
    public IReadOnlyList<Button> SoundButtons => new List<Button>(_soundBus) { _soundMute };

    private void Tap() => Audio?.PlayUi(AudioCategories.UiTap);

    private void BuildSoundPanel()
    {
        _soundCenter.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
        _soundCenter.AddChild(_soundPanel);
        _soundPanel.AddChild(_soundScroll);
        _soundScroll.AddChild(_soundGrid);
        UiSkin.OnPaper(_soundPanel);
        _safe.AddChild(_soundCenter);
        _soundGrid.AddChild(_soundMute);
        _soundGrid.AddChild(_soundClose);
        _minimapSwitch.Text = UiText.MinimapSetting(_prefs.Minimap);
        _minimapSwitch.Pressed += () => { Tap(); SetMinimapWanted(!_prefs.Minimap); };
        _soundMute.Pressed += () =>
        {
            Tap();
            if (Audio is null) return;
            Audio.Director.Mixer.Muted = !Audio.Director.Mixer.Muted;
            Audio.SavePreferences();
            RefreshSoundButtons();
        };
        _soundClose.Pressed += () => { Tap(); SetSoundPanel(false); };
        var names = new[] { "Music", "Effects", "Interface", "Ambience" };
        for (var i = 0; i < _soundBus.Length; i++)
        {
            var bus = BusMixer.Buses[i];
            var name = names[i];
            var button = _soundBus[i] = new Button();
            _soundGrid.AddChild(button);
            _interactive.Add(button);
            button.Pressed += () =>
            {
                if (Audio is null) return;
                var mixer = Audio.Director.Mixer;
                mixer.SetVolume(bus, NextVolume(mixer.Volume(bus)));
                Audio.SavePreferences();
                RefreshSoundButtons();
                Tap();
            };
            button.Text = UiText.BusVolume(name, 1);
            button.SetMeta("bus_name", name);
        }
        if (_session is not null && _bundle is not null)
        {
            _soundGrid.AddChild(_minimapSwitch);   // T-812: the options panel's last row
            _interactive.Add(_minimapSwitch);
            _effectsSwitch.Text = UiText.EffectsSetting(_prefs.ReducedEffects);   // T-1092 batch c
            _effectsSwitch.Pressed += () => { Tap(); SetReducedEffects(!_prefs.ReducedEffects); };
            _soundGrid.AddChild(_effectsSwitch);
            _interactive.Add(_effectsSwitch);
            BuildStickSwitches();   // T-1064
        }
        _soundGrid.AddChild(_uiSize);   // T-1046: the UI size lives in Options (it was a button of the HUD's top right)
        _interactive.Add(_soundMute);
        _interactive.Add(_soundPanel);
        _interactive.Add(_soundClose);
    }

    /// <summary>The next step of a volume button: 0, 25, 50, 75, 100 per cent, then back to 0.</summary>
    public static double NextVolume(double volume) => volume >= 0.99 ? 0 : Math.Floor(volume * 4 + 0.001) / 4 + 0.25;

    private void RefreshSoundButtons()
    {
        if (Audio is null) return;
        var mixer = Audio.Director.Mixer;
        _soundMute.Text = UiText.Mute(mixer.Muted);
        for (var i = 0; i < _soundBus.Length; i++) _soundBus[i].Text = UiText.BusVolume((string)_soundBus[i].GetMeta("bus_name"), mixer.Volume(BusMixer.Buses[i]));
    }

    /// <summary>The player cycles the UI size: the next step, stored in the user's preferences.</summary>
    public void CycleScale() => SetScale(UiScale.Next(_scale, _config.UiScaleMin, _config.UiScaleMax, _config.UiScaleStep), true);

    /// <summary>Uses a UI scale (clamped to the configured range); stores it as the player's choice when <paramref name="remember"/> is set.</summary>
    public void SetScale(double scale, bool remember)
    {
        _scale = UiScale.Clamp(scale, _config.UiScaleMin, _config.UiScaleMax, _config.UiScaleDefault);
        if (remember)
        {
            _prefs.UiScale = _scale;
            var stored = UserPrefsStore.Load();   // the sound settings keep their own copy (AudioDriver): write only this choice over what is stored
            stored.UiScale = _scale;
            UserPrefsStore.Save(stored);
        }
        ApplyLayout();
    }

    /// <summary>Lays everything out for the screen the engine reports now.</summary>
    public void ApplyLayout()
    {
        _lastCanvas = _viewport.GetVisibleRect().Size;
        _lastWindow = _window.Size;
        _lastSafe = ScreenProbe.OsSafeArea();
        ApplyMetrics(ScreenProbe.Read(_viewport, _window, _config), _scale);
    }

    /// <summary>True on a short screen (T-811): the autopilot indicator shows one line at the touch minimum.</summary>
    public bool CompactCentre => _compactCentre;

    /// <summary>The autopilot indicator: redrawn when the run, the quest log (a pause's level or item comes from it) or the connection changed.</summary>
    private void RefreshAutopilot()
    {
        if (_session is null || _bundle is null) return;
        var autopilot = _session.Autopilot;
        var online = _session.Connection.Phase == ConnectionPhase.Online;
        if (_autopilotVersion == autopilot.Version && _autopilotQuestVersion == _session.Quests.Version && _autopilotOnline == online) return;
        _autopilotVersion = autopilot.Version;
        _autopilotQuestVersion = _session.Quests.Version;
        _autopilotOnline = online;
        _indicatorWanted = online && autopilot.On;
        _autopilot.Visible = _indicatorWanted;
        if (!_indicatorWanted) return;
        if (autopilot.Support)
        {
            // T-1097: support mode has no quest; what it does is the server's word, and whom it follows the start's.
            var leader = _session.Party.Members.FirstOrDefault(m => m.Id == autopilot.SupportLeader)?.Name ?? string.Empty;
            SetIndicator(UiText.SupportRunning(autopilot.Doing) + "\n" + UiText.SupportLeaderLine(leader));
            return;
        }
        if (autopilot.Battle)
        {
            // T-811: auto-battle has no quest; what it does is the server's word.
            SetIndicator(autopilot.Paused
                ? UiText.AutoBattlePausedTitle + "\n" + UiText.AutopilotPause(autopilot.Reason, null)
                : UiText.AutoBattleRunning(autopilot.Doing) + "\n" + UiText.AutoBattleArea);
            return;
        }
        var quest = autopilot.Quest is { } id ? _bundle.Quest(id)?.Name ?? id : string.Empty;
        SetIndicator(autopilot.Paused
            ? UiText.AutopilotPausedTitle + "\n" + UiText.AutopilotPause(autopilot.Reason, autopilot.PauseDetail(_bundle, _session.Quests))
            : UiText.AutopilotRunning(autopilot.Doing) + "\n" + quest);
    }

    /// <summary>The indicator's words: both lines where they fit, else only the first (what it does, and that a tap stops it), trimmed with an ellipsis.</summary>
    private void SetIndicator(string text)
    {
        _indicatorText = text;
        var newline = text.IndexOf('\n');
        _autopilot.Text = _compactCentre && newline >= 0 ? text[..newline] : text;
    }

    /// <summary>The online sample of the layout check (what <see cref="ShowAutopilotSample"/> shows).</summary>
    public enum AutopilotSample
    {
        /// <summary>Back to <see cref="ShowSamples"/>' offline state: the banner, no indicator.</summary>
        Offline,

        /// <summary>Online with a paused run: the indicator with its longest line, no banner (T-605).</summary>
        Indicator,
    }

    /// <summary>For the layout check, after <see cref="ShowSamples"/>: the indicator as it shows online (the banner never does then).</summary>
    public void ShowAutopilotSample(AutopilotSample sample)
    {
        SetText(_banner, sample == AutopilotSample.Offline ? UiText.Notice(ConnectionNotice.Reconnecting) : string.Empty);
        SetIndicator(UiText.AutopilotPausedTitle + "\n" + UiText.AutopilotPause(AutopilotPauses.NeedsEquip, _sampleLongName + " of the Far Northern Reaches"));
        _indicatorWanted = sample == AutopilotSample.Indicator;
        _autopilot.Visible = _indicatorWanted;
        HoldAutopilotRefresh();
        PlaceBelow();
    }


    /// <summary>Marks the indicator as drawn for the model's current state, so the next refresh leaves a sample alone; <see cref="ForceRefresh"/> undoes it.</summary>
    private void HoldAutopilotRefresh()
    {
        if (_session is null) return;
        _autopilotVersion = _session.Autopilot.Version;
        _autopilotQuestVersion = _session.Quests.Version;
        _autopilotOnline = _session.Connection.Phase == ConnectionPhase.Online;
    }

    /// <summary>The autopilot indicator (T-605), for the scripted run: shown only while a run is on or paused.</summary>
    public Button Autopilot => _autopilot;

    /// <summary>The chat strip and panel (T-901), or null without a session.</summary>
    public ChatPanel? Chat => _chatPanel;

    /// <summary>The quest log panel (T-602).</summary>
    public QuestPanel? Quests => _questPanel;

    /// <summary>The game's UI look (T-1046): the atlas, the themes, the pieces by asset key.</summary>
    public UiSkin Skin => _skin;

    /// <summary>
    /// The kit gallery (T-1046): every kit control in its states, for the layout check and a picture. Built on first use under the safe-area root and laid out for
    /// the current screen; <see cref="DropKitGallery"/> takes it away again, so a game never carries it.
    /// </summary>
    public KitGallery KitGallery
    {
        get
        {
            if (_gallery is not null) return _gallery;
            _galleryFrom = _interactive.Count;
            _gallery = new KitGallery(_safe, _interactive);
            _galleryNodes = _gallery.Nodes;
            if (_hasMetrics) _gallery.ApplyMetrics(KitMetrics.From(_metrics, _scale));
            return _gallery;
        }
    }

    private int _galleryFrom;
    private IReadOnlyList<Node> _galleryNodes = [];

    /// <summary>Frees the kit gallery and forgets its touchable controls.</summary>
    public void DropKitGallery()
    {
        if (_gallery is null) return;
        _interactive.RemoveRange(_galleryFrom, _interactive.Count - _galleryFrom);
        foreach (var node in _galleryNodes) node.QueueFree();
        _gallery = null;
        _galleryNodes = [];
    }

    /// <summary>The quest tracker's touch target (T-602): a tap opens the quest log. T-1046: it draws nothing itself; <see cref="TrackerText"/> says what the note shows.</summary>
    public Button Tracker => _tracker.Touch;

    /// <summary>What the tracker shows: the tracked quest's name and its first line, or the words that open the log (for the scripted runs).</summary>
    public string TrackerText => _tracker.Words;

    /// <summary>The question Log out asks (T-1046), for the scripted runs.</summary>
    public ConfirmSheet LogoutConfirm => _logoutConfirm;

    /// <summary>For the layout check: the tracker with given words (the words that open the log, when no quest is tracked).</summary>
    public void ShowTrackerWords(string name, string line) => _tracker.Set(name, line, string.Empty, string.Empty);

    /// <summary>Opens or closes the Menu sheet (T-1046).</summary>
    public void SetMenu(bool open)
    {
        if (_menu.Visible == open) return;
        _menu.Visible = open;
        if (open) _statusSheet.Close();
    }

    /// <summary>A Menu tile was tapped: the sheet closes and the tile's panel opens; a panel that is open closes (so a second press undoes the first).</summary>
    private void OnMenuTile(MenuTile tile)
    {
        Tap();
        SetMenu(false);
        switch (tile)
        {
            case MenuTile.Bag: _bag?.SetOpen(!_bag.Open); break;
            case MenuTile.Skills: _skillPanel?.SetOpen(!_skillPanel.Open); break;
            case MenuTile.Quests: _questPanel?.SetOpen(!_questPanel.Open); break;
            case MenuTile.Party: _partyPanel?.SetOpen(!_partyPanel.Open); break;
            case MenuTile.Duo: _duoPanel?.SetOpen(!_duoPanel.Open); break;
            case MenuTile.Guild: _guildPanel?.SetOpen(!_guildPanel.Open); break;
            case MenuTile.Map: _minimap?.SetOpen(!_minimap.Open); break;
            case MenuTile.Options: SetSoundPanel(!_soundCenter.Visible); break;
            case MenuTile.Stats: _statsPanel?.SetOpen(!_statsPanel.Open); break;
            case MenuTile.Outfits: _wardrobe?.SetOpen(!_wardrobe.Open); break;
            case MenuTile.Queue: _queuePanel?.SetOpen(!_queuePanel.Open); break;
            case MenuTile.Overtime: _riskPanel?.SetOpen(!_riskPanel.Open); break;
            case MenuTile.War: _warPanel?.SetOpen(!_warPanel.Open); break;
            case MenuTile.Chat: _chatPanel?.SetOpen(!_chatPanel.Open); break;
        }
    }

    /// <summary>
    /// The Attack button (T-1046): the usual attack intent on the current target if it lives; with none, on the nearest living monster on the screen
    /// (<see cref="NearestTarget"/>). With nothing to attack it says so on the message line. The client only asks: the server decides range, sight and the rest.
    /// </summary>
    private void OnAttack()
    {
        if (_session is null || _session.Connection.Phase != ConnectionPhase.Online || _session.Ui.Dead) return;
        AttackPresses++;
        var world = _session.World;
        if (_session.Ui.Target is { } current && world.Find(current) is { Dead: false })
        {
            _session.Attack(current);
            return;
        }
        if (world.Own is not { } own) return;
        _candidates.Clear();
        var entities = world.Entities;
        for (var i = 0; i < entities.Count; i++)
        {
            var entity = entities[i];
            if (entity.Kind != EntityKinds.Monster) continue;
            _candidates.Add(new TargetCandidate(entity.Id, entity.X, entity.Z, true, !entity.Dead, InView?.Invoke(entity.X, entity.Z) ?? true));
        }
        if (NearestTarget.Pick(_candidates, own.X, own.Z) is { } picked) _session.Attack(picked);
        else _session.Ui.Notice(UiText.AttackNothing, MessageSource.Refusal, Clocks.View());
    }

    private readonly List<TargetCandidate> _candidates = new();

    /// <summary>How many times the Attack button was pressed while playing (for the scripted runs).</summary>
    public int AttackPresses { get; private set; }

    /// <summary>The status sheet (T-1046): a tap on the status row lists every status and live event with its name, kind and time left.</summary>
    public StatusSheet StatusSheet => _statusSheet;

    /// <summary>The status row's touch target (for the scripted runs).</summary>
    public Button StatusRowButton => _statuses.Touch!;

    /// <summary>Opens the status sheet under the status row.</summary>
    private void OpenStatusSheet()
    {
        FillStatusSheet();
        _statusSheet.ShowAt(new Vector2(_statuses.Rect.Position.X, _statuses.Rect.End.Y));
    }

    private static bool InScroll(Node node)
    {
        for (var parent = node.GetParent(); parent is not null; parent = parent.GetParent())
            if (parent is ScrollContainer) return true;
        return false;
    }

    private static string Describe(Rect2 rect) => $"({rect.Position.X:0},{rect.Position.Y:0} {rect.Size.X:0}x{rect.Size.Y:0})";

    private static IEnumerable<Node> Walk(Node node)
    {
        yield return node;
        foreach (var child in node.GetChildren())
            foreach (var below in Walk(child)) yield return below;
    }

    private void RefreshPanel()
    {
        var session = _session!;
        var connection = session.Connection;
        switch (connection.Phase)
        {
            case ConnectionPhase.LoginScreen when session.Accounts.AddressRefusal is { } refused:
                // T-820: the chosen world's address is one this build may not use (TransportPolicy); the refusal screen, with the way back to the other servers.
                ShowPanel(UiText.WorldAddressRefused(refused), UiText.BackToServers, session.Accounts.ClearRefusal);
                return;
            case ConnectionPhase.LoginScreen:
                _panelCenter.Visible = false;
                _accountPanel?.SetOpen(true);
                if (!_panel.Visible) HideInfo();
                _panel.Visible = true;
                return;
            case ConnectionPhase.Stopped when connection.Notice == ConnectionNotice.Replaced:
                // T-820: an account's game leads back to the server select (ClientSession.WatchLogin); a dev login to the login screen.
                ShowPanel(UiText.Notice(connection.Notice, connection.NoticeSeconds), session.Accounts.SignedIn ? UiText.BackToServers : UiText.BackToLogin, session.BackToLogin);
                return;
            case ConnectionPhase.Stopped:
                ShowPanel(UiText.Notice(connection.Notice), _config.StoreUrl.Length > 0 ? UiText.GoToStore : null,
                    () => OS.ShellOpen(_config.StoreUrl));
                return;
            case ConnectionPhase.Connecting or ConnectionPhase.AwaitingWelcome when session.World.MapId is null:
                ShowPanel(connection.Notice != ConnectionNotice.None ? UiText.Notice(connection.Notice) : UiText.Connecting, null, null);
                return;
        }
        if (session.Ui.Dead && connection.Phase == ConnectionPhase.Online)
        {
            ShowPanel(UiText.YouDied, UiText.Respawn, session.Respawn);
            return;
        }
        _accountPanel?.SetOpen(false);
        _panel.Visible = false;
    }

    private void ShowPanel(string title, string? buttonText, Action? action)
    {
        _accountPanel?.SetOpen(false);
        _panelCenter.Visible = true;
        _panelTitle.Text = title;
        _panelButton.Visible = buttonText is not null;
        _panelButton.Text = buttonText ?? string.Empty;
        _panelAction = action;
        if (!_panel.Visible) HideInfo();
        _panel.Visible = true;
    }

    private static void SetText(Label label, string text)
    {
        label.Text = text;
        label.Visible = text.Length > 0;
    }

    private static Label Wrapped(HorizontalAlignment alignment = HorizontalAlignment.Left) =>
        new() { HorizontalAlignment = alignment, AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore };
}

/// <summary>The two clocks (see <see cref="ClientSession"/>).</summary>
public static class Clocks
{
    /// <summary>Seconds on a clock that keeps running while the app is suspended. Godot's tick counter may stop then, which would hide a grace period's end.</summary>
    public static double Wall() => DateTime.UtcNow.Ticks / (double)TimeSpan.TicksPerSecond;

    /// <summary>Seconds on Godot's smooth monotonic clock.</summary>
    public static double View() => Time.GetTicksUsec() / 1_000_000.0;
}
