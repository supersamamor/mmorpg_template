using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Items;
using Game.Client.Core.Shop;
using Game.Client.Core.Ui.Kit;
using Game.Client.Scene.Kit;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Godot;

namespace Game.Client.Scene;

/// <summary>The sample states of the shop the layout check and the pictures show (T-1046), each with the longest words.</summary>
public enum ShopSampleState
{
    /// <summary>The Buy tab: 38 cards of the longest names, a piece of gear selected with its comparison, one price out of reach.</summary>
    Buy,

    /// <summary>The Sell tab with a full bag: every mark a cell has, and cells the shop does not take.</summary>
    SellFull,

    /// <summary>The Sell tab with nothing to sell.</summary>
    SellEmpty,

    /// <summary>Buy with a balance that does not cover the total.</summary>
    CannotAfford,

    /// <summary>Buy with a full bag.</summary>
    BagFull,

    /// <summary>Buy of something that may be too heavy, with the server's refusal beside the button.</summary>
    TooHeavy,
}

/// <summary>
/// The shop panel (T-603, rebuilt on the component kit in T-1046, ARCHITECTURE §7.4 "Shop", §6.8): a <see cref="PanelFrame"/> with the keeper's name and title
/// and the balance in the title bar; Buy and Sell tabs; on Buy the filter chips and the stock as cards, on Sell the carried bag as cells with what the shop
/// pays under each (both painted grids, <see cref="KitGrid"/>); and one sheet (<see cref="DetailSheet"/>) with the picked item, for gear its comparison with
/// what is worn (<see cref="ItemCompare"/>), the stepper, the total, what is left after, and the one Buy or Sell button. What the client can tell before the
/// press is said before it: a total the balance does not cover and a full bag turn Buy off with the reason; a purchase that may be too heavy is hinted and left
/// to the server; the server's own refusal shows beside the button. It opens when the server sends <c>shop</c> and closes when the dialogue or service ends.
/// It sends only <c>shop_buy</c> (item, quantity) and <c>shop_sell</c> (entry, quantity): never a price. The totals are a preview; the server prices every
/// trade. It redraws only when the shop's, the inventory's or the dialogue's version moves and does nothing while closed.
/// </summary>
public sealed class ShopPanel
{
    private const double LowScreenDp = 600;   // a safe area lower than this, in dp at the UI scale: only the button stays pinned under the sheet
    private const int SampleCards = 38;
    private const int SampleCells = 100;

    private readonly ClientSession _session;
    private readonly DisplayBundle _bundle;
    private readonly Action _tap;
    private readonly PanelFrame _frame = new(UiText.ShopTitle, UiKeys.Glyphs.Store) { Visible = false };
    private readonly Label _keeper = Kit.Kit.Text(KitStyle.Caption);
    private readonly CoinAmount _coin = new();
    private readonly VBoxContainer _body = Kit.Kit.Column();
    private readonly HFlowContainer _top = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly KitTabBar _tabs = new();
    private readonly KitChipBar _chips = new();
    private readonly List<string> _chipWords = new();
    private readonly KitCompareView _compare = new();
    private readonly HBoxContainer _columns = Kit.Kit.Row();
    private readonly Well _leftWell = new();
    private readonly VBoxContainer _left = Kit.Kit.Column();
    private readonly Label _sellCaption = Kit.Kit.Text(KitStyle.Caption, wrap: true);
    private readonly ScrollContainer _scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
    private readonly VBoxContainer _gridBox = Kit.Kit.Column();
    private readonly KitGrid _cards = new(true);
    private readonly KitGrid _cells = new(false);
    private readonly VBoxContainer _empty = Kit.Kit.Column();
    private readonly Label _emptyTitle = Kit.Kit.Text(KitStyle.Heading, UiText.ShopNothingTitle, wrap: true);
    private readonly Label _emptyHelp = Kit.Kit.Text(KitStyle.Body, wrap: true);
    private readonly DetailSheet _sheet = new();
    private readonly HBoxContainer _quantityRow = Kit.Kit.Row();
    private readonly Label _howMany = Kit.Kit.Text(KitStyle.Caption, UiText.HowMany);
    private readonly Stepper _stepper = new();
    private readonly Label _total = Kit.Kit.Text(KitStyle.Number, wrap: true);
    private readonly Label _have = Kit.Kit.Text(KitStyle.Caption, wrap: true);
    private readonly WarnLine _warn = new() { Visible = false };
    private readonly KitButton _action = new(UiText.ShopBuyButton, ButtonKind.Primary, ButtonSize.Normal, UiKeys.Glyphs.Coin);
    private readonly KitButton _back = new(UiText.BackToList, ButtonKind.Secondary, ButtonSize.Icon, UiKeys.Glyphs.Left) { Visible = false };
    private readonly List<ShopStockRecord> _stock = new();
    private readonly List<ShopCardView> _cardViews = new();
    private readonly List<ItemCellView> _cellViews = new();
    private readonly List<string?> _under = new();
    private readonly List<string?> _rowItems = new();
    private readonly List<long> _rowEntries = new();
    private readonly List<string> _rowTexts = new();
    private readonly List<KitComparison> _lines = new();
    private readonly List<string> _jobNames = new();
    private readonly ItemComparison _comparison = new();
    private readonly List<ItemCompareLine> _sampleLines = new();
    private readonly string[] _tabWords = { UiText.ShopBuyTab, UiText.ShopSellTab };
    private string _keeperId = string.Empty;
    private string _header = string.Empty;
    private KitMetrics _metrics = KitMetrics.Default;
    private bool _compact, _oneColumn, _arranged;
    private bool _picked;
    private bool _samples;
    private ShopSampleState _sampleState;
    private string _sampleName = string.Empty;
    private int _serial;
    private int _shownSerial = -1, _shownShop = -1, _shownBag = -1, _shownDialogue = -1;
    private long _bagRev = -1;

