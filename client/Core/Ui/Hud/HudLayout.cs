using System;
using Game.Client.Core.Ui.Kit;

namespace Game.Client.Core.Ui;

/// <summary>How the party block shows the other members (T-1046).</summary>
public enum PartyBlockMode
{
    /// <summary>Not in a party: no block.</summary>
    None,

    /// <summary>A row per member: icon, name, HP and SP.</summary>
    Rows,

    /// <summary>A grid two wide: name and HP.</summary>
    Grid,

    /// <summary>One line: how many of the party stand.</summary>
    Chip,
}

/// <summary>Where the risk mode's chip is (T-1046).</summary>
public enum RiskPlace
{
    /// <summary>No mode is on.</summary>
    None,

    /// <summary>In the left column.</summary>
    LeftColumn,

    /// <summary>Under the corner map (a short screen).</summary>
    UnderMap,

    /// <summary>No room for a chip: a mark at the head of the status row, as before the chip existed (T-1023).</summary>
    Mark,
}

/// <summary>What the HUD's layout depends on (T-1046): the screen, the UI scale, and which parts have something to show.</summary>
public struct HudLayoutInput
{
    /// <summary>The safe area's width, in canvas units.</summary>
    public double Width;

    /// <summary>The safe area's height, in canvas units.</summary>
    public double Height;

    /// <summary>Canvas units in one dp.</summary>
    public double Unit;

    /// <summary>The UI scale.</summary>
    public double Scale;

    /// <summary>The device family (for the touch minimum).</summary>
    public UiPlatform Platform;

    /// <summary>How many skill slots the arc shows (T-1082: one page of the bar).</summary>
    public int Slots;

    /// <summary>T-1082: how many pages the skill bar has; more than one puts the page button by the arc.</summary>
    public int Pages;

    /// <summary>The player wants the corner map, and the map has a picture.</summary>
    public bool Minimap;

    /// <summary>The smallest corner map worth showing, in dp.</summary>
    public double MinimapMinDp;

    /// <summary>How many other members the party has (0: no party).</summary>
    public int PartyOthers;

    /// <summary>A risk mode is on.</summary>
    public bool Risk;

    /// <summary>The target is a boss: the wide frame.</summary>
    public bool Boss;

    /// <summary>The server has sent a daily track.</summary>
    public bool Dtr;

    /// <summary>A live event is on (its chip goes under the corner map where there is room).</summary>
    public bool Events;

    /// <summary>T-1064: the floating stick is on: the lower third of the screen's left side is kept clear for it.</summary>
    public bool Stick;

    /// <summary>T-1064: the stick's radius in dp (the knob's reach); it gives way down to <see cref="HudLayout.MinStickRadiusDp"/> where the left column needs the room.</summary>
    public double StickRadiusDp;

    /// <summary>T-1064: the whole HUD mirrored left to right (the stick on the right, the skill arc on the left), for left-handed play.</summary>
    public bool Mirrored;

    /// <summary>The input for a screen.</summary>
    public static HudLayoutInput For(ScreenMetrics screen, double scale, int slots, int pages = 1)
    {
        var safe = screen.Safe;
        return new HudLayoutInput { Width = safe.Width, Height = safe.Height, Unit = screen.UnitsPerDp, Scale = scale, Platform = screen.Platform, Slots = slots, Pages = pages, MinimapMinDp = 72 };
    }
}

/// <summary>Where every part of the HUD is (T-1046), in canvas units from the safe area's top left. A part that is not shown has an empty rectangle.</summary>
public sealed class HudLayoutResult
{
    /// <summary>The ID card.</summary>
    public HudRect IdCard;

    /// <summary>The own statuses (one touch target).</summary>
    public HudRect StatusRow;

    /// <summary>The risk mode's chip.</summary>
    public HudRect Risk;

    /// <summary>The party block.</summary>
    public HudRect Party;

