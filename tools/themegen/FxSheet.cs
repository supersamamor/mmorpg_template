using Game.Content.Themes;

namespace Game.ThemeGen;

/// <summary>
/// T-1092 (D-1091 "Made in code"): the theme's effect sprite sheet, one 256x256 PNG of 4 x 4 cells of 64 pixels, one motif per cell in the order of
/// <see cref="EffectRecipe.Motifs"/>. Each motif is drawn white with an outline of its own colour (the theme's darkest: plum in the game's theme, ink in the
/// placeholder theme) so a sprite tinted by its colour still reads on a light floor and a dark one. Flat anti-aliased shapes from code, nothing readable
/// (ADR-006 point 8: the slip is blank, the sleep bubble has no letters). Deterministic: the same bytes on every machine.
/// </summary>
public static class FxSheet
{
    /// <summary>The asset key of the sheet in a theme's manifest; tagged with the render role <see cref="EffectRecipe.SheetRole"/>, so code names no key.</summary>
    public const string Key = "vfx.fx_sheet";

    /// <summary>The sheet's file inside a theme.</summary>
    public const string File = "vfx/fx_sheet.png";

    /// <summary>The placeholder theme's palette colour for the outline (its darkest), and the colour drawn when a theme has no palette file.</summary>
    public const string DefaultOutline = "ink", FallbackOutline = "#2a2226";

    private const int Cell = EffectRecipe.SheetSize / EffectRecipe.SheetCells;
    private const float Outline = 2f;   // pixels, outside each shape

    /// <summary>The sheet with <paramref name="outlineHex"/> as the outline colour.</summary>
    public static byte[] Png(string outlineHex)
    {
        var size = EffectRecipe.SheetSize;
        var rgba = new byte[size * size * 4];
        for (var i = 0; i < rgba.Length; i += 4) rgba[i] = rgba[i + 1] = rgba[i + 2] = 255;
        var outline = Rgba.Hex(outlineHex);
        var white = Rgba.Hex("#ffffff");
        for (var index = 0; index < EffectRecipe.Motifs.Count; index++)
        {
            var canvas = new UiCanvas(Cell, Cell, 1);
            var motif = EffectRecipe.Motifs[index];
            if (motif == "dot")
            {
                // A soft dot: a glow with no outline, for trails, motes and the soft light of a heal.
                canvas.Fill(Sdf.Circle(32, 32, 26), (x, y) =>
                {
                    var d = MathF.Sqrt((x - 32) * (x - 32) + (y - 32) * (y - 32)) / 26f;
                    return new Rgba(1, 1, 1, MathF.Max(0, 1 - d * d));
                });
            }
            else
            {
                var shape = Shape(motif);
                canvas.Fill((x, y) => shape(x, y) - Outline, outline);
                canvas.Fill(shape, white);
                if (motif == "bubble") canvas.Fill(Sdf.Circle(24, 22, 5), white);   // the highlight that makes a ring a bubble
            }
            canvas.CopyTo(rgba, size, (index % EffectRecipe.SheetCells) * Cell, (index / EffectRecipe.SheetCells) * Cell);
        }
        return UiPng.Write(rgba, size, size);
    }

    /// <summary>The signed distance of one motif in a 64-unit cell (negative inside), with room for the outline at the edge.</summary>
    private static Func<float, float, float> Shape(string motif) => motif switch
    {
        "spark" => Star(32, 32, 28, 8, 4),
        "star" => Star(32, 34, 26, 11, 5),
        "heart" => Heart,
        "drop" => Union(Sdf.Circle(32, 40, 15), Sdf.Polygon(new[] { (32f, 6f), (18f, 34f), (46f, 34f) })),
        "chevron" => Sdf.Stroke(new[] { new[] { (12f, 42f), (32f, 20f), (52f, 42f) } }, 11),
        "flame" => Union(Sdf.Circle(32, 42, 14), Sdf.Polygon(new[] { (34f, 4f), (44f, 22f), (46f, 38f), (18f, 38f), (24f, 24f), (28f, 30f) })),
        "feather" => Union(Ellipse(32, 32, 9, 25, 0.6f), Sdf.Stroke(new[] { new[] { (18f, 52f), (32f, 32f) } }, 3)),
        "swirl" => Sdf.Stroke(new[] { Spiral(32, 32, 2.2f, 24, 2.3f) }, 6),
        "ring" => Sdf.Ring(Sdf.Circle(32, 32, 26), Sdf.Circle(32, 32, 18)),
        "shard" => Sdf.Polygon(new[] { (32f, 4f), (44f, 30f), (34f, 60f), (20f, 30f) }),
        "bubble" => Sdf.Ring(Sdf.Circle(32, 32, 25), Sdf.Circle(32, 32, 20)),
        "coil" => Sdf.Stroke(new[] { Wave(11, 53, 32, 12, 2.5f) }, 6),
        "puff" => Union(Union(Sdf.Circle(22, 38, 14), Sdf.Circle(42, 38, 14)), Union(Sdf.Circle(32, 26, 16), Sdf.RoundRect(14, 34, 36, 18, 9))),
        "slip" => Sdf.RoundRect(10, 16, 44, 32, 6),
        "snowflake" => Sdf.Stroke(Arms(32, 32, 25, 6), 5),
        _ => throw new InvalidOperationException($"No drawing for effect motif '{motif}'; add one to tools/themegen/FxSheet.cs."),
    };

