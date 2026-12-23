using Game.Client.Core;
using Game.Client.Core.Items;
using Game.Client.Core.Ui;
using Game.Client.Core.Ui.Kit;
using Game.Client.Scene.Kit;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// The bag's doll (T-1046, ARCHITECTURE §7.4 "Bag"): a heading ("WORN · 8 of 10 slots"), a still of the player's own character with the name, level and job
/// under it, and the equipment slots with their names under them. One painted control (<see cref="KitCanvas"/>) with a touch target for each slot. A worn slot
/// shows the item's icon and refine mark; an empty slot is a dashed cell (a shape, not a colour); the picked slot has a ring and a tick. Where it is wide enough
/// the slots stand in two columns around the character; where it is not (the Worn page of a short screen) the character is a line at the top and the slots are
/// a grid under it. It draws again only when a view changed.
/// </summary>
public partial class EquipmentDoll : KitCanvas, IKitControl
{
    private readonly List<DollSlotView> _slots = new();
    private readonly List<string> _names = new();
    private readonly List<Button> _buttons = new();
    private readonly List<Rect2> _rects = new();
    private KitMetrics _metrics = UiSkin.Current.Metrics;
    private string _heading = string.Empty, _name = string.Empty, _identity = string.Empty;
    private Texture2D? _picture;
    private float _laidWidth = -1;
    private float _pitch, _side, _captionRoom, _headHeight;
    private Rect2 _pictureRect, _nameRect, _identityRect;
    private bool _around;

