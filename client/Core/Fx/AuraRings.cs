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
/// <see cref="MaxRings"/> in all. T-1092 batch c: with Reduced effects only the own character's ring shows (D-1091 choice 7: others' lasting looks off), and a
/// character whose feet a lasting control look holds (a root's coil, <see cref="LastingLooks"/>) shows no ring (rule 3: one look at the feet, a control before an
/// aura). Ground rings are not under the cap of 8 (rule 6: all shown). Pure: one pass over the entities a frame, a cached lookup per status id, no allocation after the first sight of each status.
/// </summary>
public sealed class AuraRings
{
    /// <summary>The most rings drawn at once.</summary>
    public const int MaxRings = 16;

    private readonly Func<string, int> _radiusOf;
    private readonly Func<long, bool> _isFriend;
    private readonly Func<string, bool>? _holdsFeet;
    private readonly Dictionary<string, int> _radii = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _feet = new(StringComparer.Ordinal);
    private readonly AuraRing[] _rings = new AuraRing[MaxRings];
    private long _previewBearer = -1;
    private int _previewRadius;

    /// <summary>
    /// <paramref name="radiusOf"/> gives a status's ring radius in cells (0: it shows none; asked once per status id), <paramref name="isFriend"/> whether an entity
    /// is on this client's side (D-1091 "Friend is from the viewer").
    /// </summary>
    /// <param name="holdsFeet">T-1092 batch c: whether a status's lasting look holds the feet (a root's coil; asked once per status id); null: none does.</param>
    public AuraRings(Func<string, int> radiusOf, Func<long, bool> isFriend, Func<string, bool>? holdsFeet = null)
    {
        _radiusOf = radiusOf;
        _isFriend = isFriend;
        _holdsFeet = holdsFeet;
    }

    /// <summary>T-1092 batch c: Reduced effects (Options): only the own character's ring shows.</summary>
    public bool Reduced { get; set; }

    /// <summary>Rings found by the last <see cref="Collect"/>.</summary>
    public int Count { get; private set; }

    /// <summary>Ring <paramref name="index"/> of the last <see cref="Collect"/>.</summary>
    public AuraRing this[int index] => _rings[index];

    /// <summary>Finds the rings of <paramref name="entities"/> (the living ones with an aura status). Returns how many.</summary>
    /// <param name="ownId">This client's character (T-1092 batch c: the one ring Reduced effects keeps).</param>
    public int Collect(IReadOnlyList<EntityView> entities, long ownId = 0)
    {
        var count = 0;
        for (var i = 0; i < entities.Count && count < MaxRings; i++)
        {
            var entity = entities[i];
            if (entity.Dead) continue;
            var previewed = entity.Id == _previewBearer;
            if (Reduced && entity.Id != ownId && !previewed) continue;
            var radius = previewed ? _previewRadius : 0;
            var statuses = entity.Statuses;
            var feetHeld = false;
            for (var s = 0; s < statuses.Count; s++)
            {
                radius = Math.Max(radius, RadiusOf(statuses[s].Id));
                feetHeld |= HoldsFeet(statuses[s].Id);
            }
            if (radius <= 0 || (feetHeld && !previewed)) continue;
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

    private bool HoldsFeet(string status)
    {
        if (_holdsFeet is null) return false;
        if (_feet.TryGetValue(status, out var known)) return known;
        var holds = _holdsFeet(status);
        _feet[status] = holds;
        return holds;
    }

    private int RadiusOf(string status)
    {
        if (_radii.TryGetValue(status, out var known)) return known;
        var radius = Math.Max(0, _radiusOf(status));
        _radii[status] = radius;
        return radius;
    }
}
