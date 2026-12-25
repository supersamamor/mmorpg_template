using System.Numerics;
using System.Security.Cryptography;
using Game.Tests.World;
using Game.ThemeGen;

namespace Game.Tests.Client;

/// <summary>
/// T-1048: the theme generator's sine, cosine and power give the same bits on every OS, so the generated pack is byte-identical on Windows and Linux. Each value
/// is checked twice: close to <see cref="MathF"/> (the helper is right) and equal to a fixed bit pattern (the helper is the same everywhere: a platform
/// difference in the helper itself fails here, not as a mysterious pack difference).
/// </summary>
public class PortableMathTests
{
    private const float Close = 1e-6f;

    private static uint Bits(float value) => BitConverter.SingleToUInt32Bits(value);

    [Theory]
    [InlineData(0f, 0x00000000u, 0x3F800000u)]
    [InlineData(MathF.PI / 6, 0x3F000000u, 0x3F5DB3D7u)]
    [InlineData(MathF.PI / 2, 0x3F800000u, 0xB33BBD2Eu)]
    [InlineData(MathF.PI, 0xB3BBBD2Eu, 0xBF800000u)]
    [InlineData(-MathF.PI / 6, 0xBF000000u, 0x3F5DB3D7u)]
    [InlineData(-2.5f, 0xBF193578u, 0xBF4D17BFu)]
    [InlineData(0.15054f, 0x3E199245u, 0x3F7D1ACEu)]
    [InlineData(2 * MathF.PI * 7 / 12, 0xBF000003u, 0xBF5DB3D5u)]
    [InlineData(100f, 0xBF01A12Eu, 0x3F5CC0EEu)]
    [InlineData(-12345.678f, 0x3F344B08u, 0x3F35BE20u)]
    public void Sine_and_cosine_are_close_to_MathF_and_exactly_the_same_bits_everywhere(float radians, uint sinBits, uint cosBits)
    {
        var (sin, cos) = PortableMath.SinCos(radians);
        sin.ShouldBe(MathF.Sin(radians), Close);
        cos.ShouldBe(MathF.Cos(radians), Close);
        PortableMath.Sin(radians).ShouldBe(sin);
        PortableMath.Cos(radians).ShouldBe(cos);
        Bits(sin).ToString("X8").ShouldBe(sinBits.ToString("X8"), $"sin({radians}) changed bits: the generated pack would change too");
        Bits(cos).ToString("X8").ShouldBe(cosBits.ToString("X8"), $"cos({radians}) changed bits: the generated pack would change too");
    }

    [Theory]
    [InlineData(0f, 2.4f, 0x00000000u)]
    [InlineData(1f, 2.4f, 0x3F800000u)]
    [InlineData(0.5f, 0f, 0x3F800000u)]
    [InlineData(2f, 2.4f, 0x40A8E5A3u)]
    [InlineData(0.5f, 2.4f, 0x3E4202FFu)]
    [InlineData((0.5f + 0.055f) / 1.055f, 2.4f, 0x3E5B2D9Au)] // the sRGB decode of mid grey
    [InlineData(0.2140411f, 1f / 2.4f, 0x3F06AC48u)] // and its encode
    [InlineData(0.0031308f, 1f / 2.4f, 0x3DB94A5Bu)] // the encode's threshold
    [InlineData(0.04045f, 2.4f, 0x39EDC787u)] // the decode's threshold
    public void Power_is_close_to_MathF_and_exactly_the_same_bits_everywhere(float x, float y, uint bits)
    {
        var value = PortableMath.Pow(x, y);
        value.ShouldBe(MathF.Pow(x, y), Close * MathF.Max(1, MathF.Abs(value)));
        Bits(value).ToString("X8").ShouldBe(bits.ToString("X8"), $"pow({x}, {y}) changed bits: the generated pack would change too");
    }

    [Fact]
    public void The_sRGB_curve_round_trips_every_byte()
    {
        for (var b = 0; b <= 255; b++)
            ((int)MathF.Round(Palette.ToSrgb(Palette.ToLinear(b / 255f)) * 255f)).ShouldBe(b);
    }

    [Fact]
    public void The_rotation_helpers_match_System_Numerics()
    {
        foreach (var radians in new[] { 0f, 0.12f, -MathF.PI / 2.4f, 0.75f, MathF.PI })
        {
            var mine = PortableMath.RotationX(radians);
            var theirs = Matrix4x4.CreateRotationX(radians);
            for (var row = 0; row < 4; row++)
                for (var column = 0; column < 4; column++)
                    mine[row, column].ShouldBe(theirs[row, column], Close);
            var q = PortableMath.AxisAngle(Vector3.UnitZ, radians);
            var r = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, radians);
            Vector4.Distance(new Vector4(q.X, q.Y, q.Z, q.W), new Vector4(r.X, r.Y, r.Z, r.W)).ShouldBeLessThan(Close);
        }
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(2e6f)]
    public void An_angle_the_reduction_cannot_keep_exact_is_refused(float radians) =>
        Should.Throw<ArgumentOutOfRangeException>(() => PortableMath.Sin(radians));

    [Fact]
    public void A_negative_base_is_refused() => Should.Throw<ArgumentOutOfRangeException>(() => PortableMath.Pow(-0.5f, 2.4f));

    // ---- the pack itself ----

    private static readonly Lazy<SortedDictionary<string, byte[]>> Generated = new(() => Pack.Generate(Path.Combine(TestGrids.RepoRoot(), "themes")));

    // T-1088: re-pinned when the skin weights became normalized bytes (same decoded values, PackSpaceTests); the math in these files is unchanged.
    [Theory]
    [InlineData("default/anims/humanoid.glb", "8F3ABDE55CA2BAC950CE3419A85500AC3FCF2F55A818160372A20503E0BB9FA3")]
    // T-1090: re-pinned when the creature rigs got their Cast clip (sines and quaternions through PortableMath, like the other clips).
    [InlineData("default/anims/quadruped.glb", "E1749FB333FD14DA444A916444E2BB5808F8F465432126478E9507614FB286C1")]
    [InlineData("default/models/monster/thornback_boar.glb", "7488710D2DB075BFCBE6EB39D3EDC1EF886FAAC26E7C95B24679338867291981")]
    [InlineData("default/models/monster/dewhare.glb", "38143192A583CFB91EC59E783FA3A731F4330CCEE5E25CF2A76118969E26022D")]
    public void Generated_files_have_fixed_hashes_on_every_OS(string file, string sha256)
    {
        var bytes = Generated.Value[file];
        Convert.ToHexString(SHA256.HashData(bytes)).ShouldBe(sha256,
            $"{file} is not what the generator made on the machine that set this hash. If you changed the generator, the palette or the manifest on purpose, run " +
            "'dotnet run --project tools/themegen', commit the files and update this hash. If you changed nothing, the generator is not OS-independent any more: " +
            "look for MathF/Math/System.Numerics trig or pow in tools/themegen and use PortableMath (docs/THEMES.md §4).");
    }
}
