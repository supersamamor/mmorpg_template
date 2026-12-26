using System;
using System.Collections.Generic;
using Game.Client.Core.World;

namespace Game.Client.Core.Fx;

/// <summary>One aura's lasting ring on the ground this frame (T-1092 batch b): its bearer's spot, its reach in cells (a square, Chebyshev) and its side from the viewer.</summary>
public readonly struct AuraRing
{
    /// <summary>A ring.</summary>
    public AuraRing(long bearer, float x, float z, int radius, bool friend)
    {
        Bearer = bearer;
        X = x;
        Z = z;
        Radius = radius;
        Friend = friend;
    }

    /// <summary>The entity that bears the aura.</summary>
    public long Bearer { get; }

    /// <summary>World X of the bearer as drawn.</summary>
    public float X { get; }

    /// <summary>World Z of the bearer as drawn.</summary>
    public float Z { get; }

    /// <summary>How far the aura reaches, in cells: the ring is the edge of the square of side 2r+1 round the bearer.</summary>
    public int Radius { get; }

    /// <summary>True when the bearer is on this client's side (teal and plain), false for a foe's (red-orange and striped).</summary>
    public bool Friend { get; }
}

/// <summary>
/// T-1092 batch b (D-1091 status rule 2, "Aura"): which aura rings lie on the ground this frame. A status that reaches everyone round its bearer (an aura, with its
/// radius in the bundle) and whose theme recipe is of the aura family shows, while its bearer has it, the edge of the server's square at the bearer's feet in the
/// bearer's side look, like the T-1081 floor decals, and drawn in their multimesh (no draw call of its own). At most one ring per character (the widest) and
/// <see cref="MaxRings"/> in all. Pure: one pass over the entities a frame, a cached lookup per status id, no allocation after the first sight of each status.
/// </summary>
public sealed class AuraRings
{
    /// <summary>The most rings drawn at once.</summary>
    public const int MaxRings = 16;

    private readonly Func<string, int> _radiusOf;
    private readonly Func<long, bool> _isFriend;
    private readonly Dictionary<string, int> _radii = new(StringComparer.Ordinal);
    private readonly AuraRing[] _rings = new AuraRing[MaxRings];
    private long _previewBearer = -1;
    private int _previewRadius;

    /// <summary>
    /// <paramref name="radiusOf"/> gives a status's ring radius in cells (0: it shows none; asked once per status id), <paramref name="isFriend"/> whether an entity
    /// is on this client's side (D-1091 "Friend is from the viewer").
    /// </summary>
    public AuraRings(Func<string, int> radiusOf, Func<long, bool> isFriend)
    {
        _radiusOf = radiusOf;
        _isFriend = isFriend;
    }

    /// <summary>Rings found by the last <see cref="Collect"/>.</summary>
    public int Count { get; private set; }

    /// <summary>Ring <paramref name="index"/> of the last <see cref="Collect"/>.</summary>
    public AuraRing this[int index] => _rings[index];

    /// <summary>Finds the rings of <paramref name="entities"/> (the living ones with an aura status). Returns how many.</summary>
    public int Collect(IReadOnlyList<EntityView> entities)
    {
        var count = 0;
        for (var i = 0; i < entities.Count && count < MaxRings; i++)
        {
            var entity = entities[i];
            if (entity.Dead) continue;
            var radius = entity.Id == _previewBearer ? _previewRadius : 0;
            var statuses = entity.Statuses;
            for (var s = 0; s < statuses.Count; s++) radius = Math.Max(radius, RadiusOf(statuses[s].Id));
            if (radius <= 0) continue;
            _rings[count++] = new AuraRing(entity.Id, (float)entity.X, (float)entity.Z, radius, _isFriend(entity.Id));
        }
        Count = count;
        return count;
    }

    /// <summary>The scripted run's pictures only: <paramref name="bearer"/> shows a ring of <paramref name="radius"/> cells as if it bore an aura, until <see cref="EndPreview"/>.</summary>
    public void Preview(long bearer, int radius)
    {
        _previewBearer = bearer;
        _previewRadius = Math.Max(0, radius);
    }

    /// <summary>Ends <see cref="Preview"/>.</summary>
    public void EndPreview() => _previewBearer = -1;

    private int RadiusOf(string status)
    {
        if (_radii.TryGetValue(status, out var known)) return known;
        var radius = Math.Max(0, _radiusOf(status));
        _radii[status] = radius;
        return radius;
    }
}
