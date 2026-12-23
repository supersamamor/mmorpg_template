using Game.Client.Core.Ui.Kit;
using Godot;

namespace Game.Client.Scene.Kit;

/// <summary>
/// Paints many kit parts from one control in passes (T-1046, ARCHITECTURE §9), as the HUD's canvas does. The renderer starts a new draw call at every change
/// of texture and at every change from nine-patch to sprite, so a grid made of one control per cell costs several draw calls a cell. A painter collects what a
/// control wants drawn and <see cref="Flush"/> draws it kind by kind: the atlas's nine-patches, its sprites, plain lines, the pictures (icons: one draw call for
/// each different picture), the atlas pieces that lie over pictures, then every word, sorted by size and font. A grid of any length is then a handful of draw
/// calls plus one for each different icon in view. It keeps its lists between draws, so a draw allocates only for words it has not shaped before.
/// </summary>
public sealed class KitPainter
{
    private struct PieceCmd
    {
        public string Key;
        public Rect2 Rect;
        public Color Tint;
        public bool FitHeight;
    }

    private struct IconCmd
    {
        public Texture2D Texture;
        public Rect2 Rect;
        public Rect2 Source;
        public bool Region;
        public Color Tint;
    }

    private struct LineCmd
    {
        public Vector2 A, B;
        public Color Colour;
        public float Width;
        public float Dash;
    }

    private struct TriangleCmd
    {
        public Vector2 A, B, C;
        public Color Colour;
    }

    private struct TextCmd
    {
        public string Text;
        public Vector2 At;
        public float Width;
        public int Size;
        public Font Font;
        public Color Colour;
        public HorizontalAlignment Align;
        public int MaxLines;
    }

    private readonly List<PieceCmd> _underNine = new(), _underSprite = new(), _overNine = new(), _overSprite = new();
    private readonly List<IconCmd> _icons = new();
    private readonly List<LineCmd> _lines = new();
    private readonly List<TriangleCmd> _triangles = new();
    private readonly List<TextCmd> _texts = new();
    private readonly List<string> _problems = new();
    private readonly Vector2[] _triangle = new Vector2[3];
    private static readonly Comparison<TextCmd> BySizeThenFont = static (a, b) =>
    {
        var bySize = a.Size.CompareTo(b.Size);
        return bySize != 0 ? bySize : a.Font.GetInstanceId().CompareTo(b.Font.GetInstanceId());
    };

    /// <summary>The bold font.</summary>
    public static Font Bold => UiSkin.Current.Bold;

    /// <summary>The regular font.</summary>
    public static Font Regular => UiSkin.Current.Regular ?? ThemeDB.FallbackFont;

    /// <summary>What did not fit in the last draw: words wider or taller than the box they were given. The layout check wants none.</summary>
    public IReadOnlyList<string> Problems => _problems;

    /// <summary>Starts a new picture: forgets the last one.</summary>
    public void Begin()
    {
        _underNine.Clear();
        _underSprite.Clear();
        _overNine.Clear();
        _overSprite.Clear();
        _icons.Clear();
        _lines.Clear();
        _triangles.Clear();
        _texts.Clear();
        _problems.Clear();
    }

    /// <summary>An atlas piece (a frame, a glyph, a pill) into a rectangle. <paramref name="over"/>: it lies over a picture, so it is drawn after the pictures.</summary>
    public void Piece(string key, Rect2 rect, Color? tint = null, bool over = false, bool fitHeight = false)
    {
        if (key.Length == 0 || rect.Size.X <= 0 || rect.Size.Y <= 0) return;
        var sprite = UiSkin.Current.IsSprite(key);
        var list = over ? (sprite ? _overSprite : _overNine) : sprite ? _underSprite : _underNine;
        list.Add(new PieceCmd { Key = key, Rect = rect, Tint = tint ?? Colors.White, FitHeight = fitHeight });
    }

    /// <summary>An atlas piece in a token colour.</summary>
    public void Piece(string key, Rect2 rect, UiColor tint, bool over = false) => Piece(key, rect, UiSkin.C(tint), over);

