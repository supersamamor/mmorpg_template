using System;
using Game.Client.Core.Theme;
using Game.Content.Themes;

namespace Game.Client.Core.Fx;

/// <summary>
/// One sprite of the effect batch for one frame (T-1092): a picture from the sheet (<see cref="Cell"/>) tinted by its colour. A billboard faces the camera; a
/// <see cref="Flat"/> one lies on the ground (a ring at the feet, the edge of an area). World units. Pure data: the engine layer copies it into the multimesh.
/// </summary>
public struct FxSprite
{
    /// <summary>Centre, world X.</summary>
    public float X;

    /// <summary>Centre, world Y (up).</summary>
    public float Y;

    /// <summary>Centre, world Z.</summary>
    public float Z;

    /// <summary>A billboard's side, or a flat sprite's length, in world units.</summary>
    public float Size;

    /// <summary>A flat sprite's width across its length; unused for a billboard.</summary>
    public float Width;

    /// <summary>A flat sprite's direction of length on the ground (a unit vector, X and Z).</summary>
    public float DirX;

    /// <inheritdoc cref="DirX"/>
    public float DirZ;

    /// <summary>A billboard's turn on the screen, in radians.</summary>
    public float Rotation;

    /// <summary>The sheet cell (0 at the top left, row by row).</summary>
    public int Cell;

    /// <summary>Colour, 0 to 1.</summary>
    public float R, G, B;

    /// <summary>Opacity, 0 to 1.</summary>
    public float A;

    /// <summary>True when it lies on the ground.</summary>
    public bool Flat;
}

/// <summary>
/// Where an effect plays (T-1092): the caster's and the target's spots on the ground, the target's height, an area's radius in cells, and whose side it is from
/// this client's point of view (D-1091: "Friend is from the viewer"; anything on the ground shows the side's colour, T-1081's). World units.
/// </summary>
public readonly struct FxPlace
{
    /// <summary>A place.</summary>
    public FxPlace(float fromX, float fromY, float fromZ, float toX, float toY, float toZ, float height = FxFamilies.DefaultHeight, int radius = 0, bool friend = true)
    {
        FromX = fromX;
        FromY = fromY;
        FromZ = fromZ;
        ToX = toX;
        ToY = toY;
        ToZ = toZ;
        Height = height > 0 ? height : FxFamilies.DefaultHeight;
        Radius = Math.Max(0, radius);
        Friend = friend;
    }

    /// <summary>A place at one spot (a status, a death, a self skill).</summary>
    public static FxPlace At(float x, float y, float z, float height = FxFamilies.DefaultHeight, int radius = 0, bool friend = true) =>
        new FxPlace(x, y, z, x, y, z, height, radius, friend);

    /// <summary>Where it starts (the caster), on the ground.</summary>
    public float FromX { get; }

    /// <inheritdoc cref="FromX"/>
    public float FromY { get; }

    /// <inheritdoc cref="FromX"/>
    public float FromZ { get; }

    /// <summary>Where it lands (the target or the centre), on the ground.</summary>
    public float ToX { get; }

    /// <inheritdoc cref="ToX"/>
    public float ToY { get; }

    /// <inheritdoc cref="ToX"/>
    public float ToZ { get; }

    /// <summary>The target's drawn height (bars and numbers start there), in world units.</summary>
    public float Height { get; }

    /// <summary>An area's radius in cells (Chebyshev: a square of side 2r+1), 0 for none.</summary>
    public int Radius { get; }

    /// <summary>True when the one it belongs to (the caster of an area, the bearer of a buff) is on this client's side.</summary>
    public bool Friend { get; }
}

/// <summary>The side colours of anything on the ground (T-1081's decals, D-1091 "Colours"): never shown without their pattern (a foe's edge is dashed).</summary>
public static class FxSides
{
    /// <summary>A foe's: red-orange <c>#ed5430</c>.</summary>
    public static readonly ThemeColor Foe = new ThemeColor(0.93f, 0.33f, 0.18f);

    /// <summary>A friend's: teal <c>#29b8ad</c>.</summary>
    public static readonly ThemeColor Friend = new ThemeColor(0.16f, 0.72f, 0.68f);

    /// <summary>The colour of a side.</summary>
    public static ThemeColor Of(bool friend) => friend ? Friend : Foe;
}

