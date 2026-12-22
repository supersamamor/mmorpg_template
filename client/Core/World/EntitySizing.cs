using System;

namespace Game.Client.Core.World;

/// <summary>
/// Where the things drawn around an entity go for a model of a given size (T-1043): the HP bar and what sits on it, the floating numbers, the target ring
/// and the tap area. Every rule returns what the client always used for a model no taller than TallHeight (any character, any ordinary monster), so nothing moves for those; a taller or wider
/// model (a boss at its ladder size) pushes them out. The size is the model's own, as the theme scales it: nothing here is content. Pure.
/// </summary>
public static class EntitySizing
{
    /// <summary>Where the HP bar always was: just above a character's head.</summary>
    public const double DefaultBarHeight = 2.05;

    /// <summary>Where a floating number always started.</summary>
    public const double DefaultNumberHeight = 1.7;

    /// <summary>The gap between a tall model's top and its HP bar.</summary>
    public const double BarGap = 0.25;

    /// <summary>How far up a tall model its numbers start: over the chest, not over the head (the head of a tall model near the top of the screen would push them off it).</summary>
    public const double NumberShare = 0.6;

    /// <summary>The half width of a body the target ring was drawn for.</summary>
    public const double DefaultRadius = 0.45;

    /// <summary>
    /// A model taller than this may hide a character behind it and is faded when it does (§7.2 "Tall models"): above any character with headgear (the
    /// placeholder characters are 2.1 to 2.2 cells tall), below every boss on the size ladder and its placeholder.
    /// </summary>
    public const double TallHeight = 2.5;

    /// <summary>The height of the HP bar above the ground for a model <paramref name="height"/> tall (0: not known yet).</summary>
    public static double BarHeight(double height) => height > TallHeight ? height + BarGap : DefaultBarHeight;

    /// <summary>The height a floating number starts at.</summary>
    public static double NumberHeight(double height) => height > TallHeight ? Math.Max(DefaultNumberHeight, height * NumberShare) : DefaultNumberHeight;

    /// <summary>What the target ring is scaled by for a body <paramref name="radius"/> wide to each side (0: not known yet).</summary>
    public static double RingScale(double radius) => Math.Max(1, radius / DefaultRadius);

    /// <summary>The height of the point a tap is measured to: <paramref name="lift"/> as always, the middle of a model taller than <see cref="TallHeight"/>.</summary>
    public static double PickLift(double lift, double height) => height > TallHeight ? height / 2 : lift;

    /// <summary>How far above that point a tap still counts: <paramref name="reach"/> as always, half of a tall model, so its whole body can be tapped.</summary>
    public static double PickReach(double reach, double height) => height > TallHeight ? height / 2 : reach;
}