    /// <summary>An empty doll.</summary>
    public EquipmentDoll()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        Paint = PaintDoll;
        Resized += () =>
        {
            if (Mathf.Abs(Size.X - _laidWidth) < 0.5f) return;
            Relayout();
        };
    }

    /// <summary>The player tapped the slot with this index.</summary>
    public event Action<int>? Pressed;

    /// <summary>The slots' touch targets, in the slots' order.</summary>
    public IReadOnlyList<Button> Buttons => _buttons;

    /// <summary>The slots shown.</summary>
    public IReadOnlyList<DollSlotView> Slots => _slots;

    /// <summary>True when the slots stand around the character; false when they are a grid under it.</summary>
    public bool Around => _around;

    /// <summary>
    /// Shows the slots (with the name under each), the heading, the character's name and the line under it, and the still (null: the frame alone). Nothing
    /// happens when nothing changed.
    /// </summary>
    public void Set(IReadOnlyList<DollSlotView> slots, IReadOnlyList<string> names, string heading, string name, string identity, Texture2D? picture)
    {
        var same = slots.Count == _slots.Count && heading == _heading && name == _name && identity == _identity && ReferenceEquals(picture, _picture);
        for (var i = 0; same && i < slots.Count; i++) same = _slots[i].Equals(slots[i]) && _names[i] == names[i];
        if (same) return;
        var relayout = slots.Count != _slots.Count || name != _name || identity != _identity;
        for (var i = 0; !relayout && i < slots.Count; i++) relayout = _names[i] != names[i];
        _slots.Clear();
        _names.Clear();
        for (var i = 0; i < slots.Count; i++)
        {
            _slots.Add(slots[i]);
            _names.Add(names[i]);
        }
        _heading = heading;
        _name = name;
        _identity = identity;
        _picture = picture;
        while (_buttons.Count < _slots.Count)
        {
            var at = _buttons.Count;
            var button = Target();
            button.Pressed += () => Pressed?.Invoke(at);
            _buttons.Add(button);
            _rects.Add(default);
            relayout = true;
        }
        if (relayout) Relayout();
        else QueueRedraw();
    }

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        if (metrics.Same(_metrics)) return;
        _metrics = metrics;
        Relayout();
    }

    private float U(double dp) => (float)_metrics.Px(dp);
    private int CaptionPx => _metrics.Font(UiTokens.CaptionDp);
    private int NamePx => _metrics.Font(UiTokens.SmallDp);
    private float Margin => U(7);

    private void Relayout()
    {
        var m = _metrics;
        var width = Size.X;
        _laidWidth = width;
        _side = (float)m.Target(UiSizes.Cell);
        var gap = U(UiSizes.CellGap.For(m.Short));
        _captionRoom = KitPainter.LineHeight(CaptionPx, true) + U(2);
        _headHeight = KitPainter.LineHeight(CaptionPx, true) + U(4);
        var widest = 0f;
        for (var i = 0; i < _names.Count; i++) widest = Mathf.Max(widest, KitPainter.Measure(_names[i], CaptionPx, true).X);
        _pitch = Mathf.Max(_side + gap, widest + U(6));
        var count = _slots.Count;
        var rows = (count + 1) / 2;
        var rowHeight = _side + _captionRoom + gap;
        var top = _headHeight + Margin;
        var between = width - 2 * _pitch - Margin;
        // Around the character only where the longest word of the name and of the line under it has room between the two columns of slots.
        // On a short screen the two columns of five have no height: the grid under the character's line is the layout there.
        _around = count > 0 && !m.Short && between - 2 * gap >= Mathf.Max(U(72), Mathf.Max(WidestWord(_name, NamePx), WidestWord(_identity, CaptionPx)));
        float height;
        if (width < 1 || count == 0) height = 0;
        else if (_around)
        {
            for (var i = 0; i < count; i++)
            {
                var right = i >= rows;
                var x = (right ? width - Margin - _pitch : 0) + (_pitch - _side) / 2;
                _rects[i] = new Rect2(x, top + (right ? i - rows : i) * rowHeight, _side, _side);
            }
            var slotsHeight = rows * rowHeight - gap;
            var room = between - 2 * gap;
            var picture = Mathf.Min(room, U(150));
            var nameHeight = KitPainter.Measure(_name, NamePx, true, room).Y;
            var identityHeight = KitPainter.Measure(_identity, CaptionPx, true, room).Y;
            var block = picture + U(4) + nameHeight + U(2) + identityHeight;
            var y = top + Mathf.Max(0, (slotsHeight - block) / 2);
            var left = _pitch + gap;
            _pictureRect = new Rect2(left + (room - picture) / 2, y, picture, picture);
            _nameRect = new Rect2(left, _pictureRect.End.Y + U(4), room, nameHeight);
            _identityRect = new Rect2(left, _nameRect.End.Y + U(2), room, identityHeight);
            height = top + Mathf.Max(slotsHeight, block) + Margin;
        }
        else
        {
            // The character as a line at the top, the slots as a grid under it.
            var picture = _side;
            var room = Mathf.Max(1, width - picture - U(8));
            var nameHeight = KitPainter.Measure(_name, NamePx, true, room).Y;
            var identityHeight = KitPainter.Measure(_identity, CaptionPx, true, room).Y;
            _pictureRect = new Rect2(0, _headHeight, picture, picture);
            var words = nameHeight + U(2) + identityHeight;
            var wordsTop = _headHeight + Mathf.Max(0, (picture - words) / 2);
            _nameRect = new Rect2(picture + U(8), wordsTop, room, nameHeight);
            _identityRect = new Rect2(picture + U(8), _nameRect.End.Y + U(2), room, identityHeight);
            var gridTop = _headHeight + Mathf.Max(picture, words) + Margin + U(4);
            var columns = Math.Max(1, (int)Mathf.Floor((width - Margin) / _pitch));
            for (var i = 0; i < count; i++)
                _rects[i] = new Rect2(i % columns * _pitch + (_pitch - _side) / 2, gridTop + i / columns * rowHeight, _side, _side);
            height = gridTop + (count + columns - 1) / columns * rowHeight - gap + Margin;
        }
        for (var i = 0; i < _buttons.Count; i++)
        {
            if (i < count && width >= 1) Put(_buttons[i], _rects[i]);
            else _buttons[i].Visible = false;
        }
        var wanted = new Vector2(0, height);
        if (CustomMinimumSize != wanted) CustomMinimumSize = wanted;
        QueueRedraw();
    }

    private static float WidestWord(string text, int px)
    {
        var widest = 0f;
        foreach (var word in text.Split(' ')) widest = Mathf.Max(widest, KitPainter.Measure(word, px, true).X);
        return widest;
    }

    /// <summary>What does not fit: words cut in the last draw, and a slot smaller than the platform's touch minimum.</summary>
    public new void FindProblems(List<string> into, string where)
    {
        if (!IsVisibleInTree()) return;
        base.FindProblems(into, where);
        var minimum = (float)(TouchTargetRules.MinTarget(_metrics.Platform) * _metrics.UnitsPerDp) - 0.6f;
        if (_slots.Count > 0 && _side < minimum) into.Add($"{where}: a slot is {_side:0}, under the touch minimum {minimum:0}");
    }

    private void PaintDoll(KitPainter p, Rect2 window)
    {
        if (_slots.Count == 0 || Size.X < 1) return;
        var unit = U(1);
        p.Text(_heading, new Rect2(0, 0, Size.X, _headHeight), CaptionPx, true, UiTokens.Mute, what: "the doll's heading");
        p.Piece(UiKeys.CellNormal, _pictureRect);
        if (_picture is not null) p.Picture(_picture, _pictureRect.Grow(-2 * unit), Colors.White);
        var align = _around ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        p.Text(_name, _nameRect, NamePx, true, UiTokens.Ink, align, maxLines: 0, middle: false, what: "the doll's name");
        p.Text(_identity, _identityRect, CaptionPx, true, UiTokens.Mute, align, maxLines: 0, middle: false, what: "the doll's level and job");
        for (var i = 0; i < _slots.Count; i++)
        {
            var slot = _slots[i];
            var rect = _rects[i];
            if (rect.End.Y < window.Position.Y || rect.Position.Y > window.End.Y) continue;
            if (!slot.Worn) p.Piece(UiKeys.CellEmpty, rect);
            else
            {
                p.Piece(UiKeys.CellNormal, rect);
                var icon = rect.Size.X * (float)(UiSizes.CellIcon.Normal / UiSizes.Cell.Normal);
                UiIcon.Paint(p, new Rect2(rect.Position + (rect.Size - new Vector2(icon, icon)) / 2, new Vector2(icon, icon)), slot.IconKey, slot.Name, false, false);
                if (slot.Refine > 0)
                {
                    var mark = UiText.RefineMark(slot.Refine);
                    var size = KitPainter.Measure(mark, CaptionPx, true);
                    var pad = 4 * unit;
                    var badge = new Rect2(rect.Position.X + 2 * unit, rect.Position.Y + unit, Mathf.Min(size.X + 2 * pad, rect.Size.X - 4 * unit), KitPainter.LineHeight(CaptionPx, true));
                    p.Piece(UiKeys.TagPill, badge, UiTokens.Sun, over: true);
                    p.Text(mark, new Rect2(badge.Position.X + pad, badge.Position.Y, badge.Size.X - 2 * pad, badge.Size.Y), CaptionPx, true, UiTokens.Ink, what: "a slot's refine mark");
                }
            }
            if (slot.Selected)
            {
                p.Piece(UiKeys.CellRing, rect, over: true);
                var tick = 18 * unit;
                p.Piece(UiKeys.CellTick, new Rect2(rect.End.X - tick + 6 * unit, rect.Position.Y - 6 * unit, tick, tick), over: true);
            }
            p.Text(_names[i], new Rect2(rect.Position.X + (rect.Size.X - _pitch) / 2, rect.End.Y + unit, _pitch, _captionRoom - unit), CaptionPx, true, UiTokens.Mute, HorizontalAlignment.Center,
                what: "a slot's name");
        }
    }
}

