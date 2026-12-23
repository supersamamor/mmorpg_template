using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Items;
using Game.Client.Core.Net;
using Game.Client.Core.Storage;
using Game.Client.Core.Ui.Kit;
using Game.Client.Scene.Kit;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Godot;

namespace Game.Client.Scene;

/// <summary>The sample states of the storage window the layout check and the pictures show (T-1046), each with the longest words.</summary>
public enum StorageSampleState
{
    /// <summary>Both sides full, a stack of the bag picked and on its way in.</summary>
    Moving,

    /// <summary>Nothing stored yet.</summary>
    Empty,

    /// <summary>A piece of the storage picked and the server's refusal beside the buttons.</summary>
    Refused,

    /// <summary>A guild rank that may neither put in nor take out: the buttons are off and say why.</summary>
    Greyed,

    /// <summary>The guild's log, full of the longest lines.</summary>
    Log,
}

/// <summary>
/// The storage window (rebuilt on the component kit in T-1046 after design D-1045 as the bag's sibling; ARCHITECTURE §7.4 "Storage window"), one window for two
/// storages, each behind an <see cref="IStorageSource"/>: the guild's (T-905, §6.11), opened from the guild panel's Storage button, and the account's personal
/// storage (T-818, §6.8.1), which opens by itself when a storage NPC's service sends it and closes when the service ends. A <see cref="PanelFrame"/>; one row of
/// kind tabs that filters both sides; the storage and the bag as two painted grids (<see cref="KitGrid"/>) side by side with the move controls between them: the
/// picked item, a stepper for a stack, and the two move buttons, of which only the one that applies is lit; and the coins row (what is stored, what is carried,
/// an amount, Put in, Take out). Where two grids have no room there is one at a time behind a switch in the title bar. The guild's log is behind a button in the
/// title bar for a rank with <c>storage_log</c>. The client only greys what the player's rank may not do and leaves out what cannot go in (worn, not tradeable);
/// the server checks every move in its database. Words come from <see cref="UiText"/>. It redraws only when the source, the bag or the selection changed. While
/// the guild's is open, the session opens it again every few seconds, so other members' moves arrive without reopening (T-810).
/// </summary>
public sealed class StoragePanel
{
    private const int SampleEntries = 100;

    private readonly ClientSession _session;
    private readonly IStorageSource _source;
    private readonly DisplayBundle? _bundle;
    private readonly List<Control> _interactive;
    private readonly Action _tap;

    private readonly PanelFrame _frame = new(UiText.GuildStorage, UiKeys.Glyphs.Store) { Visible = false };
    private readonly Label _keeper = Kit.Kit.Text(KitStyle.Caption);
    private readonly KitButton _sideButton = new(UiText.Bag, ButtonKind.Secondary, ButtonSize.Small, UiKeys.Glyphs.Bag) { Visible = false };
    private readonly KitButton _logButton = new(UiText.GuildStorageLog, ButtonKind.Secondary, ButtonSize.Small, UiKeys.Glyphs.Book) { Visible = false };
    private readonly VBoxContainer _body = Kit.Kit.Column();
    private readonly VBoxContainer _top = Kit.Kit.Column();
    private readonly KitTabBar _tabs = new();
    private readonly KitChipBar _chips = new();
    private readonly HBoxContainer _grids = Kit.Kit.Row();
    private readonly Side _store, _carried;
    private readonly ScrollContainer _moveScroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
    private readonly VBoxContainer _moveColumn = Kit.Kit.Column();
    private readonly HFlowContainer _moveRow = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly HBoxContainer _moveHead = Kit.Kit.Row();
    private readonly UiIcon _moveIcon = new(UiSizes.RowIcon.Short) { Framed = true, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
    private readonly VBoxContainer _moveNames = Kit.Kit.Column();
    private readonly Label _moveName = Kit.Kit.Text(KitStyle.BodyBold, wrap: true);
    private readonly Label _moveWhere = Kit.Kit.Text(KitStyle.Caption, wrap: true);
    private readonly Stepper _stepper = new();
    private readonly KitButton _toStorage = new(UiText.StorageMoveIn(null, false), ButtonKind.Secondary, ButtonSize.Normal, UiKeys.Glyphs.Left);
    private readonly KitButton _toBag = new(UiText.StorageMoveOut(null, false), ButtonKind.Secondary, ButtonSize.Normal, UiKeys.Glyphs.Right);
    private readonly WarnLine _refusal = new() { Visible = false };   // T-818: a refused move, beside the buttons until the next move
    private readonly Label _reason = Kit.Kit.Text(KitStyle.Caption, wrap: true);
    private readonly Label _hint = Kit.Kit.Text(KitStyle.Caption, UiText.StorageMoveHint, wrap: true);
    private readonly ScrollContainer _lowScroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
    private readonly VBoxContainer _low = Kit.Kit.Column();
    private readonly HFlowContainer _coins = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _stored = Kit.Kit.Text(KitStyle.BodyBold);
    private readonly Label _inBag = Kit.Kit.Text(KitStyle.Body);
    private readonly LineEdit _amount = new() { PlaceholderText = UiText.GuildStorageAmountHint, MaxLength = 12 };
    private readonly KitButton _putCoins = new(UiText.StoragePutIn(false), ButtonKind.Secondary, ButtonSize.Small);
    private readonly KitButton _takeCoins = new(UiText.StorageTakeOut(false), ButtonKind.Secondary, ButtonSize.Small);
    private readonly ScrollContainer _logScroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill, Visible = false };
    private readonly VBoxContainer _logList = Kit.Kit.Column();
    private readonly Label _logEmpty = Kit.Kit.Text(KitStyle.Body, UiText.StorageLogEmpty, wrap: true);
    private readonly List<Label> _logLines = new();
    private readonly StorageSelection _pick = new();
    private readonly int[] _counts = new int[BagTabs.All.Count];
    private readonly List<string> _tabWords = new();
    private readonly List<string> _chipWords = new();
    private readonly InventoryView _sampleBag = new();
    private readonly Dictionary<string, ItemDisplay> _sampleItems = new(StringComparer.Ordinal);
    private GuildStorageMessage? _sampleStorage;
    private KitMetrics _metrics = KitMetrics.Default;
    private BagTab _tab = BagTab.All;
    private string _keeperId = string.Empty;
    private bool _both = true, _brief, _arranged, _showBag, _logView;
    private float _topRoom = float.MaxValue, _bodyHeight;
    private int _serial;
    private int _shownSerial = -1, _shownSource = -1, _shownBag = -1, _shownPick = -1, _shownDialogue = -1;
    private bool _samples;
    private StorageSampleState _sampleState;
    private string _sampleName = string.Empty;
    private string? _sampleNotice;

