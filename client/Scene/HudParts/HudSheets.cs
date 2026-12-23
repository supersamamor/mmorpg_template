using System.Collections.Generic;
using Game.Client.Core;
using Game.Client.Core.Ui;
using Game.Client.Core.Ui.Kit;
using Game.Client.Scene.Kit;
using Godot;

namespace Game.Client.Scene.HudParts;

/// <summary>
/// The Menu sheet (T-1046, design D-1045 "The menu"): one sheet of large tiles, each a glyph over a word, for every panel the HUD's old row of buttons reached; a
/// count on a tile says something waits there. Under the tiles the connection in words, and Log out apart in the danger style (the HUD asks once more). It
/// covers the safe area with a veil; a touch on the veil closes it. The tiles scroll where a small screen at a large scale cannot hold them all.
/// </summary>
public partial class MenuSheet : Control, IKitControl
{
    private readonly PanelContainer _panel = new() { MouseFilter = MouseFilterEnum.Stop };
    private readonly VBoxContainer _column = Kit.Kit.Column();
    private readonly PanelContainer _bar = new() { ThemeTypeVariation = KitStyle.TitleBar, MouseFilter = MouseFilterEnum.Ignore };
    private readonly HBoxContainer _barRow = Kit.Kit.Row();
    private readonly UiGlyph _glyph = new(UiKeys.Glyphs.Menu, UiTokens.Ink, 22);
    private readonly Label _title = Kit.Kit.Text(KitStyle.PanelTitle, UiText.Menu);
    private readonly KitButton _close = new(UiText.Close, ButtonKind.Secondary, ButtonSize.Small, UiKeys.Glyphs.X);
    private readonly ScrollContainer _scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, MouseFilter = MouseFilterEnum.Pass };
    private readonly MarginContainer _margin = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly GridContainer _grid = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly MarginContainer _footMargin = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly HBoxContainer _foot = Kit.Kit.Row();
    private readonly Label _connection = Kit.Kit.Text(KitStyle.Caption);
    private readonly KitButton _logout = new(UiText.Logout, ButtonKind.Danger, ButtonSize.Small, UiKeys.Glyphs.Door);
    private readonly Dictionary<MenuTile, Button> _tiles = new();
    private readonly MenuTilesCanvas _canvas = new();

    /// <summary>A closed sheet. Add it under the HUD's safe-area root, over the HUD's parts.</summary>
    public MenuSheet()
    {
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsPreset(LayoutPreset.FullRect);
        UiSkin.OnPaper(_panel);
        _panel.AddThemeStyleboxOverride("panel", UiSkin.Current.Box(UiKeys.PanelFrame, 3, 3, 5, 6));
        AddChild(_panel);
        _panel.AddChild(_column);
        _column.AddThemeConstantOverride("separation", 0);
        _column.AddChild(_bar);
        _bar.AddChild(_barRow);
        _glyph.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _title.ClipText = true;
        _close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _barRow.AddChild(_glyph);
        _barRow.AddChild(_title);
        _barRow.AddChild(_close);
        _scroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        _column.AddChild(_scroll);
        _scroll.AddChild(_margin);
        _margin.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _margin.AddChild(_grid);
        // The tiles draw nothing themselves: one canvas over the grid paints every face, glyph, word and count, so the open sheet is a few draw calls and not
        // three a tile (ARCHITECTURE §9).
        foreach (var tile in MenuTiles.All)
        {
            var button = new Button { ThemeTypeVariation = KitStyle.Bare, FocusMode = FocusModeEnum.None };
            var pressed = tile;
            button.Pressed += () => TilePressed?.Invoke(pressed);
            button.ButtonDown += _canvas.QueueRedraw;
            button.ButtonUp += _canvas.QueueRedraw;
            _grid.AddChild(button);
            _tiles[tile] = button;
            _canvas.Add(tile, button);
        }
        _margin.AddChild(_canvas);
        _column.AddChild(_footMargin);
        _footMargin.AddChild(_foot);
        _connection.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _connection.ClipText = true;
        _connection.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _connection.VerticalAlignment = VerticalAlignment.Center;
        _foot.AddChild(_connection);
        _foot.AddChild(_logout);
        _close.Pressed += () => CloseRequested?.Invoke();
        _logout.Pressed += () => LogoutPressed?.Invoke();
        ApplyScale(UiSkin.Current.Metrics);
    }

    /// <summary>A tile was tapped.</summary>
    public event Action<MenuTile>? TilePressed;

    /// <summary>Close, or the veil, was tapped.</summary>
    public event Action? CloseRequested;

    /// <summary>Log out was tapped (the HUD asks once more before anything is sent).</summary>
    public event Action? LogoutPressed;

    /// <summary>True while it is shown.</summary>
    public bool Open => Visible;

    /// <summary>The sheet's panel (for the list of controls that block the world).</summary>
    public Control Panel => _panel;

    /// <summary>The Close button.</summary>
    public KitButton CloseButton => _close;

    /// <summary>The Log out button.</summary>
    public KitButton LogoutButton => _logout;

    /// <summary>The footer's words (for the scripted runs).</summary>
    public string Footer => _connection.Text;

    /// <summary>A tile's button (the scripted runs press it).</summary>
    public Button Tile(MenuTile tile) => _tiles[tile];

    /// <summary>Every tile's button.</summary>
    public IEnumerable<Button> Tiles => _tiles.Values;

    /// <summary>The count on a tile; 0 for none.</summary>
    public void SetCount(MenuTile tile, int count) => _canvas.SetCount(tile, count);

    /// <summary>The count a tile shows (for the scripted runs).</summary>
    public int CountOf(MenuTile tile) => _canvas.CountOf(tile);

    /// <summary>Switches a tile off (the map with no picture) or on again.</summary>
    public void SetOff(MenuTile tile, bool off)
    {
        var button = _tiles[tile];
        if (button.Disabled == off) return;
        button.Disabled = off;
        _canvas.QueueRedraw();
    }

    /// <summary>The footer: the connection in words.</summary>
    public void SetFooter(string words)
    {
        if (_connection.Text != words) _connection.Text = words;
    }

    /// <inheritdoc />
    public override void _GuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton { Pressed: true } or InputEventScreenTouch { Pressed: true })
        {
            AcceptEvent();
            CloseRequested?.Invoke();
        }
    }

    /// <inheritdoc />
    public override void _Draw() => DrawRect(new Rect2(Vector2.Zero, Size), new Color(HudInk.Ink.R, HudInk.Ink.G, HudInk.Ink.B, 0.35f));

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        int Px(double dp) => Mathf.RoundToInt((float)metrics.Px(dp));
        var edge = (float)metrics.Px(metrics.Short ? 8 : 12);
        var pad = Px(12);
        var gap = Px(metrics.Short ? 6 : 8);
        var tile = (float)metrics.Target(metrics.Short ? 64 : 76);
        var room = (float)metrics.SafeWidth - 2 * edge - 2 * pad - (float)metrics.Px(10);
        var columns = MenuTiles.Columns(room, tile, gap, metrics.Short ? 7 : 4);
        var rows = (MenuTiles.All.Count + columns - 1) / columns;
        _grid.Columns = columns;
        _grid.AddThemeConstantOverride("h_separation", gap);
        _grid.AddThemeConstantOverride("v_separation", gap);
        foreach (var name in new[] { "margin_left", "margin_top", "margin_right", "margin_bottom" })
        {
            _margin.AddThemeConstantOverride(name, pad);
            _footMargin.AddThemeConstantOverride(name, name == "margin_top" ? 0 : pad);
        }
        _bar.CustomMinimumSize = new Vector2(0, (float)metrics.Px(metrics.Short ? 44 : 48));
        _barRow.AddThemeConstantOverride("separation", Px(8));
        _foot.AddThemeConstantOverride("separation", Px(8));
        foreach (var button in _tiles.Values) button.CustomMinimumSize = new Vector2(tile, tile);
        _canvas.ApplyScale(metrics);
        // The panel: at the top right, as wide as its columns; as tall as its rows where the safe area holds them, else the tiles scroll.
        var width = columns * tile + (columns - 1) * gap + 2 * pad + (float)metrics.Px(10);
        var tilesHeight = rows * tile + (rows - 1) * gap + 2 * pad;
        var fixedHeight = _bar.CustomMinimumSize.Y + (float)metrics.Target(UiSizes.ButtonSmall) + pad + (float)metrics.Px(12);
        var height = Mathf.Min(tilesHeight + fixedHeight, (float)metrics.SafeHeight - 2 * edge);
        _scroll.CustomMinimumSize = new Vector2(0, Mathf.Max((float)metrics.Target(48), height - fixedHeight));
        _panel.CustomMinimumSize = new Vector2(width, 0);
        _panel.Position = new Vector2((float)metrics.SafeWidth - edge - width, edge);
        _panel.Size = new Vector2(width, height);
    }
}

