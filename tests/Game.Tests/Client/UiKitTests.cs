using Game.Client.Core;
using Game.Client.Core.Ui;
using Game.Client.Core.Ui.Kit;
using Game.ThemeGen;

namespace Game.Tests.Client;

/// <summary>
/// The pure rules of the component kit (T-1046, design D-1045 "Component kit"): the colour tokens and their contrast, the size table with its short-screen column,
/// the scale caps, the stepper's ends, and the rule that a state is never shown by colour alone.
/// </summary>
public class UiKitTests
{
    // ---- colours ----

    [Fact]
    public void Every_text_and_background_pair_of_the_design_passes_4_5_to_1()
    {
        UiTokens.TextPairs.Count.ShouldBeGreaterThanOrEqualTo(17);
        foreach (var pair in UiTokens.TextPairs)
            UiContrast.Ratio(pair.Text, pair.Background).ShouldBeGreaterThanOrEqualTo(UiContrast.Minimum, $"{pair.Where}: {pair.Text} on {pair.Background}");
    }

    [Theory]
    [InlineData("#33263f", "#fbf1dc", 12.6)]   // text on the paper panel
    [InlineData("#33263f", "#fffaf0", 13.5)]   // text on cream
    [InlineData("#665a73", "#fbf1dc", 5.7)]    // muted text on paper
    [InlineData("#33263f", "#f3cf7a", 9.4)]    // title on manila
    [InlineData("#ffffff", "#c2283a", 5.7)]    // danger button
    [InlineData("#5d5368", "#ddd5c6", 5.0)]    // off button
    [InlineData("#8c1a2a", "#ffe3e3", 7.6)]    // warning line
    public void The_contrast_helper_gives_the_ratios_the_design_computed(string text, string background, double ratio) =>
        UiContrast.Ratio(UiColor.Hex(text), UiColor.Hex(background)).ShouldBe(ratio, 0.1);

    [Fact]
    public void Black_on_white_is_21_and_a_colour_on_itself_is_1()
    {
        UiContrast.Ratio(UiColor.Hex("#000000"), UiColor.Hex("#ffffff")).ShouldBe(21, 0.01);
        UiContrast.Ratio(UiTokens.Paper, UiTokens.Paper).ShouldBe(1, 0.001);
    }

    [Fact]
    public void A_see_through_text_colour_is_judged_as_drawn_over_its_background()
    {
        // The dimmed rows of the panels the design has not redrawn are ink at 70% on paper: still readable. At 45% (what they were on the dark panels) they are not.
        UiContrast.Passes(UiTokens.Ink.WithAlpha(0.7), UiTokens.Paper).ShouldBeTrue();
        UiContrast.Passes(UiTokens.Ink.WithAlpha(0.7), UiTokens.Cream).ShouldBeTrue();
        UiContrast.Passes(UiTokens.Ink.WithAlpha(0.45), UiTokens.Paper).ShouldBeFalse();
        UiTokens.Ink.WithAlpha(0.5).Over(UiTokens.White).ShouldBe(new UiColor(153, 146, 159));
    }

    [Fact]
    public void A_colour_reads_and_writes_as_hex_and_a_typo_is_refused()
    {
        UiColor.Hex("#33263f").ToString().ShouldBe("#33263f");
        UiColor.Hex("#33263f80").A.ShouldBe((byte)128);
        Should.Throw<FormatException>(() => UiColor.Hex("33263f"));
        Should.Throw<FormatException>(() => UiColor.Hex("#3326"));
    }

    [Fact]
    public void The_atlas_is_drawn_in_the_token_colours()
    {
        // tools/themegen cannot see the client's code, so it has its own copy of the colours: every one must be the token of the same name.
        var tokens = typeof(UiTokens).GetFields().Where(f => f.FieldType == typeof(UiColor)).ToDictionary(f => f.Name, f => ((UiColor)f.GetValue(null)!).ToString());
        UiPack.Palette.Count.ShouldBeGreaterThan(15);
        foreach (var (name, hex) in UiPack.Palette)
        {
            tokens.ShouldContainKey(name);
            tokens[name].ShouldBe(hex, name);
        }
    }