    /// <summary>The quest tracker (alone, or with the daily track on one chip when <see cref="Merged"/>).</summary>
    public HudRect Tracker;

    /// <summary>The daily track's chip.</summary>
    public HudRect Dtr;

    /// <summary>The corner map.</summary>
    public HudRect Minimap;

    /// <summary>The live event's chip under the corner map.</summary>
    public HudRect EventChip;

    /// <summary>The Menu button.</summary>
    public HudRect Menu;

    /// <summary>The Bag button.</summary>
    public HudRect Bag;

    /// <summary>The target frame, or the boss frame.</summary>
    public HudRect Target;

    /// <summary>The column under the target frame: the reconnect banner, the autopilot indicator, an announcement and the phase cue stack here.</summary>
    public HudRect Below;

    /// <summary>The Chat button.</summary>
    public HudRect ChatButton;

    /// <summary>The band of the last chat lines beside it.</summary>
    public HudRect ChatBand;

    /// <summary>The message line: above the chat strip, or (<see cref="SharedLine"/>) the band itself.</summary>
    public HudRect Message;

    /// <summary>The skill arc.</summary>
    public SkillArc Arc = null!;

    /// <summary>
    /// T-1064: where the floating stick lives: a touch that starts here (and not on a control) is the stick's. The lower part of the screen's left third (the
    /// right third when mirrored), clear of every other part. Empty when the stick is off.
    /// </summary>
    public HudRect Stick;

    /// <summary>T-1064: where the stick rests while no thumb holds it (a faint ring), inside <see cref="Stick"/>.</summary>
    public HudRect StickRest;

    /// <summary>T-1064: the stick's radius in canvas units, as it fits this screen.</summary>
    public double StickRadius;

    /// <summary>How the party block is drawn.</summary>
    public PartyBlockMode PartyMode;

    /// <summary>Where the risk chip is.</summary>
    public RiskPlace RiskPlace;

    /// <summary>The tracker and the daily track share one chip.</summary>
    public bool Merged;

    /// <summary>T-1064: the layout is mirrored left to right (<see cref="HudLayout.Mirror"/>).</summary>
    public bool Mirrored;

    /// <summary>Chat lines, messages and announcements share the one line beside the Chat button.</summary>
    public bool SharedLine;

    /// <summary>An announcement has its own place under the target frame (a screen that is not short); else it takes the message line while it shows.</summary>
    public bool AnnouncementBelow;

    /// <summary>The scale the ID card and the target frame are drawn at: the UI scale, capped on a short screen and where the top row is too narrow.</summary>
    public double CardScale;

    /// <summary>True when everything found its room; false means two parts still overlap (a screen smaller than any the game supports).</summary>
    public bool Fits = true;

    /// <summary>
    /// Every part with a name, for a check that none lies over another. <c>InArc</c> marks the Attack button and the slots: they are circles, checked against each
    /// other by their middles (<see cref="SkillArcLayout.Distance"/>), not by these squares.
    /// </summary>
    public (string Name, HudRect Rect, bool InArc)[] Parts()
    {
        var parts = new System.Collections.Generic.List<(string, HudRect, bool)>
        {
            ("the ID card", IdCard, false), ("the status row", StatusRow, false), ("the risk chip", Risk, false), ("the party block", Party, false), ("the tracker", Tracker, false),
            ("the daily track", Dtr, false), ("the corner map", Minimap, false), ("the event chip", EventChip, false), ("the Menu button", Menu, false), ("the Bag button", Bag, false),
            ("the target frame", Target, false), ("the column under the target frame", Below, false), ("the Chat button", ChatButton, false), ("the chat band", ChatBand, false), ("the Attack button", Arc.Attack, true),
            ("the stick zone", Stick, false), ("the page button", Arc.Page, false),   // T-1082: a square button, checked against the slots' squares too
        };
        if (!SharedLine) parts.Add(("the message line", Message, false));
        for (var i = 0; i < Arc.Slots.Length; i++) parts.Add(("slot " + (i + 1), Arc.Reach(i), true));
        return parts.ToArray();
    }
}

