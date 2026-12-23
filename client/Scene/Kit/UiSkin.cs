using Game.Client.Core.Theme;
using Game.Client.Core.Ui.Kit;
using Godot;

namespace Game.Client.Scene.Kit;

/// <summary>Anything the kit sizes in dp: it lays itself out again for new metrics (the HUD's layout calls <see cref="UiSkin.ApplyScale(Node, KitMetrics)"/> on a subtree).</summary>
public interface IKitControl
{
    /// <summary>Sizes the control for a screen and UI scale. Called on every layout; a control whose metrics did not change does nothing.</summary>
    void ApplyScale(KitMetrics metrics);
}

/// <summary>The theme type variations of the kit's <see cref="Theme"/> (T-1046): set one as a control's <c>ThemeTypeVariation</c> to give it that look.</summary>
public static class KitStyle
{
    /// <summary>A label: a panel's title (20 dp, bold, ink).</summary>
    public const string PanelTitle = "KitTitle";
    /// <summary>A label: a name in a detail sheet (18 dp, bold, ink).</summary>
    public const string Heading = "KitHeading";
    /// <summary>A label: body text on paper (14 dp, ink).</summary>
    public const string Body = "KitBody";
    /// <summary>A label: body text, bold.</summary>
    public const string BodyBold = "KitBodyBold";
    /// <summary>A label: secondary text (14 dp, mute).</summary>
    public const string Muted = "KitMuted";
    /// <summary>A label: the smallest text (12 dp, bold, mute): captions, timers.</summary>
    public const string Caption = "KitCaption";
    /// <summary>A label: a section heading (12 dp, bold, mute).</summary>
    public const string Section = "KitSection";
    /// <summary>A label: key numbers (15 dp, bold, ink).</summary>
    public const string Number = "KitNumber";
    /// <summary>A label: the stepper's value (18 dp, bold).</summary>
    public const string Stepper = "KitStepper";
    /// <summary>A label: more than worn (green, bold).</summary>
    public const string Better = "KitBetter";
    /// <summary>A label: less than worn, short (red, bold).</summary>
    public const string Worse = "KitWorse";
    /// <summary>A label: emphasised text on paper (navy, bold).</summary>
    public const string Accent = "KitAccent";
    /// <summary>A label: text on a dark fill (cream, 14 dp, bold): toasts.</summary>
    public const string OnDark = "KitOnDark";
    /// <summary>A label: text of a warning line.</summary>
    public const string Warn = "KitWarn";
    /// <summary>A label drawn straight over the world: cream with plum on every side.</summary>
    public const string World = "KitWorld";
    /// <summary>A panel container: a content well.</summary>
    public const string Well = "KitWell";
    /// <summary>A panel container: a HUD chip.</summary>
    public const string Chip = "KitChip";
    /// <summary>A panel container: a HUD chip with a dashed outline.</summary>
    public const string ChipDashed = "KitChipDashed";
    /// <summary>A panel container: the sticky note.</summary>
    public const string Note = "KitNote";
    /// <summary>A panel container: a field (the stepper's value box).</summary>
    public const string Field = "KitField";
    /// <summary>A panel container: the manila title bar.</summary>
    public const string TitleBar = "KitTitleBar";
    /// <summary>A panel container: a warning line.</summary>
    public const string WarnBox = "KitWarnBox";
    /// <summary>A button: the chosen folder tab.</summary>
    public const string TabOn = "KitTabOn";
    /// <summary>A button: a folder tab that is not chosen.</summary>
    public const string TabOff = "KitTabOff";
    /// <summary>A button with no frame of its own (an item cell, a list row draw theirs).</summary>
    public const string Bare = "KitBare";

    /// <summary>The variation of a kit button.</summary>
    public static string Button(ButtonKind kind, ButtonSize size) => "KitButton" + kind + size;

    /// <summary>The variation of a message line's box.</summary>
    public static string Message(MessageKind kind) => "KitMessage" + kind;
}

/// <summary>
/// A style box drawn from a piece of the UI atlas at the UI scale (T-1046). The engine's own <see cref="StyleBoxTexture"/> draws its margins in the image's pixels
/// whatever the scale, so a 3 dp outline would be a hair on a phone; this one scales the whole piece, so outlines, corners and shadows grow with the UI. It can
/// draw a second piece under the first (a button's hard shadow) and move the face (a pressed button sits on its shadow).
/// </summary>
public partial class KitBox : StyleBox
{
    internal UiSkin? Skin;
    internal string Key = string.Empty;
    internal string? UnderKey;
    internal Vector2 FaceOffsetDp;
    internal Vector2 UnderOffsetDp;
    internal bool FitHeight;

    /// <summary>The colour the piece is multiplied by (white pieces are tinted this way).</summary>
    public Color Tint { get; set; } = Colors.White;

    /// <inheritdoc />
    public override void _Draw(Rid toCanvasItem, Rect2 rect)
    {
        if (Skin is null) return;
        var unit = Skin.UnitScale;
        if (UnderKey is not null) Skin.DrawPiece(toCanvasItem, UnderKey, new Rect2(rect.Position + UnderOffsetDp * unit, rect.Size), Colors.White, false);
        Skin.DrawPiece(toCanvasItem, Key, new Rect2(rect.Position + FaceOffsetDp * unit, rect.Size), Tint, FitHeight);
    }
}

/// <summary>
/// The game's UI look as engine objects (T-1046): built once from the <see cref="ThemeCatalog"/>, it holds the UI atlas, draws its pieces by asset key at the UI
/// scale, and builds the two <see cref="Theme"/> resources every control takes its style from. <see cref="Theme"/> goes on the HUD's root: text there is drawn
/// over the world (cream with a plum edge). <see cref="PaperTheme"/> goes on every paper or cream surface (<see cref="OnPaper"/>): text there is ink. A key the
/// theme does not have is drawn as a flat box in the token colours, so themes without UI art (<c>default</c>, <c>test</c>) still work.
/// </summary>
public sealed class UiSkin
{
    private static UiSkin? _current;

