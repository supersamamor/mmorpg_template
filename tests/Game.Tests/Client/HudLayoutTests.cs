using Game.Client.Core;
using Game.Client.Core.Ui;
using Game.Client.Core.Ui.Kit;

namespace Game.Tests.Client;

/// <summary>
/// The HUD's layout as pure numbers (T-1046, design D-1045 "HUD, direction A, arc layout"): the skill arc, and where every part is on every screen of the layout
/// matrix at every UI scale, quiet and busy. Nothing lies over anything else, everything is inside the safe area, and every touch target is at least the
/// platform's minimum.
/// </summary>
public class HudLayoutTests
{
    private static readonly (string Name, double WidthDp, double HeightDp, UiPlatform Platform)[] Screens =
    [
        ("640x360", 640, 360, UiPlatform.Android), ("780x360", 780, 360, UiPlatform.Android), ("891x411", 891, 411, UiPlatform.Android),
        ("844x390 iPhone", 844, 390, UiPlatform.Ios), ("1280x720", 1280, 720, UiPlatform.Desktop), ("1560x720", 1560, 720, UiPlatform.Desktop),
    ];

    private static readonly double[] Scales = [0.75, 1, 1.25, 1.5];

    private static ScreenMetrics Screen(double widthDp, double heightDp, UiPlatform platform, bool notch)
    {
        var unit = 720 / heightDp;
        var insets = notch ? new Insets(48, 0, 24, 21).Scaled(unit) : default;
        return new ScreenMetrics(widthDp * unit, heightDp * unit, unit, platform, insets);
    }

    private static IEnumerable<(string Name, ScreenMetrics Screen, double Scale)> Matrix()
    {
        foreach (var screen in Screens)
            foreach (var notch in new[] { false, true })
                foreach (var scale in Scales)
                    yield return ($"{screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}", Screen(screen.WidthDp, screen.HeightDp, screen.Platform, notch), scale);
    }

    private static HudLayoutInput Input(ScreenMetrics screen, double scale, int party = 0, bool risk = false, bool boss = false, bool dtr = true, bool map = true, bool events = false)
    {
        var input = HudLayoutInput.For(screen, scale, 6);
        input.PartyOthers = party;
        input.Risk = risk;
        input.Boss = boss;
        input.Dtr = dtr;
        input.Minimap = map;
        input.Events = events;
        return input;
    }

    // ---- the arc ----

    [Fact]
    public void The_arc_at_720p_is_where_the_design_draws_it()
    {
        var arc = SkillArcLayout.Compute(6, 1280, 720, 1, 1, UiPlatform.Desktop, false);
        // Design D-1045, "A stationery, arc, quiet, 1280x720": Attack 92 at (1170,608); the slots 60 at these top lefts.
        arc.Attack.X.ShouldBe(1170, 0.01);
        arc.Attack.Y.ShouldBe(608, 0.01);
        arc.Attack.Width.ShouldBe(92, 0.01);
        var design = new (double X, double Y)[] { (1094, 624), (1121, 559), (1186, 532), (1031, 583), (1073, 511), (1145, 469) };
        for (var i = 0; i < design.Length; i++)
        {
            arc.Slots[i].Width.ShouldBe(60, 0.01);
            arc.Slots[i].X.ShouldBe(design[i].X, 1.5, "slot " + (i + 1));
            arc.Slots[i].Y.ShouldBe(design[i].Y, 1.5, "slot " + (i + 1));
        }
    }

    [Fact]
    public void The_arc_on_the_short_phone_is_where_the_design_draws_it()
    {
        // 844x390 with the design's safe area (47 at each side, 21 at the bottom): 750 x 369 from (47,0).
        var arc = SkillArcLayout.Compute(6, 750, 369, 1, 1, UiPlatform.Ios, true);
        (arc.Attack.X + 47).ShouldBe(703, 0.01);
        arc.Attack.Y.ShouldBe(273, 0.01);
        arc.Attack.Width.ShouldBe(80, 0.01);
        var design = new (double X, double Y)[] { (638, 288), (661, 231), (718, 208), (585, 252), (620, 190), (682, 155) };
        for (var i = 0; i < design.Length; i++)
        {
            arc.Slots[i].Width.ShouldBe(50, 0.01);
            (arc.Slots[i].X + 47).ShouldBe(design[i].X, 1.5, "slot " + (i + 1));
            arc.Slots[i].Y.ShouldBe(design[i].Y, 1.5, "slot " + (i + 1));
        }
    }

