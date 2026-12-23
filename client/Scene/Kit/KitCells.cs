using Game.Client.Core;
using Game.Client.Core.Ui.Kit;
using Godot;

namespace Game.Client.Scene.Kit;

/// <summary>
/// An item cell (T-1046): the icon, the count at the bottom right, the refine level at the top left, "Worn" at the bottom left, the cannot-trade glyph at the top
/// right; a ring and a tick when chosen; a grey icon with words under it when it cannot be used; dashed when empty. The whole cell is one touch target, never under
/// the minimum. It is a button: connect <c>Pressed</c>. Fill it with <see cref="Set"/>; it draws again only when the view changes.
/// The words under an unusable cell hang below it: a grid of cells leaves <see cref="CaptionRoomDp"/> between its rows when it shows such cells.
/// </summary>
public partial class ItemCell : Button, IKitControl
{
    /// <summary>The room, in dp at 100%, the words under an unusable cell take below the cell.</summary>
    public const double CaptionRoomDp = 16;

    private ItemCellView _view;
    private IReadOnlyList<KitMark> _marks = Array.Empty<KitMark>();
    private Texture2D? _texture;
    private string _letter = string.Empty;
    private string _count = string.Empty;
    private string _refine = string.Empty;
    private float _unit = 1;
    private float _icon = 48;
    private int _smallPx = 12;
    private int _letterPx = 24;

    /// <summary>An empty cell.</summary>
    public ItemCell()
    {
        ThemeTypeVariation = KitStyle.Bare;
        FocusMode = FocusModeEnum.None;
        _view.Empty = true;
        _marks = KitMarks.Of(_view);
        ApplyScale(UiSkin.Current.Metrics);
    }

    /// <summary>What the cell shows now.</summary>
    public ItemCellView View => _view;

    /// <summary>The marks drawn now (for tests of the scripted runs).</summary>
    public IReadOnlyList<KitMark> Marks => _marks;

