using Game.Client.Core;
using Game.Client.Core.Ui.Kit;
using Godot;

namespace Game.Client.Scene.Kit;

/// <summary>Small helpers the kit's controls share (T-1046).</summary>
public static class Kit
{
    /// <summary>A label in one of the kit's text styles (<see cref="KitStyle"/>); it takes no touch. <paramref name="wrap"/> lets long words go to a second line.</summary>
    public static Label Text(string style, string text = "", bool wrap = false)
    {
        var label = new Label { Text = text, ThemeTypeVariation = style, MouseFilter = Control.MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center };
        if (wrap) label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return label;
    }

    /// <summary>A row of controls that takes no touch itself.</summary>
    public static HBoxContainer Row() => new() { MouseFilter = Control.MouseFilterEnum.Ignore };

    /// <summary>A column of controls that takes no touch itself.</summary>
    public static VBoxContainer Column() => new() { MouseFilter = Control.MouseFilterEnum.Ignore };

    /// <summary>The engine size for a square of <paramref name="px"/> canvas units.</summary>
    public static Vector2 Square(double px) => new((float)px, (float)px);
}

/// <summary>
/// A one-colour UI glyph (<c>ui.glyph.*</c>) or any other sprite of the UI atlas, tinted (T-1046). It is a square of <see cref="SizeDp"/> at the UI scale; with
/// <see cref="Fill"/> it fills whatever rectangle its parent gives it. A theme without the picture draws nothing, so a caller whose glyph is its only content
/// gives words too (<see cref="KitButton"/> does).
/// </summary>
public partial class UiGlyph : Control, IKitControl
{
    private string _key;
    private Color _tint;
    private double _sizeDp;
    private bool _fill;

    /// <summary>A glyph of <paramref name="sizeDp"/> in a token colour.</summary>
    public UiGlyph(string key, UiColor tint, double sizeDp = 20)
    {
        _key = key;
        _tint = UiSkin.C(tint);
        _sizeDp = sizeDp;
        MouseFilter = MouseFilterEnum.Ignore;
        ApplyScale(UiSkin.Current.Metrics);
    }

    /// <summary>An ink glyph with no picture yet.</summary>
    public UiGlyph() : this(string.Empty, UiTokens.Ink) { }

    /// <summary>The asset key drawn.</summary>
    public string Key
    {
        get => _key;
        set
        {
            if (_key == value) return;
            _key = value;
            QueueRedraw();
        }
    }

    /// <summary>The colour the glyph is drawn in.</summary>
    public Color Tint
    {
        get => _tint;
        set
        {
            if (_tint == value) return;
            _tint = value;
            QueueRedraw();
        }
    }

    /// <summary>The side of the square, in dp at 100%.</summary>
    public double SizeDp
    {
        get => _sizeDp;
        set
        {
            _sizeDp = value;
            ApplyScale(UiSkin.Current.Metrics);
        }
    }

    /// <summary>True to stretch the picture over the whole control (a sprite placed by its parent).</summary>
    public bool Fill
    {
        get => _fill;
        set
        {
            _fill = value;
            if (value) CustomMinimumSize = Vector2.Zero;
            else ApplyScale(UiSkin.Current.Metrics);
        }
    }

    /// <summary>True when the theme has the picture.</summary>
    public bool HasPicture => UiSkin.Current.Has(_key);

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        if (!Fill) CustomMinimumSize = Kit.Square(metrics.Px(_sizeDp));
        QueueRedraw();
    }

    /// <inheritdoc />
    public override void _Draw()
    {
        if (_key.Length == 0) return;
        var side = Mathf.Min(Size.X, Size.Y);
        var rect = Fill ? new Rect2(Vector2.Zero, Size) : new Rect2((Size - new Vector2(side, side)) / 2, new Vector2(side, side));
        UiSkin.Current.Draw(this, _key, rect, _tint);
    }
}

