using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Skills;
using Game.Client.Core.Ui.Kit;

namespace Game.Tests.Client;

/// <summary>
/// The pure rules of the skill panel (T-1046, design D-1045 "Skill panel"): the tree's layout from the requirements, a node's state in tags and marks, the
/// "Now / Next" table from the bundle's per-level costs, the Learn button's state and words, and "Put on bar" without a drag.
/// </summary>
public class SkillPanelRulesTests
{
    private const string Own = "job.b";
    private const string Parent = "job.a";

    private static SkillRow Row(string job, string id, int level, int max, SkillState state, (string Skill, int Level)[]? requires = null, (string Skill, int Level)[]? missing = null) =>
        new(job, id, level, max, state, (missing ?? []).Select(m => new SkillNeed(m.Skill, m.Level)).ToList())
        {
            Requires = (requires ?? []).Select(r => new SkillNeed(r.Skill, r.Level)).ToList(),
        };

    /// <summary>The book's order: the parent job's rows first, then the own job's. s2 is a root; s3 needs s2; s4 is a root; s5 needs s4 (not met); s6 needs s3 and s2.</summary>
    private static List<SkillRow> Rows() =>
    [
        Row(Parent, "s0", 5, 5, SkillState.Maxed),
        Row(Parent, "s1", 1, 1, SkillState.Maxed),
        Row(Own, "s2", 5, 5, SkillState.Maxed),
        Row(Own, "s3", 3, 5, SkillState.Learnable, [("s2", 3)]),
        Row(Own, "s4", 2, 5, SkillState.Learnable),
        Row(Own, "s5", 0, 5, SkillState.Locked, [("s4", 3)], [("s4", 3)]),
        Row(Own, "s6", 0, 3, SkillState.Locked, [("s3", 5), ("s2", 5)], [("s3", 5)]),
    ];

    private static SkillTreeMetrics Metrics(double width = 700) => new(width, 200, 80, 20, 30, 24, 10);

    private static SkillTreeLayout Layout(double width = 700)
    {
        var layout = new SkillTreeLayout();
        layout.Compute(Rows(), Own, Metrics(width));
        return layout;
    }

    // ---- the tree ----

    [Fact]
    public void The_own_job_comes_first_and_each_parent_job_follows_under_its_own_heading()
    {
        var layout = Layout();
        layout.Sections.Select(s => (s.JobId, s.Own)).ShouldBe([(Own, true), (Parent, false)]);
        layout.Sections[1].Y.ShouldBeGreaterThan(layout.Sections[0].Y);
        // Every node of the own job lies above the parent's heading; every node of the parent below it.
        for (var i = 2; i < 7; i++) (layout.Nodes[i].Y + 80).ShouldBeLessThanOrEqualTo(layout.Sections[1].Y);
        for (var i = 0; i < 2; i++) layout.Nodes[i].Y.ShouldBeGreaterThanOrEqualTo(layout.Sections[1].Y + 24);
    }

    [Fact]
    public void A_node_sits_under_the_skill_it_needs_and_roots_start_columns()
    {
        var layout = Layout();
        var n = layout.Nodes;
        (n[2].Column, n[2].Level).ShouldBe((0, 0));
        (n[4].Column, n[4].Level).ShouldBe((1, 0));
        (n[3].Column, n[3].Level).ShouldBe((0, 1));   // under s2
        (n[5].Column, n[5].Level).ShouldBe((1, 1));   // under s4
        (n[6].Column, n[6].Level).ShouldBe((0, 2));   // under s3, the deepest skill it needs
        n[3].Y.ShouldBe(n[2].Y + 80 + 30);
        n[3].X.ShouldBe(n[2].X);
    }

    [Fact]
    public void Connectors_run_from_each_needed_skill_to_the_skill_that_needs_it_and_a_missing_one_is_marked_locked()
    {
        var layout = Layout();
        layout.Links.Select(l => (l.From, l.To, l.Locked)).OrderBy(l => l.To).ThenBy(l => l.From).ShouldBe([(2, 3, false), (4, 5, true), (2, 6, false), (3, 6, true)]);
        var direct = layout.Links.Single(l => l.From == 2 && l.To == 3);
        direct.X1.ShouldBe(layout.Nodes[2].X + 100);
        direct.Y1.ShouldBe(layout.Nodes[2].Y + 80);
        direct.Y2.ShouldBe(layout.Nodes[3].Y);
        direct.MidY.ShouldBe(layout.Nodes[3].Y - 15);
        direct.ViaX.ShouldBeNull();
        // s2 to s6 passes the row of s3: it runs down the gutter beside the column, so it crosses no node.
        var far = layout.Links.Single(l => l.From == 2 && l.To == 6);
        far.ViaX.ShouldNotBeNull();
        far.ViaX!.Value.ShouldBeGreaterThan(layout.Nodes[3].X + 200);
        far.ViaX.Value.ShouldBeLessThan(layout.Nodes[5].X);
    }

