using Game.Content.Registry;
using Game.Tests.World;
using Game.ThemeGen;

namespace Game.Tests.Client;

/// <summary>
/// T-1102 (D-1068 C6 option B): a promotion's job emblem sits on the senior crest, the job crest with a brass top band and a small star, and every other job's on
/// the plain crest. A promotion is a job two or more steps from a starting job in the <c>parent_job_id</c> chain, so the first jobs (whose parent is the
/// starting job) keep the plain crest. No promotion is in the content yet (T-1077 to T-1080 add them), so these tests add a test-only one,
/// <c>job.test_promotion</c> under <c>job.warden</c>, to a scratch copy of the content and of the drawings; the real content and pages are never changed.
/// </summary>
public sealed class SeniorCrestTests : IDisposable
{
    private const string PromotionId = "job.test_promotion";
    private const string PromotionKey = "icon.job.test_promotion";
    private const string FirstJobId = "job.warden";
    private const string FirstJobKey = "icon.job.warden";
    private const string StartingJobId = "job.wanderer";
    private const string PromotionColour = "#1f4f7a";

    /// <summary>A pixel inside the brass band, left of the star, and the middle of the star (the template's coordinates).</summary>
    private static readonly (int X, int Y) Band = (28, 15), Star = (48, 16);

    private static readonly string Repo = TestGrids.RepoRoot();
    private static readonly string Sources = Path.Combine(Repo, IconPack.SourceFolder);

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "t1102_" + Guid.NewGuid().ToString("N"));
    private string ContentDir => Path.Combine(_temp, "content");
    private string IconDir => Path.Combine(_temp, "icons");

    public SeniorCrestTests()
    {
        Copy(Path.Combine(Repo, "content"), ContentDir);
        Copy(Sources, IconDir);
        File.WriteAllText(Path.Combine(ContentDir, "jobs", "test_promotion.yaml"), $"""
            id: {PromotionId}
            name: Test Promotion
            role: tank
            parent_job_id: {FirstJobId}
            job_exp_table_id: exp.job
            weapon_types: [unarmed]
            model_asset_key: model.char.warden
            icon_asset_key: {PromotionKey}
            look:
              cloth_color: "{PromotionColour}"
            """);
        // The promotion's object: any job drawing does; the crest is what is tested.
        File.Copy(Path.Combine(IconDir, "job", "warden.svg"), Path.Combine(IconDir, "job", "test_promotion.svg"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_temp)) Directory.Delete(_temp, recursive: true);
    }

    private ContentDatabase Content() => IconPack.LoadContent(ContentDir);

    private byte[] Draw(string key, ContentDatabase content, string? iconDir = null)
    {
        var dir = iconDir ?? IconDir;
        var canvas = IconPack.Draw(key, IconPack.Drawings(dir)[key], content, dir, IconPack.LoadTints(dir));
        var rgba = new byte[IconPack.Canvas * IconPack.Canvas * 4];
        canvas.CopyTo(rgba, IconPack.Canvas, 0, 0);
        return rgba;
    }

    private static string At(byte[] rgba, (int X, int Y) p)
    {
        var i = (p.Y * IconPack.Canvas + p.X) * 4;
        rgba[i + 3].ShouldBe((byte)255, $"pixel {p} is opaque");
        return $"#{rgba[i]:x2}{rgba[i + 1]:x2}{rgba[i + 2]:x2}";
    }

    private string PaletteColour(string name) => IconPack.LoadPalette(IconDir)[name];

    [Fact]
    public void A_job_is_a_promotion_two_steps_from_a_starting_job()
    {
        var content = Content();
        IconPack.Depth(content.Jobs.Get(StartingJobId), content).ShouldBe(0);
        IconPack.Depth(content.Jobs.Get(FirstJobId), content).ShouldBe(1);
        IconPack.Depth(content.Jobs.Get(PromotionId), content).ShouldBe(IconPack.PromotionDepth);
    }

    [Fact]
    public void A_promotion_sits_on_the_senior_crest_and_a_first_or_starting_job_on_the_plain_one()
    {
        var content = Content();
        var fields = IconPack.LoadFields(IconDir);
        IconPack.PlateOf(PromotionKey, content, "test", fields).Template.ShouldBe("job_senior");
        IconPack.PlateOf(FirstJobKey, content, "test", fields).Template.ShouldBe("job");
        IconPack.PlateOf(content.Jobs.Get(StartingJobId).IconAssetKey!, content, "test", fields).Template.ShouldBe("job");
    }

    [Fact]
    public void The_senior_crest_has_the_brass_band_and_star_of_the_palette_and_the_plain_crest_has_neither()
    {
        var content = Content();
        var senior = Draw(PromotionKey, content);
        At(senior, Band).ShouldBe(PaletteColour("brass"));
        At(senior, Star).ShouldBe(PaletteColour("brass_light"));

        var plain = Draw(FirstJobKey, content);
        At(plain, Band).ShouldNotBe(PaletteColour("brass"), "the plain crest has no band");
        At(plain, Star).ShouldNotBe(PaletteColour("brass_light"), "nor a star");
        plain.AsSpan().SequenceEqual(Draw(PromotionKey, content)).ShouldBeFalse();
    }

    [Fact]
    public void The_crest_colours_come_from_the_icon_palette_not_the_code()
    {
        File.WriteAllText(Path.Combine(IconDir, "palette.json"), """{ "brass": "#123456", "brass_light": "#abcdef" }""");
        var senior = Draw(PromotionKey, Content());
        At(senior, Band).ShouldBe("#123456");
        At(senior, Star).ShouldBe("#abcdef");
    }

    [Fact]
    public void A_template_colour_missing_from_the_palette_fails_by_name()
    {
        File.WriteAllText(Path.Combine(IconDir, "palette.json"), """{ "brass": "#d4a23a" }""");
        var failure = Should.Throw<InvalidOperationException>(() => Draw(PromotionKey, Content()));
        failure.Message.ShouldContain("{palette.brass_light}");
    }

    [Fact]
    public void A_new_promotion_is_packed_on_the_senior_crest_with_nothing_but_its_drawing_and_the_pages_are_deterministic()
    {
        var a = IconPack.Generate(ContentDir, IconDir);
        a.Entries.ShouldContainKey(PromotionKey);
        a.Missing.ShouldBeEmpty();
        var b = IconPack.Generate(ContentDir, IconDir);
        b.Files.Keys.ShouldBe(a.Files.Keys);
        foreach (var key in a.Files.Keys) b.Files[key].AsSpan().SequenceEqual(a.Files[key]).ShouldBeTrue(key);
        Draw(PromotionKey, Content()).AsSpan().SequenceEqual(Draw(PromotionKey, Content())).ShouldBeTrue("one emblem, drawn twice");
    }

    [Fact]
    public void The_first_jobs_emblems_are_the_same_pixels_with_and_without_a_promotion_in_the_content()
    {
        // The real content has no promotion, so its pages are unchanged by the senior crest (themegen --check stays up to date); a promotion added later
        // changes only its own emblem.
        var real = IconPack.LoadContent(Path.Combine(Repo, "content"));
        real.Jobs.All.ShouldAllBe(j => IconPack.Depth(j, real) < IconPack.PromotionDepth, "no promotion in the content until T-1077 to T-1080");
        Draw(FirstJobKey, Content()).AsSpan().SequenceEqual(Draw(FirstJobKey, real, Sources)).ShouldBeTrue();
    }

    private static void Copy(string from, string to)
    {
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }
}
