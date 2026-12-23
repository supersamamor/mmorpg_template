using Game.Client.Core;
using Game.Client.Core.Ui;
using Game.Client.Core.Ui.Kit;
using Godot;

namespace Game.Client.Scene.Kit;

/// <summary>
/// A painted grid (T-1046, ARCHITECTURE §9): item cells (<see cref="ItemCellView"/>, the look of <see cref="ItemCell"/>, with an optional line under each cell)
/// or shop cards (<see cref="ShopCardView"/>: icon, a name that wraps, the price after the coin glyph, a danger tag). The whole grid is one control that paints
/// its frames, icons, marks and words in passes (<see cref="KitPainter"/>), so it costs a handful of draw calls plus one for each different icon in view,
/// whatever its length; a grid of one control per cell costs several draw calls a cell. Every cell has a touch target that draws nothing
/// (<see cref="Buttons"/>), at least the platform's minimum (<see cref="FindProblems"/> checks it). Put it in a <see cref="ScrollContainer"/> and call
/// <see cref="KitCanvas.FollowScroll"/>: it takes the container's width, lays out as many columns as fit (<see cref="KitGridLayout"/>) and paints only the
/// rows in view. Fill it with <see cref="SetCells"/> or <see cref="SetCards"/>; it draws again only when a view changed.
/// </summary>
public partial class KitGrid : KitCanvas, IKitControl
{
    private readonly bool _cards;
    private readonly List<ItemCellView> _cells = new();
    private readonly List<string?> _under = new();
    private readonly List<ShopCardView> _cardViews = new();
    private readonly List<Button> _buttons = new();
    private KitMetrics _metrics = UiSkin.Current.Metrics;
    private KitGridLayout _layout;
    private float _cellHeight;      // a cell or a card without the room under it
    private float _captionRoom;
    private float _lineRoom;
    private float _laidWidth = -1;
    private bool _dirty = true;
    private int _count;

    /// <summary>A grid of item cells, or with <paramref name="cards"/> of shop cards.</summary>
    public KitGrid(bool cards)
    {
        _cards = cards;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        Paint = PaintGrid;
        Resized += OnResized;
    }

    /// <summary>A grid of item cells.</summary>
    public KitGrid() : this(false) { }

    /// <summary>The player tapped the cell with this index.</summary>
    public event Action<int>? Pressed;

    /// <summary>A touch target was made (the owner may add it to the HUD's list of touchable controls).</summary>
    public event Action<Button>? ButtonMade;

    /// <summary>How many cells it shows.</summary>
    public int Count => _count;

    /// <summary>The touch targets; the first <see cref="Count"/> are the cells', in order.</summary>
    public IReadOnlyList<Button> Buttons => _buttons;

    /// <summary>The layout now (for tests of the scripted runs).</summary>
    public KitGridLayout Layout => _layout;

    /// <summary>The cell view at <paramref name="index"/> (a grid of cells).</summary>
    public ItemCellView Cell(int index) => _cells[index];

    /// <summary>The card view at <paramref name="index"/> (a grid of cards).</summary>
    public ShopCardView Card(int index) => _cardViews[index];

    /// <summary>The line under the cell at <paramref name="index"/>, or null.</summary>
    public string? Under(int index) => index < _under.Count ? _under[index] : null;

    /// <summary>
    /// Shows item cells. <paramref name="under"/> gives a line under each cell (what a shop pays: <c>15 each</c>); an unusable cell shows its own caption there.
    /// Nothing happens when every view equals the one shown.
    /// </summary>
    public void SetCells(IReadOnlyList<ItemCellView> cells, IReadOnlyList<string?>? under = null)
    {
        var same = cells.Count == _cells.Count && _count == cells.Count;
        for (var i = 0; same && i < cells.Count; i++)
            same = _cells[i].Equals(cells[i]) && (under is null ? _under[i] is null : i < under.Count && _under[i] == under[i]);
        if (same) return;
        var captions = false;
        _cells.Clear();
        _under.Clear();
        for (var i = 0; i < cells.Count; i++)
        {
            _cells.Add(cells[i]);
            _under.Add(under is not null && i < under.Count ? under[i] : null);
            captions |= _under[i] is not null || (cells[i].Unusable && !string.IsNullOrEmpty(cells[i].Caption));
        }
        var room = captions ? (float)_metrics.Px(ItemCell.CaptionRoomDp) : 0;
        if (_count != cells.Count || room != _captionRoom) _dirty = true;
        _captionRoom = room;
        _count = cells.Count;
        Changed();
    }