    private sealed class Piece
    {
        public AtlasRegion Region = null!;
        public Texture2D Texture = null!;
        public Rid TextureRid;
        public Rect2 Source;
    }

    private sealed class Scaled
    {
        public StyleBox Box = null!;
        public float[] PadDp = new float[4];
        public bool FixedPad;
        public float BorderDp;
        public float RadiusDp;
    }

    private readonly ThemeCatalog? _catalog;
    private readonly Dictionary<string, Piece?> _pieces = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Texture2D?> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Texture2D?> _icons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AtlasTexture?> _atlasTextures = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Key, uint Tint), StyleBoxFlat> _flats = new();
    private readonly List<Scaled> _scaled = new();   // boxes that controls hold themselves (overrides, shared boxes, the flat fallbacks)
    private readonly Theme[] _themes = new Theme[2];
    private readonly List<Scaled>[] _themeBoxes = { new(), new() };
    private List<Scaled>? _building;   // the theme being built: its boxes go to its own list
    private int _active;
    private readonly HashSet<string> _used = new(StringComparer.Ordinal);
    private int _bodyFontPx = 16;

    /// <summary>Builds the skin over a theme catalog; with none, everything is the flat fallback. The newest skin becomes <see cref="Current"/>.</summary>
    public UiSkin(ThemeCatalog? catalog)
    {
        _catalog = catalog;
        Metrics = KitMetrics.Default;
        Regular = LoadFont(UiKeys.FontRegular);
        var bold = LoadFont(UiKeys.FontBold);
        if (bold is null)
        {
            // No bold file: the regular font (or the engine's) made heavier.
            var heavier = new FontVariation { VariationEmbolden = 0.7f };
            if (Regular is not null) heavier.BaseFont = Regular;
            bold = heavier;
        }
        Bold = bold;
        for (var i = 0; i < _themes.Length; i++)
        {
            _building = _themeBoxes[i];
            _themes[i] = BuildTheme();
        }
        _building = null;
        PaperTheme = BuildPaperTheme();
        Apply(Metrics, _bodyFontPx);
        _current = this;
    }

    /// <summary>The skin the kit's controls use: the one the HUD built last, or a flat one before any HUD exists.</summary>
    public static UiSkin Current => _current ??= new UiSkin(null);

    /// <summary>
    /// The theme for the HUD's root: every style, with text drawn for the world behind it. There are two copies, and <see cref="Apply(Control, KitMetrics, int)"/>
    /// swaps them, so read this again after a layout and never keep it.
    /// </summary>
    public Theme Theme => _themes[_active];

    /// <summary>
    /// The theme for a paper or cream surface: only the text colours (ink), over the root theme's styles and sizes. It never changes after it is built, so the many
    /// surfaces that carry it cost nothing when the UI scale changes.
    /// </summary>
    public Theme PaperTheme { get; }

    /// <summary>The optional UI font of the theme (<c>font.ui.regular</c>), or null: the engine's font is used.</summary>
    public Font? Regular { get; }

    /// <summary>The bold font: the theme's (<c>font.ui.bold</c>), or the regular one made heavier.</summary>
    public Font Bold { get; }

    /// <summary>The metrics of the last layout.</summary>
    public KitMetrics Metrics { get; private set; }

    /// <summary>Canvas units in one dp at the UI scale.</summary>
    public float UnitScale => (float)(Metrics.UnitsPerDp * Metrics.Scale);

    /// <summary>How many atlas pieces were found in the theme (for the scripted run's line).</summary>
    public int PieceCount
    {
        get
        {
            var count = 0;
            foreach (var key in UiKeys.All) if (Find(key) is not null) count++;
            return count;
        }
    }

    /// <summary>The engine colour of a token.</summary>
    public static Color C(UiColor colour) => new(colour.R / 255f, colour.G / 255f, colour.B / 255f, colour.A / 255f);

    /// <summary>Marks <paramref name="surface"/> as paper or cream: the text of everything under it is ink (<see cref="PaperTheme"/>).</summary>
    public static T OnPaper<T>(T surface) where T : Control
    {
        surface.Theme = Current.PaperTheme;
        return surface;
    }

    /// <summary>
    /// A flat paper box for a panel that still sets its own padding and corners (the panels the design has not redrawn): paper with a plum outline. A panel built
    /// from the kit uses <see cref="PanelFrame"/> instead.
    /// </summary>
    public static StyleBoxFlat PaperBox() => FlatBox(UiTokens.Paper, UiTokens.Plum);

    /// <summary>A flat cream box with a plum outline, for a prompt or a strip that sets its own padding and corners.</summary>
    public static StyleBoxFlat CreamBox() => FlatBox(UiTokens.Cream, UiTokens.Plum);

    private static StyleBoxFlat FlatBox(UiColor fill, UiColor line)
    {
        var box = new StyleBoxFlat { BgColor = C(fill), BorderColor = C(line), AntiAliasing = true };
        box.SetBorderWidthAll(2);
        return box;
    }

    /// <summary>Calls <see cref="IKitControl.ApplyScale"/> on every kit control at or under <paramref name="root"/>.</summary>
    public static void ApplyScale(Node root, KitMetrics metrics)
    {
        if (root is IKitControl kit) kit.ApplyScale(metrics);
        var count = root.GetChildCount(true);
        for (var i = 0; i < count; i++) ApplyScale(root.GetChild(i, true), metrics);
    }

    // ---------------- pieces ----------------

    /// <summary>True when the theme has a picture for <paramref name="key"/>.</summary>
    public bool Has(string key) => Find(key) is not null;

    private Piece? Find(string key)
    {
        if (_pieces.TryGetValue(key, out var known)) return known;
        Piece? piece = null;
        if (_catalog is not null && _catalog.TryFind(key, out var path, out var asset) && File(path) is { } texture)
        {
            var region = asset.Region ?? new AtlasRegion(0, 0, texture.GetWidth(), texture.GetHeight());
            if (region.FitsIn(texture.GetWidth(), texture.GetHeight()))
                piece = new Piece { Region = region, Texture = texture, TextureRid = texture.GetRid(), Source = new Rect2(region.X, region.Y, region.Width, region.Height) };
            else _catalog.WarnOnce(key, $"[theme] asset '{key}': its region lies outside {path}; drawing a flat box");
        }
        return _pieces[key] = piece;
    }

    private Texture2D? File(string path)
    {
        if (_files.TryGetValue(path, out var known)) return known;
        var resource = "res://" + path;
        return _files[path] = ResourceLoader.Exists(resource) ? ResourceLoader.Load<Texture2D>(resource) : null;
    }

    private Font? LoadFont(string key)
    {
        if (_catalog is null || !_catalog.TryFind(key, out var path, out _)) return null;
        var resource = "res://" + path;
        return ResourceLoader.Exists(resource) ? ResourceLoader.Load<Font>(resource) : null;
    }

    /// <summary>
    /// The picture of an <c>icon.*</c> key (an item, a skill, a status, a job), or null when no theme has it. Loaded once. A key whose entry names a piece of
    /// an atlas page (the game's icons, T-1061) gets that piece; a key with a file of its own (the placeholders) gets the file.
    /// </summary>
    public Texture2D? Icon(string? key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        if (_icons.TryGetValue(key, out var known)) return known;
        Texture2D? texture = null;
        if (AtlasIcon(key) is { } piece) texture = new AtlasTexture { Atlas = piece.Texture, Region = piece.Source, FilterClip = true };
        else if (_catalog is not null && _catalog.TryFind(key, out var path, out _)) texture = File(path);
        return _icons[key] = texture;
    }

    /// <summary>
    /// True when the picture of <paramref name="key"/> carries its own plate or frame (T-1061, D-1047: the game's icons, which ship on atlas pages, draw the status
    /// frame and the equipment corner themselves), so a caller does not draw the UI's frame around it. The placeholders are bare pictures.
    /// </summary>
    public bool IconHasPlate(string? key) => !string.IsNullOrEmpty(key) && AtlasIcon(key) is not null;

    /// <summary>The atlas piece of an icon whose entry has a region (T-1061), or null for an icon that is a file of its own.</summary>
    private Piece? AtlasIcon(string key) => _catalog is not null && _catalog.TryFind(key, out _, out var asset) && asset.Region is not null ? Find(key) : null;

    // ---------------- the icon sheet ----------------

    private const int IconCell = 64;        // the largest icon the sheet takes, in pixels
    private const int IconPitch = 66;       // a cell and a clear pixel around it, so a neighbour never bleeds in when the icon is scaled
    private const int IconSheetSize = 1024; // 15 x 15 cells: 4 MB on the GPU
    private readonly Dictionary<string, Rect2> _iconRegions = new(StringComparer.Ordinal);
    private readonly HashSet<string> _iconsApart = new(StringComparer.Ordinal);
    private Image? _iconImage;
    private ImageTexture? _iconSheet;
    private bool _iconSheetDirty;

    /// <summary>How many icons are on the icon sheet (for measuring).</summary>
    public int IconSheetCount => _iconRegions.Count;

    /// <summary>
    /// The place of an icon on the skin's icon sheet (T-1046, ARCHITECTURE §9), or false when it has none. The themes ship each icon as a file of its own, and
    /// a painted grid would pay one draw call for each different icon in view (a Sell tab of 48 cells: 48). So the first time an icon is painted its pixels
    /// are copied onto one sheet the skin keeps, and every icon on the sheet is drawn from that one texture: one draw call for all of them. Only icons up to
    /// 64 x 64 pixels go on it, and only while it has room (225 cells); a larger icon, or one past the room, is drawn from its own file as before. An icon that
    /// ships on an atlas page (the game's theme, T-1061) is not copied: its page is the sheet.
    /// </summary>
    public bool TryIconRegion(string? key, out Texture2D sheet, out Rect2 source)
    {
        sheet = null!;
        source = default;
        if (string.IsNullOrEmpty(key)) return false;
        // T-1061: an icon that ships on an atlas page is drawn straight from the page, so every icon on one page shares a draw call and nothing is copied.
        if (AtlasIcon(key) is { } piece)
        {
            sheet = piece.Texture;
            source = piece.Source;
            return true;
        }
        if (_iconRegions.TryGetValue(key, out source))
        {
            sheet = _iconSheet!;
            return true;
        }
        if (_iconsApart.Contains(key)) return false;
        var perRow = IconSheetSize / IconPitch;
        var texture = Icon(key);
        var image = texture is null || texture.GetWidth() > IconCell || texture.GetHeight() > IconCell || _iconRegions.Count >= perRow * perRow ? null : texture.GetImage();
        if (image is null || image.IsEmpty())
        {
            _iconsApart.Add(key);
            return false;
        }
        if (image.IsCompressed()) image.Decompress();
        if (image.GetFormat() != Image.Format.Rgba8) image.Convert(Image.Format.Rgba8);
        _iconImage ??= Image.CreateEmpty(IconSheetSize, IconSheetSize, false, Image.Format.Rgba8);
        var at = new Vector2I(_iconRegions.Count % perRow * IconPitch + 1, _iconRegions.Count / perRow * IconPitch + 1);
        _iconImage.BlitRect(image, new Rect2I(0, 0, image.GetWidth(), image.GetHeight()), at);
        source = new Rect2(at.X, at.Y, image.GetWidth(), image.GetHeight());
        _iconRegions[key] = source;
        _iconSheet ??= ImageTexture.CreateFromImage(_iconImage);
        _iconSheetDirty = true;
        sheet = _iconSheet;
        return true;
    }

    /// <summary>Sends the icon sheet to the GPU when icons were added since the last time: once, before a painter draws its pictures.</summary>
    public void FlushIconSheet()
    {
        if (!_iconSheetDirty || _iconSheet is null || _iconImage is null) return;
        _iconSheetDirty = false;
        _iconSheet.Update(_iconImage);
    }

    /// <summary>A UI piece as a texture of its own (a button's glyph), or null when the theme has none. Made once per key.</summary>
    public Texture2D? Texture(string key)
    {
        if (_atlasTextures.TryGetValue(key, out var known)) return known;
        AtlasTexture? texture = null;
        if (Find(key) is { } piece) texture = new AtlasTexture { Atlas = piece.Texture, Region = piece.Source, FilterClip = true };
        return _atlasTextures[key] = texture;
    }

    /// <summary>
    /// The atlas texture of a piece and the middle of its region as a UV (0 to 1), or false when the theme has none. A caller that draws plain triangles (the
    /// HUD's cooldown sweep) samples a white piece's middle this way, so its triangles share the atlas's draw call.
    /// </summary>
    public bool TryMiddle(string key, out Texture2D texture, out Vector2 uv)
    {
        if (Find(key) is { } piece)
        {
            texture = piece.Texture;
            uv = (piece.Source.Position + piece.Source.Size / 2) / new Vector2(Math.Max(1, texture.GetWidth()), Math.Max(1, texture.GetHeight()));
            return true;
        }
        texture = null!;
        uv = Vector2.Zero;
        return false;
    }

    /// <summary>
    /// True when the theme's picture for <paramref name="key"/> is a plain sprite, not a nine-patch. The renderer starts a new draw call whenever it goes from one
    /// kind to the other, so a canvas that paints many pieces draws its nine-patches first and its sprites after (the HUD's canvas does).
    /// </summary>
    public bool IsSprite(string key) => Find(key) is { } piece && !piece.Region.IsNinePatch;

    /// <summary>The size of a piece in dp at 100%, or zero when the theme has none.</summary>
    public Vector2 SizeDp(string key) => Find(key) is { } piece ? new Vector2((float)piece.Region.WidthDp, (float)piece.Region.HeightDp) : Vector2.Zero;

    /// <summary>
    /// Draws a piece into <paramref name="rect"/> of a control (call it from <c>_Draw</c>): a nine-patch keeps its corners at the UI scale, a sprite fills the
    /// rectangle. A key the theme lacks is drawn as its flat fallback; a glyph the theme lacks is not drawn. <paramref name="fitHeight"/> scales the piece to the
    /// rectangle's height (a bar of any thickness keeps round ends).
    /// </summary>
    public void Draw(CanvasItem on, string key, Rect2 rect, Color? tint = null, bool fitHeight = false)
    {
        var colour = tint ?? Colors.White;
        if (Find(key) is not null) DrawPiece(on.GetCanvasItem(), key, rect, colour, fitHeight);
        else if (Fallback(key, colour) is { } flat) on.DrawStyleBox(flat, rect);
    }

    internal void DrawPiece(Rid item, string key, Rect2 rect, Color tint, bool fitHeight)
    {
        if (Find(key) is not { } piece || rect.Size.X <= 0 || rect.Size.Y <= 0) return;
        var r = piece.Region;
        if (!r.IsNinePatch)
        {
            var sx = rect.Size.X / Math.Max(1, r.Width - r.ExpandLeft - r.ExpandRight);
            var sy = rect.Size.Y / Math.Max(1, r.Height - r.ExpandTop - r.ExpandBottom);
            RenderingServer.CanvasItemAddTextureRectRegion(item, new Rect2(rect.Position.X - r.ExpandLeft * sx, rect.Position.Y - r.ExpandTop * sy, r.Width * sx, r.Height * sy),
                piece.TextureRid, piece.Source, tint);
            return;
        }
        // Canvas units per pixel of the image. A rectangle smaller than the piece's corners shrinks the piece so the corners still meet.
        var s = fitHeight ? rect.Size.Y / Math.Max(1, r.Height - r.ExpandTop - r.ExpandBottom) : UnitScale / (float)r.Density;
        var cornersX = r.MarginLeft + r.MarginRight - r.ExpandLeft - r.ExpandRight;
        var cornersY = r.MarginTop + r.MarginBottom - r.ExpandTop - r.ExpandBottom;
        if (cornersX > 0 && cornersX * s > rect.Size.X) s = rect.Size.X / cornersX;
        if (cornersY > 0 && cornersY * s > rect.Size.Y) s = rect.Size.Y / cornersY;
        if (s <= 0) return;
        var target = new Rect2(-r.ExpandLeft, -r.ExpandTop, rect.Size.X / s + r.ExpandLeft + r.ExpandRight, rect.Size.Y / s + r.ExpandTop + r.ExpandBottom);
        var mode = r.Tile ? RenderingServer.NinePatchAxisMode.TileFit : RenderingServer.NinePatchAxisMode.Stretch;
        RenderingServer.CanvasItemAddSetTransform(item, new Transform2D(new Vector2(s, 0), new Vector2(0, s), rect.Position));
        RenderingServer.CanvasItemAddNinePatch(item, target, piece.Source, piece.TextureRid, new Vector2(r.MarginLeft, r.MarginTop), new Vector2(r.MarginRight, r.MarginBottom), mode, mode, true, tint);
        RenderingServer.CanvasItemAddSetTransform(item, Transform2D.Identity);
    }

    // ---------------- the flat fallback ----------------

    private readonly struct Flat
    {
        public Flat(UiColor? fill, UiColor? line, float borderDp, float radiusDp)
        {
            Fill = fill;
            Line = line;
            BorderDp = borderDp;
            RadiusDp = radiusDp;
        }

        public readonly UiColor? Fill;
        public readonly UiColor? Line;
        public readonly float BorderDp;
        public readonly float RadiusDp;
    }

    /// <summary>What each frame looks like without art: a fill, an outline, their sizes. White pieces (tags, the stamp, the dot) take the caller's tint.</summary>
    private static Flat? FlatOf(string key) => key switch
    {
        UiKeys.PanelFrame => new Flat(UiTokens.Paper, UiTokens.Plum, 3, 16),
        UiKeys.PanelTitle => new Flat(UiTokens.Manila, null, 0, 12),
        UiKeys.TabOn => new Flat(UiTokens.Paper, UiTokens.Plum, 2, 10),
        UiKeys.TabOff => new Flat(UiTokens.TabOff, UiTokens.Plum, 2, 10),
        UiKeys.ButtonPrimary => new Flat(UiTokens.Sun, UiTokens.Plum, 2.5f, 12),
        UiKeys.ButtonSecondary => new Flat(UiTokens.Cream, UiTokens.Plum, 2.5f, 12),
        UiKeys.ButtonDanger => new Flat(UiTokens.Danger, UiTokens.Plum, 2.5f, 12),
        UiKeys.ButtonOff => new Flat(UiTokens.OffBack, UiTokens.OffText, 1.5f, 12),
        UiKeys.ButtonShadow => new Flat(UiTokens.Plum, null, 0, 12),
        UiKeys.ButtonFocus => new Flat(null, UiTokens.Navy, 3, 14),
        UiKeys.Well => new Flat(UiTokens.Cream, UiTokens.WellLine, 2, 12),
        UiKeys.Field => new Flat(UiTokens.Cream, UiTokens.Plum, 2, 10),
        UiKeys.CellNormal or UiKeys.RowNormal => new Flat(UiTokens.Cream, UiTokens.CellLine, 2, 10),
        UiKeys.CellEmpty or UiKeys.RowLocked => new Flat(null, UiTokens.Line, 1, 10),
        UiKeys.CellRing => new Flat(null, UiTokens.Navy, 3, 12),
        UiKeys.CellTick => new Flat(UiTokens.Navy, null, 0, 9),
        UiKeys.ChipSolid or UiKeys.IdCardFrame => new Flat(UiTokens.Cream, UiTokens.Plum, 2.5f, 12),
        UiKeys.ChipDashed => new Flat(UiTokens.Cream, UiTokens.Plum, 1, 12),
        UiKeys.Note => new Flat(UiTokens.Sticky, UiTokens.Plum, 2, 3),
        UiKeys.PortraitMask => new Flat(UiTokens.White, null, 0, 10),
        UiKeys.PortraitFrame or UiKeys.MinimapFrame => new Flat(null, UiTokens.Plum, 2, 10),
        UiKeys.BarTrack => new Flat(UiTokens.Ink, null, 0, 7),
        UiKeys.BarHp or UiKeys.BarBoss => new Flat(UiTokens.Hp, null, 0, 5),
        UiKeys.BarSp => new Flat(UiTokens.Sp, null, 0, 5),
        UiKeys.BarExp or UiKeys.BarCast or UiKeys.BarHeavy => new Flat(UiTokens.Sun, null, 0, 5),
        UiKeys.BarWeight or UiKeys.BarKpi => new Flat(UiTokens.Mint, null, 0, 5),
        UiKeys.SlotRing => new Flat(UiTokens.Cream, UiTokens.Plum, 3, 30),
        UiKeys.SlotMask => new Flat(UiTokens.White, null, 0, 30),
        UiKeys.AttackUp or UiKeys.AttackPressed => new Flat(UiTokens.Attack, UiTokens.Ink, 4, 46),
        UiKeys.StatusBuff => new Flat(UiTokens.Cream, UiTokens.Ok, 2, 8),
        UiKeys.StatusDebuff => new Flat(UiTokens.Cream, UiTokens.Danger, 2, 2),
        UiKeys.Stamp or UiKeys.TagOutline => new Flat(null, UiTokens.White, 2, 6),
        UiKeys.TagPill => new Flat(UiTokens.White, null, 0, 8),
        UiKeys.Dot => new Flat(UiTokens.White, null, 0, 12),
        UiKeys.ToastSolid => new Flat(UiTokens.Ink, UiTokens.Cream, 2, 18),
        UiKeys.ToastDashed => new Flat(UiTokens.Ink, UiTokens.RefusalLine, 1, 18),
        UiKeys.ToastBand => new Flat(UiTokens.Navy, UiTokens.Cream, 2, 18),
        UiKeys.WarnLine => new Flat(UiTokens.WarnBack, UiTokens.Danger, 1, 10),
        UiKeys.PipOn => new Flat(UiTokens.Sun, UiTokens.Plum, 2, 3),
        UiKeys.PipOff => new Flat(null, UiTokens.Plum, 2, 3),
        UiKeys.ScrollGrabber => new Flat(UiTokens.Mute, null, 0, 3),
        _ => null, // glyphs, the clip, the tape: decoration with no flat form
    };

    private StyleBoxFlat? Fallback(string key, Color tint)
    {
        if (FlatOf(key) is not { } flat) return null;
        var id = (key, tint.ToRgba32());
        if (_flats.TryGetValue(id, out var known)) return known;
        var box = new StyleBoxFlat { AntiAliasing = true, DrawCenter = flat.Fill is not null };
        if (flat.Fill is { } fill) box.BgColor = C(fill) * tint;
        if (flat.Line is { } line) box.BorderColor = C(line) * tint;
        Size(box, flat.BorderDp, flat.RadiusDp);
        _scaled.Add(new Scaled { Box = box, BorderDp = flat.BorderDp, RadiusDp = flat.RadiusDp, FixedPad = true, PadDp = new float[] { -1, -1, -1, -1 } });
        return _flats[id] = box;
    }

    private void Size(StyleBoxFlat box, float borderDp, float radiusDp)
    {
        box.SetBorderWidthAll(borderDp <= 0 ? 0 : Math.Max(1, Mathf.RoundToInt(borderDp * UnitScale)));
        box.SetCornerRadiusAll(Mathf.RoundToInt(radiusDp * UnitScale));
    }

    // ---------------- style boxes ----------------

    /// <summary>
    /// A new style box for a frame key, with its padding in dp (left, top, right, bottom): the atlas piece, or the flat fallback. It follows the UI scale from now
    /// on. <paramref name="underKey"/> draws a second piece below it, moved by <paramref name="underOffsetDp"/> (a button's shadow); <paramref name="faceOffsetDp"/>
    /// moves the face (a pressed button).
    /// </summary>
    public StyleBox Box(string key, float padLeft = 0, float padTop = 0, float padRight = 0, float padBottom = 0, Color? tint = null, string? underKey = null,
        Vector2 underOffsetDp = default, Vector2 faceOffsetDp = default, bool fixedPad = false)
    {
        var colour = tint ?? Colors.White;
        StyleBox box;
        var scaled = new Scaled { PadDp = new[] { padLeft, padTop, padRight, padBottom }, FixedPad = fixedPad };
        if (Find(key) is not null)
        {
            box = new KitBox { Skin = this, Key = key, Tint = colour, UnderKey = underKey is not null && Find(underKey) is not null ? underKey : null, UnderOffsetDp = underOffsetDp, FaceOffsetDp = faceOffsetDp };
        }
        else if (FlatOf(key) is { } flat)
        {
            var flatBox = new StyleBoxFlat { AntiAliasing = true, DrawCenter = flat.Fill is not null };
            if (flat.Fill is { } fill) flatBox.BgColor = C(fill) * colour;
            if (flat.Line is { } line) flatBox.BorderColor = C(line) * colour;
            scaled.BorderDp = flat.BorderDp;
            scaled.RadiusDp = flat.RadiusDp;
            box = flatBox;
        }
        else
        {
            box = new StyleBoxEmpty();
        }
        scaled.Box = box;
        (_building ?? _scaled).Add(scaled);
        Resize(scaled);
        return box;
    }

    private readonly Dictionary<(string Key, uint Tint, float Left, float Top, float Right, float Bottom), StyleBox> _shared = new();

    /// <summary>
    /// A style box many controls share (every dark tag has the same pill): made once per key, padding and tint, so a control that changes its look never makes a
    /// new one. Do not change its properties.
    /// </summary>
    public StyleBox SharedBox(string key, float padLeft, float padTop, float padRight, float padBottom, UiColor tint)
    {
        var colour = C(tint);
        var id = (key, colour.ToRgba32(), padLeft, padTop, padRight, padBottom);
        if (_shared.TryGetValue(id, out var known)) return known;
        return _shared[id] = Box(key, padLeft, padTop, padRight, padBottom, colour);
    }

    private void Resize(Scaled scaled)
    {
        var unit = scaled.FixedPad ? 1f : UnitScale;
        for (var side = 0; side < 4; side++)
            if (scaled.PadDp[side] >= 0) scaled.Box.SetContentMargin((Side)side, scaled.PadDp[side] * unit);
        if (scaled.Box is StyleBoxFlat flat) Size(flat, scaled.BorderDp, scaled.RadiusDp);
    }

    // ---------------- the theme ----------------

    /// <summary>
    /// Lays the skin out for a screen and UI scale with no control to hand the theme to (before a HUD exists): every style box's padding and every font size, in
    /// both copies of the theme. <paramref name="bodyFontPx"/> is the default font size (the HUD's body text), in canvas units.
    /// </summary>
    public void Apply(KitMetrics metrics, int bodyFontPx)
    {
        Metrics = metrics;
        _bodyFontPx = bodyFontPx;
        foreach (var scaled in _scaled) Resize(scaled);
        for (var i = 0; i < _themes.Length; i++) Resize(i);
    }

    /// <summary>
    /// Lays the skin out for the control that carries <see cref="Theme"/> (the HUD's root), on every layout. A theme passes each change on to every control
    /// under it, and a new scale is a few hundred changes (measured: seconds for one layout of the HUD). So there are two copies of the theme: the one that is not
    /// on the control is changed, then the control takes it, and the controls hear of it once. Nothing happens when nothing changed.
    /// </summary>
    public void Apply(Control root, KitMetrics metrics, int bodyFontPx)
    {
        if (root.Theme == Theme && metrics.Same(Metrics) && bodyFontPx == _bodyFontPx) return;
        Metrics = metrics;
        _bodyFontPx = bodyFontPx;
        foreach (var scaled in _scaled) Resize(scaled);
        var spare = root.Theme == Theme ? 1 - _active : _active;
        Resize(spare);
        _active = spare;
        root.Theme = Theme;
    }

    private void Resize(int theme)
    {
        foreach (var scaled in _themeBoxes[theme]) Resize(scaled);
        _themes[theme].DefaultFontSize = _bodyFontPx;
        Sizes(_themes[theme], Metrics);
    }

    private static void Sizes(Theme theme, KitMetrics m)
    {
        void Font(string type, double dp) => theme.SetFontSize("font_size", type, m.Font(dp));
        Font(KitStyle.PanelTitle, m.Short ? UiTokens.TitleShortDp : UiTokens.TitleDp);
        Font(KitStyle.Heading, UiTokens.HeadingDp);
        foreach (var type in new[] { KitStyle.Body, KitStyle.BodyBold, KitStyle.Muted, KitStyle.Better, KitStyle.Worse, KitStyle.Accent, KitStyle.OnDark, KitStyle.World })
            Font(type, UiTokens.BodyDp);
        Font(KitStyle.Warn, UiTokens.SmallDp);
        Font(KitStyle.Caption, UiTokens.CaptionDp);
        Font(KitStyle.Section, UiTokens.CaptionDp);
        Font(KitStyle.Number, UiTokens.ButtonDp);
        Font(KitStyle.Stepper, UiTokens.StepperDp);
        Font(KitStyle.TabOn, m.Short ? UiTokens.SmallDp : UiTokens.BodyDp);
        Font(KitStyle.TabOff, m.Short ? UiTokens.SmallDp : UiTokens.BodyDp);
        foreach (ButtonKind kind in Enum.GetValues<ButtonKind>())
            foreach (ButtonSize size in Enum.GetValues<ButtonSize>())
            {
                var type = KitStyle.Button(kind, size);
                Font(type, size == ButtonSize.Small ? UiTokens.SmallDp : UiTokens.ButtonDp);
                theme.SetConstant("icon_max_width", type, Mathf.RoundToInt((float)m.Px(size == ButtonSize.Small ? 18 : 22)));
                theme.SetConstant("h_separation", type, Mathf.RoundToInt((float)m.Px(6)));
            }
        var outline = Math.Max(2, Mathf.RoundToInt((float)m.Px(3)));
        theme.SetConstant("outline_size", KitStyle.World, outline);
        theme.SetConstant("outline_size", "Label", outline);
        theme.SetConstant("outline_size", "RichTextLabel", outline);
    }

    /// <summary>The text styles: a name, its colour on paper, whether it is bold. In both themes, so a style keeps its own colour on any surface.</summary>
    private static readonly (string Style, UiColor Colour, bool Bold)[] TextStyles =
    {
        (KitStyle.PanelTitle, UiTokens.Ink, true), (KitStyle.Heading, UiTokens.Ink, true), (KitStyle.Body, UiTokens.Ink, false), (KitStyle.BodyBold, UiTokens.Ink, true),
        (KitStyle.Muted, UiTokens.Mute, false), (KitStyle.Caption, UiTokens.Mute, true), (KitStyle.Section, UiTokens.Mute, true), (KitStyle.Number, UiTokens.Ink, true),
        (KitStyle.Stepper, UiTokens.Ink, true), (KitStyle.Better, UiTokens.Ok, true), (KitStyle.Worse, UiTokens.Danger, true), (KitStyle.Accent, UiTokens.Navy, true),
        (KitStyle.OnDark, UiTokens.Cream, true), (KitStyle.Warn, UiTokens.WarnText, true), (KitStyle.World, UiTokens.WorldText, true),
    };

    private static readonly string[] CheckTypes = { "CheckBox", "CheckButton", "OptionButton", "MenuButton" };
    private static readonly string[] CheckColours = { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color", "font_hover_pressed_color" };

    private static void TextColours(Theme theme, bool paper)
    {
        var plum = C(UiTokens.Plum);
        var plain = paper ? C(UiTokens.Ink) : C(UiTokens.WorldText);
        theme.SetColor("font_color", "Label", plain);
        theme.SetColor("font_outline_color", "Label", plum);
        theme.SetConstant("outline_size", "Label", paper ? 0 : 3);
        theme.SetColor("default_color", "RichTextLabel", plain);
        theme.SetColor("font_outline_color", "RichTextLabel", plum);
        theme.SetConstant("outline_size", "RichTextLabel", paper ? 0 : 3);
        foreach (var (style, colour, _) in TextStyles)
        {
            theme.SetColor("font_color", style, C(colour));
            theme.SetColor("font_outline_color", style, plum);
            theme.SetConstant("outline_size", style, style == KitStyle.World ? 3 : 0);
        }
        foreach (var type in CheckTypes)
        {
            foreach (var name in CheckColours) theme.SetColor(name, type, plain);
            theme.SetColor("font_disabled_color", type, paper ? C(UiTokens.OffText) : C(UiTokens.Line));
        }
    }

    /// <summary>Paper's own theme: ink for plain text, and each text style's colour again (the nearest theme answers first, so a style must be here to keep its colour).</summary>
    private static Theme BuildPaperTheme()
    {
        var theme = new Theme();
        TextColours(theme, true);
        return theme;
    }

    private Theme BuildTheme()
    {
        var theme = new Theme();
        if (Regular is not null) theme.DefaultFont = Regular;
        var ink = C(UiTokens.Ink);
        var cream = C(UiTokens.Cream);
        var mute = C(UiTokens.Mute);
        var white = C(UiTokens.White);
        var press = (float)UiSizes.ButtonPress.Normal;

        // Text: cream with a plum edge where the world is behind it; each style has its own colour.
        foreach (var (style, _, bold) in TextStyles)
        {
            theme.SetTypeVariation(style, "Label");
            if (bold) theme.SetFont("font", style, Bold);
        }
        TextColours(theme, false);

        // Buttons. The plain Button keeps the engine's 4 unit padding, so the panels the design has not redrawn lay out as before; the kit's own have 16 dp.
        void Buttons(string type, string face, Color text, float padX, bool kit)
        {
            if (type != "Button") theme.SetTypeVariation(type, "Button");
            var padY = kit ? press : 4f;
            var normal = Box(face, padX, padY, padX, padY, underKey: UiKeys.ButtonShadow, underOffsetDp: new Vector2(0, press), fixedPad: !kit);
            var pressed = kit
                ? Box(face, padX, padY + press, padX, Math.Max(0, padY - press), faceOffsetDp: new Vector2(0, press))
                : Box(face, padX, padY, padX, padY, faceOffsetDp: new Vector2(0, press), fixedPad: true);
            var off = Box(UiKeys.ButtonOff, padX, padY, padX, padY, fixedPad: !kit);
            theme.SetStylebox("normal", type, normal);
            theme.SetStylebox("hover", type, normal);
            theme.SetStylebox("pressed", type, pressed);
            theme.SetStylebox("hover_pressed", type, pressed);
            theme.SetStylebox("disabled", type, off);
            theme.SetStylebox("focus", type, Box(UiKeys.ButtonFocus));
            foreach (var name in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color", "font_hover_pressed_color" }) theme.SetColor(name, type, text);
            theme.SetColor("font_disabled_color", type, C(UiTokens.OffText));
            foreach (var name in new[] { "icon_normal_color", "icon_hover_color", "icon_pressed_color", "icon_focus_color", "icon_hover_pressed_color" }) theme.SetColor(name, type, text);
            theme.SetColor("icon_disabled_color", type, C(UiTokens.OffText));
            theme.SetConstant("outline_size", type, 0);
            if (kit) theme.SetFont("font", type, Bold);
        }
        Buttons("Button", UiKeys.ButtonSecondary, ink, 4, false);
        foreach (ButtonKind kind in Enum.GetValues<ButtonKind>())
            foreach (ButtonSize size in Enum.GetValues<ButtonSize>())
            {
                var face = kind == ButtonKind.Primary ? UiKeys.ButtonPrimary : kind == ButtonKind.Danger ? UiKeys.ButtonDanger : UiKeys.ButtonSecondary;
                var pad = size == ButtonSize.Icon ? 4f : (float)(size == ButtonSize.Small ? UiSizes.ButtonSmallPadding.Normal : UiSizes.ButtonPadding.Normal);
                Buttons(KitStyle.Button(kind, size), face, C(KitMarks.ColoursOf(kind).Text), pad, true);
            }
        foreach (var (type, key) in new[] { (KitStyle.TabOn, UiKeys.TabOn), (KitStyle.TabOff, UiKeys.TabOff) })
        {
            theme.SetTypeVariation(type, "Button");
            var tab = Box(key, 14, 2, 14, 2);
            foreach (var name in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" }) theme.SetStylebox(name, type, tab);
            theme.SetStylebox("focus", type, new StyleBoxEmpty());
            foreach (var name in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color", "font_hover_pressed_color", "font_disabled_color" }) theme.SetColor(name, type, ink);
            theme.SetFont("font", type, Bold);
        }
        theme.SetTypeVariation(KitStyle.Bare, "Button");
        foreach (var name in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled", "focus" }) theme.SetStylebox(name, KitStyle.Bare, new StyleBoxEmpty());
        foreach (var name in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color", "font_hover_pressed_color", "font_disabled_color" }) theme.SetColor(name, KitStyle.Bare, ink);

        // Surfaces.
        void Surface(string type, string key, float pad)
        {
            if (type != "PanelContainer" && type != "Panel") theme.SetTypeVariation(type, "PanelContainer");
            theme.SetStylebox("panel", type, Box(key, pad, pad, pad, pad));
        }
        // No padding on the plain panel, as the engine's own has none: the HUD's old read-outs keep their sizes until the parts that redraw them arrive.
        Surface("PanelContainer", UiKeys.PanelFrame, 0);
        Surface("Panel", UiKeys.PanelFrame, 0);
        Surface(KitStyle.Well, UiKeys.Well, 8);
        Surface(KitStyle.Chip, UiKeys.ChipSolid, 8);
        Surface(KitStyle.ChipDashed, UiKeys.ChipDashed, 8);
        Surface(KitStyle.Note, UiKeys.Note, 8);
        Surface(KitStyle.Field, UiKeys.Field, 4);
        Surface(KitStyle.WarnBox, UiKeys.WarnLine, 6);
        theme.SetTypeVariation(KitStyle.TitleBar, "PanelContainer");
        theme.SetStylebox("panel", KitStyle.TitleBar, Box(UiKeys.PanelTitle, 16, 0, 8, 3));
        foreach (MessageKind kind in Enum.GetValues<MessageKind>())
        {
            theme.SetTypeVariation(KitStyle.Message(kind), "PanelContainer");
            theme.SetStylebox("panel", KitStyle.Message(kind), Box(KitMarks.FrameOf(kind), 14, 6, 14, 6));
        }

        // Fields: cream with a plum outline, wherever they are.
        var field = Box(UiKeys.Field, 4, 4, 4, 4, fixedPad: true);
        foreach (var type in new[] { "LineEdit", "TextEdit" })
        {
            theme.SetStylebox("normal", type, field);
            theme.SetStylebox("read_only", type, field);
            theme.SetStylebox("focus", type, Box(UiKeys.ButtonFocus));
            theme.SetColor("font_color", type, ink);
            theme.SetColor("font_uneditable_color", type, mute);
            theme.SetColor("font_placeholder_color", type, mute);
            theme.SetColor("caret_color", type, ink);
            theme.SetColor("font_selected_color", type, white);
            theme.SetColor("selection_color", type, C(UiTokens.Navy));
            theme.SetConstant("outline_size", type, 0);
        }

        // Bars and scroll bars.
        theme.SetStylebox("background", "ProgressBar", Box(UiKeys.BarTrack));
        theme.SetStylebox("fill", "ProgressBar", Box(UiKeys.BarExp));
        theme.SetColor("font_color", "ProgressBar", cream);
        foreach (var bar in new[] { "VScrollBar", "HScrollBar" })
        {
            // The engine's own widths (8 units), so a list that scrolls keeps the room it had.
            var track = new StyleBoxFlat { BgColor = C(UiTokens.Line.WithAlpha(0.5)) };
            track.SetCornerRadiusAll(4);
            theme.SetStylebox("scroll", bar, track);
            foreach (var name in new[] { "grabber", "grabber_highlight", "grabber_pressed" }) theme.SetStylebox(name, bar, Box(UiKeys.ScrollGrabber, 4, 4, 4, 4, fixedPad: true));
        }
        return theme;
    }
}
