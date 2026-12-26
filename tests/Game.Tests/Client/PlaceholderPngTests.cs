using System.IO.Compression;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Game.Tests.World;
using Game.ThemeGen;
using Xunit.Abstractions;

namespace Game.Tests.Client;

/// <summary>
/// T-1073: the placeholder pack's pictures (icons and portraits, <c>Media.Png</c>) were written with a stored, uncompressed deflate block, about 1.2 KB each.
/// They are now compressed with the generator's own deflate (UiPng's, integer code, the same bytes on every OS). The pixels must not change: the decoded header,
/// palette and scanlines are what they were, the runtime's standard inflate reads every one, and the bytes are pinned so a platform-dependent change shows.
/// </summary>
public class PlaceholderPngTests
{
    private static readonly string Themes = Path.Combine(TestGrids.RepoRoot(), "themes");

    /// <summary>The size of the same picture in the stored form the generator wrote before T-1073: signature, IHDR, a 4-colour PLTE, a stored IDAT, IEND.</summary>
    private const int StoredSize = 8 + (12 + 13) + (12 + 12) + (12 + 2 + 5 + Media.PngSize * (1 + Media.PngSize / 4) + 4) + 12;

    private static readonly Lazy<SortedDictionary<string, byte[]>> Generated = new(() => Pack.Generate(Themes));

    private readonly ITestOutputHelper _output;

    public PlaceholderPngTests(ITestOutputHelper output) => _output = output;

    // T-1092: the effect sprite sheet is no placeholder picture; EffectRecipeTests and themegen --check have it.
    private static IEnumerable<KeyValuePair<string, byte[]>> PlaceholderPngs() =>
        Generated.Value.Where(f => f.Key.EndsWith(".png", StringComparison.Ordinal) && !f.Key.EndsWith("/" + Game.ThemeGen.FxSheet.File, StringComparison.Ordinal));