/// <summary>
/// The HUD's layout (T-1046, design D-1045 "HUD, direction A, arc layout"): the ID card top left with the statuses, the party and the tracker under it; the target
/// frame top centre; Menu, Bag and the corner map top right; the chat strip with one message line bottom centre; the skill arc bottom right. Sizes are the design's
/// in dp times the UI scale. Where a screen has no room the design's fallbacks apply, in this order: the corner map is hidden, the arc grows less, the tracker and
/// the daily track share one chip, the party block becomes a grid and then one line, the chat lines and the messages share the line beside the Chat button, and the
/// risk chip becomes a mark in the status row. Pure numbers: tested for every screen of the layout matrix.
/// </summary>
public static class HudLayout
{
    /// <summary>The narrowest target frame, in dp at the card's scale; the ID card gives way before the frame gets narrower.</summary>
    public const double MinTargetDp = 130;

    /// <summary>The narrowest chat band worth showing beside the Chat button in the centred strip, in dp.</summary>
    public const double MinBandDp = 140;

    /// <summary>How tall the column under the target frame is on a screen that is not short, in dp: room for the reconnect banner, the autopilot indicator and an announcement.</summary>
    public const double BelowDp = 150;

    /// <summary>The smallest scale the arc is drawn at when it has to make room for the buttons above it.</summary>
    public const double MinArcScale = 0.8;

    /// <summary>T-1064: the share of the safe area's width the stick zone takes (the left third).</summary>
    public const double StickZoneShare = 1.0 / 3;

    /// <summary>T-1064: the smallest stick radius, in dp, the zone shrinks to before the left column gives way further.</summary>
    public const double MinStickRadiusDp = 32;

    /// <summary>T-1064: how much the stick's radius gives way at a time, in dp.</summary>
    public const double StickRadiusStepDp = 4;

    /// <summary>
    /// T-1082: the narrowest shared line beside the Chat button, in dp at the UI scale: a message's frame, its glyph and a word (measured: the message line's
    /// chrome is 54 dp at 100%). Where the band would be narrower the arc grows less, down to <see cref="MinArcScale"/>, as where it meets the buttons above it.
    /// </summary>
    public const double MinSharedBandDp = 60;

    /// <summary>Lays the HUD out.</summary>
    public static HudLayoutResult Compute(HudLayoutInput input)
    {
        // T-1082: a shared line too narrow for a message (a short screen at a large scale with the stick on) makes the arc grow less, as the buttons do.
        var cap = double.MaxValue;
        while (true)
        {
            var result = Compute(input, cap);
            var u = input.Unit > 0 ? input.Unit : 1;
            var s = input.Scale > 0 ? input.Scale : 1;
            var tooNarrow = result.SharedLine && result.ChatBand.Width < MinSharedBandDp * s * u - 0.01;
            if (!tooNarrow || result.Arc.Scale <= MinArcScale + 1e-9)
            {
                if (input.Mirrored) Mirror(result, input.Width);
                return result;
            }
            cap = Math.Max(MinArcScale, result.Arc.Scale - 0.05);
        }
    }