/// <summary>
/// The family players of D-1091 (T-1092 batch a): for a playing effect at a share of its life, the sprites it shows. Pure arithmetic, no allocation: each writes
/// at most <see cref="MaxSprites"/> sprites into the frame's buffer. Timings and shapes follow the style sheet's strips (good things rise, bad things sink, an area
/// spreads to its real edge, nothing flashes faster than 3 times a second). The families of batches b and c draw a plain pop of their motif until then.
/// </summary>
public static class FxFamilies
{
    /// <summary>The most sprites one effect shows in a frame.</summary>
    public const int MaxSprites = 16;

    /// <summary>A character's height when the target's is not known, in world units.</summary>
    public const float DefaultHeight = 1.6f;

    /// <summary>A sprite's side at size 1, in world units (a chibi head is about 0.8; measured at the game camera, T-1092).</summary>
    public const float BaseSize = 0.5f;

    /// <summary>The width of an area's edge band on the ground, in cells.</summary>
    public const float EdgeWidth = 0.22f;

    /// <summary>The side of the ring at a buffed body's feet, in cells.</summary>
    public const float RingSize = 1.1f;

    /// <summary>The height of a sprite lying on the ground, above it (over the decals at 0.035).</summary>
    public const float FlatLift = 0.05f;

    /// <summary>How long a bolt lingers after it lands (the splash), in seconds.</summary>
    public const double SplashSeconds = 0.35;

    /// <summary>The shortest flight a bolt is given, in seconds.</summary>
    public const double MinFlightSeconds = 0.15;

    // Cells of the sheet the families use besides the recipe's own motif.
    internal static readonly int Dot = IndexOf("dot"), Spark = IndexOf("spark"), Star = IndexOf("star"), Drop = IndexOf("drop"), Ring = IndexOf("ring"), Slip = IndexOf("slip");

    /// <summary>How long a family's one-shot lasts, in seconds (a bolt: its splash; its flight is added).</summary>
    public static double SecondsOf(FxFamily family) => family switch
    {
        FxFamily.Strike => 0.4,
        FxFamily.Bolt => SplashSeconds,
        FxFamily.Burst => 0.6,
        FxFamily.Heal => 0.9,
        FxFamily.Buff => 1.0,
        FxFamily.Debuff => 1.0,
        FxFamily.Death => 1.0,
        _ => 0.6,
    };

    /// <summary>Writes the sprites of one effect at share <paramref name="t"/> (0 to 1) of its life into <paramref name="into"/> from <paramref name="count"/>.</summary>
    /// <param name="impactShare">For a bolt, the share of its life it flies before it lands.</param>
    /// <param name="seed">A number of its own, so two equal effects do not move alike.</param>
    public static void Emit(FxLook look, in FxPlace place, float t, float impactShare, int seed, FxSprite[] into, ref int count)
    {
        var limit = Math.Min(into.Length, count + MaxSprites);
        var e = new Emitter(into, count, limit);
        switch (look.Family)
        {
            case FxFamily.Strike: Strike(look, place, t, seed, ref e); break;
            case FxFamily.Bolt: Bolt(look, place, t, impactShare, seed, ref e); break;
            case FxFamily.Burst: Burst(look, place, t, ref e); break;
            case FxFamily.Heal: Heal(look, place, t, seed, ref e); break;
            case FxFamily.Buff: Buff(look, place, t, ref e); break;
            case FxFamily.Debuff: Debuff(look, place, t, seed, ref e); break;
            case FxFamily.Death: Death(look, place, t, ref e); break;
            default: Pop(look, place, t, ref e); break;
        }
        count = e.Count;
    }

    // ---- the families ----

    private static void Strike(FxLook look, in FxPlace p, float t, int seed, ref Emitter e)
    {
        var k = BaseSize * look.Size;
        var cx = p.ToX;
        var cy = p.ToY + p.Height * 0.5f;
        var cz = p.ToZ;
        // The swing: four soft dots sweep across the target in the element's colour.
        for (var i = 0; i < 4; i++)
        {
            var u = (t - i * 0.05f) / 0.35f;
            if (u <= 0 || u >= 1) continue;
            var angle = (float)(Math.PI * (0.85 - 0.75 * u)) * (seed % 2 == 0 ? 1 : -1);
            var r = 0.5f * look.Size;
            e.Billboard(cx + (float)Math.Cos(angle) * r, cy + (float)Math.Sin(angle) * r * 0.8f, cz, k * (0.9f - i * 0.15f), Dot, look.Edge, (1 - u) * (1 - i * 0.2f));
        }
        // The impact: the motif pops and settles; four sparks fly out.
        if (t >= 0.2f)
        {
            var u = (t - 0.2f) / 0.8f;
            var size = u < 0.2f ? Lerp(0.4f, 1.5f, u / 0.2f) : Lerp(1.5f, 0.9f, (u - 0.2f) / 0.8f);
            e.Billboard(cx, cy, cz, k * size * 1.2f, look.Cell, look.Core, Fade(u, 0.5f), (seed % 7) * 0.2f);
            for (var i = 0; i < 4; i++)
            {
                var a = (float)(Math.PI / 4 + i * Math.PI / 2 + (seed % 5) * 0.1);
                var d = 0.15f + 0.55f * Ease(u);
                e.Billboard(cx + (float)Math.Cos(a) * d * look.Size, cy + (float)Math.Sin(a) * d * look.Size, cz, k * 0.45f, look.Cell, look.Accent, 1 - u, a);
            }
        }
    }