    [Fact]
    public void The_arc_fits_every_screen_at_every_scale_with_no_two_circles_touching()
    {
        foreach (var (name, screen, scale) in Matrix())
            for (var slots = 0; slots <= 8; slots++)
            {
                var isShort = KitRules.IsShort(screen.SafeHeightDp);
                var arcScale = KitRules.CappedScale(scale, isShort, KitRules.ArcShortCap);
                var arc = SkillArcLayout.Compute(slots, screen.Safe.Width, screen.Safe.Height, screen.UnitsPerDp, arcScale, screen.Platform, isShort);
                var safe = new HudRect(0, 0, screen.Safe.Width, screen.Safe.Height);
                var minimum = TouchTargetRules.MinTarget(screen.Platform) * screen.UnitsPerDp - 0.01;
                arc.Slots.Length.ShouldBe(slots);
                safe.Contains(arc.Bounds).ShouldBeTrue($"{name}, {slots} slots: the arc {arc.Bounds} is inside {safe}");
                arc.Attack.Width.ShouldBeGreaterThanOrEqualTo(minimum);
                for (var i = 0; i < slots; i++)
                {
                    arc.Slots[i].Width.ShouldBeGreaterThanOrEqualTo(minimum, $"{name}: slot {i + 1}");
                    // Circles: two do not touch when their middles are farther apart than the two radii.
                    SkillArcLayout.Distance(arc.Slots[i], arc.Attack).ShouldBeGreaterThan((arc.Slots[i].Width + arc.Attack.Width) / 2, $"{name}: slot {i + 1} and Attack");
                    for (var j = i + 1; j < slots; j++)
                        SkillArcLayout.Distance(arc.Slots[i], arc.Slots[j]).ShouldBeGreaterThan(arc.Slots[i].Width, $"{name}, {slots} slots: slots {i + 1} and {j + 1}");
                }
            }
    }

    [Fact]
    public void Slots_go_round_the_inner_ring_first_then_the_outer()
    {
        var arc = SkillArcLayout.Compute(6, 1280, 720, 1, 1, UiPlatform.Desktop, false);
        // 1 is left of Attack, 3 above it, 2 between; 4 to 6 are farther out in the same order.
        arc.Slots[0].CenterY.ShouldBe(arc.Attack.CenterY, 0.01);
        arc.Slots[2].CenterX.ShouldBe(arc.Attack.CenterX, 0.01);
        arc.Slots[1].CenterX.ShouldBeInRange(arc.Slots[0].CenterX, arc.Slots[2].CenterX);
        for (var i = 3; i < 6; i++) SkillArcLayout.Distance(arc.Slots[i], arc.Attack).ShouldBeGreaterThan(SkillArcLayout.Distance(arc.Slots[i - 3], arc.Attack));
        arc.Slots[3].CenterX.ShouldBeLessThan(arc.Slots[4].CenterX);
        arc.Slots[4].CenterX.ShouldBeLessThan(arc.Slots[5].CenterX);
    }

    // ---- the whole HUD ----

    [Fact]
    public void At_720p_the_parts_are_where_the_design_draws_them()
    {
        var quiet = HudLayout.Compute(Input(Screen(1280, 720, UiPlatform.Desktop, false), 1, events: true));
        Near(quiet.IdCard, 12, 12, 262, 88);
        Near(quiet.Minimap, 1136, 12, 132, 132);
        Near(quiet.Menu, 1074, 12, 54, 54);
        Near(quiet.Bag, 1074, 72, 54, 54);
        Near(quiet.Target, 500, 12, 280, 44);
        Near(quiet.EventChip, 1136, 152, 132, 30);
        Near(quiet.ChatButton, 425, 664, 44, 44, 8);   // the design's strip is 6 right of the centre; here it is centred
        quiet.Tracker.Width.ShouldBe(230, 0.01);
        quiet.Tracker.Height.ShouldBe(60, 0.01);
        quiet.Dtr.Height.ShouldBe(48, 0.01);   // 44 in the design; a touch target here is never under 48
        quiet.Merged.ShouldBeFalse();
        quiet.SharedLine.ShouldBeFalse();
        quiet.PartyMode.ShouldBe(PartyBlockMode.None);

        var busy = HudLayout.Compute(Input(Screen(1280, 720, UiPlatform.Desktop, false), 1, party: 4, risk: true, boss: true));
        Near(busy.Target, 380, 12, 520, 84);
        busy.PartyMode.ShouldBe(PartyBlockMode.Rows);
        busy.RiskPlace.ShouldBe(RiskPlace.LeftColumn);
        busy.Party.Width.ShouldBe(214, 0.01);
        busy.Party.Height.ShouldBe(4 * 44, 0.01);
        busy.Risk.Bottom.ShouldBeLessThan(busy.Party.Y);
        busy.Party.Bottom.ShouldBeLessThan(busy.Tracker.Y);
        busy.Tracker.Bottom.ShouldBeLessThan(busy.Dtr.Y);
    }

