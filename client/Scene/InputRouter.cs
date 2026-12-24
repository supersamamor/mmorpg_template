using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Input;
using Game.Client.Core.Ui;
using Game.Client.Core.World;
using Game.Shared.Protocol;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// The one input path for touch and mouse (ARCHITECTURE §7.3). A mouse arrives as touch index 0, so a click, a press-and-hold and the wheel go through the same
/// code as fingers. A touch that begins on the UI belongs to the UI until it ends and never reaches the world. The scripted run feeds it too, so it acts exactly as
/// a finger does. It holds no game logic: a tap asks (<see cref="ClientSession.TapGround"/>), and the server decides.
/// T-1064: a touch that starts in the stick zone is the floating stick's; a finger held on the ground (or dragged) walks toward itself; in a desktop
/// development build the WASD keys walk too. All three give a direction to one <see cref="SteerController"/>, which sends the same <c>move</c> a tap does.
/// </summary>
public sealed class InputRouter
{
    private readonly ClientConfig _config;
    private readonly ClientSession _session;
    private readonly DisplayBundle _bundle;
    private readonly FollowCamera _camera;
    private readonly Hud _hud;
    private readonly Func<MapData?> _map;
    private readonly TapGestures _gestures;
    private readonly GroundHeights _ground;
    private int _uiTouches; // bit per touch index that began on the UI
    private int _worldTouches; // bit per touch index the gestures follow

    // ---- T-1064: walking by a held direction ----
    private readonly SteerController _steer;
    private readonly StickQuantizer _stickDirection = new();
    private readonly StickQuantizer _holdDirection = new();
    private int _stickIndex = -1;     // the finger holding the stick, or -1
    private Vector2 _stickCentre, _stickThumb;
    private int _holdIndex = -1;      // the lone finger on the ground that may become a hold, or -1
    private bool _holding;            // that finger walks the character toward itself
    private double _holdStart;
    private Vector2 _holdFrom, _holdAt;

    /// <summary>Creates the router. <paramref name="map"/> gives the map whose ground is shown, for the "nothing there to tap" check.</summary>
    public InputRouter(ClientConfig config, ClientSession session, DisplayBundle bundle, FollowCamera camera, Hud hud, Func<MapData?> map, GroundHeights ground)
    {
        _ground = ground;
        _config = config;
        _session = session;
        _bundle = bundle;
        _camera = camera;
        _hud = hud;
        _map = map;
        _gestures = new TapGestures(config);
        _steer = new SteerController(config);
    }

    /// <summary>T-1064: orders the held direction has sent (walks and stops), for measuring.</summary>
    public int SteerOrdersSent => _steer.Sent;

    /// <summary>T-1064: the direction held now (0 to 7, n first, clockwise), or −1.</summary>
    public int SteerDirection { get; private set; } = -1;

