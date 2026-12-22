using System.Collections.Generic;
using Game.Client.Core.World;
using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Net;
using Game.Client.Core.Quests;
using Game.Client.Core.Ui;
using Game.Client.Core.Audio;
using Game.Client.Scene.Audio;
using Game.Shared.Vocabulary;
using Game.Shared.Protocol;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// The mobile UI shell (T-211, ARCHITECTURE §7.4): own HP, SP and EXP, the target frame, the connection indicator, the hotbar, the long-press info panel, and
/// one full-screen panel (login, death, stops, refusals). Everything sits inside the device's safe area; sizes are in dp times the UI scale, and touch targets
/// never fall below the platform's minimum. Words come from <see cref="UiText"/> or the bundle, never from here. It redraws only when a version counter says
/// something changed, so a frame with no news costs integer comparisons.
/// </summary>
public sealed partial class Hud
{
    // Layout in dp at UI scale 1 (physical dp after the scale is applied).
    private const double EdgeMarginDp = 8;
    private const double LeftColumnDp = 150;
    private const double RightColumnDp = 104;
    private const double NarrowCentreDp = 120;   // T-811: a compact centre column narrower than this, in dp divided by the UI scale, has no room for the indicator
    private const double CompactCentreDp = 260;   // T-811: a safe area shorter than this, in dp divided by the UI scale, gets the compact centre column
    private const double AutopilotMaxWidthDp = 260;   // the longest fixed line of the indicator at scale 1; wider would take the world's taps
    private const double BodyFontDp = 16;
    private const double SlotFontDp = 13;      // a skill bar slot's name, before fitting (T-222)
    private const double SlotFontMinDp = 9;
    private const double TrackerFontDp = 13;   // the quest tracker (T-602) is compact: a name and one short line per objective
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
    private readonly Theme _theme = new();
    private readonly CanvasLayer _layer = new();
    private readonly Control _root = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Control _safe = new() { MouseFilter = Control.MouseFilterEnum.Ignore };

    private readonly HBoxContainer _topRow = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly VBoxContainer _left = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly VBoxContainer _center = new() { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly VBoxContainer _right = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _levels = Wrapped();
    private readonly Label _hpText = Wrapped();
    private readonly Label _spText = Wrapped();
    private readonly ProgressBar _hpBar = Bar(new Color(0.35f, 0.8f, 0.4f));
    private readonly ProgressBar _spBar = Bar(new Color(0.35f, 0.6f, 0.95f));
    private readonly ProgressBar _expBar = Bar(new Color(0.95f, 0.8f, 0.3f));
    private readonly HFlowContainer _statusRow = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly List<StatusSlot> _statusSlots = new();
    private int _statusVersion = -1;
    private int _statusSecond = -1;
    private float _statusIconPx = 22;
    private Func<string, Texture2D?>? _iconLoader;
    // T-1015: the live events that are on, as marks at the head of the status row (it is where what affects the character shows, and the left column gets no new
    // line): the event's first letter on a gold tile, and under it how long it has left. Made when an event is first shown; redrawn when the list changes or a minute passes.
    // On a short screen at a large scale (the compact centre's case, T-811) the left column has no row to spare: a status row pushes the tracker into the Skills button
    // there. So there the marks are tiles only, at the right end of the HP line, where the read-out (which stops growing at scale 1, T-408) leaves the column's width free.
    private readonly List<EventSlot> _eventSlots = new();
    private readonly HBoxContainer _eventStrip = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.End };
    private bool _eventsInline;
    private float _eventTilePx = 22;
    private readonly StyleBoxFlat _eventTile = new() { BgColor = new Color(0.95f, 0.78f, 0.25f) };
    private static readonly Color EventLetterColor = new(0.15f, 0.1f, 0f);
    private int _eventVersion = -1;
    private long _eventMinute = -1;
    private bool _eventSamples;
    private readonly Label _banner = Wrapped(HorizontalAlignment.Center);
    private readonly PanelContainer _targetFrame = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Label _target = Wrapped(HorizontalAlignment.Center);
    private readonly TextureRect _targetEmblem = new()   // T-904: the target's guild emblem, before its name
    {
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false,
        SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
    };
    private int _guildTagsShown = -1;
    private long? _emblemTarget;
    private readonly ProgressBar _targetBar = Bar(new Color(0.9f, 0.35f, 0.3f));
    private readonly Label _flash = Wrapped(HorizontalAlignment.Center);
    private readonly Label _announcement = Wrapped(HorizontalAlignment.Center);   // T-806: staff's announcement, with the bottom's whole width to wrap in

