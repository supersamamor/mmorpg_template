using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Items;
using Game.Client.Core.Ui.Kit;
using Game.Client.Scene.Kit;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Godot;

namespace Game.Client.Scene;

/// <summary>The sample states of the bag the layout check and the pictures show (T-1046), each with the longest words.</summary>
public enum BagSampleState
{
    /// <summary>A carried piece of gear picked: the comparison, the refine pips, the card slots, "Refined by" and the upgrade line.</summary>
    Gear,

    /// <summary>A stack of a supply picked: Use and Drop.</summary>
    Supply,

    /// <summary>A worn slot picked: Take off.</summary>
    Worn,

    /// <summary>An item that cannot be traded, with its tag and sentence.</summary>
    NoTrade,

    /// <summary>Nothing carried: the help sentence, and the footer stays.</summary>
    Empty,

    /// <summary>A hundred entries with every mark, and the weight at its limit.</summary>
    FullHeavy,

    /// <summary>The Worn page (where the screen has no room for three columns) with a worn slot picked.</summary>
    WornPage,

    /// <summary>The longest refine offer, waiting for its confirmation.</summary>
    Offer,

    /// <summary>A card picked and the equipment it fits listed.</summary>
    CardTargets,

    /// <summary>Drop asking once for a refined piece.</summary>
    DropAsk,
}

/// <summary>
/// The bag (T-401, rebuilt on the component kit in T-1046 after design D-1045; ARCHITECTURE §7.4 "Bag"): a <see cref="PanelFrame"/> with Outfits and the risk
/// mode's button; the doll (<see cref="EquipmentDoll"/>: the worn slots around a still of the character); the kind tabs and the carried entries as a painted
/// grid (<see cref="KitGrid"/>) over a footer with the entry count, the weight bar and the money; and the item sheet (<see cref="DetailSheet"/>) with what the
/// bundle and the entry say about the picked item and its actions. Where three columns have no room (a short screen, a large UI scale) the doll is a page of
/// its own behind a switch in the title bar, and where two have none the sheet lies over the page with Back. It only sends intents through
/// <see cref="ClientSession"/>; the server's <c>inventory_changed</c> redraws it. It redraws only when the inventory's <c>Version</c>, the open service, the
/// character's line or the layout changed, and does nothing while closed.
/// </summary>
public sealed class InventoryPanel
{
    private const double LowScreenDp = 600;   // a safe area lower than this, in dp at the UI scale: the sheet's header scrolls with its middle
    private const int SampleFull = 100;

    /// <summary>What the sheet shows under its header: the item's facts and actions, a card's targets, or an offer to confirm.</summary>
    private enum Mode
    {
        Actions,
        CardTargets,
        RefineOffer,
        UseOffer,
    }