    /// <summary>Shows a view. Nothing happens when it equals the one shown.</summary>
    public void Set(ItemCellView view)
    {
        if (_view.Equals(view)) return;
        if (view.Count != _view.Count) _count = view.Count > 1 ? UiText.Grouped(view.Count) : string.Empty;
        if (view.Refine != _view.Refine) _refine = view.Refine > 0 ? UiText.RefineMark(view.Refine) : string.Empty;
        if (view.IconKey != _view.IconKey) _texture = UiSkin.Current.Icon(view.IconKey);
        if (view.Name != _view.Name) _letter = string.IsNullOrEmpty(view.Name) ? string.Empty : view.Name.Substring(0, char.IsHighSurrogate(view.Name[0]) && view.Name.Length > 1 ? 2 : 1).ToUpperInvariant();
        _view = view;
        _marks = KitMarks.Of(view);
        QueueRedraw();
    }

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        var side = (float)metrics.Target(UiSizes.Cell);
        CustomMinimumSize = new Vector2(side, side);
        _icon = side * (float)(UiSizes.CellIcon.Normal / UiSizes.Cell.Normal);
        _unit = (float)metrics.Px(1);
        _smallPx = metrics.Font(UiTokens.CaptionDp);
        _letterPx = Math.Max(8, (int)Math.Round(_icon * 0.5));
        QueueRedraw();
    }

    /// <inheritdoc />
    public override void _Draw()
    {
        var skin = UiSkin.Current;
        var all = new Rect2(Vector2.Zero, Size);
        if (_view.Empty)
        {
            skin.Draw(this, UiKeys.CellEmpty, all);
            return;
        }
        skin.Draw(this, UiKeys.CellNormal, all);
        var icon = new Rect2((Size - new Vector2(_icon, _icon)) / 2, new Vector2(_icon, _icon));
        var font = skin.Bold;
        if (_texture is not null)
        {
            DrawTextureRect(_texture, icon, false, _view.Unusable ? new Color(0.62f, 0.6f, 0.68f, 0.5f) : Colors.White);
        }
        else if (_letter.Length > 0)
        {
            var size = font.GetStringSize(_letter, HorizontalAlignment.Left, -1, _letterPx);
            DrawString(font, icon.Position + new Vector2((_icon - size.X) / 2, (_icon - font.GetHeight(_letterPx)) / 2 + font.GetAscent(_letterPx)), _letter, HorizontalAlignment.Left, -1, _letterPx,
                UiSkin.C(_view.Unusable ? UiTokens.Soot : UiTokens.Ink));
        }
        // Two passes, so a cell is at most four batches whatever marks it has: its frame, its icon, every piece from the atlas, then every word. Drawn mark by
        // mark, each pill and its number would be a draw call of their own (the atlas and the font are different textures).
        foreach (var mark in _marks)
        {
            switch (mark)
            {
                case KitMark.CountNumber:
                    Pill(font, _count, UiTokens.Ink, right: true, bottom: true);
                    break;
                case KitMark.RefineNumber:
                    Pill(font, _refine, UiTokens.Sun, right: false, bottom: false);
                    break;
                case KitMark.WornWord:
                    Pill(font, UiText.CellWorn, UiTokens.Ok, right: false, bottom: true);
                    break;
                case KitMark.NoTradeGlyph:
                {
                    var side = 16 * _unit;
                    var box = new Rect2(Size.X - side - _unit, _unit, side, side);
                    skin.Draw(this, UiKeys.TagPill, box, UiSkin.C(UiTokens.Ink));
                    skin.Draw(this, UiKeys.Glyphs.NoTrade, box.Grow(-2 * _unit), UiSkin.C(UiTokens.Cream));
                    break;
                }
                case KitMark.Ring:
                    skin.Draw(this, UiKeys.CellRing, all);
                    break;
                case KitMark.Tick:
                {
                    var side = 18 * _unit;
                    skin.Draw(this, UiKeys.CellTick, new Rect2(Size.X - side + 6 * _unit, -6 * _unit, side, side));
                    break;
                }
            }
        }
        foreach (var mark in _marks)
        {
            switch (mark)
            {
                case KitMark.CountNumber:
                    Words(font, _count, UiTokens.Cream, right: true, bottom: true);
                    break;
                case KitMark.RefineNumber:
                    Words(font, _refine, UiTokens.Ink, right: false, bottom: false);
                    break;
                case KitMark.WornWord:
                    Words(font, UiText.CellWorn, UiTokens.White, right: false, bottom: true);
                    break;
                case KitMark.CaptionWords:
                    if (!string.IsNullOrEmpty(_view.Caption))
                    {
                        // Under the cell, centred, and no wider than the cell and the gaps beside it.
                        var room = Size.X + 2 * (float)UiSizes.CellGap.Normal * _unit;
                        DrawString(font, new Vector2((Size.X - room) / 2, Size.Y + font.GetAscent(_smallPx) + _unit), _view.Caption, HorizontalAlignment.Center, room, _smallPx, UiSkin.C(UiTokens.Mute));
                    }
                    break;
            }
        }
    }

    private Rect2 BadgeBox(Font font, string text, bool right, bool bottom)
    {
        var size = font.GetStringSize(text, HorizontalAlignment.Left, -1, _smallPx);
        var pad = 4 * _unit;
        var height = font.GetHeight(_smallPx);
        var width = Mathf.Min(size.X + 2 * pad, Size.X - 4 * _unit);
        return new Rect2(right ? Size.X - width - 2 * _unit : 2 * _unit, bottom ? Size.Y - height - _unit : _unit, width, height);
    }

    private void Pill(Font font, string text, UiColor fill, bool right, bool bottom)
    {
        if (text.Length > 0) UiSkin.Current.Draw(this, UiKeys.TagPill, BadgeBox(font, text, right, bottom), UiSkin.C(fill));
    }

    private void Words(Font font, string text, UiColor colour, bool right, bool bottom)
    {
        if (text.Length == 0) return;
        var box = BadgeBox(font, text, right, bottom);
        var pad = 4 * _unit;
        DrawString(font, new Vector2(box.Position.X + pad, box.Position.Y + font.GetAscent(_smallPx)), text, HorizontalAlignment.Left, box.Size.X - 2 * pad, _smallPx, UiSkin.C(colour));
    }
}

/// <summary>
/// A list row (T-1046): an icon, a name that wraps, tags, and a value at the right. Chosen, it has a navy ring; locked, a dashed frame, a grey icon and a
/// padlock. The whole row is one touch target. It is a button: connect <c>Pressed</c>. Its parts are made once and updated in place.
/// </summary>
public partial class ListRow : Button, IKitControl
{
    private readonly MarginContainer _pad = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly HBoxContainer _row = Kit.Row();
    private readonly UiIcon _icon = new(UiSizes.RowIcon.Normal);
    private readonly Label _name = Kit.Text(KitStyle.BodyBold, wrap: true);
    private readonly HBoxContainer _tags = Kit.Row();
    private readonly UiGlyph _lock = new(UiKeys.Glyphs.Lock, UiTokens.Mute, 18) { Visible = false };
    private readonly Label _value = Kit.Text(KitStyle.Number);
    private readonly List<Tag> _tagPool = new();
    private RowState _state;
    private float _minHeight = 56;