    private static HudLayoutResult Compute(HudLayoutInput input, double arcCap)
    {
        var w = input.Width;
        var h = input.Height;
        var u = input.Unit > 0 ? input.Unit : 1;
        var s = input.Scale > 0 ? input.Scale : 1;
        var isShort = KitRules.IsShort(h / u);
        double Px(double dp) => dp * s * u;
        double Target(double dp) => TouchTargetRules.TargetDp(input.Platform, dp, s) * u;
        var result = new HudLayoutResult();
        var m = Px(isShort ? 8 : 12);
        var g = Px(isShort ? 6 : 8);

        // ---- the top right: Menu, Bag, the corner map; and the arc under them ----
        var button = Target(UiSizes.HudButton.For(isShort));
        var buttonGap = Px(6);
        var mapSide = Math.Max(Px(UiSizes.Minimap.For(isShort)), input.MinimapMinDp * u);   // never smaller than the smallest map worth showing (T-812)
        var map = input.Minimap;
        var arcScale = Math.Min(arcCap, KitRules.CappedScale(s, isShort, KitRules.ArcShortCap));
        var cardScale = KitRules.CappedScale(s, isShort, KitRules.IdCardShortCap);
        var cardWidthDp = UiSizes.IdCardWidth.For(isShort);
        double rightLeft;
        while (true)
        {
            if (map)
            {
                result.Minimap = new HudRect(w - m - mapSide, m, mapSide, mapSide);
                result.Menu = new HudRect(result.Minimap.X - g - button, m, button, button);
                result.Bag = new HudRect(result.Menu.X, m + button + buttonGap, button, button);
                rightLeft = result.Menu.X;
            }
            else
            {
                result.Minimap = default;
                result.Menu = new HudRect(w - m - button, m, button, button);
                result.Bag = new HudRect(result.Menu.X - buttonGap - button, m, button, button);
                rightLeft = result.Bag.X;
            }
            // The top row holds the card and at least a narrow target frame; the corner map goes before the card shrinks.
            var room = rightLeft - 2 * g - m;
            if (map && (cardWidthDp + MinTargetDp) * cardScale * u > room)
            {
                map = false;
                continue;
            }
            result.Arc = SkillArcLayout.Compute(input.Slots, w, h, u, arcScale, input.Platform, isShort, input.Pages);
            if (!result.Arc.Hits(result.Minimap, g / 2) && !result.Arc.Hits(result.Menu, g / 2) && !result.Arc.Hits(result.Bag, g / 2)) break;
            if (map) map = false;
            else if (arcScale > MinArcScale + 1e-9) arcScale = Math.Max(MinArcScale, arcScale - 0.05);
            else
            {
                result.Fits = false;
                break;
            }
        }
        var topRoom = rightLeft - 2 * g - m;
        if ((cardWidthDp + MinTargetDp) * cardScale * u > topRoom) cardScale = Math.Max(0.5, topRoom / ((cardWidthDp + MinTargetDp) * u));
        result.CardScale = cardScale;
        var arc = result.Arc;

        // The live event's chip under the corner map, where that clears the arc.
        if (input.Events && map && !isShort)
        {
            var chip = new HudRect(result.Minimap.X, result.Minimap.Bottom + g, mapSide, Px(30));
            if (!arc.Hits(chip, g / 2)) result.EventChip = chip;
        }

        // ---- the top left and the top centre ----
        var cardWidth = cardWidthDp * cardScale * u;
        result.IdCard = new HudRect(m, m, cardWidth, UiSizes.IdCardHeight.For(isShort) * cardScale * u);
        var spanLeft = result.IdCard.Right + g;
        var spanRight = rightLeft - g;
        var frameWidth = Math.Min((input.Boss ? UiSizes.BossFrameWidth : UiSizes.TargetFrameWidth).For(isShort) * cardScale * u, spanRight - spanLeft);
        var frameHeight = (input.Boss ? UiSizes.BossFrameHeight : UiSizes.TargetFrameHeight).For(isShort) * cardScale * u;
        result.Target = new HudRect(Centred(w / 2, frameWidth, spanLeft, spanRight), m, frameWidth, frameHeight);
        // The column under the frame keeps clear of the arc's upper slots, which reach in under the buttons on a short screen.
        // On a short screen it is one line high (the indicator at the touch minimum, or the banner), and an announcement goes on the message line.
        var belowTop = result.Target.Bottom + Px(6);
        var belowHeight = isShort ? TouchTargetRules.MinTarget(input.Platform) * u + Px(4) : Px(BelowDp);
        result.AnnouncementBelow = !isShort;
        var belowRight = spanRight;
        for (var i = 0; i < arc.Slots.Length; i++)
            if (arc.Reach(i).Y < belowTop + belowHeight + g / 2) belowRight = Math.Min(belowRight, arc.Reach(i).X - g);
        if (!arc.Page.IsEmpty && arc.Page.Y < belowTop + belowHeight + g / 2) belowRight = Math.Min(belowRight, arc.Page.X - g);   // T-1082
        belowRight = Math.Max(spanLeft, belowRight);
        var belowWidth = Math.Min(Px(isShort ? 300 : 470), belowRight - spanLeft);
        result.Below = new HudRect(Centred(w / 2, belowWidth, spanLeft, belowRight), belowTop, belowWidth, belowHeight);

        // ---- the left column, as the design draws it for this screen ----
        var others = Math.Max(0, input.PartyOthers);
        var mode = others == 0 ? PartyBlockMode.None : PartyBlockRules.Mode(isShort, s);
        var merged = TrackerRules.Merged(isShort, s, others > 0) || !input.Dtr;
        var risk = !input.Risk ? RiskPlace.None : isShort ? RiskPlace.UnderMap : RiskPlace.LeftColumn;
        var riskHeight = Target(44);
        if (risk == RiskPlace.UnderMap)
        {
            var under = map ? result.Minimap.Bottom : Math.Max(result.Menu.Bottom, result.Bag.Bottom);
            var chipWide = map ? mapSide : 2 * button + buttonGap;   // as wide as what it hangs under, so it stays clear of the frame and the button beside it
            var chip = new HudRect(w - m - chipWide, under + g, chipWide, riskHeight);
            if (arc.Hits(chip, g / 2)) risk = RiskPlace.LeftColumn;
            else result.Risk = chip;
        }

        // ---- T-1064: the stick zone, the chat strip and the left column, tried with the stick's radius giving way until the column fits ----
        var fitsAbove = result.Fits;
        var stickDp = input.Stick ? Math.Max(MinStickRadiusDp, input.StickRadiusDp) : 0;
        var startMode = mode;
        var startRisk = risk;
        var startMerged = merged;
        while (true)
        {
            mode = startMode;
            risk = startRisk;
            merged = startMerged;
            result.Fits = fitsAbove;
            LayoutBottom(input, result, stickDp, ref mode, ref risk, ref merged);
            if (result.Fits || !input.Stick || stickDp <= MinStickRadiusDp + 1e-9) break;
            stickDp = Math.Max(MinStickRadiusDp, stickDp - StickRadiusStepDp);
        }
        result.PartyMode = mode;
        result.Merged = merged;
        result.RiskPlace = risk;
        return result;
    }