    private static Func<float, float, float> Union(Func<float, float, float> a, Func<float, float, float> b) => (x, y) => MathF.Min(a(x, y), b(x, y));

    private static Func<float, float, float> Star(float cx, float cy, float outer, float inner, int points)
    {
        var list = new List<(float, float)>();
        for (var i = 0; i < points * 2; i++)
        {
            var a = -MathF.PI / 2 + i * MathF.PI / points;
            var r = i % 2 == 0 ? outer : inner;
            list.Add((cx + MathF.Cos(a) * r, cy + MathF.Sin(a) * r));
        }
        return Sdf.Polygon(list);
    }

    private static readonly Func<float, float, float> Heart = Union(Union(Sdf.Circle(22, 24, 13), Sdf.Circle(42, 24, 13)),
        Sdf.Polygon(new[] { (10.5f, 29f), (53.5f, 29f), (32f, 56f) }));

    private static Func<float, float, float> Ellipse(float cx, float cy, float rx, float ry, float turn)
    {
        var list = new List<(float, float)>();
        for (var i = 0; i < 48; i++)
        {
            var a = i / 48f * MathF.Tau;
            var (x, y) = (MathF.Cos(a) * rx, MathF.Sin(a) * ry);
            list.Add((cx + x * MathF.Cos(turn) - y * MathF.Sin(turn), cy + x * MathF.Sin(turn) + y * MathF.Cos(turn)));
        }
        return Sdf.Polygon(list);
    }

    private static (float, float)[] Spiral(float cx, float cy, float from, float to, float turns)
    {
        var list = new List<(float, float)>();
        for (var i = 0; i <= 60; i++)
        {
            var t = i / 60f;
            var a = t * turns * MathF.Tau;
            var r = from + (to - from) * t;
            list.Add((cx + MathF.Cos(a) * r, cy + MathF.Sin(a) * r));
        }
        return list.ToArray();
    }

    private static (float, float)[] Wave(float x0, float x1, float cy, float amplitude, float waves)
    {
        var list = new List<(float, float)>();
        for (var i = 0; i <= 48; i++)
        {
            var t = i / 48f;
            list.Add((x0 + (x1 - x0) * t, cy + MathF.Sin(t * waves * MathF.Tau) * amplitude));
        }
        return list.ToArray();
    }

    private static (float, float)[][] Arms(float cx, float cy, float r, int count)
    {
        var arms = new List<(float, float)[]>();
        for (var i = 0; i < count; i++)
        {
            var a = i * MathF.Tau / count - MathF.PI / 2;
            var (ex, ey) = (cx + MathF.Cos(a) * r, cy + MathF.Sin(a) * r);
            arms.Add(new[] { (cx, cy), (ex, ey) });
            // a small fork two thirds out
            var (mx, my) = (cx + MathF.Cos(a) * r * 0.62f, cy + MathF.Sin(a) * r * 0.62f);
            arms.Add(new[] { (mx + MathF.Cos(a + 0.8f) * 8, my + MathF.Sin(a + 0.8f) * 8), (mx, my), (mx + MathF.Cos(a - 0.8f) * 8, my + MathF.Sin(a - 0.8f) * 8) });
        }
        return arms.ToArray();
    }
}