    /// <summary>An empty row.</summary>
    public ListRow()
    {
        ThemeTypeVariation = KitStyle.Bare;
        FocusMode = FocusModeEnum.None;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        UiSkin.OnPaper(this);
        _pad.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_pad);
        _pad.AddChild(_row);
        _icon.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _lock.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _value.Visible = false;
        _row.AddChild(_icon);
        _row.AddChild(_name);
        _row.AddChild(_tags);
        _row.AddChild(_lock);
        _row.AddChild(_value);
        _pad.MinimumSizeChanged += Fit;
        ApplyScale(UiSkin.Current.Metrics);
    }

    /// <summary>The row's state. Each state other than normal has a shape or a glyph, not only a colour (<see cref="KitMarks.Of(RowState)"/>).</summary>
    public RowState State
    {
        get => _state;
        set
        {
            if (_state == value) return;
            _state = value;
            _icon.Greyed = value == RowState.Locked;
            _lock.Visible = value == RowState.Locked;
            QueueRedraw();
        }
    }

    /// <summary>The name's label (for the layout check).</summary>
    public Label NameLabel => _name;

    /// <summary>The value's label (for the layout check).</summary>
    public Label ValueLabel => _value;

    /// <summary>Where the caller may add controls of its own after the tags (a <see cref="CoinAmount"/>, <see cref="Pips"/>).</summary>
    public HBoxContainer Extras => _tags;

    /// <summary>Shows an icon (with the name as its letter fallback), a name and a value at the right; an empty or null value hides it.</summary>
    public void Set(string? iconKey, string name, string? value = null)
    {
        _icon.SetIcon(iconKey, name);
        _icon.Visible = iconKey is not null;
        if (_name.Text != name) _name.Text = name;
        var shown = value ?? string.Empty;
        if (_value.Text != shown) _value.Text = shown;
        _value.Visible = shown.Length > 0;
    }

    /// <summary>Shows these tags, in order. Tags are reused; a tag whose words are empty or null is hidden.</summary>
    public void SetTags(params (string? Text, TagKind Kind)[] tags)
    {
        for (var i = 0; i < tags.Length || i < _tagPool.Count; i++)
        {
            if (i >= _tagPool.Count)
            {
                var made = new Tag();
                _tagPool.Add(made);
                _tags.AddChild(made);
                _tags.MoveChild(made, i);
            }
            var tag = _tagPool[i];
            var on = i < tags.Length && !string.IsNullOrEmpty(tags[i].Text);
            tag.Visible = on;
            if (!on) continue;
            if (tag.Text != tags[i].Text) tag.Text = tags[i].Text;
            tag.Kind = tags[i].Kind;
        }
    }

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        _minHeight = (float)metrics.Target(UiSizes.Row);
        _icon.SizeDp = UiSizes.RowIcon.For(metrics.Short);
        var gap = Mathf.RoundToInt((float)metrics.Px(UiSizes.RowGap));
        _row.AddThemeConstantOverride("separation", gap);
        _tags.AddThemeConstantOverride("separation", Mathf.RoundToInt((float)metrics.Px(4)));
        var side = Mathf.RoundToInt((float)metrics.Px(10));
        var edge = Mathf.RoundToInt((float)metrics.Px(4));
        _pad.AddThemeConstantOverride("margin_left", side);
        _pad.AddThemeConstantOverride("margin_right", side);
        _pad.AddThemeConstantOverride("margin_top", edge);
        _pad.AddThemeConstantOverride("margin_bottom", edge);
        Fit();
        QueueRedraw();
    }

    // The row is as high as its parts need (a name on two lines), and never lower than the row height. A button's own minimum size cannot be overridden from
    // code, so the size its parts need is given to it as its custom minimum.
    private void Fit()
    {
        var inner = _pad.GetCombinedMinimumSize();
        var wanted = new Vector2(inner.X, Mathf.Max(inner.Y, _minHeight));
        if (CustomMinimumSize != wanted) CustomMinimumSize = wanted;
    }

    /// <inheritdoc />
    public override void _Draw()
    {
        var skin = UiSkin.Current;
        var all = new Rect2(Vector2.Zero, Size);
        skin.Draw(this, _state == RowState.Locked ? UiKeys.RowLocked : UiKeys.RowNormal, all);
        if (_state == RowState.Selected) skin.Draw(this, UiKeys.CellRing, all);
    }
}