    // ---- sizes ----

    [Fact]
    public void The_size_table_has_the_designs_numbers_and_its_short_screen_column()
    {
        (UiSizes.PanelWidth.Normal, UiSizes.PanelHeight.Normal).ShouldBe((1200, 656));
        (UiSizes.TitleBar.Normal, UiSizes.TitleBar.Short).ShouldBe((56, 44));
        (UiSizes.PanelPadding.Normal, UiSizes.PanelPadding.Short).ShouldBe((12, 8));
        (UiSizes.Button.Normal, UiSizes.ButtonSmall.Normal).ShouldBe((48, 44));
        (UiSizes.Tab.Normal, UiSizes.TabChosen.Normal, UiSizes.TabMinWidth.Normal).ShouldBe((44, 50, 64));
        (UiSizes.Row.Normal, UiSizes.Row.Short, UiSizes.RowIcon.Normal, UiSizes.RowIcon.Short).ShouldBe((56, 48, 44, 40));
        (UiSizes.Cell.Normal, UiSizes.Cell.Short, UiSizes.CellIcon.Normal, UiSizes.CellIcon.Short, UiSizes.CellGap.Normal, UiSizes.CellGap.Short).ShouldBe((62, 50, 48, 39, 6, 5));
        (UiSizes.ShopCardWidth.Normal, UiSizes.ShopCardHeight.Normal, UiSizes.ShopCardWidth.Short, UiSizes.ShopCardHeight.Short).ShouldBe((228, 72, 196, 56));
        (UiSizes.StepperButton.Normal, UiSizes.StepperValue.Normal, UiSizes.StepperMax.Normal).ShouldBe((48, 64, 44));
        (UiSizes.SkillSlot.Normal, UiSizes.SkillSlot.Short, UiSizes.AttackButton.Normal, UiSizes.AttackButton.Short).ShouldBe((60, 50, 92, 80));
        (UiSizes.HudButton.Normal, UiSizes.HudButton.Short, UiSizes.HudChatButton.Normal).ShouldBe((54, 48, 44));
        (UiSizes.IdCardWidth.Normal, UiSizes.IdCardHeight.Normal, UiSizes.Portrait.Normal).ShouldBe((262, 88, 70));
        (UiSizes.IdCardWidth.Short, UiSizes.IdCardHeight.Short, UiSizes.Portrait.Short).ShouldBe((214, 68, 52));
        (UiSizes.StatusIcon.Normal, UiSizes.StatusIcon.Short).ShouldBe((30, 26));
        (UiSizes.Minimap.Normal, UiSizes.Minimap.Short).ShouldBe((132, 92));
        (UiSizes.MessageLine.Normal, UiSizes.TooltipMaxWidth.Normal).ShouldBe((36, 280));
        (UiSizes.Bar.Normal, UiSizes.BarExp.Normal, UiSizes.BarBoss.Normal).ShouldBe((14, 8, 22));
        UiSizes.Cell.For(true).ShouldBe(50);
        UiSizes.Cell.For(false).ShouldBe(62);
    }

    [Fact]
    public void Nothing_is_smaller_than_12_dp_and_the_title_is_17_on_a_short_screen()
    {
        new[] { UiTokens.TitleDp, UiTokens.TitleShortDp, UiTokens.HeadingDp, UiTokens.ButtonDp, UiTokens.BodyDp, UiTokens.SmallDp, UiTokens.CaptionDp, UiTokens.StepperDp }.Min().ShouldBe(12);
        (UiTokens.TitleDp, UiTokens.TitleShortDp).ShouldBe((20, 17));
    }

    [Theory]
    [InlineData(360, true)]    // a small phone
    [InlineData(390, true)]    // the design's short screen
    [InlineData(411, true)]
    [InlineData(479.9, true)]
    [InlineData(480, false)]
    [InlineData(720, false)]   // the 720p desktop window
    public void A_phone_in_landscape_is_a_short_screen_and_the_desktop_window_is_not(double safeHeightDp, bool isShort) =>
        KitRules.IsShort(safeHeightDp).ShouldBe(isShort);

