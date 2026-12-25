using System.Buffers.Binary;
using System.IO.Compression;

namespace Game.MeshGen;

/// <summary>An RGBA picture, 8 bits a channel, rows top to bottom.</summary>
public sealed class Picture
{
    public Picture(int width, int height, byte[]? rgba = null)
    {
        if (width <= 0 || height <= 0) throw new MeshGenException("a picture needs a size above 0");
        Width = width;
        Height = height;
        Rgba = rgba ?? new byte[width * height * 4];
        if (Rgba.Length != width * height * 4) throw new MeshGenException("a picture's pixels do not match its size");
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Rgba { get; }
}

/// <summary>
/// Reads and writes PNG with the runtime's zlib only (no image library): 8-bit greyscale, RGB, palette, grey with alpha and RGBA, not interlaced, which is what
/// generators and the SVG renderer write. Written pictures are RGB when every pixel is opaque, RGBA otherwise.
/// </summary>
public static class Png
{
    private static readonly byte[] Signature = { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A };

    public static bool Is(ReadOnlySpan<byte> data) => data.Length >= 8 && data[..8].SequenceEqual(Signature);

    public static Picture Read(byte[] data)
    {
        if (!Is(data)) throw new MeshGenException("not a PNG picture");
        int width = 0, height = 0, depth = 0, type = 0, interlace = 0;
        byte[]? palette = null, paletteAlpha = null;
        using var idat = new MemoryStream();
        var at = 8;
        while (at + 8 <= data.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(at));
            var chunk = System.Text.Encoding.ASCII.GetString(data, at + 4, 4);
            if (length < 0 || at + 12 + length > data.Length) throw new MeshGenException("a PNG chunk runs past the end of the file");
            var body = data.AsSpan(at + 8, length);
            switch (chunk)
            {
                case "IHDR":
                    width = BinaryPrimitives.ReadInt32BigEndian(body);
                    height = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                    depth = body[8];
                    type = body[9];
                    interlace = body[12];
                    break;
                case "PLTE": palette = body.ToArray(); break;
                case "tRNS": paletteAlpha = body.ToArray(); break;
                case "IDAT": idat.Write(body); break;
            }
            at += 12 + length;
            if (chunk == "IEND") break;
        }
        if (depth != 8) throw new MeshGenException($"PNG with {depth}-bit channels is not read (8-bit only)");
        if (interlace != 0) throw new MeshGenException("interlaced PNG is not read");
        var channels = type switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => throw new MeshGenException($"PNG colour type {type} is not read") };
        if (type == 3 && palette is null) throw new MeshGenException("a palette PNG without a palette");

        idat.Position = 0;
        using var inflated = new MemoryStream();
        using (var z = new ZLibStream(idat, CompressionMode.Decompress)) z.CopyTo(inflated);
        var raw = inflated.ToArray();
        var stride = width * channels;
        if (raw.Length < (stride + 1) * height) throw new MeshGenException("a PNG's pixel data is shorter than its size");

        var rows = new byte[stride * height];
        var previous = new byte[stride];
        for (var y = 0; y < height; y++)
        {
            var filter = raw[y * (stride + 1)];
            var line = raw.AsSpan(y * (stride + 1) + 1, stride);
            var row = rows.AsSpan(y * stride, stride);
            for (var x = 0; x < stride; x++)
            {
                int a = x >= channels ? row[x - channels] : 0, b = previous[x], c = x >= channels ? previous[x - channels] : 0;
                row[x] = (byte)(line[x] + filter switch
                {
                    0 => 0,
                    1 => a,
                    2 => b,
                    3 => (a + b) / 2,
                    4 => Paeth(a, b, c),
                    _ => throw new MeshGenException($"PNG filter {filter} is not one of 0 to 4"),
                });
            }
            row.CopyTo(previous);
        }

        var picture = new Picture(width, height);
        var rgba = picture.Rgba;
        for (var i = 0; i < width * height; i++)
        {
            var s = i * channels;
            var d = i * 4;
            switch (type)
            {
                case 0: rgba[d] = rgba[d + 1] = rgba[d + 2] = rows[s]; rgba[d + 3] = 255; break;
                case 2: rgba[d] = rows[s]; rgba[d + 1] = rows[s + 1]; rgba[d + 2] = rows[s + 2]; rgba[d + 3] = 255; break;
                case 3:
                    var index = rows[s];
                    rgba[d] = palette![index * 3]; rgba[d + 1] = palette[index * 3 + 1]; rgba[d + 2] = palette[index * 3 + 2];
                    rgba[d + 3] = paletteAlpha is not null && index < paletteAlpha.Length ? paletteAlpha[index] : (byte)255;
                    break;
                case 4: rgba[d] = rgba[d + 1] = rgba[d + 2] = rows[s]; rgba[d + 3] = rows[s + 1]; break;
                default: rows.AsSpan(s, 4).CopyTo(rgba.AsSpan(d)); break;
            }
        }
        return picture;
    }

    private static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    /// <summary>
    /// The picture as PNG. <paramref name="canonical"/>: compressed with <see cref="Game.Content.Themes.CanonicalZlib"/>, the same bytes on every OS and runtime, for a file
    /// a <c>check</c> compares exactly (T-1089, the character image); otherwise the runtime's smallest zlib.
    /// </summary>
    public static byte[] Write(Picture picture, bool canonical = false)
    {
        var opaque = true;
        for (var i = 3; i < picture.Rgba.Length; i += 4) if (picture.Rgba[i] != 255) { opaque = false; break; }
        var channels = opaque ? 3 : 4;
        var stride = picture.Width * channels;
        var raw = new byte[(stride + 1) * picture.Height];
        for (var y = 0; y < picture.Height; y++)
        {
            // Filter 1 (sub) on every row: smaller than none for painted art, and the same bytes every time.
            var o = y * (stride + 1);
            raw[o] = 1;
            for (var x = 0; x < picture.Width; x++)
                for (var c = 0; c < channels; c++)
                {
                    var value = picture.Rgba[(y * picture.Width + x) * 4 + c];
                    var left = x > 0 ? picture.Rgba[(y * picture.Width + x - 1) * 4 + c] : 0;
                    raw[o + 1 + x * channels + c] = (byte)(value - left);
                }
        }
        byte[] deflated;
        if (canonical) deflated = Game.Content.Themes.CanonicalZlib.Zlib(raw);
        else
        {
            using var compressed = new MemoryStream();
            using (var z = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true)) z.Write(raw);
            deflated = compressed.ToArray();
        }

        using var output = new MemoryStream();
        output.Write(Signature);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, picture.Width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), picture.Height);
        header[8] = 8;
        header[9] = (byte)(opaque ? 2 : 6);
        Chunk(output, "IHDR", header);
        Chunk(output, "IDAT", deflated);
        Chunk(output, "IEND", Array.Empty<byte>());
        return output.ToArray();
    }

    private static void Chunk(Stream output, string type, byte[] body)
    {
        var head = new byte[8];
        BinaryPrimitives.WriteInt32BigEndian(head, body.Length);
        System.Text.Encoding.ASCII.GetBytes(type, head.AsSpan(4));
        output.Write(head);
        output.Write(body);
        var crc = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc(head.AsSpan(4), body));
        output.Write(crc);
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    private static uint Crc(ReadOnlySpan<byte> type, ReadOnlySpan<byte> body)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in type) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        foreach (var b in body) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}
