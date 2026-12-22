using System;

namespace Game.Client.Core;

/// <summary>The ground a fixed-pitch camera shows, around the point it looks at. All in cells, since 1 cell = 1 world unit.</summary>
public readonly struct VisibleGround
{
    /// <summary>Creates a measurement.</summary>
    public VisibleGround(double farHalfWidth, double middleHalfWidth, double nearHalfWidth, double far, double near)
    {
        FarHalfWidth = farHalfWidth;
        MiddleHalfWidth = middleHalfWidth;
        NearHalfWidth = nearHalfWidth;
        Far = far;
        Near = near;
    }

    /// <summary>Half the width along the top of the screen.</summary>
    public double FarHalfWidth { get; }

    /// <summary>Half the width through the player.</summary>
    public double MiddleHalfWidth { get; }

    /// <summary>Half the width along the bottom of the screen.</summary>
    public double NearHalfWidth { get; }

    /// <summary>From the player to the top of the screen.</summary>
    public double Far { get; }

    /// <summary>From the player to the bottom of the screen.</summary>
    public double Near { get; }

    /// <summary>The farthest any visible ground is from the player on one axis (Chebyshev), which is what the AOI's reach must cover.</summary>
    public double Reach => Math.Max(Math.Max(FarHalfWidth, NearHalfWidth), Math.Max(Far, Near));
}

/// <summary>The camera's geometry: where it sits and what it shows. Godot's vertical field of view is fixed; the horizontal one follows the aspect.</summary>
public static class CameraMath
{
    /// <summary>The ground visible for a camera looking at the plane from <paramref name="distance"/>, <paramref name="pitchDegrees"/> below the horizon.</summary>
    public static VisibleGround Visible(double pitchDegrees, double fovDegrees, double distance, double aspect)
    {
        var pitch = pitchDegrees * Math.PI / 180;
        var half = fovDegrees * Math.PI / 360;
        var height = distance * Math.Sin(pitch);
        var target = distance * Math.Cos(pitch);
        var tanHalf = Math.Tan(half);

        double Depth(double below) => height * Math.Cos(half) / Math.Sin(below);

        var far = height / Math.Tan(pitch - half) - target;
        var near = target - height / Math.Tan(pitch + half);
        var perDepth = aspect * tanHalf;
        return new VisibleGround(perDepth * Depth(pitch - half), perDepth * distance, perDepth * Depth(pitch + half), far, near);
    }

    /// <summary>
    /// How tall something may be and still be whole on screen (T-1043): the height at which the top edge of the view passes over a point
    /// <paramref name="north"/> cells beyond the followed point (negative: nearer the camera). Below 0: even the ground there is off screen.
    /// </summary>
    public static double VisibleHeight(double pitchDegrees, double fovDegrees, double distance, double north)
    {
        var pitch = pitchDegrees * Math.PI / 180;
        var half = fovDegrees * Math.PI / 360;
        return distance * Math.Sin(pitch) - (distance * Math.Cos(pitch) + north) * Math.Tan(pitch - half);
    }

    /// <summary>
    /// One step of the eased move toward a camera zone's distance scale (T-1043): <paramref name="current"/> moved toward <paramref name="target"/>
    /// over <paramref name="dt"/> seconds, exponentially, so that about 95% of the way takes <paramref name="seconds"/>. It lands exactly on the
    /// target once within a thousandth, and at once when <paramref name="seconds"/> is 0 or less.
    /// </summary>
    public static double Ease(double current, double target, double dt, double seconds)
    {
        if (!(seconds > 0) || Math.Abs(target - current) < 1e-3) return target;
        if (!(dt > 0)) return current;
        return target + (current - target) * Math.Exp(-3 * dt / seconds);
    }

    /// <summary>
    /// Whether a model hides a character from the fixed camera (T-1043, "Tall models"): the model stands at (<paramref name="modelX"/>, <paramref name="modelZ"/>),
    /// <paramref name="height"/> tall and <paramref name="radius"/> wide to each side, and the character at the other point. With the camera looking north
    /// from <paramref name="pitchDegrees"/> above, a piece <c>h</c> high hides <c>h / tan(pitch)</c> cells north of it (0.84 h at 50 degrees), so the
    /// character is hidden when it stands within the model's width and north of it within that shadow, or level with it (in its own row: inside the model
    /// or at its side). A character south of the model is in front of it. A model no taller than <paramref name="ignoreBelow"/> hides nobody worth fading it for.
    /// </summary>
    public static bool Hides(double pitchDegrees, double modelX, double modelZ, double height, double radius, double x, double z, double ignoreBelow)
    {
        if (!(height > ignoreBelow)) return false;
        var north = modelZ - z;   // north is -z
        if (north < -0.5) return false;   // more than half a cell south of the model's middle: in front of it
        var shadow = height / Math.Tan(pitchDegrees * Math.PI / 180);
        return north <= shadow + radius && Math.Abs(x - modelX) <= radius + 0.5;
    }
}