    [Theory]
    [InlineData(700)]
    [InlineData(450)]
    [InlineData(230)]
    [InlineData(120)]
    public void No_two_nodes_overlap_at_any_width_and_all_lie_inside_the_height(double width)
    {
        var layout = Layout(width);
        var m = Metrics(width);
        for (var i = 0; i < layout.Nodes.Count; i++)
        {
            (layout.Nodes[i].Y + m.NodeHeight).ShouldBeLessThanOrEqualTo(layout.Height);
            layout.Nodes[i].Column.ShouldBeLessThan(m.Columns);
            for (var j = i + 1; j < layout.Nodes.Count; j++)
            {
                var a = layout.Nodes[i];
                var b = layout.Nodes[j];
                var apart = a.X + m.NodeWidth <= b.X || b.X + m.NodeWidth <= a.X || a.Y + m.NodeHeight <= b.Y || b.Y + m.NodeHeight <= a.Y;
                apart.ShouldBeTrue($"nodes {i} and {j} at width {width}");
            }
        }
    }

    [Fact]
    public void The_layout_is_the_same_every_time_and_the_reading_order_follows_it()
    {
        var first = Layout();
        var second = Layout();
        second.Nodes.ShouldBe(first.Nodes);
        second.Links.ShouldBe(first.Links);
        // Reading order: the own job's rows by row then column, then the parent's: what the short screen's list shows.
        first.Order.ShouldBe([2, 4, 3, 5, 6, 0, 1]);
    }

    [Fact]
    public void A_requirement_from_another_jobs_tree_draws_no_connector_and_a_loop_in_the_data_ends()
    {
        var rows = new List<SkillRow>
        {
            Row(Parent, "p", 1, 1, SkillState.Maxed),
            Row(Own, "x", 0, 1, SkillState.Locked, [("p", 1), ("y", 1)]),
            Row(Own, "y", 0, 1, SkillState.Locked, [("x", 1)]),
        };
        var layout = new SkillTreeLayout();
        layout.Compute(rows, Own, Metrics());
        layout.Links.ShouldAllBe(l => l.From != 0);
        layout.Nodes.Count.ShouldBe(3);
    }

    // ---- a node's state ----

    [Fact]
    public void Every_state_of_a_node_is_said_in_words_and_a_locked_one_has_shapes_too()
    {
        var view = new SkillNodeView();
        view.Fill(Row(Own, "a", 0, 5, SkillState.Locked, [("b", 3)], [("b", 3)]), passive: false, canPlace: false, slot: -1);
        view.Locked.ShouldBeTrue();
        view.Tags.Select(t => t.Text).ShouldBe([UiText.SkillLocked]);
        view.Marks.ShouldContain(KitMark.DashedFrame);
        view.Marks.ShouldContain(KitMark.LockGlyph);
        view.Marks.Count(KitMarks.IsNotColourOnly).ShouldBeGreaterThanOrEqualTo(2);

        view.Fill(Row(Own, "a", 3, 5, SkillState.Learnable), false, true, 1);
        view.Tags.ShouldBe([new SkillTag(UiText.SkillCanLearn, TagKind.Sun), new SkillTag(UiText.OnBarSlot(1), TagKind.Dark)]);
        view.Locked.ShouldBeFalse();

        view.Fill(Row(Own, "a", 5, 5, SkillState.Maxed), false, true, -1);
        view.Tags.ShouldBe([new SkillTag(UiText.SkillMax, TagKind.Ok), new SkillTag(UiText.OffTheBar, TagKind.Outlined)]);

        view.Fill(Row(Own, "a", 2, 5, SkillState.Learnable), true, false, -1);
        view.Tags.ShouldBe([new SkillTag(UiText.Passive, TagKind.Outlined), new SkillTag(UiText.SkillCanLearn, TagKind.Sun)]);

        // Every state that shows anything shows words.
        foreach (var state in Enum.GetValues<SkillState>())
        {
            var missing = state == SkillState.Locked ? new[] { ("b", 1) } : null;
            view.Fill(Row(Own, "a", state is SkillState.Locked ? 0 : 1, 5, state, missing, missing), false, state != SkillState.Locked, state == SkillState.Learned ? 0 : -1);
            view.Tags.ShouldNotBeEmpty(state.ToString());
            view.Marks.ShouldContain(KitMark.StateWords);
        }
    }

