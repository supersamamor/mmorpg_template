using Game.Content.Loading;
using Game.Content.Registry;
using Game.Shared.Definitions;

namespace Game.Tests.Content;

public class ContentLoaderTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Game.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Game.sln not found above " + AppContext.BaseDirectory);
    }

    private static string ContentRoot => Path.Combine(RepoRoot(), "content");

    /// <summary>Copies /content to a temp dir and overlays Fixtures/bad/&lt;case&gt; on top, so each case adds only its broken file(s).</summary>
    private static LoadResult LoadWithFixture(string fixture)
    {
        var temp = Path.Combine(Path.GetTempPath(), "content_" + Guid.NewGuid().ToString("N"));
        try
        {
            Copy(ContentRoot, temp);
            Copy(Path.Combine(RepoRoot(), "tests", "Game.Tests", "Fixtures", "bad", fixture), temp);
            return ContentLoader.Load(temp);
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        }
    }

    private static void Copy(string from, string to)
    {
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    [Fact]
    public void Sample_content_loads_without_errors()
    {
        var result = ContentLoader.Load(ContentRoot);

        result.Errors.ShouldBeEmpty(string.Join("\n", result.Errors));
        result.Success.ShouldBeTrue();
        var db = result.Database!;
        db.Jobs.Count.ShouldBe(14);
        db.Skills.Count.ShouldBe(134);   // T-1069: the station's twenty monster skills; T-1065: the rooftop's fourteen monster skills;   // T-1018: the 26 skills of the boss roster; T-1019: the duo bond's revive; T-1022: Asset Appraisal; T-1024: Plaza Stall
        db.Items.Count.ShouldBe(119);    // T-1071: the two gear tiers' 35 pieces and the station's five materials;   // T-1065: five materials;    // T-1041: one piece for each of the four slots that had none (glasses, mask, blanket, slippers); T-1018: ten trophies   // T-1015: the Tipid Meal, the Sweldo IOU and the Sweldo Envelope; T-1017: the Company ID and the thermos's three
        db.Monsters.Count.ShouldBe(52);  // T-1069: the station's eleven; T-1065: the rooftop's eleven; // T-1018: nine bosses, the Christmas Inaanak and three that are only summoned
        db.Statuses.Count.ShouldBe(91);  // T-1069: thirteen of the station's monsters; T-1065: thirteen of the rooftop's monsters; // T-1026: Gardening Leave, the guild war's respawn protection   // T-1023: Burnout   // T-1019: Tandem, the duo bond's shared-EXP status; T-1018: twelve of the bosses'   // T-1017: Cleared Inspection and Visitor
        db.Quests.Count.ShouldBe(33);   // T-1076: the Software Developer's Bug Bash;   // T-1071: Kuya Rodel's eight requisitions;   // T-1015: three raket bounties; T-1016: the DTR's four daily quests; T-1019: its fifth, the Duo Check-In; T-1020: its sixth, the Dungeon Run
        db.Npcs.Count.ShouldBe(22);     // T-1016: the timekeeper; T-1017: the four guards
        db.Dialogue.Count.ShouldBe(22);  // T-1017: one for each guard
        db.Shops.Count.ShouldBe(4);      // T-1071: the Procurement Catalogue;   // T-1017: the night watchman's thermos
        db.Schedules.Count.ShouldBe(5);   // T-1026: the Takeover Bid
        db.LiveEvents.Count.ShouldBe(3);   // T-1018: the Pamasko Rush   // T-1015
        db.Tracks.Count.ShouldBe(1);       // T-1016
        db.RiskModes.Count.ShouldBe(1);    // T-1023: Overtime
        db.Wars.Count.ShouldBe(1);         // T-1026: Hostile Takeover
        db.Drops.Count.ShouldBe(53);     // T-1069: one per station monster and drop.tier5_supplies; T-1065: one per rooftop monster and drop.tier4_supplies;    // T-1018: one per boss and the inaanak's
        db.Maps.Count.ShouldBe(10);      // T-1069: Sinag Central Station; T-1065: the rooftop;      // T-1026: the Boardroom Floor, the guild war's map   // T-1020: the two party dungeons; T-1021: the duo trial
        db.ExpTables.Count.ShouldBe(3);
        db.Refine.MaxLevel.ShouldBe(db.Refine.Levels.Count);
        db.Refine.Levels.ShouldNotBeEmpty();
    }

    [Fact]
    public void Multi_document_exp_tables_load_as_separate_defs()
    {
        var db = ContentLoader.Load(ContentRoot).Database!;

        db.ExpTables.Get("exp.base").Exp.Count.ShouldBe(98);
        db.ExpTables.Get("exp.job").Exp.Count.ShouldBe(49);
    }

    [Fact]
    public void Polymorphic_effects_bind_to_concrete_records_and_singletons_load()
    {
        var db = ContentLoader.Load(ContentRoot).Database!;

        var twin = db.Skills.Get("skill.twin_strike");
        var damage = twin.Effects[0].ShouldBeOfType<DamageEffect>();
        damage.Hits.ShouldBe(2);
        twin.MaxLevel.ShouldBe(5);
        twin.WeaponTypes.ShouldBe(new[] { "dagger", "sword_1h", "axe" });
        db.Quests.All.SelectMany(q => q.Steps).SelectMany(s => s.Objectives).ShouldNotBeEmpty();
        db.Quests.All.SelectMany(q => q.Rewards).ShouldNotBeEmpty();
        db.Formulas.PhysicalDamage.ShouldNotBeNullOrWhiteSpace();
        db.Elements.Multipliers.ShouldNotBeEmpty();
        db.SourceOf("skill.twin_strike")!.Value.File.ShouldBe("skills/twin_strike.yaml");
    }

    [Fact]
    public void Registry_Get_throws_helpfully_and_TryGet_does_not()
    {
        var skills = ContentLoader.Load(ContentRoot).Database!.Skills;

        skills.TryGet("skill.twin_strike", out var found).ShouldBeTrue();
        found.Id.ShouldBe("skill.twin_strike");
        skills.TryGet("skill.nope", out _).ShouldBeFalse();
        var ex = Should.Throw<KeyNotFoundException>(() => skills.Get("skill.twin_strik"));
        ex.Message.ShouldContain("skill.twin_strik");
        ex.Message.ShouldContain("SkillDef");
        skills.All.Select(s => s.Id).ShouldBe(skills.All.Select(s => s.Id).OrderBy(i => i, StringComparer.Ordinal));
    }

    [Fact]
    public void Registry_rejects_duplicates_at_construction()
    {
        var a = new SkillDef { Id = "skill.a" };
        Should.Throw<ArgumentException>(() => new Registry<SkillDef>(new[] { a, a }));
    }

    [Fact]
    public void Missing_root_is_an_error()
    {
        var result = ContentLoader.Load(Path.Combine(Path.GetTempPath(), "no_such_content_root_" + Guid.NewGuid().ToString("N")));

        result.Database.ShouldBeNull();
        result.Errors.Single().Code.ShouldBe(ContentErrorCodes.RootMissing);
    }

    [Fact]
    public void Unknown_key_reports_file_line_column_and_path()
    {
        var result = LoadWithFixture("unknown_key");

        result.Database.ShouldBeNull();
        var e = result.Errors.Single();
        e.File.ShouldBe("skills/typo.yaml");
        e.Line.ShouldBe(8);
        e.Column.ShouldBeGreaterThan(0);
        e.Code.ShouldBe(ContentErrorCodes.UnknownKey);
        e.Path.ShouldBe("effects[0].mutliplier");
        e.Message.ShouldContain("mutliplier");
    }

    [Fact]
    public void Wrong_prefix_is_an_error()
    {
        var e = LoadWithFixture("wrong_prefix").Errors.Single();

        e.File.ShouldBe("items/wrong_prefix.yaml");
        e.Line.ShouldBe(1);
        e.Code.ShouldBe(ContentErrorCodes.IdWrongPrefix);
        e.Message.ShouldContain("item.");
    }

    [Fact]
    public void Duplicate_id_across_files_names_the_first_definition()
    {
        var e = LoadWithFixture("duplicate_id").Errors.Single();

        e.File.ShouldBe("items/antidote_again.yaml");
        e.Code.ShouldBe(ContentErrorCodes.IdDuplicate);
        e.Message.ShouldContain("items/antidote.yaml");
    }

    [Fact]
    public void Duplicate_id_inside_a_multi_document_file_points_at_the_second_document()
    {
        var e = LoadWithFixture("multi_doc_dup").Errors.Single();

        e.File.ShouldBe("items/twice.yaml");
        e.Line.ShouldBe(5);
        e.Code.ShouldBe(ContentErrorCodes.IdDuplicate);
    }

    [Fact]
    public void Unknown_effect_type_reports_the_effect_position()
    {
        var e = LoadWithFixture("unknown_effect_type").Errors.Single();

        e.File.ShouldBe("skills/bad_type.yaml");
        e.Line.ShouldBe(6);
        e.Path.ShouldBe("effects[1]");
        e.Code.ShouldBe(ContentErrorCodes.UnknownType);
        e.Message.ShouldContain("explode");
    }

    [Fact]
    public void Missing_effect_type_reports_the_effect_position()
    {
        var e = LoadWithFixture("missing_effect_type").Errors.Single();

        e.File.ShouldBe("skills/no_type.yaml");
        e.Line.ShouldBe(4);
        e.Path.ShouldBe("effects[0]");
        e.Code.ShouldBe(ContentErrorCodes.MissingType);
    }

    [Fact]
    public void Wrong_value_type_reports_line_and_path()
    {
        var e = LoadWithFixture("invalid_value").Errors.Single();

        e.File.ShouldBe("skills/bad_value.yaml");
        e.Line.ShouldBe(3);
        e.Path.ShouldBe("max_level");
        e.Code.ShouldBe(ContentErrorCodes.InvalidValue);
    }

    [Fact]
    public void Yaml_syntax_error_reports_position()
    {
        var e = LoadWithFixture("yaml_syntax").Errors.Single();

        e.File.ShouldBe("items/broken.yaml");
        e.Code.ShouldBe(ContentErrorCodes.YamlSyntax);
        e.Line.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void All_errors_are_collected_not_just_the_first()
    {
        var errors = LoadWithFixture("many_errors").Errors;

        errors.Select(e => (e.File, e.Code)).ShouldBe(new[]
        {
            ("items/b_wrong_prefix.yaml", ContentErrorCodes.IdWrongPrefix),
            ("skills/a_unknown_key.yaml", ContentErrorCodes.UnknownKey),
        });
        errors[1].Line.ShouldBe(3);
    }

    [Fact]
    public void Yaml_outside_the_layout_is_an_error()
    {
        var e = LoadWithFixture("unexpected_file").Errors.Single();

        e.File.ShouldBe("misc/stray.yaml");
        e.Code.ShouldBe(ContentErrorCodes.FileUnexpected);
    }
}
