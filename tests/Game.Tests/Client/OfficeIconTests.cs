using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml.Linq;
using Game.Client.Core.Theme;
using Game.Shared.Definitions;
using Game.Tests.World;
using Game.ThemeGen;

namespace Game.Tests.Client;

/// <summary>
/// The game's icons (T-1061, design D-1047 style A): SVG drawings in <c>tools/themegen/icons/</c> packed by <see cref="IconPack"/> into atlas pages of
/// <c>themes/office</c>. The icons are drawn in batches the owner approves one at a time; <see cref="FinishedCategories"/> names the batches that are done, and
/// every icon key of those must have its own picture in <c>office</c>. Keys of the other categories still come from <c>default</c>'s placeholders, and no key
/// of the content may be without a picture anywhere in the chain.
/// </summary>
public class OfficeIconTests
{
    /// <summary>
    /// The icon categories whose batch is drawn: batch 1 the items and equipment, batch 2 the skills, batch 3 the statuses, batch 4 the jobs, guild emblems and
    /// outfits. All four are done, so no key of the content comes from <c>default</c> any more.
    /// </summary>
    private static readonly string[] FinishedCategories = { "item", "skill", "status", "job", "emblem", "outfit" };

    /// <summary>
    /// The icon pages' budget on disk. Measured: 385 KB for the 74 icons of batch 1 (5.2 KB an icon, the generator's own deflate); the whole set of 223 on
    /// three pages is 921 KB (475, 379 and 68 KB). 1.5 MB leaves room for a few more and fails a page written without compression.
    /// </summary>
    private const long IconBudgetBytes = 1536 * 1024;

    private static readonly string Repo = TestGrids.RepoRoot();
    private static readonly string Themes = Path.Combine(Repo, "themes");
    private static readonly string Office = Path.Combine(Themes, UiPack.Theme);
    private static readonly string Sources = Path.Combine(Repo, IconPack.SourceFolder);
    private static readonly Lazy<Game.Content.Registry.ContentDatabase> Content = new(() => IconPack.LoadContent(Path.Combine(Repo, "content")));
    private static readonly Lazy<IconPack.Result> Packed = new(() => IconPack.Generate(Path.Combine(Repo, "content"), Sources));

    private static ThemeManifest Manifest(string theme)
    {
        ThemeManifest.TryParse(theme, File.ReadAllText(Path.Combine(Themes, theme, "asset-manifest.json")), out var manifest, out var error).ShouldBeTrue(error);
        return manifest!;
    }

    private static string Disk(string project) => Path.Combine(Themes, project["themes/".Length..].Replace('/', Path.DirectorySeparatorChar));

    private static List<string> IconKeys(ThemeManifest manifest) => manifest.Keys.Where(k => k.StartsWith(IconPack.KeyPrefix, StringComparison.Ordinal)).ToList();

    // ---- every key has a picture ----

    [Fact]
    public void Every_icon_key_of_a_finished_batch_resolves_in_office_to_its_own_piece_of_an_icon_page()
    {
        var warnings = new List<string>();
        var catalog = new ThemeCatalog(new[] { Manifest(UiPack.Theme), Manifest("default") }, path => File.Exists(Disk(path)), warnings.Add);
        var keys = IconPack.IconKeys(Content.Value).Where(k => FinishedCategories.Contains(IconPack.Category(k))).OrderBy(k => k, StringComparer.Ordinal).ToList();
        keys.Count.ShouldBe(268, "the four batches: 74 items, 64 skills, 64 statuses, 14 jobs, 4 emblems, 3 outfits (D-1047's production list), T-1065's five materials and T-1071's forty items");
        var missing = new List<string>();
        foreach (var key in keys)
        {
            if (!catalog.TryFind(key, out var path, out var asset) || !path.StartsWith("themes/office/" + IconPack.Folder + "/", StringComparison.Ordinal) || asset.Region is null)
            {
                missing.Add(key);
                continue;
            }
            (asset.Region.Width, asset.Region.Height).ShouldBe((IconPack.Canvas, IconPack.Canvas), key);
        }
        missing.ShouldBeEmpty($"these keys of a finished batch have no drawing in {IconPack.SourceFolder}: {string.Join(", ", missing)}");
        warnings.ShouldBeEmpty();
    }

