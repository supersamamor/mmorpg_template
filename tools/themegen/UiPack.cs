using System.Text.Json.Nodes;

namespace Game.ThemeGen;

/// <summary>
/// The UI art of the game's theme <c>themes/office</c> (T-1046, design D-1045 "Component kit" sections 5 and 6): every frame, sprite and glyph of the kit, drawn
/// from code as flat vector shapes in the approved colours and packed into one atlas image, with the manifest that maps each <c>ui.*</c> key to its piece. The pack
/// holds only this; the client finds everything else in <c>default</c>. Nothing here names game content, and no text is drawn into any picture.
/// </summary>
public static class UiPack
{
    /// <summary>The theme the UI art belongs to.</summary>
    public const string Theme = "office";

    /// <summary>The atlas image, relative to the theme folder.</summary>
    public const string AtlasFile = "ui/atlas.png";

    /// <summary>Pixels in one dp: the art is drawn at twice the design's size, so it stays sharp on a phone.</summary>
    public const int Density = 2;

    /// <summary>The atlas is at most this wide and high (ARCHITECTURE §9).</summary>
    public const int MaxSize = 1024;

    /// <summary>Folders the generator owns inside the theme; files in them that it does not produce are stale.</summary>
    public static readonly string[] OwnedFolders = { "ui", IconPack.Folder, "vfx" };   // vfx: the effect sprite sheet (T-1092)

    /// <summary>Pixels in one dp for the glyphs: 48 pixels for the design's 32 dp drawing. They are shown at 16 to 24 dp.</summary>
    public const double GlyphDensity = 1.5;

    private const int Gap = 2; // clear pixels between pieces, so filtering never mixes neighbours