    /// <summary>One side of the window: a caption over a grid that scrolls, and what shows in its place while it is empty.</summary>
    private sealed class Side
    {
        public readonly Well Well = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        public readonly VBoxContainer Box = Kit.Kit.Column();
        public readonly Label Caption = Kit.Kit.Text(KitStyle.Caption, wrap: true);
        public readonly ScrollContainer Scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        public readonly VBoxContainer Hold = Kit.Kit.Column();
        public readonly KitGrid Grid = new(false);
        public readonly VBoxContainer Empty = Kit.Kit.Column();
        public readonly Label EmptyTitle = Kit.Kit.Text(KitStyle.Heading, wrap: true);
        public readonly Label EmptyHelp = Kit.Kit.Text(KitStyle.Body, wrap: true);
        public readonly List<ItemCellView> Cells = new();
        public readonly List<long> Ids = new();

        public Side()
        {
            Well.AddChild(Box);
            Box.AddChild(Caption);
            Box.AddChild(Scroll);
            Hold.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            Scroll.AddChild(Hold);
            Hold.AddChild(Grid);
            Empty.AddChild(EmptyTitle);
            Empty.AddChild(EmptyHelp);
            Hold.AddChild(Empty);
            Grid.FollowScroll(Scroll);
        }

        public void Show(string title, string help)
        {
            var none = Cells.Count == 0;
            Grid.Visible = !none;
            Empty.Visible = none;
            if (!none)
            {
                Grid.SetCells(Cells);
                return;
            }
            if (EmptyTitle.Text != title) EmptyTitle.Text = title;
            EmptyTitle.Visible = title.Length > 0;
            if (EmptyHelp.Text != help) EmptyHelp.Text = help;
        }
    }

