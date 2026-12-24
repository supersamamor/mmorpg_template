using System.Globalization;
using System.Text;

namespace Game.ThemeGen;

/// <summary>A colour with alpha, each channel 0 to 1, not premultiplied (T-1046).</summary>
internal readonly record struct Rgba(float R, float G, float B, float A)
{
    /// <summary>Reads <c>#rrggbb</c>, with an optional alpha 0 to 1.</summary>
    public static Rgba Hex(string text, float alpha = 1)
    {
        float At(int i) => int.Parse(text.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255f;
        return new Rgba(At(1), At(3), At(5), alpha);
    }

    /// <summary>A step from this colour to <paramref name="other"/>.</summary>
    public Rgba Lerp(Rgba other, float t) => new(R + (other.R - R) * t, G + (other.G - G) * t, B + (other.B - B) * t, A + (other.A - A) * t);
}

/// <summary>
/// A small anti-aliased painter for the UI atlas (T-1046): shapes are signed distance functions in design units (dp), sampled at each pixel centre, so edges are
/// smooth at any density with no image library. Everything is plain arithmetic in a fixed order, so the output is the same on every machine.
/// </summary>
internal sealed class UiCanvas
{
    private readonly float[] _pixels;

    /// <summary>A clear canvas of <paramref name="widthDp"/> x <paramref name="heightDp"/> design units at <paramref name="density"/> pixels each.</summary>
    public UiCanvas(float widthDp, float heightDp, float density)
    {
        Density = density;
        Width = (int)MathF.Ceiling(widthDp * density);
        Height = (int)MathF.Ceiling(heightDp * density);
        _pixels = new float[Width * Height * 4];
    }

    /// <summary>Width in pixels.</summary>
    public int Width { get; }

    /// <summary>Height in pixels.</summary>
    public int Height { get; }

    /// <summary>Pixels in one design unit.</summary>
    public float Density { get; }

    /// <summary>
    /// Paints a shape: <paramref name="distance"/> is its signed distance in design units (negative inside), <paramref name="colour"/> its colour at a point, and
    /// <paramref name="mask"/> an extra coverage 0 to 1 (a dash pattern).
    /// </summary>
    public void Fill(Func<float, float, float> distance, Func<float, float, Rgba> colour, Func<float, float, float>? mask = null)
    {
        for (var py = 0; py < Height; py++)
            for (var px = 0; px < Width; px++)
            {
                var x = (px + 0.5f) / Density;
                var y = (py + 0.5f) / Density;
                var coverage = Math.Clamp(0.5f - distance(x, y) * Density, 0f, 1f);
                if (mask is not null) coverage *= Math.Clamp(mask(x, y), 0f, 1f);
                if (coverage <= 0) continue;
                var c = colour(x, y);
                Blend(px, py, c, coverage * c.A);
            }
    }

    /// <summary>Paints a shape in one colour.</summary>
    public void Fill(Func<float, float, float> distance, Rgba colour, Func<float, float, float>? mask = null) => Fill(distance, (_, _) => colour, mask);

    /// <summary>
    /// T-1061: paints a shape in one colour, looking only at the pixels from (<paramref name="left"/>, <paramref name="top"/>) up to but not including
    /// (<paramref name="right"/>, <paramref name="bottom"/>): the shape's bounds, so a drawing of many small shapes does not sample the whole canvas for each.
    /// </summary>
    public void Fill(Func<float, float, float> distance, Rgba colour, int left, int top, int right, int bottom)
    {
        for (var py = Math.Max(0, top); py < Math.Min(Height, bottom); py++)
            for (var px = Math.Max(0, left); px < Math.Min(Width, right); px++)
            {
                var coverage = Math.Clamp(0.5f - distance((px + 0.5f) / Density, (py + 0.5f) / Density) * Density, 0f, 1f);
                if (coverage > 0) Blend(px, py, colour, coverage * colour.A);
            }
    }

    private void Blend(int px, int py, Rgba c, float sourceAlpha)
    {
        var i = (py * Width + px) * 4;
        var under = _pixels[i + 3];
        var alpha = sourceAlpha + under * (1 - sourceAlpha);
        if (alpha <= 0) return;
        _pixels[i] = (c.R * sourceAlpha + _pixels[i] * under * (1 - sourceAlpha)) / alpha;
        _pixels[i + 1] = (c.G * sourceAlpha + _pixels[i + 1] * under * (1 - sourceAlpha)) / alpha;
        _pixels[i + 2] = (c.B * sourceAlpha + _pixels[i + 2] * under * (1 - sourceAlpha)) / alpha;
        _pixels[i + 3] = alpha;
    }

    /// <summary>Copies this canvas into <paramref name="target"/> (RGBA bytes, <paramref name="targetWidth"/> wide) with its top left at the given pixel.</summary>
    public void CopyTo(byte[] target, int targetWidth, int left, int top)
    {
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
            {
                var from = (y * Width + x) * 4;
                var to = ((top + y) * targetWidth + left + x) * 4;
                var alpha = _pixels[from + 3];
                // A clear pixel keeps its colour as white, so a tinted glyph has no dark fringe when the image is filtered.
                target[to] = alpha <= 0 ? (byte)255 : Byte(_pixels[from]);
                target[to + 1] = alpha <= 0 ? (byte)255 : Byte(_pixels[from + 1]);
                target[to + 2] = alpha <= 0 ? (byte)255 : Byte(_pixels[from + 2]);
                target[to + 3] = Byte(alpha);
            }
    }

    private static byte Byte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
}

/// <summary>Signed distance functions in design units: negative inside, positive outside (T-1046).</summary>
internal static class Sdf
{
    /// <summary>A rectangle with a radius of its own at each corner: top left, top right, bottom right, bottom left (as CSS writes them).</summary>
    public static Func<float, float, float> RoundRect(float x, float y, float w, float h, float tl, float tr, float br, float bl)
    {
        var cx = x + w / 2;
        var cy = y + h / 2;
        var limit = MathF.Min(w, h) / 2;
        tl = Math.Clamp(tl, 0, limit);
        tr = Math.Clamp(tr, 0, limit);
        br = Math.Clamp(br, 0, limit);
        bl = Math.Clamp(bl, 0, limit);
        return (px, py) =>
        {
            var dx = px - cx;
            var dy = py - cy;
            var r = dx >= 0 ? (dy >= 0 ? br : tr) : (dy >= 0 ? bl : tl);
            var qx = MathF.Abs(dx) - w / 2 + r;
            var qy = MathF.Abs(dy) - h / 2 + r;
            var outside = MathF.Sqrt(MathF.Max(qx, 0) * MathF.Max(qx, 0) + MathF.Max(qy, 0) * MathF.Max(qy, 0));
            return MathF.Min(MathF.Max(qx, qy), 0) + outside - r;
        };
    }

    /// <summary>A rectangle with one radius.</summary>
    public static Func<float, float, float> RoundRect(float x, float y, float w, float h, float r) => RoundRect(x, y, w, h, r, r, r, r);

    /// <summary>A circle.</summary>
    public static Func<float, float, float> Circle(float cx, float cy, float r) => (px, py) => MathF.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy)) - r;

    /// <summary>Everything inside <paramref name="outer"/> that is not inside <paramref name="inner"/>: an outline.</summary>
    public static Func<float, float, float> Ring(Func<float, float, float> outer, Func<float, float, float> inner) => (px, py) => MathF.Max(outer(px, py), -inner(px, py));

    /// <summary>A stroke of <paramref name="width"/> along polylines, with round ends and joins.</summary>
    public static Func<float, float, float> Stroke(IReadOnlyList<IReadOnlyList<(float X, float Y)>> lines, float width)
    {
        return (px, py) =>
        {
            var best = float.MaxValue;
            foreach (var line in lines)
            {
                if (line.Count == 1) best = MathF.Min(best, Square(px - line[0].X, py - line[0].Y));
                for (var i = 0; i + 1 < line.Count; i++)
                {
                    var (ax, ay) = line[i];
                    var (bx, by) = line[i + 1];
                    var vx = bx - ax;
                    var vy = by - ay;
                    var length = vx * vx + vy * vy;
                    var t = length <= 0 ? 0 : Math.Clamp(((px - ax) * vx + (py - ay) * vy) / length, 0f, 1f);
                    best = MathF.Min(best, Square(px - (ax + vx * t), py - (ay + vy * t)));
                }
            }
            return MathF.Sqrt(best) - width / 2;
        };
    }

    /// <summary>A filled polygon (any simple polygon).</summary>
    public static Func<float, float, float> Polygon(IReadOnlyList<(float X, float Y)> points)
    {
        return (px, py) =>
        {
            var best = float.MaxValue;
            var inside = false;
            for (int i = 0, j = points.Count - 1; i < points.Count; j = i++)
            {
                var (ax, ay) = points[j];
                var (bx, by) = points[i];
                var vx = bx - ax;
                var vy = by - ay;
                var length = vx * vx + vy * vy;
                var t = length <= 0 ? 0 : Math.Clamp(((px - ax) * vx + (py - ay) * vy) / length, 0f, 1f);
                best = MathF.Min(best, Square(px - (ax + vx * t), py - (ay + vy * t)));
                if ((ay > py) != (by > py) && px < (bx - ax) * (py - ay) / (by - ay) + ax) inside = !inside;
            }
            return inside ? -MathF.Sqrt(best) : MathF.Sqrt(best);
        };
    }

    private static float Square(float x, float y) => x * x + y * y;
}