    /// <summary>The colours the art is drawn in, by token name. A test holds them equal to the client's <c>UiTokens</c>.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Palette = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Ink"] = "#33263f", ["Plum"] = "#4a3a5c", ["Mute"] = "#665a73", ["Cream"] = "#fffaf0", ["Paper"] = "#fbf1dc", ["Manila"] = "#f3cf7a", ["TabOff"] = "#e9d6ac",
        ["Sticky"] = "#ffe98a", ["Sun"] = "#f7bb30", ["Navy"] = "#3d5288", ["Hp"] = "#e2495b", ["Sp"] = "#3f8fd0", ["Mint"] = "#8fe3bf", ["Ok"] = "#17694a",
        ["Danger"] = "#c2283a", ["Steel"] = "#aab4c6", ["WarnBack"] = "#ffe3e3", ["OffBack"] = "#ddd5c6", ["Attack"] = "#c9324a", ["White"] = "#ffffff",
        ["WellLine"] = "#cdbb99", ["CellLine"] = "#b9a888", ["Line"] = "#d9c8a6", ["RefusalLine"] = "#ffb3b3",
    };

    private static Rgba C(string token, float alpha = 1) => Rgba.Hex(Palette[token], alpha);

    /// <summary>One piece of the atlas before packing.</summary>
    private sealed record Piece(string Key, UiCanvas Canvas, int[] Margin, int[] Expand, bool Tile);

    /// <summary>
    /// Every file of the theme, keyed by path relative to the themes directory (forward slashes): the UI atlas, the icon pages (T-1061, <see cref="IconPack"/>)
    /// and the one manifest of both. <paramref name="icons"/> are the packed icons; left out, they are drawn from the repository's content and drawings.
    /// The manifest keeps the sound entries, the <c>audio</c> table and the model entries already in the theme's manifest under <paramref name="themesDir"/> (the
    /// repository's <c>themes</c> when left out): sounds are chosen into the theme by <c>tools/soundgen</c> (T-1049, the game's music) and models by
    /// <c>tools/meshgen</c> (T-1036), never drawn here.
    /// </summary>
    public static SortedDictionary<string, byte[]> Generate(IconPack.Result? icons = null, string? themesDir = null)
    {
        icons ??= IconPack.Generate(Path.Combine(RepoRoot(), "content"), Path.Combine(RepoRoot(), IconPack.SourceFolder));
        var pieces = Pieces();
        // Tallest first, then by key: the order never depends on anything but the art.
        var order = pieces.OrderByDescending(p => p.Canvas.Height).ThenBy(p => p.Key, StringComparer.Ordinal).ToList();
        var placed = new Dictionary<string, (int X, int Y)>(StringComparer.Ordinal);
        // A skyline: each piece goes where the pieces already placed leave it lowest, leftmost on a tie.
        var skyline = new int[MaxSize];
        Array.Fill(skyline, Gap);
        var used = 0;
        foreach (var piece in order)
        {
            var width = piece.Canvas.Width + Gap;
            int bestX = -1, bestY = int.MaxValue;
            for (var x = Gap; x + width <= MaxSize; x += 2)
            {
                var top = 0;
                for (var i = x; i < x + width; i++) top = Math.Max(top, skyline[i]);
                if (top < bestY) (bestX, bestY) = (x, top);
            }
            if (bestX < 0) throw new InvalidOperationException($"{piece.Key} is wider than the UI atlas.");
            placed[piece.Key] = (bestX, bestY);
            for (var i = bestX; i < bestX + width; i++) skyline[i] = bestY + piece.Canvas.Height + Gap;
            used = Math.Max(used, bestY + piece.Canvas.Height + Gap);
        }
        var height = 64;
        while (height < used) height *= 2;
        if (height > MaxSize) throw new InvalidOperationException($"The UI atlas needs {used} rows, over {MaxSize} (ARCHITECTURE §9); make a piece smaller.");

        var rgba = new byte[MaxSize * height * 4];
        for (var i = 0; i < rgba.Length; i += 4) rgba[i] = rgba[i + 1] = rgba[i + 2] = 255;
        // Every key in key order (ambience.* and icon.* before music.* and sfx.*, those before ui.*), then the audio table, as soundgen leaves it.
        var entries = new SortedDictionary<string, JsonNode>(StringComparer.Ordinal);
        var kept = KeptSounds(themesDir ?? Path.Combine(RepoRoot(), "themes"));
        foreach (var (key, entry) in kept.Where(p => p.Key != AudioTable)) entries[key] = entry;
        foreach (var (key, entry) in icons.Entries) entries[key] = entry.DeepClone();
        foreach (var piece in pieces.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var (px, py) = placed[piece.Key];
            piece.Canvas.CopyTo(rgba, MaxSize, px, py);
            var entry = new JsonObject
            {
                ["file"] = AtlasFile,
                ["region"] = new JsonArray(px, py, piece.Canvas.Width, piece.Canvas.Height),
            };
            if (piece.Margin.Any(m => m != 0)) entry["margin"] = new JsonArray(piece.Margin.Select(m => (JsonNode)m).ToArray());
            if (piece.Expand.Any(m => m != 0)) entry["expand"] = new JsonArray(piece.Expand.Select(m => (JsonNode)m).ToArray());
            entry["density"] = piece.Canvas.Density == Density ? Density : (JsonNode)(double)piece.Canvas.Density;
            if (piece.Tile) entry["tile"] = true;
            entries[piece.Key] = entry;
        }
        // T-1075: the map scenes tools/mapgen wrote into the theme (maps/<name>.tscn, D-1074's look), each under its map's scene key.
        foreach (var (key, file) in MapScenes(themesDir ?? Path.Combine(RepoRoot(), "themes"))) entries[key] = new JsonObject { ["file"] = file };
        // T-1092: the effect sprite sheet, outlined in plum (ADR-006: the darkest colour of the game's palette); the recipes are the theme's own entries, kept.
        entries[FxSheet.Key] = new JsonObject { ["file"] = FxSheet.File, ["render"] = Game.Content.Themes.EffectRecipe.SheetRole };
        var manifest = new JsonObject();
        foreach (var (key, entry) in entries) manifest[key] = entry;
        if (kept.TryGetValue(AudioTable, out var audio)) manifest[AudioTable] = audio;
        var files = new SortedDictionary<string, byte[]>(icons.Files, StringComparer.Ordinal)
        {
            [Theme + "/" + AtlasFile] = UiPng.Write(rgba, MaxSize, height),
            [Theme + "/" + FxSheet.File] = FxSheet.Png(Palette["Plum"]),
            [Theme + "/asset-manifest.json"] = Pack.ManifestJson(manifest),
        };
        return files;
    }

    /// <summary>The folder of the theme's map scenes (T-1075): written by <c>tools/mapgen/office_maps.py</c>, with a size budget of their own (<c>OfficeMapLookTests</c>).</summary>
    public const string MapsFolder = "maps";

    /// <summary>The key prefix of a map's scene; the rest of the key is the scene file's name (<c>scene.map.thistle_hollow</c> is <c>maps/thistle_hollow.tscn</c>).</summary>
    public const string MapScenePrefix = "scene.map.";

    private const string SceneSuffix = ".tscn";

    /// <summary>The map scenes on disk in the theme's <see cref="MapsFolder"/>, by key, in key order (an authoring scene never ships, so none is here).</summary>
    public static IEnumerable<(string Key, string File)> MapScenes(string themesDir)
    {
        var folder = Path.Combine(themesDir, Theme, MapsFolder);
        if (!Directory.Exists(folder)) return Array.Empty<(string, string)>();
        return Directory.EnumerateFiles(folder, "*" + SceneSuffix)
            .Select(Path.GetFileName)
            .Where(name => !name!.EndsWith(Game.Content.Maps.MapSceneHash.AuthoringSuffix, StringComparison.Ordinal))
            .Select(name => (MapScenePrefix + name![..^SceneSuffix.Length], MapsFolder + "/" + name))
            .OrderBy(p => p.Item1, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The manifest's table of sound defaults and events (ARCHITECTURE §8); not an asset key.</summary>
    private const string AudioTable = "audio";

    /// <summary>T-1036: the model entries of the theme, which <c>tools/meshgen</c> writes with the generated models; this generator draws no model for the game's theme.</summary>
    private const string ModelPrefix = "model.";

    /// <summary>
    /// The entries of the theme's manifest on disk that other tools own: the sound entries and the audio table (soundgen), the model entries (meshgen, T-1036),
    /// the map scenes (mapgen, T-1075) and the effect recipes (written by hand, T-1092);
    /// empty when there is no manifest yet.
    /// </summary>
    private static Dictionary<string, JsonNode> KeptSounds(string themesDir)
    {
        var kept = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        var path = Path.Combine(themesDir, Theme, "asset-manifest.json");
        if (!File.Exists(path)) return kept;
        foreach (var (key, node) in JsonNode.Parse(File.ReadAllText(path))!.AsObject())
            if (node is not null && (key == AudioTable || Pack.IsSound(key) || key.StartsWith(ModelPrefix, StringComparison.Ordinal)
                || key.StartsWith(MapScenePrefix, StringComparison.Ordinal)   // T-1075: written for the scenes tools/mapgen made (below), kept like meshgen's
                || node[Game.Content.Themes.EffectRecipe.Field] is not null)) kept[key] = node.DeepClone();   // T-1092: the effect recipes are written by hand
        return kept;
    }

    /// <summary>The repository: the first folder above the running program that holds <c>Game.sln</c>.</summary>
    internal static string RepoRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
                if (File.Exists(Path.Combine(directory.FullName, "Game.sln"))) return directory.FullName;
        throw new InvalidOperationException("Run from inside the repository (no Game.sln above " + AppContext.BaseDirectory + ").");
    }

    // ---------------- frames ----------------

    /// <summary>A frame's look, in dp. Radii are top left, top right, bottom right, bottom left, as CSS writes them.</summary>
    private sealed class Frame
    {
        public float[] Radii = { 0, 0, 0, 0 };
        public Rgba? Fill;
        public float Border;
        public Rgba BorderColour;
        public bool Dashed;
        public bool OpenBottom;          // a folder tab: no outline along the bottom
        public (float X, float Y, Rgba Colour)? Shadow;
        public float Outset;             // the shape lies this far outside the control (a ring around it)
        public float MinLeft;            // a wider left margin, for art that sits in the corner (the ID card's clip)
        public float ExpandTop;          // room above the control for such art
        public Action<UiCanvas, float, float>? Over; // extra art, given the control's top left on the canvas
    }

    private const float Dash = 6, DashGap = 4;

    private static Piece Nine(string key, Frame f)
    {
        var maxRadius = f.Radii.Max();
        var margin = MathF.Ceiling(MathF.Max(maxRadius, f.Border + 1) + 1);
        var left = MathF.Max(margin, f.MinLeft);
        var centre = f.Dashed ? Dash + DashGap : 4;
        var w = left + centre + margin;
        var h = margin + centre + margin;
        var expandLeft = f.Outset;
        var expandTop = MathF.Max(f.Outset, f.ExpandTop);
        var expandRight = f.Outset + MathF.Max(0, f.Shadow?.X ?? 0);
        var expandBottom = f.Outset + MathF.Max(0, f.Shadow?.Y ?? 0);
        var canvas = new UiCanvas(expandLeft + w + expandRight, expandTop + h + expandBottom, Density);
        var ox = expandLeft - f.Outset;
        var oy = expandTop - f.Outset;
        var outerW = w + 2 * f.Outset;
        var outerH = h + 2 * f.Outset;
        float R(int i) => f.Radii[i] + (f.Outset > 0 && f.Radii[i] > 0 ? f.Outset : 0);
        var outer = Sdf.RoundRect(ox, oy, outerW, outerH, R(0), R(1), R(2), R(3));
        if (f.Shadow is { } shadow)
            canvas.Fill(Sdf.RoundRect(ox + shadow.X, oy + shadow.Y, outerW, outerH, R(0), R(1), R(2), R(3)), shadow.Colour);
        if (f.Border <= 0)
        {
            if (f.Fill is { } only) canvas.Fill(outer, only);
        }
        else
        {
            float Inner(int i) => MathF.Max(0, R(i) - f.Border);
            var innerH = outerH - (f.OpenBottom ? f.Border - 4 : 2 * f.Border);
            var inner = Sdf.RoundRect(ox + f.Border, oy + f.Border, outerW - 2 * f.Border, innerH, Inner(0), Inner(1), f.OpenBottom ? 0 : Inner(2), f.OpenBottom ? 0 : Inner(3));
            if (f.Fill is { } fill) canvas.Fill(outer, fill);
            // Dashes run along the straight middle of each edge, which is what repeats when the piece is drawn larger; the corners stay solid.
            Func<float, float, float>? dashes = null;
            if (f.Dashed)
            {
                var x0 = expandLeft + left;
                var y0 = expandTop + margin;
                dashes = (px, py) =>
                {
                    var inX = px >= x0 && px < x0 + centre;
                    var inY = py >= y0 && py < y0 + centre;
                    if (inX == inY) return inX ? 0 : 1; // the middle has no outline; a corner is solid
                    var t = inX ? px - x0 : py - y0;
                    return (MathF.Min(t - DashGap / 2, DashGap / 2 + Dash - t)) * Density + 0.5f;
                };
            }
            canvas.Fill(Sdf.Ring(outer, inner), f.BorderColour, dashes);
        }
        f.Over?.Invoke(canvas, expandLeft, expandTop);
        int Px(float dp) => (int)MathF.Round(dp * Density);
        return new Piece(key, canvas,
            new[] { Px(expandLeft + left), Px(expandTop + margin), Px(margin + expandRight), Px(margin + expandBottom) },
            new[] { Px(expandLeft), Px(expandTop), Px(expandRight), Px(expandBottom) }, f.Dashed);
    }

    private static Piece Sprite(string key, float w, float h, Action<UiCanvas> draw, float[]? expand = null)
    {
        var canvas = new UiCanvas(w, h, Density);
        draw(canvas);
        var e = expand ?? new float[4];
        return new Piece(key, canvas, new int[4], e.Select(v => (int)MathF.Round(v * Density)).ToArray(), false);
    }

    /// <summary>A bar's fill: a pill 10 dp high whose middle repeats sideways, so stripes keep their width however long the bar is.</summary>
    private static Piece BarFill(string key, Func<float, float, Rgba> colour, bool striped)
    {
        const float h = 10, r = 5;
        var centre = striped ? StripePeriod : 4;
        var w = r + centre + r;
        var canvas = new UiCanvas(w, h, Density);
        canvas.Fill(Sdf.RoundRect(0, 0, w, h, r), colour);
        var margin = (int)(r * Density);
        return new Piece(key, canvas, new[] { margin, 0, margin, 0 }, new int[4], striped);
    }

    private const float StripePeriod = 11; // dp along the bar; the design's 10 dp across a 115 degree stripe is 11 along it

    private static Func<float, float, Rgba> Stripes(Rgba main, Rgba light, float mainShare) => (x, y) =>
    {
        var t = (x + y * 0.4663f) % StripePeriod; // the slant of a 115 degree stripe
        var edge = StripePeriod * mainShare;
        var blend = Math.Clamp((t - edge) * Density + 0.5f, 0f, 1f) * Math.Clamp((StripePeriod - t) * Density + 0.5f, 0f, 1f);
        return main.Lerp(light, blend);
    };

    private static Func<float, float, Rgba> Vertical(Rgba top, Rgba bottom, float height) => (_, y) => top.Lerp(bottom, Math.Clamp(y / height, 0f, 1f));

    private static List<Piece> Pieces()
    {
        var plum = C("Plum");
        var ink = C("Ink");
        var cream = C("Cream");
        var white = C("White");
        var chipShadow = (2f, 3f, C("Ink", 0.45f));
        float[] buttonRadii = { 12, 14, 11, 13 };
        float[] chipRadii = { 12, 15, 11, 14 };
        var pieces = new List<Piece>
        {
            // Panel: paper, 3 dp plum outline, hard offset shadow; the manila title bar sits inside the outline; the binder clip hangs over its top edge.
            Nine("ui.panel.frame", new Frame { Radii = new float[] { 16, 20, 14, 18 }, Fill = C("Paper"), Border = 3, BorderColour = plum, Shadow = (5, 6, C("Ink", 0.5f)) }),
            Nine("ui.panel.title", new Frame
            {
                Radii = new float[] { 13, 17, 0, 0 }, Fill = C("Manila"),
                Over = (canvas, _, _) => canvas.Fill(Sdf.RoundRect(0, canvas.Height / (float)Density - 3, canvas.Width / (float)Density, 3, 0), plum),
            }),
            Sprite("ui.panel.clip", 54, 34, canvas =>
            {
                canvas.Fill(Sdf.Ring(Sdf.RoundRect(12, 0, 30, 26, 10, 10, 0, 0), Sdf.RoundRect(15, 3, 24, 26, 7, 7, 0, 0)), C("Steel"));
                canvas.Fill(Sdf.RoundRect(0, 10, 54, 24, 5, 5, 2, 2), plum);
                canvas.Fill(Sdf.RoundRect(0, 28, 54, 6, 0, 0, 2, 2), ink);
            }),
            Nine("ui.tab.on", new Frame { Radii = new float[] { 10, 12, 0, 0 }, Fill = C("Paper"), Border = 2, BorderColour = plum, OpenBottom = true }),
            Nine("ui.tab.off", new Frame { Radii = new float[] { 10, 12, 0, 0 }, Fill = C("TabOff"), Border = 2, BorderColour = plum, OpenBottom = true }),

            // Buttons: the face and, apart, its hard shadow, so a pressed button can move down onto it.
            Nine("ui.button.primary", new Frame { Radii = buttonRadii, Fill = C("Sun"), Border = 2.5f, BorderColour = plum }),
            Nine("ui.button.secondary", new Frame { Radii = buttonRadii, Fill = cream, Border = 2.5f, BorderColour = plum }),
            Nine("ui.button.danger", new Frame { Radii = buttonRadii, Fill = C("Danger"), Border = 2.5f, BorderColour = plum }),
            Nine("ui.button.off", new Frame { Radii = buttonRadii, Fill = C("OffBack"), Border = 2.5f, BorderColour = plum, Dashed = true }),
            Nine("ui.button.shadow", new Frame { Radii = buttonRadii, Fill = plum }),
            Nine("ui.button.focus", new Frame { Radii = buttonRadii, Border = 3, BorderColour = C("Navy"), Outset = 5 }),

            Nine("ui.well", new Frame { Radii = new float[] { 12, 12, 12, 12 }, Fill = cream, Border = 2, BorderColour = C("WellLine") }),
            Nine("ui.field", new Frame { Radii = new float[] { 10, 10, 10, 10 }, Fill = cream, Border = 2, BorderColour = plum }),
            Nine("ui.cell.normal", new Frame { Radii = new float[] { 10, 10, 10, 10 }, Fill = cream, Border = 2, BorderColour = C("CellLine") }),
            Nine("ui.cell.empty", new Frame { Radii = new float[] { 10, 10, 10, 10 }, Border = 2, BorderColour = C("Line"), Dashed = true }),
            Nine("ui.cell.ring", new Frame { Radii = new float[] { 10, 10, 10, 10 }, Border = 3, BorderColour = C("Navy"), Outset = 4 }),
            Sprite("ui.cell.tick", 18, 18, canvas =>
            {
                canvas.Fill(Sdf.Circle(9, 9, 9), C("Navy"));
                canvas.Fill(Sdf.Stroke(new[] { new[] { (4.2f, 9.6f), (7.4f, 12.8f), (13.9f, 5.2f) } }, 2.8f), white);
            }),
            Nine("ui.row.normal", new Frame { Radii = new float[] { 10, 10, 10, 10 }, Fill = cream, Border = 2, BorderColour = C("CellLine") }),
            Nine("ui.row.locked", new Frame { Radii = new float[] { 10, 10, 10, 10 }, Border = 2, BorderColour = C("Line"), Dashed = true }),

            // HUD pieces.
            Nine("ui.chip.solid", new Frame { Radii = chipRadii, Fill = cream, Border = 2.5f, BorderColour = plum, Shadow = chipShadow }),
            Nine("ui.chip.dashed", new Frame { Radii = chipRadii, Fill = cream, Border = 2.5f, BorderColour = plum, Dashed = true }),
            Nine("ui.note", new Frame { Radii = new float[] { 3, 3, 14, 3 }, Fill = C("Sticky"), Border = 2, BorderColour = plum, Shadow = (2, 3, C("Ink", 0.4f)) }),
            Sprite("ui.note.tape", 44, 14, canvas =>
            {
                canvas.Fill(Sdf.RoundRect(0, 0, 44, 14, 0), C("Plum", 0.4f));
                canvas.Fill(Sdf.RoundRect(1, 1, 42, 12, 0), C("Cream", 0.75f));
            }),
            Nine("ui.idcard.frame", new Frame
            {
                Radii = chipRadii, Fill = cream, Border = 2.5f, BorderColour = plum, Shadow = chipShadow, MinLeft = 56, ExpandTop = 9,
                Over = (canvas, x, y) =>
                {
                    canvas.Fill(Sdf.RoundRect(x + 26, y - 9, 26, 12, 4), plum);
                    canvas.Fill(Sdf.RoundRect(x + 28, y - 7, 22, 8, 2), C("Steel"));
                },
            }),
            Sprite("ui.portrait.mask", 70, 70, canvas => canvas.Fill(Sdf.RoundRect(0, 0, 70, 70, 10), white)),
            Nine("ui.portrait.frame", new Frame { Radii = new float[] { 10, 10, 10, 10 }, Border = 2, BorderColour = plum }),

            // Bars: one dark track, and fills that differ by pattern as well as colour.
            Sprite("ui.bar.track", 18, 14, canvas => canvas.Fill(Sdf.RoundRect(0, 0, 18, 14, 7), ink)) with { Margin = new[] { 7 * Density, 0, 7 * Density, 0 } },
            BarFill("ui.bar.hp", Vertical(Rgba.Hex("#f0707f"), C("Hp"), 10), false),
            BarFill("ui.bar.sp", Stripes(C("Sp"), Rgba.Hex("#59a6e2"), 0.7f), true),
            BarFill("ui.bar.exp", (_, _) => C("Sun"), false),
            BarFill("ui.bar.weight", (_, _) => C("Mint"), false),
            BarFill("ui.bar.heavy", Stripes(C("Sun"), Rgba.Hex("#ffd774"), 0.6f), true),
            BarFill("ui.bar.kpi", (_, _) => C("Mint"), false),
            BarFill("ui.bar.cast", (_, _) => C("Sun"), false),
            BarFill("ui.bar.boss", Vertical(Rgba.Hex("#f0707f"), Rgba.Hex("#d63a4e"), 10), false),

            // The skill slot and the Attack button: circles with a hard shadow under them.
            Sprite("ui.slot.ring", 60, 63, canvas =>
            {
                canvas.Fill(Sdf.Circle(30, 33, 30), C("Ink", 0.55f));
                canvas.Fill(Sdf.Circle(30, 30, 30), plum);
                canvas.Fill(Sdf.Circle(30, 30, 27), cream);
            }, new float[] { 0, 0, 0, 3 }),
            Sprite("ui.slot.mask", 60, 60, canvas => canvas.Fill(Sdf.Circle(30, 30, 27), white)),
            Sprite("ui.attack.up", 92, 96, canvas =>
            {
                canvas.Fill(Sdf.Circle(46, 50, 46), C("Ink", 0.6f));
                canvas.Fill(Sdf.Circle(46, 46, 46), ink);
                canvas.Fill(Sdf.Circle(46, 46, 42), AttackFace(46, 46));
            }, new float[] { 0, 0, 0, 4 }),
            Sprite("ui.attack.pressed", 92, 96, canvas =>
            {
                canvas.Fill(Sdf.Circle(46, 50, 46), ink);
                canvas.Fill(Sdf.Circle(46, 50, 42), AttackFace(46, 50));
            }, new float[] { 0, 0, 0, 4 }),

            // A buff is a rounded square, a debuff has cut corners: told apart by shape, not only by colour.
            Sprite("ui.status.buff", 34, 34, canvas =>
            {
                canvas.Fill(Sdf.RoundRect(0, 0, 34, 34, 8), C("Ok"));
                canvas.Fill(Sdf.RoundRect(2, 2, 30, 30, 6), cream);
            }),
            Sprite("ui.status.debuff", 34, 34, canvas =>
            {
                canvas.Fill(Sdf.Polygon(Octagon(0, 0, 34, 0.22f)), C("Danger"));
                canvas.Fill(Sdf.Polygon(Octagon(2, 2, 30, 0.22f)), cream);
            }),

            // White pieces that the client tints: the stamp's frame, tags, the count dot.
            Nine("ui.stamp", new Frame { Radii = new float[] { 6, 6, 6, 6 }, Border = 2.5f, BorderColour = white }),
            Nine("ui.tag", new Frame { Radii = new float[] { 8, 8, 8, 8 }, Fill = white }),
            Nine("ui.tag.outline", new Frame { Radii = new float[] { 8, 8, 8, 8 }, Border = 1.5f, BorderColour = white }),
            Sprite("ui.dot", 24, 24, canvas => canvas.Fill(Sdf.Circle(12, 12, 12), white)),

            Nine("ui.toast.solid", new Frame { Radii = new float[] { 18, 18, 18, 18 }, Fill = ink, Border = 2, BorderColour = cream }),
            Nine("ui.toast.dashed", new Frame { Radii = new float[] { 18, 18, 18, 18 }, Fill = ink, Border = 2, BorderColour = C("RefusalLine"), Dashed = true }),
            Nine("ui.toast.band", new Frame { Radii = new float[] { 18, 18, 18, 18 }, Fill = C("Navy"), Border = 2, BorderColour = cream }),
            Nine("ui.minimap.frame", new Frame { Radii = new float[] { 10, 13, 9, 12 }, Border = 3, BorderColour = plum, Shadow = chipShadow }),
            Nine("ui.warn", new Frame { Radii = new float[] { 10, 10, 10, 10 }, Fill = C("WarnBack"), Border = 2, BorderColour = C("Danger"), Dashed = true }),
            Sprite("ui.pip.on", 12, 12, canvas =>
            {
                canvas.Fill(Sdf.RoundRect(0, 0, 12, 12, 3), plum);
                canvas.Fill(Sdf.RoundRect(2, 2, 8, 8, 1), C("Sun"));
            }),
            Sprite("ui.pip.off", 12, 12, canvas => canvas.Fill(Sdf.Ring(Sdf.RoundRect(0, 0, 12, 12, 3), Sdf.RoundRect(2, 2, 8, 8, 1)), plum)),
            Nine("ui.scroll.grabber", new Frame { Radii = new float[] { 3, 3, 3, 3 }, Fill = C("Mute") }),
        };
        foreach (var (name, shapes) in UiGlyphs.All.OrderBy(g => g.Key, StringComparer.Ordinal)) pieces.Add(Glyph("ui.glyph." + name, shapes));
        return pieces;
    }

    private static Func<float, float, Rgba> AttackFace(float cx, float cy)
    {
        // The design's highlight: lighter up and to the left, the plain face from a little past half way out.
        var light = Rgba.Hex("#d9566a");
        var face = C("Attack");
        return (x, y) =>
        {
            var dx = x - (cx - 14);
            var dy = y - (cy - 23);
            return light.Lerp(face, Math.Clamp(MathF.Sqrt(dx * dx + dy * dy) / 51f, 0f, 1f));
        };
    }

    private static List<(float X, float Y)> Octagon(float x, float y, float size, float cut)
    {
        var c = size * cut;
        return new List<(float X, float Y)>
        {
            (x + c, y), (x + size - c, y), (x + size, y + c), (x + size, y + size - c), (x + size - c, y + size), (x + c, y + size), (x, y + size - c), (x, y + c),
        };
    }

    /// <summary>A glyph of the design's 32 x 32 drawing, white on clear: lines 2.4 wide with round ends, or filled dots and squares.</summary>
    private static Piece Glyph(string key, string[] shapes)
    {
        const float box = 32, stroke = 2.4f;
        var canvas = new UiCanvas(box, box, (float)GlyphDensity);
        var white = C("White");
        foreach (var shape in shapes)
        {
            var filled = shape[0] == 'F';
            var kind = shape[1];
            var data = shape[3..];
            float[] N() => data.Split(',').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            switch (kind)
            {
                case 'P':
                    canvas.Fill(Sdf.Stroke(SvgPath.Flatten(data), stroke), white);
                    break;
                case 'R':
                {
                    var n = N();
                    if (filled) canvas.Fill(Sdf.RoundRect(n[0], n[1], n[2], n[3], n[4]), white);
                    else canvas.Fill(Sdf.Stroke(new[] { SvgPath.RoundRect(n[0], n[1], n[2], n[3], n[4], n.Length > 5 ? n[5] : 0, box / 2, box / 2) }, stroke), white);
                    break;
                }
                case 'C':
                {
                    var n = N();
                    if (filled) canvas.Fill(Sdf.Circle(n[0], n[1], n[2]), white);
                    else canvas.Fill(Sdf.Stroke(new[] { SvgPath.Circle(n[0], n[1], n[2]) }, stroke), white);
                    break;
                }
                default:
                    throw new InvalidOperationException($"glyph shape '{shape}' is not understood");
            }
        }
        return new Piece(key, canvas, new int[4], new int[4], false);
    }
}