    /// <summary>Builds the window (closed) into <paramref name="safe"/>, showing <paramref name="source"/>.</summary>
    public StoragePanel(Control safe, ClientSession session, IStorageSource source, DisplayBundle? bundle, List<Control> interactive, Action tap)
    {
        _session = session;
        _source = source;
        _bundle = bundle;
        _interactive = interactive;
        _tap = tap;
        _store = new Side();
        _carried = new Side();

        safe.AddChild(_frame);
        _frame.HeaderSlot.AddChild(_keeper);
        _frame.HeaderSlot.AddChild(_sideButton);
        _frame.HeaderSlot.AddChild(_logButton);
        _frame.Body.AddChild(_body);
        _top.AddChild(_tabs);
        _top.AddChild(_chips);
        _body.AddChild(_top);
        _grids.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        _body.AddChild(_grids);
        _grids.AddChild(_store.Well);
        _grids.AddChild(_moveScroll);
        _grids.AddChild(_carried.Well);
        _moveColumn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _moveScroll.AddChild(_moveColumn);
        _moveNames.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _moveNames.AddChild(_moveName);
        _moveNames.AddChild(_moveWhere);
        _moveHead.AddChild(_moveIcon);
        _moveHead.AddChild(_moveNames);
        foreach (var button in new[] { _toStorage, _toBag })
        {
            button.AutowrapMode = TextServer.AutowrapMode.WordSmart;   // "Move 999 to storage" wraps: never wider than the column
            button.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        }
        _low.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _lowScroll.AddChild(_low);
        _body.AddChild(_lowScroll);
        _low.AddChild(_moveRow);
        _stored.SizeFlagsVertical = _inBag.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        foreach (var control in new Control[] { _stored, _inBag, _amount, _putCoins, _takeCoins }) _coins.AddChild(control);
        _low.AddChild(_coins);
        _logList.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _logScroll.AddChild(_logList);
        _logList.AddChild(_logEmpty);
        _body.AddChild(_logScroll);
        UiSkin.OnPaper(_amount);
        _low.MinimumSizeChanged += FitLow;

        _frame.CloseRequested += () =>
        {
            _tap();
            if (_samples) ClearSamples();
            else SetOpen(false);
        };
        _sideButton.Pressed += () =>
        {
            _tap();
            _showBag = !_showBag;
            _serial++;
            Redraw();
        };
        _logButton.Pressed += () =>
        {
            _tap();
            _logView = !_logView;
            _pick.Clear();
            _serial++;
            Redraw();
        };
        _tabs.Chosen += OnTab;
        _chips.Chosen += OnTab;
        _store.Grid.Pressed += index => OnCell(StorageSide.Storage, index);
        _carried.Grid.Pressed += index => OnCell(StorageSide.Bag, index);
        _stepper.Changed += value =>
        {
            _tap();
            _pick.Choose(value);
            Redraw();
        };
        _toStorage.Pressed += () => MovePicked(StorageSide.Bag);
        _toBag.Pressed += () => MovePicked(StorageSide.Storage);
        _putCoins.Pressed += () => { _tap(); Coins(put: true); };
        _takeCoins.Pressed += () => { _tap(); Coins(put: false); };
        var (minus, plus, max) = _stepper.Buttons;
        foreach (var control in new Control[]
                 {
                     _frame.Surface, _frame.CloseButton, _sideButton, _logButton, _store.Scroll, _carried.Scroll, _moveScroll, _lowScroll, _logScroll, minus, plus, max, _toStorage, _toBag, _amount,
                     _putCoins, _takeCoins,
                 })
            _interactive.Add(control);
    }

    /// <summary>True while the window is open.</summary>
    public bool Open => _frame.Visible;

    /// <summary>Close.</summary>
    public Button CloseButton => _frame.CloseButton;

    /// <summary>The title bar's button that shows the log, and the items again (hidden without <c>storage_log</c>).</summary>
    public Button LogButton => _logButton;

    /// <summary>True while the log shows in the grids' place.</summary>
    public bool LogShown => _logView;

    /// <summary>The title bar's switch between the storage and the bag where only one grid has room; hidden where both show.</summary>
    public Button SideButton => _sideButton;

    /// <summary>True when both grids show side by side.</summary>
    public bool BothGrids => _both;

    /// <summary>The button that moves the picked bag entry into the storage.</summary>
    public Button MoveInButton => _toStorage;

    /// <summary>The button that moves the picked storage entry into the bag.</summary>
    public Button MoveOutButton => _toBag;

    /// <summary>The stepper's buttons: less, more, most.</summary>
    public (Button Less, Button More, Button Most) StepperButtons => (_stepper.Buttons.Minus, _stepper.Buttons.Plus, _stepper.Buttons.Max);

    /// <summary>How many units the stepper stands at.</summary>
    public int Chosen => _pick.Chosen;

    /// <summary>The coins amount.</summary>
    public LineEdit AmountField => _amount;

    /// <summary>Put in beside the amount.</summary>
    public Button PutCoinsButton => _putCoins;

    /// <summary>Take out beside the amount.</summary>
    public Button TakeCoinsButton => _takeCoins;

    /// <summary>The storage's cells, with the entry each stands for (for the scripted run).</summary>
    public IReadOnlyList<(Button Button, long Entry)> StorageCells => CellsOf(_store);

    /// <summary>The bag's cells (what may go in), with the entry each stands for (for the scripted run).</summary>
    public IReadOnlyList<(Button Button, long Entry)> BagCells => CellsOf(_carried);

    private static IReadOnlyList<(Button, long)> CellsOf(Side side)
    {
        var list = new List<(Button, long)>();
        for (var i = 0; i < side.Ids.Count && i < side.Grid.Count; i++) list.Add((side.Grid.Buttons[i], side.Ids[i]));
        return list;
    }

