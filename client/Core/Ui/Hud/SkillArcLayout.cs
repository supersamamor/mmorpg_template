using System;

namespace Game.Client.Core.Ui;

/// <summary>A rectangle of the HUD's layout, in canvas units from the safe area's top left (T-1046). Pure numbers, so the layout is tested without a screen.</summary>
public readonly struct HudRect
{
    /// <summary>A rectangle from its top left and size.</summary>
    public HudRect(double x, double y, double width, double height)
    {
        X = x;
        Y = y;
        Width = Math.Max(0, width);
        Height = Math.Max(0, height);
    }

    /// <summary>The left edge.</summary>
    public double X { get; }

    /// <summary>The top edge.</summary>
    public double Y { get; }

    /// <summary>The width.</summary>
    public double Width { get; }

    /// <summary>The height.</summary>
    public double Height { get; }

    /// <summary>The right edge.</summary>
    public double Right => X + Width;

    /// <summary>The bottom edge.</summary>
    public double Bottom => Y + Height;

    /// <summary>The middle, across.</summary>
    public double CenterX => X + Width / 2;

    /// <summary>The middle, down.</summary>
    public double CenterY => Y + Height / 2;

    /// <summary>True when it has no area: the part is not shown.</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>A square of <paramref name="side"/> around a centre.</summary>
    public static HudRect Around(double centerX, double centerY, double side) => new HudRect(centerX - side / 2, centerY - side / 2, side, side);

    /// <summary>The rectangle grown by <paramref name="by"/> on every side.</summary>
    public HudRect Grow(double by) => new HudRect(X - by, Y - by, Width + 2 * by, Height + 2 * by);

    /// <summary>True when both have area and share more than a hair of it.</summary>
    public bool Intersects(HudRect other) =>
        !IsEmpty && !other.IsEmpty && X < other.Right - 0.01 && other.X < Right - 0.01 && Y < other.Bottom - 0.01 && other.Y < Bottom - 0.01;

    /// <summary>True when <paramref name="other"/> lies inside this one.</summary>
    public bool Contains(HudRect other) => other.X >= X - 0.01 && other.Y >= Y - 0.01 && other.Right <= Right + 0.01 && other.Bottom <= Bottom + 0.01;

    /// <inheritdoc />
    public override string ToString() => $"({X:0},{Y:0} {Width:0}x{Height:0})";
}

/// <summary>Where the Attack button and the skill slots are (T-1046): squares around circles, in canvas units from the safe area's top left.</summary>
public sealed class SkillArc
{
    /// <summary>An arc with its parts.</summary>
    public SkillArc(HudRect attack, HudRect[] slots, HudRect bounds, double scale, double labelRise, double badgeDrop)
    {
        Attack = attack;
        Slots = slots;
        Bounds = bounds;
        Scale = scale;
        LabelRise = labelRise;
        BadgeDrop = badgeDrop;
    }

    /// <summary>The Attack button.</summary>
    public HudRect Attack { get; }

    /// <summary>The slots in order, slot 1 first.</summary>
    public HudRect[] Slots { get; }

    /// <summary>Everything the arc covers, with each slot's label above it and its cost badge under it.</summary>
    public HudRect Bounds { get; }

    /// <summary>The UI scale the arc was drawn at (capped on a short screen).</summary>
    public double Scale { get; }

    /// <summary>How far a slot's state label stands above the slot.</summary>
    public double LabelRise { get; }

    /// <summary>How far a slot's cost badge hangs under the slot.</summary>
    public double BadgeDrop { get; }

    /// <summary>A slot with its label and badge.</summary>
    public HudRect Reach(int slot) => new HudRect(Slots[slot].X, Slots[slot].Y - LabelRise, Slots[slot].Width, Slots[slot].Height + LabelRise + BadgeDrop);