/// <summary>
/// The one-colour UI glyphs (T-1046), as the approved design draws them on a 32 x 32 grid (D-1045, the <c>u-*</c> symbols of its component kit). Each shape is
/// <c>S</c> (a line) or <c>F</c> (filled), then <c>P</c> path data, <c>R</c> x,y,width,height,radius[,turn] or <c>C</c> x,y,radius.
/// </summary>
internal static class UiGlyphs
{
    public static readonly IReadOnlyDictionary<string, string[]> All = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["bag"] = new[] { "SP:M8 12h16l2 14H6z", "SP:M12 12V9.5a4 4 0 0 1 8 0V12" },
        ["book"] = new[] { "SP:M5 8q5.5-2 11 1q5.5-3 11-1v16q-5.5-2-11 1q-5.5-3-11-1z", "SP:M16 9v16" },
        ["quest"] = new[] { "SR:8,7,16,20,2", "SP:M12 5h8v4h-8zM12 15h8M12 19h8M12 23h5" },
        ["party"] = new[] { "SC:10,12,3.6", "SC:22,12,3.6", "SP:M3.5 26q0-8 6.5-8t6.500 8M15.500 26q0-8 6.500-8t6.500 8" },
        ["duo"] = new[] { "SC:12,16,6.5", "SC:20,16,6.5" },
        ["guild"] = new[] { "SP:M9 28V5M9 6h15l-3.500 5 3.500 5H9" },
        ["gear"] = new[] { "SC:16,16,4.2", "SP:M16 4v4M16 24v4M4 16h4M24 16h4M7.500 7.500l3 3M21.500 21.500l3 3M7.500 24.500l3-3M21.500 10.500l3-3" },
        ["door"] = new[] { "SP:M14 6H7v20h7", "SP:M13 16h13M21 11l5 5-5 5" },
        ["chat"] = new[] { "SP:M5 7h22v14H14l-6 5v-5H5z" },
        ["menu"] = new[] { "FR:5,5,9,9,2.500", "FR:18,5,9,9,2.500", "FR:5,18,9,9,2.500", "FR:18,18,9,9,2.500" },
        ["weight"] = new[] { "SP:M8 12h16l3 14H5z", "SC:16,8.500,3" },
        ["lock"] = new[] { "SR:8,14,16,12,2", "SP:M11 14v-3a5 5 0 0 1 10 0v3" },
        ["notrade"] = new[] { "SP:M6 12h17l-4-4M26 20H9l4 4", "SP:M5 27L27 5" },
        ["clock"] = new[] { "SC:16,16,10", "SP:M16 10v6l4 3" },
        ["hit"] = new[] { "SP:M16 3l3 8.500 8.500-3-5 7.500 5 7.500-8.500-3-3 8.500-3-8.500-8.500 3 5-7.500-5-7.500 8.500 3z" },
        ["x"] = new[] { "SP:M8 8l16 16M24 8L8 24" },
        ["plus"] = new[] { "SP:M16 7v18M7 16h18" },
        ["minus"] = new[] { "SP:M7 16h18" },
        ["check"] = new[] { "SP:M6 17l6 6 14-15" },
        ["up"] = new[] { "SP:M16 26V7M8 14l8-8 8 8" },
        ["down"] = new[] { "SP:M16 6v19M8 18l8 8 8-8" },
        ["left"] = new[] { "SP:M26 16H7M14 8l-8 8 8 8" },
        ["right"] = new[] { "SP:M6 16h19M18 8l8 8-8 8" },
        ["star"] = new[] { "SP:M16 4l3.600 7.600 8.400 1-6.200 5.700 1.700 8.200L16 22.400 8.500 26.500l1.700-8.200L4 12.600l8.400-1z" },
        ["shirt"] = new[] { "SP:M11 6l5 3 5-3 6 5-3 4-2-1v12H10V14l-2 1-3-4z" },
        ["stats"] = new[] { "SP:M6 26V16M13 26V8M20 26V13M27 26V19" },
        ["map"] = new[] { "SP:M5 9l7-3 8 3 7-3v17l-7 3-8-3-7 3z", "SP:M12 6v17M20 9v17" },
        ["shield"] = new[] { "SP:M16 5l9 3v8q0 7-9 11q-9-4-9-11V8z" },
        ["heal"] = new[] { "SR:5,11.500,22,9,4.500,-35", "SP:M13 13l6 6" },
        ["crown"] = new[] { "SP:M6 23L5 11l6 5 5-8 5 8 6-5-1 12z" },
        ["info"] = new[] { "SC:16,16,10.500", "SP:M16 15v7M16 10v.500" },
        ["warn"] = new[] { "SP:M16 5l12 21H4z", "SP:M16 13v6M16 22.500v.500" },
        ["target"] = new[] { "SC:16,16,8.500", "SP:M16 3v6M16 23v6M3 16h6M23 16h6" },
        ["store"] = new[] { "SP:M5 11l11-5 11 5v12l-11 5-11-5z", "SP:M5 11l11 5 11-5M16 16v12" },
        ["drag"] = new[] { "FC:11,8,2.400", "FC:21,8,2.400", "FC:11,16,2.400", "FC:21,16,2.400", "FC:11,24,2.400", "FC:21,24,2.400" },
        ["fire"] = new[] { "SP:M16 4q8 8 6 16a6 7 0 0 1-12 0q-1-5 3-8q0 4 2 4q0-6 1-12z" },
        ["skull"] = new[] { "SP:M7 15a9 9 0 0 1 18 0v5l-3 2v4H10v-4l-3-2z", "SP:M12 16v2M20 16v2" },
        ["trash"] = new[] { "SP:M7 9h18M12 9V6h8v3M9 9l1.500 17h11L23 9M14 14v8M18 14v8" },
        ["people"] = new[] { "SC:16,11,4", "SP:M7 27q0-9 9-9t9 9" },
        // Not in the design's set: a coin for money, drawn the same way (a rim and an inner ring).
        ["coin"] = new[] { "SC:16,16,10.500", "SC:16,16,5.500" },
    };
}