/// <summary>Turns the path data of the design's vector glyphs into polylines (T-1046): move, line, quadratic curve and arc commands, absolute and relative.</summary>
internal static class SvgPath
{
    /// <summary>The polylines of a path's <c>d</c> attribute. A closed subpath ends where it began.</summary>
    public static List<List<(float X, float Y)>> Flatten(string data)
    {
        var tokens = Tokens(data);
        var lines = new List<List<(float X, float Y)>>();
        List<(float X, float Y)>? line = null;
        float x = 0, y = 0, startX = 0, startY = 0, controlX = 0, controlY = 0;
        var command = ' ';
        var previous = ' ';
        var at = 0;
        float Next() => float.Parse(tokens[at++], CultureInfo.InvariantCulture);
        void To(float nx, float ny)
        {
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
            switch (char.ToUpperInvariant(command))
            {
                case 'M':
                    x = bx + Next();
                    y = by + Next();
                    startX = x;
                    startY = y;
                    line = new List<(float X, float Y)> { (x, y) };
                    lines.Add(line);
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
                case 'Q':
                case 'T':
                {
                    if (char.ToUpperInvariant(command) == 'Q')
                    {
                        controlX = bx + Next();
                        controlY = by + Next();
                    }
                    else
                    {
                        // A smooth curve mirrors the last control point; after anything but a curve the control point is the current point.
                        var smooth = char.ToUpperInvariant(previous) is 'Q' or 'T';
                        controlX = smooth ? 2 * x - controlX : x;
                        controlY = smooth ? 2 * y - controlY : y;
                    }
                    var ex = bx + Next();
                    var ey = by + Next();
                    var (sx, sy) = (x, y);
                    const int steps = 12;
                    for (var i = 1; i <= steps; i++)
                    {
                        var t = i / (float)steps;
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
                    To(startX, startY);
                    break;
                default:
                    throw new InvalidOperationException($"path command '{command}' is not supported in \"{data}\"");
            }
            previous = command;
        }
        return lines;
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
        foreach (var c in data)
        {
            if (char.IsLetter(c))
            {
                Flush();
                tokens.Add(c.ToString());
            }
            else if (c == '-')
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
        var phi = degrees * MathF.PI / 180;
        var cos = MathF.Cos(phi);
        var sin = MathF.Sin(phi);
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
        var start = MathF.Atan2((py - cyp) / ry, (px - cxp) / rx);
        var end = MathF.Atan2((-py - cyp) / ry, (-px - cxp) / rx);
        var delta = end - start;
        if (sweep && delta < 0) delta += 2 * MathF.PI;
        if (!sweep && delta > 0) delta -= 2 * MathF.PI;
        var steps = Math.Max(4, (int)MathF.Ceiling(MathF.Abs(delta) / (MathF.PI / 16)));
        for (var i = 1; i <= steps; i++)
        {
            var angle = start + delta * i / steps;
            var ex = rx * MathF.Cos(angle);
            var ey = ry * MathF.Sin(angle);
            yield return i == steps ? (x2, y2) : (cos * ex - sin * ey + cx, sin * ex + cos * ey + cy);
        }
    }

    /// <summary>A rectangle with rounded corners as one closed polyline, turned by <paramref name="degrees"/> around a point.</summary>
    public static List<(float X, float Y)> RoundRect(float x, float y, float w, float h, float r, float degrees = 0, float aroundX = 0, float aroundY = 0)
    {
        var points = new List<(float X, float Y)>();
        void Corner(float cx, float cy, float from)
        {
            const int steps = 8;
            for (var i = 0; i <= steps; i++)
            {
                var angle = from + MathF.PI / 2 * i / steps;
                points.Add((cx + r * MathF.Cos(angle), cy + r * MathF.Sin(angle)));
            }
        }
        Corner(x + w - r, y + r, -MathF.PI / 2);
        Corner(x + w - r, y + h - r, 0);
        Corner(x + r, y + h - r, MathF.PI / 2);
        Corner(x + r, y + r, MathF.PI);
        points.Add(points[0]);
        if (degrees == 0) return points;
        var phi = degrees * MathF.PI / 180;
        var cos = MathF.Cos(phi);
        var sin = MathF.Sin(phi);
        for (var i = 0; i < points.Count; i++)
        {
            var dx = points[i].X - aroundX;
            var dy = points[i].Y - aroundY;
            points[i] = (aroundX + dx * cos - dy * sin, aroundY + dx * sin + dy * cos);
        }
        return points;
    }

    /// <summary>A circle as one closed polyline.</summary>
    public static List<(float X, float Y)> Circle(float cx, float cy, float r)
    {
        const int steps = 48;
        var points = new List<(float X, float Y)>();
        for (var i = 0; i <= steps; i++)
        {
            var angle = 2 * MathF.PI * i / steps;
            points.Add(i == steps ? points[0] : (cx + r * MathF.Cos(angle), cy + r * MathF.Sin(angle)));
        }
        return points;
    }
}

/// <summary>
/// A PNG writer for the UI atlas (T-1046): 8-bit RGBA, with a small deflate of its own (LZ77 with fixed Huffman codes). No compression library is used, so the
/// bytes do not depend on the runtime's zlib and <c>--check</c> compares files exactly on every machine.
/// </summary>
internal static class UiPng
{
    /// <summary>The PNG file for RGBA bytes, <paramref name="width"/> x <paramref name="height"/>.</summary>
    public static byte[] Write(byte[] rgba, int width, int height)
    {
        var stride = width * 4;
        var raw = new byte[(stride + 1) * height];
        var candidate = new byte[3][];
        for (var i = 0; i < 3; i++) candidate[i] = new byte[stride];
        for (var y = 0; y < height; y++)
        {
            // Per row, the filter (none, left, up) whose bytes are smallest in sum: flat areas and gradients become runs of zeros.
            var best = 0;
            var bestSum = long.MaxValue;
            for (var filter = 0; filter < 3; filter++)
            {
                long sum = 0;
                for (var x = 0; x < stride; x++)
                {
                    var value = rgba[y * stride + x];
                    var left = x >= 4 ? rgba[y * stride + x - 4] : (byte)0;
                    var up = y > 0 ? rgba[(y - 1) * stride + x] : (byte)0;
                    var filtered = (byte)(filter == 0 ? value : filter == 1 ? value - left : value - up);
                    candidate[filter][x] = filtered;
                    sum += filtered < 128 ? filtered : 256 - filtered;
                }
                if (sum < bestSum)
                {
                    bestSum = sum;
                    best = filter;
                }
            }
            raw[y * (stride + 1)] = (byte)best;
            Array.Copy(candidate[best], 0, raw, y * (stride + 1) + 1, stride);
        }

        var png = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        var header = new List<byte>();
        header.AddRange(BigEndian((uint)width));
        header.AddRange(BigEndian((uint)height));
        header.AddRange(new byte[] { 8, 6, 0, 0, 0 }); // 8 bits, colour type 6 (RGBA)
        Chunk(png, "IHDR", header.ToArray());
        Chunk(png, "IDAT", Zlib(raw));
        Chunk(png, "IEND", Array.Empty<byte>());
        return png.ToArray();
    }

    private static byte[] BigEndian(uint v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };

    private static void Chunk(List<byte> png, string type, byte[] data)
    {
        png.AddRange(BigEndian((uint)data.Length));
        var body = new byte[4 + data.Length];
        Encoding.ASCII.GetBytes(type, 0, 4, body, 0);
        Array.Copy(data, 0, body, 4, data.Length);
        png.AddRange(body);
        png.AddRange(BigEndian(Crc32(body)));
    }

    private static readonly uint[] CrcTable = MakeCrcTable();

    private static uint[] MakeCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return ~crc;
    }

    /// <summary>A zlib stream of <paramref name="data"/> with this file's deflate: integer code only, so the same bytes on every OS (T-1073: Media's placeholders use it too).</summary>
    internal static byte[] Zlib(byte[] data)
    {
        var output = new BitWriter();
        output.Byte(0x78);
        output.Byte(0x01);
        Deflate(data, output);
        output.Flush();
        uint a = 1, b = 0;
        foreach (var v in data)
        {
            a = (a + v) % 65521;
            b = (b + a) % 65521;
        }
        foreach (var v in BigEndian((b << 16) | a)) output.Byte(v);
        return output.ToArray();
    }

    private static readonly int[] LengthBase = { 3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258 };
    private static readonly int[] LengthExtra = { 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0 };
    private static readonly int[] DistanceBase = { 1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577 };
    private static readonly int[] DistanceExtra = { 0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13 };

    /// <summary>One deflate block with the fixed Huffman codes: a hash chain finds the longest earlier copy of the next bytes within 32 KB.</summary>
    private static void Deflate(byte[] data, BitWriter output)
    {
        const int window = 32768, minMatch = 3, maxMatch = 258, maxChain = 48, hashSize = 1 << 15;
        output.Bits(1, 1); // the last block
        output.Bits(1, 2); // fixed Huffman codes
        var head = new int[hashSize];
        Array.Fill(head, -1);
        var previous = new int[data.Length];
        int Hash(int i) => ((data[i] << 10) ^ (data[i + 1] << 5) ^ data[i + 2]) & (hashSize - 1);
        void Insert(int i)
        {
            if (i + minMatch > data.Length) return;
            var h = Hash(i);
            previous[i] = head[h];
            head[h] = i;
        }
        var at = 0;
        while (at < data.Length)
        {
            var bestLength = 0;
            var bestDistance = 0;
            if (at + minMatch <= data.Length)
            {
                var candidate = head[Hash(at)];
                var limit = Math.Min(maxMatch, data.Length - at);
                for (var chain = 0; candidate >= 0 && at - candidate <= window && chain < maxChain; chain++)
                {
                    var length = 0;
                    while (length < limit && data[candidate + length] == data[at + length]) length++;
                    if (length > bestLength)
                    {
                        bestLength = length;
                        bestDistance = at - candidate;
                        if (length == limit) break;
                    }
                    candidate = previous[candidate];
                }
            }
            if (bestLength >= minMatch)
            {
                var lengthCode = Array.FindLastIndex(LengthBase, b => b <= bestLength);
                Symbol(output, 257 + lengthCode);
                output.Bits(bestLength - LengthBase[lengthCode], LengthExtra[lengthCode]);
                var distanceCode = Array.FindLastIndex(DistanceBase, b => b <= bestDistance);
                output.Reversed(distanceCode, 5);
                output.Bits(bestDistance - DistanceBase[distanceCode], DistanceExtra[distanceCode]);
                for (var i = 0; i < bestLength; i++) Insert(at + i);
                at += bestLength;
            }
            else
            {
                Symbol(output, data[at]);
                Insert(at);
                at++;
            }
        }
        Symbol(output, 256);
    }

    private static void Symbol(BitWriter output, int symbol)
    {
        if (symbol < 144) output.Reversed(0x30 + symbol, 8);
        else if (symbol < 256) output.Reversed(0x190 + symbol - 144, 9);
        else if (symbol < 280) output.Reversed(symbol - 256, 7);
        else output.Reversed(0xC0 + symbol - 280, 8);
    }

    private sealed class BitWriter
    {
        private readonly List<byte> _bytes = new();
        private uint _buffer;
        private int _count;

        public void Bits(int value, int count)
        {
            _buffer |= (uint)value << _count;
            _count += count;
            while (_count >= 8)
            {
                _bytes.Add((byte)_buffer);
                _buffer >>= 8;
                _count -= 8;
            }
        }

        public void Reversed(int code, int count)
        {
            var reversed = 0;
            for (var i = 0; i < count; i++) reversed |= ((code >> i) & 1) << (count - 1 - i);
            Bits(reversed, count);
        }

        public void Flush()
        {
            if (_count > 0) _bytes.Add((byte)_buffer);
            _buffer = 0;
            _count = 0;
        }

        public void Byte(byte value) => _bytes.Add(value);

        public byte[] ToArray() => _bytes.ToArray();
    }
}
