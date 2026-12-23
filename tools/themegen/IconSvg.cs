using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Game.ThemeGen;

/// <summary>
/// T-1061: paints the icon drawings, which are kept as SVG files (<c>tools/themegen/icons/</c>), onto a <see cref="UiCanvas"/> with no image library. It reads
/// the small part of SVG the drawings use and refuses anything else by name, so a drawing that would look different in a browser fails the generator instead:
/// <list type="bullet">
/// <item>elements <c>svg</c>, <c>g</c>, <c>path</c>, <c>rect</c>, <c>circle</c>, <c>ellipse</c>, <c>line</c>, <c>polyline</c>, <c>polygon</c> (and <c>title</c>, <c>desc</c>, ignored);</item>
/// <item>path commands M L H V C S Q T A Z, absolute and relative;</item>
/// <item><c>fill</c>, <c>stroke</c> (<c>#rgb</c>, <c>#rrggbb</c> or <c>none</c>), <c>stroke-width</c>, <c>opacity</c>, <c>fill-opacity</c>, <c>stroke-opacity</c>,
/// <c>fill-rule</c>, <c>stroke-dasharray</c>, and <c>transform</c> (matrix, translate, scale, rotate).</item>
/// </list>
/// Every line has round caps and round joins (the icon grammar asks for nothing else). <c>opacity</c> on a group is applied to each shape in it, which is the
/// same picture as long as the shapes of a translucent group do not overlap (the drawings' shade and highlight shapes are single shapes). Curves and arcs are
/// cut into short straight pieces and arcs use <see cref="PortableMath"/>, so the pixels are the same on every machine.
/// </summary>
internal static class IconSvg
{
    /// <summary>A group marked with this attribute in a template receives the drawing of the object.</summary>
    public const string ObjectSlot = "data-object";

    /// <summary>A group marked with this attribute in a template receives the equipment slot mark.</summary>
    public const string MarkSlot = "data-mark";

    private const int CurveSteps = 16;
    private const float ArcStep = MathF.PI / 24;

    /// <summary>What a shape inherits from the groups around it.</summary>
    private sealed record Style(Rgba? Fill, Rgba? Stroke, float StrokeWidth, float Opacity, float FillOpacity, float StrokeOpacity, bool EvenOdd, float[]? Dash, Affine Transform)
    {
        public static readonly Style Initial = new(new Rgba(0, 0, 0, 1), null, 1, 1, 1, 1, false, null, Affine.Identity);
    }

    /// <summary>A 2D affine transform as SVG writes it: x' = a x + c y + e, y' = b x + d y + f.</summary>
    internal readonly record struct Affine(float A, float B, float C, float D, float E, float F)
    {
        public static readonly Affine Identity = new(1, 0, 0, 1, 0, 0);

        /// <summary>This transform after <paramref name="inner"/> (the child's transform is applied first).</summary>
        public Affine Then(Affine inner) => new(
            A * inner.A + C * inner.B, B * inner.A + D * inner.B,
            A * inner.C + C * inner.D, B * inner.C + D * inner.D,
            A * inner.E + C * inner.F + E, B * inner.E + D * inner.F + F);

        public (float X, float Y) Apply(float x, float y) => (A * x + C * y + E, B * x + D * y + F);

        /// <summary>How much a length grows (the square root of the area scale), for stroke widths.</summary>
        public float Scale => MathF.Sqrt(MathF.Abs(A * D - B * C));
    }