/// <summary>
/// The bag's footer (T-1046): "Bag 19 / 100" (with the word Full when no entry is free), the weight bar with the carried weight out of the limit, the money
/// after the coin glyph, and under them the weight state in words while it limits anything. One painted control: a handful of draw calls where a row of
/// labels, a bar and glyphs costs one each. The bar is the striped one while heavy (a shape, not a colour alone). On one line where it is wide enough; else
/// the count and the money on the first line and the weight on the second.
/// </summary>
public partial class BagFooter : KitCanvas, IKitControl
{
    private KitMetrics _metrics = UiSkin.Current.Metrics;
    private string _count = string.Empty, _weight = string.Empty, _load = string.Empty, _money = string.Empty;
    private double _fraction;
    private bool _heavy;
    private float _laidWidth = -1;
    private Rect2 _countRect, _weightRect, _moneyRect, _loadRect;

    /// <summary>An empty footer.</summary>
    public BagFooter()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        Paint = PaintFooter;
        Resized += () =>
        {
            if (Mathf.Abs(Size.X - _laidWidth) < 0.5f) return;
            Relayout();
        };
    }

    /// <summary>The words shown: the count, the weight, the weight state (for the scripted run).</summary>
    public string Words => _count + " | " + _weight + " | " + _load;

    /// <summary>Shows the count, how full the weight bar is, whether it is the striped one, the weight in numbers, the weight state in words (empty for none) and the money.</summary>
    public void Set(string count, double fraction, bool heavy, string weight, string load, long money)
    {
        var amount = UiText.Grouped(money);
        if (count == _count && Math.Abs(fraction - _fraction) < 1e-6 && heavy == _heavy && weight == _weight && load == _load && amount == _money) return;
        (_count, _fraction, _heavy, _weight, _load, _money) = (count, fraction, heavy, weight, load, amount);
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
    private int WordPx => _metrics.Font(UiTokens.CaptionDp);
    private string Word => _metrics.Short ? string.Empty : UiText.WeightLabel;

    private void Relayout()
    {
        var width = Size.X;
        _laidWidth = width;
        var line = KitPainter.LineHeight(Px, true) + U(1);
        var gap = U(12);
        var count = KitPainter.Measure(_count, Px, true).X;
        var money = U(16 + 3) + KitPainter.Measure(_money, Px, true).X;
        var word = Word.Length > 0 ? KitPainter.Measure(Word, WordPx, true).X + U(4) : 0;
        var weight = U(16 + 4) + word + U(56 + 6) + KitPainter.Measure(_weight, Px, true).X;
        float height;
        if (width < 1) height = 0;
        else if (count + gap + weight + gap + money <= width)
        {
            _countRect = new Rect2(0, 0, count, line);
            _moneyRect = new Rect2(width - money, 0, money, line);
            _weightRect = new Rect2(count + gap, 0, width - money - gap - count - gap, line);
            height = line;
        }
        else if (count + gap + money <= width)
        {
            _countRect = new Rect2(0, 0, count, line);
            _moneyRect = new Rect2(width - money, 0, money, line);
            _weightRect = new Rect2(0, line, width, line);
            height = 2 * line;
        }
        else
        {
            _countRect = new Rect2(0, 0, width, line);
            _weightRect = new Rect2(0, line, width, line);
            _moneyRect = new Rect2(0, 2 * line, width, line);
            height = 3 * line;
        }
        if (_load.Length > 0 && width >= 1)
        {
            var words = KitPainter.Measure(_load, WordPx, true, width).Y;
            _loadRect = new Rect2(0, height + U(2), width, words);
            height += U(2) + words;
        }
        var wanted = new Vector2(0, height);
        if (CustomMinimumSize != wanted) CustomMinimumSize = wanted;
        QueueRedraw();
    }

    private void PaintFooter(KitPainter p, Rect2 window)
    {
        if (Size.X < 1 || _count.Length == 0) return;
        p.Text(_count, _countRect, Px, true, UiTokens.Ink, what: "the bag's count");
        // The weight: the glyph, the word, the bar as wide as is left, the numbers.
        var glyph = U(16);
        var x = _weightRect.Position.X;
        var y = _weightRect.Position.Y;
        var high = _weightRect.Size.Y;
        p.Piece(UiKeys.Glyphs.Weight, new Rect2(x, y + (high - glyph) / 2, glyph, glyph), UiTokens.Ink);
        x += glyph + U(4);
        if (Word.Length > 0)
        {
            var word = KitPainter.Measure(Word, WordPx, true).X;
            p.Text(Word, new Rect2(x, y, word + 1, high), WordPx, true, UiTokens.Mute, what: "the weight's word");
            x += word + U(4);
        }
        var numbers = KitPainter.Measure(_weight, Px, true).X;
        var bar = new Rect2(x, y + (high - U(UiSizes.Bar.Normal)) / 2, Mathf.Max(1, _weightRect.End.X - numbers - U(6) - x), U(UiSizes.Bar.Normal));
        p.Piece(UiKeys.BarTrack, bar, fitHeight: true);
        var inner = bar.Grow(-U(2));
        if (_fraction > 0 && inner.Size.X > 0 && inner.Size.Y > 0)
            p.Piece(_heavy ? UiKeys.BarHeavy : UiKeys.BarWeight, new Rect2(inner.Position, new Vector2(Mathf.Max(Mathf.Min(inner.Size.Y, inner.Size.X), inner.Size.X * (float)_fraction), inner.Size.Y)), fitHeight: true);
        p.Text(_weight, new Rect2(_weightRect.End.X - numbers, y, numbers + 1, high), Px, true, UiTokens.Ink, what: "the bag's weight");
        // The money.
        p.Piece(UiKeys.Glyphs.Coin, new Rect2(_moneyRect.Position.X, _moneyRect.Position.Y + (_moneyRect.Size.Y - glyph) / 2, glyph, glyph), UiTokens.Ink);
        p.Text(_money, new Rect2(_moneyRect.Position.X + U(19), _moneyRect.Position.Y, Mathf.Max(1, _moneyRect.Size.X - U(19)), _moneyRect.Size.Y), Px, true, UiTokens.Ink, what: "the bag's money");
        if (_load.Length > 0) p.Text(_load, _loadRect, WordPx, true, UiTokens.WarnText, maxLines: 0, middle: false, what: "the weight state");
    }
}
