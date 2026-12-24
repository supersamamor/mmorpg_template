using System;

namespace Game.Client.Core.World;

/// <summary>
/// The rounded turn where two straight steps of a path meet (T-1062): a quadratic Bézier from a point <c>radius</c> before the corner along the way in to a
/// point <c>radius</c> after it along the way out, with the corner (a cell centre) as its control point. Where it starts and ends the curve has the steps'
/// own directions, so the drawn motion has no kink. The three points lie inside the corner's cell while the radius is at most half a cell, and a Bézier
/// never leaves the triangle of its points, so the curve never enters a cell the path does not cross (it cannot cut a wall's corner). Presentation only:
/// it takes cell centres from any source (the server's steps today, a predicted path later) and changes nothing the server decides.
/// </summary>
public readonly struct CornerTurn
{
    /// <summary>Largest radius, in cells, that keeps the curve inside the corner's cell.</summary>
    public const double MaxRadius = 0.5;

    // Turns sharper than this (cosine of 135 degrees, rounded down a little) are left sharp: a U-turn has no useful curve.
    private const double SharpestCosine = -0.75;
    private const double Epsilon = 1e-9;

    private CornerTurn(double ax, double az, double cx, double cz, double bx, double bz, double inFraction, double outFraction)
    {
        Ax = ax;
        Az = az;
        Cx = cx;
        Cz = cz;
        Bx = bx;
        Bz = bz;
        InFraction = inFraction;
        OutFraction = outFraction;
    }

    /// <summary>Where the curve leaves the way in.</summary>
    public readonly double Ax, Az;

    /// <summary>The corner (control point).</summary>
    public readonly double Cx, Cz;

    /// <summary>Where the curve joins the way out.</summary>
    public readonly double Bx, Bz;

    /// <summary>The share of the way in (from its end) that the curve replaces, 0 to 1.</summary>
    public readonly double InFraction;

    /// <summary>The share of the way out (from its start) that the curve replaces, 0 to 1.</summary>
    public readonly double OutFraction;

    /// <summary>
    /// The turn at corner <c>(cx, cz)</c> between the way in from <c>(fromX, fromZ)</c> and the way out to <c>(toX, toZ)</c>; false when there is nothing to
    /// round (a straight line, a U-turn sharper than 135 degrees, a zero radius or a zero-length step). The radius is clamped to <see cref="MaxRadius"/> and to
    /// half of each step, so two turns on one step never overlap.
    /// </summary>
    public static bool TryCreate(double fromX, double fromZ, double cx, double cz, double toX, double toZ, double radius, out CornerTurn turn)
    {
        turn = default;
        var inX = cx - fromX;
        var inZ = cz - fromZ;
        var outX = toX - cx;
        var outZ = toZ - cz;
        var inLength = Math.Sqrt(inX * inX + inZ * inZ);
        var outLength = Math.Sqrt(outX * outX + outZ * outZ);
        if (inLength < Epsilon || outLength < Epsilon) return false;
        inX /= inLength;
        inZ /= inLength;
        outX /= outLength;
        outZ /= outLength;
        var cross = inX * outZ - inZ * outX;
        var dot = inX * outX + inZ * outZ;
        if (Math.Abs(cross) < Epsilon || dot < SharpestCosine) return false;
        var r = Math.Min(Math.Min(radius, MaxRadius), 0.5 * Math.Min(inLength, outLength));
        if (r < Epsilon) return false;
        turn = new CornerTurn(cx - inX * r, cz - inZ * r, cx, cz, cx + outX * r, cz + outZ * r, r / inLength, r / outLength);
        return true;
    }

    /// <summary>The point at <paramref name="s"/> (0 at the way in, 1 at the way out, clamped) and the direction of travel there (not normalised).</summary>
    public void Sample(double s, out double x, out double z, out double headingX, out double headingZ)
    {
        s = s < 0 ? 0 : s > 1 ? 1 : s;
        var u = 1 - s;
        x = u * u * Ax + 2 * u * s * Cx + s * s * Bx;
        z = u * u * Az + 2 * u * s * Cz + s * s * Bz;
        headingX = u * (Cx - Ax) + s * (Bx - Cx);
        headingZ = u * (Cz - Az) + s * (Bz - Cz);
    }
}
