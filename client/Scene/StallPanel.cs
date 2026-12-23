using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Net;
using Game.Client.Core.Vending;
using Game.Shared.Protocol;
using Game.Client.Core.Ui.Kit;
using Game.Client.Scene.Kit;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// The vending stall on screen (T-1024, ARCHITECTURE §7.4), in the risk panel's style. One window, three views:
/// <list type="bullet">
/// <item><b>Setting up</b> (the vending skill opened it): the server's rules in a line (fee, tax, limits, how long it stands alone), a row per carried entry that
/// may be sold with its units (− and +, 0 is "not listed") and a price field, the sign (a button that goes round a closed list: no free text), how many are
/// listed, and <b>Open stall</b>.</item>
/// <item><b>The own stall, open</b>: its listings as the server holds them, what it holds for the owner, and <b>Close stall</b>.</item>
/// <item><b>Another player's stall</b> (a tap on it): its listings with the item's refine level, cards and crafter as a trade shows them and the price of one,
/// − and + for the units, and <b>Buy</b>. It sends the listing and the units; the price is the server's.</item>
/// </list>
/// It only sends intents through <see cref="ClientSession"/>; what changes comes back from the server. Words come from <see cref="UiText"/> and the bundle. It
/// redraws only when the book or the bag changed, and does nothing while closed.
/// </summary>
public sealed class StallPanel
{
    private const double PanelMaxWidthDp = 480;
    private static readonly Color Gold = UiSkin.C(UiTokens.Navy);   // T-1046: emphasised text on paper (was gold on a dark panel)
    private static readonly Color Muted = UiSkin.C(UiTokens.Mute);   // T-1046: muted text on paper

    private enum View { None, Setup, Own, Other }

    private readonly ClientSession _session;
    private readonly StallBook _stalls;
    private readonly DisplayBundle? _bundle;
    private readonly List<Control> _interactive;
    private readonly Action _tap;