/// <summary>
/// THE icon control (T-1046): every item, skill, status and job icon of the redrawn screens is drawn by this, so the icon task that follows changes their size and
/// framing in one place. It draws an <c>icon.*</c> key from the theme at a size in dp; greyed for something that cannot be used; and, when no theme has a picture
/// for the key, the first letter of the name on a tile (what the HUD has always done).
/// </summary>
public partial class UiIcon : Control, IKitControl
{
    private static readonly Color Grey = new(0.62f, 0.6f, 0.68f, 0.55f);

    private string? _key;
    private string _letter = string.Empty;
    private Texture2D? _texture;
    private bool _greyed;
    private bool _framed;
    private double _sizeDp;
    private int _letterPx = 16;

    /// <summary>An empty icon of <paramref name="sizeDp"/>.</summary>
    public UiIcon(double sizeDp = 48)
    {
        _sizeDp = sizeDp;
        MouseFilter = MouseFilterEnum.Ignore;
        ApplyScale(UiSkin.Current.Metrics);
    }

    /// <summary>An icon of 48 dp.</summary>
    public UiIcon() : this(48) { }

    /// <summary>Shows the icon of <paramref name="key"/>; <paramref name="name"/> gives the letter drawn when the key has no picture. Null for both shows nothing.</summary>
    public void SetIcon(string? key, string? name)
    {
        var letter = FirstLetter(name);
        if (_key == key && _letter == letter) return;
        _key = key;
        _letter = letter;
        _texture = UiSkin.Current.Icon(key);
        QueueRedraw();
    }

    /// <summary>The key shown now.</summary>
    public string? Key => _key;

    /// <summary>True when the theme has a picture for the key (false: the letter is drawn).</summary>
    public bool HasPicture => _texture is not null;

    /// <summary>Greyed: the thing cannot be used here. Never the only sign of it: the caller adds words or a mark.</summary>
    public bool Greyed
    {
        get => _greyed;
        set
        {
            if (_greyed == value) return;
            _greyed = value;
            QueueRedraw();
        }
    }

    /// <summary>Draws a cream tile behind the picture (an icon that stands alone, outside a cell).</summary>
    public bool Framed
    {
        get => _framed;
        set
        {
            if (_framed == value) return;
            _framed = value;
            QueueRedraw();
        }
    }

    /// <summary>The side of the icon, in dp at 100%.</summary>
    public double SizeDp
    {
        get => _sizeDp;
        set
        {
            _sizeDp = value;
            ApplyScale(UiSkin.Current.Metrics);
        }
    }

