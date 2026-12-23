using System.Collections.Generic;
using Game.Client.Core.Ui;
using Game.Client.Core.Ui.Kit;
using Game.Client.Scene.Kit;
using Godot;

namespace Game.Client.Scene.HudParts;

/// <summary>
/// One line of text the HUD draws itself (T-1046): a name, a number, a timer. It is not a node. The line is shaped once when its words, font or width change and
/// drawn from the HUD's canvas with every other line, so all of the HUD's text of one size is one draw call (ARCHITECTURE §9). A line too long for its box ends
/// in an ellipsis; a number is given its natural width by the part that places it (<see cref="Natural"/>), so it is never cut.
/// </summary>
public sealed class HudText
{
    private readonly TextLine _line = new() { TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
    private string _text = string.Empty;
    private Font? _font;
    private int _size = 12;
    private float _width = -1;
    private HorizontalAlignment _align;
    private bool _dirty = true;
    private float _natural = -1;
    private Vector2 _at;
    private float _boxHeight;

    internal HudText(HudPart owner, bool fast)
    {
        Owner = owner;
        Fast = fast;
    }

    /// <summary>The part it belongs to: a hidden part's lines are not drawn.</summary>
    public HudPart Owner { get; }

    /// <summary>Drawn on the canvas for what changes often (cooldown seconds, a cue).</summary>
    public bool Fast { get; }

    /// <summary>The fill colour.</summary>
    public Color Colour = Colors.White;

    /// <summary>The outline's colour, for a line drawn straight over the world.</summary>
    public Color Outline = Colors.Black;

    /// <summary>The outline's width in canvas units; 0 for none.</summary>
    public int OutlineSize;

    /// <summary>Whether it is drawn.</summary>
    public bool Visible = true;

    /// <summary>The words.</summary>
    public string Text => _text;

    /// <summary>The font size, for the canvas's draw order.</summary>
    public int Size => _size;

    /// <summary>The font, for the canvas's draw order.</summary>
    public Font? Font => _font;

    /// <summary>Changes the words. True when they changed.</summary>
    public bool Set(string text)
    {
        if (_text == text) return false;
        _text = text;
        _dirty = true;
        _natural = -1;
        return true;
    }

    /// <summary>Sets the font and its size in canvas units.</summary>
    public void Style(Font font, int size)
    {
        if (ReferenceEquals(font, _font) && size == _size) return;
        _font = font;
        _size = size;
        _dirty = true;
        _natural = -1;
    }

    /// <summary>The width the words need in one line.</summary>
    public float Natural
    {
        get
        {
            if (_natural < 0) _natural = _font is null || _text.Length == 0 ? 0 : _font.GetStringSize(_text, HorizontalAlignment.Left, -1, _size).X;
            return _natural;
        }
    }

    /// <summary>The height of a line in this font.</summary>
    public float LineHeight => _font?.GetHeight(_size) ?? _size;

    /// <summary>Puts the line into a box (canvas units from the safe area's top left), centred down it, aligned across it.</summary>
    public void Place(Rect2 box, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        _at = box.Position;
        _boxHeight = box.Size.Y;
        var width = Mathf.Max(1, box.Size.X);
        if (Mathf.Abs(width - _width) > 0.01f || align != _align)
        {
            _width = width;
            _align = align;
            _dirty = true;
        }
    }

    /// <summary>The box it was placed in.</summary>
    public Rect2 Box => new(_at, new Vector2(Mathf.Max(0, _width), _boxHeight));

    /// <summary>True when the words do not fit the box and end in an ellipsis.</summary>
    public bool Cut => _width > 0 && Natural > _width + 0.5f;

    private void Shape()
    {
        _dirty = false;
        _line.Clear();
        if (_font is null || _text.Length == 0) return;
        _line.Width = _width;
        _line.Alignment = _align;
        _line.AddString(_text, _font, _size);
    }

    internal void Draw(Rid canvas, bool outline)
    {
        if (_font is null || _text.Length == 0) return;
        if (_dirty) Shape();
        var at = new Vector2(_at.X, _at.Y + (_boxHeight - _line.GetSize().Y) / 2);
        if (outline) _line.DrawOutline(canvas, at, OutlineSize, Outline);
        else _line.Draw(canvas, at, Colour);
    }
}

/// <summary>
/// What the HUD's parts share (T-1046): the two canvases, the root their touch targets go under, the list of controls that block the world, the metrics of the
/// last layout and the fonts.
/// </summary>
public sealed class HudContext
{
    private readonly List<Control> _interactive;