    [Fact]
    public void On_the_short_phone_the_parts_are_where_the_design_draws_them()
    {
        // The design's 844x390: safe area 750 x 369 from (47,0).
        var screen = new ScreenMetrics(844, 390, 1, UiPlatform.Ios, new Insets(47, 0, 47, 21));
        var quiet = HudLayout.Compute(Input(screen, 1));
        Near(quiet.IdCard, 8, 8, 214, 68);
        Near(quiet.Minimap, 650, 8, 92, 92);
        Near(quiet.Menu, 596, 8, 48, 48, 3);
        Near(quiet.Bag, 596, 62, 48, 48, 3);
        quiet.Target.Width.ShouldBe(220, 0.01);
        quiet.SharedLine.ShouldBeFalse();
        quiet.Merged.ShouldBeFalse();

        var busy = HudLayout.Compute(Input(screen, 1, party: 4, risk: true, boss: true));
        busy.PartyMode.ShouldBe(PartyBlockMode.Grid);
        busy.Merged.ShouldBeTrue("in a party the tracker and the daily track share one chip");
        // The design draws the risk chip under the corner map, 40 high. A touch target is never under 44 here, and at 44 it would meet the label above slot 6: so on
        // this phone it goes into the left column under the statuses, as at 720p, and under the map on a taller short screen.
        busy.RiskPlace.ShouldBe(RiskPlace.LeftColumn);
        busy.Risk.Y.ShouldBeGreaterThan(busy.StatusRow.Bottom);
        busy.Risk.Bottom.ShouldBeLessThan(busy.Party.Y);
        var taller = HudLayout.Compute(Input(Screen(891, 411, UiPlatform.Android, true), 1, party: 4, risk: true, boss: true));
        taller.RiskPlace.ShouldBe(RiskPlace.UnderMap);
        taller.Risk.Y.ShouldBeGreaterThan(taller.Minimap.Bottom);
        busy.Target.Width.ShouldBe(300, 0.01);
        busy.Target.Height.ShouldBe(62, 0.01);

        var large = HudLayout.Compute(Input(screen, 1.5, party: 4));
        large.PartyMode.ShouldBe(PartyBlockMode.Chip, "at 150% on the short phone the party is one line");
        large.Merged.ShouldBeTrue();
        large.SharedLine.ShouldBeTrue("chat lines and messages share the line beside the Chat button");
        large.Minimap.IsEmpty.ShouldBeTrue("the corner map has no room there");
        large.IdCard.Width.ShouldBe(214 * 1.25, 0.01, "the ID card stops growing at 125%");
        large.Arc.Scale.ShouldBeLessThanOrEqualTo(1.2, "the arc stops growing at 120%");
    }