    private static string FirstLetter(string? name)
    {
        if (string.IsNullOrEmpty(name)) return string.Empty;
        var length = char.IsHighSurrogate(name[0]) && name.Length > 1 ? 2 : 1;
        return name.Substring(0, length).ToUpperInvariant();
    }

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        var side = metrics.Px(_sizeDp);
        CustomMinimumSize = Kit.Square(side);
        _letterPx = Math.Max(8, (int)Math.Round(side * 0.5));
        QueueRedraw();
    }

    /// <inheritdoc />
    public override void _Draw()
    {
        var side = Mathf.Min(Size.X, Size.Y);
        if (side <= 0 || (_key is null && _letter.Length == 0)) return;
        Paint(this, new Rect2((Size - new Vector2(side, side)) / 2, new Vector2(side, side)), _texture, _letter, _letterPx, _greyed, _framed);
    }

    /// <summary>The letter drawn for <paramref name="name"/> when its key has no picture.</summary>
    public static string LetterOf(string? name) => FirstLetter(name);

    /// <summary>
    /// The same icon through a <see cref="KitPainter"/> (the painted grid, the skill tree): the tile goes with the painter's frames, the picture with its
    /// pictures and the letter with its words, so a grid of icons still batches. One place for every icon's look, as <see cref="Paint(CanvasItem, Rect2, Texture2D?, string, int, bool, bool)"/> is.
    /// </summary>
    public static void Paint(KitPainter painter, Rect2 rect, string? key, string? name, bool greyed, bool framed)
    {
        var skin = UiSkin.Current;
        var texture = skin.Icon(key);
        if (framed || texture is null) painter.Piece(UiKeys.CellNormal, rect);
        if (texture is not null)
        {
            // From the skin's icon sheet where the icon is on it (one draw call for every such icon); else from its own file.
            if (skin.TryIconRegion(key, out var sheet, out var source)) painter.Picture(sheet, rect, source, greyed ? Grey : Colors.White);
            else painter.Picture(texture, rect, greyed ? Grey : Colors.White);
            return;
        }
        var letter = FirstLetter(name);
        if (letter.Length == 0) return;
        painter.Text(letter, rect, Math.Max(8, (int)Math.Round(rect.Size.X * 0.5)), true, greyed ? UiTokens.Soot : UiTokens.Ink, HorizontalAlignment.Center, what: "an icon's letter");
    }

    /// <summary>
    /// Draws an icon into <paramref name="rect"/> of any canvas item, exactly as this control draws its own: the picture (greyed for something that cannot be used),
    /// or the letter on a tile when there is none. The HUD paints its icons with this from one canvas, so every icon of the game still goes through this class.
    /// </summary>
    public static void Paint(CanvasItem on, Rect2 rect, Texture2D? texture, string letter, int letterPx, bool greyed, bool framed)
    {
        var skin = UiSkin.Current;
        if (framed || texture is null) skin.Draw(on, UiKeys.CellNormal, rect);
        if (texture is not null)
        {
            on.DrawTextureRect(texture, rect, false, greyed ? Grey : Colors.White);
            return;
        }
        if (letter.Length == 0) return;
        var font = skin.Bold;
        var size = font.GetStringSize(letter, HorizontalAlignment.Left, -1, letterPx);
        var at = rect.Position + new Vector2((rect.Size.X - size.X) / 2, (rect.Size.Y - font.GetHeight(letterPx)) / 2 + font.GetAscent(letterPx));
        on.DrawString(font, at, letter, HorizontalAlignment.Left, -1, letterPx, UiSkin.C(greyed ? UiTokens.Soot : UiTokens.Ink));
    }
}

/// <summary>A tag: a few words on a pill (T-1046). The words carry the meaning; the colour repeats it. One node: a label with the pill as its box.</summary>
public partial class Tag : Label
{
    private TagKind _kind;

    /// <summary>A tag with its words.</summary>
    public Tag(string text, TagKind kind = TagKind.Dark)
    {
        Text = text;
        ThemeTypeVariation = KitStyle.Caption;
        MouseFilter = MouseFilterEnum.Ignore;
        VerticalAlignment = VerticalAlignment.Center;
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _kind = kind;
        Restyle();
    }

    /// <summary>A dark tag with no words yet.</summary>
    public Tag() : this(string.Empty) { }

    /// <summary>The tag's look.</summary>
    public TagKind Kind
    {
        get => _kind;
        set
        {
            if (_kind == value) return;
            _kind = value;
            Restyle();
        }
    }

    private void Restyle()
    {
        var (fill, text) = KitMarks.ColoursOf(_kind);
        AddThemeColorOverride("font_color", UiSkin.C(text));
        AddThemeConstantOverride("outline_size", 0);
        AddThemeStyleboxOverride("normal", UiSkin.Current.SharedBox(fill is null ? UiKeys.TagOutline : UiKeys.TagPill, 7, 1, 7, 1, fill ?? text));
    }
}

/// <summary>A stamp: a tilted frame with a word on it ("Boss", a phase, who refined it), in one colour (T-1046). No text is in the picture: the word is a label.</summary>
public partial class Stamp : Label
{
    /// <summary>A stamp in a token colour.</summary>
    public Stamp(string text, UiColor colour)
    {
        Text = text;
        Uppercase = true;
        ThemeTypeVariation = KitStyle.Caption;
        MouseFilter = MouseFilterEnum.Ignore;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        RotationDegrees = -4;
        AddThemeColorOverride("font_color", UiSkin.C(colour));
        AddThemeConstantOverride("outline_size", 0);
        AddThemeStyleboxOverride("normal", UiSkin.Current.SharedBox(UiKeys.Stamp, 7, 2, 7, 2, colour));
    }