    /// <summary>The refused move's words beside the buttons, or empty (T-818).</summary>
    public string Notice => _refusal.Visible ? _refusal.Text : string.Empty;

    /// <summary>Why a move button is off for this rank, or empty.</summary>
    public string Reason => _reason.Visible ? _reason.Text : string.Empty;

    /// <summary>The captions, the coins, the picked item and the log as drawn (for the scripted run).</summary>
    public string Text =>
        _store.Caption.Text + " | " + _carried.Caption.Text + " | " + _stored.Text + " | " + _inBag.Text + " | " + (_pick.Any ? _moveName.Text + " " + _moveWhere.Text : string.Empty) + " | "
        + string.Join(" | ", _logLines.Where(l => l.IsVisibleInTree()).Select(l => l.Text));

    /// <summary>Where the window is on screen now (for the scripted run's layout line).</summary>
    public string Layout =>
        $"panel {_frame.GetGlobalRect()}, {(_both ? "both grids" : "one grid at a time")}, storage {_store.Grid.Layout.Columns} across, bag {_carried.Grid.Layout.Columns} across";

    /// <summary>Opens (the guild's asks the server for the storage) or closes the window (a personal storage's service closes with it).</summary>
    public void SetOpen(bool open)
    {
        if (open == _frame.Visible) return;
        _frame.Visible = open;
        _amount.ReleaseFocus();
        if (open)
        {
            _tab = BagTab.All;
            _showBag = false;
            _logView = false;
            _source.Opened();
        }
        else
        {
            _source.Closed();
            _keeperId = string.Empty;
        }
        _pick.Clear();
        _serial++;
    }

    /// <summary>Lays the window out for a screen and UI scale (called on every layout of the HUD).</summary>
    public void ApplyMetrics(KitMetrics metrics)
    {
        _metrics = metrics;
        var unit = metrics.Px(1);
        var (_, _, widthDp, heightDp) = KitRules.PanelRect(metrics.SafeWidth / unit, metrics.SafeHeight / unit, metrics.Short);
        var body = widthDp - 2 * UiSizes.PanelPadding.For(metrics.Short) - 6;
        var bodyHeight = heightDp - UiSizes.TitleBar.For(metrics.Short) - 2 * UiSizes.PanelPadding.For(metrics.Short) - 6;
        var both = StorageRules.BothGrids(body, bodyHeight, metrics.Short);
        var brief = metrics.Short || !both;
        if (!_arranged || both != _both || brief != _brief) Arrange(both, brief);
        int Px(double dp) => Mathf.RoundToInt((float)metrics.Px(dp));
        var gap = Px(UiSizes.PanelGap.For(metrics.Short));
        _body.AddThemeConstantOverride("separation", Px(metrics.Short ? 4 : 8));
        _grids.AddThemeConstantOverride("separation", gap);
        foreach (var box in new BoxContainer[] { _store.Box, _carried.Box, _low, _logList, _moveNames }) box.AddThemeConstantOverride("separation", Px(4));
        _moveColumn.AddThemeConstantOverride("separation", Px(metrics.Short ? 4 : 8));
        _moveHead.AddThemeConstantOverride("separation", Px(6));
        foreach (var flow in new[] { _coins, _moveRow })
        {
            flow.AddThemeConstantOverride("h_separation", Px(8));
            flow.AddThemeConstantOverride("v_separation", Px(4));
        }
        foreach (var side in new[] { _store, _carried }) side.Empty.AddThemeConstantOverride("separation", Px(6));
        _moveScroll.CustomMinimumSize = new Vector2(Px(StorageRules.MoveColumnDp(metrics.Short)), 0);
        _moveHead.CustomMinimumSize = new Vector2(both ? 0 : Px(150), 0);
        _amount.CustomMinimumSize = new Vector2(Px(132), (float)metrics.Target(UiSizes.ButtonSmall));
        _keeper.Visible = !metrics.Short && both;
        _moveIcon.Visible = _moveWhere.Visible = !(both && metrics.Short);   // between the grids of a short screen: the name alone
        _stepper.Buttons.Max.Visible = !(both && metrics.Short);   // between the grids of a short screen there is no room for it
        _topRoom = (float)(body * unit) - Px(4);
        _bodyHeight = (float)(bodyHeight * unit);
        UiSkin.ApplyScale(_frame, metrics);
        foreach (var control in new Control[] { _moveHead, _stepper, _toStorage, _toBag, _refusal, _reason, _hint }) UiSkin.ApplyScale(control, metrics);   // they may be outside the tree while they move
        _frame.Fit(metrics, Vector2.Zero);
        _serial++;
        FitLow();
    }

