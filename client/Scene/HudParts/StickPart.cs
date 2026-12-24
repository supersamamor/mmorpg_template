using Game.Client.Core.Ui;
using Game.Client.Core.Ui.Kit;
using Godot;

namespace Game.Client.Scene.HudParts;

/// <summary>
/// T-1064: the floating stick (ARCHITECTURE §7.3). While no thumb holds it, a faint ring rests in the lower corner of its zone so the player knows it is there;
/// a touch that starts in the zone moves the ring under the thumb and the knob follows the thumb, up to the ring's edge. It is drawn from the UI kit's own
/// pieces (the skill slot's ring and its round mask), on the fast canvas, and only when it changes. It takes no touches itself: the input router owns them.
/// </summary>
public sealed class StickPart : HudPart
{
    /// <summary>How opaque the resting ring is.</summary>
    private const float RestAlpha = 0.35f;

    /// <summary>How opaque the held ring is.</summary>
    private const float HeldAlpha = 0.8f;

    /// <summary>The knob's radius as a share of the ring's.</summary>
    private const float KnobShare = 0.42f;

    private Rect2 _zone;
    private Vector2 _rest;
    private Vector2 _centre;
    private Vector2 _knob;
    private float _radius;
    private bool _held;

    /// <summary>A stick of <paramref name="hud"/>.</summary>
    public StickPart(HudContext hud) : base(hud)
    {
    }

    /// <summary>True while a thumb holds it.</summary>
    public bool Held => _held;

    /// <summary>The zone, in canvas units from the safe area's top left.</summary>
    public Rect2 Zone => _zone;

    /// <summary>The ring's radius in canvas units.</summary>
    public float Radius => _radius;

    /// <summary>Puts the zone and the resting ring where the layout says.</summary>
    public void Layout(HudRect zone, HudRect rest, double radius)
    {
        _zone = HudContext.R(zone);
        Rect = _zone;
        _radius = (float)radius;
        _rest = new Vector2((float)rest.CenterX, (float)rest.CenterY);
        if (!_held) _centre = _knob = _rest;
        Hud.DirtyFast();
    }

    /// <summary>Where the ring goes for a thumb that lands at <paramref name="at"/>: under it, moved as little as needed to stay whole inside the zone.</summary>
    public Vector2 CentreFor(Vector2 at) => new(
        Mathf.Clamp(at.X, _zone.Position.X + _radius, Mathf.Max(_zone.Position.X + _radius, _zone.End.X - _radius)),
        Mathf.Clamp(at.Y, _zone.Position.Y + _radius, Mathf.Max(_zone.Position.Y + _radius, _zone.End.Y - _radius)));

    /// <summary>A thumb holds it: the ring at <paramref name="centre"/>, the knob toward <paramref name="thumb"/> (no farther than the ring's edge).</summary>
    public void Hold(Vector2 centre, Vector2 thumb)
    {
        var offset = thumb - centre;
        if (offset.Length() > _radius) offset = offset.Normalized() * _radius;
        var knob = centre + offset;
        if (_held && centre == _centre && knob == _knob) return;
        _held = true;
        _centre = centre;
        _knob = knob;
        Hud.DirtyFast();
    }

    /// <summary>The thumb let go: the ring goes back to rest.</summary>
    public void Release()
    {
        if (!_held) return;
        _held = false;
        _centre = _knob = _rest;
        Hud.DirtyFast();
    }

    /// <inheritdoc />
    public override void PaintFast(HudCanvas canvas)
    {
        if (_radius <= 0) return;
        var alpha = _held ? HeldAlpha : RestAlpha;
        var ring = new Rect2(_centre - new Vector2(_radius, _radius), new Vector2(2 * _radius, 2 * _radius));
        canvas.Piece(UiKeys.SlotRing, ring, new Color(1, 1, 1, alpha));
        var knob = _radius * KnobShare;
        var plum = HudInk.Plum;
        canvas.Piece(UiKeys.SlotMask, new Rect2(_knob - new Vector2(knob, knob), new Vector2(2 * knob, 2 * knob)), new Color(plum.R, plum.G, plum.B, alpha));
    }
}