    /// <summary>A danger-red stamp with no word yet.</summary>
    public Stamp() : this(string.Empty, UiTokens.Danger) { }

    /// <inheritdoc />
    public override void _Notification(int what)
    {
        if (what == NotificationResized) PivotOffset = Size / 2; // it turns around its middle
    }
}

/// <summary>Pips: small squares, some filled ("3 of 5") (T-1046). The caller says the same in words nearby.</summary>
public partial class Pips : Control, IKitControl
{
    private int _count;
    private int _on;
    private float _pip = 12;
    private float _gap = 3;

    /// <summary>Pips with none filled.</summary>
    public Pips(int count = 0, int on = 0)
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        Set(count, on);
        ApplyScale(UiSkin.Current.Metrics);
    }

    /// <summary>No pips yet.</summary>
    public Pips() : this(0) { }

    /// <summary>Shows <paramref name="count"/> pips with the first <paramref name="on"/> filled.</summary>
    public void Set(int count, int on)
    {
        count = Math.Max(0, count);
        on = Math.Clamp(on, 0, count);
        if (count == _count && on == _on) return;
        var resized = count != _count;
        _count = count;
        _on = on;
        if (resized) Resize();
        QueueRedraw();
    }

    private void Resize() => CustomMinimumSize = new Vector2(_count == 0 ? 0 : _count * _pip + (_count - 1) * _gap, _pip);

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        _pip = (float)metrics.Px(UiSizes.Pip);
        _gap = (float)metrics.Px(3);
        Resize();
        QueueRedraw();
    }

    /// <inheritdoc />
    public override void _Draw()
    {
        var skin = UiSkin.Current;
        for (var i = 0; i < _count; i++)
            skin.Draw(this, i < _on ? UiKeys.PipOn : UiKeys.PipOff, new Rect2(i * (_pip + _gap), (Size.Y - _pip) / 2, _pip, _pip));
    }
}

/// <summary>Money: the coin glyph and a number with thousands separators ("1,480") (T-1046).</summary>
public partial class CoinAmount : HBoxContainer, IKitControl
{
    private readonly UiGlyph _coin = new(UiKeys.Glyphs.Coin, UiTokens.Ink, 18);
    private readonly Label _number = Kit.Text(KitStyle.Number);
    private long _amount = long.MinValue;
    private bool _short;

    /// <summary>An amount of zero.</summary>
    public CoinAmount()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        _coin.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        AddChild(_coin);
        AddChild(_number);
        Set(0);
        ApplyScale(UiSkin.Current.Metrics);
    }

    /// <summary>The number's label (for the layout check).</summary>
    public Label Number => _number;

    /// <summary>Shows an amount. <paramref name="isShort"/> marks money the player does not have: red, and the caller says so in words too.</summary>
    public void Set(long amount, bool isShort = false)
    {
        if (amount == _amount && isShort == _short) return;
        if (amount != _amount) _number.Text = UiText.Grouped(amount);
        if (isShort != _short)
        {
            _number.ThemeTypeVariation = isShort ? KitStyle.Worse : KitStyle.Number;
            _coin.Tint = UiSkin.C(isShort ? UiTokens.Danger : UiTokens.Ink);
        }
        _amount = amount;
        _short = isShort;
    }

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics) => AddThemeConstantOverride("separation", Mathf.RoundToInt((float)metrics.Px(4)));
}

/// <summary>
/// A progress bar (T-1046): one dark track, and a fill that differs by pattern as well as colour (SP and the heavy weight are striped, KPI has ticks). The label
/// and the value in words are the caller's, beside or over it. It draws only when its value changes.
/// </summary>
public partial class KitBar : Control, IKitControl
{
    private BarKind _kind;
    private double _fraction;
    private double[] _ticks = Array.Empty<double>();
    private float _inset = 2;
    private float _tick = 2;

    /// <summary>An empty bar.</summary>
    public KitBar(BarKind kind = BarKind.Hp)
    {
        _kind = kind;
        MouseFilter = MouseFilterEnum.Ignore;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        ApplyScale(UiSkin.Current.Metrics);
    }