    [Fact]
    public void A_learned_skill_with_no_point_to_spend_is_not_drawn_as_locked()
    {
        var view = new SkillNodeView();
        view.Fill(Row(Own, "a", 2, 5, SkillState.Learned), false, true, 0);
        view.Locked.ShouldBeFalse();
        view.Tags.Select(t => t.Text).ShouldBe([UiText.OnBarSlot(0)]);
    }

    // ---- the Now / Next table ----

    private static SkillDisplay Skill(bool passive = false) =>
        new("skill.x", "X", "words", 5, passive, 2, false, false, null, null)
        {
            SpCosts = [12, 14, 16, 18, 20], CurrencyCosts = [0, 0, 22, 26, 30], CooldownsMs = [10000, 10000, 10000, 9000, 9000],
        };

    [Fact]
    public void The_table_shows_now_and_next_with_the_difference_in_the_middle_of_the_levels()
    {
        var rows = new List<SkillCostRow>();
        SkillCostTable.Fill(Skill(), 3, 5, "pesos", rows);
        SkillCostTable.HasNow(3).ShouldBeTrue();
        SkillCostTable.HasNext(3, 5).ShouldBeTrue();
        rows.ShouldBe(
        [
            new SkillCostRow(UiText.SkillSpCost, "16", "18", "+2", CompareKind.Worse, true),
            new SkillCostRow("Pesos per use", "22", "26", "+4", CompareKind.Worse, true),
            new SkillCostRow(UiText.SkillCooldown, "10 s", "9 s", "-1 s", CompareKind.Better, false),
        ]);
    }

    [Fact]
    public void At_level_0_there_is_no_now_and_at_the_highest_level_no_next()
    {
        var rows = new List<SkillCostRow>();
        SkillCostTable.Fill(Skill(), 0, 5, "pesos", rows);
        SkillCostTable.HasNow(0).ShouldBeFalse();
        rows.ShouldAllBe(r => r.Now == null && r.Next != null && r.Difference == string.Empty);
        rows.Select(r => r.Label).ShouldBe([UiText.SkillSpCost, UiText.SkillCooldown]);   // level 1 has no currency cost: the row is left out

        SkillCostTable.Fill(Skill(), 5, 5, "pesos", rows);
        SkillCostTable.HasNext(5, 5).ShouldBeFalse();
        rows.ShouldAllBe(r => r.Now != null && r.Next == null && r.Kind == CompareKind.Same);
        rows.Count.ShouldBe(3);
    }

    [Fact]
    public void A_row_the_bundle_does_not_state_is_left_out_and_equal_values_have_no_difference()
    {
        var rows = new List<SkillCostRow>();
        SkillCostTable.Fill(new SkillDisplay("skill.y", "Y", null, 3, false, 1, false, false, null, null) { SpCosts = [5, 5, 5] }, 1, 3, "pesos", rows);
        rows.ShouldBe([new SkillCostRow(UiText.SkillSpCost, "5", "5", string.Empty, CompareKind.Same, false)]);
        SkillCostTable.Fill(Skill(passive: true), 1, 5, "pesos", rows);
        rows.ShouldBeEmpty();
    }

    [Fact]
    public void The_target_line_says_whom_how_far_and_the_cast_time_in_words()
    {
        SkillCostTable.TargetLine(Skill(), 3).ShouldBe("One enemy · 2 cells · instant cast");
        SkillCostTable.TargetLine(new SkillDisplay("s", "S", null, 1, false, 0, false, true, 1500, null), 1).ShouldBe("Yourself · 1.5 s cast");
        SkillCostTable.TargetLine(new SkillDisplay("s", "S", null, 1, false, 1, false, true, null, null), 1).ShouldBe("One ally · 1 cell · instant cast");
        SkillCostTable.TargetLine(new SkillDisplay("s", "S", null, 1, false, 6, true, false, null, null) { CastTimesMs = [800] }, 0).ShouldBe("A spot on the ground · 6 cells · 0.8 s cast");
        SkillCostTable.TargetLine(Skill(passive: true), 1).ShouldBe(string.Empty);
    }