    [Theory]
    [InlineData(1.5, true, 1.25)]
    [InlineData(1.25, true, 1.25)]
    [InlineData(1.0, true, 1.0)]
    [InlineData(0.75, true, 0.75)]
    [InlineData(1.5, false, 1.5)]
    public void On_a_short_screen_the_id_card_stops_growing_at_125_percent(double uiScale, bool shortScreen, double drawnAt) =>
        KitRules.CappedScale(uiScale, shortScreen, KitRules.IdCardShortCap).ShouldBe(drawnAt);

    [Fact]
    public void On_a_short_screen_the_arc_stops_growing_at_120_percent()
    {
        KitRules.CappedScale(1.5, true, KitRules.ArcShortCap).ShouldBe(1.2);
        KitRules.CappedScale(1.5, false, KitRules.ArcShortCap).ShouldBe(1.5);
        var phone = new KitMetrics(2, 1.5, UiPlatform.Android, true, 1280, 720);
        phone.Capped(KitRules.ArcShortCap).Px(UiSizes.AttackButton).ShouldBe(80 * 1.2 * 2, 1e-9);
        phone.Px(UiSizes.AttackButton).ShouldBe(80 * 1.5 * 2, 1e-9);
    }

    [Fact]
    public void Metrics_give_sizes_in_canvas_units_and_never_a_touch_target_under_the_platforms_minimum()
    {
        var phone = KitMetrics.From(new ScreenMetrics(1280, 720, 2, UiPlatform.Android, default), 0.75);
        phone.Short.ShouldBeTrue("360 dp tall");
        phone.Px(10).ShouldBe(15);
        phone.Target(UiSizes.ButtonSmall).ShouldBe(48 * 2, "44 x 0.75 is under Android's 48 dp");
        phone.Target(UiSizes.Cell).ShouldBe(48 * 2, "a 50 dp cell at 75% is held at the minimum");
        KitMetrics.From(new ScreenMetrics(1280, 720, 1.846, UiPlatform.Ios, default), 1).Target(UiSizes.ButtonSmall).ShouldBe(44 * 1.846, 1e-9);
        var desktop = KitMetrics.From(new ScreenMetrics(1280, 720, 1, UiPlatform.Desktop, default), 1.5);
        desktop.Short.ShouldBeFalse();
        desktop.Target(UiSizes.Button).ShouldBe(72);
        desktop.Font(UiTokens.BodyDp).ShouldBe(21);
        desktop.Px(UiSizes.Row).ShouldBe(84);
        desktop.Same(desktop.WithScale(1.5)).ShouldBeTrue();
        desktop.Same(desktop.WithScale(1)).ShouldBeFalse();
    }

    [Fact]
    public void The_panel_is_1200_by_656_with_40_at_the_sides_and_fills_a_short_screen_less_4()
    {
        KitRules.PanelRect(1280, 720, false).ShouldBe((40, 32, 1200, 656));
        KitRules.PanelRect(1560, 720, false).ShouldBe((180, 32, 1200, 656));
        KitRules.PanelRect(853, 480, false).ShouldBe((40, 4, 773, 472), "150% on the desktop window: narrower, still 40 at the sides");
        KitRules.PanelRect(844, 390, true).ShouldBe((4, 4, 836, 382));
        KitRules.PanelRect(4, 4, true).Width.ShouldBe(0);
    }

    [Theory]
    [InlineData(1160, 3, 3)]
    [InlineData(899, 3, 2)]
    [InlineData(620, 2, 2)]
    [InlineData(599, 2, 1)]
    [InlineData(120, 3, 1)]
    public void A_panel_keeps_its_columns_while_each_is_at_least_300_dp_wide(double bodyDp, int wanted, int columns) =>
        KitRules.Columns(bodyDp, wanted).ShouldBe(columns);

    // ---- the stepper ----