    private static void Bolt(FxLook look, in FxPlace p, float t, float impactShare, int seed, ref Emitter e)
    {
        var k = BaseSize * look.Size;
        var share = Math.Max(0.05f, Math.Min(0.95f, impactShare));
        var fromY = p.FromY + DefaultHeight * 0.55f;
        var toY = p.ToY + p.Height * 0.5f;
        if (t < share)
        {
            // In flight: the head and a short trail of four dots, on a low arc.
            var u = t / share;
            for (var j = 4; j >= 0; j--)
            {
                var v = u - j * 0.07f;
                if (v < 0) continue;
                var x = Lerp(p.FromX, p.ToX, v);
                var z = Lerp(p.FromZ, p.ToZ, v);
                var y = Lerp(fromY, toY, v) + (float)Math.Sin(Math.PI * v) * 0.35f;
                if (j == 0) e.Billboard(x, y, z, k * 1.1f, look.Cell, look.Core, 1, (float)(u * 6 + seed));
                else e.Billboard(x, y, z, k * (0.8f - j * 0.12f), Dot, look.Edge, 0.85f - j * 0.17f);
            }
            return;
        }
        // Landed: a splash ring and four bits; the damage number takes over.
        var w = (t - share) / (1 - share);
        e.Billboard(p.ToX, toY, p.ToZ, k * (0.8f + 2.2f * Ease(w)), Ring, look.Edge, 1 - w);
        for (var i = 0; i < 4; i++)
        {
            var a = (float)(i * Math.PI / 2 + Math.PI / 4 + (seed % 3) * 0.3);
            var d = 0.1f + 0.5f * Ease(w);
            e.Billboard(p.ToX + (float)Math.Cos(a) * d, toY + (float)Math.Sin(a) * d, p.ToZ, k * 0.5f, look.Cell, look.Core, 1 - w, a);
        }
    }

    private static void Burst(FxLook look, in FxPlace p, float t, ref Emitter e)
    {
        var k = BaseSize * look.Size;
        var grow = t < 0.45f ? Lerp(0.25f, 1f, Ease(t / 0.45f)) : 1f;
        var alpha = Fade(t, 0.6f);
        var half = (p.Radius + 0.5f) * grow;   // the server's square (Chebyshev), not a circle
        var y = p.ToY + FlatLift;
        Edge(p.ToX, y, p.ToZ, half, p.Friend, alpha, ref e);
        // Puffs of the motif on the edge: the corners and the middle of each side, rising a little.
        for (var i = 0; i < EdgePoints.Length; i++)
        {
            var (ox, oz) = EdgePoints[i];
            var corner = ox != 0 && oz != 0;
            e.Billboard(p.ToX + ox * half, y + 0.15f + 0.35f * t, p.ToZ + oz * half, k * (corner ? 0.8f : 1f) * (0.6f + 0.4f * grow), look.Cell, i % 2 == 0 ? look.Core : look.Edge, alpha);
        }
    }

    /// <summary>An area's edge on the ground: the square of half side <paramref name="half"/>; a friend's plain, a foe's dashed (side by pattern as well as colour).</summary>
    private static void Edge(float x, float y, float z, float half, bool friend, float alpha, ref Emitter e)
    {
        var side = FxSides.Of(friend);
        for (var s = 0; s < 4; s++)
        {
            var (nx, nz) = s switch { 0 => (0f, -1f), 1 => (1f, 0f), 2 => (0f, 1f), _ => (-1f, 0f) };
            var (dx, dz) = (-nz, nx);   // along the side
            var mx = x + nx * half;
            var mz = z + nz * half;
            var length = half * 2;
            if (friend)
            {
                e.Flat(mx, y, mz, length, EdgeWidth, dx, dz, Slip, side, alpha);
            }
            else
            {
                e.Flat(mx - dx * length * 0.25f, y, mz - dz * length * 0.25f, length * 0.4f, EdgeWidth, dx, dz, Slip, side, alpha);
                e.Flat(mx + dx * length * 0.25f, y, mz + dz * length * 0.25f, length * 0.4f, EdgeWidth, dx, dz, Slip, side, alpha);
            }
        }
    }