    /// <summary>A picture that is a texture of its own (an icon). Callers draw icons through <see cref="UiIcon.Paint(KitPainter, Rect2, string?, string?, bool, bool)"/>.</summary>
    public void Picture(Texture2D texture, Rect2 rect, Color tint) => _icons.Add(new IconCmd { Texture = texture, Rect = rect, Tint = tint });

    /// <summary>A picture that is a part of a larger texture (an icon on the skin's icon sheet): every picture of one texture is one draw call.</summary>
    public void Picture(Texture2D texture, Rect2 rect, Rect2 source, Color tint) =>
        _icons.Add(new IconCmd { Texture = texture, Rect = rect, Source = source, Region = true, Tint = tint });

    /// <summary>A straight line; with <paramref name="dash"/> above 0 it is dashed (a locked connector: never by colour alone).</summary>
    public void Line(Vector2 a, Vector2 b, UiColor colour, float width, float dash = 0) =>
        _lines.Add(new LineCmd { A = a, B = b, Colour = UiSkin.C(colour), Width = width, Dash = dash });

    /// <summary>A filled triangle (a connector's arrow head).</summary>
    public void Triangle(Vector2 a, Vector2 b, Vector2 c, UiColor colour) => _triangles.Add(new TriangleCmd { A = a, B = b, C = c, Colour = UiSkin.C(colour) });

    /// <summary>The size <paramref name="text"/> takes in one line, or wrapped at <paramref name="width"/> (canvas units) when that is above 0.</summary>
    public static Vector2 Measure(string text, int sizePx, bool bold, float width = -1)
    {
        if (string.IsNullOrEmpty(text)) return Vector2.Zero;
        var font = bold ? Bold : Regular;
        return width > 0 ? font.GetMultilineStringSize(text, HorizontalAlignment.Left, width, sizePx) : font.GetStringSize(text, HorizontalAlignment.Left, -1, sizePx);
    }

    /// <summary>The height of one line.</summary>
    public static float LineHeight(int sizePx, bool bold) => (bold ? Bold : Regular).GetHeight(sizePx);

    /// <summary>
    /// Words into a box: one line, or wrapped at the box's width up to <paramref name="maxLines"/> (0: as many as needed). Centred down the box when
    /// <paramref name="middle"/>. Words that do not fit are still drawn, and named in <see cref="Problems"/> with <paramref name="what"/>: nothing is ever cut
    /// silently. Returns the size the words take.
    /// </summary>
    public Vector2 Text(string? text, Rect2 box, int sizePx, bool bold, UiColor colour, HorizontalAlignment align = HorizontalAlignment.Left, int maxLines = 1,
        bool middle = true, string? what = null)
    {
        if (string.IsNullOrEmpty(text) || box.Size.X <= 0) return Vector2.Zero;
        var font = bold ? Bold : Regular;
        Vector2 size;
        if (maxLines == 1)
        {
            size = font.GetStringSize(text, HorizontalAlignment.Left, -1, sizePx);
            if (size.X > box.Size.X + 0.6f) _problems.Add($"{what ?? "text"}: \"{text}\" needs {size.X:0} and has {box.Size.X:0}");
        }
        else
        {
            size = font.GetMultilineStringSize(text, HorizontalAlignment.Left, box.Size.X, sizePx);
            if (size.X > box.Size.X + 0.6f) _problems.Add($"{what ?? "text"}: a word of \"{text}\" needs {size.X:0} and has {box.Size.X:0}");
            else if (box.Size.Y > 0 && size.Y > box.Size.Y + 0.6f) _problems.Add($"{what ?? "text"}: \"{text}\" needs {size.Y:0} high and has {box.Size.Y:0}");
        }
        var y = box.Position.Y + (middle && box.Size.Y > 0 ? Mathf.Max(0, (box.Size.Y - size.Y) / 2) : 0);
        _texts.Add(new TextCmd
        {
            Text = text, At = new Vector2(box.Position.X, y + font.GetAscent(sizePx)), Width = box.Size.X, Size = sizePx, Font = font, Colour = UiSkin.C(colour), Align = align,
            MaxLines = maxLines == 1 ? 1 : maxLines <= 0 ? -1 : maxLines,
        });
        return size;
    }