    /// <summary>What the announcement line shows now (T-801's scripted run reads it).</summary>
    public string AnnouncementText => _announcement.Visible ? _announcement.Text : string.Empty;
    private readonly Label _connection = Wrapped(HorizontalAlignment.Right);
    private readonly Button _uiSize = new();
    private readonly Button _logout = new() { Text = UiText.Logout };
    private readonly Button _soundButton = new() { Text = UiText.Options };
    private readonly Button _bagButton = new() { Text = UiText.Bag, Visible = false, SizeFlagsVertical = Control.SizeFlags.ShrinkEnd };
    private readonly HBoxContainer _hotbarRow = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Control _hotbarSpacer = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private InventoryPanel? _bag;
    private SkillPanel? _skillPanel;
    private StatsPanel? _statsPanel;
    private DialoguePanel? _dialoguePanel;
    private ShopPanel? _shopPanel;
    private QuestPanel? _questPanel;
    private ChatPanel? _chatPanel;   // T-901: the strip above the flash line, and the panel at the top
    private GuildPanel? _guildPanel;   // T-904: opened from the chat panel beside Party; the invite prompt
    private PartyPanel? _partyPanel;   // T-902: opened from the chat panel; the invite prompt and the marks of members off the screen
    private DuoPanel? _duoPanel;       // T-1019: opened from the party panel's Duo button; the ask prompt
    private QueuePanel? _queuePanel;   // T-1021: opened from the party panel's Queue button; the match prompt
    private WarPanel? _warPanel;       // T-1026: opened from the guild panel's Guild war button; the score line and the result
    private RiskPanel? _riskPanel;     // T-1023: opened from the bag's heading: the risk modes and the pouch
    private MapChannelPanel? _channelPanel;   // T-1025: opened from the full map's heading on a map with channels
    private int _channelShown = -1;           // the channel the connection line last named (0: none)
    private StallPanel? _stallPanel;   // T-1024: the vending stall: opened by the stall skill, by the own open stall, and by a tap on another player's stall
    private TradePanel? _tradePanel;   // T-903: the trade window while a trade is open, and the ask prompt
    private StoragePanel? _guildStoragePanel;   // T-905: opened from the guild panel's Storage button
    private StoragePanel? _storagePanel;        // T-818: the personal storage, opened by a storage NPC's service
    private GuildRanksPanel? _guildRanksPanel;   // T-810: the leader's rank editor, opened from the guild panel
    private MinimapView? _minimap;   // T-812: the corner map under Log out where it has room, and the full map
    private Rect2? _cornerPlaced;   // where the corner map was put last (null: hidden), in the safe area's coordinates
    private readonly Button _minimapSwitch = new();   // T-812: the corner map on or off, in the options panel
    private float _marginPx = 8;
    private float _cornerRightPx = 104, _cornerMinPx = 72;
    private Func<long, bool>? _onCornerMap;
    private WardrobePanel? _wardrobe;   // T-708: opened from the bag, as the stats are from the skills: the phone HUD has no room for another button
    // The quest tracker (T-602): under the bars on the left, the tracked quest's name and counters; a tap opens the quest log. With no active quest it is the
    // "Quests" button, so the log needs no button of its own on a full phone HUD. Each line is trimmed to the column with an ellipsis instead of wrapping (T-406): a long
    // quest name or three long objectives would otherwise grow it over the buttons below; the log has the whole text.
    private readonly Button _tracker = new()
    {
        Visible = false, Alignment = HorizontalAlignment.Left, AutowrapMode = TextServer.AutowrapMode.Off, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin,
    };
    private readonly HBoxContainer _trackerRow = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private int _questVersion = -1;
    // The autopilot indicator (T-605): in the centre column under the target frame, so no other part of the top row can cover it and it covers none. It shows only while a run is
    // on or paused: what it does and the quest, or why it waits and what to do about it. A touch target; a tap stops the run. Trimmed to the column like the tracker.
    private readonly Button _autopilot = new()
    {
        Visible = false, Alignment = HorizontalAlignment.Left, AutowrapMode = TextServer.AutowrapMode.Off, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
    };
    private int _autopilotVersion = -1;
    // T-811 (ADR-002 row 528): on a short screen at a large scale (under CompactCentreDp tall in scaled dp: 360 dp at 1.5x) the centre column has no room for a two-line indicator
    // under a wrapped target name above the flash line; there the indicator is one line at the touch minimum and the target's name one line with an ellipsis.
    private bool _compactCentre;
    // And where even that centre column is too narrow (under NarrowCentreDp scaled dp: 640x360 dp with a notch at 1.5x), the flash line wraps up to just under the target frame
    // and the left column has the Skills button under it: there the indicator steps aside while the flash area is in use (a flash or announcement line, or the chat strip's
    // lines), and comes back when it is free. A run is still stopped by any manual order or by Stop in the quest log.
    private bool _indicatorCramped;
    private bool _indicatorWanted;
    private string _indicatorText = string.Empty;
    private int _autopilotQuestVersion = -1;
    private bool _autopilotOnline;
    private readonly Button _skillsButton = new() { Text = UiText.Skills, Visible = false };
    private readonly List<ColorRect> _sweeps = new();   // one cooldown overlay per hotbar slot (T-502)
    private string? _pendingShown;
    private readonly CenterContainer _soundCenter = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
    private readonly PanelContainer _soundPanel = new() { MouseFilter = Control.MouseFilterEnum.Stop };
    private readonly GridContainer _soundGrid = new() { Columns = 2, MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Button _soundMute = new();
    private readonly Button _soundClose = new() { Text = UiText.Close };
    private readonly Button[] _soundBus = new Button[BusMixer.Buses.Length];

    private readonly VBoxContainer _bottom = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly GridContainer _hotbar = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly List<Button> _slots = new();
    private readonly HotbarTextCache _slotText = new();
    private int _slotFontPx = 13, _slotFontMinPx = 9;
    private float _slotPadPx = 6;
    private readonly HotbarModel? _hotbarModel;
    // T-815: a long press on a filled slot, then drag: the skill follows the finger above it, the slot under the finger is lit, a drop outside the bar cancels.
    private readonly HotbarDrag _drag;
    private readonly Button _ghost = new() { MouseFilter = Control.MouseFilterEnum.Ignore, FocusMode = Control.FocusModeEnum.None, Visible = false,
        AutowrapMode = TextServer.AutowrapMode.WordSmart, ClipText = false, ZIndex = 100 };
    private int _dragOver = -1;
    private Tween? _ghostTween;
    private static readonly Color DragSourceColor = new(1, 1, 1, 0.4f);
    private static readonly Color DragOverColor = new(0.55f, 1f, 0.85f);

    private readonly PanelContainer _info = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
    private readonly Label _infoTitle = Wrapped();
    private readonly Label _infoSubtitle = Wrapped();

    private readonly ColorRect _panel = new() { Color = new Color(0, 0, 0, 0.72f) };
    private readonly CenterContainer _panelCenter = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly VBoxContainer _panelBox = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _panelTitle = Wrapped(HorizontalAlignment.Center);
    private AccountPanel? _accountPanel;   // sign-in and character select (T-701), in the full-screen panel
    private readonly Button _panelButton = new();
    private readonly List<Control> _interactive = new();

    private Action? _panelAction;
    private int _uiVersion = -1;
    private int _statsVersion = -1;
    private int _connectionVersion = -1;
    private bool _addressRefused;   // T-820: whether the refusal screen of a world's address shows
    private int _hotbarVersion = -1;
    private long _shownTarget = -1;
    private int _shownTargetHp = -1;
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

    /// <summary>Builds the HUD under <paramref name="parent"/>. Without a session, only <see cref="ShowRefusal"/> makes sense.</summary>
    /// <param name="parent">Where it goes.</param>
    /// <param name="config">Settings.</param>
    /// <param name="session">The client, or null for a refusal screen only.</param>
    /// <param name="bundle">The display bundle, or null.</param>
    /// <param name="looks">Makes a view of a character for the account screens (T-706; true: a turning one), or null.</param>
    public Hud(Node parent, ClientConfig config, ClientSession? session, DisplayBundle? bundle, Func<bool, LookView>? looks = null)
    {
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

        _left.AddChild(_levels);
        _left.AddChild(_hpText);
        _left.AddChild(_hpBar);
        _left.AddChild(_spText);
        _left.AddChild(_spBar);
        _left.AddChild(_expBar);
        _left.AddChild(_statusRow);
        _hpText.AddChild(_eventStrip);   // T-1015: over the HP line's free right end; it takes no room in the column
        _eventStrip.AnchorLeft = 1;
        _eventStrip.AnchorRight = 1;
        _eventStrip.AnchorTop = 0;
        _eventStrip.AnchorBottom = 1;
        _eventStrip.GrowHorizontal = Control.GrowDirection.Begin;
        _eventStrip.OffsetLeft = _eventStrip.OffsetRight = _eventStrip.OffsetTop = _eventStrip.OffsetBottom = 0;
        _left.AddChild(_trackerRow);   // T-901: the Chat button beside the tracker, so it takes no row of its own
        _trackerRow.AddChild(_tracker);
        _tracker.Pressed += () => { Tap(); _questPanel?.SetOpen(!_questPanel.Open); };

        _banner.Visible = false;
        _flash.Visible = false;
        _announcement.Visible = false;
        var targetBox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        var targetLine = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        _target.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        targetLine.AddChild(_targetEmblem);
        targetLine.AddChild(_target);
        targetBox.AddChild(targetLine);
        targetBox.AddChild(_targetBar);
        _targetBar.Visible = false;
        _targetFrame.AddChild(targetBox);
        _center.AddChild(_banner);
        _center.AddChild(_targetFrame);
        _center.AddChild(_autopilot);
        _autopilot.Pressed += () => { Tap(); _session?.StopAutopilot(); };

        _right.AddChild(_connection);
        _right.AddChild(_uiSize);
        _right.AddChild(_soundButton);
        _soundButton.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
        _soundButton.Pressed += () => { Tap(); SetSoundPanel(!_soundCenter.Visible); };
        _bagButton.Pressed += () => { Tap(); _bag?.SetOpen(!_bag.Open); };
        _right.AddChild(_logout);
        _logout.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
        _uiSize.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
        _uiSize.Pressed += () => { Tap(); CycleScale(); };
        _logout.Pressed += () => { Tap(); _session?.Logout(Clocks.Wall()); };
        _logout.Visible = false;

        _topRow.SetAnchorsPreset(Control.LayoutPreset.TopWide);
        _topRow.AddChild(_left);
        _topRow.AddChild(_center);
        _topRow.AddChild(_right);
        _safe.AddChild(_topRow);
        BuildSoundPanel();

        // The bottom edge: the one-line flash above the hotbar, both centred, with the whole safe width to wrap in.
        _bottom.AnchorLeft = 0;
        _bottom.AnchorRight = 1;
        _bottom.AnchorTop = 1;
        _bottom.AnchorBottom = 1;
        _bottom.GrowVertical = Control.GrowDirection.Begin;
        _bottom.AddChild(_announcement);
        _bottom.AddChild(_flash);
        // The hotbar row: a spacer as wide as the bag, the hotbar centred, the bag in the bottom-right corner (the top-right column is full on a 360 dp
        // phone at 1.5x). The flash line above keeps the whole width.
        _hotbar.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter | Control.SizeFlags.Expand;
        _hotbarRow.AddChild(_hotbarSpacer);
        _hotbarSpacer.AddChild(_skillsButton);   // the spacer keeps the hotbar centred while the button is hidden
        _skillsButton.AnchorLeft = 0;   // as wide as the spacer, as tall as a button, at its bottom (T-408): the spacer is as tall as the hotbar, which wraps to several rows on a narrow screen
        _skillsButton.AnchorRight = 1;
        _skillsButton.AnchorTop = 1;
        _skillsButton.AnchorBottom = 1;
        _skillsButton.OffsetLeft = 0;
        _skillsButton.OffsetRight = 0;
        _skillsButton.OffsetBottom = 0;
        _skillsButton.Pressed += () => { Tap(); _skillPanel?.SetOpen(!_skillPanel.Open); };
        _hotbarRow.AddChild(_hotbar);
        _hotbarRow.AddChild(_bagButton);
        _bottom.AddChild(_hotbarRow);
        _safe.AddChild(_bottom);
        // T-812: before the panels, so every panel opened over the corner map covers it.
        if (session is not null && bundle is not null) _minimap = new MinimapView(_safe, session, bundle, config, _interactive, Tap);
        for (var i = 0; _hotbarModel is not null && i < _hotbarModel.SlotCount; i++)
        {
            var slot = new Button { ToggleMode = false, AutowrapMode = TextServer.AutowrapMode.WordSmart, ClipText = false };
            var index = i;
            slot.Pressed += () => OnSlotPressed(index, slot);
            slot.GuiInput += input => OnSlotInput(index, slot, input);   // T-815: a long press and drag rearranges the bar
            var sweep = new ColorRect { Color = new Color(0, 0, 0, 0.6f), MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
            sweep.SetAnchorsPreset(Control.LayoutPreset.TopWide);
            sweep.AnchorBottom = 0;
            sweep.OffsetLeft = sweep.OffsetTop = sweep.OffsetRight = sweep.OffsetBottom = 0;
            slot.AddChild(sweep);
            _sweeps.Add(sweep);
            _slots.Add(slot);
            _hotbar.AddChild(slot);
            _interactive.Add(slot);
        }

        if (session is not null && bundle is not null) _bag = new InventoryPanel(_safe, session, bundle, _interactive, Tap);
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
        if (session is not null) _chatPanel = new ChatPanel(_safe, _trackerRow, _bottom, _flash, session, _interactive, Tap)
        {
            OpenParty = () => { _chatPanel?.SetOpen(false); _partyPanel?.SetOpen(true); },   // T-902
            OpenGuild = () => { _chatPanel?.SetOpen(false); _guildPanel?.SetOpen(true); },   // T-904
            OpenMap = () => { _chatPanel?.SetOpen(false); _minimap?.SetOpen(true); },   // T-812
        };
        if (session is not null)
        {
            _statsPanel = new StatsPanel(_safe, session, _interactive, Tap);
            if (_skillPanel is not null)
            {
                _skillPanel.ShowStats = () => _statsPanel.SetOpen(true);
                _statsPanel.BackToSkills = () => _skillPanel.SetOpen(true);
            }
        }
        _interactive.Add(_skillsButton);
        _interactive.Add(_tracker);
        _interactive.Add(_autopilot);

        _infoTitle.HorizontalAlignment = HorizontalAlignment.Left;
        var infoBox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        infoBox.AddChild(_infoTitle);
        infoBox.AddChild(_infoSubtitle);
        _info.AddChild(infoBox);
        _safe.AddChild(_info);

        _panel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(_panel);
        _panel.AddChild(_panelCenter);
        _panelCenter.AddChild(_panelBox);
        _panelBox.AddChild(_panelTitle);
        _panelBox.AddChild(_panelButton);
        _panelButton.Pressed += () => _panelAction?.Invoke();
        if (session is not null && bundle is not null) _accountPanel = new AccountPanel(_panel, session, bundle, config, _interactive, Tap, looks);
        _interactive.Add(_logout);
        _interactive.Add(_uiSize);
        _interactive.Add(_soundButton);
        _interactive.Add(_bagButton);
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

    /// <summary>The slot buttons, in order (for the scripted run).</summary>
    public IReadOnlyList<Button> HotbarSlots => _slots;

    /// <summary>The size button and the logout button, for the scripted run.</summary>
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

    /// <summary>Fills the HUD with the longest words it has to show, so a layout check sees the worst case. <see cref="ForceRefresh"/> takes them away.</summary>
    public void ShowSamples(string longName)
    {
        SetText(_banner, UiText.Notice(ConnectionNotice.Reconnecting));
        SetText(_announcement, SampleAnnouncement ? UiText.LongestAnnouncement : string.Empty);   // T-806: an announcement takes the flash line's place while it shows, so the two are sampled apart
        SetText(_flash, SampleAnnouncement ? string.Empty : UiText.HitYou(longName, 123456, HitResults.Crit));
        _target.Text = longName;
        _targetFrame.Visible = true;
        _targetEmblem.Visible = true;   // T-904: a guild member's emblem beside the longest name
        _guildTagsShown = -1;
        _levels.Text = UiText.Exp(99, 123456789, 987654321);
        _hpText.Text = UiText.Hp(99999, 99999);
        _spText.Text = UiText.Sp(99999, 99999);
        SetText(_connection, UiText.Connection(ConnectionPhase.Connecting));
        _logout.Visible = true;
        _bagButton.Visible = true;
        _skillsButton.Visible = true;
        // The longest tracker a quest can make: a long name, a held reason and the objectives up to the cap (T-406).
        _tracker.Text = longName + " of the Far Northern Reaches\n" + UiText.QuestHeld(QuestReasons.InventoryFull) + "\n"
            + string.Join("\n", Enumerable.Range(0, QuestBook.MaxTrackerLines - 2).Select(i => UiText.QuestObjective(QuestObjectiveTypes.Kill, longName, 99999, 99999)));
        _tracker.Visible = true;
        // The banner shows only while the connection is being got back, the indicator only online: these samples are the offline state, and ShowAutopilotSample shows the
        // online one (no banner, the paused indicator). The refresh is held so it does not undo a sample: before T-811 the next refresh hid the sampled indicator (no run on),
        // so the layout check never saw it.
        _sampleLongName = longName;
        ShowEventSamples();
        _autopilot.Visible = false;
        HoldAutopilotRefresh();
        if (SampleChatLines)   // T-901: the last chat lines in the flash line's place, which they take only while no flash or announcement shows
        {
            SetText(_flash, string.Empty);
            SetText(_announcement, string.Empty);
        }
        _chatPanel?.ShowStripSamples(SampleChatLines);
        ShowInfo(longName, UiText.EntityKind(EntityKinds.Item, true), new Vector2((float)_metrics.CanvasWidth, (float)_metrics.CanvasHeight));
    }

    /// <summary>For the layout check (T-806): <see cref="ShowSamples"/> shows the longest announcement in place of the longest flash line.</summary>
    public bool SampleAnnouncement { get; set; }

    /// <summary>For the layout check (T-901): <see cref="ShowSamples"/> shows the longest chat lines in place of the flash line.</summary>
    public bool SampleChatLines { get; set; }

    private long _tappedShown;

    /// <summary>The duo panel (T-1019), or null without a session.</summary>
    public DuoPanel? Duo => _duoPanel;

    /// <summary>The dungeon queue's panel and match prompt (T-1021), or null without a session.</summary>
    public QueuePanel? Queue => _queuePanel;

    /// <summary>The guild war's panel, score line and result (T-1026), or null without a session.</summary>
    public WarPanel? War => _warPanel;

    /// <summary>The channel list of a hub map (T-1025), or null without a session.</summary>
    public MapChannelPanel? Channels => _channelPanel;

    /// <summary>What the connection line says now (T-1025's scripted run reads the channel off it).</summary>
    public string ConnectionText => _connection.Text;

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

    /// <summary>The target frame's emblem (T-904): shown when the target is a guild member.</summary>
    public TextureRect TargetEmblem => _targetEmblem;

    /// <summary>The party panel (T-902), or null without a session.</summary>
    public PartyPanel? Party => _partyPanel;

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
        _autopilotVersion = -1;
        _eventVersion = -1;
        _eventSamples = false;
        _slotText.Clear(); // a new scale: every slot fits its font again
        _shownTarget = -1;
    }

    /// <summary>Presses the panel's button, as a tap on it would.</summary>
    public void PressPanelButton() => _panelAction?.Invoke();

    /// <summary>Shows or hides the whole HUD (only to measure what it costs).</summary>
    public void SetVisible(bool visible) => _layer.Visible = visible;

    /// <summary>A permanent refusal: a bundle this build cannot use (§5.4). There is no way forward from it except an update.</summary>
    public void ShowRefusal(string text)
    {
        _logout.Visible = false;
        ShowPanel(text, null, null);
    }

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

    /// <summary>The skills button (for the scripted run).</summary>
    public Button SkillsButton => _skillsButton;

    /// <summary>The button that opens the inventory panel.</summary>
    public Button BagButton => _bagButton;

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
        _cornerPlaced = new Rect2(-1, -1, -1, -1);   // place again on the next refresh
    }

    /// <summary>Finds an item icon texture by asset key (set once the theme is loaded).</summary>
    public Func<string, Texture2D?>? IconLoader
    {
        get => _iconLoader;
        set
        {
            _iconLoader = value;
            _statusVersion = -1;   // the status icons can load now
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
        _soundPanel.AddChild(_soundGrid);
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
        }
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

    /// <summary>Lays everything out for given metrics and scale (the scripted run tries many screens this way). Sizes are dp times the scale.</summary>
    public void ApplyMetrics(ScreenMetrics metrics, double scale)
    {
        _metrics = metrics;
        _hasMetrics = true;
        _scale = scale;
        CancelDrag(animate: false);   // T-815: the slots move: a drag under way ends
        CancelRowDrag(animate: false);   // T-816: and a lift from the Skills panel
        var unit = metrics.UnitsPerDp;
        float Dp(double dp) => (float)(dp * scale * unit);
        float Target(double dp) => (float)(TouchTargetRules.TargetDp(metrics.Platform, dp, scale) * unit);

        _theme.DefaultFontSize = Mathf.Max(8, Mathf.RoundToInt(Dp(BodyFontDp)));
        _slotFontPx = Mathf.Max(8, Mathf.RoundToInt(Dp(SlotFontDp)));
        _slotFontMinPx = Mathf.Max(7, Mathf.RoundToInt(Dp(SlotFontMinDp)));
        _slotPadPx = Dp(6);
        var safe = metrics.Safe;
        _safe.Position = new Vector2((float)safe.X, (float)safe.Y);
        _safe.Size = new Vector2((float)safe.Width, (float)safe.Height);

        var margin = Dp(EdgeMarginDp);
        _topRow.OffsetLeft = margin;
        _topRow.OffsetRight = -margin;
        _topRow.OffsetTop = margin;
        _topRow.AddThemeConstantOverride("separation", Mathf.RoundToInt(margin));
        _left.CustomMinimumSize = new Vector2(Dp(LeftColumnDp), 0);
        _right.CustomMinimumSize = new Vector2(Dp(RightColumnDp), 0);
        _left.AddThemeConstantOverride("separation", Mathf.RoundToInt(Dp(2)));
        _right.AddThemeConstantOverride("separation", Mathf.RoundToInt(Dp(4)));
        _center.AddThemeConstantOverride("separation", Mathf.RoundToInt(Dp(4)));
        _hpBar.CustomMinimumSize = new Vector2(0, Dp(10));
        _spBar.CustomMinimumSize = new Vector2(0, Dp(8));
        _expBar.CustomMinimumSize = new Vector2(0, Dp(6));
        _statusIconPx = Dp(22);
        _statusRow.AddThemeConstantOverride("h_separation", Mathf.RoundToInt(Dp(3)));
        _statusRow.AddThemeConstantOverride("v_separation", Mathf.RoundToInt(Dp(2)));
        _statusVersion = -1;
        _eventVersion = -1;
        var corner = Mathf.RoundToInt(Dp(4));
        _eventTile.CornerRadiusTopLeft = _eventTile.CornerRadiusTopRight = _eventTile.CornerRadiusBottomLeft = _eventTile.CornerRadiusBottomRight = corner;
        _targetBar.CustomMinimumSize = new Vector2(0, Dp(8));

        var buttonHeight = Target(ButtonDp);
        _logout.CustomMinimumSize = new Vector2(Dp(RightColumnDp), buttonHeight);
        _uiSize.CustomMinimumSize = new Vector2(Dp(RightColumnDp), buttonHeight);
        _soundButton.CustomMinimumSize = new Vector2(Dp(RightColumnDp), buttonHeight);
        var bagSize = new Vector2(Dp(RightColumnDp), buttonHeight);
        _bagButton.CustomMinimumSize = bagSize;
        _hotbarSpacer.CustomMinimumSize = new Vector2(bagSize.X * 1.25f, 0);   // a quarter wider than the bag: its text may need that at the smallest scale
        _hotbarRow.AddThemeConstantOverride("separation", Mathf.RoundToInt(margin));
        _bag?.ApplyMetrics(Dp, buttonHeight, new Vector2((float)safe.Width, (float)safe.Height), _theme.DefaultFontSize);
        _statsPanel?.ApplyMetrics(Dp, buttonHeight, new Vector2((float)safe.Width, (float)safe.Height), _theme.DefaultFontSize);
        _wardrobe?.ApplyMetrics(Dp, buttonHeight, new Vector2((float)safe.Width, (float)safe.Height));
        _shopPanel?.ApplyMetrics(Dp, buttonHeight, new Vector2((float)safe.Width, (float)safe.Height), _theme.DefaultFontSize);
        _dialoguePanel?.ApplyMetrics(Dp, buttonHeight, new Vector2((float)safe.Width, (float)safe.Height), _theme.DefaultFontSize);
        _skillPanel?.ApplyMetrics(Dp, buttonHeight, new Vector2((float)safe.Width, (float)safe.Height), _theme.DefaultFontSize);
        _questPanel?.ApplyMetrics(Dp, buttonHeight, new Vector2((float)safe.Width, (float)safe.Height), _theme.DefaultFontSize);
        _partyPanel?.ApplyMetrics(Dp, buttonHeight, new Vector2((float)safe.Width, (float)safe.Height));
        _duoPanel?.ApplyMetrics(Dp, buttonHeight, new Vector2((float)safe.Width, (float)safe.Height));
        _queuePanel?.ApplyMetrics(Dp, buttonHeight, new Vector2((float)safe.Width, (float)safe.Height));
        _warPanel?.ApplyMetrics(Dp, buttonHeight, new Vector2((float)safe.Width, (float)safe.Height));
        _riskPanel?.ApplyMetrics(Dp, buttonHeight, new Vector2((float)safe.Width, (float)safe.Height));
        _channelPanel?.ApplyMetrics(Dp, buttonHeight, new Vector2((float)safe.Width, (float)safe.Height));
        _stallPanel?.ApplyMetrics(Dp, buttonHeight, new Vector2((float)safe.Width, (float)safe.Height));
        _guildPanel?.ApplyMetrics(Dp, buttonHeight, new Vector2((float)safe.Width, (float)safe.Height));
        _guildStoragePanel?.ApplyMetrics(Dp, buttonHeight, new Vector2((float)safe.Width, (float)safe.Height));
        _storagePanel?.ApplyMetrics(Dp, buttonHeight, new Vector2((float)safe.Width, (float)safe.Height));
        _guildRanksPanel?.ApplyMetrics(Dp, buttonHeight, new Vector2((float)safe.Width, (float)safe.Height));
        _targetEmblem.CustomMinimumSize = new Vector2(Dp(18), Dp(18));
        _tradePanel?.ApplyMetrics(Dp, buttonHeight, new Vector2((float)safe.Width, (float)safe.Height));
        _minimap?.ApplyMetrics(Dp, buttonHeight, new Vector2((float)safe.Width, (float)safe.Height));
        _marginPx = margin;
        _cornerRightPx = Dp(RightColumnDp);
        _cornerMinPx = (float)(_config.MinimapCornerMinDp * unit);
        _cornerPlaced = new Rect2(-1, -1, -1, -1);   // place again once the containers have settled
        _chatPanel?.ApplyMetrics(Dp, buttonHeight, new Vector2((float)safe.Width, (float)safe.Height), _window.Size.Y > 0 ? (float)(metrics.CanvasHeight / _window.Size.Y) : 1f,
            (float)metrics.CanvasHeight);
        // The tracker shares its row with the Chat button (T-901): together they are the left column's width.
        _trackerRow.AddThemeConstantOverride("separation", Mathf.RoundToInt(Dp(4)));
        // The tracker takes what the button leaves (at least a touch target), so the row is never wider than the column and the column never wider than before.
        _tracker.CustomMinimumSize = new Vector2(_chatPanel is null ? Dp(LeftColumnDp) : buttonHeight, buttonHeight);
        _tracker.SizeFlagsHorizontal = _chatPanel is null ? Control.SizeFlags.ShrinkBegin : Control.SizeFlags.ExpandFill;
        // Compact, and never wider than the centre column (a wider minimum would push the right column off the safe area).
        var column = (float)safe.Width - 4 * margin - Dp(LeftColumnDp) - Dp(RightColumnDp);
        _compactCentre = safe.Height / unit / scale < CompactCentreDp;
        PlaceEventSlots(_compactCentre, _compactCentre ? (float)(BodyFontDp * Math.Min(scale, 1.0) * unit) : _statusIconPx, Dp(3));
        var indicatorHeight = _compactCentre ? (float)(TouchTargetRules.MinTarget(metrics.Platform) * unit) : buttonHeight;
        _indicatorCramped = _compactCentre && column < Dp(NarrowCentreDp);
        _autopilot.CustomMinimumSize = new Vector2(Mathf.Clamp(column, 0, Dp(AutopilotMaxWidthDp)), indicatorHeight);
        _target.AutowrapMode = _compactCentre ? TextServer.AutowrapMode.Off : TextServer.AutowrapMode.WordSmart;
        _target.ClipText = _compactCentre;
        _target.TextOverrunBehavior = _compactCentre ? TextServer.OverrunBehavior.TrimEllipsis : TextServer.OverrunBehavior.NoTrimming;
        SetIndicator(_indicatorText);
        _autopilot.AddThemeFontSizeOverride("font_size", Mathf.Max(8, Mathf.RoundToInt(Dp(TrackerFontDp))));
        _autopilotVersion = -1;
        _skillsButton.OffsetTop = -buttonHeight;
        // The status lines of the left column stop growing with the UI scale at 1 (T-408): they are read-outs, not touch targets, and at 1.25-1.5 on a 360 dp phone their wrapped
        // text pushed the tracker into the Skills button. The bars, the tracker button and every touch target still scale.
        var readOut = Mathf.Max(8, Mathf.RoundToInt((float)(BodyFontDp * Math.Min(scale, 1.0) * unit)));
        foreach (var label in new[] { _levels, _hpText, _spText }) label.AddThemeFontSizeOverride("font_size", readOut);
        _tracker.AddThemeFontSizeOverride("font_size", Mathf.Max(8, Mathf.RoundToInt(Dp(TrackerFontDp))));
        _announcement.AddThemeFontSizeOverride("font_size", Mathf.Max(8, Mathf.RoundToInt(Dp(TrackerFontDp))));   // T-806: the tracker's size, read as easily, a line shorter
        _soundGrid.AddThemeConstantOverride("h_separation", Mathf.RoundToInt(Dp(8)));
        _soundGrid.AddThemeConstantOverride("v_separation", Mathf.RoundToInt(Dp(8)));
        _soundCenter.Position = Vector2.Zero; // inside _safe, which is already at the safe area
        _soundCenter.Size = new Vector2((float)safe.Width, (float)safe.Height);
        foreach (var button in _soundGrid.GetChildren()) ((Control)button).CustomMinimumSize = new Vector2(Dp(140), buttonHeight);
        _uiSize.Text = UiText.UiSize(scale);

        // The hotbar: physical dp, so its slots are never below the platform's smallest target, and a narrow screen takes more rows.
        if (_hotbarModel is not null)
        {
            var grid = HotbarLayout.Compute(_hotbarModel.SlotCount, _config.HotbarRows, _config.HotbarSlotDp * scale, TouchTargetRules.MinTarget(metrics.Platform),
                _config.HotbarGapDp * scale, metrics.SafeWidthDp - 2 * EdgeMarginDp * scale - 2 * (RightColumnDp * 1.25 + EdgeMarginDp) * scale);   // centred, clear of the bag
            _hotbar.Columns = Mathf.Max(1, grid.Columns);
            _hotbar.AddThemeConstantOverride("h_separation", Mathf.RoundToInt(Dp(_config.HotbarGapDp)));
            _hotbar.AddThemeConstantOverride("v_separation", Mathf.RoundToInt(Dp(_config.HotbarGapDp)));
            var side = (float)(grid.SlotDp * unit);
            for (var i = 0; i < _slots.Count; i++) _slots[i].CustomMinimumSize = new Vector2(side, side);
        }

        _bottom.OffsetLeft = margin;
        _bottom.OffsetRight = -margin;
        _bottom.OffsetBottom = -margin;
        _bottom.AddThemeConstantOverride("separation", Mathf.RoundToInt(Dp(4)));

        // The wrap width of the info panel's text is fixed up front, so its height is right the first time it is laid out.
        _infoTitle.CustomMinimumSize = new Vector2(Dp(InfoWidthDp), 0);
        _infoSubtitle.CustomMinimumSize = new Vector2(Dp(InfoWidthDp), 0);

        var panelRect = _panelCenter;
        panelRect.Position = new Vector2((float)safe.X, (float)safe.Y);
        panelRect.Size = new Vector2((float)safe.Width, (float)safe.Height);
        var panelWidth = Mathf.Min(Dp(PanelWidthDp), (float)safe.Width - 2 * margin);
        _panelBox.CustomMinimumSize = new Vector2(panelWidth, 0);
        _panelBox.AddThemeConstantOverride("separation", Mathf.RoundToInt(Dp(12)));
        _accountPanel?.ApplyMetrics(Dp, buttonHeight, new Rect2((float)safe.X, (float)safe.Y, (float)safe.Width, (float)safe.Height));
        _panelButton.CustomMinimumSize = new Vector2(0, Target(56));

        _info.Visible = false;
        _hotbarVersion = -1;
        _slotText.Clear(); // a new scale: every slot fits its font again
    }

    /// <summary>Redraws what changed. Allocates only when something did.</summary>
    public void Refresh()
    {
        // The safe area can change without the window doing so (turning the phone over, left to right). A phone only: a desktop's is its monitor.
        if (_viewport.GetVisibleRect().Size != _lastCanvas || _window.Size != _lastWindow || ScreenProbe.OsSafeArea() != _lastSafe) ApplyLayout();
        if (_infoPlacePending) PlaceInfo();
        if (_session is null) return;
        var connection = _session.Connection;
        var ui = _session.Ui;
        var world = _session.World;

        var panelChanged = false;
        if (_connectionVersion != connection.Version)
        {
            _connectionVersion = connection.Version;
            panelChanged = true;
            RefreshBanner(connection, ui);
            SetText(_connection, UiText.Connection(connection.Phase));
            _channelShown = -1;   // T-1025: the line is the phase's word again; the channel's name goes back on it below
            _connection.AddThemeColorOverride("font_color", connection.Phase == ConnectionPhase.Online ? new Color(0.55f, 0.9f, 0.55f) : new Color(1f, 0.8f, 0.4f));
            _logout.Visible = connection.Phase == ConnectionPhase.Online;
            _bagButton.Visible = connection.Phase == ConnectionPhase.Online;
            _skillsButton.Visible = connection.Phase == ConnectionPhase.Online;
            _tracker.Visible = connection.Phase == ConnectionPhase.Online && _questPanel is not null;
            if (connection.Phase != ConnectionPhase.Online)
            {
                _questPanel?.SetOpen(false);
                _bag?.SetOpen(false);
                _skillPanel?.SetOpen(false);
                _statsPanel?.SetOpen(false);
                _wardrobe?.SetOpen(false);
                _partyPanel?.SetOpen(false);
                _duoPanel?.SetOpen(false);
                _queuePanel?.SetOpen(false);
                _warPanel?.SetOpen(false);
                _riskPanel?.SetOpen(false);
                _channelPanel?.SetOpen(false);
                _stallPanel?.SetOpen(false);
                _guildPanel?.SetOpen(false);
                _guildStoragePanel?.SetOpen(false);
                _storagePanel?.SetOpen(false);
                _guildRanksPanel?.SetOpen(false);
            }
        }
        if (_uiVersion != ui.Version)
        {
            _uiVersion = ui.Version;
            panelChanged = true;
            SetText(_flash, ui.Announcement.Length > 0 && connection.Phase == ConnectionPhase.Online ? string.Empty : ui.Flash);   // T-806: an announcement has the line while it shows
            RefreshBanner(connection, ui);
            var targetName = ui.Target is { } id ? _bundle!.NameOf(world.Find(id)?.DisplayKey) : string.Empty;
            _target.Text = targetName;
            _targetFrame.Visible = targetName.Length > 0;
        }
        if ((_session.Accounts.AddressRefusal is not null) != _addressRefused)
        {
            _addressRefused = !_addressRefused;   // T-820: a world's address refused, or the refusal left
            panelChanged = true;
        }
        if (panelChanged) RefreshPanel();
        _accountPanel?.Refresh();
        RefreshTargetHp(ui, world);
        RefreshLevelFlash(ui);

        if (_statsVersion != world.StatsVersion)
        {
            _statsVersion = world.StatsVersion;
            if (world.Vitals is { } vitals)
            {
                _hpText.Text = UiText.Hp(vitals.Hp, vitals.MaxHp);
                _spText.Text = UiText.Sp(vitals.Sp, vitals.MaxSp);
                SetBar(_hpBar, vitals.Hp, vitals.MaxHp);
                SetBar(_spBar, vitals.Sp, vitals.MaxSp);
            }
            if (world.Exp is { } exp)
            {
                _levels.Text = UiText.Exp(exp.BaseLevel, exp.BaseExp, exp.BaseNext);
                SetBar(_expBar, exp.BaseExp, exp.BaseNext);
            }
        }

        RefreshStatuses(world);
        RefreshEvents();
        TickDrag();
        TickRowDrag();
        if (_hotbarModel is not null && (_hotbarVersion != _hotbarModel.Version || _pendingShown != ui.PendingSkill)) RefreshHotbar();
        _bag?.Refresh();
        _skillPanel?.Refresh();
        _statsPanel?.Refresh();
        _wardrobe?.Refresh(_host.GetProcessDeltaTime());
        _dialoguePanel?.Refresh();
        _shopPanel?.Refresh();
        if (_questVersion != _session.Quests.Version && _bundle is not null)
        {
            _questVersion = _session.Quests.Version;
            _tracker.Text = _session.Quests.TrackerText(_bundle);
        }
        _questPanel?.Refresh();
        if (_chatPanel is not null && !SampleChatLines) _chatPanel.FlashShown = _flash.Visible || _announcement.Visible;
        _chatPanel?.Refresh(connection.Phase);
        if (_session.Party.Tapped != 0 && _partyPanel is { Open: false } && _tappedShown != _session.Party.Tapped) _partyPanel.SetOpen(true);   // T-902: a player was tapped
        _tappedShown = _session.Party.Tapped;
        _partyPanel?.Refresh(connection.Phase);
        if (_duoPanel is not null)
        {
            _duoPanel.SetPromptTop(_partyPanel is { PromptShown: true } party ? party.PromptHeight : 0);   // T-1019: a duo ask's prompt goes under a party invite's
            _duoPanel.Refresh(connection.Phase);
        }
        if (_queuePanel is not null)
        {
            // T-1021: a found group's prompt goes under a party invite's and a duo ask's.
            _queuePanel.SetPromptTop((_partyPanel is { PromptShown: true } invited ? invited.PromptHeight : 0) + (_duoPanel is { PromptShown: true } asked ? asked.PromptHeight : 0));
            _queuePanel.Refresh(connection.Phase);
        }
        if (_warPanel is not null)
        {
            // T-1026: the score line goes under the prompts that ask for an answer (a party invite, a duo ask, a found group).
            _warPanel.SetStripTop((_partyPanel is { PromptShown: true } inviting ? inviting.PromptHeight : 0) + (_duoPanel is { PromptShown: true } asking ? asking.PromptHeight : 0));
            _warPanel.Refresh(connection.Phase);
        }
        _riskPanel?.Refresh(connection.Phase);
        _channelPanel?.Refresh(connection.Phase);
        // T-1025: on a map with channels the connection line names the channel while online ("Channel 2" in place of "Online"); one comparison a frame.
        var onChannel = connection.Phase == ConnectionPhase.Online ? _session.Channels.Current : 0;
        if (onChannel != _channelShown)
        {
            _channelShown = onChannel;
            SetText(_connection, onChannel > 0 ? UiText.ChannelName(onChannel) : UiText.Connection(connection.Phase));
        }
        if (_stallPanel is not null)
        {
            var stallWasOpen = _stallPanel.Open;
            _stallPanel.Refresh(connection.Phase);
            if (_stallPanel.Open && !stallWasOpen)   // T-1024: the stall window takes the place of the panels it would lie over
            {
                _bag?.SetOpen(false);
                _partyPanel?.SetOpen(false);
                _riskPanel?.SetOpen(false);
            }
        }
        _guildPanel?.Refresh(connection.Phase);
        _guildStoragePanel?.Refresh(connection.Phase);
        _storagePanel?.Refresh(connection.Phase);
        _guildRanksPanel?.Refresh(connection.Phase);
        RefreshTargetEmblem(ui);
        var trading = _tradePanel?.Open ?? false;
        _tradePanel?.Refresh(connection.Phase);
        if (_tradePanel is { Open: true } && !trading) _partyPanel?.SetOpen(false);   // T-903: the trade window takes the party panel's place when a trade opens
        if (_tradePanel is { Open: true } && !trading) _duoPanel?.SetOpen(false);
        if (_tradePanel is { Open: true } && !trading) _queuePanel?.SetOpen(false);
        if (_tradePanel is { Open: true } && !trading) _warPanel?.SetOpen(false);
        if (_tradePanel is { Open: true } && !trading) _riskPanel?.SetOpen(false);
        if (_tradePanel is { Open: true } && !trading) _channelPanel?.SetOpen(false);
        if (_tradePanel is { Open: true } && !trading) _stallPanel?.SetOpen(false);
        RefreshAutopilot();
        if (_indicatorCramped && _indicatorWanted) _autopilot.Visible = !FlashAreaBusy();   // T-811: a bool or two a frame, only in the cramped layout
        RefreshMinimap(connection.Phase == ConnectionPhase.Online && !ui.Dead);
    }

    /// <summary>
    /// T-812: where the corner map goes, if anywhere: under the right column's last button, as wide as the column, down to the hotbar row with a margin above and below, and only
    /// when that leaves at least <see cref="ClientConfig.MinimapCornerMinDp"/> (dp after the scale). Null where it has no room, is switched off, offline, dead, or the map has no
    /// picture. A few rectangles read and compared a frame; the controls move only when the answer changes.
    /// </summary>
    private Rect2? CornerRect(bool online)
    {
        if (_minimap is null || !online || !_prefs.Minimap || !_minimap.HasPicture || !_hasMetrics) return null;
        var bottom = float.MinValue;
        var right = float.MinValue;
        for (var i = 0; i < _right.GetChildCount(); i++)   // by index: GetChildren would make an array every frame
            if (_right.GetChild(i) is Control { Visible: true } control)
            {
                var rect = control.GetGlobalRect();
                bottom = Mathf.Max(bottom, rect.End.Y);
                right = Mathf.Max(right, rect.End.X);
            }
        if (bottom == float.MinValue) return null;
        var top = bottom + _marginPx;
        var room = _hotbarRow.GetGlobalRect().Position.Y - _marginPx - top;
        var side = Mathf.Min(_cornerRightPx, room);
        if (side < _cornerMinPx) return null;
        var origin = _safe.GlobalPosition;
        return new Rect2(right - side - origin.X, top - origin.Y, side, side);
    }

    private void RefreshMinimap(bool online)
    {
        if (_minimap is null) return;
        _minimap.Refresh(online);   // first: a new map's picture decides whether there is a corner map at all
        var rect = CornerRect(online);
        if (rect != _cornerPlaced)
        {
            _cornerPlaced = rect;
            _minimap.PlaceCorner(rect);
            // The flash and announcement lines keep clear of the corner map: as wide as the safe area less a column and two margins on each side (they stay centred).
            var shown = rect is not null;
            var width = shown ? Mathf.Max(0, _safe.Size.X - 2 * (2 * _marginPx + rect!.Value.Size.X)) : 0;
            foreach (var label in new[] { _flash, _announcement })
            {
                label.CustomMinimumSize = new Vector2(width, label.CustomMinimumSize.Y);
                label.SizeFlagsHorizontal = shown ? Control.SizeFlags.ShrinkCenter : Control.SizeFlags.Fill;
            }
            _onCornerMap = shown ? _minimap.CornerShows : null;
        }
        if (_chatPanel is not null && _chatPanel.MapButton.Disabled == _minimap.HasPicture) _chatPanel.MapButton.Disabled = !_minimap.HasPicture;
    }

    /// <summary>
    /// T-812: what the corner map lies over now, as "name (rect)": every other part of the HUD a player reads or touches (buttons, slots, read-outs, bars, the tracker, the target frame,
    /// the banner, the flash and announcement lines, the autopilot indicator, the chat strip). The layout check wants none. Empty while the corner map is hidden.
    /// </summary>
    public List<string> MinimapOverlaps()
    {
        var found = new List<string>();
        if (_minimap is not { CornerShown: true }) return found;
        var mine = _minimap.Corner.GetGlobalRect().Grow(-0.6f);
        foreach (var control in _slots.Cast<Control>().Concat([_skillsButton, _bagButton, _uiSize, _soundButton, _logout, _tracker, _levels, _hpText, _spText, _hpBar, _spBar, _expBar,
                     _statusRow, _targetFrame, _banner, _announcement, _flash, _connection, _autopilot]).Concat(_chatPanel?.StripControls ?? []))
        {
            if (!control.IsVisibleInTree()) continue;
            if (mine.Intersects(control.GetGlobalRect())) found.Add($"{control.GetType().Name}\"{(control as Button)?.Text ?? (control as Label)?.Text}\" {Describe(control.GetGlobalRect())}");
        }
        return found;
    }

    /// <summary>
    /// True when the cramped layout's indicator must step aside (T-811): a flash or announcement line shows, or the chat strip's lines take the flash line's place. Always false
    /// elsewhere.
    /// </summary>
    private bool FlashAreaBusy()
    {
        if (!_indicatorCramped) return false;
        if (_flash.Visible || _announcement.Visible) return true;
        return _chatPanel?.RecentShown ?? false;
    }

    /// <summary>True in the cramped layout (T-811), where the indicator steps aside while the flash area is in use.</summary>
    public bool IndicatorCramped => _indicatorCramped;

    /// <summary>For the layout check (T-811): clears the flash and announcement samples (true) or puts the longest flash back (false).</summary>
    public void ClearFlashSample(bool clear)
    {
        SetText(_flash, clear ? string.Empty : UiText.HitYou(_sampleLongName, 123456, HitResults.Crit));
        if (clear) SetText(_announcement, string.Empty);
    }

    /// <summary>T-904: the target's guild emblem before its name, when the server's tags say it is in a guild; redrawn when the target or the tags change.</summary>
    private void RefreshTargetEmblem(UiState ui)
    {
        if (_session is null || (_guildTagsShown == _session.Guild.TagsVersion && _emblemTarget == ui.Target)) return;
        _guildTagsShown = _session.Guild.TagsVersion;
        _emblemTarget = ui.Target;
        var key = ui.Target is { } id ? _session.Guild.TagOf(id) : null;
        _targetEmblem.Texture = key is null ? null : _iconLoader?.Invoke(key);
        _targetEmblem.Visible = key is not null;
    }

    /// <summary>The banner line (how a connection is being got back) and, while playing, the latest announcement above the flash line (T-806).</summary>
    private void RefreshBanner(ConnectionMachine connection, UiState ui)
    {
        SetText(_banner, connection.Phase switch
        {
            ConnectionPhase.Backoff or ConnectionPhase.Connecting or ConnectionPhase.AwaitingWelcome when connection.Notice != ConnectionNotice.None => UiText.Notice(connection.Notice),
            _ => string.Empty,
        });
        SetText(_announcement, connection.Phase == ConnectionPhase.Online ? ui.Announcement : string.Empty);
    }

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
        _autopilot.Visible = _indicatorWanted && !FlashAreaBusy();
        if (!_indicatorWanted) return;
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

    /// <summary>True when the centre column is compact (T-811): the indicator shows one line at the touch minimum, the target's name one line.</summary>
    public bool CompactCentre => _compactCentre;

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
        _autopilot.Visible = _indicatorWanted && !FlashAreaBusy();
        HoldAutopilotRefresh();
    }

    private string _sampleLongName = string.Empty;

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

    /// <summary>The quest tracker under the bars (T-602): the tracked quest's counters, or the button that opens the log.</summary>
    public Button Tracker => _tracker;

    /// <summary>The own character's status icons shown now, and their texts (for the scripted run).</summary>
    public IReadOnlyList<string> StatusTexts
    {
        get
        {
            var texts = new List<string>();
            foreach (var slot in _statusSlots)
                if (slot.Box.Visible) texts.Add(slot.Id + " " + slot.Text.Text + (slot.Icon.Texture is null ? " (letter)" : " (icon)"));
            return texts;
        }
    }

    /// <summary>
    /// The own character's statuses under the bars (T-501): one icon each (the bundle's <c>icon</c> through the theme; without one, the first letter of
    /// the name, §7.7), tinted by debuff or buff, with its stacks and whole seconds left counted down on the view clock. Redrawn only when the statuses
    /// change or a second passes while some are shown, so a quiet frame costs two comparisons.
    /// </summary>
    private void RefreshStatuses(WorldView world)
    {
        var own = world.Own;
        var statuses = own?.Statuses;
        var count = statuses?.Count ?? 0;
        var second = count > 0 ? (int)Math.Floor(Clocks.View()) : 0;
        var version = own?.StatusVersion ?? -2;
        if (version == _statusVersion && second == _statusSecond) return;
        _statusVersion = version;
        _statusSecond = second;
        var now = Clocks.View();
        for (var i = 0; i < count; i++)
        {
            if (i == _statusSlots.Count) _statusSlots.Add(NewStatusSlot());
            var slot = _statusSlots[i];
            var status = statuses![i];
            var display = _bundle?.Status(status.Id);
            if (slot.Id != status.Id)
            {
                slot.Id = status.Id;
                var texture = display?.IconKey is { } key ? _iconLoader?.Invoke(key) : null;
                slot.Icon.Texture = texture;
                slot.Letter.Text = texture is null ? UiText.StatusLetter(display?.Name ?? status.Id) : string.Empty;
            }
            slot.Icon.CustomMinimumSize = new Vector2(_statusIconPx, _statusIconPx);
            slot.Box.SelfModulate = status.Debuff ? new Color(1f, 0.75f, 1f) : new Color(0.8f, 1f, 1f);
            slot.Text.Text = UiText.StatusLeft(status.Stacks, status.SecondsLeft(now));
            slot.Box.Visible = true;
        }
        for (var i = count; i < _statusSlots.Count; i++) _statusSlots[i].Box.Visible = false;
    }

    /// <summary>The live events' marks shown now, as "letter left" each (for the scripted run and the layout check).</summary>
    public IReadOnlyList<string> EventTexts
    {
        get
        {
            var texts = new List<string>();
            foreach (var slot in _eventSlots)
                if (slot.Box.Visible) texts.Add((slot.Letter.Text + " " + slot.Left.Text).TrimEnd());
            return texts;
        }
    }

    /// <summary>
    /// The live events that are on (T-1015), at the head of the status row: one mark each, up to <see cref="Game.Client.Core.Events.EventBook.MaxShown"/>. The server
    /// sends the list, its own time and the end times; the time left is a read-out counted down from the message's arrival. A frame with nothing new costs two comparisons.
    /// </summary>
    private Game.Shared.Protocol.QueueBonusRecord? _eventBonus;
    private Game.Shared.Protocol.RiskModeRecord? _eventRisk;   // T-1023: the risk mode that is on, marked like an event

    private void RefreshEvents()
    {
        if (_session is null || _eventSamples) return;
        var book = _session.Events;
        var now = book.Active.Count > 0 ? Clocks.Wall() : 0;
        var minute = (long)(now / 60);
        // T-1021: the bonus this character carries on its dungeon run is a mark like an event's, first in the row and with no time under it (it lasts as
        // long as the run); the events share what is left of the row with it.
        var carried = _session.DungeonQueue.Bonus;
        // T-1023: so is the risk mode that is on: it lasts until it is switched off. Its status (the stacks) is in the status row beside the marks.
        var risked = _session.Risk.On;
        if (_eventVersion == book.Version && _eventMinute == minute && ReferenceEquals(_eventBonus, carried) && ReferenceEquals(_eventRisk, risked)) return;
        _eventVersion = book.Version;
        _eventMinute = minute;
        _eventBonus = carried;
        _eventRisk = risked;
        var first = 0;
        if (risked is not null) ShowEventSlot(first++, UiText.StatusLetter(risked.Name), string.Empty);
        if (carried is not null) ShowEventSlot(first++, UiText.StatusLetter(carried.Name), string.Empty);
        var count = Math.Min(book.Active.Count + first, Game.Client.Core.Events.EventBook.MaxShown);
        for (var i = first; i < count; i++)
        {
            var live = book.Active[i - first];
            ShowEventSlot(i, UiText.StatusLetter(live.Name), UiText.EventLeft(book.SecondsLeft(live, now)));
        }
        for (var i = count; i < _eventSlots.Count; i++) _eventSlots[i].Box.Visible = false;
    }

    /// <summary>For the layout check: as many marks as the HUD ever shows, each with the widest time left.</summary>
    private void ShowEventSamples()
    {
        _eventSamples = true;
        for (var i = 0; i < Game.Client.Core.Events.EventBook.MaxShown; i++) ShowEventSlot(i, "W", UiText.EventLeft(30 * 86_400.0));
    }

    /// <summary>Puts the marks where this layout has room for them: the status row, or (inline) the right end of the HP line, tiles only.</summary>
    private void PlaceEventSlots(bool inline, float tilePx, float gapPx)
    {
        _eventTilePx = tilePx;
        _eventStrip.AddThemeConstantOverride("separation", Mathf.RoundToInt(gapPx));
        _eventVersion = -1;
        if (inline == _eventsInline) return;
        _eventsInline = inline;
        for (var i = 0; i < _eventSlots.Count; i++)
        {
            var box = _eventSlots[i].Box;
            box.GetParent()?.RemoveChild(box);
            if (inline) _eventStrip.AddChild(box);
            else
            {
                _statusRow.AddChild(box);
                _statusRow.MoveChild(box, i);   // before the statuses
            }
        }
    }

    /// <summary>True when the marks are on the HP line (the compact layout), for the layout check.</summary>
    public bool EventsInline => _eventsInline;

    /// <summary>What the marks on the HP line lie over (T-1015): the HP text itself, when the two do not fit side by side. The layout check wants none. Empty elsewhere.</summary>
    public List<string> EventOverlaps()
    {
        var found = new List<string>();
        if (!_eventsInline || !_eventStrip.IsVisibleInTree()) return found;
        var text = _hpText.GetThemeFont("font").GetStringSize(_hpText.Text, HorizontalAlignment.Left, -1, _hpText.GetThemeFontSize("font_size")).X;
        var free = _hpText.Size.X - text;
        if (_eventStrip.Size.X > free + 0.6f) found.Add($"the event marks ({_eventStrip.Size.X:0} wide) cover the HP text \"{_hpText.Text}\" ({text:0} of {_hpText.Size.X:0})");
        if (_eventStrip.Size.Y > _hpText.Size.Y + 0.6f) found.Add($"the event marks ({_eventStrip.Size.Y:0} tall) are taller than the HP line ({_hpText.Size.Y:0})");
        return found;
    }

    private void ShowEventSlot(int index, string letter, string left)
    {
        if (index == _eventSlots.Count)
        {
            var box = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            var tile = new Label { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
            tile.AddThemeStyleboxOverride("normal", _eventTile);
            tile.AddThemeColorOverride("font_color", EventLetterColor);
            var text = new Label { HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
            box.AddChild(tile);
            box.AddChild(text);
            if (_eventsInline) _eventStrip.AddChild(box);
            else
            {
                _statusRow.AddChild(box);
                _statusRow.MoveChild(box, index);   // before the statuses
            }
            _eventSlots.Add(new EventSlot(box, tile, text));
        }
        var slot = _eventSlots[index];
        slot.Letter.CustomMinimumSize = new Vector2(_eventTilePx, _eventTilePx);
        slot.Letter.AddThemeFontSizeOverride("font_size", Mathf.Max(8, Mathf.RoundToInt(_eventTilePx * 0.6f)));
        slot.Left.AddThemeFontSizeOverride("font_size", Mathf.Max(8, Mathf.RoundToInt(_eventTilePx * 0.5f)));
        slot.Letter.Text = letter;
        slot.Left.Text = left;
        slot.Left.Visible = !_eventsInline;   // the HP line has one line's height: the time left is in the status row's marks only
        slot.Box.Visible = true;
    }

    private sealed class EventSlot(VBoxContainer box, Label letter, Label left)
    {
        public readonly VBoxContainer Box = box;
        public readonly Label Letter = letter;
        public readonly Label Left = left;
    }

    private StatusSlot NewStatusSlot()
    {
        var box = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        var icon = new TextureRect
        {
            MouseFilter = Control.MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        };
        var letter = new Label { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        letter.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        icon.AddChild(letter);
        var text = new Label { HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        text.AddThemeFontSizeOverride("font_size", Mathf.Max(8, Mathf.RoundToInt(_statusIconPx * 0.5f)));
        box.AddChild(icon);
        box.AddChild(text);
        _statusRow.AddChild(box);
        return new StatusSlot(box, icon, letter, text);
    }

    private sealed class StatusSlot(VBoxContainer box, TextureRect icon, Label letter, Label text)
    {
        public readonly VBoxContainer Box = box;
        public readonly TextureRect Icon = icon;
        public readonly Label Letter = letter;
        public readonly Label Text = text;
        public string? Id;
    }

    /// <summary>
    /// The target frame's HP bar (ARCHITECTURE §7.4, ADR-002 row 139): only the fraction the server sends, never a number, and only redrawn when the target
    /// changes or the entity's <c>HpVersion</c> counter moves. A frame with the same target and the same counter costs one lookup and two comparisons.
    /// </summary>
    private void RefreshTargetHp(UiState ui, WorldView world)
    {
        var entity = ui.Target is { } id ? world.Find(id) : null;
        var shownId = entity?.Id ?? -1;
        var version = entity?.HpVersion ?? -1;
        if (shownId == _shownTarget && version == _shownTargetHp) return;
        _shownTarget = shownId;
        _shownTargetHp = version;
        if (entity?.Hp is { } fraction)
        {
            _targetBar.MaxValue = 1;
            _targetBar.Value = fraction;
            _targetBar.Visible = true;
        }
        else
        {
            _targetBar.Visible = false;
        }
    }

    /// <summary>A level gained pulses the level line for a moment; nothing runs when it is not pulsing.</summary>
    private void RefreshLevelFlash(UiState ui)
    {
        if (ui.LevelUpSerial != _levelUpSerial)
        {
            _levelUpSerial = ui.LevelUpSerial;
            _levelFlashEnds = Clocks.View() + _config.LevelUpFlashSeconds;
        }
        if (_levelFlashEnds == 0) return;
        var left = _levelFlashEnds - Clocks.View();
        if (left <= 0)
        {
            _levelFlashEnds = 0;
            _left.Modulate = Colors.White;
            return;
        }
        var pulse = (float)(0.5 + 0.5 * Math.Sin(left * 14));
        _left.Modulate = new Color(1f, 1f, 1f).Lerp(new Color(1f, 0.9f, 0.3f), pulse);
    }

    /// <summary>
    /// What does not fit: controls that stick out of the safe area, or are smaller than the text or children inside them need, and touch targets under the
    /// platform's minimum. Empty when all is well. Call it a frame after a layout, so the containers have sorted themselves.
    /// </summary>
    public List<string> FindProblems()
    {
        var problems = new List<string>();
        var safe = _metrics.Safe;
        var area = new Rect2((float)safe.X - 0.6f, (float)safe.Y - 0.6f, (float)safe.Width + 1.2f, (float)safe.Height + 1.2f);
        var minimum = TouchTargetRules.MinTarget(_metrics.Platform) * _metrics.UnitsPerDp - 0.6;
        foreach (var node in Walk(_root))
        {
            if (node is not Control control || !control.IsVisibleInTree() || control == _root || control == _safe || control == _panel || control == _panelCenter) continue;
            var rect = control.GetGlobalRect();
            var name = $"{control.GetType().Name}\"{(control as Label)?.Text ?? (control as Button)?.Text ?? string.Empty}\"";
            // Inside a scroll container a control may be scrolled out of sight: the container clips it (and is checked itself), so only its sizes count.
            if (!area.Encloses(rect) && !InScroll(control)) problems.Add($"{name} {Describe(rect)} is outside the safe area {Describe(area)}");
            var wanted = control.GetCombinedMinimumSize();
            if (rect.Size.X + 0.6f < wanted.X || rect.Size.Y + 0.6f < wanted.Y) problems.Add($"{name} {Describe(rect)} is smaller than the {wanted} it needs");
            if (control is Button or LineEdit && (rect.Size.X < minimum || rect.Size.Y < minimum))
                problems.Add($"{name} is {rect.Size.X / _metrics.UnitsPerDp:0}x{rect.Size.Y / _metrics.UnitsPerDp:0} dp, under the {TouchTargetRules.MinTarget(_metrics.Platform):0} minimum");
        }
        return problems;
    }

    /// <summary>
    /// The other HUD buttons and the target frame the quest tracker lies over now, as "name (rect)" (T-406). The layout check compares the long tracker's list with the
    /// one-line tracker's: a long quest must not cover anything that the plain "Quests" button does not.
    /// </summary>
    /// <summary>What the chat strip (T-901) lies over now: the hotbar, its buttons, the flash and announcement lines, the read-outs. The layout check wants none.</summary>
    public List<string> ChatStripOverlaps()
    {
        var found = new List<string>();
        if (_chatPanel is null) return found;
        foreach (var mine in _chatPanel.StripControls)
        {
            if (!mine.IsVisibleInTree()) continue;
            var rect = mine.GetGlobalRect().Grow(-0.6f);
            // The Chat button sits in the tracker's row, so it is held to the tracker's rule: the other buttons, the read-outs and the target frame, not the full-width flash and
            // announcement boxes (their text is centred). The last lines take the flash line's place, and are held to its rule: no button, the tracker, the read-outs, the autopilot;
            // the centre column's texts (target frame, banner) may meet them on a 360 dp phone at scale 1.5, as the longest flash line (three rows there, the lines two) meets them.
            IEnumerable<Control> others = mine is Button
                ? [_skillsButton, _bagButton, _logout, _uiSize, _soundButton, _levels, _hpText, _spText, _statusRow, _tracker, _targetFrame, _autopilot, _connection, _banner]
                : [_skillsButton, _bagButton, _logout, _uiSize, _soundButton, _levels, _hpText, _spText, _statusRow, _tracker, _autopilot, _connection];
            foreach (var control in _slots.Cast<Control>().Concat(others))
                if (control.IsVisibleInTree() && rect.Intersects(control.GetGlobalRect()))
                    found.Add($"{mine.GetType().Name} covers {control.GetType().Name}\"{(control as Button)?.Text ?? (control as Label)?.Text}\" {Describe(control.GetGlobalRect())}");
        }
        return found;
    }

    public List<string> TrackerOverlaps()
    {
        var found = new List<string>();
        if (!_tracker.IsVisibleInTree()) return found;
        var mine = _tracker.GetGlobalRect().Grow(-0.6f);
        // The HUD's own buttons only: a panel opened over the tracker (the sound settings, the bag) is meant to cover it.
        foreach (var control in _slots.Cast<Control>().Concat([_skillsButton, _bagButton, _uiSize, _soundButton, _logout]).Concat(_chatPanel?.StripControls ?? []))
        {
            if (!control.IsVisibleInTree()) continue;
            if (mine.Intersects(control.GetGlobalRect())) found.Add($"{control.GetType().Name}\"{(control as Button)?.Text}\" {Describe(control.GetGlobalRect())}");
        }
        if (_targetFrame.IsVisibleInTree() && mine.Intersects(_targetFrame.GetGlobalRect())) found.Add($"the target frame {Describe(_targetFrame.GetGlobalRect())}");
        return found;
    }

    /// <summary>
    /// Everything else in the HUD that the autopilot indicator (T-605) lies over now, as "name (rect)": the buttons, the tracker, the bars' texts, the target frame, the banner and
    /// the flash line. The layout check wants none. Empty while the indicator is hidden.
    /// </summary>
    public List<string> AutopilotOverlaps()
    {
        var found = new List<string>();
        if (!_autopilot.IsVisibleInTree()) return found;
        var mine = _autopilot.GetGlobalRect().Grow(-0.6f);
        foreach (var control in _slots.Cast<Control>().Concat([_skillsButton, _bagButton, _uiSize, _soundButton, _logout, _tracker, _levels, _hpText, _spText, _hpBar, _spBar, _expBar,
                     _statusRow, _targetFrame, _banner, _announcement, _flash, _connection]).Concat(_chatPanel?.StripControls ?? []))
        {
            if (!control.IsVisibleInTree()) continue;
            if (mine.Intersects(control.GetGlobalRect())) found.Add($"{control.GetType().Name}\"{(control as Button)?.Text ?? (control as Label)?.Text}\" {Describe(control.GetGlobalRect())}");
        }
        return found;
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

    private void RefreshHotbar()
    {
        _hotbarVersion = _hotbarModel!.Version;
        _pendingShown = _session?.Ui.PendingSkill;
        for (var i = 0; i < _slots.Count; i++)
        {
            var view = _hotbarModel.Slot(i);
            var left = view.Cooldown > 0 && _session is not null ? _session.Skills.CooldownLeft(view.DisplayKey!) : 0;
            // T-222 (ADR-002 row 220): the text changes only with the skill or a whole second of cooldown; the sweep below moves every frame.
            var name = view.IsEmpty ? null : _bundle!.NameOf(view.DisplayKey);
            var seconds = HotbarText.WholeSeconds(left);
            if (_slotText.Changed(i, name, seconds))
            {
                _slots[i].Text = HotbarText.Compose(i, name, seconds);
                if (name is not null) FitSlotFont(_slots[i], name);
                HotbarTextWrites++;
            }
            _slots[i].Modulate = SlotColor(i, view);
            // The cooldown sweep (T-502): a dark veil over the slot, shrinking as the cooldown runs out; the anchors follow the slot's layout.
            _sweeps[i].AnchorBottom = (float)view.Cooldown;
            _sweeps[i].Visible = view.Cooldown > 0;
        }
        RefreshRemoveTarget();   // T-816
    }

    /// <summary>How many times a skill bar slot's text was set (for measuring: once a second during a cooldown, not once a frame).</summary>
    public int HotbarTextWrites { get; private set; }

    /// <summary>
    /// The slot's font: the largest step from <see cref="SlotFontDp"/> down to <see cref="SlotFontMinDp"/> (times the UI scale) at which every word of the name fits the
    /// slot's width, so a name wraps only between words (T-222, ADR-002 row 220).
    /// </summary>
    private void FitSlotFont(Button slot, string name)
    {
        var font = slot.GetThemeFont("font");
        var inner = slot.CustomMinimumSize.X - _slotPadPx;
        var size = HotbarText.FitFontSize(name, (word, px) => font.GetStringSize(word, HorizontalAlignment.Left, -1, px).X, inner,
            _slotFontPx, _slotFontMinPx);
        slot.AddThemeFontSizeOverride("font_size", size);
    }

    private static Color RestColor(HotbarSlotView view) => view.IsEmpty ? new Color(1, 1, 1, 0.6f) : view.Usable ? Colors.White : new Color(1, 1, 1, 0.7f);

    /// <summary>What a slot looks like: lifted off while dragged from, lit while the finger is over it (T-815), gold while its skill waits for a target.</summary>
    private Color SlotColor(int index, HotbarSlotView view) =>
        AnyDrag && index == DragSourceSlot ? DragSourceColor
        : AnyDrag && index == _dragOver ? DragOverColor
        : !view.IsEmpty && view.DisplayKey == _pendingShown ? new Color(1f, 0.9f, 0.5f)
        : RestColor(view);

    // ---- T-815: drag to rearrange ----

    /// <summary>
    /// The slot's own input, before the button's. Mouse events only: on a phone the engine sends a touch as these too (the button presses on them), so touch and mouse
    /// go one way. A press-down starts the hold, a slide past the slop gives it up, the lift ends a drag; the button's own press still comes after a lift and is swallowed
    /// when that lift ended a drag.
    /// </summary>
    private void OnSlotInput(int index, Button slot, InputEvent input)
    {
        if (_hotbarModel is null) return;
        switch (input)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } button:
                var at = slot.GetGlobalRect().Position + button.Position;
                if (button.Pressed)
                {
                    CancelDrag(animate: false);
                    _drag.Down(index, _hotbarModel.CanDrag(index) && _session?.Connection.Phase == ConnectionPhase.Online, at.X, at.Y, Clocks.View());
                }
                else
                {
                    DragPointer(at);
                    EndDrag();
                }
                break;
            case InputEventMouseMotion motion:
                DragPointer(slot.GetGlobalRect().Position + motion.Position);
                break;
        }
    }

    /// <summary>
    /// The pointer is at <paramref name="at"/> (canvas): the ghost follows it while a drag runs, and the slot under it is lit. Allocates nothing (measured by the ui run).
    /// Public for the scripted runs, which drive a drag through the slot's own input or straight through here.
    /// </summary>
    public void DragPointer(Vector2 at)
    {
        _drag.MoveTo(at.X, at.Y);
        if (!_drag.Dragging) return;
        PlaceGhost(at);
        var over = SlotUnder(at);
        var remove = over < 0 && OverRemove(at);   // T-816: the Skills button is the remove target while a drag runs
        if (over == _dragOver && remove == _overRemove) return;
        _dragOver = over;
        _overRemove = remove;
        _hotbarVersion = -1;   // the lit slot moved: redraw the slots' colours
    }

    /// <summary>Once a frame: a hold long enough becomes a drag; a drag whose bar went away (a panel, the connection) ends.</summary>
    private void TickDrag()
    {
        if (_hotbarModel is null || _drag.Source < 0) return;
        if (_drag.Dragging && (_drag.Source >= _slots.Count || !_slots[_drag.Source].IsVisibleInTree() || _session?.Connection.Phase != ConnectionPhase.Online))
        {
            CancelDrag(animate: false);
            return;
        }
        if (_drag.Holding && (_drag.Source >= _slots.Count || !_hotbarModel.CanDrag(_drag.Source) || !_slots[_drag.Source].IsVisibleInTree()))
        {
            _drag.Cancel();
            return;
        }
        if (!_drag.Tick(Clocks.View())) return;
        StartGhost(_drag.Source, null);
        _hotbarModel.BeginDrag(_drag.Source);   // a skill waiting for its target stops waiting
        DragStarts++;
    }

    /// <summary>The drag has started: the ghost takes the slot's size, font and skill name and appears over the finger.</summary>
    private void StartGhost(int source, string? text)
    {
        _ghostTween?.Kill();
        _ghost.Scale = Vector2.One;   // T-816: a drop on Remove shrinks it
        var slot = _slots[source];
        var view = _hotbarModel!.Slot(source);
        _ghost.Text = text ?? (view.IsEmpty ? string.Empty : _bundle?.NameOf(view.DisplayKey) ?? string.Empty);
        _ghost.CustomMinimumSize = slot.CustomMinimumSize;
        // The name at the slots' fitted font (every word fits the width, ADR-002 row 220), so a long name wraps between words and stays inside the slot's size.
        if (_ghost.Text.Length > 0) FitSlotFont(_ghost, _ghost.Text);
        else _ghost.AddThemeFontSizeOverride("font_size", _slotFontPx);
        _ghost.Size = slot.CustomMinimumSize;
        _ghost.Modulate = Colors.White;
        _ghost.Visible = true;
        var at = new Vector2((float)_drag.X, (float)_drag.Y);
        PlaceGhost(at);
        _dragOver = SlotUnder(at);
        _hotbarVersion = -1;
        Tap();
    }

    /// <summary>The ghost sits centred above the finger (so the finger never hides it), kept inside the safe area.</summary>
    private void PlaceGhost(Vector2 at)
    {
        var size = _ghost.Size;
        var safe = _metrics.Safe;
        // Max of Min, not Mathf.Clamp: a safe area smaller than the ghost (the headless window before the first layout) must not throw; the left and top edges win.
        var x = Mathf.Max((float)safe.X, Mathf.Min(at.X - size.X / 2, (float)(safe.X + safe.Width) - size.X));
        var y = Mathf.Max((float)safe.Y, Mathf.Min(at.Y - size.Y * 1.25f, (float)(safe.Y + safe.Height) - size.Y));
        _ghost.GlobalPosition = new Vector2(x, y);
    }

    /// <summary>The slot whose rectangle holds <paramref name="at"/>, or -1 (outside the bar).</summary>
    private int SlotUnder(Vector2 at)
    {
        for (var i = 0; i < _slots.Count; i++)
            if (_slots[i].IsVisibleInTree() && _slots[i].GetGlobalRect().HasPoint(at)) return i;
        return -1;
    }

    /// <summary>The finger lifted: a drop on another slot swaps or moves, anywhere else the drag is cancelled. A lift with no drag is the slot's ordinary press.</summary>
    private void EndDrag()
    {
        var source = _drag.Source;
        var at = new Vector2((float)_drag.X, (float)_drag.Y);
        var over = SlotUnder(at);
        // T-816: a drop on the remove target takes the skill off the bar (it stays learned and can be put back from the Skills panel).
        if (over < 0 && _drag.Dragging && OverRemove(at))
        {
            _drag.Up(-1);
            if (_hotbarModel!.TakeOff(source))
            {
                DragRemoves++;
                EndGhostOnRemove();
                return;
            }
            DragCancels++;
            AnimateCancel(source);
            return;
        }
        switch (_drag.Up(over))
        {
            case HotbarDragEnd.Dropped:
                var moved = _hotbarModel!.Move(source, over);
                _ghostTween?.Kill();
                _ghost.Visible = false;
                _dragOver = -1;
                _overRemove = false;
                _hotbarVersion = -1;
                if (!moved) break;
                DragDrops++;
                var target = _slots[over];
                target.Modulate = new Color(1.6f, 1.6f, 1.6f, 1);
                target.CreateTween().TweenProperty(target, "modulate", RestColor(_hotbarModel.Slot(over)), 0.18);
                Tap();
                break;
            case HotbarDragEnd.Cancelled:
                DragCancels++;
                AnimateCancel(source);
                break;
        }
    }

    /// <summary>Ends a hold or a drag without a drop; <paramref name="animate"/>: the skill floats back to its slot and fades, as a cancelled drop does.</summary>
    private void CancelDrag(bool animate)
    {
        var source = _drag.Source;
        var was = _drag.Dragging;
        _drag.Cancel();
        if (!was) return;
        DragCancels++;
        if (animate) AnimateCancel(source);
        else
        {
            _ghostTween?.Kill();
            _ghost.Visible = false;
        }
        _dragOver = -1;
        _overRemove = false;
        _hotbarVersion = -1;
    }

    /// <summary>A cancelled drag: the skill glides back onto its own slot in 0.15 s and fades out, so the player sees nothing moved.</summary>
    private void AnimateCancel(int source)
    {
        _dragOver = -1;
        _overRemove = false;
        _hotbarVersion = -1;
        _ghostTween?.Kill();
        if (source < 0 || source >= _slots.Count || !_ghost.Visible)
        {
            _ghost.Visible = false;
            return;
        }
        _ghostTween = _ghost.CreateTween().SetParallel();
        _ghostTween.TweenProperty(_ghost, "global_position", _slots[source].GetGlobalRect().Position, 0.15);
        _ghostTween.TweenProperty(_ghost, "modulate:a", 0f, 0.15);
        _ghostTween.Chain().TweenCallback(Callable.From(() => _ghost.Visible = false));
    }

    /// <summary>How many drags started (for the scripted runs).</summary>
    public int DragStarts { get; private set; }

    /// <summary>How many drags were dropped onto another slot and changed the bar (for the scripted runs).</summary>
    public int DragDrops { get; private set; }

    /// <summary>How many drags were cancelled (for the scripted runs).</summary>
    public int DragCancels { get; private set; }

    /// <summary>A drag is under way (for the scripted runs).</summary>
    public bool Dragging => _drag.Dragging;

    /// <summary>The slot lit under the finger, or -1 (for the scripted runs).</summary>
    public int DragOver => AnyDrag ? _dragOver : -1;

    /// <summary>The dragged skill that follows the finger (for the scripted runs).</summary>
    public Button DragGhost => _ghost;

    /// <summary>
    /// For the layout check (T-815): a drag from slot 0 held over slot <paramref name="over"/> (or, with -1, past the right end of the bar), with the longest name on
    /// the ghost, drawn as a real drag draws it. <see cref="ClearDragSample"/> ends it.
    /// </summary>
    public void ShowDragSample(int over, bool remove = false)
    {
        if (_slots.Count == 0) return;
        CancelDrag(animate: false);
        var at = remove ? _skillsButton.GetGlobalRect().GetCenter()   // T-816: over the remove target
            : over >= 0 && over < _slots.Count
            ? _slots[over].GetGlobalRect().GetCenter()
            : new Vector2((float)(_metrics.Safe.X + _metrics.Safe.Width) - 1, _slots[^1].GetGlobalRect().GetCenter().Y);
        _drag.Down(0, true, at.X, at.Y, double.NegativeInfinity);
        _drag.Tick(0);
        StartGhost(0, _sampleLongName);
        DragPointer(at);
        RefreshHotbar();
    }

    /// <summary>Ends <see cref="ShowDragSample"/>.</summary>
    public void ClearDragSample()
    {
        CancelDrag(animate: false);
        _drag.SwallowPress();
        if (_hotbarModel is not null) RefreshHotbar();
    }

    /// <summary>A slot was pressed: the model decides what it comes to; the client sends nothing yet (T-502 binds the activator).</summary>
    private void OnSlotPressed(int index, Button slot)
    {
        if (_drag.SwallowPress()) return;   // T-815: this lift ended a drag: never a press
        Tap();
        LastHotbarPress = _hotbarModel!.Press(index);
        HotbarPresses++;
        // Feedback for every press, empty or not.
        slot.Modulate = new Color(1.6f, 1.6f, 1.6f, 1);
        slot.CreateTween().TweenProperty(slot, "modulate", RestColor(_hotbarModel.Slot(index)), 0.18);
        _hotbarVersion = -1;   // redraw: a press may have made a skill wait for its target
    }

    private static void SetText(Label label, string text)
    {
        label.Text = text;
        label.Visible = text.Length > 0;
    }

    private static void SetBar(ProgressBar bar, long value, long max)
    {
        bar.MaxValue = max > 0 ? max : 1;
        bar.Value = value;
    }

    private static Label Wrapped(HorizontalAlignment alignment = HorizontalAlignment.Left) =>
        new() { HorizontalAlignment = alignment, AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore };

    private static ProgressBar Bar(Color fill)
    {
        var bar = new ProgressBar { ShowPercentage = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        bar.AddThemeStyleboxOverride("fill", new StyleBoxFlat { BgColor = fill });
        bar.AddThemeStyleboxOverride("background", new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0.55f) });
        return bar;
    }
}

/// <summary>The two clocks (see <see cref="ClientSession"/>).</summary>
public static class Clocks
{
    /// <summary>Seconds on a clock that keeps running while the app is suspended. Godot's tick counter may stop then, which would hide a grace period's end.</summary>
    public static double Wall() => DateTime.UtcNow.Ticks / (double)TimeSpan.TicksPerSecond;

    /// <summary>Seconds on Godot's smooth monotonic clock.</summary>
    public static double View() => Time.GetTicksUsec() / 1_000_000.0;
}
