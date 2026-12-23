using System.Numerics;

namespace Game.ThemeGen;

/// <summary>
/// T-1048: sine, cosine and power that give the same bits on every OS. <see cref="MathF"/>.Sin/Cos/Pow (and the <see cref="System.Numerics"/> helpers that call
/// them, such as <c>Quaternion.CreateFromAxisAngle</c> and <c>Matrix4x4.CreateRotationX</c>) go to the platform's C runtime, whose last bit differs between
/// Windows and Linux, so the generated pack differed by an ulp here and there. These are built only from IEEE-exact operations (+ - * /, rounding to an
/// integer, exponent scaling): a fixed range reduction and fixed polynomials, computed in double and rounded once to float. Accurate to well under a float ulp
/// before that rounding; the generator never needs more than that, and never needs the platform's exact answer, only the same answer everywhere.
/// </summary>
internal static class PortableMath
{
    // π/2 split in two (fdlibm): the first part has 33 significant bits, so k * Pio2Hi is exact for |k| < 2^20.
    private const double Pio2Hi = 1.57079632673412561417e+00;
    private const double Pio2Lo = 6.07710050650619224932e-11;
    private const double TwoOverPi = 6.36619772367581382433e-01;

    /// <summary>The largest |angle| the range reduction keeps exact (k below 2^20 quarter turns).</summary>
    public const float MaxAngle = 1.0e6f;

    // ln 2 split in two (fdlibm): k * Ln2Hi is exact for the exponents a float can have.
    private const double Ln2Hi = 6.93147180369123816490e-01;
    private const double Ln2Lo = 1.90821492927058770002e-10;
    private const double InvLn2 = 1.44269504088896338700e+00;
    private const double Sqrt2 = 1.41421356237309514547e+00;

    public static float Sin(float radians) => (float)SinCosDouble(radians).Sin;

    public static float Cos(float radians) => (float)SinCosDouble(radians).Cos;

    public static (float Sin, float Cos) SinCos(float radians)
    {
        var (sin, cos) = SinCosDouble(radians);
        return ((float)sin, (float)cos);
    }

    /// <summary>
    /// T-1061: the angle of the point (<paramref name="x"/>, <paramref name="y"/>) in radians, -π to π, as <see cref="MathF.Atan2"/> gives it (for the arcs of the
    /// icon drawings). Built like the others: a fixed range reduction to |t| ≤ tan(π/12) and a fixed series, in double, rounded once.
    /// </summary>
    public static float Atan2(float y, float x)
    {
        if (float.IsNaN(x) || float.IsNaN(y)) return float.NaN;
        if (x == 0 && y == 0) return 0;
        double ax = Math.Abs((double)x), ay = Math.Abs((double)y);
        // atan of the smaller over the larger (0 to 1), then mirrored into the right octant and quadrant.
        var swap = ay > ax;
        var angle = Atan(swap ? ax / ay : ay / ax);
        if (swap) angle = Pio2Hi + Pio2Lo - angle;
        if (x < 0) angle = 2 * (Pio2Hi + Pio2Lo) - angle;
        return (float)(y < 0 ? -angle : angle);
    }

    // tan(π/12) = 2 - √3, and π/6, for the range reduction of Atan.
    private const double TanPi12 = 2.67949192431122695e-01;
    private const double Pi6 = 5.23598775598298815659e-01;
    private const double InvSqrt3 = 5.77350269189625731059e-01;

    /// <summary>atan of 0 ≤ <paramref name="t"/> ≤ 1: above tan(π/12) it is π/6 + atan((t - 1/√3) / (1 + t/√3)), then a series in t² ≤ 0.072.</summary>
    private static double Atan(double t)
    {
        var offset = 0.0;
        if (t > TanPi12)
        {
            t = (t - InvSqrt3) / (1 + t * InvSqrt3);
            offset = Pi6;
        }
        var s = t * t; // ≤ 0.0718: s^16 / 33 is below 2^-63
        var series = 1 - s * (1.0 / 3 - s * (1.0 / 5 - s * (1.0 / 7 - s * (1.0 / 9 - s * (1.0 / 11 - s * (1.0 / 13 - s * (1.0 / 15 - s * (1.0 / 17
            - s * (1.0 / 19 - s * (1.0 / 21 - s * (1.0 / 23 - s * (1.0 / 25 - s * (1.0 / 27 - s * (1.0 / 29 - s * (1.0 / 31 - s / 33)))))))))))))));
        return offset + t * series;
    }

    /// <summary><paramref name="x"/> to the power <paramref name="y"/>, for <paramref name="x"/> ≥ 0 (the sRGB curve).</summary>
    public static float Pow(float x, float y)
    {
        if (float.IsNaN(x) || float.IsNaN(y) || x < 0) throw new ArgumentOutOfRangeException(nameof(x), $"Pow({x}, {y}): the base must be a number ≥ 0");
        if (y == 0 || x == 1) return 1;
        if (x == 0) return y > 0 ? 0 : float.PositiveInfinity;
        if (float.IsPositiveInfinity(x)) return y > 0 ? float.PositiveInfinity : 0;
        return (float)Exp(y * Log(x));
    }

