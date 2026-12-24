using Game.Client.Core;
using Game.Client.Scene.HudParts;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// T-1064: the floating stick's place on the HUD (the zone the layout keeps clear in the lower left third, or the right third when mirrored), its drawing, and
/// the two Options switches: the stick on or off, and which side it is on. The input router owns the touches; this only answers where and draws.
/// </summary>
public sealed partial class Hud
{
    private readonly StickPart _stick;

    /// <summary>The floating stick is on (the player's choice in Options, else <c>joystick_enabled</c>).</summary>
    public bool StickOn => _prefs.EffectiveJoystick(_config);

    /// <summary>The stick is on the right and the skill arc on the left (the player's choice, else <c>joystick_swap_sides</c>).</summary>
    public bool StickRight => _prefs.EffectiveStickRight(_config);

    /// <summary>The Options switch that turns the stick on or off.</summary>
    public Button StickSwitch => _stickSwitch;

    /// <summary>The Options switch that moves the stick to the other side.</summary>
    public Button StickSideSwitch => _stickSideSwitch;

    /// <summary>The stick's ring radius in canvas units, as the layout fitted it (0 when it is off).</summary>
    public float StickRadius => _stick.Shown ? _stick.Radius : 0;

    /// <summary>The stick zone in canvas coordinates (for the scripted run and the screenshots); empty when the stick is off.</summary>
    public Rect2 StickZone => _stick.Shown ? new Rect2(_safe.Position + _stick.Zone.Position, _stick.Zone.Size) : default;

    /// <summary>True when a touch at <paramref name="position"/> (canvas coordinates) starts the stick: it is on, shown, and the touch is in its zone.</summary>
    public bool InStickZone(Vector2 position) => _stick.Shown && !_panel.Visible && _stick.Zone.HasPoint(position - _safe.Position);

    /// <summary>Where the ring goes, in canvas coordinates, for a thumb landing at <paramref name="position"/>: under it, kept whole inside the zone.</summary>
    public Vector2 StickCentreFor(Vector2 position) => _stick.CentreFor(position - _safe.Position) + _safe.Position;

    /// <summary>Draws the stick held: the ring at <paramref name="centre"/>, the knob toward <paramref name="thumb"/> (canvas coordinates).</summary>
    public void HoldStick(Vector2 centre, Vector2 thumb) => _stick.Hold(centre - _safe.Position, thumb - _safe.Position);

    /// <summary>The thumb let go: the ring goes back to rest.</summary>
    public void ReleaseStick() => _stick.Release();

    /// <summary>True while a text field has the keyboard (the chat line): the development build's WASD keys type there and do not walk.</summary>
    public bool Typing => _root.GetViewport()?.GuiGetFocusOwner() is LineEdit or TextEdit;

    /// <summary>Turns the stick on or off and stores the choice on the device, as the other preferences.</summary>
    public void SetStickOn(bool on)
    {
        _prefs.Joystick = on;
        var stored = UserPrefsStore.Load();   // the sound settings keep their own copy: write only this choice over what is stored
        stored.Joystick = on;
        UserPrefsStore.Save(stored);
        _stick.Release();
        RefreshStickSwitches();
        _layoutDirty = true;
    }

    /// <summary>Puts the stick on the right (the HUD mirrored) or back on the left, and stores the choice.</summary>
    public void SetStickRight(bool right)
    {
        _prefs.StickRight = right;
        var stored = UserPrefsStore.Load();
        stored.StickRight = right;
        UserPrefsStore.Save(stored);
        _stick.Release();
        RefreshStickSwitches();
        _layoutDirty = true;
    }

    private void BuildStickSwitches()
    {
        _stickSwitch.Pressed += () => { Tap(); SetStickOn(!StickOn); };
        _stickSideSwitch.Pressed += () => { Tap(); SetStickRight(!StickRight); };
        _soundGrid.AddChild(_stickSwitch);
        _soundGrid.AddChild(_stickSideSwitch);
        _interactive.Add(_stickSwitch);
        _interactive.Add(_stickSideSwitch);
        RefreshStickSwitches();
    }

    private void RefreshStickSwitches()
    {
        _stickSwitch.Text = UiText.StickSetting(StickOn);
        _stickSideSwitch.Text = UiText.StickSideSetting(StickRight);
    }
}