    /// <summary>Shows shop cards. Nothing happens when every view equals the one shown.</summary>
    public void SetCards(IReadOnlyList<ShopCardView> cards)
    {
        var same = cards.Count == _cardViews.Count && _count == cards.Count;
        var names = same;
        for (var i = 0; same && i < cards.Count; i++)
        {
            same = _cardViews[i].Equals(cards[i]);
            names &= _cardViews[i].Name == cards[i].Name && _cardViews[i].ShortWord == cards[i].ShortWord && _cardViews[i].Price == cards[i].Price;
        }
        if (same) return;
        _cardViews.Clear();
        for (var i = 0; i < cards.Count; i++) _cardViews.Add(cards[i]);
        if (!names) _dirty = true;   // a name or a price changed: the cards' height may have
        _count = cards.Count;
        Changed();
    }

    private void Changed()
    {
        if (_dirty) Relayout();
        QueueRedraw();
    }

    private void OnResized()
    {
        if (Mathf.Abs(Size.X - _laidWidth) < 0.5f) return;
        _dirty = true;
        Relayout();
        QueueRedraw();
    }

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        if (metrics.Same(_metrics) && !_dirty) return;
        _metrics = metrics;
        if (_captionRoom > 0) _captionRoom = (float)metrics.Px(ItemCell.CaptionRoomDp);
        _dirty = true;
        Relayout();
        QueueRedraw();
    }

    // ---- sizes ----

    private float Pad => (float)_metrics.Px(_cards ? 8 : 0);
    private float CardIcon => (float)_metrics.Px(UiSizes.ShopCardIcon);
    private int NamePx => _metrics.Font(UiTokens.SmallDp);
    private int PricePx => _metrics.Font(UiTokens.BodyDp);
    private int SmallPx => _metrics.Font(UiTokens.CaptionDp);

    private void Relayout()
    {
        _dirty = false;
        var m = _metrics;
        var width = Size.X;
        _laidWidth = width;
        if (_cards)
        {
            var gap = (float)m.Px(m.Short ? 5 : 8);
            var cardWidth = (float)m.Px(UiSizes.ShopCardWidth);
            width = Mathf.Max(0, width - Margin);   // the tick of a chosen card stands 6 dp out of its corner
            _layout = KitGridLayout.Compute(_count, width, cardWidth, 1, gap, gap, true);
            // Every card is as high as the longest name needs at the width the cards got: a name wraps, and is never cut.
            var words = (float)_layout.CellWidth - Pad * 2 - CardIcon - (float)m.Px(8);
            var need = 0f;
            for (var i = 0; i < _count && words > 0; i++)
                need = Mathf.Max(need, KitPainter.Measure(_cardViews[i].Name ?? string.Empty, NamePx, true, words).Y);
            var priceLine = Mathf.Max(KitPainter.LineHeight(PricePx, true), KitPainter.TagSize(UiText.ShopShort, m).Y);
            _cellHeight = Mathf.Max((float)m.Target(UiSizes.ShopCardHeight), need + priceLine + (float)m.Px(3) + (float)m.Px(8));
            _layout = KitGridLayout.Compute(_count, width, cardWidth, _cellHeight, gap, gap, true);
        }
        else
        {
            var side = (float)m.Target(UiSizes.Cell);
            var gap = (float)m.Px(UiSizes.CellGap);
            _cellHeight = side;
            // A line under a cell is never cut: the cells stand as far apart as the longest line needs.
            var widest = 0f;
            for (var i = 0; i < _count; i++)
            {
                var line = _cells[i].Unusable && !string.IsNullOrEmpty(_cells[i].Caption) ? _cells[i].Caption : _under[i];
                if (!string.IsNullOrEmpty(line)) widest = Mathf.Max(widest, KitPainter.Measure(line, SmallPx, true).X);
            }
            _lineRoom = Mathf.Max(side + gap, widest + (float)m.Px(6));
            // The tick of a chosen cell stands 6 dp out of its corner: the grid keeps that room at the top and the right.
            _layout = KitGridLayout.Compute(_count, Mathf.Max(0, width - Margin), side, side + _captionRoom, _lineRoom - side, gap, false);
        }
        var wanted = new Vector2(0, (float)_layout.Height + (_count > 0 ? 2 * Margin : 0));
        if (CustomMinimumSize != wanted) CustomMinimumSize = wanted;
        for (var i = 0; i < _count; i++) Put(Button(i), CellRect(i));
        for (var i = _count; i < _buttons.Count; i++) _buttons[i].Visible = false;
    }

    private float Margin => (float)_metrics.Px(7);

    /// <summary>The rectangle of cell <paramref name="index"/> (without the line under it), in the grid's own coordinates.</summary>
    public Rect2 CellRect(int index) =>
        new((float)_layout.X(index) + (_cards ? 0 : Mathf.Max(0, (_lineRoom - (float)_layout.CellWidth - (float)_metrics.Px(UiSizes.CellGap)) / 2)), (float)_layout.Y(index) + Margin, (float)_layout.CellWidth, _cellHeight);

    private Button Button(int index)
    {
        while (_buttons.Count <= index)
        {
            var at = _buttons.Count;
            var button = Target();
            button.Pressed += () => Pressed?.Invoke(at);
            _buttons.Add(button);
            ButtonMade?.Invoke(button);
        }
        return _buttons[index];
    }

    /// <summary>What does not fit: words cut in the last draw, and a cell smaller than the platform's touch minimum.</summary>
    public new void FindProblems(List<string> into, string where)
    {
        if (!IsVisibleInTree()) return;
        base.FindProblems(into, where);
        var minimum = (float)(TouchTargetRules.MinTarget(_metrics.Platform) * _metrics.UnitsPerDp) - 0.6f;
        if (_count > 0 && (_layout.CellWidth < minimum || _cellHeight < minimum))
            into.Add($"{where}: a cell is {_layout.CellWidth:0}x{_cellHeight:0}, under the touch minimum {minimum:0}");
    }

    // ---- painting ----

    private void PaintGrid(KitPainter p, Rect2 window)
    {
        if (_count == 0) return;
        var (first, end) = _layout.Visible(window.Position.Y - Margin, window.End.Y - Margin);
        for (var i = first; i < end; i++)
        {
            if (_cards) PaintCard(p, _cardViews[i], CellRect(i));
            else PaintCell(p, _cells[i], _under[i], CellRect(i));
        }
    }

    private void PaintCard(KitPainter p, ShopCardView card, Rect2 rect)
    {
        var m = _metrics;
        var unit = (float)m.Px(1);
        p.Piece(UiKeys.RowNormal, rect);
        var icon = CardIcon;
        var iconRect = new Rect2(rect.Position.X + Pad, rect.Position.Y + (rect.Size.Y - icon) / 2, icon, icon);
        UiIcon.Paint(p, iconRect, card.IconKey, card.Name, false, true);
        var x = iconRect.End.X + 8 * unit;
        var words = rect.End.X - Pad - x;
        var priceLine = Mathf.Max(KitPainter.LineHeight(PricePx, true), KitPainter.TagSize(UiText.ShopShort, m).Y);
        var nameSize = KitPainter.Measure(card.Name ?? string.Empty, NamePx, true, words);
        var block = nameSize.Y + 3 * unit + priceLine;
        var y = rect.Position.Y + Mathf.Max(0, (rect.Size.Y - block) / 2);
        p.Text(card.Name, new Rect2(x, y, words, nameSize.Y), NamePx, true, UiTokens.Ink, maxLines: 0, middle: false, what: "a shop card's name");
        y += nameSize.Y + 3 * unit;
        var coin = 16 * unit;
        var isShort = !string.IsNullOrEmpty(card.ShortWord);
        p.Piece(UiKeys.Glyphs.Coin, new Rect2(x, y + (priceLine - coin) / 2, coin, coin), isShort ? UiTokens.Danger : UiTokens.Ink);
        var priceWidth = KitPainter.Measure(card.Price ?? string.Empty, PricePx, true).X;
        var tag = isShort ? KitPainter.TagSize(card.ShortWord!, m).X + 4 * unit : 0;
        p.Text(card.Price, new Rect2(x + coin + 3 * unit, y, Mathf.Max(1, words - coin - 3 * unit - tag), priceLine), PricePx, true, isShort ? UiTokens.Danger : UiTokens.Ink, what: "a shop card's price");
        if (isShort) p.Tag(card.ShortWord!, TagKind.Danger, new Vector2(x + coin + 3 * unit + priceWidth + 4 * unit, y + (priceLine - KitPainter.TagSize(card.ShortWord!, m).Y) / 2), m);
        if (card.Selected)
        {
            p.Piece(UiKeys.CellRing, rect, over: true);
            var side = 18 * unit;
            p.Piece(UiKeys.CellTick, new Rect2(rect.End.X - side + 6 * unit, rect.Position.Y - 6 * unit, side, side), over: true);
        }
    }

    private void PaintCell(KitPainter p, ItemCellView view, string? under, Rect2 rect)
    {
        var m = _metrics;
        var unit = (float)m.Px(1);
        if (view.Empty)
        {
            p.Piece(UiKeys.CellEmpty, rect);
            return;
        }
        p.Piece(UiKeys.CellNormal, rect);
        var icon = rect.Size.X * (float)(UiSizes.CellIcon.Normal / UiSizes.Cell.Normal);
        UiIcon.Paint(p, new Rect2(rect.Position + (rect.Size - new Vector2(icon, icon)) / 2, new Vector2(icon, icon)), view.IconKey, view.Name, view.Unusable, false);
        if (view.Count > 1) Badge(p, UiText.Grouped(view.Count), UiTokens.Ink, UiTokens.Cream, rect, right: true, bottom: true);
        if (view.Refine > 0) Badge(p, UiText.RefineMark(view.Refine), UiTokens.Sun, UiTokens.Ink, rect, right: false, bottom: false);
        if (view.Worn) Badge(p, UiText.CellWorn, UiTokens.Ok, UiTokens.White, rect, right: false, bottom: true);
        if (view.NoTrade)
        {
            var side = 16 * unit;
            var box = new Rect2(rect.End.X - side - unit, rect.Position.Y + unit, side, side);
            p.Piece(UiKeys.TagPill, box, UiTokens.Ink, over: true);
            p.Piece(UiKeys.Glyphs.NoTrade, box.Grow(-2 * unit), UiTokens.Cream, over: true);
        }
        if (view.Selected)
        {
            p.Piece(UiKeys.CellRing, rect, over: true);
            var side = 18 * unit;
            p.Piece(UiKeys.CellTick, new Rect2(rect.End.X - side + 6 * unit, rect.Position.Y - 6 * unit, side, side), over: true);
        }
        var line = view.Unusable && !string.IsNullOrEmpty(view.Caption) ? view.Caption : under;
        if (!string.IsNullOrEmpty(line))
        {
            // Under the cell, centred, and no wider than the cell and the gaps beside it.
            var room = _lineRoom;
            p.Text(line, new Rect2(rect.Position.X + (rect.Size.X - room) / 2, rect.End.Y + unit, room, _captionRoom - unit), SmallPx, true, UiTokens.Mute, HorizontalAlignment.Center,
                what: "the line under a cell");
        }
    }

    private void Badge(KitPainter p, string text, UiColor fill, UiColor colour, Rect2 cell, bool right, bool bottom)
    {
        var unit = (float)_metrics.Px(1);
        var size = KitPainter.Measure(text, SmallPx, true);
        var pad = 4 * unit;
        var height = KitPainter.LineHeight(SmallPx, true);
        var width = Mathf.Min(size.X + 2 * pad, cell.Size.X - 4 * unit);
        var box = new Rect2(right ? cell.End.X - width - 2 * unit : cell.Position.X + 2 * unit, bottom ? cell.End.Y - height - unit : cell.Position.Y + unit, width, height);
        p.Piece(UiKeys.TagPill, box, fill, over: true);
        p.Text(text, new Rect2(box.Position.X + pad, box.Position.Y, box.Size.X - 2 * pad, height), SmallPx, true, colour, what: "a cell's badge");
    }
}