/// <summary>
/// The Menu sheet's tiles as one drawing (T-1046, ARCHITECTURE §9): every tile's face on its hard shadow, then every glyph, then every word and count. The tiles
/// themselves are buttons that draw nothing; this lies over their grid and takes no touch. It draws only when a tile is pressed, a count changes or the scale does.
/// </summary>
public partial class MenuTilesCanvas : Control
{
    private sealed class Tile
    {
        public MenuTile Id;
        public Button Button = null!;
        public readonly TextParagraph Word = new() { Alignment = HorizontalAlignment.Center };
        public readonly TextLine Count = new();
        public int Shown;
    }

    private readonly List<Tile> _tiles = new();
    private KitMetrics _metrics = KitMetrics.Default;

    /// <summary>An empty canvas.</summary>
    public MenuTilesCanvas()
    {
        MouseFilter = MouseFilterEnum.Ignore;
    }

    internal void Add(MenuTile id, Button button)
    {
        var tile = new Tile { Id = id, Button = button };
        button.Resized += QueueRedraw;
        button.ItemRectChanged += QueueRedraw;
        _tiles.Add(tile);
    }

    internal void SetCount(MenuTile id, int count)
    {
        foreach (var tile in _tiles)
        {
            if (tile.Id != id || tile.Shown == count) continue;
            tile.Shown = count;
            Shape(tile);
            QueueRedraw();
        }
    }

