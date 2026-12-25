using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Game.Content.Themes;
using Game.Tests.World;
using Game.ThemeGen;
using Xunit.Abstractions;

namespace Game.Tests.Client;

/// <summary>
/// T-1088: room in the placeholder pack again, losslessly. themegen's rigid skin weights are written as normalized unsigned bytes (255 and 0, read as exactly 1.0 and 0.0)
/// instead of floats, and the deterministic deflate themegen uses moved to <see cref="CanonicalZlib"/> so the map export's minimap pictures use it too
/// (<c>MinimapPictureTests</c> checks those). A model must render the same: every accessor decodes to the values it had, the rest of the file is unchanged.
/// </summary>
public class PackSpaceTests
{
    private const int UnsignedByte = 5121;

    private static readonly string Themes = Path.Combine(TestGrids.RepoRoot(), "themes");

    private static readonly Lazy<SortedDictionary<string, byte[]>> Generated = new(() => Pack.Generate(Themes));

    private readonly ITestOutputHelper _output;

    public PackSpaceTests(ITestOutputHelper output) => _output = output;

    /// <summary>
    /// What a model shows, independent of how its data is stored: the file's JSON without accessors, buffer views and buffers (nodes, meshes, skins, materials,
    /// animations), then every accessor's type and values decoded as floats (normalized integers scaled, as glTF reads them).
    /// </summary>
    private static string RenderContent(byte[] glb)
    {
        var file = GltfFile.FromGlb(glb);
        var json = (JsonObject)file.Json.DeepClone();
        json.Remove("accessors");
        json.Remove("bufferViews");
        json.Remove("buffers");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(json.ToJsonString()));
        var accessors = file.Array("accessors");
        for (var i = 0; i < accessors.Count; i++)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(accessors[i]!["type"]!.GetValue<string>()));
            foreach (var v in file.ReadFloats(i)) hash.AppendData(BitConverter.GetBytes(v));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    // The render content of these files, taken from the float-weight files committed before T-1088 (HEAD 76cbc99): the smaller files must decode to the same.
    [Theory]
    [InlineData("default/models/char/body_male.glb", "B5F2B6E9009888A0423509B629405D6779EAEB0C42434565D5EF32C726EDF9C2")]
    [InlineData("default/models/monster/dewhare.glb", "3562B0F4C17616F0BF56C2C82BBCE63F16F088DF31FB91BD191CB137086345E4")]
    [InlineData("default/models/npc/guide.glb", "648F9A60719B767396558C1A1DD49679FACB0A3014B7D7C188D1AB7EF1F68314")]
    [InlineData("default/models/outfit/rain_cape.glb", "56AA08824CE4C447EF3D4A1A69FF0A74DFBCAC49E39D655CB397CF569781CE83")]
    [InlineData("default/anims/humanoid.glb", "BD1F1C3A4AF9B0F19499C0E7F3F94B12F1400ECBCA51EEFB0D89A931F918B608")]
    [InlineData("test/models/char/wanderer.glb", "AF50E3EB1D99F46CDAFF4DCE435E880D643080F6494CD289941681D64C2CF4FF")]
    public void A_smaller_model_decodes_to_the_same_vertices_indices_skin_and_material_as_before(string file, string renderSha256) =>
        RenderContent(Generated.Value[file]).ShouldBe(renderSha256, file + ": the vertices, indices, skin, material or clips changed, not only how they are stored");

    [Fact]
    public void Every_generated_skinned_model_stores_its_rigid_weights_as_normalized_bytes_that_read_exactly_one_and_zero()
    {
        var skinned = 0;
        long saved = 0;
        foreach (var (name, bytes) in Generated.Value.Where(f => f.Key.EndsWith(".glb", StringComparison.Ordinal)))
        {
            var file = GltfFile.FromGlb(bytes);
            foreach (var mesh in file.Array("meshes"))
                foreach (var primitive in mesh!["primitives"]!.AsArray())
                {
                    var attributes = primitive!["attributes"]!.AsObject();
                    if (!attributes.ContainsKey("WEIGHTS_0")) continue;
                    skinned++;
                    var weights = attributes["WEIGHTS_0"]!.GetValue<int>();
                    var accessor = file.Array("accessors")[weights]!;
                    accessor["componentType"]!.GetValue<int>().ShouldBe(UnsignedByte, name);
                    (accessor["normalized"]?.GetValue<bool>() ?? false).ShouldBeTrue(name + ": unnormalized bytes would read as 255, not 1");
                    accessor["type"]!.GetValue<string>().ShouldBe("VEC4", name);
                    var count = file.Count(attributes["POSITION"]!.GetValue<int>());
                    file.Count(weights).ShouldBe(count, name);
                    file.Count(attributes["JOINTS_0"]!.GetValue<int>()).ShouldBe(count, name);
                    var values = file.ReadFloats(weights);
                    for (var v = 0; v < count; v++)
                        values.AsSpan(v * 4, 4).ToArray().ShouldBe(new[] { 1f, 0f, 0f, 0f }, $"{name}: vertex {v} is bound to one bone with weight 1");
                    saved += count * (16 - 4);
                }
        }
        skinned.ShouldBeGreaterThan(40);
        _output.WriteLine($"{skinned} skinned primitives: {saved:N0} bytes smaller than float weights");
    }

    [Fact]
    public void A_model_is_the_same_bytes_on_every_run_and_every_OS()
    {
        Pack.Generate(Themes)["default/models/char/body_male.glb"].ShouldBe(Generated.Value["default/models/char/body_male.glb"]);
        Convert.ToHexString(SHA256.HashData(Generated.Value["default/models/char/body_male.glb"]))
            .ShouldBe("2C63918AB8BFCE1632C8D5C22F24FB706716F926E9A885C7F16AA2E93E0C6E7D", "if the generator was changed on purpose, run 'dotnet run --project tools/themegen' and update this hash");
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(100_000, 1)]      // longer than the 32 KB window and than a stored block (65,535 bytes)
    [InlineData(100_000, 7)]
    [InlineData(5_000, 251)]      // nearly no repeats: mostly literals
    public void The_shared_deflate_reads_back_with_the_runtime_s_inflate_and_is_the_same_every_time(int length, int period)
    {
        var data = new byte[length];
        var state = 12345u;
        for (var i = 0; i < length; i++)
        {
            state = state * 1103515245u + 12345u;
            data[i] = period == 251 ? (byte)(state >> 16) : (byte)(i % period * 37);
        }
        var zlib = CanonicalZlib.Zlib(data);
        CanonicalZlib.Zlib(data).ShouldBe(zlib);
        using var inflate = new ZLibStream(new MemoryStream(zlib), CompressionMode.Decompress);
        using var raw = new MemoryStream();
        inflate.CopyTo(raw);
        raw.ToArray().ShouldBe(data);
        if (period < 10 && length > 1000) zlib.Length.ShouldBeLessThan(length / 20, "a repeating pattern compresses");
    }
}