    [Fact]
    public void On_every_screen_at_every_scale_nothing_lies_over_anything_else()
    {
        var checkedLayouts = 0;
        foreach (var (name, screen, scale) in Matrix())
            foreach (var party in new[] { 0, 1, 4 })
                foreach (var risk in new[] { false, true })
                    foreach (var boss in new[] { false, true })
                        foreach (var dtr in new[] { false, true })
                            foreach (var map in new[] { false, true })
                            {
                                var what = $"{name}, party {party}, risk {risk}, boss {boss}, track {dtr}, map {map}";
                                var layout = HudLayout.Compute(Input(screen, scale, party, risk, boss, dtr, map, events: true));
                                layout.Fits.ShouldBeTrue(what);
                                var safe = new HudRect(0, 0, screen.Safe.Width, screen.Safe.Height);
                                var parts = layout.Parts();
                                for (var i = 0; i < parts.Length; i++)
                                {
                                    if (parts[i].Rect.IsEmpty) continue;
                                    safe.Contains(parts[i].Rect).ShouldBeTrue($"{what}: {parts[i].Name} {parts[i].Rect} is inside the safe area {safe}");
                                    for (var j = i + 1; j < parts.Length; j++)
                                        if (!(parts[i].InArc && parts[j].InArc))   // the arc's own circles are checked by their middles above
                                            parts[i].Rect.Intersects(parts[j].Rect).ShouldBeFalse($"{what}: {parts[i].Name} {parts[i].Rect} lies over {parts[j].Name} {parts[j].Rect}");
                                }
                                var minimum = TouchTargetRules.MinTarget(screen.Platform) * screen.UnitsPerDp - 0.01;
                                foreach (var (part, rect) in new[] { ("Menu", layout.Menu), ("Bag", layout.Bag), ("Chat", layout.ChatButton), ("the status row", layout.StatusRow), ("the tracker", layout.Tracker),
                                             ("the ID card", layout.IdCard), ("the party block", layout.Party), ("the daily track", layout.Dtr), ("the risk chip", layout.Risk) })
                                {
                                    if (rect.IsEmpty) continue;
                                    Math.Min(rect.Width, rect.Height).ShouldBeGreaterThanOrEqualTo(minimum, $"{what}: {part} {rect} is a touch target");
                                }
                                layout.Target.Width.ShouldBeGreaterThanOrEqualTo(HudLayout.MinTargetDp * 0.5 * screen.UnitsPerDp, $"{what}: the target frame is wide enough for a name and a bar");
                                // The column under the frame (the banner, the autopilot indicator, an announcement) is clear of the arc and wide enough for a line.
                                layout.Arc.Hits(layout.Below, 0).ShouldBeFalse($"{what}: the column under the target frame {layout.Below} is clear of the arc");
                                safe.Contains(layout.Below).ShouldBeTrue($"{what}: the column under the target frame {layout.Below}");
                                layout.Below.Width.ShouldBeGreaterThanOrEqualTo(60 * screen.UnitsPerDp, $"{what}: the column under the target frame");
                                (party > 0).ShouldBe(layout.PartyMode != PartyBlockMode.None, what);
                                risk.ShouldBe(layout.RiskPlace != RiskPlace.None, what);
                                checkedLayouts++;
                            }
        checkedLayouts.ShouldBe(48 * 3 * 2 * 2 * 2 * 2);
    }

    // ---- T-1064: the floating stick's zone ----

    private static readonly (string Name, double WidthDp, double HeightDp, UiPlatform Platform)[] StickScreens =
    [
        .. Screens, ("800x360 20:9", 800, 360, UiPlatform.Android), ("1600x720 20:9", 1600, 720, UiPlatform.Desktop), ("915x412 20:9", 915, 412, UiPlatform.Android),
    ];

    private static HudLayoutInput StickInput(ScreenMetrics screen, double scale, int party, bool risk, bool boss, bool dtr, bool map, bool mirrored)
    {
        var input = Input(screen, scale, party, risk, boss, dtr, map, events: true);
        input.Stick = true;
        input.StickRadiusDp = 56;
        input.Mirrored = mirrored;
        return input;
    }

    [Fact]
    public void With_the_stick_on_every_screen_at_every_scale_nothing_lies_over_anything_else_either_side()
    {
        var checkedLayouts = 0;
        foreach (var screenDef in StickScreens)
            foreach (var notch in new[] { false, true })
                foreach (var scale in Scales)
                    foreach (var mirrored in new[] { false, true })
                        foreach (var party in new[] { 0, 1, 4 })
                            foreach (var risk in new[] { false, true })
                                foreach (var boss in new[] { false, true })
                                    foreach (var dtr in new[] { false, true })
                                        foreach (var map in new[] { false, true })
                                        {
                                            var screen = Screen(screenDef.WidthDp, screenDef.HeightDp, screenDef.Platform, notch);
                                            var what = $"{screenDef.Name}, notch {notch}, scale {scale}, mirrored {mirrored}, party {party}, risk {risk}, boss {boss}, track {dtr}, map {map}";
                                            var layout = HudLayout.Compute(StickInput(screen, scale, party, risk, boss, dtr, map, mirrored));
                                            layout.Fits.ShouldBeTrue(what);
                                            layout.Stick.IsEmpty.ShouldBeFalse(what);
                                            var safe = new HudRect(0, 0, screen.Safe.Width, screen.Safe.Height);
                                            var parts = layout.Parts();
                                            for (var i = 0; i < parts.Length; i++)
                                            {
                                                if (parts[i].Rect.IsEmpty) continue;
                                                safe.Contains(parts[i].Rect).ShouldBeTrue($"{what}: {parts[i].Name} {parts[i].Rect} is inside the safe area {safe}");
                                                for (var j = i + 1; j < parts.Length; j++)
                                                    if (!(parts[i].InArc && parts[j].InArc))
                                                        parts[i].Rect.Intersects(parts[j].Rect).ShouldBeFalse($"{what}: {parts[i].Name} {parts[i].Rect} lies over {parts[j].Name} {parts[j].Rect}");
                                            }
                                            // The arc's circles are squares in Parts(); the zone must clear the whole arc, labels and badges too.
                                            layout.Arc.Hits(layout.Stick, 0).ShouldBeFalse($"{what}: the stick zone {layout.Stick} is clear of the arc");
                                            layout.Stick.Contains(layout.StickRest).ShouldBeTrue($"{what}: the resting ring {layout.StickRest} is inside the zone {layout.Stick}");
                                            layout.StickRadius.ShouldBeGreaterThanOrEqualTo(HudLayout.MinStickRadiusDp * screen.UnitsPerDp - 0.01, what);
                                            // The zone is the lower part of the left third (the right third mirrored), and it reaches the bottom.
                                            layout.Stick.Width.ShouldBe(screen.Safe.Width / 3, 0.01, what);
                                            layout.Stick.Bottom.ShouldBe(screen.Safe.Height, 0.01, what);
                                            if (mirrored) layout.Stick.Right.ShouldBe(screen.Safe.Width, 0.01, what);
                                            else layout.Stick.X.ShouldBe(0, 0.01, what);
                                            checkedLayouts++;
                                        }
        checkedLayouts.ShouldBe(StickScreens.Length * 2 * 4 * 2 * 3 * 2 * 2 * 2 * 2);
    }