    /// <summary>The context of a HUD.</summary>
    public HudContext(Control root, List<Control> interactive, Action tap)
    {
        _interactive = interactive;
        Tap = tap;
        Static = new HudCanvas(false);
        Fast = new HudCanvas(true);
        Touch = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        foreach (var layer in new Control[] { Static, Fast, Touch })
        {
            layer.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            root.AddChild(layer);
        }
    }

    /// <summary>The canvas of everything that changes when the game's state does.</summary>
    public HudCanvas Static { get; }

    /// <summary>The canvas of what changes many times a second: cooldown sweeps, cast bars, a cue.</summary>
    public HudCanvas Fast { get; }

    /// <summary>The parent of the touch targets.</summary>
    public Control Touch { get; }

    /// <summary>The tap sound.</summary>
    public Action Tap { get; }

    /// <summary>The metrics of the last layout.</summary>
    public KitMetrics Metrics { get; private set; } = KitMetrics.Default;

    /// <summary>The bold font.</summary>
    public Font Bold => UiSkin.Current.Bold;

    /// <summary>The regular font.</summary>
    public Font Regular => UiSkin.Current.Regular ?? ThemeDB.FallbackFont;

    /// <summary>Takes the metrics of a new layout.</summary>
    public void Apply(KitMetrics metrics) => Metrics = metrics;

    /// <summary>Canvas units for <paramref name="dp"/> at the UI scale.</summary>
    public float Px(double dp) => (float)Metrics.Px(dp);

    /// <summary>Canvas units for <paramref name="dp"/> at another scale (a part with a cap).</summary>
    public float Px(double dp, double scale) => (float)(dp * scale * Metrics.UnitsPerDp);

    /// <summary>A font size in whole canvas units for <paramref name="dp"/> at a scale, never under 8.</summary>
    public int FontPx(double dp, double scale) => Math.Max(8, Mathf.RoundToInt((float)(dp * scale * Metrics.UnitsPerDp)));

    /// <summary>A font size at the UI scale.</summary>
    public int FontPx(double dp) => FontPx(dp, Metrics.Scale);

    /// <summary>The static canvas is drawn again on the next frame.</summary>
    public void Dirty() => Static.QueueRedraw();

    /// <summary>The fast canvas is drawn again on the next frame.</summary>
    public void DirtyFast() => Fast.QueueRedraw();

    /// <summary>
    /// A touch target: a button that draws nothing itself (its part paints what is under it), blocks the world, and plays the tap sound before
    /// <paramref name="pressed"/>.
    /// </summary>
    public Button Target(Action pressed)
    {
        var button = new Button { ThemeTypeVariation = KitStyle.Bare, FocusMode = Control.FocusModeEnum.None, Visible = false };
        button.Pressed += () =>
        {
            Tap();
            pressed();
        };
        Touch.AddChild(button);
        _interactive.Add(button);
        return button;
    }

    /// <summary>Puts a control at a layout rectangle, minimum first (a size under an old, larger minimum would be held at it).</summary>
    public static void Put(Control control, HudRect rect)
    {
        var size = new Vector2((float)rect.Width, (float)rect.Height);
        control.CustomMinimumSize = size;
        control.Position = new Vector2((float)rect.X, (float)rect.Y);
        control.Size = size;
    }