    [Fact]
    public void Every_icon_key_of_the_content_has_a_picture_in_the_chain_and_the_unfinished_batches_still_use_default()
    {
        var warnings = new List<string>();
        var catalog = new ThemeCatalog(new[] { Manifest(UiPack.Theme), Manifest("default") }, path => File.Exists(Disk(path)), warnings.Add);
        var keys = IconPack.IconKeys(Content.Value);
        keys.Count.ShouldBe(268, "the production list of D-1047: 74 items, 64 skills, 64 statuses, 14 jobs, 4 emblems, 3 outfits; T-1065: five materials more; T-1071: forty items more");
        foreach (var key in keys)
        {
            catalog.TryFind(key, out var path, out _).ShouldBeTrue($"{key} has no picture in office or default");
            if (!FinishedCategories.Contains(IconPack.Category(key))) path.ShouldStartWith("themes/default/", customMessage: $"{key}: a drawing of an unfinished batch is in office; add its category to FinishedCategories when the batch is done");
        }
        warnings.ShouldBeEmpty();
        // The generator's report says the same: what is missing is exactly the unfinished categories.
        Packed.Value.Missing.Select(IconPack.Category).Distinct().ShouldAllBe(c => !FinishedCategories.Contains(c));
        Packed.Value.Missing.Count.ShouldBe(keys.Count(k => !FinishedCategories.Contains(IconPack.Category(k))));
    }

    [Fact]
    public void The_manifest_has_an_icon_entry_for_every_drawing_and_for_nothing_else()
    {
        IconKeys(Manifest(UiPack.Theme)).OrderBy(k => k, StringComparer.Ordinal).ShouldBe(IconPack.Drawings(Sources).Keys.ToList());
    }

    [Fact]
    public void A_drawing_that_no_content_uses_fails_the_generator()
    {
        var temp = Path.Combine(Path.GetTempPath(), "icons-" + Guid.NewGuid().ToString("N"));
        try
        {
            CopyDirectory(Path.Combine(Sources, "templates"), Path.Combine(temp, "templates"));
            File.Copy(Path.Combine(Sources, "tints.json"), Path.Combine(temp, "tints.json"));
            Directory.CreateDirectory(Path.Combine(temp, "item"));
            File.WriteAllText(Path.Combine(temp, "item", "not_in_the_content.svg"), """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 96 96" data-tint="food"><circle cx="48" cy="48" r="20" fill="#f7bb30"/></svg>""");
            var failure = Should.Throw<InvalidOperationException>(() => IconPack.Generate(Path.Combine(Repo, "content"), temp));
            failure.Message.ShouldContain("icon.item.not_in_the_content");
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
        }
    }

    // ---- the pages ----

    [Fact]
    public void The_icons_are_96_pixel_cells_on_at_most_1024_square_pages_and_the_pages_are_as_few_as_the_icons_need()
    {
        var manifest = Manifest(UiPack.Theme);
        var keys = IconKeys(manifest);
        var pages = keys.Select(k => { manifest.TryGet(k, out var a); return a.File!; }).Distinct().OrderBy(f => f, StringComparer.Ordinal).ToList();
        var expected = (keys.Count + IconPack.PerPage - 1) / IconPack.PerPage;
        pages.Count.ShouldBe(expected, $"{keys.Count} icons at {IconPack.PerPage} a page");
        pages.ShouldBe(Enumerable.Range(0, expected).Select(IconPack.PageFile).ToList());
        var pagesOnDisk = Directory.EnumerateFiles(Path.Combine(Office, IconPack.Folder)).Where(f => !f.EndsWith(".import", StringComparison.Ordinal)).ToList();
        pagesOnDisk.Count.ShouldBe(expected, "no page that no entry uses");
        foreach (var page in pages)
        {
            var (width, height, _) = Png(Path.Combine(Office, page));
            width.ShouldBe(IconPack.PageSize);
            height.ShouldBeInRange(64, IconPack.PageSize);
            (height & (height - 1)).ShouldBe(0, "a power of two");
            ((long)width * height * 4).ShouldBeLessThanOrEqualTo(4L * 1024 * 1024, "at most 4 MB in memory uncompressed (ARCHITECTURE §9)");
            var regions = keys.Select(k => { manifest.TryGet(k, out var a); return (Key: k, File: a.File!, R: a.Region!); }).Where(e => e.File == page).ToList();
            foreach (var (key, _, r) in regions)
            {
                r.FitsIn(width, height).ShouldBeTrue(key);
                ((r.X - IconPack.Margin) % IconPack.Pitch, (r.Y - IconPack.Margin) % IconPack.Pitch).ShouldBe((0, 0), $"{key} is on the page's grid");
                r.IsNinePatch.ShouldBeFalse(key);
            }
            regions.Select(e => (e.R.X, e.R.Y)).Distinct().Count().ShouldBe(regions.Count, "two icons in one cell");
        }
    }

