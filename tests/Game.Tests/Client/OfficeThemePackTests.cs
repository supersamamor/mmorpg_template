using System.Text.Json;
using Game.Client.Core;
using Game.Client.Core.Theme;
using Game.Client.Core.Ui.Kit;
using Game.Shared.Protocol;
using Game.Tests.World;
using Game.ThemeGen;

namespace Game.Tests.Client;

/// <summary>
/// The game's own theme, <c>themes/office</c> (T-1046, ADR-006, docs/THEMES.md "The game's theme and the UI atlas"): a partial pack that holds the UI art and
/// falls back to <c>default</c> for everything else. It has a size budget of its own, one atlas of at most 1024 x 1024, a piece for every key the kit draws, and it
/// is exactly what <c>tools/themegen</c> writes.
/// </summary>
public class OfficeThemePackTests
{
    /// <summary>
    /// The pack's budget on disk. Measured: 129 KB (the atlas 118 KB, the manifest 11 KB). 192 KB leaves room for about twenty more glyphs or frames and still
    /// fails a careless addition (a second atlas, an uncompressed image). The fonts the owner supplies later come with their own number (docs/THEMES.md).
    /// </summary>
    private const long BudgetBytes = 192 * 1024;

    private static readonly string Themes = Path.Combine(TestGrids.RepoRoot(), "themes");
    private static readonly string Office = Path.Combine(Themes, UiPack.Theme);

    private static ThemeManifest Manifest(string theme)
    {
        ThemeManifest.TryParse(theme, File.ReadAllText(Path.Combine(Themes, theme, "asset-manifest.json")), out var manifest, out var error).ShouldBeTrue(error);
        return manifest!;
    }

    private static string Disk(string project) => Path.Combine(Themes, project["themes/".Length..].Replace('/', Path.DirectorySeparatorChar));

    private static ThemeCatalog Catalog(List<string> warnings, params string[] themes) =>
        new(themes.Select(Manifest).ToList(), path => File.Exists(Disk(path)), warnings.Add);

    private static (int Width, int Height) PngSize(string file)
    {
        var bytes = PackFiles.ReadAllBytes(file);
        return ((bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19], (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23]);
    }