    /// <summary>
    /// Paints <paramref name="root"/> (an <c>svg</c> element) onto <paramref name="canvas"/>. <paramref name="fill"/> gives the content of a placeholder group
    /// (<see cref="ObjectSlot"/>, <see cref="MarkSlot"/>): the elements drawn in its place, or null to leave it empty. <paramref name="source"/> names the file in errors.
    /// </summary>
    public static void Draw(UiCanvas canvas, XElement root, string source, Func<string, IEnumerable<XElement>?>? fill = null)
    {
        if (root.Name.LocalName != "svg") throw Error(source, $"the root element is <{root.Name.LocalName}>, not <svg>");
        var viewBox = (string?)root.Attribute("viewBox");
        if (viewBox is not null && Numbers(viewBox, source) is var box && (box.Count != 4 || box[0] != 0 || box[1] != 0 || box[2] != IconPack.Canvas || box[3] != IconPack.Canvas))
            throw Error(source, $"viewBox is \"{viewBox}\"; every icon is drawn on \"0 0 {IconPack.Canvas} {IconPack.Canvas}\"");
        var style = Style.Initial with { Transform = new Affine(canvas.Density, 0, 0, canvas.Density, 0, 0) };
        Children(canvas, root, Inherit(style, root, source), source, fill);
    }

    private static void Children(UiCanvas canvas, XElement parent, Style style, string source, Func<string, IEnumerable<XElement>?>? fill)
    {
        foreach (var child in parent.Elements()) Element(canvas, child, style, source, fill);
    }

    private static void Element(UiCanvas canvas, XElement element, Style parent, string source, Func<string, IEnumerable<XElement>?>? fill)
    {
        var name = element.Name.LocalName;
        if (name is "title" or "desc") return;
        var style = Inherit(parent, element, source);
        switch (name)
        {
            case "g":
                foreach (var slot in new[] { ObjectSlot, MarkSlot })
                {
                    if (element.Attribute(slot) is null) continue;
                    foreach (var inner in fill?.Invoke(slot) ?? Array.Empty<XElement>()) Element(canvas, inner, style, source, fill);
                }
                Children(canvas, element, style, source, fill);
                return;
            case "path":
                Paint(canvas, Flatten(Required(element, "d", source), source), style);
                return;
            case "rect":
            {
                float x = Number(element, "x", 0, source), y = Number(element, "y", 0, source);
                float w = Number(element, "width", 0, source), h = Number(element, "height", 0, source);
                var rx = element.Attribute("rx") is not null ? Number(element, "rx", 0, source) : Number(element, "ry", 0, source);
                var ry = element.Attribute("ry") is not null ? Number(element, "ry", 0, source) : rx;
                rx = MathF.Min(rx, w / 2);
                ry = MathF.Min(ry, h / 2);
                var d = rx <= 0 || ry <= 0
                    ? Invariant($"M{x} {y}H{x + w}V{y + h}H{x}Z")
                    : Invariant($"M{x + rx} {y}H{x + w - rx}A{rx} {ry} 0 0 1 {x + w} {y + ry}V{y + h - ry}A{rx} {ry} 0 0 1 {x + w - rx} {y + h}H{x + rx}A{rx} {ry} 0 0 1 {x} {y + h - ry}V{y + ry}A{rx} {ry} 0 0 1 {x + rx} {y}Z");
                Paint(canvas, Flatten(d, source), style);
                return;
            }
            case "circle":
            case "ellipse":
            {
                float cx = Number(element, "cx", 0, source), cy = Number(element, "cy", 0, source);
                var rx = name == "circle" ? Number(element, "r", 0, source) : Number(element, "rx", 0, source);
                var ry = name == "circle" ? rx : Number(element, "ry", 0, source);
                Paint(canvas, Flatten(Invariant($"M{cx - rx} {cy}A{rx} {ry} 0 1 0 {cx + rx} {cy}A{rx} {ry} 0 1 0 {cx - rx} {cy}Z"), source), style);
                return;
            }
            case "line":
                Paint(canvas, Flatten(Invariant($"M{Number(element, "x1", 0, source)} {Number(element, "y1", 0, source)}L{Number(element, "x2", 0, source)} {Number(element, "y2", 0, source)}"), source), style);
                return;
            case "polyline":
            case "polygon":
            {
                var points = Numbers(Required(element, "points", source), source);
                if (points.Count < 4 || points.Count % 2 != 0) throw Error(source, $"<{name}> needs pairs of numbers in points");
                var d = new StringBuilder(Invariant($"M{points[0]} {points[1]}"));
                for (var i = 2; i < points.Count; i += 2) d.Append(Invariant($"L{points[i]} {points[i + 1]}"));
                if (name == "polygon") d.Append('Z');
                Paint(canvas, Flatten(d.ToString(), source), style);
                return;
            }
            default:
                throw Error(source, $"<{name}> is not supported in icon drawings (use path, rect, circle, ellipse, line, polyline, polygon or g)");
        }
    }