    /// <summary>Handles one input event.</summary>
    public void Handle(InputEvent @event)
    {
        var now = Clocks.View();
        switch (@event)
        {
            case InputEventScreenTouch { Pressed: true } touch:
                if (_hud.Blocks(touch.Position))
                {
                    _uiTouches |= Bit(touch.Index);
                    return;
                }
                _hud.HideInfo();
                if (_stickIndex < 0 && _hud.InStickZone(touch.Position))
                {
                    // T-1064: the stick: the ring under the thumb; this finger never reaches the gestures (a second finger elsewhere is no pinch).
                    _stickIndex = touch.Index;
                    _stickCentre = _hud.StickCentreFor(touch.Position);
                    _stickThumb = touch.Position;
                    _hud.HoldStick(_stickCentre, _stickThumb);
                    return;
                }
                if (_worldTouches == 0 && _holdIndex < 0)
                {
                    _holdIndex = touch.Index;   // a lone finger on the ground may become a hold
                    _holding = false;
                    _holdStart = now;
                    _holdFrom = _holdAt = touch.Position;
                }
                else EndHold();   // a second finger: a pinch, not a walk
                _worldTouches |= Bit(touch.Index);
                _gestures.UnitsPerDp = _hud.UnitsPerDp;
                _gestures.Press(touch.Index, touch.Position.X, touch.Position.Y, now);
                break;
            case InputEventScreenTouch touch:
                if ((_uiTouches & Bit(touch.Index)) != 0)
                {
                    _uiTouches &= ~Bit(touch.Index);
                    return;
                }
                if (touch.Index == _stickIndex)
                {
                    _stickIndex = -1;   // the next frame lets go of the direction, and the walk stops within a cell
                    _hud.ReleaseStick();
                    return;
                }
                _worldTouches &= ~Bit(touch.Index);
                var held = touch.Index == _holdIndex && _holding;
                if (touch.Index == _holdIndex) EndHold();
                switch (_gestures.Release(touch.Index, touch.Position.X, touch.Position.Y, now))
                {
                    case GestureResult.Tap:
                        if (held) _steer.Reset();   // a short hold that is still a tap: the tap's own order replaces the walk, as it always did
                        OnTap(new Vector2((float)_gestures.TapX, (float)_gestures.TapY), now);
                        break;
                    case GestureResult.LongPress:
                        if (!held) OnLongPress(new Vector2((float)_gestures.LongPressX, (float)_gestures.LongPressY));
                        break;
                }
                break;
            case InputEventScreenDrag drag:
                if ((_uiTouches & Bit(drag.Index)) != 0) return;
                if (drag.Index == _stickIndex)
                {
                    _stickThumb = drag.Position;
                    _hud.HoldStick(_stickCentre, _stickThumb);
                    return;
                }
                if (drag.Index == _holdIndex)
                {
                    _holdAt = drag.Position;
                    var limit = _config.TapMaxTravel * _hud.UnitsPerDp;
                    if (!_holding && _holdAt.DistanceSquaredTo(_holdFrom) > limit * limit) BeginHold();
                }
                if (_gestures.Drag(drag.Index, drag.Position.X, drag.Position.Y) == GestureResult.Zoom) _camera.Zoom(_gestures.ZoomFactor);
                break;
            case InputEventMagnifyGesture magnify:
                _camera.Zoom(1 / magnify.Factor);
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp }:
                _camera.Zoom(1 / _config.CameraWheelStep);
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelDown }:
                _camera.Zoom(_config.CameraWheelStep);
                break;
        }
    }

    /// <summary>
    /// Once per frame. While one finger is down and still, time may turn it into a long-press; at any other time this is one comparison.
    /// </summary>
    public void Tick()
    {
        var now = Clocks.View();
        if (_holdIndex >= 0 && !_holding && now - _holdStart >= _config.HoldMoveSeconds) BeginHold();
        if (_gestures.Waiting && _gestures.Tick(now) == GestureResult.LongPress && !_holding)
            OnLongPress(new Vector2((float)_gestures.LongPressX, (float)_gestures.LongPressY));
        Steer(now);
    }

    /// <summary>
    /// T-1064: the direction held this frame (the stick, else a held finger, else the WASD keys of a desktop development build) goes to the steering, which
    /// sends a walk a few cells ahead when the direction changes or the walk nears its end, and a stop when it is let go. A frame with nothing held and
    /// nothing walking does one comparison.
    /// </summary>
    private void Steer(double now)
    {
        var direction = -1;
        if (_stickIndex >= 0)
        {
            var radius = Mathf.Max(1f, _hud.StickRadius);
            var offset = _stickThumb - _stickCentre;
            direction = _stickDirection.Update(offset.X / radius, offset.Y / radius, _config.JoystickDeadZone, _config.JoystickHysteresisDegrees);
        }
        else
        {
            _stickDirection.Reset();
        }
        if (direction < 0 && _holding && _session.World.Own is { } own && _camera.TryTerrain(_holdAt, _ground, out var ground))
            direction = _holdDirection.Update(ground.X - own.X, ground.Z - own.Z, _config.HoldDeadZoneCells, _config.JoystickHysteresisDegrees);
        if (direction < 0) direction = KeyDirection();
        SteerDirection = direction;
        if (direction < 0 && !_steer.Walking) return;
        if (_session.World.SteerFrom is not { } from || _session.SteerGrid is not { } grid) return;
        var order = _steer.Update(direction, from, grid, now);
        if (order.Kind == SteerOrderKind.Walk) _session.Steer(order.Cell, now);
        else if (order.Kind == SteerOrderKind.Stop) _session.StopSteer(now);
    }

    /// <summary>
    /// T-1064: the WASD keys, in desktop development builds only (desktop is not a shipping platform). The code is compiled only for desktop targets
    /// (<c>GODOT_PC</c>, which the Godot SDK defines for Windows, Linux and macOS and not for Android or iOS) and runs only on a desktop
    /// (<see cref="ScreenProbe.Platform"/>), and never while a text field has the keyboard.
    /// </summary>
    private int KeyDirection()
    {
#if GODOT_PC
        if (ScreenProbe.Platform != UiPlatform.Desktop || _hud.Typing) return -1;
        return KeyStick.Direction(Godot.Input.IsPhysicalKeyPressed(Key.W), Godot.Input.IsPhysicalKeyPressed(Key.S),
            Godot.Input.IsPhysicalKeyPressed(Key.A), Godot.Input.IsPhysicalKeyPressed(Key.D));
#else
        return -1;
#endif
    }

    /// <summary>
    /// T-1064: the lone finger on the ground was held for <c>hold_move_seconds</c> or dragged past the tap distance: it walks the character toward itself until
    /// it lifts. Not when it pressed on something (a long-press there shows what it is), nor while a skill waits for its target tap.
    /// </summary>
    private void BeginHold()
    {
        if (_holdIndex < 0 || _holding) return;
        if (_session.Ui.PendingSkill is not null || PickEntity(_holdFrom, null, null) is not null)
        {
            _holdIndex = -1;
            return;
        }
        _holding = true;
        _holdDirection.Reset();
    }

    /// <summary>T-1064: the held finger lifted or a second one came: the next frame lets go of its direction (the walk stops within a cell).</summary>
    private void EndHold()
    {
        _holdIndex = -1;
        _holding = false;
        _holdDirection.Reset();
    }

    /// <summary>
    /// A tap: the living monster, ground item or NPC nearest the finger within its reach (a monster wins a tie, then an item): attack it, pick it up or talk to it;
    /// an NPC tapped directly beats the ground under it (T-601, ADR-002 row 174). Else the ground. It only
    /// asks; range, path, walkability and who may take an item are the server's.
    /// </summary>
    private void OnTap(Vector2 position, double now)
    {
        // A skill waiting for its target (T-502) only looks for monsters: a loot bag beside one must not take the tap.
        if (PickEntity(position, EntityKinds.Monster, _session.Ui.PendingSkill is null ? EntityKinds.Item : null, _session.Ui.PendingSkill is null ? EntityKinds.Npc : null) is { } id && _session.World.Find(id) is { } picked)
        {
            if (picked.Kind == EntityKinds.Npc) _session.TapNpc(id);
            else if (picked.Kind == EntityKinds.Item) _session.TapItem(id);
            else _session.TapEntity(id);
            return;
        }
        // T-902: another player tapped directly: the party panel offers to invite it (nothing is sent until Invite).
        // T-1026: inside a guild war's match a skill that waits for its target takes a fighter too (the other team for a hostile skill, the own for a
        // friendly one: the server decides which it may be).
        if ((_session.Ui.PendingSkill is null || _session.War.InMatch) && PickEntity(position, EntityKinds.Player, null) is { } player && player != _session.World.OwnId)
        {
            if (_session.Ui.PendingSkill is null) _session.TapPlayer(player);
            else _session.TapEntity(player);
            return;
        }
        if (!_camera.TryTerrain(position, _ground, out var ground)) return;
        var x = TouchTargets.CellOf(ground.X);
        var y = TouchTargets.CellOf(ground.Z);
        if (_map() is { } map && !map.Inside(x, y)) return; // nothing there to tap; everything else goes to the server
        _session.TapGround(new Game.Shared.World.GridCell(x, y), now);
    }

    /// <summary>A long-press on something shows what the bundle says about it. On the ground it does nothing.</summary>
    private void OnLongPress(Vector2 position)
    {
        if (PickEntity(position, null, null) is not { } id || _session.World.Find(id) is not { } entity) return;
        _hud.ShowInfo(EntityInfo.Title(entity, _bundle), EntityInfo.Subtitle(entity), position);
    }

    /// <summary>The living entity of <paramref name="kind"/>, <paramref name="other"/> or <paramref name="third"/> (any kind, dead included, when both are null) nearest the touch within its reach.</summary>
    private long? PickEntity(Vector2 position, string? kind, string? other, string? third = null)
    {
        var camera = _camera.Camera;
        var metrics = _hud.Metrics;
        var radius = TouchTargetRules.PickRadius(metrics.Platform, _config.TouchTargetDp, _hud.UnitsPerDp);
        long? best = null;
        var bestDistance = float.MaxValue;
        var entities = _session.World.Entities;
        for (var i = 0; i < entities.Count; i++)
        {
            var entity = entities[i];
            if (kind is not null && ((entity.Kind != kind && entity.Kind != other && entity.Kind != third) || entity.Dead)) continue;
            var lift = entity.Kind == EntityKinds.Item ? 0.15f : entity.Kind == EntityKinds.Npc ? 0.8f : 0.45f;   // a loot bag lies low; a monster's middle is about half a cell up
            lift = (float)EntitySizing.PickLift(lift, entity.DisplayHeight);   // T-1043: a tall model is tapped anywhere on its body, measured from its middle
            var world = new Vector3((float)entity.X, _ground.At(entity.X, entity.Z) + lift, (float)entity.Z);
            if (camera.IsPositionBehind(world)) continue;
            var center = camera.UnprojectPosition(world);
            // The shape's size on screen counts too, so a close-up monster is as easy to hit as it looks.
            var top = camera.UnprojectPosition(world + Vector3.Up * (float)EntitySizing.PickReach(0.6, entity.DisplayHeight));
            var reach = Mathf.Max((float)radius, center.DistanceTo(top));
            var distance = center.DistanceTo(position);
            // Strictly nearer wins; at the same distance a monster (the list's first kind) keeps the tap.
            if (distance <= reach && (distance < bestDistance || (distance == bestDistance && entity.Kind == kind)))
            {
                bestDistance = distance;
                best = entity.Id;
            }
        }
        return best;
    }

    private static int Bit(int index) => index is >= 0 and < 31 ? 1 << index : 0;
}
