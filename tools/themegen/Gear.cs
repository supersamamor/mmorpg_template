using System.Numerics;

namespace Game.ThemeGen;

/// <summary>
/// Placeholder worn pieces for the face, the shoulders and the feet (T-1041): original, plain shapes on the T-222 body, each a few boxes so the pack stays inside its size
/// budget. Which shape a model gets is its <c>look</c> in the palette (theme data), never its name; a model without one of these looks keeps the shape it had.
/// </summary>
internal static class GearShapes
{
    /// <summary>Two lenses over the eyes on one frame.</summary>
    public const string Glasses = "glasses";

    /// <summary>A pleated mask over the mouth.</summary>
    public const string Mask = "mask";

    /// <summary>A blanket over the shoulders, hanging down the back.</summary>
    public const string Shawl = "shawl";

    /// <summary>A flat sole and a strap on each foot.</summary>
    public const string Slippers = "slippers";

    /// <summary>Draws a head-attached piece; false when <paramref name="k"/> names no shape of this kind.</summary>
    public static bool Head(MeshBuilder m, Vector3 head, BodyLook k)
    {
        var radii = Rigs.HeadRadii;
        switch (k.Look)
        {
            case Glasses:
                // One bar for the whole frame, from temple to temple, and a lens proud of it over each eye.
                m.Box(-1, MeshBuilder.OnSurface(head, radii, Rigs.EyeElevation, 0, -0.012f), new Vector3(0.5f, 0.14f, 0.03f), k.Primary);
                foreach (var x in new[] { -1f, 1f })
                    m.Box(-1, MeshBuilder.OnSurface(head, radii, Rigs.EyeElevation, 0.36f * x, 0.018f), new Vector3(0.15f, 0.095f, 0.03f), k.Secondary);
                return true;
            case Mask:
                var mouth = MeshBuilder.OnSurface(head, radii, -0.2f, 0);
                m.Ellipsoid(-1, mouth, new Vector3(0.17f, 0.105f, 0.055f), 8, 3, k.Primary);
                m.Box(-1, mouth + new Vector3(0, 0, -0.05f), new Vector3(0.24f, 0.014f, 0.02f), k.Secondary); // the pleat
                return true;
            default:
                return false;
        }
    }

    /// <summary>Draws a piece skinned to the humanoid; false when <paramref name="k"/> names no shape of this kind.</summary>
    public static bool Skinned(MeshBuilder m, Rig rig, BodyLook k)
    {
        switch (k.Look)
        {
            case Shawl:
                var spine = rig.Index("spine");
                m.Cylinder(spine, new Vector3(0, 1.36f, 0.01f), 0.2f, 0.35f, 0.2f, 8, k.Primary);         // over the shoulders
                m.Box(spine, new Vector3(0, 1.12f, 0.29f), new Vector3(0.56f, 0.42f, 0.04f), k.Primary); // down the back
                m.Box(spine, new Vector3(0, 0.9f, 0.29f), new Vector3(0.57f, 0.05f, 0.05f), k.Secondary); // the fringe
                return true;
            case Slippers:
                foreach (var (leg, x) in new[] { (rig.Index("leg_l"), -1f), (rig.Index("leg_r"), 1f) })
                {
                    m.Box(leg, new Vector3(0.11f * x, 0.015f, -0.04f), new Vector3(0.23f, 0.04f, 0.36f), k.Primary);  // the sole, wider than the foot
                    m.Box(leg, new Vector3(0.11f * x, 0.135f, -0.1f), new Vector3(0.235f, 0.06f, 0.07f), k.Secondary); // the strap over it
                }
                return true;
            default:
                return false;
        }
    }
}