    // The corners and the middles of a square's sides, going round.
    private static readonly (float X, float Z)[] EdgePoints = { (-1, -1), (0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0) };

    private static void Heal(FxLook look, in FxPlace p, float t, int seed, ref Emitter e)
    {
        var k = BaseSize * look.Size;
        for (var i = 0; i < 5; i++)
        {
            var u = (t - i * 0.08f) / 0.62f;
            if (u <= 0 || u >= 1) continue;
            var sway = (float)Math.Sin(seed * 0.7 + i * 1.7) * 0.28f + (float)Math.Sin(u * 6 + i) * 0.05f;
            var depth = (float)Math.Cos(seed * 0.3 + i * 2.3) * 0.12f;
            var grow = u < 0.15f ? u / 0.15f : 1f;
            e.Billboard(p.ToX + sway, p.ToY + 0.1f + u * p.Height * 1.05f, p.ToZ + depth, k * 0.8f * grow, look.Cell, look.Core, Fade(u, 0.65f));
        }
        if (t > 0.3f && t < 0.9f)
            e.Billboard(p.ToX, p.ToY + p.Height * 0.55f, p.ToZ, k * 3.2f, Dot, look.Edge, 0.45f * (float)Math.Sin(Math.PI * (t - 0.3f) / 0.6f));
    }

    private static void Buff(FxLook look, in FxPlace p, float t, ref Emitter e)
    {
        var k = BaseSize * look.Size;
        // A ring at the feet in the bearer's side colour; an area buff shows its real reach instead, the square's edge as a burst does.
        var grow = t < 0.2f ? Lerp(0.6f, 1f, t / 0.2f) : 1f;
        if (p.Radius > 0) Edge(p.ToX, p.ToY + FlatLift, p.ToZ, (p.Radius + 0.5f) * grow, p.Friend, Fade(t, 0.55f), ref e);
        else e.Flat(p.ToX, p.ToY + FlatLift, p.ToZ, RingSize * grow, RingSize * grow, 1, 0, Ring, FxSides.Of(p.Friend), Fade(t, 0.55f));
        for (var i = 0; i < 4; i++)
        {
            var u = (t - i * 0.08f) / 0.55f;
            if (u <= 0 || u >= 1) continue;
            var a = i * Math.PI / 2 + 0.6;
            e.Billboard(p.ToX + (float)Math.Cos(a) * 0.32f, p.ToY + 0.1f + u * p.Height, p.ToZ + (float)Math.Sin(a) * 0.12f, k * 0.75f, look.Cell, i % 2 == 0 ? look.Core : look.Edge,
                Fade(u, 0.7f));
        }
        if (t >= 0.45f)
        {
            var u = (t - 0.45f) / 0.55f;
            var top = p.ToY + p.Height + 0.25f;
            e.Billboard(p.ToX, top + 0.1f * u, p.ToZ, k * 1.3f * (u < 0.2f ? Lerp(0.5f, 1f, u / 0.2f) : 1f), look.Cell, look.Core, Fade(u, 0.6f));
            if (u > 0.15f && u < 0.6f) e.Billboard(p.ToX + 0.22f, top + 0.18f, p.ToZ, k * 0.7f, Spark, look.Accent, (float)Math.Sin(Math.PI * (u - 0.15f) / 0.45f));
        }
    }

    private static void Debuff(FxLook look, in FxPlace p, float t, int seed, ref Emitter e)
    {
        var k = BaseSize * look.Size;
        var head = p.ToY + p.Height + 0.2f;
        // A blot gathers over the head, then lets go.
        if (t < 0.5f) e.Billboard(p.ToX, head, p.ToZ, k * 1.6f * (t < 0.3f ? Lerp(0.3f, 1f, t / 0.3f) : 1f), Dot, look.Core, t < 0.3f ? 0.9f : 0.9f * (0.5f - t) / 0.2f);
        // Drips fall: bad things sink.
        for (var i = 0; i < 3; i++)
        {
            var u = (t - 0.2f - i * 0.07f) / 0.45f;
            if (u <= 0 || u >= 1) continue;
            var x = p.ToX + (i - 1) * 0.22f + (float)Math.Sin(seed + i) * 0.04f;
            e.Billboard(x, Lerp(head, p.ToY + 0.15f, u * u), p.ToZ, k * 0.55f, Drop, look.Core, Fade(u, 0.75f));
        }
        // The tag motif sinks with them, slower.
        if (t > 0.15f && t < 0.85f)
        {
            var u = (t - 0.15f) / 0.7f;
            e.Billboard(p.ToX, Lerp(head + 0.05f, p.ToY + p.Height * 0.45f, u), p.ToZ, k * 0.9f, look.Cell, look.Edge, Fade(u, 0.7f));
        }
        // A splat at the feet, never a rise.
        if (t >= 0.45f)
        {
            var u = (t - 0.45f) / 0.55f;
            var size = Lerp(0.4f, 1.2f, Ease(u));
            e.Flat(p.ToX, p.ToY + FlatLift, p.ToZ, size, size, 1, 0, Ring, look.Core, 1 - u);
        }
    }