    /// <summary>
    /// The generator's files: everything but the engine's <c>.import</c> files (gitignored), the sounds in <c>audio/</c>, which <c>tools/soundgen</c> chooses into
    /// the theme with their licence record and which have their own budget, the sound sheet's (T-1049, <see cref="Game.Tests.Tools.MusicTrackTests"/>), and the
    /// models in <c>models/</c>, which <c>tools/meshgen</c> writes with their records and checks against their cards (T-1036, <see cref="Game.Tests.Tools.MeshGenTests"/>), the asset plan (T-1085),
    /// and the character image in <c>character/</c> (T-1089).
    /// </summary>
    private static IEnumerable<string> ShippedFiles() =>
        Directory.EnumerateFiles(Office, "*", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".import", StringComparison.Ordinal) && !OtherTools.Any(folder => Path.GetRelativePath(Office, f).Replace('\\', '/').StartsWith(folder, StringComparison.Ordinal)));

    private const string AudioFolder = "audio/";

    private const string ModelsFolder = "models/";

    /// <summary>The theme's asset plan (T-1085, <see cref="Game.Tests.Tools.AssetPlanTests"/>): a development file the client never reads, like the sound sheet.</summary>
    private const string AssetPlanFile = Game.Content.Themes.AssetPlan.FileName;

    /// <summary>
    /// The character image and the parts drawn on it (T-1089), which <c>tools/meshgen pack</c> makes and checks with their own numbers
    /// (<see cref="Game.Tests.Tools.CharacterImageTests"/>).
    /// </summary>
    private const string CharacterFolder = Game.Content.Themes.ThemeContract.CharacterFolder + "/";

    /// <summary>The effect sprite sheet (T-1092), which themegen draws and checks with its own numbers (<see cref="Game.Tests.Validation.EffectRecipeTests"/>).</summary>
    private const string EffectsFolder = "vfx/";

    /// <summary>The map scenes, their look masks and the two map shaders (T-1075), which <c>tools/mapgen</c> writes and <see cref="OfficeMapLookTests"/> checks with their own budget.</summary>
    private static readonly string MapsFolder = UiPack.MapsFolder + "/";

    private const string RenderFolder = "render/";

    private static readonly string[] OtherTools = { AudioFolder, ModelsFolder, AssetPlanFile, CharacterFolder, EffectsFolder, MapsFolder, RenderFolder };

    private const string EffectPrefix = "vfx.";

    private const string ModelPrefix = "model.";

    private const string MusicPrefix = "music.";

    /// <summary>The files of the UI art: everything but the icon pages, which have their own budget (T-1061, <see cref="OfficeIconTests"/>).</summary>
    private static IEnumerable<string> UiFiles() =>
        ShippedFiles().Where(f => !Path.GetRelativePath(Office, f).Replace('\\', '/').StartsWith(IconPack.Folder + "/", StringComparison.Ordinal));

    [Fact]
    public void The_pack_is_inside_its_own_size_budget()
    {
        // T-1061: the icon pages are measured against their own budget; the manifest still counts here, with its icon entries.
        var total = UiFiles().Sum(f => new FileInfo(f).Length);
        var why = $"themes/office is {total / 1024} KB; its budget is {BudgetBytes / 1024} KB (measured 129 KB plus room for about twenty more pieces). It holds one UI atlas and a manifest: " +
            "a new picture belongs in the atlas (tools/themegen/UiPack.cs), and a larger budget is the owner's decision (docs/THEMES.md)";
        total.ShouldBeLessThan(BudgetBytes, why);
        total.ShouldBeLessThanOrEqualTo(1024 * 1024, "the coordinator's ceiling for the game's UI art");
    }

    [Fact]
    public void The_pack_is_one_atlas_of_at_most_1024_by_1024_and_a_manifest()
    {
        UiFiles().Select(f => Path.GetRelativePath(Office, f).Replace('\\', '/')).OrderBy(f => f, StringComparer.Ordinal)
            .ToList().ShouldBe(new List<string> { "asset-manifest.json", UiPack.AtlasFile }, customMessage: "one image, so the HUD's chrome batches into few draw calls (ARCHITECTURE §9); the icon pages are OfficeIconTests'");
        var (width, height) = PngSize(Path.Combine(Office, UiPack.AtlasFile.Replace('/', Path.DirectorySeparatorChar)));
        width.ShouldBeInRange(1, UiPack.MaxSize);
        height.ShouldBeInRange(1, UiPack.MaxSize);
        ((long)width * height * 4).ShouldBeLessThanOrEqualTo(4L * 1024 * 1024, "at most 4 MB in memory uncompressed (ADR-006's figure for one 1024 x 1024 image)");
    }

    [Fact]
    public void Every_ui_key_the_kit_uses_resolves_in_office_to_a_piece_inside_the_atlas()
    {
        var warnings = new List<string>();
        var catalog = Catalog(warnings, UiPack.Theme, "default");
        var (width, height) = PngSize(Path.Combine(Office, UiPack.AtlasFile.Replace('/', Path.DirectorySeparatorChar)));
        foreach (var key in UiKeys.All)
        {
            catalog.TryFind(key, out var path, out var asset).ShouldBeTrue($"{key} is used by the kit and themes/office has no usable entry for it; add it to tools/themegen/UiPack.cs");
            path.ShouldBe("themes/office/" + UiPack.AtlasFile, key);
            asset.Region.ShouldNotBeNull(key);
            asset.Region!.FitsIn(width, height).ShouldBeTrue($"{key}: its piece lies outside the {width}x{height} atlas, or its margins are larger than the piece");
            asset.Region.Density.ShouldBeGreaterThan(0);
        }
        warnings.ShouldBeEmpty();
    }

    [Fact]
    public void The_manifest_holds_only_ui_keys_that_the_kit_declares_and_no_piece_overlaps_another()
    {
        var manifest = Manifest(UiPack.Theme);
        // T-1061: besides the UI pieces the manifest holds the game's icons (icon.*), checked by OfficeIconTests; T-1049: and its music (music.*), checked by MusicTrackTests.
        // T-1036: and the generated models (model.*), checked by MeshGenTests. T-1092: and the effect recipes and sheet (vfx.*), checked by EffectRecipeTests.
        // T-1075: and the map scenes (scene.map.*), checked by OfficeMapLookTests.
        var uiKeys = manifest.Keys.Where(k => !k.StartsWith(IconPack.KeyPrefix, StringComparison.Ordinal) && !k.StartsWith(MusicPrefix, StringComparison.Ordinal)
            && !k.StartsWith(ModelPrefix, StringComparison.Ordinal) && !k.StartsWith(EffectPrefix, StringComparison.Ordinal)
            && !k.StartsWith(UiPack.MapScenePrefix, StringComparison.Ordinal)).ToList();
        uiKeys.OrderBy(k => k, StringComparer.Ordinal).ShouldBe(UiKeys.All.OrderBy(k => k, StringComparer.Ordinal),
            "a piece nobody draws is dead weight in the atlas, and a key the kit draws must be there: the two lists are the same");
        var pieces = uiKeys.Select(k => { manifest.TryGet(k, out var a); return (Key: k, R: a.Region!); }).ToList();
        for (var i = 0; i < pieces.Count; i++)
            for (var j = i + 1; j < pieces.Count; j++)
            {
                var (a, b) = (pieces[i].R, pieces[j].R);
                var apart = a.X + a.Width <= b.X || b.X + b.Width <= a.X || a.Y + a.Height <= b.Y || b.Y + b.Height <= a.Y;
                apart.ShouldBeTrue($"{pieces[i].Key} and {pieces[j].Key} overlap in the atlas");
            }
    }

    [Fact]
    public void No_entry_points_outside_the_theme_folder()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(Office, "asset-manifest.json")));
        foreach (var entry in document.RootElement.EnumerateObject())
        {
            if (!entry.Value.TryGetProperty("file", out var named))
            {
                Game.Content.Themes.EffectRecipe.Has(entry.Value).ShouldBeTrue($"{entry.Name}: names no file and is no effect recipe");   // T-1092
                continue;
            }
            var file = named.GetString()!;
            Path.IsPathRooted(file).ShouldBeFalse($"{entry.Name}: {file}");
            file.ShouldNotContain("..", customMessage: $"{entry.Name}: {file}");
            file.ShouldNotContain("\\", customMessage: $"{entry.Name}: {file}");
            File.Exists(Path.Combine(Office, file.Replace('/', Path.DirectorySeparatorChar))).ShouldBeTrue($"{entry.Name}: {file}");
        }
    }

    [Fact]
    public void Nine_patches_have_margins_and_sprites_and_glyphs_have_none()
    {
        var manifest = Manifest(UiPack.Theme);
        AtlasRegion R(string key) => manifest.TryGet(key, out var asset) ? asset.Region! : throw new InvalidOperationException(key);
        foreach (var key in new[] { UiKeys.PanelFrame, UiKeys.PanelTitle, UiKeys.TabOn, UiKeys.ButtonPrimary, UiKeys.ButtonOff, UiKeys.Well, UiKeys.CellNormal, UiKeys.ChipSolid, UiKeys.Note, UiKeys.ToastSolid, UiKeys.BarTrack, UiKeys.BarSp })
            R(key).IsNinePatch.ShouldBeTrue(key);
        foreach (var key in new[] { UiKeys.PanelClip, UiKeys.NoteTape, UiKeys.PortraitMask, UiKeys.SlotRing, UiKeys.AttackUp, UiKeys.StatusBuff, UiKeys.StatusDebuff, UiKeys.Dot, UiKeys.Glyphs.Bag })
            R(key).IsNinePatch.ShouldBeFalse(key);
        // The dashed and striped pieces repeat their middle; the plain ones stretch it.
        foreach (var key in new[] { UiKeys.ButtonOff, UiKeys.CellEmpty, UiKeys.RowLocked, UiKeys.ChipDashed, UiKeys.ToastDashed, UiKeys.WarnLine, UiKeys.BarSp, UiKeys.BarHeavy })
            R(key).Tile.ShouldBeTrue(key);
        R(UiKeys.ButtonPrimary).Tile.ShouldBeFalse();
        // The panel's hard shadow lies outside the control it frames, right and below.
        (R(UiKeys.PanelFrame).ExpandRight, R(UiKeys.PanelFrame).ExpandBottom).ShouldBe((5 * UiPack.Density, 6 * UiPack.Density));
        R(UiKeys.PanelFrame).Density.ShouldBe(UiPack.Density);
        R(UiKeys.Glyphs.Bag).WidthDp.ShouldBe(32, "the design's glyphs are drawn on a 32 dp grid");
    }

    [Fact]
    public void Office_is_partial_and_everything_it_leaves_out_comes_from_default()
    {
        var warnings = new List<string>();
        var catalog = Catalog(warnings, UiPack.Theme, "default");
        var missing = catalog.ResolveMissing();
        missing.Level.ShouldBe(ResolutionLevel.MissingFallback);
        missing.Path!.ShouldStartWith("themes/default/");
        catalog.ResolveModel(null, EntityKinds.Npc).Path!.ShouldStartWith("themes/default/");
        // The monster fallback (the Coffee Spill) is one of the models tools/meshgen made into the game's theme (T-1036): the game theme answers it.
        catalog.ResolveModel(null, EntityKinds.Monster).Path!.ShouldBe("themes/office/models/monster/gel_slime.glb");
        // And the other way round: the placeholder pack alone has no UI art, which the client then draws flat.
        var plain = Catalog(warnings, "default");
        plain.TryFind(UiKeys.PanelFrame, out _, out _).ShouldBeFalse();
        plain.TryFind(UiKeys.FontRegular, out _, out _).ShouldBeFalse("no font ships yet: the engine's is used");
        warnings.ShouldBeEmpty();
    }

    [Fact]
    public void The_client_settings_name_the_games_theme()
    {
        var config = new ClientConfig();
        config.ApplyJson(File.ReadAllBytes(Path.Combine(TestGrids.RepoRoot(), "client", "client_settings.json")));
        config.Theme.ShouldBe(UiPack.Theme);
        Directory.Exists(Path.Combine(Themes, config.Theme)).ShouldBeTrue();
    }

    // ---- reproducible ----

    [Fact]
    public void The_pack_on_disk_is_exactly_what_the_generator_writes_and_has_no_stale_files()
    {
        var generated = UiPack.Generate();
        foreach (var (relative, bytes) in generated)
        {
            var path = Path.Combine(Themes, relative.Replace('/', Path.DirectorySeparatorChar));
            File.Exists(path).ShouldBeTrue(relative + " is missing; run: dotnet run --project tools/themegen");
            PackFiles.ReadAllBytes(path).AsSpan().SequenceEqual(bytes).ShouldBeTrue(relative + " differs from the generator's output; run: dotnet run --project tools/themegen");
        }
        foreach (var file in ShippedFiles())
            generated.ContainsKey(Path.GetRelativePath(Themes, file).Replace('\\', '/')).ShouldBeTrue(file + " is stale; run: dotnet run --project tools/themegen");
    }

    [Fact]
    public void The_generator_is_deterministic()
    {
        var a = UiPack.Generate();
        var b = UiPack.Generate();
        a.Keys.ShouldBe(b.Keys);
        foreach (var key in a.Keys) a[key].AsSpan().SequenceEqual(b[key]).ShouldBeTrue(key);
    }

    [Fact]
    public void The_atlas_is_a_png_that_a_standard_inflate_reads_back()
    {
        // The generator writes its own deflate stream (no compression library, so the bytes are the same everywhere). The runtime's inflate must agree with it.
        var bytes = PackFiles.ReadAllBytes(Path.Combine(Office, UiPack.AtlasFile.Replace('/', Path.DirectorySeparatorChar)));
        bytes.Take(8).ShouldBe(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var (width, height) = PngSize(Path.Combine(Office, UiPack.AtlasFile.Replace('/', Path.DirectorySeparatorChar)));
        using var data = new MemoryStream();
        for (var at = 8; at < bytes.Length;)
        {
            var length = (bytes[at] << 24) | (bytes[at + 1] << 16) | (bytes[at + 2] << 8) | bytes[at + 3];
            if (System.Text.Encoding.ASCII.GetString(bytes, at + 4, 4) == "IDAT") data.Write(bytes, at + 8, length);
            at += 12 + length;
        }
        data.Position = 0;
        using var inflate = new System.IO.Compression.ZLibStream(data, System.IO.Compression.CompressionMode.Decompress);
        using var raw = new MemoryStream();
        inflate.CopyTo(raw);
        raw.Length.ShouldBe((long)height * (width * 4 + 1), "every row: a filter byte and four bytes a pixel");
    }

    // ---- the manifest's region fields ----

    private static AtlasRegion? Read(string json, out string? error)
    {
        using var document = JsonDocument.Parse(json);
        return AtlasRegion.Read(document.RootElement, out error);
    }

    [Fact]
    public void A_region_is_read_with_its_margins_expand_density_and_tile()
    {
        var region = Read("""{ "file": "ui/atlas.png", "region": [10, 20, 64, 48], "margin": [8, 6, 12, 14], "expand": [0, 1, 4, 6], "density": 2, "tile": true }""", out var error);
        error.ShouldBeNull();
        region.ShouldNotBeNull();
        (region!.X, region.Y, region.Width, region.Height).ShouldBe((10, 20, 64, 48));
        (region.MarginLeft, region.MarginTop, region.MarginRight, region.MarginBottom).ShouldBe((8, 6, 12, 14));
        (region.ExpandLeft, region.ExpandTop, region.ExpandRight, region.ExpandBottom).ShouldBe((0, 1, 4, 6));
        (region.Density, region.Tile, region.IsNinePatch).ShouldBe((2, true, true));
        (region.WidthDp, region.HeightDp).ShouldBe((32, 24));
        region.FitsIn(74, 68).ShouldBeTrue();
        region.FitsIn(73, 68).ShouldBeFalse();
    }

    [Fact]
    public void An_entry_without_a_region_has_none_and_the_defaults_are_a_plain_sprite()
    {
        Read("""{ "file": "icons/a.png" }""", out var error).ShouldBeNull();
        error.ShouldBeNull();
        var sprite = Read("""{ "file": "ui/atlas.png", "region": [0, 0, 48, 48] }""", out _)!;
        (sprite.IsNinePatch, sprite.Tile, sprite.Density).ShouldBe((false, false, 1));
        ThemeManifest.TryParse("t", """{ "ui.x": { "file": "a.png", "region": [1, 2, 3, 4] }, "model.y": { "file": "y.glb" } }""", out var manifest, out _).ShouldBeTrue();
        manifest!.TryGet("ui.x", out var x).ShouldBeTrue();
        x.Region!.Width.ShouldBe(3);
        manifest.TryGet("model.y", out var y).ShouldBeTrue();
        y.Region.ShouldBeNull();
    }

    [Theory]
    [InlineData("""{ "region": [0, 0, 48] }""", "region")]
    [InlineData("""{ "region": [0, 0, 0, 48] }""", "region")]
    [InlineData("""{ "region": [0, -1, 48, 48] }""", "region")]
    [InlineData("""{ "region": [0, 0, 48.5, 48] }""", "region")]
    [InlineData("""{ "region": "0 0 48 48" }""", "region")]
    [InlineData("""{ "region": [0, 0, 48, 48], "margin": [1, 2, 3] }""", "margin")]
    [InlineData("""{ "region": [0, 0, 48, 48], "expand": [1, 2, 3, -4] }""", "expand")]
    [InlineData("""{ "region": [0, 0, 48, 48], "density": 0 }""", "density")]
    [InlineData("""{ "region": [0, 0, 48, 48], "tile": "yes" }""", "tile")]
    public void A_malformed_region_gives_none_and_says_which_field(string json, string field)
    {
        Read(json, out var error).ShouldBeNull();
        error.ShouldNotBeNull();
        error!.ShouldContain("'" + field + "'");
    }
}
