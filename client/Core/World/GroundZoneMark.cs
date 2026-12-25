using System;
using Game.Shared.Protocol;
using Game.Shared.World;

namespace Game.Client.Core.World;

/// <summary>
/// One ground zone in view (T-1081): a puddle, trap or field a skill left on the map, as the server told it (<see cref="ZoneRecord"/>). Display only: the
/// server decides who it hits and when it ends. Times are on the view clock: the record's milliseconds are turned into moments when it arrives.
/// </summary>
public sealed class GroundZoneMark
{
    /// <summary>Seconds over which a mark fades in when it appears and out at its end, or when the server says it is gone sooner.</summary>
    public const double FadeSeconds = 0.4;

    /// <summary>Seconds a mark is kept past its end time while the server's <c>zones_gone</c> has not arrived yet (then it is dropped anyway).</summary>
    public const double LateGoneSeconds = 2;

    /// <summary>Creates the mark of <paramref name="record"/>, received at view time <paramref name="now"/>.</summary>
    public GroundZoneMark(ZoneRecord record, double now)
    {
        Id = record.Id;
        Cell = record.Cell;
        Radius = Math.Max(0, record.Radius);
        Friend = record.Friend;
        Vfx = record.Vfx;
        Shown = now;
        ArmsAt = now + Math.Max(0, record.ArmMs) / 1000.0;
        EndsAt = Math.Max(ArmsAt, now + Math.Max(0, record.Ms) / 1000.0);
    }

    /// <summary>The zone's id on its map instance.</summary>
    public long Id { get; }

    /// <summary>The centre cell.</summary>
    public GridCell Cell { get; }

    /// <summary>Cells from the centre (Chebyshev): the zone covers <see cref="Side"/> by <see cref="Side"/> cells.</summary>
    public int Radius { get; }

    /// <summary>Cells across: <c>2 * radius + 1</c>.</summary>
    public int Side => 2 * Radius + 1;

    /// <summary>Its caster is on the own side.</summary>
    public bool Friend { get; }

    /// <summary>The skill's vfx key for the zone, or null.</summary>
    public string? Vfx { get; }

    /// <summary>When it came into view.</summary>
    public double Shown { get; }

    /// <summary>When it arms (it does nothing before); <see cref="Shown"/> or earlier when it came armed.</summary>
    public double ArmsAt { get; }

    /// <summary>When it ends by time.</summary>
    public double EndsAt { get; }

    /// <summary>When the server said it ended or left view, or null while it has not.</summary>
    public double? GoneAt { get; private set; }

    /// <summary>The presenter has played its vfx (once per mark).</summary>
    public bool Announced { get; set; }

    /// <summary>Whether it is armed at view time <paramref name="now"/>.</summary>
    public bool Armed(double now) => now >= ArmsAt;

    /// <summary>Seconds left at <paramref name="now"/> until it ends by time (0 after).</summary>
    public double Remaining(double now) => Math.Max(0, EndsAt - now);

    /// <summary>
    /// The share of its time left at <paramref name="now"/>, 1 to 0, measured from when it armed or, for a zone first seen armed, from when it came into view
    /// (the record says what is left, not how long it lasted).
    /// </summary>
    public double FractionLeft(double now)
    {
        var from = Math.Max(Shown, ArmsAt);
        var total = EndsAt - from;
        if (total <= 0) return 0;
        return Math.Clamp((EndsAt - now) / total, 0, 1);
    }

    /// <summary>How opaque it is drawn at <paramref name="now"/>, 0 to 1: fades in when it appears and out over its last moments or after it is gone.</summary>
    public double Opacity(double now)
    {
        var end = GoneAt is { } gone ? Math.Min(EndsAt, gone + FadeSeconds) : EndsAt;
        var fadeOut = Math.Clamp((end - now) / FadeSeconds, 0, 1);
        var fadeIn = Math.Clamp((now - Shown) / FadeSeconds, 0, 1);
        return Math.Min(fadeIn, fadeOut);
    }

    /// <summary>Whether the mark can be dropped at <paramref name="now"/>: faded out after the server said it is gone, or long past its end.</summary>
    public bool Finished(double now) => (GoneAt is not null && Opacity(now) <= 0) || now >= EndsAt + LateGoneSeconds;

    /// <summary>The server said it ended or left view at <paramref name="now"/>.</summary>
    public void Gone(double now) => GoneAt ??= now;
}