    private static void Death(FxLook look, in FxPlace p, float t, ref Emitter e)
    {
        var k = BaseSize * look.Size;
        var body = p.ToY + p.Height * 0.35f;
        e.Billboard(p.ToX, body + 0.2f * t, p.ToZ, k * Lerp(1f, 2.6f, Ease(Math.Min(1, t / 0.5f))), look.Cell, look.Core, Fade(t, 0.3f) * 0.95f);
        for (var i = 0; i < 3; i++)
        {
            var u = (t - 0.2f - i * 0.08f) / 0.7f;
            if (u <= 0 || u >= 1) continue;
            e.Billboard(p.ToX + (i - 1) * 0.25f, body + 0.2f + u * 0.9f, p.ToZ, k * 0.6f, Star, look.Edge, Fade(u, 0.6f), u * 2);
        }
    }

    /// <summary>The families still to come (batches b and c): a plain pop of the motif where it lands.</summary>
    private static void Pop(FxLook look, in FxPlace p, float t, ref Emitter e)
    {
        var k = BaseSize * look.Size;
        var size = t < 0.3f ? Lerp(0.4f, 1.4f, t / 0.3f) : Lerp(1.4f, 0.8f, (t - 0.3f) / 0.7f);
        e.Billboard(p.ToX, p.ToY + p.Height * 0.55f, p.ToZ, k * size, look.Cell, look.Core, Fade(t, 0.5f));
    }

    // ---- helpers ----

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static float Ease(float t) => 1 - (1 - t) * (1 - t);

    /// <summary>1 until <paramref name="from"/>, then down to 0 at the end.</summary>
    private static float Fade(float t, float from) => t <= from ? 1 : Math.Max(0, (1 - t) / (1 - from));

    private static int IndexOf(string motif)
    {
        for (var i = 0; i < EffectRecipe.Motifs.Count; i++)
            if (EffectRecipe.Motifs[i] == motif) return i;
        throw new InvalidOperationException("the sheet has no motif " + motif);
    }

    /// <summary>Writes sprites into the frame's buffer up to a limit; past it, nothing (a family can never overrun its share).</summary>
    private ref struct Emitter
    {
        private readonly FxSprite[] _into;
        private readonly int _limit;

        public Emitter(FxSprite[] into, int count, int limit)
        {
            _into = into;
            Count = count;
            _limit = limit;
        }

        public int Count;

        public void Billboard(float x, float y, float z, float size, int cell, ThemeColor color, float alpha, float rotation = 0)
        {
            if (Count >= _limit || alpha <= 0.004f || size <= 0) return;
            ref var s = ref _into[Count++];
            s.X = x;
            s.Y = y;
            s.Z = z;
            s.Size = size;
            s.Width = 0;
            s.DirX = 1;
            s.DirZ = 0;
            s.Rotation = rotation;
            s.Cell = cell;
            s.R = color.R;
            s.G = color.G;
            s.B = color.B;
            s.A = Math.Min(1, alpha);
            s.Flat = false;
        }

        public void Flat(float x, float y, float z, float length, float width, float dirX, float dirZ, int cell, ThemeColor color, float alpha)
        {
            if (Count >= _limit || alpha <= 0.004f || length <= 0) return;
            ref var s = ref _into[Count++];
            s.X = x;
            s.Y = y;
            s.Z = z;
            s.Size = length;
            s.Width = width;
            s.DirX = dirX;
            s.DirZ = dirZ;
            s.Rotation = 0;
            s.Cell = cell;
            s.R = color.R;
            s.G = color.G;
            s.B = color.B;
            s.A = Math.Min(1, alpha);
            s.Flat = true;
        }
    }
}