    private static readonly HashSet<string> Ignored = new(StringComparer.Ordinal)
    {
        "id", "class", "viewBox", "width", "height", "xmlns", "stroke-linejoin", "stroke-linecap", "d", "x", "y", "rx", "ry", "cx", "cy", "r",
        "x1", "y1", "x2", "y2", "points", "version", ObjectSlot, MarkSlot,
    };

    private static Style Inherit(Style parent, XElement element, string source)
    {
        var style = parent;
        foreach (var attribute in element.Attributes())
        {
            if (attribute.IsNamespaceDeclaration || Ignored.Contains(attribute.Name.LocalName) || attribute.Name.LocalName.StartsWith("data-", StringComparison.Ordinal)) continue;
            var value = attribute.Value.Trim();
            style = attribute.Name.LocalName switch
            {
                "fill" => style with { Fill = Colour(value, source) },
                "stroke" => style with { Stroke = Colour(value, source) },
                "stroke-width" => style with { StrokeWidth = Parse(value, source) },
                "opacity" => style with { Opacity = parent.Opacity * Parse(value, source) },
                "fill-opacity" => style with { FillOpacity = Parse(value, source) },
                "stroke-opacity" => style with { StrokeOpacity = Parse(value, source) },
                "fill-rule" => style with { EvenOdd = value switch { "evenodd" => true, "nonzero" => false, _ => throw Error(source, $"fill-rule \"{value}\"") } },
                "stroke-dasharray" => style with { Dash = value == "none" ? null : Numbers(value, source).ToArray() },
                "transform" => style with { Transform = parent.Transform.Then(Transform(value, source)) },
                _ => throw Error(source, $"attribute '{attribute.Name.LocalName}' on <{element.Name.LocalName}> is not supported in icon drawings"),
            };
        }
        return style;
    }

    // ---------------- painting ----------------

    private static void Paint(UiCanvas canvas, List<(List<(float X, float Y)> Points, bool Closed)> paths, Style style)
    {
        var t = style.Transform;
        var shapes = paths.Select(p => (Points: p.Points.Select(q => t.Apply(q.X, q.Y)).ToList(), p.Closed)).Where(p => p.Points.Count > 0).ToList();
        if (shapes.Count == 0) return;
        if (style.Fill is { } fill && style.Opacity * style.FillOpacity > 0)
        {
            var edges = new List<float>();
            foreach (var (points, _) in shapes)
                for (var i = 0; i < points.Count; i++)
                {
                    var (ax, ay) = points[i];
                    var (bx, by) = points[(i + 1) % points.Count]; // a fill closes every subpath
                    if (ax == bx && ay == by) continue;
                    edges.Add(ax);
                    edges.Add(ay);
                    edges.Add(bx);
                    edges.Add(by);
                }
            if (edges.Count > 0)
            {
                var (l, tp, r, b) = Bounds(shapes, 1);
                canvas.Fill(FillDistance(edges.ToArray(), style.EvenOdd, canvas.Density), fill with { A = fill.A * style.Opacity * style.FillOpacity }, l, tp, r, b);
            }
        }
        if (style.Stroke is { } stroke && style.Opacity * style.StrokeOpacity > 0 && style.StrokeWidth > 0)
        {
            var width = style.StrokeWidth * t.Scale;
            var lines = new List<List<(float X, float Y)>>();
            foreach (var (points, closed) in shapes)
            {
                var line = closed && points.Count > 1 && points[^1] != points[0] ? points.Append(points[0]).ToList() : points;
                if (style.Dash is { Length: > 0 } dash && dash.Sum() > 0) lines.AddRange(Dashes(line, dash.Select(d => d * t.Scale).ToArray()));
                else lines.Add(line);
            }
            var (l, tp, r, b) = Bounds(shapes, width / 2 + 1);
            canvas.Fill(StrokeDistance(lines, width, canvas.Density), stroke with { A = stroke.A * style.Opacity * style.StrokeOpacity }, l, tp, r, b);
        }
    }