    /// <summary>Puts the move controls where this screen has them: in the column between the two grids, or in a row under the one grid that shows.</summary>
    private void Arrange(bool both, bool brief)
    {
        _arranged = true;
        _both = both;
        _brief = brief;
        if (both)
        {
            foreach (var control in new Control[] { _moveHead, _stepper, _toStorage, _toBag, _refusal, _reason, _hint }) Move(control, _moveColumn);
            Move(_top, _body);
            _body.MoveChild(_top, 0);
        }
        else
        {
            foreach (var control in new Control[] { _moveHead, _stepper, _toStorage, _toBag }) Move(control, _moveRow);
            foreach (var control in new Control[] { _refusal, _reason, _hint }) Move(control, _low);
            _low.MoveChild(_coins, -1);
            // With one grid at a time the kind tabs are under it with the move row and the coins: on the smallest screens that part scrolls and the grid keeps a row.
            Move(_top, _low);
            _low.MoveChild(_top, 0);
        }
        _moveHead.SizeFlagsHorizontal = both ? Control.SizeFlags.Fill : Control.SizeFlags.ExpandFill;
        _serial++;
    }

    private static void Move(Control control, Node parent)
    {
        if (control.GetParent() == parent)
        {
            parent.MoveChild(control, -1);
            return;
        }
        control.GetParent()?.RemoveChild(control);
        parent.AddChild(control);
    }

    /// <summary>
    /// The part under the grids (the coins row and, with one grid at a time, the move row) is as high as it needs, up to what leaves the grid a row of cells: on
    /// the smallest screens at the largest scale it scrolls instead of pushing the window out of the safe area.
    /// </summary>
    private void FitLow()
    {
        var need = _low.GetCombinedMinimumSize().Y;
        var cap = _bodyHeight - (_both && _top.Visible ? _top.GetCombinedMinimumSize().Y : 0) - (float)_metrics.Px(UiSizes.Cell.For(_metrics.Short) + 44);
        var wanted = new Vector2(0, Mathf.Max(0, Mathf.Min(need, Mathf.Max(cap, (float)_metrics.Target(UiSizes.ButtonSmall)))));
        if (_lowScroll.CustomMinimumSize != wanted) _lowScroll.CustomMinimumSize = wanted;
    }

    /// <summary>What does not fit in the painted parts (the rest of the window is checked with every other control): words cut, a cell under the touch minimum.</summary>
    public void FindProblems(List<string> into)
    {
        if (!_frame.Visible) return;
        _store.Grid.FindProblems(into, "the storage's grid");
        _carried.Grid.FindProblems(into, "the storage window's bag grid");
        _chips.FindProblems(into, "the storage's kind chips");
    }

    /// <summary>
    /// Redraws when the source, the bag or the selection changed; closes off line and when the storage went away (out of a guild; the storage service ended). A
    /// personal storage opens here once its service has sent it.
    /// </summary>
    public void Refresh(ConnectionPhase phase)
    {
        if (_samples)
        {
            if (_shownSerial != _serial || _shownPick != _pick.Version) Redraw();
            return;
        }
        if (Open && (phase != ConnectionPhase.Online || !_source.Available))
        {
            SetOpen(false);
            return;
        }
        if (!Open && _source.OpensItself && phase == ConnectionPhase.Online && _source.Available) SetOpen(true);
        if (!Open) return;
        if (_shownSerial == _serial && _shownSource == _source.Version && _shownBag == _session.Inventory.Version && _shownPick == _pick.Version && _shownDialogue == _session.Dialogue.Version) return;
        Redraw();
    }

    private void Redraw()
    {
        if (!_frame.Visible) return;
        _shownSerial = _serial;
        _shownPick = _pick.Version;
        if (_samples)
        {
            Draw(_sampleStorage, _sampleBag);
        }
        else
        {
            _shownSource = _source.Version;
            _shownBag = _session.Inventory.Version;
            _shownDialogue = _session.Dialogue.Version;
            if (_source.OpensItself && _session.Dialogue.Speaker.Length > 0) _keeperId = _session.Dialogue.Speaker;
            Draw(_source.Storage, _session.Inventory);
        }
        // The stack under the picker may have changed in this draw (T-810): the next frame shows the picker inside it.
        _shownPick = _pick.Version;
    }

    private ItemDisplay? Item(string id) => _samples ? (_sampleItems.TryGetValue(id, out var item) ? item : null) : _bundle?.Item(id);

    private string NameOf(string id) => _samples ? Item(id)?.Name ?? _sampleName : _bundle?.NameOf(id) ?? id;

    /// <summary>What the player may do here; the sample of a guild rank that may do nothing but look says no to every move.</summary>
    private bool May(string permission)
    {
        if (!_samples) return _source.May(permission);
        if (permission == GuildPermissions.StorageLog) return _source.HasLog;
        return _sampleState != StorageSampleState.Greyed;
    }