    /// <summary>The chunks of a PNG by type (IDATs joined), checked for a correct CRC each.</summary>
    private static Dictionary<string, byte[]> Chunks(byte[] png)
    {
        png.Take(8).ShouldBe(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var chunks = new Dictionary<string, byte[]>();
        for (var at = 8; at < png.Length;)
        {
            var length = (png[at] << 24) | (png[at + 1] << 16) | (png[at + 2] << 8) | png[at + 3];
            var type = Encoding.ASCII.GetString(png, at + 4, 4);
            var data = png.AsSpan(at + 8, length).ToArray();
            var crc = (uint)((png[at + 8 + length] << 24) | (png[at + 9 + length] << 16) | (png[at + 10 + length] << 8) | png[at + 11 + length]);
            crc.ShouldBe(Crc32(png.AsSpan(at + 4, 4 + length)), type + " CRC");
            chunks[type] = chunks.TryGetValue(type, out var before) ? before.Concat(data).ToArray() : data;
            at += 12 + length;
        }
        return chunks;
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }

    /// <summary>The runtime's zlib inflate, independent of the generator's deflate.</summary>
    private static byte[] Inflate(byte[] zlib)
    {
        using var inflate = new ZLibStream(new MemoryStream(zlib), CompressionMode.Decompress);
        using var raw = new MemoryStream();
        inflate.CopyTo(raw);
        return raw.ToArray();
    }

    /// <summary>What the picture shows: its header, palette and decoded scanlines; equal for the stored and the compressed file of the same pixels.</summary>
    private static string Decoded(byte[] png)
    {
        var chunks = Chunks(png);
        return Convert.ToHexString(SHA256.HashData(chunks["IHDR"].Concat(chunks["PLTE"]).Concat(Inflate(chunks["IDAT"])).ToArray()));
    }

    // The decoded content of these files, taken from the stored files committed before T-1073 (HEAD 93eff50): the compressed files must decode to the same.
    [Theory]
    [InlineData("default/icons/item/antidote.png", "CD55E867E3F02966C682C2F67E4C7D526016971DC0AED15D26B74B47B4B40379")]
    [InlineData("default/icons/status/watched.png", "6C0606AEDF0E9E55BDC3D45C3FEF4B4D2DD47BB10366892E781F0ABE912C4130")]
    [InlineData("default/icons/emblem/flame.png", "C49F10FF7179638D327BA92A01CB1EB29B15D8682EA420C09A075681F6DBE3D2")]
    [InlineData("default/icons/job/accounts_payable.png", "B80644FF31BA9EC3228AD6BD27BC3ED24E0CE06A89D0330DF17A2E9855A8E504")]
    [InlineData("default/portraits/npc/guide.png", "D9870FA08CA51B5E12D4A6C4FD74151AF3FBC62C202D63B9D5C5D77CCFF4C87A")]
    public void A_compressed_placeholder_decodes_to_the_same_pixels_as_its_uncompressed_version(string file, string decodedSha256) =>
        Decoded(Generated.Value[file]).ShouldBe(decodedSha256, file + ": the header, palette or pixels changed, not only the compression");

    [Theory]
    [InlineData(0.8f, 0.3f, 0.2f, 0u)]
    [InlineData(0.1f, 0.6f, 0.9f, 7u)]
    [InlineData(0f, 0f, 0f, 8u)]
    [InlineData(1f, 1f, 1f, 123_456_789u)]
    [InlineData(0.5f, 0.25f, 0.75f, uint.MaxValue)]
    public void A_placeholder_inflates_to_the_generators_own_scanlines_in_its_own_palette(float r, float g, float b, uint hash)
    {
        var color = new Vector4(r, g, b, 1);
        var chunks = Chunks(Media.Png(color, hash));
        chunks["IHDR"].ShouldBe(new byte[] { 0, 0, 0, 64, 0, 0, 0, 64, 2, 3, 0, 0, 0 }, "64 x 64, 2 bits a pixel, palette");
        chunks["PLTE"].ShouldBe(Media.PngPalette(color).SelectMany(c => new[] { c.X, c.Y, c.Z }).Select(v => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255)).ToArray());
        Inflate(chunks["IDAT"]).ShouldBe(Media.PngScanlines(hash));
    }

    [Fact]
    public void Every_placeholder_picture_of_the_pack_is_compressed_and_reads_back_whole()
    {
        var pictures = PlaceholderPngs().ToList();
        pictures.ShouldNotBeEmpty();
        foreach (var (file, bytes) in pictures)
        {
            var idat = Chunks(bytes)["IDAT"];
            ((idat[2] >> 1) & 3).ShouldNotBe(0, file + ": the first deflate block is stored (uncompressed)");
            Inflate(idat).Length.ShouldBe(Media.PngSize * (1 + Media.PngSize / 4), file);
            bytes.Length.ShouldBeLessThan(StoredSize / 2, file + " is not much smaller than its stored form");
        }
        var stored = (long)pictures.Count * StoredSize;
        var compressed = pictures.Sum(p => (long)p.Value.Length);
        _output.WriteLine($"{pictures.Count} placeholder pictures: {compressed:N0} bytes compressed, {stored:N0} stored ({stored - compressed:N0} saved)");
    }

    [Fact]
    public void A_placeholder_is_the_same_bytes_on_every_run_and_every_OS()
    {
        var color = new Vector4(0.8f, 0.3f, 0.2f, 1);
        Media.Png(color, 42).ShouldBe(Media.Png(color, 42));
        // The deflate is integer code only; a change in these bytes on another OS means something platform-dependent got into it (docs/THEMES.md §4).
        Convert.ToHexString(SHA256.HashData(Generated.Value["default/icons/item/antidote.png"]))
            .ShouldBe("989FBF80FE7280CB26022A6B46CFA234FC4D71BF96B3DFB4A8D26C7510571173", "if the generator was changed on purpose, run 'dotnet run --project tools/themegen' and update this hash");
    }
}