/// <summary>
/// Filter chips (T-1046): a row of pills, one chosen, painted by one control with a touch target for each (at least the platform's minimum high). The chosen
/// chip is filled and has a tick; the others are outlined. They wrap to more rows where one row has no room. <see cref="Chosen"/> fires on a tap; the owner
/// calls <see cref="SetChips"/> with the new choice.
/// </summary>
public partial class KitChipBar : KitCanvas, IKitControl
{
    private readonly List<string> _words = new();
    private readonly List<Button> _buttons = new();
    private readonly List<Rect2> _rects = new();
    private KitMetrics _metrics = UiSkin.Current.Metrics;
    private int _chosen;
    private float _laidWidth = -1;

    /// <summary>An empty chip bar.</summary>
    public KitChipBar()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        Paint = PaintChips;
        Resized += () =>
        {
            if (Mathf.Abs(Size.X - _laidWidth) < 0.5f) return;
            Relayout();
        };
    }

    /// <summary>The player tapped the chip with this index.</summary>
    public event Action<int>? Chosen;

    /// <summary>The chips' touch targets, in order.</summary>
    public IReadOnlyList<Button> Buttons => _buttons;

    /// <summary>The chosen chip's index.</summary>
    public int Selected => _chosen;

    /// <summary>The words of the chip at <paramref name="index"/>.</summary>
    public string Words(int index) => _words[index];

    /// <summary>Shows these chips with one chosen. Nothing happens when nothing changed.</summary>
    public void SetChips(IReadOnlyList<string> words, int chosen)
    {
        var same = words.Count == _words.Count && chosen == _chosen;
        for (var i = 0; same && i < words.Count; i++) same = _words[i] == words[i];
        if (same) return;
        _words.Clear();
        for (var i = 0; i < words.Count; i++) _words.Add(words[i]);
        _chosen = chosen;
        while (_buttons.Count < _words.Count)
        {
            var at = _buttons.Count;
            var button = Target();
            button.Pressed += () => Chosen?.Invoke(at);
            _buttons.Add(button);
            _rects.Add(default);
        }
        Relayout();
    }

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        if (metrics.Same(_metrics)) return;
        _metrics = metrics;
        Relayout();
    }

    private int Px => _metrics.Font(UiTokens.SmallDp);
    private float Tick => (float)_metrics.Px(14);

    private float ChipWidth(int index) =>
        KitPainter.Measure(_words[index], Px, true).X + (float)_metrics.Px(24) + (index == _chosen ? Tick + (float)_metrics.Px(4) : 0);

    private void Relayout()
    {
        var width = Size.X;
        _laidWidth = width;
        var height = (float)_metrics.Target(44);
        var gap = (float)_metrics.Px(6);
        float x = 0, y = 0, widest = 0;
        for (var i = 0; i < _words.Count; i++)
        {
            var chip = Mathf.Max(ChipWidth(i), height);
            widest = Mathf.Max(widest, chip);
            if (x > 0 && x + chip > width + 0.5f)
            {
                x = 0;
                y += height + (float)_metrics.Px(4);
            }
            _rects[i] = new Rect2(x, y, chip, height);
            Put(_buttons[i], _rects[i]);
            x += chip + gap;
        }
        for (var i = _words.Count; i < _buttons.Count; i++) _buttons[i].Visible = false;
        var wanted = new Vector2(widest, _words.Count == 0 ? 0 : y + height);
        if (CustomMinimumSize != wanted) CustomMinimumSize = wanted;
        QueueRedraw();
    }

    private void PaintChips(KitPainter p, Rect2 window)
    {
        var pad = (float)_metrics.Px(12);
        for (var i = 0; i < _words.Count; i++)
        {
            var rect = _rects[i];
            var on = i == _chosen;
            // A pill a little lower than its touch target, as the tabs beside it are.
            var pill = rect.Grow(-(float)_metrics.Px(3));
            p.Piece(on ? UiKeys.TagPill : UiKeys.TagOutline, pill, UiTokens.Ink);
            var x = pill.Position.X + pad - (float)_metrics.Px(3);
            if (on)
            {
                p.Piece(UiKeys.Glyphs.Check, new Rect2(x, pill.Position.Y + (pill.Size.Y - Tick) / 2, Tick, Tick), UiTokens.Cream);
                x += Tick + (float)_metrics.Px(4);
            }
            p.Text(_words[i], new Rect2(x, pill.Position.Y, Mathf.Max(1, pill.End.X - x), pill.Size.Y), Px, true, on ? UiTokens.Cream : UiTokens.Ink, what: "a filter chip");
        }
    }
}