    /// <summary>True when <paramref name="rect"/> lies over the Attack button or a slot (with its label and badge), nearer than <paramref name="gap"/>.</summary>
    public bool Hits(HudRect rect, double gap)
    {
        if (rect.IsEmpty) return false;
        var grown = rect.Grow(gap);
        if (grown.Intersects(Attack)) return true;
        for (var i = 0; i < Slots.Length; i++)
            if (grown.Intersects(Reach(i))) return true;
        return false;
    }
}

/// <summary>
/// The skill arc of the HUD (T-1046, design D-1045 "HUD, arc layout"): the Attack button in the bottom right corner, and the slots on rings around it, three to a
/// ring. The first ring holds slots 1 to 3 at 0, 45 and 90 degrees (left of the button, then up to above it); the second holds 4 to 6 at 15, 45 and 75 degrees; a
/// third (the count is client config, only six are designed) at 20, 45 and 70. Sizes are the design's at 720p (Attack 92, slot 60) and on a short screen (80, 50),
/// times the scale, never under the platform's touch minimum; the rings follow the sizes, so nothing overlaps at any scale.
/// </summary>
public static class SkillArcLayout
{
    /// <summary>How many slots a ring holds.</summary>
    public const int PerRing = 3;

    /// <summary>The most slots the arc places (the config allows up to 12; more than this many are not shown).</summary>
    public const int MaxSlots = 9;

    /// <summary>
    /// Places the arc inside a safe area of <paramref name="width"/> x <paramref name="height"/> canvas units. <paramref name="unit"/> is canvas units per dp and
    /// <paramref name="scale"/> the scale the arc is drawn at (the caller caps it on a short screen).
    /// </summary>
    public static SkillArc Compute(int slots, double width, double height, double unit, double scale, UiPlatform platform, bool shortScreen)
    {
        slots = Math.Max(0, Math.Min(MaxSlots, slots));
        double Px(double dp) => dp * scale * unit;
        double Target(double dp) => TouchTargetRules.TargetDp(platform, dp, scale) * unit;
        var attack = Target(Kit.UiSizes.AttackButton.For(shortScreen));
        var slot = Target(Kit.UiSizes.SkillSlot.For(shortScreen));
        var marginRight = Px(shortScreen ? 14 : 18);
        var marginBottom = Px(shortScreen ? 16 : 20);
        var ringGap = Px(shortScreen ? 15 : 16);
        var betweenRings = Px(8);
        var centerX = width - marginRight - attack / 2;
        var centerY = height - marginBottom - attack / 2;
        var attackRect = HudRect.Around(centerX, centerY, attack);
        var rects = new HudRect[slots];
        var rise = Px(12);
        var drop = Px(10);
        double left = attackRect.X, top = attackRect.Y, right = attackRect.Right, bottom = attackRect.Bottom;
        for (var i = 0; i < slots; i++)
        {
            var ring = i / PerRing;
            var radius = attack / 2 + slot / 2 + ringGap + ring * (slot + betweenRings);
            var first = ring == 0 ? 0.0 : ring == 1 ? 15.0 : 20.0;
            var angle = (first + (i % PerRing) * (90.0 - 2 * first) / (PerRing - 1)) * Math.PI / 180;
            var rect = HudRect.Around(centerX - radius * Math.Cos(angle), centerY - radius * Math.Sin(angle), slot);
            rects[i] = rect;
            left = Math.Min(left, rect.X);
            top = Math.Min(top, rect.Y - rise);
            right = Math.Max(right, rect.Right);
            bottom = Math.Max(bottom, rect.Bottom + drop);
        }
        return new SkillArc(attackRect, rects, new HudRect(left, top, right - left, bottom - top), scale, rise, drop);
    }

    /// <summary>The distance between the middles of two squares.</summary>
    public static double Distance(HudRect a, HudRect b) => Math.Sqrt((a.CenterX - b.CenterX) * (a.CenterX - b.CenterX) + (a.CenterY - b.CenterY) * (a.CenterY - b.CenterY));
}