    private void Draw(GuildStorageMessage? storage, InventoryView bag)
    {
        var guild = _source.HasLog;
        var currencyName = _bundle?.CurrencyName ?? string.Empty;
        var mayLog = storage?.Log is not null && May(GuildPermissions.StorageLog);
        if (_logView && !mayLog) _logView = false;
        var mayPut = May(GuildPermissions.StorageDeposit);
        var mayTake = May(GuildPermissions.StorageItems);
        var npc = _source.OpensItself && !_samples ? _bundle?.Npc(_keeperId) : null;
        SetText(_keeper, _samples && !guild ? UiText.ShopKeeper(_sampleName, _sampleName) : npc is null ? string.Empty : UiText.ShopKeeper(npc.Name, npc.Title));

        // The title bar's buttons.
        _logButton.Visible = mayLog;
        _logButton.SetWords(_logView ? UiText.StorageBackToItems : UiText.GuildStorageLog);
        _sideButton.Visible = !_both && !_logView;
        var entries = storage?.Entries.Count ?? 0;
        var size = storage?.Size ?? 0;
        _sideButton.SetWords(UiText.StorageSideSwitch(!_showBag, _showBag ? entries : bag.Entries.Count, _showBag ? size : bag.Slots));
        _sideButton.Glyph = _showBag ? UiKeys.Glyphs.Store : UiKeys.Glyphs.Bag;

        _top.Visible = _grids.Visible = _lowScroll.Visible = !_logView;
        _logScroll.Visible = _logView;
        if (_logView)
        {
            DrawLog(storage?.Log ?? Array.Empty<GuildStorageLogRecord>(), currencyName);
            return;
        }

        // The kind tabs: both sides together. Chips without counts where the tabs have no room.
        if (storage is not null) BagTabs.Count(storage.Entries, Item, _counts);
        else Array.Clear(_counts);
        BagTabs.Count(bag.Entries, Item, _counts, add: true, offeredOnly: true);
        _tabWords.Clear();
        _chipWords.Clear();
        for (var i = 0; i < BagTabs.All.Count; i++)
        {
            _tabWords.Add(UiText.BagTabName(BagTabs.All[i], _counts[i]));
            _chipWords.Add(UiText.BagTabWord(BagTabs.All[i]));
        }
        _tabs.SetTabs(_tabWords);
        _tabs.Select((int)_tab);
        _chips.SetChips(_chipWords, (int)_tab);
        var chips = _tabs.GetCombinedMinimumSize().X > _topRoom;
        _tabs.Visible = !chips;
        _chips.Visible = chips;

        // The picked stack as it is now: gone, it lets go; changed, the stepper keeps inside it (T-810).
        InventoryEntryRecord? picked = null;
        if (_pick.Side == StorageSide.Bag) picked = bag.Find(_pick.Entry) is { Slot: null } e ? e : null;
        else if (_pick.Side == StorageSide.Storage && storage is not null)
            foreach (var entry in storage.Entries)
                if (entry.Id == _pick.Entry) picked = entry;
        _pick.Follow(picked?.Quantity);
        if (!_pick.Any) picked = null;

        // The two grids. The bag's side leaves out what is worn or cannot be traded: the server would refuse it.
        Game.Client.Core.Items.BagCells.Fill(storage?.Entries ?? Array.Empty<InventoryEntryRecord>(), Item, _tab, _pick.Side == StorageSide.Storage ? _pick.Entry : null, _store.Cells, _store.Ids);
        Game.Client.Core.Items.BagCells.Fill(bag.Entries, Item, _tab, _pick.Side == StorageSide.Bag ? _pick.Entry : null, _carried.Cells, _carried.Ids, offeredOnly: true);
        SetText(_store.Caption, UiText.StorageCaption(guild, _brief, entries, size));
        SetText(_carried.Caption, UiText.BagCount(bag.Entries.Count, bag.Slots, BagRules.IsFull(bag.Entries.Count, bag.Slots)));
        var nothingStored = entries == 0;
        _store.Show(nothingStored ? UiText.StorageEmptyTitle : UiText.BagNothingOfKind, nothingStored ? UiText.StorageEmptyHelp(guild) : UiText.BagNothingOfKindHelp);
        _carried.Show(string.Empty, _tab == BagTab.All ? UiText.StorageBagEmpty : UiText.BagNothingOfKind);
        _store.Well.Visible = _both || !_showBag;
        _carried.Well.Visible = _both || _showBag;
        _moveScroll.Visible = _both;

        // The move controls: the picked item, the stepper for a stack, and the two buttons, of which only the one that applies is lit.
        var (toStorage, toBag) = StorageRules.Lit(_pick.Side, mayPut, mayTake);
        _moveHead.Visible = picked is not null;
        _stepper.Visible = picked is not null && _pick.Max > 1;
        if (picked is not null)
        {
            var item = Item(picked.Item);
            var name = UiText.RefinedName(NameOf(picked.Item), picked.Refine);
            _moveIcon.SetIcon(item?.Icon, name);
            SetText(_moveName, name);
            SetText(_moveWhere, UiText.StorageWhere(_pick.Side == StorageSide.Bag, picked.Quantity));
            _stepper.SetMax(_pick.Max);
            _stepper.SetValue(_pick.Chosen);
        }
        _toStorage.SetWords(UiText.StorageMoveIn(toStorage ? _pick.Chosen : null, _brief));
        _toBag.SetWords(UiText.StorageMoveOut(toBag ? _pick.Chosen : null, _brief));
        _toStorage.Kind = toStorage ? ButtonKind.Primary : ButtonKind.Secondary;
        _toBag.Kind = toBag ? ButtonKind.Primary : ButtonKind.Secondary;
        _toStorage.SetOff(!toStorage);
        _toBag.SetOff(!toBag);
        // With one grid at a time only the button of the side that shows has a place.
        // Between the grids of a short screen, once an item is picked, only the button of its side has room under the stepper.
        var tight = _both && _metrics.Short && picked is not null;
        _toStorage.Visible = tight ? _pick.Side == StorageSide.Bag : _both || _showBag;
        _toBag.Visible = tight ? _pick.Side == StorageSide.Storage : _both || !_showBag;
        var reason = _pick.Side == StorageSide.Bag && !mayPut ? UiText.StorageRankNeeded(GuildPermissions.StorageDeposit)
            : _pick.Side == StorageSide.Storage && !mayTake ? UiText.StorageRankNeeded(GuildPermissions.StorageItems)
            : string.Empty;
        _reason.Visible = reason.Length > 0;
        if (reason.Length > 0) SetText(_reason, reason);
        var notice = _samples ? _sampleNotice ?? string.Empty : _source.Notice ?? string.Empty;
        _refusal.Visible = notice.Length > 0;
        if (notice.Length > 0) _refusal.Text = notice;
        _hint.Visible = picked is null && notice.Length == 0;
        SetText(_hint, _both ? UiText.StorageMoveHint : UiText.StorageMoveHintOneSide);

        // The coins row.
        SetText(_stored, UiText.StorageCoinsStored(storage?.Currency ?? 0, currencyName, _brief));
        SetText(_inBag, UiText.StorageCoinsCarried(bag.Currency, currencyName, _brief));
        _putCoins.SetWords(UiText.StoragePutIn(_brief));
        _takeCoins.SetWords(UiText.StorageTakeOut(_brief));
        _putCoins.Visible = mayPut;
        _takeCoins.Visible = May(GuildPermissions.StorageCurrency);
        _amount.Visible = _putCoins.Visible || _takeCoins.Visible;
        FitLow();
    }