    /// <summary>
    /// The bottom of the screen and the left column: the stick zone (T-1064) in the lower left third, the chat strip centred where the stick, the left column and
    /// the arc leave room (else beside the stick with one shared line), and the left column giving way step by step until it ends above the zone and the strip.
    /// </summary>
    private static void LayoutBottom(HudLayoutInput input, HudLayoutResult result, double stickDp, ref PartyBlockMode mode, ref RiskPlace risk, ref bool merged)
    {
        var w = input.Width;
        var h = input.Height;
        var u = input.Unit > 0 ? input.Unit : 1;
        var s = input.Scale > 0 ? input.Scale : 1;
        var isShort = KitRules.IsShort(h / u);
        double Px(double dp) => dp * s * u;
        double Target(double dp) => TouchTargetRules.TargetDp(input.Platform, dp, s) * u;
        var m = Px(isShort ? 8 : 12);
        var g = Px(isShort ? 6 : 8);
        var arc = result.Arc;
        var cardWidth = result.IdCard.Width;
        var chipWidth = Px(UiSizes.PartyRowWidth.For(isShort));
        var trackerWidth = Px(UiSizes.TrackerWidth.For(isShort));
        var others = Math.Max(0, input.PartyOthers);
        var riskHeight = Target(44);

        // ---- T-1064: the stick zone: the left third, as high as the ring and the margin under it ----
        var stickRight = 0.0;
        if (input.Stick)
        {
            var radius = stickDp * u;
            var zoneHeight = Math.Min(h / 2, 2 * radius + m);   // the ring and the margin under it; the gap above is the column's
            result.Stick = new HudRect(0, h - zoneHeight, w * StickZoneShare, zoneHeight);
            result.StickRadius = radius;
            result.StickRest = HudRect.Around(m + radius, h - m - radius, 2 * radius);
            stickRight = result.Stick.Right;
        }
        else
        {
            result.Stick = default;
            result.StickRest = default;
            result.StickRadius = 0;
        }

        // ---- the chat strip: centred where the left column, the stick and the arc leave room, else beside the stick (or from the left edge) with one shared line ----
        var chat = Target(UiSizes.HudChatButton.For(isShort));
        var stripY = h - m - chat;
        // The strip and the message line above it (which grows upward with its text) clear the left column and, with the stick on, the stick zone.
        var columnRight = Math.Max(m + Math.Max(chipWidth, trackerWidth), stickRight);
        var half = Math.Min(w / 2 - (columnRight + g), arc.Bounds.X - g - w / 2);
        var stripWidth = Math.Min(Px(isShort ? 283 : 430), 2 * half);
        result.SharedLine = stripWidth < chat + Px(6) + Px(MinBandDp) || (isShort && s >= 1.5 - 1e-9);
        double limit;
        if (!result.SharedLine)
        {
            result.ChatButton = new HudRect(w / 2 - stripWidth / 2, stripY, chat, chat);
            result.ChatBand = new HudRect(result.ChatButton.Right + Px(6), stripY, stripWidth - chat - Px(6), chat);
            var messageWidth = Math.Min(Px(520), 2 * half);
            var messageHeight = Px(UiSizes.MessageLine.For(isShort));
            result.Message = new HudRect(w / 2 - messageWidth / 2, stripY - Px(10) - messageHeight, messageWidth, messageHeight);
            limit = h - m;
        }
        else
        {
            result.ChatButton = new HudRect(input.Stick ? stickRight + g : m, stripY, chat, chat);
            result.ChatBand = new HudRect(result.ChatButton.Right + Px(6), stripY, Math.Max(0, arc.Bounds.X - g - result.ChatButton.Right - Px(6)), chat);
            result.Message = result.ChatBand;
            limit = stripY - g;
        }
        if (input.Stick) limit = Math.Min(limit, result.Stick.Y - g);   // T-1064: the column ends above the stick zone

        // ---- the left column again, giving way step by step until it ends above its limit ----
        var beside = false;   // the party's one line and the tracker share a row
        for (var step = 0; ; step++)
        {
            var y = result.IdCard.Bottom + g;
            result.StatusRow = new HudRect(m, y, cardWidth, Math.Max(Target(44), Px(UiSizes.StatusIcon.For(isShort) + 18)));
            y = result.StatusRow.Bottom + g;
            if (risk == RiskPlace.LeftColumn)
            {
                result.Risk = new HudRect(m, y, chipWidth, riskHeight);
                y = result.Risk.Bottom + g;
            }
            else if (risk != RiskPlace.UnderMap) result.Risk = default;
            result.Party = mode switch
            {
                PartyBlockMode.Rows => new HudRect(m, y, chipWidth, Math.Max(Target(44), others * Px(44))),
                PartyBlockMode.Grid => new HudRect(m, y, chipWidth, Math.Max(Target(44), ((others + 1) / 2) * Px(32))),
                PartyBlockMode.Chip => new HudRect(m, y, beside ? Px(96) : chipWidth, Target(44)),
                _ => default,
            };
            if (mode != PartyBlockMode.None && !beside) y = result.Party.Bottom + g;
            if (merged)
            {
                var x = beside ? result.Party.Right + g : m;
                result.Tracker = new HudRect(x, y, Math.Max(Target(44), (beside ? m + trackerWidth : x + chipWidth) - x), Target(44));
                result.Dtr = default;
            }
            else
            {
                result.Tracker = new HudRect(m, y, trackerWidth, Target(isShort ? 50 : 60));
                result.Dtr = new HudRect(m, result.Tracker.Bottom + g, trackerWidth, Target(44));
            }
            var bottom = merged ? result.Tracker.Bottom : result.Dtr.Bottom;
            if (bottom <= limit + 0.5) break;
            // Too tall: the next fallback.
            if (!merged) merged = true;
            else if (mode == PartyBlockMode.Rows) mode = PartyBlockMode.Grid;
            else if (mode == PartyBlockMode.Grid) mode = PartyBlockMode.Chip;
            else if (risk == RiskPlace.LeftColumn) risk = RiskPlace.Mark;
            else if (mode == PartyBlockMode.Chip && !beside) beside = true;
            else
            {
                result.Fits = false;
                break;
            }
        }
    }