    /// <summary>An empty HP bar.</summary>
    public KitBar() : this(BarKind.Hp) { }

    /// <summary>Which bar it is (weight turns to <see cref="BarKind.Heavy"/> while heavy).</summary>
    public BarKind Kind
    {
        get => _kind;
        set
        {
            if (_kind == value) return;
            _kind = value;
            ApplyScale(UiSkin.Current.Metrics);
        }
    }

    /// <summary>How full it is, 0 to 1.</summary>
    public double Fraction => _fraction;

    /// <summary>Sets how full it is: <paramref name="value"/> of <paramref name="max"/>.</summary>
    public void Set(double value, double max)
    {
        var fraction = KitMarks.Fraction(value, max);
        if (Math.Abs(fraction - _fraction) < 1e-6) return;
        _fraction = fraction;
        QueueRedraw();
    }

    /// <summary>Marks drawn across the bar, each 0 to 1 of its length (the KPI bar's chests). The array is kept: pass a new one to change them.</summary>
    public void SetTicks(double[] ticks)
    {
        _ticks = ticks;
        QueueRedraw();
    }

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        var height = KitMarks.HeightOf(_kind);
        CustomMinimumSize = new Vector2((float)metrics.Px(24), (float)metrics.Px(height));
        _inset = (float)metrics.Px(_kind == BarKind.Boss ? 3 : _kind == BarKind.Exp ? 1.5 : 2);
        _tick = Math.Max(1, (float)metrics.Px(2));
        QueueRedraw();
    }

    /// <inheritdoc />
    public override void _Draw()
    {
        var skin = UiSkin.Current;
        var all = new Rect2(Vector2.Zero, Size);
        skin.Draw(this, UiKeys.BarTrack, all, null, true);
        var inner = all.Grow(-_inset);
        if (inner.Size.X <= 0 || inner.Size.Y <= 0) return;
        if (_fraction > 0)
        {
            // Never narrower than it is high, so the round ends stay round.
            var width = Mathf.Max(Mathf.Min(inner.Size.Y, inner.Size.X), inner.Size.X * (float)_fraction);
            skin.Draw(this, KitMarks.FillOf(_kind), new Rect2(inner.Position, new Vector2(width, inner.Size.Y)), null, true);
        }
        var ink = UiSkin.C(UiTokens.Ink);
        foreach (var tick in _ticks)
            if (tick > 0 && tick < 1) DrawRect(new Rect2(inner.Position.X + inner.Size.X * (float)tick - _tick / 2, 0, _tick, Size.Y), ink);
    }
}

/// <summary>A content well: a cream box with a soft outline that holds one child (T-1046). Text inside is ink.</summary>
public partial class Well : PanelContainer
{
    /// <summary>An empty well.</summary>
    public Well()
    {
        ThemeTypeVariation = KitStyle.Well;
        MouseFilter = MouseFilterEnum.Ignore;
        UiSkin.OnPaper(this);
    }
}

/// <summary>A HUD chip: a cream box with a plum outline and a hard shadow, or a dashed outline for something that is off (T-1046). Text inside is ink.</summary>
public partial class Chip : PanelContainer
{
    private bool _dashed;

    /// <summary>A chip; <paramref name="dashed"/> for the dashed outline.</summary>
    public Chip(bool dashed = false)
    {
        _dashed = dashed;
        ThemeTypeVariation = dashed ? KitStyle.ChipDashed : KitStyle.Chip;
        UiSkin.OnPaper(this);
    }

    /// <summary>A solid chip.</summary>
    public Chip() : this(false) { }

    /// <summary>The dashed outline: the thing the chip shows is off or missing (its words say which).</summary>
    public bool Dashed
    {
        get => _dashed;
        set
        {
            if (_dashed == value) return;
            _dashed = value;
            ThemeTypeVariation = value ? KitStyle.ChipDashed : KitStyle.Chip;
        }
    }
}