    /// <summary>The pixel rectangle around the points (already in pixels), grown by <paramref name="grow"/> pixels.</summary>
    private static (int Left, int Top, int Right, int Bottom) Bounds(List<(List<(float X, float Y)> Points, bool Closed)> shapes, float grow)
    {
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (var (points, _) in shapes)
            foreach (var (x, y) in points)
            {
                minX = MathF.Min(minX, x);
                minY = MathF.Min(minY, y);
                maxX = MathF.Max(maxX, x);
                maxY = MathF.Max(maxY, y);
            }
        return ((int)MathF.Floor(minX - grow - 1), (int)MathF.Floor(minY - grow - 1), (int)MathF.Ceiling(maxX + grow + 1), (int)MathF.Ceiling(maxY + grow + 1));
    }

    /// <summary>Signed distance (design units) to a filled area given as edges in pixels: negative inside, by the nonzero or even-odd rule.</summary>
    private static Func<float, float, float> FillDistance(float[] e, bool evenOdd, float density) => (ux, uy) =>
    {
        var px = ux * density;
        var py = uy * density;
        var best = float.MaxValue;
        var winding = 0;
        for (var i = 0; i < e.Length; i += 4)
        {
            float ax = e[i], ay = e[i + 1], bx = e[i + 2], by = e[i + 3];
            var vx = bx - ax;
            var vy = by - ay;
            var length = vx * vx + vy * vy;
            var t = Math.Clamp(((px - ax) * vx + (py - ay) * vy) / length, 0f, 1f);
            var dx = px - (ax + vx * t);
            var dy = py - (ay + vy * t);
            best = MathF.Min(best, dx * dx + dy * dy);
            if ((ay > py) != (by > py) && px < vx * (py - ay) / vy + ax) winding += by > ay ? 1 : -1;
        }
        var inside = evenOdd ? (winding & 1) != 0 : winding != 0;
        var distance = MathF.Sqrt(best) / density;
        return inside ? -distance : distance;
    };

    /// <summary>Signed distance (design units) to a line of <paramref name="width"/> pixels along polylines in pixels, with round caps and joins.</summary>
    private static Func<float, float, float> StrokeDistance(List<List<(float X, float Y)>> lines, float width, float density)
    {
        var segments = new List<float>();
        foreach (var line in lines)
        {
            if (line.Count == 1) segments.AddRange(new[] { line[0].X, line[0].Y, line[0].X, line[0].Y });
            for (var i = 0; i + 1 < line.Count; i++) segments.AddRange(new[] { line[i].X, line[i].Y, line[i + 1].X, line[i + 1].Y });
        }
        var s = segments.ToArray();
        return (ux, uy) =>
        {
            var px = ux * density;
            var py = uy * density;
            var best = float.MaxValue;
            for (var i = 0; i < s.Length; i += 4)
            {
                float ax = s[i], ay = s[i + 1];
                var vx = s[i + 2] - ax;
                var vy = s[i + 3] - ay;
                var length = vx * vx + vy * vy;
                var t = length <= 0 ? 0 : Math.Clamp(((px - ax) * vx + (py - ay) * vy) / length, 0f, 1f);
                var dx = px - (ax + vx * t);
                var dy = py - (ay + vy * t);
                best = MathF.Min(best, dx * dx + dy * dy);
            }
            return (MathF.Sqrt(best) - width / 2) / density;
        };
    }