    /// <summary>T-1064: the layout mirrored left to right inside a safe area <paramref name="width"/> wide (the stick on the right, the arc on the left).</summary>
    public static void Mirror(HudLayoutResult result, double width)
    {
        HudRect M(HudRect r) => r.IsEmpty ? r : new HudRect(width - r.Right, r.Y, r.Width, r.Height);
        result.IdCard = M(result.IdCard);
        result.StatusRow = M(result.StatusRow);
        result.Risk = M(result.Risk);
        result.Party = M(result.Party);
        result.Tracker = M(result.Tracker);
        result.Dtr = M(result.Dtr);
        result.Minimap = M(result.Minimap);
        result.EventChip = M(result.EventChip);
        result.Menu = M(result.Menu);
        result.Bag = M(result.Bag);
        result.Target = M(result.Target);
        result.Below = M(result.Below);
        result.ChatButton = M(result.ChatButton);
        result.ChatBand = M(result.ChatBand);
        result.Message = M(result.Message);
        result.Stick = M(result.Stick);
        result.StickRest = M(result.StickRest);
        var arc = result.Arc;
        var slots = new HudRect[arc.Slots.Length];
        for (var i = 0; i < slots.Length; i++) slots[i] = M(arc.Slots[i]);
        result.Arc = new SkillArc(M(arc.Attack), slots, M(arc.Bounds), arc.Scale, arc.LabelRise, arc.BadgeDrop, M(arc.Page));
        result.Mirrored = !result.Mirrored;
    }