    [Fact]
    public void The_stepper_stops_at_1_and_at_the_most_allowed_and_max_jumps_there()
    {
        var stepper = new StepperModel(3);
        (stepper.Value, stepper.CanMinus, stepper.CanPlus, stepper.CanMax).ShouldBe((1, false, true, true));
        stepper.Minus().ShouldBeFalse("already at 1");
        stepper.Plus().ShouldBeTrue();
        stepper.Plus().ShouldBeTrue();
        stepper.Plus().ShouldBeFalse("already at the most allowed");
        (stepper.Value, stepper.CanMinus, stepper.CanPlus, stepper.CanMax).ShouldBe((3, true, false, false));
        stepper.Minus().ShouldBeTrue();
        stepper.ToMax().ShouldBeTrue();
        stepper.ToMax().ShouldBeFalse();
        stepper.Value.ShouldBe(3);
    }

    [Fact]
    public void A_smaller_maximum_pulls_the_value_down_and_no_maximum_leaves_nothing_to_press()
    {
        var stepper = new StepperModel(10);
        stepper.Set(8).ShouldBeTrue();
        stepper.SetMax(5).ShouldBeTrue("the value moved to 5");
        stepper.Value.ShouldBe(5);
        stepper.SetMax(50).ShouldBeFalse("the value stays");
        stepper.Set(999).ShouldBeTrue();
        stepper.Value.ShouldBe(50);
        stepper.Set(-4).ShouldBeTrue();
        stepper.Value.ShouldBe(1);

        var none = new StepperModel(0);
        (none.Value, none.CanMinus, none.CanPlus, none.CanMax).ShouldBe((1, false, false, false));
        none.Plus().ShouldBeFalse();
        none.ToMax().ShouldBeFalse();
        new StepperModel(-7).Max.ShouldBe(0);
    }

    // ---- never colour alone ----

    [Fact]
    public void Every_state_of_a_cell_a_row_a_slot_and_a_comparison_has_a_mark_that_is_not_a_colour()
    {
        static void Has(IReadOnlyList<KitMark> marks, string what) => marks.Any(KitMarks.IsNotColourOnly).ShouldBeTrue(what + ": " + string.Join(", ", marks));

        foreach (var state in Enum.GetValues<RowState>().Where(s => s != RowState.Normal)) Has(KitMarks.Of(state), "row " + state);
        foreach (var state in Enum.GetValues<SlotState>().Where(s => s != SlotState.Ready)) Has(KitMarks.Of(state), "slot " + state);
        foreach (var kind in Enum.GetValues<CompareKind>().Where(k => k != CompareKind.Same)) Has(KitMarks.Of(kind), "comparison " + kind);
        Has(KitMarks.Of(new ItemCellView { Count = 12 }), "a stack");
        Has(KitMarks.Of(new ItemCellView { Refine = 4 }), "refined");
        Has(KitMarks.Of(new ItemCellView { Worn = true }), "worn");
        Has(KitMarks.Of(new ItemCellView { NoTrade = true }), "cannot be traded");
        Has(KitMarks.Of(new ItemCellView { Selected = true }), "selected");
        Has(KitMarks.Of(new ItemCellView { Unusable = true, Caption = "x" }), "unusable");
        Has(KitMarks.Of(new ItemCellView { Empty = true }), "empty");
        KitMarks.Of(RowState.Normal).ShouldBeEmpty();
        KitMarks.Of(new ItemCellView { Count = 1 }).ShouldBeEmpty("one plain item needs no mark");
    }