    internal int CountOf(MenuTile id)
    {
        foreach (var tile in _tiles)
            if (tile.Id == id) return tile.Shown;
        return 0;
    }

    internal void ApplyScale(KitMetrics metrics)
    {
        _metrics = metrics;
        foreach (var tile in _tiles) Shape(tile);
        QueueRedraw();
    }

    private void Shape(Tile tile)
    {
        var skin = UiSkin.Current;
        var side = tile.Button.CustomMinimumSize.X;
        tile.Word.Clear();
        tile.Word.Width = Mathf.Max(1, side - (float)_metrics.Px(6));
        tile.Word.AddString(MenuTiles.Word(tile.Id), skin.Bold, _metrics.Font(12));
        tile.Count.Clear();
        if (tile.Shown > 0) tile.Count.AddString(tile.Shown > 99 ? "99+" : tile.Shown.ToString(System.Globalization.CultureInfo.InvariantCulture), skin.Bold, _metrics.Font(11));
    }

    private Rect2 CountPill(Tile tile, Rect2 rect)
    {
        var height = (float)_metrics.Px(18);
        var width = Mathf.Max(height, tile.Count.GetSize().X + (float)_metrics.Px(8));
        return new Rect2(rect.End.X - width + (float)_metrics.Px(4), rect.Position.Y - (float)_metrics.Px(4), width, height);
    }