    private readonly ClientSession _session;
    private readonly DisplayBundle _bundle;
    private readonly List<Control> _interactive;
    private readonly Action _tap;
    private readonly PanelFrame _frame = new(UiText.Bag, UiKeys.Glyphs.Bag) { Visible = false };
    private readonly KitButton _page = new(UiText.BagPageItems, ButtonKind.Secondary, ButtonSize.Small, UiKeys.Glyphs.Shield) { Visible = false };
    private readonly KitButton _outfits = new(UiText.WardrobeButton, ButtonKind.Secondary, ButtonSize.Small);   // words alone: a glyph on every button is a draw call each (§9)
    private readonly KitButton _risk = new(UiText.RiskButton, ButtonKind.Secondary, ButtonSize.Small) { Visible = false };   // T-1023: only in a game with a risk mode
    private readonly HBoxContainer _columns = Kit.Kit.Row();
    private readonly Well _dollWell = new();
    private readonly VBoxContainer _dollBox = Kit.Kit.Column();
    private readonly ScrollContainer _dollScroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
    private readonly EquipmentDoll _doll = new();
    private readonly HFlowContainer _dollButtons = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly VBoxContainer _right = Kit.Kit.Column();
    private readonly VBoxContainer _top = Kit.Kit.Column();
    private readonly KitTabBar _tabs = new();
    private readonly KitChipBar _chips = new();
    private readonly HBoxContainer _pair = Kit.Kit.Row();
    private readonly Well _gridWell = new();
    private readonly VBoxContainer _gridBox = Kit.Kit.Column();
    private readonly ScrollContainer _scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
    private readonly VBoxContainer _gridHold = Kit.Kit.Column();
    private readonly KitGrid _grid = new(false);
    private readonly VBoxContainer _empty = Kit.Kit.Column();
    private readonly Label _emptyTitle = Kit.Kit.Text(KitStyle.Heading, UiText.BagEmptyTitle, wrap: true);
    private readonly Label _emptyHelp = Kit.Kit.Text(KitStyle.Body, UiText.BagEmptyHelp, wrap: true);
    private readonly BagFooter _footer = new();
    private readonly DetailSheet _sheet = new();
    private readonly HFlowContainer _marks = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _refineLine = Kit.Kit.Text(KitStyle.BodyBold);
    private readonly Pips _pips = new() { SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
    private readonly Stamp _crafter = new(string.Empty, UiTokens.Ink);   // T-1022: "Refined by ..."
    private readonly Tag _noTrade = new(UiText.CannotBeTraded, TagKind.Dark);
    private readonly KitCompareView _compare = new();
    private readonly Label _cards = Kit.Kit.Text(KitStyle.Body, wrap: true);
    private readonly Label _noTradeHelp = Kit.Kit.Text(KitStyle.Caption, UiText.CannotBeTradedHelp, wrap: true);
    private readonly Label _offer = Kit.Kit.Text(KitStyle.Body, wrap: true);   // a card's targets heading, the refine offer or the question before a reset item
    private readonly VBoxContainer _choices = Kit.Kit.Column();
    private readonly HFlowContainer _actions = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly KitButton _use = new(UiText.Use, ButtonKind.Primary);
    private readonly KitButton _equip = new(UiText.Equip, ButtonKind.Primary);
    private readonly KitButton _unequip = new(UiText.Unequip, ButtonKind.Primary);
    private readonly KitButton _insertCard = new(UiText.InsertCard, ButtonKind.Primary);
    private readonly KitButton _refine = new(UiText.Upgrade, ButtonKind.Secondary);
    private readonly KitButton _drop = new(UiText.Drop, ButtonKind.Danger, ButtonSize.Normal, UiKeys.Glyphs.Trash);
    private readonly KitButton _confirm = new(UiText.ConfirmRefine, ButtonKind.Primary);
    private readonly KitButton _cancel = new(UiText.Cancel, ButtonKind.Secondary);
    private readonly KitButton _back = new(UiText.BackToList, ButtonKind.Secondary, ButtonSize.Icon, UiKeys.Glyphs.Left) { Visible = false };
    private readonly Label _upgradeHint = Kit.Kit.Text(KitStyle.Caption, UiText.UpgradeHint, wrap: true);
    private readonly ConfirmSheet _dropConfirm = new();
    private readonly List<KitButton> _choiceButtons = new();
    private readonly List<long> _choiceIds = new();
    private readonly List<ItemCellView> _cellViews = new();
    private readonly List<long> _ids = new();
    private readonly List<DollSlotView> _dollViews = new();
    private readonly List<string> _slotNames = new();
    private readonly int[] _counts = new int[BagTabs.All.Count];
    private readonly List<string> _tabWords = new();
    private readonly List<string> _chipWords = new();
    private readonly List<KitComparison> _lines = new();
    private readonly List<ItemCompareLine> _statLines = new();
    private readonly List<string> _cardLines = new();
    private readonly List<string> _cardNames = new();
    private readonly List<string> _jobNames = new();
    private readonly ItemComparison _comparison = new();
    private readonly InventoryView _sampleBag = new();
    private readonly Dictionary<string, ItemDisplay> _sampleItems = new(StringComparer.Ordinal);
    private KitMetrics _metrics = KitMetrics.Default;
    private BagTab _tab = BagTab.All;
    private Mode _mode = Mode.Actions;
    private int _columnCount = 3;
    private bool _compact, _arranged, _wornPage, _picked;
    private float _topRoom = float.MaxValue;
    private int _serial;
    private int _shownSerial = -1, _shownVersion = -1, _riskVersion = -1, _shownLevel = -1;
    private string? _shownService, _shownJob;
    private string _shownName = string.Empty;
    private Texture2D? _shownPicture;
    private long? _shownSelection;
    private bool _samples;
    private BagSampleState _sampleState;
    private string _sampleName = string.Empty;

    /// <summary>Builds the panel (closed) under <paramref name="parent"/>; every button it makes goes into <paramref name="interactive"/>.</summary>
    public InventoryPanel(Control parent, ClientSession session, DisplayBundle bundle, List<Control> interactive, Action tap)
    {
        _session = session;
        _bundle = bundle;
        _interactive = interactive;
        _tap = tap;
        parent.AddChild(_frame);
        _frame.HeaderSlot.AddChild(_page);
        _frame.HeaderSlot.AddChild(_outfits);
        _frame.HeaderSlot.AddChild(_risk);
        _frame.Body.AddChild(_columns);

        // The doll.
        _dollWell.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _columns.AddChild(_dollWell);
        _dollWell.AddChild(_dollBox);
        _dollBox.AddChild(_dollScroll);
        _dollScroll.AddChild(_doll);
        _dollBox.AddChild(_dollButtons);
        _doll.Pressed += OnSlot;
        _doll.FollowScroll(_dollScroll);

        // The tabs, the grid and its footer.
        _right.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _columns.AddChild(_right);
        _top.AddChild(_tabs);
        _top.AddChild(_chips);
        _right.AddChild(_top);
        _pair.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        _right.AddChild(_pair);
        _gridWell.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _sheet.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _pair.AddChild(_gridWell);
        _pair.AddChild(_sheet);
        _gridWell.AddChild(_gridBox);
        _gridBox.AddChild(_scroll);
        _gridHold.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _scroll.AddChild(_gridHold);
        _gridHold.AddChild(_grid);
        _empty.AddChild(_emptyTitle);
        _empty.AddChild(_emptyHelp);
        _gridHold.AddChild(_empty);
        _grid.FollowScroll(_scroll);
        _grid.Pressed += OnItem;
        _gridBox.AddChild(_footer);

        // The sheet: the offer and a card's targets first, then the marks, the stat lines, the card slots, the description and the cannot-trade sentence.
        _marks.AddChild(_refineLine);
        _marks.AddChild(_pips);
        _marks.AddChild(_noTrade);
        // The stamp is a line of its own: the longest name wraps under "Refined by" on a narrow sheet.
        _crafter.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _crafter.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        _crafter.RotationDegrees = -1;
        var order = new Control[] { _offer, _choices, _marks, _crafter, _compare, _cards };
        for (var i = 0; i < order.Length; i++)
        {
            _sheet.Middle.AddChild(order[i]);
            _sheet.Middle.MoveChild(order[i], i);
        }
        _sheet.Middle.AddChild(_noTradeHelp);
        _sheet.Actions.Visible = false;   // the actions wrap to more rows on a narrow sheet: a flow of their own
        _sheet.Pinned.AddChild(_actions);
        foreach (var button in ActionButtons) _actions.AddChild(button);
        _actions.AddChild(_back);
        _frame.AddChild(_dropConfirm);

        _frame.CloseRequested += () =>
        {
            _tap();
            if (_samples) ClearSamples();
            else SetOpen(false);
        };
        _page.Pressed += () =>
        {
            _tap();
            _wornPage = !_wornPage;
            if (!_samples) _session.Inventory.Select(null);
            _serial++;
            Refresh();
        };
        _outfits.Pressed += () =>
        {
            _tap();
            if (_samples) return;
            SetOpen(false);
            ShowWardrobe?.Invoke();
        };
        _risk.Pressed += () =>
        {
            _tap();
            if (_samples) return;
            SetOpen(false);
            ShowRisk?.Invoke();
        };
        _tabs.Chosen += OnTab;
        _chips.Chosen += OnTab;
        _use.Pressed += OnUse;
        _equip.Pressed += () => Act(entry => _session.EquipItem(entry.Id));
        _unequip.Pressed += () => Act(entry => _session.UnequipSlot(entry.Slot!));
        _drop.Pressed += OnDrop;
        _insertCard.Pressed += () => SetMode(Mode.CardTargets);
        _refine.Pressed += () => SetMode(Mode.RefineOffer);
        _cancel.Pressed += () => SetMode(Mode.Actions);
        _confirm.Pressed += OnConfirm;
        _back.Pressed += () =>
        {
            _tap();
            if (_samples) return;
            _session.Inventory.Select(null);
            Refresh();
        };
        _dropConfirm.Confirmed += () => Act(entry => _session.DropItem(entry.Id, entry.Quantity));   // the whole stack, as the bag has always dropped it
        _dropConfirm.Cancelled += _tap;
        foreach (var control in new Control[]
                 {
                     _frame.Surface, _frame.CloseButton, _page, _outfits, _risk, _scroll, _dollScroll, _sheet.Scroll, _back, _dropConfirm, _dropConfirm.Sheet, _dropConfirm.Buttons.Safe,
                     _dropConfirm.Buttons.Action,
                 })
            interactive.Add(control);
        foreach (var button in ActionButtons) interactive.Add(button);
    }

    private KitButton[] ActionButtons => new[] { _use, _equip, _unequip, _insertCard, _refine, _drop, _confirm, _cancel };

    /// <summary>Kept for the HUD: the panel's icons come from the theme through the kit's icon control.</summary>
    public Func<string, Texture2D?>? IconLoader { get; set; }

    /// <summary>The still of the player's own character the ID card shows (the HUD gives it): the doll paints the same texture, so the bag costs no render of its own.</summary>
    public Func<Texture2D?>? Portrait { get; set; }

    /// <summary>True while the panel is open.</summary>
    public bool Open => _frame.Visible;

    /// <summary>The equipment slots' touch targets, by "Equipment slots" term (for the scripted run). They draw nothing: <see cref="SlotText"/> says what a slot shows.</summary>
    public IReadOnlyDictionary<string, Button> SlotButtons
    {
        get
        {
            var map = new Dictionary<string, Button>(StringComparer.Ordinal);
            for (var i = 0; i < _dollViews.Count && i < _doll.Buttons.Count; i++) map[_dollViews[i].Slot] = _doll.Buttons[i];
            return map;
        }
    }

    /// <summary>What a slot shows in words: its name and the worn item with its refine level and cards, or that it is empty (for the scripted run).</summary>
    public string SlotText(string slot) => UiText.SlotButton(slot, Bag.InSlot(slot) is { } worn ? Line(worn) : null);

    /// <summary>The carried entries' touch targets now shown, with the entry each one stands for (for the scripted run).</summary>
    public IReadOnlyList<(Button Button, long Entry)> ItemButtons
    {
        get
        {
            var list = new List<(Button, long)>();
            if (!_grid.Visible) return list;
            for (var i = 0; i < _ids.Count && i < _grid.Count; i++) list.Add((_grid.Buttons[i], _ids[i]));
            return list;
        }
    }

    /// <summary>The action buttons (for the scripted run).</summary>
    public (Button Use, Button Equip, Button Unequip, Button Drop) Actions => (_use, _equip, _unequip, _drop);

    /// <summary>The card and refine buttons: Set card, Upgrade, the confirmation and Cancel (for the scripted run).</summary>
    public (Button InsertCard, Button Refine, Button Confirm, Button Cancel) CardAndRefine => (_insertCard, _refine, _confirm, _cancel);

    /// <summary>The equipment a selected card is offered for, with the entry each button stands for (for the scripted run).</summary>
    public IReadOnlyList<(Button Button, long Entry)> CardTargetButtons
    {
        get
        {
            var list = new List<(Button, long)>();
            for (var i = 0; i < _choiceIds.Count; i++) list.Add((_choiceButtons[i], _choiceIds[i]));
            return list;
        }
    }

    /// <summary>The sheet's name (or the hint while nothing is picked) and, while choosing, the card heading or the offer (for the scripted run).</summary>
    public string HintText => (_picked ? _sheet.NameLabel.Text : _sheet.TextLabel.Text) + (_offer.Visible ? " | " + _offer.Text : string.Empty);

    /// <summary>T-1022: the crafter's stamp of the selected item ("Refined by ..."), or an empty string when it shows none.</summary>
    public string CrafterText => _picked && !string.IsNullOrEmpty(Bag.SelectedEntry?.Crafter) ? _crafter.Text : string.Empty;

    /// <summary>The sheet as words: the name, the line under it, the refine line, the stat lines, the card slots (for the scripted run).</summary>
    public string SheetText =>
        _sheet.NameLabel.Text + " | " + (_refineLine.Visible ? _refineLine.Text : string.Empty) + " | " + string.Join("; ", _lines.Select(l => l.Label + " " + l.Value + " " + l.Words)) + " | "
        + (_cards.Visible ? _cards.Text : string.Empty);

    /// <summary>The footer as words: the count, the weight, the weight state (for the scripted run).</summary>
    public string FooterText => _footer.Words;

    /// <summary>The kind tabs' touch targets, in <see cref="BagTabs.All"/>'s order: the tabs, or the chips where the tabs have no room (for the scripted run).</summary>
    public IReadOnlyList<Button> TabButtons => _chips.Visible ? _chips.Buttons : _tabs.Tabs;

    /// <summary>The title bar's switch between the Items and the Worn page; hidden where the doll has a column of its own.</summary>
    public Button PageButton => _page;

    /// <summary>The drop confirmation (for the scripted run).</summary>
    public ConfirmSheet DropConfirm => _dropConfirm;

    /// <summary>Where the panel is on screen now (for the scripted run's layout line).</summary>
    public string Layout =>
        $"panel {_frame.GetGlobalRect()}, {_columnCount} column(s), grid {_scroll.GetGlobalRect()} ({_grid.Layout.Columns} across), doll {(_doll.Around ? "around the character" : "a grid")}, sheet {_sheet.GetGlobalRect()}";

    /// <summary>Raised by the Outfits button, after the panel closed: the HUD opens the wardrobe (T-708).</summary>
    public Action? ShowWardrobe { get; set; }

    /// <summary>Raised by the risk mode button, after the panel closed: the HUD opens the risk panel (T-1023).</summary>
    public Action? ShowRisk { get; set; }

    /// <summary>The risk mode button (T-1023): shown once the server has named a mode, and wearing its name when there is only one.</summary>
    public Button RiskButton => _risk;

    /// <summary>The Outfits button (for the scripted run).</summary>
    public Button OutfitsButton => _outfits;

    /// <summary>The close button (for the scripted run).</summary>
    public Button CloseButton => _frame.CloseButton;

    private InventoryView Bag => _samples ? _sampleBag : _session.Inventory;

    private ItemDisplay? Item(string id) => _samples ? (_sampleItems.TryGetValue(id, out var item) ? item : null) : _bundle.Item(id);

    private string NameOf(string id) => _samples ? Item(id)?.Name ?? _sampleName : _bundle.NameOf(id);

    /// <summary>Opens or closes the panel; opening clears the selection and shows every kind on the Items page.</summary>
    public void SetOpen(bool open)
    {
        if (open == _frame.Visible) return;
        _frame.Visible = open;
        if (open)
        {
            _session.Inventory.Select(null);
            _tab = BagTab.All;
            _wornPage = false;
        }
        _dropConfirm.Close();
        _mode = Mode.Actions;
        _serial++;
        Refresh();
    }

    /// <summary>Lays the panel out for a screen and UI scale (called on every layout of the HUD).</summary>
    public void ApplyMetrics(KitMetrics metrics)
    {
        _metrics = metrics;
        var unit = metrics.Px(1);
        var (_, _, widthDp, _) = KitRules.PanelRect(metrics.SafeWidth / unit, metrics.SafeHeight / unit, metrics.Short);
        var body = widthDp - 2 * UiSizes.PanelPadding.For(metrics.Short) - 6;
        var columns = BagRules.Columns(body, metrics.Short);
        var compact = metrics.Short || columns < 2 || metrics.SafeHeight / unit < LowScreenDp;
        if (!_arranged || compact != _compact || columns != _columnCount) Arrange(columns, compact);
        int Px(double dp) => Mathf.RoundToInt((float)metrics.Px(dp));
        var gap = Px(UiSizes.PanelGap.For(metrics.Short));
        _columns.AddThemeConstantOverride("separation", gap);
        _pair.AddThemeConstantOverride("separation", gap);
        _right.AddThemeConstantOverride("separation", Px(metrics.Short ? 2 : 8));   // a short screen at the largest scale has no height to give away
        _gridBox.AddThemeConstantOverride("separation", Px(metrics.Short ? 2 : 4));
        _dollBox.AddThemeConstantOverride("separation", Px(4));
        _empty.AddThemeConstantOverride("separation", Px(6));
        _choices.AddThemeConstantOverride("separation", Px(4));
        foreach (var flow in new[] { _marks, _actions, _dollButtons })
        {
            flow.AddThemeConstantOverride("h_separation", Px(8));
            flow.AddThemeConstantOverride("v_separation", Px(4));
        }
        // Three columns: the doll, then the grid a little wider than the sheet. Two: the page and the sheet.
        _dollWell.SizeFlagsStretchRatio = columns == 3 ? 1f : 1.3f;
        _right.SizeFlagsStretchRatio = columns == 3 ? 2.5f : 1f;
        _gridWell.SizeFlagsStretchRatio = 1.3f;
        // The tabs have the width of the grid and the sheet together; where five tabs with their counts do not fit, chips that wrap take their place.
        var bodyPx = (float)(body * unit);
        _topRoom = columns == 3 ? (bodyPx - gap) * 2.5f / 3.5f - Px(8) : bodyPx - Px(4);
        UiSkin.ApplyScale(_frame, metrics);
        foreach (var control in new Control[] { _upgradeHint, _outfits, _risk }) UiSkin.ApplyScale(control, metrics);   // they may be outside the tree while they move
        _frame.Fit(metrics, Vector2.Zero);
        _serial++;
    }

    /// <summary>Puts the parts where this screen has them: Outfits and the risk mode in the title bar (three columns) or on the Worn page, the upgrade line pinned or in the scrolling middle.</summary>
    private void Arrange(int columns, bool compact)
    {
        _arranged = true;
        _columnCount = columns;
        _compact = compact;
        _sheet.HeaderScrolls = compact;
        Move(_upgradeHint, compact ? _sheet.Middle : _sheet.Pinned);
        var home = columns == 3 ? (Node)_frame.HeaderSlot : _dollButtons;
        Move(_outfits, home);
        Move(_risk, home);
        _page.Visible = columns < 3;
        if (columns == 3) _wornPage = false;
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

    /// <summary>What does not fit in the painted parts (the rest of the panel is checked with every other control): words cut, a cell under the touch minimum.</summary>
    public void FindProblems(List<string> into)
    {
        if (!_frame.Visible) return;
        _grid.FindProblems(into, "the bag's grid");
        _doll.FindProblems(into, "the bag's doll");
        _footer.FindProblems(into, "the bag's footer");
        _chips.FindProblems(into, "the bag's kind chips");
        _compare.FindProblems(into, "the bag's stat lines");
    }

    /// <summary>Redraws from the inventory when it changed. Nothing while closed; allocates only when something changed.</summary>
    public void Refresh()
    {
        if (!_frame.Visible) return;
        var bag = Bag;
        string? service;
        string name, job;
        int level;
        if (_samples)
        {
            service = _sampleState == BagSampleState.Offer ? ServiceIds.Refine : null;
            (name, job, level) = (_sampleName, _sampleName, 99);
        }
        else
        {
            if (_riskVersion != _session.Risk.Version)
            {
                _riskVersion = _session.Risk.Version;
                var modes = _session.Risk.Modes;
                _risk.Visible = modes.Count > 0;
                _risk.SetWords(modes.Count == 1 ? modes[0].Name : UiText.RiskButton);
            }
            service = _session.Dialogue.Service;
            name = _session.OwnName;
            job = _bundle.Job(_session.Skills.JobId)?.Name ?? string.Empty;
            level = _session.World.Exp?.BaseLevel ?? 1;
        }
        var picture = Portrait?.Invoke();
        if (level != _shownLevel || !ReferenceEquals(name, _shownName) || !ReferenceEquals(job, _shownJob) || !ReferenceEquals(picture, _shownPicture)) _serial++;
        if (_shownVersion == bag.Version && _shownSerial == _serial && ReferenceEquals(service, _shownService)) return;
        _shownVersion = bag.Version;
        _shownSerial = _serial;
        _shownService = service;
        _shownLevel = level;
        _shownName = name;
        _shownJob = job;
        _shownPicture = picture;
        Draw(bag, service, name, job, level, picture);
    }

    private void Draw(InventoryView bag, string? service, string name, string job, int level, Texture2D? picture)
    {
        var selected = bag.SelectedEntry;
        if (selected is null || _shownSelection != selected.Id) _mode = Mode.Actions;   // a new selection starts with its actions
        if (_samples && selected is not null)
            _mode = _sampleState switch { BagSampleState.Offer => Mode.RefineOffer, BagSampleState.CardTargets => Mode.CardTargets, _ => Mode.Actions };
        _shownSelection = selected?.Id;
        _picked = selected is not null;

        // The kind tabs with their counts; chips without counts where the tabs have no room.
        BagTabs.Count(bag.Entries, Item, _counts);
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

        // The carried entries.
        BagCells.Fill(bag.Entries, Item, _tab, bag.Selected, _cellViews, _ids);
        var none = _cellViews.Count == 0;
        _grid.Visible = !none;
        _empty.Visible = none;
        if (none)
        {
            var all = _counts[(int)BagTab.All] == 0;
            SetText(_emptyTitle, all ? UiText.BagEmptyTitle : UiText.BagNothingOfKind);
            SetText(_emptyHelp, all ? UiText.BagEmptyHelp : UiText.BagNothingOfKindHelp);
        }
        else _grid.SetCells(_cellViews);

        // The footer.
        _footer.Set(UiText.BagCount(bag.Entries.Count, bag.Slots, BagRules.IsFull(bag.Entries.Count, bag.Slots)), bag.WeightFraction, BagRules.IsHeavy(bag.Load),
            UiText.OutOf(bag.Weight, bag.WeightLimit), UiText.LoadWords(bag.Load), bag.Currency);

        // The doll.
        var worn = BagDoll.Fill(bag, Item, _dollViews);
        _slotNames.Clear();
        foreach (var slot in _dollViews) _slotNames.Add(UiText.SlotName(slot.Slot));
        _doll.Set(_dollViews, _slotNames, UiText.BagWornHeading(worn, _dollViews.Count), name, UiText.DollIdentity(level, job), picture);
        _page.SetWords(_wornPage ? UiText.BagPageItems : UiText.BagPageWorn(worn, _dollViews.Count));
        _page.Glyph = _wornPage ? UiKeys.Glyphs.Bag : UiKeys.Glyphs.Shield;

        DrawSheet(bag, selected, service);
        Columns();
    }

    private static void SetText(Label label, string text)
    {
        if (label.Text != text) label.Text = text;
    }

    private void DrawSheet(InventoryView bag, InventoryEntryRecord? selected, string? service)
    {
        _choiceIds.Clear();
        if (selected is null)
        {
            _sheet.SetHeader(null, string.Empty);
            _sheet.SetText(UiText.PickAnItem);
            _lines.Clear();
            _compare.Set(null, _lines);
            foreach (var control in new Control[] { _marks, _crafter, _cards, _noTradeHelp, _offer, _choices, _upgradeHint }) control.Visible = false;
            foreach (var button in ActionButtons) button.Visible = false;
            return;
        }
        var item = Item(selected.Item);
        var choosing = _mode != Mode.Actions;
        var kindLine = item is null ? string.Empty : UiText.ItemKindLine(item.Kind, item.WeaponType, item.Slots.Count > 0 ? item.Slots[0] : null);
        if (selected.Slot is not null) kindLine = UiText.ItemWornLine(kindLine);
        else if (selected.Quantity > 1) kindLine = UiText.ItemCarried(kindLine, selected.Quantity);
        kindLine = UiText.ItemWeight(kindLine, item?.Weight ?? 0);
        _jobNames.Clear();
        if (item is not null)
            foreach (var job in item.Jobs) _jobNames.Add(NameOf(job));
        var limits = item is null ? string.Empty : UiText.ItemLimits(_jobNames, item.MinLevel);
        _sheet.SetHeader(item?.Icon, UiText.RefinedName(NameOf(selected.Item), selected.Refine), limits.Length > 0 ? kindLine + "\n" + limits : kindLine);

        // The marks: the refine level as words and pips, the crafter's stamp, the cannot-trade tag.
        var (showRefine, pipCount, pipsOn) = BagSheet.RefinePips(item, selected.Refine, _bundle.RefineMaxLevel);
        _refineLine.Visible = showRefine;
        _pips.Visible = showRefine && pipCount > 0;
        if (showRefine)
        {
            SetText(_refineLine, UiText.RefineOf(selected.Refine, pipCount));
            _pips.Set(pipCount, pipsOn);
        }
        _crafter.Visible = !choosing && !string.IsNullOrEmpty(selected.Crafter);
        if (_crafter.Visible) SetText(_crafter, UiText.RefinedBy(selected.Crafter!));
        var noTrade = item is { Tradeable: false };
        _noTrade.Visible = noTrade;
        _marks.Visible = !choosing && (showRefine || noTrade);
        _noTradeHelp.Visible = !choosing && noTrade;

        // The stat lines: compared with what is worn for a carried piece of gear, plain for a worn piece or a card.
        _lines.Clear();
        string? heading = null;
        if (!choosing && item is { Kind: ItemKinds.Equip } && selected.Slot is null)
        {
            ItemCompare.Compare(item, selected.Refine, bag, Item, _comparison);
            if (_comparison.Applies)
            {
                heading = UiText.ComparedWith(_comparison.Worn is { } other ? UiText.RefinedName(NameOf(other.Item), other.Refine) : null, _comparison.NamesSlot ? _comparison.Slot : null);
                foreach (var line in _comparison.Lines) _lines.Add(new KitComparison(line.Label, line.Value, line.Kind, line.Words));
            }
        }
        else if (!choosing && item is { Kind: ItemKinds.Equip or ItemKinds.Card })
        {
            BagSheet.StatLines(item, selected.Refine, _statLines);
            if (_statLines.Count > 0) heading = selected.Slot is not null ? UiText.WornNow : UiText.ItemGives;
            foreach (var line in _statLines) _lines.Add(new KitComparison(line.Label, line.Value, line.Kind, line.Words));
        }
        _compare.Set(heading, _lines);

        // The card slots.
        BagSheet.CardLines(selected, item, NameOf, _cardLines);
        _cards.Visible = !choosing && _cardLines.Count > 0;
        if (_cards.Visible)
        {
            var text = UiText.CardSlotsHeading(_cardLines.Count);
            for (var i = 0; i < _cardLines.Count; i++) text += "\n" + UiText.CardSlotLine(i, _cardLines[i]);
            SetText(_cards, text);
        }
        _sheet.SetText(choosing ? string.Empty : item?.Description ?? string.Empty);

        // The actions, by kind and whether it is worn (the server checks every one).
        var actions = BagRules.Actions(selected, item);
        _use.Visible = !choosing && BagRules.Has(actions, ItemActions.Use);
        _equip.Visible = !choosing && BagRules.Has(actions, ItemActions.Equip);
        _unequip.Visible = !choosing && BagRules.Has(actions, ItemActions.Unequip);
        _drop.Visible = !choosing && BagRules.Has(actions, ItemActions.Drop);
        _insertCard.Visible = !choosing && BagRules.Has(actions, ItemActions.InsertCard);
        var refinable = BagRules.Has(actions, ItemActions.Refine);
        _refine.Visible = !choosing && refinable;
        var lit = BagRules.UpgradeLit(service);
        _refine.Kind = lit ? ButtonKind.Primary : ButtonKind.Secondary;
        _upgradeHint.Visible = !choosing && refinable && !lit;
        _cancel.Visible = choosing;
        _confirm.Visible = false;
        _offer.Visible = choosing;
        _choices.Visible = _mode == Mode.CardTargets;
        if (_mode == Mode.CardTargets) DrawCardTargets(bag, selected);
        else if (_mode == Mode.RefineOffer) DrawRefineOffer(bag, selected, service);
        else if (_mode == Mode.UseOffer) DrawUseOffer(selected);
        _confirm.SetWords(_mode == Mode.UseOffer ? UiText.ConfirmUse : UiText.ConfirmRefine);
        for (var i = _choiceIds.Count; i < _choiceButtons.Count; i++) _choiceButtons[i].Visible = false;
    }

    /// <summary>A card's targets: the equipment it fits that has a free card slot, carried or worn. A tap on one sends <c>insert_card</c>.</summary>
    private void DrawCardTargets(InventoryView bag, InventoryEntryRecord card)
    {
        var targets = bag.CardTargets(Item(card.Item), Item);
        SetText(_offer, targets.Count > 0 ? UiText.PickEquipmentForCard : UiText.NothingFitsCard);
        for (var i = 0; i < targets.Count; i++)
        {
            var button = ChoiceButton(i);
            button.SetWords(UiText.CardTarget(Line(targets[i]), targets[i].Slot));
            button.Visible = true;
            _choiceIds.Add(targets[i].Id);
        }
    }

    /// <summary>The next refine step from the bundle (chance, material and what a failure does), and the button that sends <c>refine</c>.</summary>
    private void DrawRefineOffer(InventoryView bag, InventoryEntryRecord entry, string? service)
    {
        var name = Line(entry);
        if (_samples)
        {
            // The longest offer: every number at its widest, the hardest failure, and the line of a service the player's own skill opened.
            SetText(_offer, UiText.RefineOffer(name, 99, 100, _sampleName, 999, 999, RefineFailures.Break) + "\n" + UiText.RefineBySkill);
            _confirm.Visible = true;
            return;
        }
        if (_bundle.RefineStepTo(entry.Refine + 1) is not { } step)
        {
            SetText(_offer, UiText.RefineMaxed(name));
            return;
        }
        var offer = UiText.RefineOffer(name, step.Level, step.SuccessPercent, NameOf(step.Material), step.Quantity, bag.Carried(step.Material), step.Failure);
        // T-1022: the chance shown is the bundle's; a service the player's own skill opened adds its bonus on the server, so the offer says so.
        if (service == ServiceIds.Refine && _session.Dialogue.ServiceBySkill) offer += "\n" + UiText.RefineBySkill;
        SetText(_offer, offer);
        _confirm.Visible = true;
    }

    /// <summary>A reset item asks first (T-503): what it does, from the bundle's description, and the button that sends <c>use_item</c>.</summary>
    private void DrawUseOffer(InventoryEntryRecord entry)
    {
        SetText(_offer, UiText.UseOffer(NameOf(entry.Item), Item(entry.Item)?.Description));
        _confirm.Visible = true;
    }

    /// <summary>Which parts show: the page (the grid or the doll) and the sheet, by how many columns the screen has.</summary>
    private void Columns()
    {
        var three = _columnCount == 3;
        var sheet = _columnCount >= 2 || _picked;
        var page = _columnCount >= 2 || !_picked;
        _dollWell.Visible = three || (_wornPage && page);
        _gridWell.Visible = (three || !_wornPage) && page;
        _top.Visible = _gridWell.Visible;
        _sheet.Visible = sheet;
        _right.Visible = _gridWell.Visible || sheet;
        _back.Visible = _columnCount == 1 && _picked;
    }

    /// <summary>What an entry is called in a slot's words and a card's targets: name and stack count, and for equipment its refine level and card slots.</summary>
    private string Line(InventoryEntryRecord entry)
    {
        var item = Item(entry.Item);
        var name = NameOf(entry.Item);
        if (item?.Kind != ItemKinds.Equip) return UiText.ItemCount(name, entry.Quantity);
        _cardNames.Clear();
        for (var i = 0; i < entry.CardCount; i++) _cardNames.Add(NameOf(entry.Cards![i]));
        return UiText.EquipmentLine(name, entry.Refine, _cardNames, item.CardSlots);
    }

    private KitButton ChoiceButton(int index)
    {
        while (_choiceButtons.Count <= index)
        {
            var button = new KitButton(string.Empty, ButtonKind.Secondary) { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            var at = _choiceButtons.Count;
            button.Pressed += () => OnChoice(at);
            _choiceButtons.Add(button);
            _choices.AddChild(button);
            _interactive.Add(button);
            UiSkin.ApplyScale(button, _metrics);
        }
        return _choiceButtons[index];
    }

    // ---- presses ----

    private void OnTab(int index)
    {
        _tap();
        if (index < 0 || index >= BagTabs.All.Count) return;
        _tab = BagTabs.All[index];
        // A picked carried item the tab no longer lists is put down: the sheet never shows what the grid does not.
        var bag = Bag;
        if (!_samples && bag.SelectedEntry is { Slot: null } entry && !BagTabs.Shows(_tab, Item(entry.Item)?.Kind)) bag.Select(null);
        _serial++;
        Refresh();
    }

    private void OnItem(int index)
    {
        _tap();
        if (_samples || index >= _ids.Count) return;
        _session.Inventory.Select(_ids[index]);
        Refresh();
    }

    /// <summary>
    /// A tap on a worn slot selects what is worn there, like a carried item, so the sheet shows it with Take off and, for refinable gear, Upgrade (T-402). An
    /// empty slot does nothing.
    /// </summary>
    private void OnSlot(int index)
    {
        _tap();
        if (_samples || index >= _dollViews.Count || !_dollViews[index].Worn) return;
        _session.Inventory.Select(_dollViews[index].Entry);
        Refresh();
    }

    /// <summary>The Use button: an item that must be confirmed (a reset) shows its question first; any other is used at once.</summary>
    private void OnUse()
    {
        if (!_samples && _session.Inventory.SelectedEntry is { } entry && BagRules.UseAsks(_bundle.Item(entry.Item)))
        {
            SetMode(Mode.UseOffer);
            return;
        }
        Act(e => _session.UseItem(e.Id));
    }

    /// <summary>Drop: a stack or a refined piece asks once; one plain item is dropped at once.</summary>
    private void OnDrop()
    {
        if (!_samples && _session.Inventory.SelectedEntry is { } entry && BagRules.DropAsks(entry))
        {
            _tap();
            AskDrop(entry);
            return;
        }
        Act(e => _session.DropItem(e.Id, e.Quantity));
    }

    private void AskDrop(InventoryEntryRecord entry) =>
        _dropConfirm.Ask(UiText.DropAsk(UiText.RefinedName(NameOf(entry.Item), entry.Refine), entry.Quantity), UiText.DropConsequence, UiText.DropKeep, UiText.DropConfirm, UiKeys.Glyphs.Trash);

    private void OnConfirm()
    {
        _tap();
        if (_samples || _session.Inventory.SelectedEntry is not { } entry) return;
        if (_mode == Mode.UseOffer)
        {
            _session.UseItem(entry.Id);   // confirmed: the server checks the reset rules and keeps the item on a refusal
            _session.Inventory.Select(null);
            SetMode(Mode.Actions, tap: false);
            return;
        }
        _session.Refine(entry.Id);   // the server rolls; the selection stays, so the next step shows when the result is in
        SetMode(Mode.Actions, tap: false);
    }

    private void SetMode(Mode mode, bool tap = true)
    {
        if (tap) _tap();
        if (_samples) return;
        _mode = _session.Inventory.SelectedEntry is null ? Mode.Actions : mode;
        _serial++;
        Refresh();
    }

    /// <summary>A card target was tapped: socket the selected card there. The sheet goes back to the bag; the server's answer updates it.</summary>
    private void OnChoice(int index)
    {
        _tap();
        if (_samples || index >= _choiceIds.Count || _session.Inventory.SelectedEntry is not { } card) return;
        _session.InsertCard(_choiceIds[index], card.Id);
        _session.Inventory.Select(null);
        _mode = Mode.Actions;
        Refresh();
    }

    private void Act(Action<InventoryEntryRecord> send)
    {
        _tap();
        if (_samples || _session.Inventory.SelectedEntry is not { } entry) return;
        send(entry);
        _session.Inventory.Select(null);
        Refresh();
    }

    // ---- samples ----

    /// <summary>Fills the panel with the longest words it can show (a piece of gear picked) and opens it, so a layout check sees the worst case; <see cref="ClearSamples"/> ends it.</summary>
    public void ShowSamples(string longName) => ShowSample(BagSampleState.Gear, longName);

    /// <summary>T-1046: the panel open in one of its sample states, with the longest words. Nothing is sent. <see cref="ClearSamples"/> ends it.</summary>
    public void ShowSample(BagSampleState state, string longName)
    {
        _samples = true;
        _sampleState = state;
        _sampleName = longName;
        _frame.Visible = true;
        _tab = BagTab.All;
        _wornPage = state == BagSampleState.WornPage && _columnCount < 3;
        _risk.Visible = true;   // T-1023: the heading at its fullest
        _risk.SetWords(UiText.RiskButton);
        BuildSample(state);
        _dropConfirm.Close();
        if (state == BagSampleState.DropAsk && _sampleBag.SelectedEntry is { } entry) AskDrop(entry);
        _serial++;
        Refresh();
    }

    /// <summary>Ends the samples and closes the panel.</summary>
    public void ClearSamples()
    {
        _samples = false;
        _riskVersion = -1;
        _risk.Visible = false;
        _dropConfirm.Close();
        _frame.Visible = false;
        _wornPage = false;
        _mode = Mode.Actions;
        _serial++;
    }

    /// <summary>A real icon for the samples: the bundle's items in turn, so a picture of the sample costs what a real bag costs to draw.</summary>
    private string? SampleIcon(int index) => _bundle.ItemIds.Count == 0 ? null : _bundle.Item(_bundle.ItemIds[index % _bundle.ItemIds.Count])?.Icon;

    /// <summary>The sample inventory of a state: the same view model the live panel draws from, filled with the longest words.</summary>
    private void BuildSample(BagSampleState state)
    {
        const string gear = "sample.gear", supply = "sample.supply", badge = "sample.badge", card = "sample.card", material = "sample.material";
        var slots = EquipSlots.All.Ordered;
        var long1 = new[] { new ItemModifierLine("str", "flat", new long[] { 1 }), new ItemModifierLine("max_hp", "percent", new long[] { 5 }), new ItemModifierLine("def", "flat", new long[] { 2 }) };
        var long2 = new[] { new ItemModifierLine("max_hp", "percent", new long[] { 8, 9, 10 }), new ItemModifierLine("agi", "flat", new long[] { 3 }) };
        _sampleItems.Clear();
        _sampleItems[gear] = new ItemDisplay(gear, _sampleName, ItemKinds.Equip, SampleIcon(0), new[] { slots[0] }, WeaponTypes.Sword2h, null)
        {
            CardSlots = 2, Refinable = true, WeaponAttack = 36, Weight = 9999, MinLevel = 99, Jobs = new[] { "sample.job", "sample.job" }, Description = UiText.KitSample.DetailText, Modifiers = long1,
        };
        _sampleItems[supply] = new ItemDisplay(supply, _sampleName, ItemKinds.Consumable, SampleIcon(1), Array.Empty<string>(), null, null) { Weight = 5, Description = UiText.KitSample.DetailText };
        _sampleItems[badge] = new ItemDisplay(badge, _sampleName, ItemKinds.Material, SampleIcon(2), Array.Empty<string>(), null, null) { Tradeable = false, Weight = 1, Description = UiText.KitSample.DetailText };
        _sampleItems[material] = new ItemDisplay(material, _sampleName, ItemKinds.Material, SampleIcon(3), Array.Empty<string>(), null, null) { Weight = 1 };
        _sampleItems[card] = new ItemDisplay(card, _sampleName, ItemKinds.Card, SampleIcon(4), slots.ToArray(), null, null) { Weight = 1, Description = UiText.KitSample.DetailText, Modifiers = long1 };
        var entries = new List<InventoryEntryRecord>();
        long id = 1;
        long wornId = 0;
        var crafter = new string('W', Game.Shared.Accounts.CharacterNameRules.LongestAllowed);
        for (var i = 0; i < slots.Count; i++)
        {
            if (state != BagSampleState.FullHeavy && i is 5 or 9) continue;   // two slots empty: the dashed cells
            var wornItem = "sample.worn." + slots[i];
            _sampleItems[wornItem] = new ItemDisplay(wornItem, _sampleName, ItemKinds.Equip, SampleIcon(5 + i), new[] { slots[i] }, i == 0 ? WeaponTypes.Sword2h : null, null)
            {
                CardSlots = 2, Refinable = true, WeaponAttack = i == 0 ? 12 : 0, Weight = 100, Modifiers = long2, Description = UiText.KitSample.DetailText,
            };
            if (i == 0) wornId = id;
            entries.Add(new InventoryEntryRecord(id++, wornItem, 1, slots[i], i == 0 ? new[] { card } : null, i % 3 == 0 ? 10 : 0, i == 0 ? crafter : null));
        }
        long picked = 0;
        var carried = state switch { BagSampleState.Empty => 0, BagSampleState.FullHeavy => SampleFull - entries.Count, _ => 19 };
        for (var i = 0; i < carried; i++)
        {
            var what = (i % 5) switch { 0 => gear, 1 => supply, 2 => badge, 3 => card, _ => material };
            if (i < 5)
            {
                var wanted = state switch
                {
                    BagSampleState.Supply => supply, BagSampleState.NoTrade => badge, BagSampleState.CardTargets => card, BagSampleState.Worn or BagSampleState.WornPage => null, _ => gear,
                };
                if (what == wanted) picked = id;
            }
            entries.Add(what == gear
                ? new InventoryEntryRecord(id++, what, 1, null, new[] { card }, i == 0 ? 4 : i % 10, i == 0 ? crafter : null)
                : new InventoryEntryRecord(id++, what, i % 2 == 0 ? 999 : 1));
        }
        if (state is BagSampleState.Worn or BagSampleState.WornPage) picked = wornId;
        var heavy = state == BagSampleState.FullHeavy;
        _sampleBag.Reset();
        _sampleBag.Apply(new InventoryMessage(1, SampleFull, heavy ? 99_999 : 1_870, heavy ? 99_999 : 4_046, heavy ? WeightStates.Overweight : WeightStates.Normal, entries, 999_999_999));
        if (picked != 0) _sampleBag.Select(picked);
    }
}