    /// <summary>The left edge of something <paramref name="width"/> wide centred on <paramref name="center"/>, moved as little as needed to lie between two edges.</summary>
    public static double Centred(double center, double width, double left, double right)
    {
        var x = center - width / 2;
        if (x + width > right) x = right - width;
        if (x < left) x = left;
        return x;
    }
}

/// <summary>How the party block is drawn (T-1046): a row per member; on a short screen a grid two wide; on a short screen at 150% one line.</summary>
public static class PartyBlockRules
{
    /// <summary>The mode the design draws for a screen and scale, before the layout's fallbacks.</summary>
    public static PartyBlockMode Mode(bool shortScreen, double scale) => !shortScreen ? PartyBlockMode.Rows : scale >= 1.5 - 1e-9 ? PartyBlockMode.Chip : PartyBlockMode.Grid;

    /// <summary>How many of a party stand: everyone but the fallen.</summary>
    public static int Standing(int members, int fallen) => Math.Max(0, members - Math.Max(0, fallen));
}

/// <summary>When the quest tracker and the daily track share one chip (T-1046): on a short screen while in a party, and on a short screen at 150%.</summary>
public static class TrackerRules
{
    /// <summary>True when the design draws one chip for both.</summary>
    public static bool Merged(bool shortScreen, double scale, bool inParty) => shortScreen && (inParty || scale >= 1.5 - 1e-9);
}