    /// <summary>The dashes of a polyline: on for the first length of <paramref name="pattern"/>, off for the second, and so on, repeating.</summary>
    private static IEnumerable<List<(float X, float Y)>> Dashes(List<(float X, float Y)> line, float[] pattern)
    {
        if (pattern.Length % 2 == 1) pattern = pattern.Concat(pattern).ToArray();
        var index = 0;
        var left = pattern[0];
        var on = true;
        var current = new List<(float X, float Y)> { line[0] };
        for (var i = 0; i + 1 < line.Count; i++)
        {
            var (ax, ay) = line[i];
            var (bx, by) = line[i + 1];
            var length = MathF.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
            var done = 0f;
            while (length - done > left)
            {
                done += left;
                var point = (ax + (bx - ax) * done / length, ay + (by - ay) * done / length);
                if (on)
                {
                    current.Add(point);
                    yield return current;
                }
                current = new List<(float X, float Y)> { point };
                on = !on;
                index = (index + 1) % pattern.Length;
                left = pattern[index];
            }
            left -= length - done;
            current.Add((bx, by));
        }
        if (on && current.Count > 1) yield return current;
    }

    // ---------------- path data ----------------

    /// <summary>The subpaths of a path's <c>d</c>, as polylines in drawing units, each with whether it was closed by Z.</summary>
    internal static List<(List<(float X, float Y)> Points, bool Closed)> Flatten(string data, string source = "path")
    {
        var tokens = Tokens(data);
        var paths = new List<(List<(float X, float Y)> Points, bool Closed)>();
        List<(float X, float Y)>? line = null;
        float x = 0, y = 0, startX = 0, startY = 0, controlX = 0, controlY = 0;
        var command = ' ';
        var previous = ' ';
        var at = 0;
        float Next()
        {
            if (at >= tokens.Count || char.IsLetter(tokens[at][0])) throw Error(source, $"path command '{command}' is missing a number in \"{data}\"");
            return float.Parse(tokens[at++], CultureInfo.InvariantCulture);
        }
        void Start()
        {
            line = new List<(float X, float Y)> { (x, y) };
            paths.Add((line, false));
        }
        void To(float nx, float ny)
        {
            if (line is null) Start();
            x = nx;
            y = ny;
            line!.Add((x, y));
        }
        while (at < tokens.Count)
        {
            if (char.IsLetter(tokens[at][0])) command = tokens[at++][0];
            var relative = char.IsLower(command);
            var bx = relative ? x : 0;
            var by = relative ? y : 0;
            var upper = char.ToUpperInvariant(command);
            if (upper != 'M' && upper != 'Z' && line is null) Start(); // a drawing command after Z starts again where the closed subpath began
            switch (upper)
            {
                case 'M':
                    x = bx + Next();
                    y = by + Next();
                    startX = x;
                    startY = y;
                    Start();
                    command = relative ? 'l' : 'L'; // more pairs after a move are lines
                    break;
                case 'L':
                    To(bx + Next(), by + Next());
                    break;
                case 'H':
                    To(bx + Next(), y);
                    break;
                case 'V':
                    To(x, by + Next());
                    break;
                case 'C':
                case 'S':
                {
                    float c1x, c1y;
                    if (upper == 'C')
                    {
                        c1x = bx + Next();
                        c1y = by + Next();
                    }
                    else
                    {
                        var smooth = char.ToUpperInvariant(previous) is 'C' or 'S';
                        c1x = smooth ? 2 * x - controlX : x;
                        c1y = smooth ? 2 * y - controlY : y;
                    }
                    controlX = bx + Next();
                    controlY = by + Next();
                    var ex = bx + Next();
                    var ey = by + Next();
                    var (sx, sy) = (x, y);
                    for (var i = 1; i <= CurveSteps; i++)
                    {
                        var t = i / (float)CurveSteps;
                        var u = 1 - t;
                        To(u * u * u * sx + 3 * u * u * t * c1x + 3 * u * t * t * controlX + t * t * t * ex,
                            u * u * u * sy + 3 * u * u * t * c1y + 3 * u * t * t * controlY + t * t * t * ey);
                    }
                    break;
                }
                case 'Q':
                case 'T':
                {
                    if (upper == 'Q')
                    {
                        controlX = bx + Next();
                        controlY = by + Next();
                    }
                    else
                    {
                        var smooth = char.ToUpperInvariant(previous) is 'Q' or 'T';
                        controlX = smooth ? 2 * x - controlX : x;
                        controlY = smooth ? 2 * y - controlY : y;
                    }
                    var ex = bx + Next();
                    var ey = by + Next();
                    var (sx, sy) = (x, y);
                    for (var i = 1; i <= CurveSteps; i++)
                    {
                        var t = i / (float)CurveSteps;
                        var u = 1 - t;
                        To(u * u * sx + 2 * u * t * controlX + t * t * ex, u * u * sy + 2 * u * t * controlY + t * t * ey);
                    }
                    break;
                }
                case 'A':
                {
                    var rx = Next();
                    var ry = Next();
                    var rotation = Next();
                    var large = Next() != 0;
                    var sweep = Next() != 0;
                    var ex = bx + Next();
                    var ey = by + Next();
                    foreach (var point in Arc(x, y, rx, ry, rotation, large, sweep, ex, ey)) To(point.X, point.Y);
                    break;
                }
                case 'Z':
                    if (line is not null)
                    {
                        paths[^1] = (line, true);
                        x = startX;
                        y = startY;
                        line = null;
                    }
                    break;
                default:
                    throw Error(source, $"path command '{command}' is not supported in \"{data}\"");
            }
            previous = command;
        }
        return paths;
    }