    /// <summary>A layout rectangle as the engine's.</summary>
    public static Rect2 R(HudRect rect) => new((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height);
}

/// <summary>
/// A part of the HUD (T-1046): the ID card, the status row, the target frame. It is not a node. It paints its frames, bars and glyphs from the UI atlas onto the
/// HUD's canvas in passes shared with every other part, so the whole HUD's chrome is one draw call, and it owns the lines of text and the touch target it needs.
/// A part redraws by asking its canvas (<see cref="HudContext.Dirty"/>), and only when what it shows changed.
/// </summary>
public abstract class HudPart
{
    private readonly List<HudText> _texts = new();
    private bool _shown;

    /// <summary>A part of <paramref name="hud"/>.</summary>
    protected HudPart(HudContext hud)
    {
        Hud = hud;
        hud.Static.Add(this);
        hud.Fast.Add(this);
    }

    /// <summary>What the parts share.</summary>
    protected HudContext Hud { get; }

    /// <summary>Where it is, in canvas units from the safe area's top left.</summary>
    public Rect2 Rect { get; protected set; }

    /// <summary>Whether it is drawn.</summary>
    public bool Shown
    {
        get => _shown;
        set
        {
            if (_shown == value) return;
            _shown = value;
            OnShown(value);
            Hud.Dirty();
            Hud.DirtyFast();
        }
    }

    /// <summary>The part was shown or hidden: its touch target follows.</summary>
    protected virtual void OnShown(bool shown) { }

    /// <summary>A new line of text owned by this part.</summary>
    protected HudText NewText(bool fast = false)
    {
        var text = new HudText(this, fast);
        _texts.Add(text);
        (fast ? Hud.Fast : Hud.Static).Add(text);
        return text;
    }

    /// <summary>The first pass: frames, tracks, fills, glyphs, all from the UI atlas.</summary>
    public virtual void PaintUnder(HudCanvas canvas) { }

    /// <summary>The second pass: pictures that are textures of their own (icons, the portrait).</summary>
    public virtual void PaintIcons(HudCanvas canvas) { }

    /// <summary>The third pass: atlas pieces that lie over the pictures (a frame over the portrait, a mark on an icon).</summary>
    public virtual void PaintOver(HudCanvas canvas) { }

    /// <summary>The fast canvas: what changes many times a second.</summary>
    public virtual void PaintFast(HudCanvas canvas) { }

    /// <summary>What does not fit, for the layout check: a number wider than its room. Empty when all is well.</summary>
    public virtual void FindProblems(List<string> into) { }

    /// <summary>Adds a problem for each of <paramref name="numbers"/> that is cut: a number is never cut.</summary>
    protected static void MustFit(List<string> into, string part, params HudText[] numbers)
    {
        foreach (var text in numbers)
            if (text.Visible && text.Owner.Shown && text.Cut) into.Add($"{part}: \"{text.Text}\" needs {text.Natural:0} and has {text.Box.Size.X:0}");
    }
}

/// <summary>
/// The HUD's canvas (T-1046, ARCHITECTURE §9): one control that draws every part. The passes are in an order that keeps what shares a texture together: the
/// atlas pieces under, the pictures, the atlas pieces over, then the text, outlines first, sorted by font and size. A frame in which nothing changed draws nothing.
/// </summary>
public partial class HudCanvas : Control
{
    private readonly List<HudPart> _parts = new();
    private readonly List<HudText> _texts = new();
    private readonly bool _fast;
    private bool _sorted;

    /// <summary>A canvas; <paramref name="fast"/>: the one for what changes many times a second.</summary>
    public HudCanvas(bool fast)
    {
        _fast = fast;
        MouseFilter = MouseFilterEnum.Ignore;
    }

    /// <summary>A static canvas.</summary>
    public HudCanvas() : this(false) { }