    /// <summary>The size of a tag with these words.</summary>
    public static Vector2 TagSize(string text, KitMetrics metrics)
    {
        var px = metrics.Font(UiTokens.CaptionDp);
        var words = Measure(text, px, true);
        return new Vector2(words.X + (float)metrics.Px(14), Bold.GetHeight(px) + (float)metrics.Px(2));
    }

    /// <summary>A tag (<see cref="Tag"/>'s look): words on a pill in the kind's colours, its top left at <paramref name="at"/>. Returns its size.</summary>
    public Vector2 Tag(string text, TagKind kind, Vector2 at, KitMetrics metrics, bool over = false)
    {
        var size = TagSize(text, metrics);
        var (fill, colour) = KitMarks.ColoursOf(kind);
        Piece(fill is null ? UiKeys.TagOutline : UiKeys.TagPill, new Rect2(at, size), UiSkin.C(fill ?? colour), over);
        Text(text, new Rect2(at.X + (float)metrics.Px(7), at.Y, size.X - (float)metrics.Px(14), size.Y), metrics.Font(UiTokens.CaptionDp), true, colour, what: "a tag");
        return size;
    }

    /// <summary>The width <paramref name="count"/> pips take.</summary>
    public static float PipsWidth(int count, KitMetrics metrics) =>
        count <= 0 ? 0 : count * (float)metrics.Px(UiSizes.Pip) + (count - 1) * (float)metrics.Px(3);

    /// <summary>Pips (<see cref="Pips"/>' look), the first <paramref name="on"/> filled, in a box <paramref name="height"/> high. Narrower than they need, they shrink to fit.</summary>
    public void Pips(int count, int on, Vector2 at, float height, float room, KitMetrics metrics)
    {
        if (count <= 0) return;
        var pip = (float)metrics.Px(UiSizes.Pip);
        var gap = (float)metrics.Px(3);
        var wanted = count * pip + (count - 1) * gap;
        if (room > 0 && wanted > room)
        {
            var scale = room / wanted;
            pip *= scale;
            gap *= scale;
        }
        for (var i = 0; i < count; i++)
            Piece(i < on ? UiKeys.PipOn : UiKeys.PipOff, new Rect2(at.X + i * (pip + gap), at.Y + (height - pip) / 2, pip, pip));
    }

    /// <summary>Draws everything collected since <see cref="Begin"/> onto <paramref name="on"/> (call from its <c>_Draw</c>), kind by kind.</summary>
    public void Flush(CanvasItem on)
    {
        var skin = UiSkin.Current;
        Pieces(on, skin, _underNine);
        Pieces(on, skin, _underSprite);
        for (var i = 0; i < _lines.Count; i++)
        {
            var line = _lines[i];
            if (line.Dash > 0) on.DrawDashedLine(line.A, line.B, line.Colour, line.Width, line.Dash);
            else on.DrawLine(line.A, line.B, line.Colour, line.Width);
        }
        for (var i = 0; i < _triangles.Count; i++)
        {
            _triangle[0] = _triangles[i].A;
            _triangle[1] = _triangles[i].B;
            _triangle[2] = _triangles[i].C;
            on.DrawColoredPolygon(_triangle, _triangles[i].Colour);
        }
        if (_icons.Count > 0) skin.FlushIconSheet();
        // The pictures on the icon sheet first, together; then those with a file of their own.
        for (var i = 0; i < _icons.Count; i++)
            if (_icons[i].Region) on.DrawTextureRectRegion(_icons[i].Texture, _icons[i].Rect, _icons[i].Source, _icons[i].Tint);
        for (var i = 0; i < _icons.Count; i++)
            if (!_icons[i].Region) on.DrawTextureRect(_icons[i].Texture, _icons[i].Rect, false, _icons[i].Tint);
        Pieces(on, skin, _overNine);
        Pieces(on, skin, _overSprite);
        _texts.Sort(BySizeThenFont);
        var item = on.GetCanvasItem();
        for (var i = 0; i < _texts.Count; i++)
        {
            var text = _texts[i];
            if (text.MaxLines == 1) text.Font.DrawString(item, text.At, text.Text, text.Align, text.Width, text.Size, text.Colour);
            else text.Font.DrawMultilineString(item, text.At, text.Text, text.Align, text.Width, text.Size, text.MaxLines, text.Colour);
        }
    }