    private void DrawLog(IReadOnlyList<GuildStorageLogRecord> log, string currencyName)
    {
        while (_logLines.Count < log.Count)
        {
            var line = Kit.Kit.Text(KitStyle.Body, wrap: true);
            _logList.AddChild(line);
            _logLines.Add(line);
        }
        for (var i = 0; i < _logLines.Count; i++)
        {
            _logLines[i].Visible = i < log.Count;
            if (i < log.Count)
                SetText(_logLines[i], _samples ? UiText.LongestGuildStorageLogLine
                    : UiText.GuildStorageLogLine(log[i].At, log[i].Name, log[i].Move, log[i].Item is { } item ? NameOf(item) : null, log[i].Quantity, currencyName, log[i].Currency));
        }
        _logEmpty.Visible = log.Count == 0;
    }

    private static void SetText(Label label, string text)
    {
        if (label.Text != text) label.Text = text;
    }

    // ---- presses ----

    private void OnTab(int index)
    {
        _tap();
        if (index < 0 || index >= BagTabs.All.Count) return;
        _tab = BagTabs.All[index];
        _pick.Clear();   // the picked item may not be listed any more: the move controls never show what the grids do not
        _serial++;
        Redraw();
    }

    private void OnCell(StorageSide side, int index)
    {
        _tap();
        if (_samples) return;
        var from = side == StorageSide.Storage ? _store : _carried;
        if (index >= from.Ids.Count) return;
        _pick.Pick(side, from.Ids[index], from.Cells[index].Count);
        Redraw();
    }

    /// <summary>Sends the move of the picked entry (an intent: the server decides) and lets go of it. <paramref name="from"/> is the side the button moves from.</summary>
    private void MovePicked(StorageSide from)
    {
        _tap();
        if (_samples || _pick.Side != from) return;
        var (toStorage, toBag) = StorageRules.Lit(_pick.Side, May(GuildPermissions.StorageDeposit), May(GuildPermissions.StorageItems));
        if (from == StorageSide.Bag && toStorage) _source.Deposit(_pick.Entry, _pick.Chosen);
        else if (from == StorageSide.Storage && toBag) _source.Withdraw(_pick.Entry, _pick.Chosen);
        else return;
        _pick.Clear();
        Redraw();
    }