    /// <summary>How many times it drew (for measuring: a quiet frame draws nothing).</summary>
    public int Draws { get; private set; }

    internal void Add(HudPart part) => _parts.Add(part);

    internal void Add(HudText text)
    {
        _texts.Add(text);
        _sorted = false;
    }

    /// <summary>The lines are put in draw order again (after a layout changed their sizes).</summary>
    public void Resort() => _sorted = false;

    private readonly List<(string Key, Rect2 Rect, Color Tint)> _sprites = new();

    /// <summary>
    /// An atlas piece into a rectangle. A nine-patch is drawn at once; a sprite (a glyph, a ring, a dot) is kept until the pass ends and drawn after the pass's
    /// nine-patches, so the pass is two draw calls however its parts mix the two kinds (the renderer starts a new one at every change of kind).
    /// </summary>
    public void Piece(string key, Rect2 rect, Color? tint = null)
    {
        var skin = UiSkin.Current;
        if (skin.IsSprite(key)) _sprites.Add((key, rect, tint ?? Colors.White));
        else skin.Draw(this, key, rect, tint);
    }

    private void FlushSprites()
    {
        var skin = UiSkin.Current;
        for (var i = 0; i < _sprites.Count; i++) skin.Draw(this, _sprites[i].Key, _sprites[i].Rect, _sprites[i].Tint);
        _sprites.Clear();
    }

    /// <summary>A bar: the dark track and the fill of its kind, <paramref name="fraction"/> full.</summary>
    public void Bar(BarKind kind, Rect2 rect, double fraction, float inset)
    {
        var skin = UiSkin.Current;
        skin.Draw(this, UiKeys.BarTrack, rect, null, true);
        Fill(kind, rect, fraction, inset);
    }

    /// <summary>Only a bar's fill (the fast canvas draws a cast's over the track the static one drew).</summary>
    public void Fill(BarKind kind, Rect2 rect, double fraction, float inset)
    {
        var inner = rect.Grow(-inset);
        if (fraction <= 0 || inner.Size.X <= 0 || inner.Size.Y <= 0) return;
        // Never narrower than it is high, so the round ends stay round.
        var width = Mathf.Max(Mathf.Min(inner.Size.Y, inner.Size.X), inner.Size.X * (float)Math.Min(1, fraction));
        UiSkin.Current.Draw(this, KitMarks.FillOf(kind), new Rect2(inner.Position, new Vector2(width, inner.Size.Y)), null, true);
    }

    /// <inheritdoc />
    public override void _Draw()
    {
        Draws++;
        if (_fast)
        {
            for (var i = 0; i < _parts.Count; i++)
                if (_parts[i].Shown) _parts[i].PaintFast(this);
            FlushSprites();
        }
        else
        {
            for (var i = 0; i < _parts.Count; i++)
                if (_parts[i].Shown) _parts[i].PaintUnder(this);
            FlushSprites();
            for (var i = 0; i < _parts.Count; i++)
                if (_parts[i].Shown) _parts[i].PaintIcons(this);
            for (var i = 0; i < _parts.Count; i++)
                if (_parts[i].Shown) _parts[i].PaintOver(this);
            FlushSprites();
        }
        if (!_sorted)
        {
            _sorted = true;
            _texts.Sort(static (a, b) =>
            {
                var bySize = a.Size.CompareTo(b.Size);
                return bySize != 0 ? bySize : (a.Font?.GetInstanceId() ?? 0).CompareTo(b.Font?.GetInstanceId() ?? 0);
            });
        }
        var item = GetCanvasItem();
        for (var i = 0; i < _texts.Count; i++)
        {
            var text = _texts[i];
            if (text.OutlineSize > 0 && text.Visible && text.Owner.Shown) text.Draw(item, true);
        }
        for (var i = 0; i < _texts.Count; i++)
        {
            var text = _texts[i];
            if (text.Visible && text.Owner.Shown) text.Draw(item, false);
        }
    }
}