    private static void Pieces(CanvasItem on, UiSkin skin, List<PieceCmd> pieces)
    {
        for (var i = 0; i < pieces.Count; i++) skin.Draw(on, pieces[i].Key, pieces[i].Rect, pieces[i].Tint, pieces[i].FitHeight);
    }
}

/// <summary>
/// A control that paints itself with a <see cref="KitPainter"/> (T-1046): the base of the painted grid, the skill tree and the bar drawn in the skill panel.
/// Its owner gives it <see cref="Paint"/>; touch targets are buttons that draw nothing, added with <see cref="Target"/> and placed by the owner. Inside a
/// <see cref="ScrollContainer"/> (<see cref="FollowScroll"/>) <see cref="Window"/> is the part in view: the owner paints only what lies in it, so a long list
/// costs what the window shows, and the control draws again when the list scrolls. It draws only when asked (<c>QueueRedraw</c>).
/// </summary>
public partial class KitCanvas : Control
{
    private ScrollContainer? _scroll;

    /// <summary>A canvas that takes no touch itself.</summary>
    public KitCanvas()
    {
        MouseFilter = MouseFilterEnum.Ignore;
    }

    /// <summary>The painter.</summary>
    public KitPainter Painter { get; } = new();

    /// <summary>Paints the control: the painter, and the window in view (the control's own coordinates).</summary>
    public Action<KitPainter, Rect2>? Paint { get; set; }

    /// <summary>How many times it drew (for measuring: a quiet frame draws nothing).</summary>
    public int Draws { get; private set; }

    /// <summary>The control scrolls inside <paramref name="scroll"/>: it paints the part in view and draws again when that moves.</summary>
    public void FollowScroll(ScrollContainer scroll)
    {
        _scroll = scroll;
        scroll.GetVScrollBar().ValueChanged += _ => QueueRedraw();
        scroll.Resized += QueueRedraw;
    }

    /// <summary>The part of the control in view, in its own coordinates: all of it outside a scroll container.</summary>
    public Rect2 Window
    {
        get
        {
            if (_scroll is null) return new Rect2(Vector2.Zero, Size);
            // A row above and below the window, so a scroll shows painted cells before the next draw.
            var margin = _scroll.Size.Y * 0.25f;
            return new Rect2(0, _scroll.ScrollVertical - margin, Size.X, _scroll.Size.Y + 2 * margin);
        }
    }

    /// <summary>A touch target: a button that draws nothing itself. The owner places it over what it painted.</summary>
    public Button Target()
    {
        var button = new Button { ThemeTypeVariation = KitStyle.Bare, FocusMode = FocusModeEnum.None, Visible = false };
        AddChild(button);
        return button;
    }

    /// <summary>Puts a touch target at a rectangle and shows it.</summary>
    public static void Put(Button button, Rect2 rect)
    {
        if (button.Position != rect.Position) button.Position = rect.Position;
        if (button.Size != rect.Size) button.Size = rect.Size;
        if (!button.Visible) button.Visible = true;
    }

    /// <summary>Adds what did not fit in the last draw to <paramref name="into"/>, each named with <paramref name="where"/>.</summary>
    public void FindProblems(List<string> into, string where)
    {
        if (!IsVisibleInTree()) return;
        foreach (var problem in Painter.Problems) into.Add(where + ": " + problem);
    }

    /// <inheritdoc />
    public override void _Draw()
    {
        Draws++;
        Painter.Begin();
        Paint?.Invoke(Painter, Window);
        Painter.Flush(this);
    }
}