    // ---- Learn ----

    [Fact]
    public void Learn_says_what_a_press_does_or_what_to_do_instead()
    {
        string Name(string id) => "Name of " + id;
        var ready = SkillLearnRules.For(Row(Own, "a", 3, 5, SkillState.Learnable), 3, Name);
        ready.ShouldBe(new SkillLearnView(true, false, "Learn Lv 4 · uses 1 of 3 points", string.Empty));
        SkillLearnRules.For(Row(Own, "a", 3, 5, SkillState.Learnable), 1, Name).Words.ShouldBe("Learn Lv 4 · uses 1 of 1 point");
        SkillLearnRules.For(Row(Own, "a", 3, 5, SkillState.Learnable), 3, Name, shortWords: true).Words.ShouldBe("Learn Lv 4 · 1 point");

        var noPoints = SkillLearnRules.For(Row(Own, "a", 2, 5, SkillState.Learned), 0, Name);
        noPoints.ShouldBe(new SkillLearnView(true, true, "Learn Lv 3 · needs 1 point", UiText.NoSkillPoints));

        var locked = SkillLearnRules.For(Row(Own, "a", 0, 5, SkillState.Locked, [("b", 3)], [("b", 3)]), 3, Name);
        locked.Off.ShouldBeTrue();
        locked.Words.ShouldBe("Learn Name of b first");

        // A missing requirement is said before a missing point: it is what to do first.
        SkillLearnRules.For(Row(Own, "a", 0, 5, SkillState.Locked, [("b", 3)], [("b", 3)]), 0, Name).Words.ShouldBe("Learn Name of b first");

        var max = SkillLearnRules.For(Row(Own, "a", 5, 5, SkillState.Maxed), 3, Name);
        max.Visible.ShouldBeFalse();
    }

    // ---- Put on bar ----

    [Fact]
    public void Put_on_bar_arms_on_a_tap_places_on_a_slot_tap_and_gives_up_on_a_second_tap()
    {
        var placement = new BarPlacement();
        placement.Toggle("skill.a", canPlace: false).ShouldBeFalse();   // a passive or unlearned skill never arms
        placement.Armed.ShouldBeFalse();
        placement.Toggle(null, true).ShouldBeFalse();
        var version = placement.Version;
        placement.Toggle("skill.a", true).ShouldBeTrue();
        placement.Armed.ShouldBeTrue();
        placement.Version.ShouldBeGreaterThan(version);
        placement.Toggle("skill.a", true).ShouldBeFalse();   // the second tap gives up
        placement.Armed.ShouldBeFalse();

        placement.Toggle("skill.a", true);
        placement.Take().ShouldBe("skill.a");   // a tap on a slot: the skill to place
        placement.Armed.ShouldBeFalse();
        placement.Take().ShouldBeNull();        // a tap on a slot with nothing waiting places nothing
    }

    [Fact]
    public void A_wait_ends_when_another_skill_is_selected_or_the_skill_can_no_longer_be_placed()
    {
        var placement = new BarPlacement();
        placement.Toggle("skill.a", true);
        placement.Sync("skill.a", true);
        placement.Armed.ShouldBeTrue();
        placement.Sync("skill.b", true);
        placement.Armed.ShouldBeFalse();
        placement.Toggle("skill.a", true);
        placement.Sync("skill.a", false);
        placement.Armed.ShouldBeFalse();
        var version = placement.Version;
        placement.Sync(null, false);   // nothing waits: nothing changes
        placement.Clear();
        placement.Version.ShouldBe(version);
    }

    [Fact]
    public void The_book_gives_each_row_every_requirement_the_bundle_states_met_or_not()
    {
        var bundle = ClientBundleFixture.Bundle();
        var book = new SkillBook(bundle, 6);
        var job = bundle.JobIds.Select(bundle.Job).FirstOrDefault(j => j!.Skills.Any(s => s.Requires.Count > 0));
        if (job is null) return;   // the sample content has no requirement: nothing to compare
        book.Apply(new Game.Shared.Protocol.SkillsMessage(job.Id, 0, [], [], []), 0);
        foreach (var entry in job.Skills.Where(s => s.Requires.Count > 0))
        {
            var row = book.Rows.Single(r => r.SkillId == entry.SkillId && r.JobId == job.Id);
            row.Requires.ShouldBe(entry.Requires);
            row.Missing.ShouldBe(entry.Requires);   // nothing is learned: every requirement is missing
        }
    }
}