    [Fact]
    public void The_stick_moves_the_chat_strip_out_of_the_left_third_at_16_9_and_20_9()
    {
        foreach (var (w, h) in new[] { (1280.0, 720.0), (1600.0, 720.0), (800.0, 360.0) })
        {
            var screen = Screen(w, h, w > 1000 ? UiPlatform.Desktop : UiPlatform.Android, false);
            var off = HudLayout.Compute(Input(screen, 1));
            off.Stick.IsEmpty.ShouldBeTrue("the stick off leaves the layout as before");
            var on = HudLayout.Compute(StickInput(screen, 1, 0, false, false, true, true, false));
            on.ChatButton.X.ShouldBeGreaterThanOrEqualTo(on.Stick.Right, $"{w}x{h}: the Chat button is right of the stick zone");
            on.Message.X.ShouldBeGreaterThanOrEqualTo(on.Stick.Right, $"{w}x{h}: the message line is right of the stick zone");
            on.StickRadius.ShouldBe(56 * screen.UnitsPerDp, 0.01, $"{w}x{h}: the stick has its full size on a quiet screen");
        }
    }

    [Fact]
    public void Mirrored_the_stick_is_on_the_right_and_the_arc_on_the_left()
    {
        var screen = Screen(1280, 720, UiPlatform.Desktop, false);
        var plain = HudLayout.Compute(StickInput(screen, 1, 0, false, false, true, true, false));
        var mirrored = HudLayout.Compute(StickInput(screen, 1, 0, false, false, true, true, true));
        mirrored.Mirrored.ShouldBeTrue();
        mirrored.Stick.X.ShouldBe(1280 - plain.Stick.Right, 0.01);
        mirrored.Arc.Attack.X.ShouldBe(1280 - plain.Arc.Attack.Right, 0.01);
        mirrored.Arc.Attack.CenterX.ShouldBeLessThan(640);
        mirrored.IdCard.Right.ShouldBe(1280 - plain.IdCard.X, 0.01);
        mirrored.Menu.X.ShouldBeLessThan(640);
    }

    [Fact]
    public void The_party_block_and_the_tracker_give_way_as_the_design_says()
    {
        PartyBlockRules.Mode(false, 1).ShouldBe(PartyBlockMode.Rows);
        PartyBlockRules.Mode(false, 1.5).ShouldBe(PartyBlockMode.Rows);
        PartyBlockRules.Mode(true, 1).ShouldBe(PartyBlockMode.Grid);
        PartyBlockRules.Mode(true, 1.25).ShouldBe(PartyBlockMode.Grid);
        PartyBlockRules.Mode(true, 1.5).ShouldBe(PartyBlockMode.Chip);
        PartyBlockRules.Standing(5, 1).ShouldBe(4);
        TrackerRules.Merged(false, 1.5, true).ShouldBeFalse();
        TrackerRules.Merged(true, 1, false).ShouldBeFalse();
        TrackerRules.Merged(true, 1, true).ShouldBeTrue();
        TrackerRules.Merged(true, 1.5, false).ShouldBeTrue();
    }

    private static void Near(HudRect rect, double x, double y, double width, double height, double within = 1.5)
    {
        rect.X.ShouldBe(x, within, rect.ToString());
        rect.Y.ShouldBe(y, within, rect.ToString());
        rect.Width.ShouldBe(width, within, rect.ToString());
        rect.Height.ShouldBe(height, within, rect.ToString());
    }
}