    /// <inheritdoc />
    public override void _Draw()
    {
        var skin = UiSkin.Current;
        var press = (float)_metrics.Px(UiSizes.ButtonPress.Normal);
        // Nine-patches first (shadows, faces, count pills), then the glyphs, then the words: three draw calls for the whole grid.
        foreach (var tile in _tiles)
        {
            var rect = new Rect2(tile.Button.Position, tile.Button.Size);
            var face = new Rect2(rect.Position, new Vector2(rect.Size.X, rect.Size.Y - press));
            if (tile.Button.Disabled) skin.Draw(this, UiKeys.ButtonOff, face);
            else if (tile.Button.ButtonPressed) skin.Draw(this, UiKeys.ButtonSecondary, new Rect2(face.Position + new Vector2(0, press), face.Size));
            else
            {
                skin.Draw(this, UiKeys.ButtonShadow, new Rect2(face.Position + new Vector2(0, press), face.Size));
                skin.Draw(this, UiKeys.ButtonSecondary, face);
            }
            if (tile.Shown > 0) skin.Draw(this, UiKeys.TagPill, CountPill(tile, rect), HudInk.Danger);
        }
        foreach (var tile in _tiles)
        {
            var rect = new Rect2(tile.Button.Position, tile.Button.Size);
            var down = tile.Button.ButtonPressed && !tile.Button.Disabled ? press : 0;
            var side = rect.Size.X * 0.36f;
            skin.Draw(this, MenuTiles.Glyph(tile.Id), new Rect2(rect.Position.X + (rect.Size.X - side) / 2, rect.Position.Y + rect.Size.Y * 0.14f + down, side, side),
                tile.Button.Disabled ? HudInk.Mute : HudInk.Ink);
        }
        var item = GetCanvasItem();
        foreach (var tile in _tiles)
        {
            var rect = new Rect2(tile.Button.Position, tile.Button.Size);
            var down = tile.Button.ButtonPressed && !tile.Button.Disabled ? press : 0;
            var size = tile.Word.GetSize();
            var room = rect.Size.Y * 0.4f;
            tile.Word.Draw(item, new Vector2(rect.Position.X + (rect.Size.X - tile.Word.Width) / 2, rect.Position.Y + rect.Size.Y * 0.54f + Mathf.Max(0, (room - size.Y) / 2) + down),
                tile.Button.Disabled ? HudInk.Mute : HudInk.Ink);
            if (tile.Shown <= 0) continue;
            var pill = CountPill(tile, rect);
            var count = tile.Count.GetSize();
            tile.Count.Draw(item, pill.Position + (pill.Size - count) / 2, HudInk.White);
        }
    }
}

/// <summary>
/// The status sheet (T-1046, design D-1045): a tap on the status row opens it: every status and live event that affects the character, each with its name, whether
/// it is a buff or a debuff in words, its stacks and the time left. The bundle has no description of a status, so none is shown. It closes on the next touch.
/// </summary>
public partial class StatusSheet : Control, IKitControl
{
    private const int MaxRows = 14;