/// <summary>
/// The comparison block of a detail sheet as one painted control (T-1046): a heading ("Compared with what you wear: ..."), then a line for each stat: its
/// label, the value, an arrow up or down and the difference in words, in the colour that repeats them. The same lines as
/// <see cref="DetailSheet.SetComparisons"/> draws with four nodes a line; this one is a few draw calls whatever its length. Words wrap and are never cut.
/// </summary>
public partial class KitCompareView : KitCanvas, IKitControl
{
    private readonly List<KitComparison> _lines = new();
    private KitMetrics _metrics = UiSkin.Current.Metrics;
    private string _heading = string.Empty;
    private float _laidWidth = -1;
    private float _labelWidth, _valueWidth, _headHeight;
    private readonly List<float> _rowHeights = new();

    /// <summary>An empty comparison.</summary>
    public KitCompareView()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        Visible = false;
        Paint = PaintLines;
        Resized += () =>
        {
            if (Mathf.Abs(Size.X - _laidWidth) < 0.5f) return;
            Relayout();
        };
    }

    /// <summary>The lines shown.</summary>
    public IReadOnlyList<KitComparison> Lines => _lines;

    /// <summary>The heading shown.</summary>
    public string Heading => _heading;

    /// <summary>Shows a heading and lines; a null heading hides the block.</summary>
    public void Set(string? heading, IReadOnlyList<KitComparison> lines)
    {
        _heading = heading ?? string.Empty;
        _lines.Clear();
        if (heading is not null)
            for (var i = 0; i < lines.Count; i++) _lines.Add(lines[i]);
        Visible = heading is not null;
        Relayout();
    }

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        if (metrics.Same(_metrics)) return;
        _metrics = metrics;
        Relayout();
    }

    private float U(double dp) => (float)_metrics.Px(dp);
    private int Px => _metrics.Font(UiTokens.SmallDp);
    private int HeadPx => _metrics.Font(UiTokens.CaptionDp);
    private float Arrow => U(13);

    private float WordsLeft => _labelWidth + U(10) + _valueWidth + U(6) + Arrow + U(3);

    private void Relayout()
    {
        var width = Size.X;
        _laidWidth = width;
        _rowHeights.Clear();
        var height = 0f;
        if (Visible && width > 1)
        {
            _headHeight = _heading.Length == 0 ? 0 : KitPainter.Measure(_heading, HeadPx, true, width).Y + U(3);
            _labelWidth = _valueWidth = 0;
            foreach (var line in _lines)
            {
                _labelWidth = Mathf.Max(_labelWidth, KitPainter.Measure(line.Label, Px, true).X);
                _valueWidth = Mathf.Max(_valueWidth, KitPainter.Measure(line.Value, Px, true).X);
            }
            _labelWidth = Mathf.Min(_labelWidth, width * 0.35f);
            height = _headHeight;
            var room = Mathf.Max(1, width - WordsLeft);
            foreach (var line in _lines)
            {
                var row = Mathf.Max(KitPainter.LineHeight(Px, true), Mathf.Max(KitPainter.Measure(line.Words, Px, true, room).Y, KitPainter.Measure(line.Label, Px, true, _labelWidth).Y)) + U(3);
                _rowHeights.Add(row);
                height += row;
            }
        }
        var wanted = new Vector2(0, height);
        if (CustomMinimumSize != wanted) CustomMinimumSize = wanted;
        QueueRedraw();
    }

    private void PaintLines(KitPainter p, Rect2 window)
    {
        if (CustomMinimumSize.Y <= 0 || _rowHeights.Count != _lines.Count) return;
        if (_heading.Length > 0) p.Text(_heading, new Rect2(0, 0, Size.X, _headHeight), HeadPx, true, UiTokens.Mute, maxLines: 0, middle: false, what: "the comparison's heading");
        var y = _headHeight;
        var valueX = _labelWidth + U(10);
        var arrowX = valueX + _valueWidth + U(6);
        for (var i = 0; i < _lines.Count; i++)
        {
            var line = _lines[i];
            var row = _rowHeights[i];
            p.Text(line.Label, new Rect2(0, y, _labelWidth, row), Px, true, UiTokens.Mute, maxLines: 0, what: "a comparison's label");
            p.Text(line.Value, new Rect2(valueX, y, _valueWidth + 1, row), Px, true, UiTokens.Ink, what: "a comparison's value");
            var colour = line.Kind == CompareKind.Worse ? UiTokens.Danger : line.Kind == CompareKind.Better ? UiTokens.Ok : UiTokens.Mute;
            if (line.Kind != CompareKind.Same)
                p.Piece(line.Kind == CompareKind.Worse ? UiKeys.Glyphs.Down : UiKeys.Glyphs.Up, new Rect2(arrowX, y + (row - Arrow) / 2, Arrow, Arrow), colour);
            p.Text(line.Words, new Rect2(WordsLeft, y, Mathf.Max(1, Size.X - WordsLeft), row), Px, true, colour, maxLines: 0, what: "a comparison's words");
            y += row;
        }
    }
}