    [Fact]
    public void A_cell_draws_exactly_the_marks_of_its_view()
    {
        KitMarks.Of(new ItemCellView { Count = 14, Selected = true }).ShouldBe(new[] { KitMark.CountNumber, KitMark.Ring, KitMark.Tick });
        KitMarks.Of(new ItemCellView { Count = 5, Unusable = true, Caption = "Not bought" }).ShouldBe(new[] { KitMark.CountNumber, KitMark.GreyIcon, KitMark.CaptionWords });
        KitMarks.Of(new ItemCellView { Empty = true, Count = 9, Worn = true }).ShouldBe(new[] { KitMark.DashedFrame }, "an empty cell shows nothing else");
        KitMarks.Of(RowState.Locked).ShouldContain(KitMark.LockGlyph);
        KitMarks.Of(RowState.Selected).ShouldBe(new[] { KitMark.Ring });
        new ItemCellView { Count = 2 }.Equals(new ItemCellView { Count = 2 }).ShouldBeTrue();
        new ItemCellView { Count = 2 }.Equals(new ItemCellView { Count = 3 }).ShouldBeFalse();
    }

    [Fact]
    public void A_message_a_bar_a_tag_and_a_button_each_have_their_frame_and_colours()
    {
        KitMarks.GlyphOf(MessageKind.Toast).ShouldBe(UiKeys.Glyphs.Check);
        KitMarks.GlyphOf(MessageKind.Refusal).ShouldBe(UiKeys.Glyphs.Warn);
        KitMarks.GlyphOf(MessageKind.Announcement).ShouldBeNull();
        Enum.GetValues<MessageKind>().Select(KitMarks.FrameOf).Distinct().Count().ShouldBe(3, "three kinds, three frames: solid, dashed, band");
        Enum.GetValues<BarKind>().Select(KitMarks.FillOf).Distinct().Count().ShouldBe(8);
        (KitMarks.HeightOf(BarKind.Hp), KitMarks.HeightOf(BarKind.Exp), KitMarks.HeightOf(BarKind.Boss)).ShouldBe((14, 8, 22));
        foreach (var kind in Enum.GetValues<TagKind>())
        {
            var (fill, text) = KitMarks.ColoursOf(kind);
            UiContrast.Passes(text, fill ?? UiTokens.Paper).ShouldBeTrue("tag " + kind);
        }
        foreach (var kind in Enum.GetValues<ButtonKind>())
        {
            var (face, text) = KitMarks.ColoursOf(kind);
            UiContrast.Passes(text, face).ShouldBeTrue("button " + kind);
        }
        KitMarks.Fraction(214, 301).ShouldBe(214.0 / 301, 1e-12);
        KitMarks.Fraction(5, 0).ShouldBe(0);
        KitMarks.Fraction(9, 3).ShouldBe(1);
        KitMarks.Fraction(-1, 3).ShouldBe(0);
    }

    // ---- keys and words ----

    [Fact]
    public void The_key_list_is_every_constant_once_and_every_glyph_has_a_name()
    {
        UiKeys.All.Count.ShouldBe(UiKeys.Frames.Count + UiKeys.GlyphNames.Count);
        UiKeys.All.Distinct().Count().ShouldBe(UiKeys.All.Count);
        UiKeys.All.ShouldAllBe(k => k.StartsWith("ui.", StringComparison.Ordinal));
        var constants = typeof(UiKeys).GetFields().Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => (string)f.GetRawConstantValue()!)
            .Where(k => k.StartsWith("ui.", StringComparison.Ordinal) && k != UiKeys.GlyphPrefix).ToList();
        constants.OrderBy(k => k, StringComparer.Ordinal).ShouldBe(UiKeys.Frames.OrderBy(k => k, StringComparer.Ordinal), "a key constant that is not in the list would never be checked");
        var glyphs = typeof(UiKeys.Glyphs).GetFields().Select(f => (string)f.GetRawConstantValue()!).ToList();
        glyphs.OrderBy(k => k, StringComparer.Ordinal).ShouldBe(UiKeys.GlyphNames.Select(UiKeys.Glyph).OrderBy(k => k, StringComparer.Ordinal));
    }

    [Fact]
    public void Numbers_are_written_with_thousands_separators()
    {
        UiText.Grouped(1480).ShouldBe("1,480");
        UiText.Grouped(12_345_678).ShouldBe("12,345,678");
        UiText.Grouped(999).ShouldBe("999");
        UiText.Grouped(0).ShouldBe("0");
        UiText.RefineMark(4).ShouldBe("+4");
    }
}