/// <summary>A section heading inside a panel: small, bold, muted (T-1046).</summary>
public partial class SectionHeading : Label
{
    /// <summary>A heading with its words.</summary>
    public SectionHeading(string text)
    {
        Text = text;
        ThemeTypeVariation = KitStyle.Section;
        MouseFilter = MouseFilterEnum.Ignore;
        AutowrapMode = TextServer.AutowrapMode.WordSmart;
    }

    /// <summary>A heading with no words yet.</summary>
    public SectionHeading() : this(string.Empty) { }
}

/// <summary>A warning line: a warning sign and a sentence in a dashed red box, for why something cannot be done (T-1046). It wraps.</summary>
public partial class WarnLine : PanelContainer, IKitControl
{
    private readonly HBoxContainer _row = Kit.Row();
    private readonly UiGlyph _glyph = new(UiKeys.Glyphs.Warn, UiTokens.WarnText, 18);
    private readonly Label _text = Kit.Text(KitStyle.Warn, wrap: true);

    /// <summary>A warning with its sentence.</summary>
    public WarnLine(string text)
    {
        ThemeTypeVariation = KitStyle.WarnBox;
        MouseFilter = MouseFilterEnum.Ignore;
        UiSkin.OnPaper(this);
        _glyph.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _text.Text = text;
        _row.AddChild(_glyph);
        _row.AddChild(_text);
        AddChild(_row);
        ApplyScale(UiSkin.Current.Metrics);
    }

    /// <summary>A warning with no sentence yet.</summary>
    public WarnLine() : this(string.Empty) { }

    /// <summary>The sentence.</summary>
    public string Text
    {
        get => _text.Text;
        set
        {
            if (_text.Text != value) _text.Text = value;
        }
    }

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics) => _row.AddThemeConstantOverride("separation", Mathf.RoundToInt((float)metrics.Px(6)));
}

/// <summary>
/// A message line (T-1046): a toast (solid outline and a tick), a refusal (dashed outline and a warning sign) or the server's announcement (a navy band). At least
/// 36 dp high; a long line wraps and is never cut.
/// </summary>
public partial class MessageLine : PanelContainer, IKitControl
{
    private readonly HBoxContainer _row = Kit.Row();
    private readonly UiGlyph _glyph = new(UiKeys.Glyphs.Check, UiTokens.Mint, 18);
    private readonly Label _text = Kit.Text(KitStyle.OnDark, wrap: true);
    private MessageKind _kind = MessageKind.Toast;

    /// <summary>A message of a kind with its words.</summary>
    public MessageLine(MessageKind kind, string text)
    {
        MouseFilter = MouseFilterEnum.Ignore;
        _glyph.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _row.AddChild(_glyph);
        _row.AddChild(_text);
        AddChild(_row);
        _kind = kind == MessageKind.Toast ? MessageKind.Refusal : MessageKind.Toast; // so the first Set styles it
        Set(kind, text);
        ApplyScale(UiSkin.Current.Metrics);
    }

    /// <summary>An empty toast.</summary>
    public MessageLine() : this(MessageKind.Toast, string.Empty) { }

    /// <summary>The words' label (for the layout check).</summary>
    public Label Label => _text;

    /// <summary>The kind shown now.</summary>
    public MessageKind Kind => _kind;

    /// <summary>Shows a message.</summary>
    public void Set(MessageKind kind, string text)
    {
        if (_text.Text != text) _text.Text = text;
        if (kind == _kind) return;
        _kind = kind;
        ThemeTypeVariation = KitStyle.Message(kind);
        var glyph = KitMarks.GlyphOf(kind);
        _glyph.Visible = glyph is not null;
        if (glyph is not null) _glyph.Key = glyph;
        _glyph.Tint = UiSkin.C(kind == MessageKind.Refusal ? UiTokens.RefusalLine : UiTokens.Mint);
        _text.HorizontalAlignment = kind == MessageKind.Announcement ? HorizontalAlignment.Center : HorizontalAlignment.Left;
    }

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        CustomMinimumSize = new Vector2(0, (float)metrics.Px(UiSizes.MessageLine));
        _row.AddThemeConstantOverride("separation", Mathf.RoundToInt((float)metrics.Px(8)));
    }
}