    private readonly PanelContainer _sheet = new() { ThemeTypeVariation = KitStyle.Chip, MouseFilter = MouseFilterEnum.Ignore };
    private readonly ScrollContainer _scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, MouseFilter = MouseFilterEnum.Ignore };
    private readonly VBoxContainer _column = Kit.Kit.Column();
    private readonly Label _title = Kit.Kit.Text(KitStyle.Section, UiText.StatusSheetTitle);
    private readonly Label _none = Kit.Kit.Text(KitStyle.Body, UiText.StatusNone);
    private readonly List<Label> _names = new();   // made when a row is first needed, and kept
    private readonly List<Label> _lines = new();
    private Vector2 _anchor;
    private int _count, _filling;
    private float _rowHeight = 36, _width = 280;

    /// <summary>A closed sheet. Add it under the HUD's safe-area root, over the HUD's parts.</summary>
    public StatusSheet()
    {
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsPreset(LayoutPreset.FullRect);
        UiSkin.OnPaper(_sheet);
        AddChild(_sheet);
        _sheet.AddChild(_scroll);
        _scroll.AddChild(_column);
        _column.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _column.AddChild(_title);
        _column.AddChild(_none);
        ApplyScale(UiSkin.Current.Metrics);
    }

    /// <summary>True while it is shown.</summary>
    public bool Open => Visible;

    /// <summary>The sheet (for the layout check).</summary>
    public Control Sheet => _sheet;

    /// <summary>How many statuses it lists.</summary>
    public int Count => _count;

    /// <summary>What it says, a line per status (for the scripted runs).</summary>
    public string Words
    {
        get
        {
            var words = new System.Text.StringBuilder();
            for (var i = 0; i < _count; i++) words.Append(_names[i].Text).Append(": ").Append(_lines[i].Text).Append('\n');
            return words.ToString();
        }
    }

    /// <summary>Starts a new list.</summary>
    public void Begin() => _filling = 0;

    /// <summary>The next status: its name and the line under it.</summary>
    public void Add(string name, string line)
    {
        if (_filling >= MaxRows) return;
        if (_filling == _names.Count)
        {
            _names.Add(Kit.Kit.Text(KitStyle.BodyBold));
            _lines.Add(Kit.Kit.Text(KitStyle.Caption));
            foreach (var label in new[] { _names[^1], _lines[^1] })
            {
                label.ClipText = true;
                label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                _column.AddChild(label);
            }
        }
        if (_names[_filling].Text != name) _names[_filling].Text = name;
        if (_lines[_filling].Text != line) _lines[_filling].Text = line;
        _filling++;
    }

    /// <summary>Ends the list.</summary>
    public void End()
    {
        _count = _filling;
        for (var i = 0; i < _names.Count; i++) _names[i].Visible = _lines[i].Visible = i < _count;
        _none.Visible = _count == 0;
        Fit();
    }

    /// <summary>Opens the sheet under <paramref name="anchor"/> (in this control's coordinates: the status row's bottom left), kept inside the safe area.</summary>
    public void ShowAt(Vector2 anchor)
    {
        _anchor = anchor;
        Visible = true;
        Fit();
    }

    /// <summary>Closes it.</summary>
    public void Close() => Visible = false;

    private void Fit()
    {
        var metrics = UiSkin.Current.Metrics;
        var edge = (float)metrics.Px(8);
        var rows = Math.Max(1, _count) * _rowHeight + (float)metrics.Px(22);
        var height = Mathf.Min(rows, Mathf.Max(_rowHeight, Size.Y - 2 * edge - (float)metrics.Px(20)));
        _scroll.CustomMinimumSize = new Vector2(_width, height);
        _sheet.ResetSize();
        var size = _sheet.GetCombinedMinimumSize();
        _sheet.Size = size;
        _sheet.Position = new Vector2(Mathf.Clamp(_anchor.X, edge, Mathf.Max(edge, Size.X - size.X - edge)), Mathf.Clamp(_anchor.Y, edge, Mathf.Max(edge, Size.Y - size.Y - edge)));
    }

    /// <inheritdoc />
    public override void _GuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton { Pressed: true } or InputEventScreenTouch { Pressed: true })
        {
            AcceptEvent();
            Close();
        }
    }

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        _width = (float)Math.Min(metrics.Px(UiSizes.TooltipMaxWidth), Math.Max(0, metrics.SafeWidth - metrics.Px(40)));
        _rowHeight = (float)metrics.Px(40);
        _column.AddThemeConstantOverride("separation", Mathf.RoundToInt((float)metrics.Px(1)));
        if (Visible) Fit();
    }
}