    /// <summary>Same as <c>Quaternion.CreateFromAxisAngle</c>, with the portable sine and cosine.</summary>
    public static Quaternion AxisAngle(Vector3 axis, float radians)
    {
        var (sin, cos) = SinCos(radians * 0.5f);
        return new Quaternion(axis * sin, cos);
    }

    /// <summary>Same as <c>Matrix4x4.CreateRotationX</c>, with the portable sine and cosine.</summary>
    public static Matrix4x4 RotationX(float radians)
    {
        var (s, c) = SinCos(radians);
        var m = Matrix4x4.Identity;
        m.M22 = c;
        m.M23 = s;
        m.M32 = -s;
        m.M33 = c;
        return m;
    }

    private static (double Sin, double Cos) SinCosDouble(float radians)
    {
        if (!float.IsFinite(radians) || MathF.Abs(radians) > MaxAngle)
            throw new ArgumentOutOfRangeException(nameof(radians), $"{radians}: the portable sine and cosine take finite angles up to ±{MaxAngle}");
        double x = radians;
        var k = Math.Round(x * TwoOverPi); // to even: exact and the same everywhere
        var r = x - k * Pio2Hi - k * Pio2Lo; // |r| ≤ π/4 (a hair over at the boundaries, which the polynomials still cover)
        var sin = KernelSin(r);
        var cos = KernelCos(r);
        return ((long)k & 3) switch
        {
            0 => (sin, cos),
            1 => (cos, -sin),
            2 => (-sin, -cos),
            _ => (-cos, sin),
        };
    }

    // fdlibm's minimax polynomials on [-π/4, π/4], error below 2^-58.
    private static double KernelSin(double r)
    {
        var z = r * r;
        return r + r * z * (-1.66666666666666324348e-01 + z * (8.33333333332248946124e-03 + z * (-1.98412698298579493134e-04
            + z * (2.75573137070700676789e-06 + z * (-2.50507602534068634195e-08 + z * 1.58969099521155010221e-10)))));
    }

    private static double KernelCos(double r)
    {
        var z = r * r;
        return 1 - 0.5 * z + z * z * (4.16666666666666019037e-02 + z * (-1.38888888888741095749e-03 + z * (2.48015872894767294178e-05
            + z * (-2.75573143513906633035e-07 + z * (2.08757232129817482790e-09 + z * -1.13596475577881948265e-11)))));
    }

    /// <summary>Natural log of a positive, finite <paramref name="x"/>: x = m · 2^e with m in [√½, √2), then ln m = 2 atanh((m-1)/(m+1)) as a series.</summary>
    private static double Log(double x)
    {
        var bits = BitConverter.DoubleToInt64Bits(x);
        var e = (int)((bits >> 52) & 0x7ff) - 1023; // float inputs are normal as doubles
        var m = BitConverter.Int64BitsToDouble((bits & 0x000fffffffffffffL) | 0x3ff0000000000000L); // [1, 2)
        if (m > Sqrt2)
        {
            m *= 0.5;
            e++;
        }
        var f = (m - 1) / (m + 1); // |f| ≤ 0.1716
        var s = f * f; // ≤ 0.0295: s^13 / 27 is below 2^-70
        var series = 1 + s * (1.0 / 3 + s * (1.0 / 5 + s * (1.0 / 7 + s * (1.0 / 9 + s * (1.0 / 11 + s * (1.0 / 13 + s * (1.0 / 15
            + s * (1.0 / 17 + s * (1.0 / 19 + s * (1.0 / 21 + s * (1.0 / 23 + s * (1.0 / 25 + s / 27))))))))))));
        return e * Ln2Hi + (e * Ln2Lo + 2 * f * series);
    }

    /// <summary>e^y: y = k ln 2 + r with |r| ≤ ½ ln 2, e^r as a Taylor series, then scaled by 2^k (exact).</summary>
    private static double Exp(double y)
    {
        if (y > 709) return double.PositiveInfinity;
        if (y < -745) return 0;
        var k = Math.Round(y * InvLn2);
        var r = y - k * Ln2Hi - k * Ln2Lo; // |r| ≤ 0.3466: r^18 / 18! is below 2^-70
        var series = 1 + r * (1 + r * (1.0 / 2 + r * (1.0 / 6 + r * (1.0 / 24 + r * (1.0 / 120 + r * (1.0 / 720 + r * (1.0 / 5040 + r * (1.0 / 40320
            + r * (1.0 / 362880 + r * (1.0 / 3628800 + r * (1.0 / 39916800 + r * (1.0 / 479001600 + r * (1.0 / 6227020800 + r * (1.0 / 87178291200
            + r * (1.0 / 1307674368000 + r * (1.0 / 20922789888000 + r / 355687428096000))))))))))))))));
        return Math.ScaleB(series, (int)k);
    }
}