    private readonly Control _area = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
    private readonly PanelContainer _panel = new() { MouseFilter = Control.MouseFilterEnum.Stop };
    private readonly StyleBoxFlat _panelStyle = UiSkin.PaperBox();
    private readonly VBoxContainer _box = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly HBoxContainer _head = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _title = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
    private readonly Button _close = new() { Text = UiText.Close };
    private readonly Label _rules = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly ScrollContainer _scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
    private readonly VBoxContainer _list = new() { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Label _empty = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly HBoxContainer _foot = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Button _sign = new() { ClipText = true };
    private readonly Label _state = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
    private readonly Button _primary = new() { Text = UiText.StallOpenButton };
    private readonly List<Row> _rows = new();

    private int _shownVersion = -1;
    private int _shownBag = -1;
    private int _shownAsked;
    private View _view = View.None;
    private Func<double, float> _dp = dp => (float)dp;
    private float _target = 48;
    private Vector2 _safeSize;
    private bool _samples;

    /// <summary>Builds the window (closed) into <paramref name="safe"/>. Without a bundle an item shows its id.</summary>
    public StallPanel(Control safe, ClientSession session, DisplayBundle? bundle, List<Control> interactive, Action tap)
    {
        _session = session;
        _stalls = session.Stalls;
        _bundle = bundle;
        _interactive = interactive;
        _tap = tap;
        _shownAsked = _stalls.Asked;

        safe.AddChild(_area);
        _area.AddChild(_panel);
        _panel.AddThemeStyleboxOverride("panel", _panelStyle);
        UiSkin.OnPaper(_panel);   // T-1046: ink text on paper
        _panel.AddChild(_box);
        _head.AddChild(_title);
        _head.AddChild(_close);
        _box.AddChild(_head);
        _rules.AddThemeColorOverride("font_color", Muted);
        _scroll.AddChild(_list);
        _box.AddChild(_scroll);
        _list.AddChild(_rules);   // in the scrolling list: on the smallest phone at the largest scale its lines would not leave the rows any room otherwise
        _list.AddChild(_empty);
        _state.AddThemeColorOverride("font_color", Gold);
        _foot.AddChild(_sign);
        _foot.AddChild(_state);
        _foot.AddChild(_primary);
        _box.AddChild(_foot);

        _close.Pressed += () => { _tap(); SetOpen(false); };
        _sign.Pressed += () => { _tap(); if (!_samples) _stalls.NextSign(); };
        _primary.Pressed += () =>
        {
            _tap();
            if (_samples) return;
            if (_view == View.Setup) _session.OpenStall();
            else if (_view == View.Own) _session.CloseStall();
        };
        foreach (var control in new Control[] { _panel, _close, _sign, _primary }) _interactive.Add(control);
    }

    /// <summary>True while the window is open.</summary>
    public bool Open => _area.Visible;

    /// <summary>Close (the window; an open stall stays open).</summary>
    public Button CloseButton => _close;

    /// <summary>Open stall, or Close stall.</summary>
    public Button PrimaryButton => _primary;

    /// <summary>The sign picker.</summary>
    public Button SignButton => _sign;

    /// <summary>What the window shows (for the scripted run): its heading, its rules line, its rows and its footer.</summary>
    public string Text => _title.Text + " | " + _rules.Text + " | " + string.Join(", ", _rows.Where(r => r.Root.Visible).Select(r => r.Name.Text.Replace('\n', ' ') + (r.Quantity.Visible ? " " + r.Quantity.Text : string.Empty))) + " | " + _state.Text;

    /// <summary>Rows drawn.</summary>
    public int RowCount => _rows.Count(r => r.Root.Visible);

    /// <summary>The Buy button of the listing <paramref name="entry"/> (another player's stall), or null.</summary>
    public Button? BuyButtonOf(long entry) => _rows.FirstOrDefault(r => r.Root.Visible && r.Entry == entry && r.Buy.Visible)?.Buy;

    /// <summary>The + button of the row of <paramref name="entry"/>, or null.</summary>
    public Button? MoreButtonOf(long entry) => _rows.FirstOrDefault(r => r.Root.Visible && r.Entry == entry)?.More;

    /// <summary>The price field of the row of <paramref name="entry"/> (setting up), or null.</summary>
    public LineEdit? PriceFieldOf(long entry) => _rows.FirstOrDefault(r => r.Root.Visible && r.Entry == entry && r.Price.Visible)?.Price;

    /// <summary>Opens or closes the window. Closing it gives up a list being put together and stops looking at another's stall; an open stall stays open.</summary>
    public void SetOpen(bool open)
    {
        if (open == _area.Visible) return;
        _area.Visible = open;
        if (!open)
        {
            foreach (var row in _rows) row.Price.ReleaseFocus();
            if (!_samples) _stalls.Dismiss();
        }
        _shownVersion = -1;
        Refresh(ConnectionPhase.Online);
    }

    /// <summary>Lays the window out for the HUD's safe area (canvas units).</summary>
    public void ApplyMetrics(Func<double, float> dp, float target, Vector2 safeSize)
    {
        _dp = dp;
        _target = target;
        _safeSize = safeSize;
        var gap = Mathf.RoundToInt(dp(6));
        _panelStyle.SetContentMarginAll(dp(8));
        _panelStyle.SetCornerRadiusAll(Mathf.RoundToInt(dp(6)));
        foreach (var box in new BoxContainer[] { _box, _head, _list, _foot }) box.AddThemeConstantOverride("separation", gap);
        _close.CustomMinimumSize = new Vector2(dp(72), target);
        _sign.CustomMinimumSize = new Vector2(dp(132), target);
        _primary.CustomMinimumSize = new Vector2(dp(116), target);
        foreach (var row in _rows) row.Apply(dp, target);
        Place();
        _shownVersion = -1;
        if (_samples) ShowSamples(_sampleOther);   // the layout check: laid out again for this screen
    }

    /// <summary>Opens when the book asks for it, redraws when the book or the bag changed; closes off line and when there is nothing left to show.</summary>
    public void Refresh(ConnectionPhase phase)
    {
        if (_samples) return;
        if (phase != ConnectionPhase.Online)
        {
            if (Open) SetOpen(false);
            _shownAsked = _stalls.Asked;
            return;
        }
        if (_shownAsked != _stalls.Asked)
        {
            _shownAsked = _stalls.Asked;
            if (!Open)
            {
                _area.Visible = true;
                _shownVersion = -1;
            }
        }
        if (!Open) return;
        var bag = _session.Inventory.Version;
        if (_shownVersion == _stalls.Version && _shownBag == bag) return;
        _shownVersion = _stalls.Version;
        _shownBag = bag;
        var view = _stalls.Shown is not null ? View.Other : _stalls.IsOpen ? View.Own : _stalls.SettingUp ? View.Setup : View.None;
        if (view == View.None)
        {
            _area.Visible = false;   // the stall closed, or nothing was ever asked for
            return;
        }
        Draw(view);
    }

    private bool _sampleOther;

    /// <summary>Fills the window with the longest words it shows (the layout check): a list being put together, or another player's stall full of the longest listings.</summary>
    public void ShowSamples(bool other)
    {
        _samples = true;
        _sampleOther = other;
        _area.Visible = true;
        _view = other ? View.Other : View.Setup;
        var name = new string('W', Game.Shared.Accounts.CharacterNameRules.LongestAllowed);
        _title.Text = other ? UiText.StallTitle(name, Game.Shared.Vocabulary.StallSigns.Materials) : UiText.StallSetupTitle;
        _rules.Text = UiText.StallRules(new StallRulesRecord(999, 99, Game.Shared.Shop.ShopRules.MaxUnitPrice, Game.Shared.Shop.ShopRules.MaxUnitPrice, Game.Shared.Shop.ShopRules.MaxUnitPrice, 100, 86_400), "pesos") + "\n" + UiText.StallSetupHint;
        _rules.Visible = !other;
        _empty.Visible = false;
        Rows(12);
        for (var i = 0; i < 12; i++)
        {
            var row = _rows[i];
            row.Root.Visible = true;
            row.Entry = i + 1;
            row.Name.Text = other ? UiText.LongestStallLine : UiText.LongestTradeLine;
            row.Quantity.Text = UiText.StallQuantity(99, 99);
            row.Less.Visible = row.More.Visible = row.Quantity.Visible = true;
            row.Price.Visible = !other;
            row.Price.Text = Game.Shared.Shop.ShopRules.MaxUnitPrice.ToString(System.Globalization.CultureInfo.InvariantCulture);
            row.Buy.Visible = other;
            row.Buy.Disabled = false;
        }
        for (var i = 12; i < _rows.Count; i++) _rows[i].Root.Visible = false;
        _sign.Visible = !other;
        _sign.Text = UiText.StallSignButton(Game.Shared.Vocabulary.StallSigns.Materials);
        _state.Text = other ? UiText.Currency("pesos", long.MaxValue) : UiText.StallListed(99, 99);
        _primary.Visible = !other;
        _primary.Text = UiText.StallOpenButton;
        _primary.Disabled = false;
        Place();
    }

    /// <summary>Ends <see cref="ShowSamples"/>.</summary>
    public void ClearSamples()
    {
        _samples = false;
        _area.Visible = false;
        _shownVersion = -1;
        foreach (var row in _rows) row.Price.Text = string.Empty;
    }

    private void Rows(int count)
    {
        while (_rows.Count < count)
        {
            var row = new Row(this, _tap, _interactive);
            row.Apply(_dp, _target);
            _list.AddChild(row.Root);
            _rows.Add(row);
        }
    }

    private string ItemLine(string item, int quantity, int refine, int cards, string? crafter) =>
        UiText.WithCrafter(UiText.TradeLine(_bundle?.NameOf(item) ?? item, quantity, refine, cards), crafter);

    private void Draw(View view)
    {
        _view = view;
        var currency = _bundle?.CurrencyName ?? string.Empty;
        var count = 0;
        switch (view)
        {
            case View.Setup:
            {
                _title.Text = UiText.StallSetupTitle;
                _rules.Visible = _stalls.Own is not null;
                if (_stalls.Own is { } own) _rules.Text = UiText.StallRules(own.Rules, currency) + "\n" + UiText.StallSetupHint;
                var bag = _session.Inventory.Entries;
                for (var i = 0; i < bag.Count; i++)
                {
                    var entry = bag[i];
                    if (entry.Slot is not null || _bundle?.Item(entry.Item) is { Tradeable: false }) continue;   // a hint: the server decides what may be listed
                    Rows(count + 1);
                    var row = _rows[count++];
                    var fresh = row.Entry != entry.Id || !row.Price.Visible;
                    row.Entry = entry.Id;
                    row.Carried = entry.Quantity;
                    row.Name.Text = ItemLine(entry.Item, entry.Quantity, entry.Refine, entry.Cards?.Count ?? 0, entry.Crafter);
                    var listed = _stalls.QuantityOf(entry.Id);
                    row.Quantity.Text = UiText.StallQuantity(listed, entry.Quantity);
                    row.Less.Visible = row.More.Visible = row.Quantity.Visible = row.Price.Visible = true;
                    row.Less.Disabled = listed <= 0;
                    row.More.Disabled = listed >= entry.Quantity;
                    row.Buy.Visible = false;
                    var price = _stalls.PriceOf(entry.Id);
                    if (fresh) row.Price.Text = price > 0 ? price.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;   // never while the player types in it
                }
                _empty.Text = UiText.StallNothingToList;
                _sign.Visible = true;
                _sign.Text = UiText.StallSignButton(_stalls.Sign);
                var offers = _stalls.Offers(bag).Count;
                _state.Text = UiText.StallListed(offers, _stalls.Own?.Rules.MaxListings ?? offers);
                _primary.Visible = true;
                _primary.Text = UiText.StallOpenButton;
                _primary.Disabled = offers == 0;
                break;
            }
            case View.Own:
            {
                var own = _stalls.Own!;
                _title.Text = UiText.StallOwnTitle + " (" + UiText.StallSign(own.Sign) + ")";
                _rules.Visible = true;
                _rules.Text = UiText.StallOwnHint;
                for (var i = 0; i < own.Items.Count; i++)
                {
                    var item = own.Items[i];
                    Rows(count + 1);
                    var row = _rows[count++];
                    row.Entry = item.Entry;
                    row.Name.Text = UiText.StallLine(ItemLine(item.Item, item.Quantity, item.Refine, item.Cards?.Count ?? 0, item.Crafter), item.Price);
                    row.Less.Visible = row.More.Visible = row.Quantity.Visible = row.Price.Visible = row.Buy.Visible = false;
                }
                _empty.Text = string.Empty;
                _sign.Visible = false;
                _state.Text = UiText.StallHeld(own.Proceeds, currency);
                _primary.Visible = true;
                _primary.Text = UiText.StallCloseButton;
                _primary.Disabled = false;
                break;
            }
            default:
            {
                var shown = _stalls.Shown!;
                _title.Text = UiText.StallTitle(shown.Name, shown.Sign);
                _rules.Visible = false;
                for (var i = 0; shown.Open && i < shown.Items.Count; i++)
                {
                    var item = shown.Items[i];
                    Rows(count + 1);
                    var row = _rows[count++];
                    if (row.Entry != item.Entry || !row.Buy.Visible) row.Picked = 1;
                    row.Entry = item.Entry;
                    row.Carried = item.Quantity;
                    row.Picked = Math.Max(1, Math.Min(row.Picked, item.Quantity));
                    row.Name.Text = UiText.StallLine(ItemLine(item.Item, item.Quantity, item.Refine, item.Cards?.Count ?? 0, item.Crafter), item.Price);
                    row.Quantity.Text = UiText.StallQuantity(row.Picked, item.Quantity);
                    row.Less.Visible = row.More.Visible = row.Quantity.Visible = row.Buy.Visible = true;
                    row.Less.Disabled = row.Picked <= 1;
                    row.More.Disabled = row.Picked >= item.Quantity;
                    row.Price.Visible = false;
                    row.Buy.Disabled = false;
                }
                _empty.Text = UiText.StallHasClosed;
                _sign.Visible = false;
                _state.Text = UiText.Currency(currency, _session.Inventory.Currency);
                _primary.Visible = false;
                break;
            }
        }
        _empty.Visible = count == 0 && _empty.Text.Length > 0;
        for (var i = 0; i < _rows.Count; i++) _rows[i].Root.Visible = i < count;
    }

    private void Step(Row row, int by)
    {
        if (_samples) return;
        if (_view == View.Setup) _stalls.SetQuantity(row.Entry, _stalls.QuantityOf(row.Entry) + by, row.Carried);
        else if (_view == View.Other)
        {
            row.Picked = Math.Max(1, Math.Min(row.Picked + by, row.Carried));
            _shownVersion = -1;
        }
    }

    private void Priced(Row row, string text)
    {
        if (_samples || _view != View.Setup) return;
        _stalls.SetPrice(row.Entry, long.TryParse(text.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var price) ? price : 0);
    }

    private void Bought(Row row)
    {
        if (_samples || _view != View.Other) return;
        _session.BuyFromStall(row.Entry, row.Picked);
    }

    /// <summary>The window centred in the safe area, as the risk panel is.</summary>
    private void Place()
    {
        var margin = _dp(8);
        var width = Mathf.Min(_dp(PanelMaxWidthDp), _safeSize.X - 2 * margin);
        var height = Mathf.Max(2 * _target + 3 * _dp(6) + 2 * _dp(8) + _dp(40), _safeSize.Y - 2 * margin);
        _area.Position = new Vector2((_safeSize.X - width) / 2, margin);
        _area.Size = new Vector2(width, height);
        _panel.CustomMinimumSize = new Vector2(width, height);
        _panel.Position = Vector2.Zero;
        _panel.Size = new Vector2(width, height);
    }

    /// <summary>One line: the item (and, in a stall, its price), the units with − and +, and a price field (setting up) or Buy (another's stall).</summary>
    private sealed class Row
    {
        public readonly HBoxContainer Root = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
        public readonly Label Name = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        public readonly Button Less = new() { Text = UiText.TradeLess };
        public readonly Label Quantity = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, ClipText = true };
        public readonly Button More = new() { Text = UiText.TradeMore };
        public readonly LineEdit Price = new() { PlaceholderText = UiText.StallPriceHint, MaxLength = 10, VirtualKeyboardType = LineEdit.VirtualKeyboardTypeEnum.Number };
        public readonly Button Buy = new() { Text = UiText.StallBuyButton };
        public long Entry;
        public int Carried;
        public int Picked = 1;

        public Row(StallPanel panel, Action tap, List<Control> interactive)
        {
            Root.AddChild(Name);
            Root.AddChild(Less);
            Root.AddChild(Quantity);
            Root.AddChild(More);
            Root.AddChild(Price);
            Root.AddChild(Buy);
            Less.Pressed += () => { tap(); panel.Step(this, -1); };
            More.Pressed += () => { tap(); panel.Step(this, 1); };
            Buy.Pressed += () => { tap(); panel.Bought(this); };
            Price.TextChanged += text => panel.Priced(this, text);
            Price.TextSubmitted += _ => Price.ReleaseFocus();
            foreach (var control in new Control[] { Less, More, Price, Buy }) interactive.Add(control);
        }

        public void Apply(Func<double, float> dp, float target)
        {
            Root.AddThemeConstantOverride("separation", Mathf.RoundToInt(dp(4)));
            Name.CustomMinimumSize = new Vector2(dp(60), 0);
            Less.CustomMinimumSize = new Vector2(target, target);
            More.CustomMinimumSize = new Vector2(target, target);
            Quantity.CustomMinimumSize = new Vector2(dp(52), target);
            Price.CustomMinimumSize = new Vector2(dp(92), target);
            Buy.CustomMinimumSize = new Vector2(dp(64), target);
        }
    }
}