    [Fact]
    public void The_icon_pages_are_inside_their_own_size_budget()
    {
        var total = Directory.EnumerateFiles(Path.Combine(Office, IconPack.Folder)).Where(f => !f.EndsWith(".import", StringComparison.Ordinal)).Sum(f => new FileInfo(f).Length);
        total.ShouldBeLessThan(IconBudgetBytes, $"themes/office/{IconPack.Folder} is {total / 1024} KB; its budget is {IconBudgetBytes / 1024} KB (docs/THEMES.md §6.4)");
    }

    [Fact]
    public void No_two_icons_are_the_same_picture()
    {
        var manifest = Manifest(UiPack.Theme);
        var images = new Dictionary<string, (int Width, int Height, byte[] Rgba)>(StringComparer.Ordinal);
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in IconKeys(manifest))
        {
            manifest.TryGet(key, out var asset);
            var file = asset.File!;
            if (!images.TryGetValue(file, out var image)) images[file] = image = Png(Path.Combine(Office, file));
            var hash = Convert.ToHexString(SHA256.HashData(Crop(image, asset.Region!)));
            seen.TryGetValue(hash, out var twin).ShouldBeFalse($"{key} is the same picture as {twin}");
            seen[hash] = key;
        }
        seen.Count.ShouldBeGreaterThan(0);
    }

    // ---- the grammar's silhouettes come from the content ----

    [Fact]
    public void Each_item_sits_on_the_plate_of_its_kind_and_equipment_shows_its_slot_corner()
    {
        var manifest = Manifest(UiPack.Theme);
        var images = new Dictionary<string, (int Width, int Height, byte[] Rgba)>(StringComparer.Ordinal);
        (byte R, byte G, byte B, byte A) Pixel(string key, int x, int y)
        {
            manifest.TryGet(key, out var asset).ShouldBeTrue(key);
            var file = asset.File!;
            if (!images.TryGetValue(file, out var image)) images[file] = image = Png(Path.Combine(Office, file));
            var i = ((asset.Region!.Y + y) * image.Width + asset.Region.X + x) * 4;
            return (image.Rgba[i], image.Rgba[i + 1], image.Rgba[i + 2], image.Rgba[i + 3]);
        }
        var plum = (0x4a, 0x3a, 0x5c, 0xff);
        var kinds = new HashSet<ItemKind>();
        foreach (var item in Content.Value.Items.All.Where(i => i.IconAssetKey is not null))
        {
            var key = item.IconAssetKey!;
            kinds.Add(item.Kind);
            // A card has no plate (its silhouette is the card); every other item stands on a plate that reaches the left edge's middle.
            Pixel(key, 8, 48).A.ShouldBe(item.Kind == ItemKind.Card ? (byte)0 : (byte)255, $"{key} ({item.Kind})");
            // Equipment: the dark slot corner (clear of the object and of the slot mark) and the keyline. Any other item: its plate's pale tint there, below
            // the safe area where no object reaches.
            if (item.Kind == ItemKind.Equip)
            {
                var corner = Pixel(key, 58, 85);
                ((int)corner.R, (int)corner.G, (int)corner.B, (int)corner.A).ShouldBe(plum, $"{key}: the slot corner at (58, 85)");
            }
            var edge = Pixel(key, 75, 87);
            ((int)edge.R, (int)edge.G, (int)edge.B, (int)edge.A).Equals(plum).ShouldBe(item.Kind == ItemKind.Equip, $"{key} ({item.Kind}): the keyline at (75, 87)");
            // A quest item: the red bookmark over the plate's top left corner.
            var mark = Pixel(key, 21, 9);
            ((int)mark.R, (int)mark.G, (int)mark.B).Equals((0xc2, 0x28, 0x3a)).ShouldBe(item.Kind == ItemKind.Quest, $"{key} ({item.Kind}): the bookmark at (21, 9)");
        }
        kinds.ShouldBe(new[] { ItemKind.Consumable, ItemKind.Material, ItemKind.Equip, ItemKind.Card, ItemKind.Quest }, ignoreOrder: true, "batch 1 covers every kind the content has");
    }

    [Fact]
    public void Every_equipment_slot_has_a_mark_and_the_two_accessory_slots_share_one()
    {
        foreach (var slot in typeof(Game.Shared.Vocabulary.EquipSlots).GetFields().Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!))
        {
            IconPack.SlotMarks.ContainsKey(slot).ShouldBeTrue(slot);
            File.Exists(Path.Combine(Sources, "templates", "mark." + IconPack.SlotMarks[slot] + ".svg")).ShouldBeTrue(slot);
        }
        IconPack.SlotMarks.Values.Distinct().Count().ShouldBe(9, "nine marks for ten slots (D-1047 grammar §5)");
    }

    [Fact]
    public void The_drawings_use_the_palette_rules_of_the_grammar()
    {
        // Never black, never white (ADR-006, D-1047 §2): the darkest colour is plum or ink, the lightest cream. No text element: no words in a picture.
        foreach (var file in Directory.EnumerateFiles(Sources, "*.svg", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file).ToLowerInvariant();
            foreach (var banned in new[] { "\"#000\"", "\"#000000\"", "\"#fff\"", "\"#ffffff\"", "<text", "<image", "href=" })
                text.ShouldNotContain(banned, customMessage: Path.GetRelativePath(Sources, file));
            var root = XElement.Parse(File.ReadAllText(file));
            root.Name.LocalName.ShouldBe("svg");
            ((string?)root.Attribute("viewBox")).ShouldBe("0 0 96 96", Path.GetRelativePath(Sources, file));
        }
    }

    [Fact]
    public void Skills_statuses_and_jobs_sit_on_the_plate_the_content_gives_them()
    {
        var manifest = Manifest(UiPack.Theme);
        var images = new Dictionary<string, (int Width, int Height, byte[] Rgba)>(StringComparer.Ordinal);
        string Hex(string key, int x, int y)
        {
            manifest.TryGet(key, out var asset).ShouldBeTrue(key);
            var file = asset.File!;
            if (!images.TryGetValue(file, out var image)) images[file] = image = Png(Path.Combine(Office, file));
            var i = ((asset.Region!.Y + y) * image.Width + asset.Region.X + x) * 4;
            image.Rgba[i + 3].ShouldBe((byte)255, $"{key} at ({x}, {y})");
            return $"#{image.Rgba[i]:x2}{image.Rgba[i + 1]:x2}{image.Rgba[i + 2]:x2}";
        }
        var content = Content.Value;
        var fields = IconPack.LoadFields(Sources);
        foreach (var skill in content.Skills.All.Where(s => s.IconAssetKey is not null))
        {
            // The field is the colour of the job that teaches the skill (its look's cloth colour); a skill no job teaches takes fields.json's colour.
            var job = content.Jobs.All.OrderBy(j => j.Id, StringComparer.Ordinal).FirstOrDefault(j => j.Skills.Any(s => s.SkillId == skill.Id));
            var field = (job?.Look.ClothColor ?? fields["no_job"]).ToLowerInvariant();
            IconPack.PlateOf(skill.IconAssetKey!, content, "test", fields).ShouldBe(new IconPack.Plate(skill.Passive ? "skill_passive" : "skill_active", Field: job?.Look.ClothColor ?? fields["no_job"]));
            // An active skill is a disc in the field colour, a passive skill a hexagon whose ring is: sampled at eight points just inside the outline, most of
            // which no picture covers.
            var radius = skill.Passive ? 34 : 39;
            var onField = Enumerable.Range(0, 8).Count(i =>
                Hex(skill.IconAssetKey!, (int)(48 + radius * Math.Cos(i * Math.PI / 4 + Math.PI / 8)), (int)(48 + radius * Math.Sin(i * Math.PI / 4 + Math.PI / 8))) == field);
            onField.ShouldBeGreaterThanOrEqualTo(5, skill.Id + ": the field colour of " + (job?.Id ?? "no job"));
        }
        foreach (var status in content.Statuses.All.Where(s => s.IconAssetKey is not null))
            Hex(status.IconAssetKey!, 12, 48).ShouldBe(status.Debuff ? "#4a3a5c" : "#e6f6ec", $"{status.Id}: the {(status.Debuff ? "debuff" : "buff")} frame's field");
        foreach (var job in content.Jobs.All)
            Hex(job.IconAssetKey!, 14, 40).ShouldBe(job.Look.ClothColor!.ToLowerInvariant(), job.Id + ": the crest in the job's colour");
        foreach (var emblem in content.Balance.Guild.Emblems) IconPack.PlateOf(emblem, content, "test", fields).Template.ShouldBe("emblem");
        foreach (var outfit in content.Outfits.All) IconPack.PlateOf(outfit.IconAssetKey, content, "test", fields).Template.ShouldBe("outfit");
    }

    [Fact]
    public void The_job_emblem_on_the_id_card_is_20_dp()
    {
        Game.Client.Core.Ui.Kit.UiSizes.JobEmblem.For(false).ShouldBe(20, "D-1047: a 20 px job emblem before the name on the HUD ID card");
        Game.Client.Core.Ui.Kit.UiSizes.JobEmblem.For(true).ShouldBeLessThanOrEqualTo(20);
    }

    // ---- reproducible ----

    [Fact]
    public void The_icon_pages_are_deterministic()
    {
        var a = IconPack.Generate(Path.Combine(Repo, "content"), Sources);
        var b = Packed.Value;
        a.Files.Keys.ShouldBe(b.Files.Keys);
        foreach (var key in a.Files.Keys) a.Files[key].AsSpan().SequenceEqual(b.Files[key]).ShouldBeTrue(key);
        a.Entries.Keys.ShouldBe(b.Entries.Keys);
    }

    [Theory]
    [InlineData(0f, 1f)]
    [InlineData(1f, 0f)]
    [InlineData(0f, -1f)]
    [InlineData(-1f, 0f)]
    [InlineData(1f, 1f)]
    [InlineData(-3f, 2f)]
    [InlineData(-0.2f, -7f)]
    [InlineData(5f, -0.01f)]
    [InlineData(0.26f, 1f)]
    [InlineData(1f, 0.27f)]
    public void The_portable_arc_tangent_agrees_with_the_runtimes(float y, float x)
    {
        // The arcs of the drawings use PortableMath (the same bits on every OS, T-1048); it must still be the arc tangent.
        PortableMath.Atan2(y, x).ShouldBe(MathF.Atan2(y, x), 1e-6f);
    }

    // ---- the painter ----

    private static (int Width, int Height, byte[] Rgba) Paint(string svg)
    {
        var canvas = new UiCanvas(IconPack.Canvas, IconPack.Canvas, 1);
        IconSvg.Draw(canvas, XElement.Parse(svg), "test.svg");
        var rgba = new byte[IconPack.Canvas * IconPack.Canvas * 4];
        canvas.CopyTo(rgba, IconPack.Canvas, 0, 0);
        return (IconPack.Canvas, IconPack.Canvas, rgba);
    }

    private static (byte R, byte G, byte B, byte A) At((int Width, int Height, byte[] Rgba) image, int x, int y)
    {
        var i = (y * image.Width + x) * 4;
        return (image.Rgba[i], image.Rgba[i + 1], image.Rgba[i + 2], image.Rgba[i + 3]);
    }

    [Fact]
    public void The_painter_fills_strokes_and_cuts_holes_by_the_even_odd_rule()
    {
        var image = Paint("""
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 96 96">
              <rect x="10" y="10" width="30" height="30" rx="4" fill="#f7bb30"/>
              <path d="M50 10h40v40h-40zM60 20v20h20v-20z" fill="#4a3a5c" fill-rule="evenodd"/>
              <path d="M10 70H80" fill="none" stroke="#3d5288" stroke-width="6"/>
              <g transform="translate(48 88) rotate(90)"><rect x="-2" y="-2" width="4" height="4" fill="#e2495b"/></g>
            </svg>
            """);
        At(image, 25, 25).ShouldBe(((byte)0xf7, (byte)0xbb, (byte)0x30, (byte)255));
        At(image, 5, 5).A.ShouldBe((byte)0);
        At(image, 52, 12).ShouldBe(((byte)0x4a, (byte)0x3a, (byte)0x5c, (byte)255));
        At(image, 70, 30).A.ShouldBe((byte)0, "the hole of the even-odd frame");
        At(image, 45, 70).ShouldBe(((byte)0x3d, (byte)0x52, (byte)0x88, (byte)255));
        At(image, 45, 75).A.ShouldBe((byte)0, "a 6 px line reaches 3 px from its middle");
        At(image, 48, 88).ShouldBe(((byte)0xe2, (byte)0x49, (byte)0x5b, (byte)255));
    }

    [Theory]
    [InlineData("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 96 96"><text x="10" y="10">12</text></svg>""", "<text>")]
    [InlineData("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 96 96"><rect width="10" height="10" style="fill:red"/></svg>""", "'style'")]
    [InlineData("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 96 96"><rect width="10" height="10" fill="red"/></svg>""", "colour")]
    [InlineData("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 48 48"><rect width="10" height="10" fill="#f7bb30"/></svg>""", "viewBox")]
    [InlineData("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 96 96"><path d="M10 10B4 4" fill="#f7bb30"/></svg>""", "'B'")]
    [InlineData("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 96 96"><g transform="skewX(10)"/></svg>""", "skewX")]
    public void The_painter_refuses_what_it_cannot_draw_and_names_the_file(string svg, string reason)
    {
        var failure = Should.Throw<InvalidOperationException>(() => Paint(svg));
        failure.Message.ShouldStartWith("test.svg: ");
        failure.Message.ShouldContain(reason);
    }

    // ---- helpers ----

    private static byte[] Crop((int Width, int Height, byte[] Rgba) image, AtlasRegion r)
    {
        var bytes = new byte[r.Width * r.Height * 4];
        for (var y = 0; y < r.Height; y++) Array.Copy(image.Rgba, ((r.Y + y) * image.Width + r.X) * 4, bytes, y * r.Width * 4, r.Width * 4);
        return bytes;
    }

    /// <summary>Reads an 8-bit RGBA PNG (the generator's kind) into its pixels, with the standard inflate and all five row filters.</summary>
    private static (int Width, int Height, byte[] Rgba) Png(string file)
    {
        var bytes = PackFiles.ReadAllBytes(file);
        int Int(int at) => (bytes[at] << 24) | (bytes[at + 1] << 16) | (bytes[at + 2] << 8) | bytes[at + 3];
        var (width, height) = (Int(16), Int(20));
        (bytes[24], bytes[25]).ShouldBe(((byte)8, (byte)6), "8-bit RGBA");
        using var data = new MemoryStream();
        for (var at = 8; at < bytes.Length;)
        {
            var length = Int(at);
            if (System.Text.Encoding.ASCII.GetString(bytes, at + 4, 4) == "IDAT") data.Write(bytes, at + 8, length);
            at += 12 + length;
        }
        data.Position = 0;
        using var inflate = new ZLibStream(data, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        inflate.CopyTo(raw);
        var filtered = raw.ToArray();
        var stride = width * 4;
        var rgba = new byte[stride * height];
        for (var y = 0; y < height; y++)
        {
            var filter = filtered[y * (stride + 1)];
            for (var x = 0; x < stride; x++)
            {
                int a = x >= 4 ? rgba[y * stride + x - 4] : 0, b = y > 0 ? rgba[(y - 1) * stride + x] : 0, c = x >= 4 && y > 0 ? rgba[(y - 1) * stride + x - 4] : 0;
                var p = a + b - c;
                var paeth = Math.Abs(p - a) <= Math.Abs(p - b) && Math.Abs(p - a) <= Math.Abs(p - c) ? a : Math.Abs(p - b) <= Math.Abs(p - c) ? b : c;
                var value = filtered[y * (stride + 1) + 1 + x];
                rgba[y * stride + x] = (byte)(filter switch { 0 => value, 1 => value + a, 2 => value + b, 3 => value + (a + b) / 2, 4 => value + paeth, _ => throw new InvalidDataException("filter " + filter) });
            }
        }
        return (width, height, rgba);
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
    }
}