    private void Coins(bool put)
    {
        if (StorageRules.Amount(_amount.Text) is { } amount && !_samples)
        {
            if (put) _source.DepositCurrency(amount);
            else _source.WithdrawCurrency(amount);
        }
        _amount.Clear();
        _amount.ReleaseFocus();
    }

    // ---- samples ----

    /// <summary>
    /// T-1046: the window open in one of its sample states, filled with the longest words (both sides full, the largest currency). <paramref name="notice"/> is
    /// a refusal to show beside the buttons. Nothing is sent. <see cref="ClearSamples"/> ends it.
    /// </summary>
    public void ShowSample(StorageSampleState state, string longName, string? notice = null)
    {
        _samples = true;
        _sampleState = state;
        _sampleName = longName;
        _sampleNotice = notice ?? (state == StorageSampleState.Refused ? UiText.StorageRefused(StorageReasons.InventoryFull) : null);
        _frame.Visible = true;
        _tab = BagTab.All;
        _logView = state == StorageSampleState.Log && _source.HasLog;
        BuildSample(state);
        _showBag = _pick.Side == StorageSide.Bag;
        _amount.Text = long.MaxValue.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _serial++;
        Redraw();
    }

    /// <summary>Ends the samples and closes the window.</summary>
    public void ClearSamples()
    {
        _samples = false;
        _frame.Visible = false;
        _amount.Text = string.Empty;
        _logView = false;
        _showBag = false;
        _pick.Clear();
        _serial++;
    }

    private string? SampleIcon(int index) => _bundle is null || _bundle.ItemIds.Count == 0 ? null : _bundle.Item(_bundle.ItemIds[index % _bundle.ItemIds.Count])?.Icon;

    private void BuildSample(StorageSampleState state)
    {
        const string gear = "sample.gear", supply = "sample.supply", badge = "sample.badge", card = "sample.card", material = "sample.material";
        _sampleItems.Clear();
        _sampleItems[gear] = new ItemDisplay(gear, _sampleName, ItemKinds.Equip, SampleIcon(0), Array.Empty<string>(), null, null) { Refinable = true };
        _sampleItems[supply] = new ItemDisplay(supply, _sampleName, ItemKinds.Consumable, SampleIcon(1), Array.Empty<string>(), null, null);
        _sampleItems[badge] = new ItemDisplay(badge, _sampleName, ItemKinds.Material, SampleIcon(2), Array.Empty<string>(), null, null) { Tradeable = false };
        _sampleItems[material] = new ItemDisplay(material, _sampleName, ItemKinds.Material, SampleIcon(3), Array.Empty<string>(), null, null);
        _sampleItems[card] = new ItemDisplay(card, _sampleName, ItemKinds.Card, SampleIcon(4), Array.Empty<string>(), null, null);
        string What(int i) => (i % 4) switch { 0 => gear, 1 => supply, 2 => card, _ => material };
        InventoryEntryRecord Entry(long id, int i) => What(i) == gear ? new InventoryEntryRecord(id, gear, 1, null, null, i % 3 == 0 ? 10 : 0) : new InventoryEntryRecord(id, What(i), i % 2 == 1 ? 999 : 1);
        var stored = new List<InventoryEntryRecord>();
        if (state != StorageSampleState.Empty)
            for (var i = 0; i < SampleEntries; i++) stored.Add(Entry(1000 + i, i));
        var carried = new List<InventoryEntryRecord>();
        for (var i = 0; i < SampleEntries; i++) carried.Add(i % 10 == 9 ? new InventoryEntryRecord(i + 1, badge, 1) : Entry(i + 1, i));
        var move = new GuildStorageLogRecord(0, new string('W', Game.Shared.Accounts.CharacterNameRules.LongestAllowed), GuildStorageMoves.Withdraw, gear, 1, 99, 0);
        _sampleStorage = new GuildStorageMessage(SampleEntries, 1_000_000_000, stored, _source.HasLog ? Enumerable.Repeat(move, 50).ToList() : null);
        _sampleBag.Reset();
        _sampleBag.Apply(new InventoryMessage(1, SampleEntries, 1_870, 4_046, WeightStates.Normal, carried, 999_999_999));
        _pick.Clear();
        switch (state)
        {
            case StorageSampleState.Moving:
                _pick.Pick(StorageSide.Bag, 2, 999);   // a stack of the bag, all of it on its way in
                break;
            case StorageSampleState.Refused:
            case StorageSampleState.Greyed:
                _pick.Pick(StorageSide.Storage, 1001, 999);
                break;
        }
    }
}