    private static List<string> Tokens(string data)
    {
        var tokens = new List<string>();
        var number = new StringBuilder();
        void Flush()
        {
            if (number.Length > 0) tokens.Add(number.ToString());
            number.Clear();
        }
        for (var i = 0; i < data.Length; i++)
        {
            var c = data[i];
            if (c is 'e' or 'E' && number.Length > 0)
            {
                number.Append(c); // an exponent: 1e-3
                if (i + 1 < data.Length && data[i + 1] is '-' or '+') number.Append(data[++i]);
            }
            else if (char.IsLetter(c))
            {
                Flush();
                tokens.Add(c.ToString());
            }
            else if (c is '-' or '+')
            {
                Flush();
                number.Append(c);
            }
            else if (c == '.')
            {
                if (number.ToString().Contains('.')) Flush(); // "1.5.5" is two numbers
                number.Append(c);
            }
            else if (char.IsDigit(c)) number.Append(c);
            else Flush();
        }
        Flush();
        return tokens;
    }

    /// <summary>An elliptical arc as SVG gives it (end points, radii, flags), as points after the start.</summary>
    private static IEnumerable<(float X, float Y)> Arc(float x1, float y1, float rx, float ry, float degrees, bool large, bool sweep, float x2, float y2)
    {
        rx = MathF.Abs(rx);
        ry = MathF.Abs(ry);
        if (rx == 0 || ry == 0 || (x1 == x2 && y1 == y2))
        {
            yield return (x2, y2);
            yield break;
        }
        var (sin, cos) = PortableMath.SinCos(degrees * MathF.PI / 180);
        var dx = (x1 - x2) / 2;
        var dy = (y1 - y2) / 2;
        var px = cos * dx + sin * dy;
        var py = -sin * dx + cos * dy;
        var lambda = px * px / (rx * rx) + py * py / (ry * ry);
        if (lambda > 1)
        {
            rx *= MathF.Sqrt(lambda);
            ry *= MathF.Sqrt(lambda);
        }
        var numerator = rx * rx * ry * ry - rx * rx * py * py - ry * ry * px * px;
        var denominator = rx * rx * py * py + ry * ry * px * px;
        var factor = MathF.Sqrt(MathF.Max(0, numerator / denominator)) * (large == sweep ? -1 : 1);
        var cxp = factor * rx * py / ry;
        var cyp = -factor * ry * px / rx;
        var cx = cos * cxp - sin * cyp + (x1 + x2) / 2;
        var cy = sin * cxp + cos * cyp + (y1 + y2) / 2;
        var start = PortableMath.Atan2((py - cyp) / ry, (px - cxp) / rx);
        var end = PortableMath.Atan2((-py - cyp) / ry, (-px - cxp) / rx);
        var delta = end - start;
        if (sweep && delta < 0) delta += 2 * MathF.PI;
        if (!sweep && delta > 0) delta -= 2 * MathF.PI;
        var steps = Math.Max(4, (int)MathF.Ceiling(MathF.Abs(delta) / ArcStep));
        for (var i = 1; i <= steps; i++)
        {
            var (s, c) = PortableMath.SinCos(start + delta * i / steps);
            var ex = rx * c;
            var ey = ry * s;
            yield return i == steps ? (x2, y2) : (cos * ex - sin * ey + cx, sin * ex + cos * ey + cy);
        }
    }