    /// <summary>Builds the panel (closed) under <paramref name="parent"/>; every button it makes goes into <paramref name="interactive"/>.</summary>
    public ShopPanel(Control parent, ClientSession session, DisplayBundle bundle, List<Control> interactive, Action tap)
    {
        _session = session;
        _bundle = bundle;
        _tap = tap;
        parent.AddChild(_frame);
        _frame.HeaderSlot.AddChild(_keeper);
        var purse = new PanelContainer { ThemeTypeVariation = KitStyle.Field, MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        UiSkin.OnPaper(purse);
        purse.AddChild(_coin);
        _frame.HeaderSlot.AddChild(purse);
        _frame.Body.AddChild(_body);

        _tabs.SetTabs(_tabWords);
        _top.AddChild(_tabs);
        _chips.SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;
        _chips.Chosen += index => OnFilter(ShopFilters.All[index]);
        _top.AddChild(_chips);
        _body.AddChild(_top);
        _columns.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        _body.AddChild(_columns);
        _leftWell.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _sheet.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _columns.AddChild(_leftWell);
        _columns.AddChild(_sheet);
        _leftWell.AddChild(_left);
        _left.AddChild(_sellCaption);
        _left.AddChild(_scroll);
        _gridBox.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _scroll.AddChild(_gridBox);
        _gridBox.AddChild(_cards);
        _gridBox.AddChild(_cells);
        _empty.AddChild(_emptyTitle);
        _empty.AddChild(_emptyHelp);
        _gridBox.AddChild(_empty);
        _cards.FollowScroll(_scroll);
        _cells.FollowScroll(_scroll);

        _sheet.Middle.AddChild(_compare);
        _howMany.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _quantityRow.AddChild(_howMany);
        _quantityRow.AddChild(_stepper);
        _action.AutowrapMode = TextServer.AutowrapMode.WordSmart;   // "Buy 99 · 99,999,999 pesos" wraps: never wider than the sheet
        _action.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;

        _frame.CloseRequested += () =>
        {
            _tap();
            if (_samples) ClearSamples();
            else _session.CloseDialogue();
        };
        _tabs.Chosen += index =>
        {
            _tap();
            if (!_samples) _session.Shop.SetTab(index == 0 ? ShopTab.Buy : ShopTab.Sell);
        };
        _cards.Pressed += OnRow;
        _cells.Pressed += OnRow;
        _stepper.Changed += value =>
        {
            _tap();
            if (!_samples) _session.Shop.SetQuantity(value, Limit());
        };
        _action.Pressed += OnAction;
        _back.Pressed += () =>
        {
            _tap();
            if (_samples) return;
            _session.Shop.SelectItem(null);
            _session.Shop.SelectEntry(null);
        };
        var (minus, plus, max) = _stepper.Buttons;
        foreach (var control in new Control[] { _frame.Surface, _frame.CloseButton, minus, plus, max, _action, _back, _scroll, _sheet.Scroll })
            interactive.Add(control);
    }

    /// <summary>Kept for the HUD: the panel's icons come from the theme through the kit's icon control.</summary>
    public Func<string, Texture2D?>? IconLoader { get; set; }

    /// <summary>True while the panel is open.</summary>
    public bool Open => _frame.Visible;

    /// <summary>
    /// The cards on the Buy tab (<c>Item</c>) or the cells on the Sell tab (<c>Entry</c>), each with its touch target and its words (the name, and the price or
    /// what the shop pays), for the scripted run.
    /// </summary>
    public IReadOnlyList<(Button Button, string? Item, long Entry, string Text)> Rows
    {
        get
        {
            var list = new List<(Button, string?, long, string)>();
            var grid = _cards.Visible ? _cards : _cells;
            if (!grid.Visible) return list;
            for (var i = 0; i < grid.Count && i < _rowItems.Count; i++) list.Add((grid.Buttons[i], _rowItems[i], _rowEntries[i], _rowTexts[i]));
            return list;
        }
    }

    /// <summary>The Buy and Sell tabs (for the scripted run).</summary>
    public (Button Buy, Button Sell) Tabs => (_tabs.Tabs[0], _tabs.Tabs[1]);

    /// <summary>The filter chips, in <see cref="ShopFilters.All"/>'s order (for the scripted run).</summary>
    public IReadOnlyList<Button> Chips => _chips.Buttons;

    /// <summary>The stepper's buttons (less, more, most) and the Buy / Sell button (for the scripted run).</summary>
    public (Button Less, Button More, Button Most, Button Action) Picker => (_stepper.Buttons.Minus, _stepper.Buttons.Plus, _stepper.Buttons.Max, _action);

    /// <summary>The close button (for the scripted run).</summary>
    public Button CloseButton => _frame.CloseButton;

    /// <summary>The line that says why Buy is off, hints, or repeats the server's refusal; empty while there is none (for the scripted run).</summary>
    public string Warning => _warn.Visible ? _warn.Text : string.Empty;

    /// <summary>The comparison lines shown, as "label value words" (for the scripted run).</summary>
    public IReadOnlyList<string> Comparison => _lines.Select(l => l.Label + " " + l.Value + " " + l.Words).ToList();

    /// <summary>The balance line, the keeper, the sheet's name and totals, the warning and the button's words, separated by " | " (for the scripted run).</summary>
    public string Text =>
        _header + " | " + _keeper.Text + " | " + _sheet.NameLabel.Text + " | " + _total.Text + " | " + _have.Text + " | " + Warning + " | " + _action.Text;

    /// <summary>Where the panel is on screen now (for the scripted run's layout line).</summary>
    public string Layout =>
        $"panel {_frame.GetGlobalRect()}, list {_scroll.GetGlobalRect()} ({(_cards.Visible ? _cards : _cells).Layout.Columns} columns), sheet {_sheet.GetGlobalRect()}{(_oneColumn ? " over the list" : string.Empty)}";

    /// <summary>Lays the panel out for a screen and UI scale (called on every layout of the HUD).</summary>
    public void ApplyMetrics(KitMetrics metrics)
    {
        _metrics = metrics;
        var unit = metrics.Px(1);
        var (_, _, widthDp, _) = KitRules.PanelRect(metrics.SafeWidth / unit, metrics.SafeHeight / unit, metrics.Short);
        var body = widthDp - 2 * UiSizes.PanelPadding.For(metrics.Short) - 6;
        var oneColumn = KitRules.Columns(body, 2) < 2;
        // Low as well as short: a desktop window at the largest scales has no height for a fixed header, the stepper, the totals and the button all pinned.
        var compact = metrics.Short || oneColumn || metrics.SafeHeight / unit < LowScreenDp;
        if (!_arranged || compact != _compact || oneColumn != _oneColumn) Arrange(compact, oneColumn);
        int Px(double dp) => Mathf.RoundToInt((float)metrics.Px(dp));
        _body.AddThemeConstantOverride("separation", Px(metrics.Short ? 4 : 8));
        _top.AddThemeConstantOverride("h_separation", Px(6));
        _top.AddThemeConstantOverride("v_separation", Px(4));
        _columns.AddThemeConstantOverride("separation", Px(UiSizes.PanelGap.For(metrics.Short)));
        _left.AddThemeConstantOverride("separation", Px(4));
        _gridBox.AddThemeConstantOverride("separation", Px(4));
        _empty.AddThemeConstantOverride("separation", Px(6));
        _quantityRow.AddThemeConstantOverride("separation", Px(8));
        _leftWell.SizeFlagsStretchRatio = metrics.Short ? 1.4f : 1.7f;
        _keeper.Visible = !metrics.Short;
        UiSkin.ApplyScale(_frame, metrics);
        foreach (var control in new Control[] { _quantityRow, _warn, _action, _back }) UiSkin.ApplyScale(control, metrics);   // they may be outside the tree while they move
        _frame.Fit(metrics, Vector2.Zero);
        _serial++;
    }

    /// <summary>Puts the stepper, the totals and the button where this screen has them: pinned under the sheet, or (a short screen) in its scrolling middle with only the button pinned.</summary>
    private void Arrange(bool compact, bool oneColumn)
    {
        _arranged = true;
        _compact = compact;
        _oneColumn = oneColumn;
        _sheet.HeaderScrolls = compact;
        _sheet.Middle.MoveChild(_compare, _sheet.Comparisons.GetIndex());
        var home = compact ? (Node)_sheet.Middle : _sheet.Pinned;
        foreach (var control in new Control[] { _quantityRow, _total, _have, _warn }) Move(control, home);
        if (compact)
        {
            Move(_back, _sheet.Actions);
            Move(_action, _sheet.Actions);
        }
        else
        {
            Move(_action, _sheet.Pinned);
            Move(_back, _sheet.Pinned);
        }
        _sheet.Actions.Visible = compact;
        _howMany.Visible = !compact;   // a short screen: the stepper alone, so the list keeps the width for two columns of cards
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

    /// <summary>What does not fit in the painted grids (the rest of the panel is checked with every other control): words cut, a cell under the touch minimum.</summary>
    public void FindProblems(List<string> into)
    {
        if (!_frame.Visible) return;
        _cards.FindProblems(into, "the shop's cards");
        _chips.FindProblems(into, "the shop's filter chips");
        _compare.FindProblems(into, "the shop's comparison");
        _cells.FindProblems(into, "the shop's sell grid");
    }

    /// <summary>Redraws from the shop, the inventory and the dialogue when one changed. Nothing while closed.</summary>
    public void Refresh()
    {
        if (_samples)
        {
            if (_shownSerial == _serial) return;
            _shownSerial = _serial;
            DrawSamples();
            return;
        }
        var shop = _session.Shop;
        var open = shop.Open && _session.Dialogue.Service == ServiceIds.Shop;
        if (open != _frame.Visible)
        {
            _frame.Visible = open;
            _serial++;
            if (!open) _keeperId = string.Empty;
        }
        if (!open) return;
        var bag = _session.Inventory;
        if (_session.Dialogue.Speaker.Length > 0) _keeperId = _session.Dialogue.Speaker;   // the dialogue closes while the shop stays: its speaker is kept
        if (bag.Rev != _bagRev)
        {
            _bagRev = bag.Rev;
            shop.ClearRefusal();   // a trade went through: the last refusal no longer applies
        }
        if (_shownSerial == _serial && _shownShop == shop.Version && _shownBag == bag.Version && _shownDialogue == _session.Dialogue.Version) return;
        // The quantity is held within what is possible first (the stack may have shrunk, the balance changed), so one redraw shows it.
        if (Picked(shop, bag)) shop.SetQuantity(shop.Quantity, Limit());
        _shownSerial = _serial;
        _shownShop = shop.Version;
        _shownBag = bag.Version;
        _shownDialogue = _session.Dialogue.Version;
        Draw(shop, bag);
    }

    private static bool Picked(ShopBook shop, InventoryView bag) =>
        shop.Tab == ShopTab.Buy ? shop.SelectedItem is not null : shop.SelectedEntry is { } id && bag.Find(id) is not null;

    private string KeeperName => _bundle.Npc(_keeperId)?.Name ?? string.Empty;

    private void Draw(ShopBook shop, InventoryView bag)
    {
        var currency = _bundle.CurrencyName;
        var balance = bag.Currency;
        var npc = _bundle.Npc(_keeperId);
        Head(npc is null ? string.Empty : UiText.ShopKeeper(npc.Name, npc.Title), currency, balance);
        var buying = shop.Tab == ShopTab.Buy;
        _tabs.Select(buying ? 0 : 1);
        _rowItems.Clear();
        _rowEntries.Clear();
        _rowTexts.Clear();
        if (buying)
        {
            ShopFilters.Fill(shop.Stock, _bundle, shop.Filter, _stock);
            _cardViews.Clear();
            foreach (var row in _stock)
            {
                var item = _bundle.Item(row.Item);
                var name = _bundle.NameOf(row.Item);
                _cardViews.Add(new ShopCardView
                {
                    IconKey = item?.Icon, Name = name, Price = UiText.Grouped(row.Price), ShortWord = ShopPreview.IsShort(row.Price, balance) ? UiText.ShopShort : null,
                    Selected = shop.SelectedItem == row.Item,
                });
                _rowItems.Add(row.Item);
                _rowEntries.Add(0);
                _rowTexts.Add(name + " " + UiText.Grouped(row.Price));
            }
            DrawChips(shop.Filter, shop.Stock.Count);
            ShowList(cards: true, empty: false);
            _cards.SetCards(_cardViews);
        }
        else
        {
            _cellViews.Clear();
            _under.Clear();
            var sellable = 0;
            foreach (var entry in bag.Entries)
            {
                if (entry.Slot is not null) continue;   // worn gear is not for sale: it comes off first
                var item = _bundle.Item(entry.Item);
                var price = shop.SellPriceOf(entry.Item);
                var name = _bundle.NameOf(entry.Item);
                if (price is not null) sellable++;
                _cellViews.Add(new ItemCellView
                {
                    IconKey = item?.Icon, Name = name, Count = entry.Quantity, Refine = entry.Refine, NoTrade = item is { Tradeable: false }, Selected = shop.SelectedEntry == entry.Id,
                    Unusable = price is null, Caption = price is null ? UiText.ShopNotBought : null,
                });
                _under.Add(price is { } pays ? UiText.ShopEach(pays) : null);
                _rowItems.Add(entry.Item);
                _rowEntries.Add(entry.Id);
                _rowTexts.Add(name + " " + (price is { } each ? UiText.ShopEach(each) : UiText.ShopNotBought));
            }
            ShowList(cards: false, empty: sellable == 0);
            if (sellable > 0) _cells.SetCells(_cellViews, _under);
        }

        // The sheet.
        _picked = Picked(shop, bag);
        var entryPicked = buying ? null : bag.Find(shop.SelectedEntry ?? -1);
        var itemId = buying ? shop.SelectedItem : entryPicked?.Item;
        var display = _bundle.Item(itemId);
        if (!_picked || itemId is null)
        {
            Nothing(buying ? UiText.ShopPickToBuy : UiText.ShopPickToSell);
            Columns();
            return;
        }
        var unit = buying ? shop.PriceOf(itemId) : shop.SellPriceOf(itemId);
        var quantity = shop.Quantity;
        var total = unit is { } unitPrice ? ShopBook.Total(unitPrice, quantity) : null;
        var kindLine = display is null ? string.Empty : UiText.ItemKindLine(display.Kind, display.WeaponType, display.Slots.Count > 0 ? display.Slots[0] : null);
        if (!buying && entryPicked is not null) kindLine = UiText.ItemCarried(kindLine, entryPicked.Quantity);
        _jobNames.Clear();
        if (display is not null)
            foreach (var job in display.Jobs) _jobNames.Add(_bundle.NameOf(job));
        var limits = display is null ? string.Empty : UiText.ItemLimits(_jobNames, display.MinLevel);
        ItemCompare.Compare(display, entryPicked?.Refine ?? 0, bag, _bundle.Item, _comparison);
        var head = !_comparison.Applies ? null
            : UiText.ComparedWith(_comparison.Worn is { } worn ? UiText.RefinedName(_bundle.NameOf(worn.Item), worn.Refine) : null, _comparison.NamesSlot ? _comparison.Slot : null);
        var name2 = UiText.RefinedName(_bundle.NameOf(itemId), entryPicked?.Refine ?? 0);
        Item(display?.Icon, name2, kindLine, limits, display?.Description ?? string.Empty, head, _comparison.Lines);
        if (buying)
        {
            var hint = ShopPreview.BuyHint(balance, total, bag.Entries.Count, bag.Slots, display?.Kind, bag.Carried(itemId), display?.Weight ?? 0, quantity, bag.Weight, bag.WeightLimit);
            var warn = hint switch
            {
                ShopHint.CannotAfford => UiText.ShopCannotAfford(balance, ShopPreview.ShortBy(balance, total)),
                ShopHint.BagFull => UiText.ShopBagFull(bag.Entries.Count, bag.Slots),
                _ => shop.Refusal.Length > 0 ? shop.Refusal : hint == ShopHint.TooHeavy ? UiText.ShopTooHeavy : string.Empty,
            };
            Trade(quantity, ShopPreview.MaxBuy(shop.MaxQuantity, unit ?? 0, balance), UiText.ShopTotal(currency, total), UiText.ShopYouHave(currency, balance, ShopPreview.AfterBuy(balance, total)),
                warn, ShopPreview.BlocksBuy(hint), UiText.ShopBuyAction(quantity, currency, total));
        }
        else
        {
            Trade(quantity, ShopPreview.MaxSell(entryPicked?.Quantity ?? 0), UiText.ShopYouGet(currency, total), UiText.ShopSellLine(currency, unit ?? 0, ShopPreview.AfterSell(balance, total)),
                shop.Refusal, unit is null, UiText.ShopSellAction(quantity, currency, total));
        }
        Columns();
    }

    // ---- the parts, shared by the live panel and the samples ----

    private void Head(string keeper, string currency, long balance)
    {
        if (_keeper.Text != keeper) _keeper.Text = keeper;
        _coin.Set(balance);
        _header = UiText.ShopHeader(currency, balance);
        var pays = UiText.ShopPaysUnder(KeeperName);
        if (_sellCaption.Text != pays) _sellCaption.Text = pays;
        var help = UiText.ShopNothingHelp(KeeperName);
        if (_emptyHelp.Text != help) _emptyHelp.Text = help;
    }

    private void DrawChips(ShopFilter chosen, int all)
    {
        _chipWords.Clear();
        var at = 0;
        for (var i = 0; i < ShopFilters.All.Count; i++)
        {
            _chipWords.Add(UiText.ShopFilterName(ShopFilters.All[i], all));
            if (ShopFilters.All[i] == chosen) at = i;
        }
        _chips.SetChips(_chipWords, at);   // the chosen chip is filled and has a tick: never the colour alone
    }

    private void ShowList(bool cards, bool empty)
    {
        _cards.Visible = cards;
        _cells.Visible = !cards && !empty;
        _empty.Visible = !cards && empty;
        _sellCaption.Visible = !cards && !empty;
        _chips.Visible = cards;
    }

    private void Nothing(string hint)
    {
        _picked = false;
        _sheet.SetHeader(null, string.Empty);
        _sheet.SetText(hint);
        _lines.Clear();
        _compare.Set(null, _lines);
        _quantityRow.Visible = _total.Visible = _have.Visible = _warn.Visible = _action.Visible = false;
    }

    private void Item(string? icon, string name, string kindLine, string limits, string description, string? compareHead, List<ItemCompareLine> lines)
    {
        _sheet.SetHeader(icon, name, limits.Length > 0 ? kindLine + "\n" + limits : kindLine);
        _sheet.SetText(description);
        _lines.Clear();
        if (compareHead is not null)
            foreach (var line in lines) _lines.Add(new KitComparison(line.Label, line.Value, line.Kind, line.Words));
        _compare.Set(compareHead, _lines);
    }

    private void Trade(int quantity, int max, string total, string have, string warn, bool off, string action)
    {
        _quantityRow.Visible = _total.Visible = _have.Visible = _action.Visible = true;
        _stepper.SetMax(max);
        _stepper.SetValue(quantity);
        if (_total.Text != total) _total.Text = total;
        if (_have.Text != have) _have.Text = have;
        _warn.Visible = warn.Length > 0;
        if (warn.Length > 0) _warn.Text = warn;
        _action.SetWords(action);
        _action.SetOff(off);
    }

    /// <summary>One column: the sheet lies over the list while something is picked, with Back; the tabs and chips make room for it.</summary>
    private void Columns()
    {
        var sheet = !_oneColumn || _picked;
        _sheet.Visible = sheet;
        _leftWell.Visible = !_oneColumn || !sheet;
        _top.Visible = !_oneColumn || !sheet;
        _back.Visible = _oneColumn && sheet;
    }

    // ---- samples ----

    /// <summary>Fills the panel with the longest words it can show (the Buy tab) and opens it, so a layout check sees the worst case; <see cref="ClearSamples"/> ends it.</summary>
    public void ShowSamples(string longName) => ShowSample(ShopSampleState.Buy, longName);

    /// <summary>T-1046: the panel open in one of its sample states, with the longest words. Nothing is sent. <see cref="ClearSamples"/> ends it.</summary>
    public void ShowSample(ShopSampleState state, string longName)
    {
        _samples = true;
        _sampleState = state;
        _sampleName = longName;
        _frame.Visible = true;
        _serial++;
        Refresh();
    }

    /// <summary>Ends the samples and closes the panel.</summary>
    public void ClearSamples()
    {
        _samples = false;
        _frame.Visible = false;
        _serial++;
    }

    private void DrawSamples()
    {
        var currency = _bundle.CurrencyName;
        var state = _sampleState;
        var selling = state is ShopSampleState.SellFull or ShopSampleState.SellEmpty;
        var balance = state == ShopSampleState.CannotAfford ? 440 : 999_999_999L;
        _keeperId = string.Empty;
        Head(UiText.ShopKeeper(_sampleName, _sampleName), currency, balance);
        _tabs.Select(selling ? 1 : 0);
        _rowItems.Clear();
        _rowEntries.Clear();
        _rowTexts.Clear();
        const long price = 750;
        if (!selling)
        {
            _cardViews.Clear();
            for (var i = 0; i < SampleCards; i++)
            {
                var last = i == SampleCards - 1;
                var cost = last ? 9_999_999_999L : price;
                _cardViews.Add(new ShopCardView
                {
                    IconKey = SampleIcon(i), Name = _sampleName, Price = UiText.Grouped(cost), ShortWord = ShopPreview.IsShort(cost, balance) ? UiText.ShopShort : null, Selected = i == 1,
                });
                _rowItems.Add(null);
                _rowEntries.Add(0);
                _rowTexts.Add(_sampleName);
            }
            DrawChips(ShopFilter.All, SampleCards);
            ShowList(cards: true, empty: false);
            _cards.SetCards(_cardViews);
        }
        else
        {
            _cellViews.Clear();
            _under.Clear();
            var count = state == ShopSampleState.SellEmpty ? 0 : SampleCells;
            for (var i = 0; i < count; i++)
            {
                var unsold = i % 9 == 4;
                _cellViews.Add(new ItemCellView
                {
                    IconKey = SampleIcon(i), Name = _sampleName, Count = i % 3 == 0 ? 999 : 1, Refine = i % 4 == 1 ? 10 : 0, NoTrade = i % 5 == 2, Selected = i == 1, Unusable = unsold,
                    Caption = unsold ? UiText.ShopNotBought : null,
                });
                _under.Add(unsold ? null : UiText.ShopEach(999_999));
                _rowItems.Add(null);
                _rowEntries.Add(0);
                _rowTexts.Add(_sampleName);
            }
            ShowList(cards: false, empty: count == 0);
            if (count > 0) _cells.SetCells(_cellViews, _under);
        }
        if (state == ShopSampleState.SellEmpty)
        {
            Nothing(UiText.ShopPickToSell);
            Columns();
            return;
        }
        _picked = true;
        // A piece of gear against a worn one: a line of every kind (more, less, the same, a percentage, card slots, a lower refine level).
        var offered = new ItemDisplay("sample.offered", _sampleName, ItemKinds.Equip, null, new[] { EquipSlots.Accessory1, EquipSlots.Accessory2 }, WeaponTypes.Sword2h, null)
        {
            CardSlots = 1, Refinable = true, WeaponAttack = 36,
            Modifiers = new[] { new ItemModifierLine("str", "flat", new long[] { 1 }), new ItemModifierLine("max_hp", "percent", new long[] { 5 }), new ItemModifierLine("def", "flat", new long[] { 2 }) },
        };
        var wornItem = new ItemDisplay("sample.worn", _sampleName, ItemKinds.Equip, null, new[] { EquipSlots.Accessory1 }, WeaponTypes.Sword2h, null)
        {
            Refinable = true, WeaponAttack = 12,
            Modifiers = new[] { new ItemModifierLine("max_hp", "percent", new long[] { 8, 9, 10 }), new ItemModifierLine("def", "flat", new long[] { 2, 2, 2 }), new ItemModifierLine("agi", "flat", new long[] { 3, 3, 3 }) },
        };
        ItemCompare.Fill(offered, 0, wornItem, 2, _sampleLines);
        _jobNames.Clear();
        _jobNames.Add(_sampleName);
        _jobNames.Add(_sampleName);
        var kindLine = UiText.ItemKindLine(offered.Kind, offered.WeaponType, offered.Slots[0]);
        Item(SampleIcon(1), _sampleName, selling ? UiText.ItemCarried(kindLine, 999) : kindLine, UiText.ItemLimits(_jobNames, 99), UiText.KitSample.DetailText,
            UiText.ComparedWith(UiText.RefinedName(_sampleName, 2), EquipSlots.Accessory1), _sampleLines);
        if (selling)
        {
            Trade(99, 999, UiText.ShopYouGet(currency, 99_999_999), UiText.ShopSellLine(currency, 999_999, 999_999_999), string.Empty, false, UiText.ShopSellAction(99, currency, 99_999_999));
            Columns();
            return;
        }
        var quantity = state == ShopSampleState.Buy ? 99 : 1;
        var total = ShopBook.Total(price, quantity);
        var warn = state switch
        {
            ShopSampleState.CannotAfford => UiText.ShopCannotAfford(balance, ShopPreview.ShortBy(balance, total)),
            ShopSampleState.BagFull => UiText.ShopBagFull(100, 100),
            ShopSampleState.TooHeavy => UiText.ItemRefused(ItemReasons.TooHeavy) + " " + UiText.ShopTooHeavy,
            _ => string.Empty,
        };
        Trade(quantity, state == ShopSampleState.CannotAfford ? 0 : 99, UiText.ShopTotal(currency, total), UiText.ShopYouHave(currency, balance, ShopPreview.AfterBuy(balance, total)), warn,
            state is ShopSampleState.CannotAfford or ShopSampleState.BagFull, UiText.ShopBuyAction(quantity, currency, total));
        Columns();
    }

    /// <summary>A real icon for the samples: the bundle's items in turn, so a picture of the sample costs what a real shop costs to draw.</summary>
    private string? SampleIcon(int index) => _bundle.ItemIds.Count == 0 ? null : _bundle.Item(_bundle.ItemIds[index % _bundle.ItemIds.Count])?.Icon;

    // ---- presses ----

    /// <summary>The most the stepper may go to: what the shop's limit and the balance allow when buying, the carried stack when selling.</summary>
    private int Limit()
    {
        var shop = _session.Shop;
        if (shop.Tab == ShopTab.Sell) return ShopPreview.MaxSell(_session.Inventory.Find(shop.SelectedEntry ?? -1)?.Quantity ?? 1);
        var price = shop.SelectedItem is { } item ? shop.PriceOf(item) ?? 0 : 0;
        return ShopPreview.MaxBuy(shop.MaxQuantity, price, _session.Inventory.Currency);
    }

    private void OnFilter(ShopFilter filter)
    {
        _tap();
        if (_samples) return;
        var shop = _session.Shop;
        shop.SetFilter(filter);
        // A picked item the filter no longer lists is put down: the sheet never shows what the list does not.
        if (shop.SelectedItem is { } item && !ShopFilters.Shows(filter, _bundle.Item(item)?.Kind)) shop.SelectItem(null);
    }

    private void OnRow(int at)
    {
        _tap();
        if (_samples) return;
        var shop = _session.Shop;
        if (shop.Tab == ShopTab.Buy)
        {
            if (at < _rowItems.Count && _rowItems[at] is { } item) shop.SelectItem(item);
        }
        else if (at < _rowEntries.Count && _rowItems[at] is { } sold && shop.SellPriceOf(sold) is not null) shop.SelectEntry(_rowEntries[at]);   // a cell the shop does not take is not picked
    }

    private void OnAction()
    {
        _tap();
        if (_samples || _action.Disabled) return;   // off: the line above the button says why
        var shop = _session.Shop;
        if (shop.Tab == ShopTab.Buy)
        {
            if (shop.SelectedItem is { } item) _session.ShopBuy(item, shop.Quantity);   // the item and the count: the server knows the price
            return;
        }
        if (shop.SelectedEntry is { } entry) _session.ShopSell(entry, shop.Quantity);
    }
}