    // ---------------- attribute values ----------------

    private static Affine Transform(string text, string source)
    {
        var result = Affine.Identity;
        var at = 0;
        while (at < text.Length)
        {
            var open = text.IndexOf('(', at);
            if (open < 0)
            {
                if (text[at..].Trim().Trim(',').Length > 0) throw Error(source, $"transform \"{text}\"");
                break;
            }
            var close = text.IndexOf(')', open);
            if (close < 0) throw Error(source, $"transform \"{text}\"");
            var name = text[at..open].Trim().Trim(',').Trim();
            var n = Numbers(text[(open + 1)..close], source);
            Affine step;
            switch (name)
            {
                case "matrix" when n.Count == 6:
                    step = new Affine(n[0], n[1], n[2], n[3], n[4], n[5]);
                    break;
                case "translate" when n.Count is 1 or 2:
                    step = new Affine(1, 0, 0, 1, n[0], n.Count == 2 ? n[1] : 0);
                    break;
                case "scale" when n.Count is 1 or 2:
                    step = new Affine(n[0], 0, 0, n.Count == 2 ? n[1] : n[0], 0, 0);
                    break;
                case "rotate" when n.Count is 1 or 3:
                {
                    var (s, c) = PortableMath.SinCos(n[0] * MathF.PI / 180);
                    var rotate = new Affine(c, s, -s, c, 0, 0);
                    step = n.Count == 1 ? rotate : new Affine(1, 0, 0, 1, n[1], n[2]).Then(rotate).Then(new Affine(1, 0, 0, 1, -n[1], -n[2]));
                    break;
                }
                default:
                    throw Error(source, $"transform \"{name}({text[(open + 1)..close]})\" is not supported (matrix, translate, scale, rotate)");
            }
            result = result.Then(step);
            at = close + 1;
        }
        return result;
    }

    private static Rgba? Colour(string value, string source)
    {
        if (value == "none") return null;
        if (value.Length == 4 && value[0] == '#') value = new string(new[] { '#', value[1], value[1], value[2], value[2], value[3], value[3] });
        if (value.Length != 7 || value[0] != '#' || !value.Skip(1).All(Uri.IsHexDigit))
            throw Error(source, $"colour \"{value}\": icon drawings use #rgb, #rrggbb or none");
        return Rgba.Hex(value);
    }

    private static string Required(XElement element, string attribute, string source) =>
        (string?)element.Attribute(attribute) ?? throw Error(source, $"<{element.Name.LocalName}> has no {attribute}");

    private static float Number(XElement element, string attribute, float fallback, string source) =>
        element.Attribute(attribute) is { } a ? Parse(a.Value, source) : fallback;

    private static float Parse(string text, string source) =>
        float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : throw Error(source, $"\"{text}\" is not a number");

    private static List<float> Numbers(string text, string source) =>
        Tokens(text).Select(t => char.IsLetter(t[0]) ? throw Error(source, $"\"{text}\" is not a list of numbers") : float.Parse(t, CultureInfo.InvariantCulture)).ToList();

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static InvalidOperationException Error(string source, string message) => new($"{source}: {message}");
}
