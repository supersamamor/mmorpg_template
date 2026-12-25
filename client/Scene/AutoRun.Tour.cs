using System.Diagnostics;
using System.Globalization;
using Game.Client.Core;
using Game.Client.Core.Net;
using Game.Shared.World;
using Godot;

namespace Game.Client.Scene;

// T-1034: a look at places (run-e2e.ps1 -Run tour). Where to stand is an argument of the run, so no map, cell or content id is in this code.
public sealed partial class AutoRun
{
    private const string TourWarp = "warp";
    private const string TourAttack = "attack";
    private const string TourWait = "wait=";
    private const string TourBehind = "behind";
    private const string TourZone = "zone";
    private const double TourZoneSeconds = 60;

    /// <summary>
    /// A new character walks to each stop the run names, in order, and at each takes a picture (windowed) and the frame's draw calls and triangles. A stop is
    /// <c>label@x,y</c>, a walkable cell of the map the character is on by then; the stop <c>warp</c> takes the nearest warp of that map. Used to look at a
    /// map's dressing from the game's own camera and to measure it (ARCHITECTURE §9); it checks only that every stop was reached.
    /// T-1043: every stop also says where the camera is (a camera zone's scale) and, for each tall model in view, whether all of it is on screen; the stop
    /// <c>wait=&lt;seconds&gt;</c> stands still that long; <c>behind</c> walks to the cell north of the nearest tall monster (where the camera cannot see past it); <c>attack</c> auto-attacks the nearest living tall monster (else the nearest monster) and says from how many cells away the character swung (a wide body is attacked from its edge).
    /// T-1081: the stop <c>zone</c> (or <c>zone=&lt;display key&gt;</c>, which first attacks the nearest living monster drawn with that key, so it answers) waits until a ground
    /// zone is drawn, then says what is drawn and takes a picture.
    /// </summary>
    private async Task TourRunAsync(string[] stops)
    {
        await LoginAsync();
        Check(stops.Length > 0, "the tour names at least one stop");
        foreach (var stop in stops)
        {
            if (stop == TourWarp)
            {
                await WarpAsync();
                continue;
            }
            if (stop == TourAttack)
            {
                await TourAttackAsync();
                continue;
            }
            if (stop == TourZone || stop.StartsWith(TourZone + "=", StringComparison.Ordinal))
            {
                await TourZoneAsync(stop.Length > TourZone.Length ? stop[(TourZone.Length + 1)..] : null);
                continue;
            }
            if (stop == TourBehind)
            {
                await TourBehindAsync();
                continue;
            }
            if (stop.StartsWith(TourWait, StringComparison.Ordinal))
            {
                // T-1043: stands where it is for this many seconds (a second client's tour: a party member to have in view while another client measures).
                Check(double.TryParse(stop[TourWait.Length..], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds is > 0 and <= 600, $"the stop '{stop}' is wait=<seconds>");
                await SecondsAsync(seconds);
                continue;
            }
            var at = stop.IndexOf('@');
            var parts = at > 0 ? stop[(at + 1)..].Split(',') : Array.Empty<string>();
            Check(parts.Length == 2 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out _) && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out _),
                $"the stop '{stop}' is label@x,y or '{TourWarp}'");
            var label = stop[..at];
            var cell = new GridCell(int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture));
            var map = CurrentMap();
            Check(map.IsWalkable(cell.X, cell.Y), $"{cell} is a walkable cell of {map.Id}");
            var clock = Stopwatch.StartNew();
            while (Own().Cell.X != cell.X || Own().Cell.Y != cell.Y || Own().IsWalking)
            {
                Check(clock.Elapsed.TotalSeconds < 120, $"walked to {cell} within two minutes (at {Own().Cell})");
                if (Session.Ui.Dead)
                {
                    Print("tour: died on the way, respawning");
                    _main.Hud!.PressPanelButton();
                    await SecondsAsync(1);
                }
                if (!Own().IsWalking)
                {
                    Session.TapGround(cell, Clocks.View());   // may be off screen: the intent a tap on the minimap's far side would make
                    await SecondsAsync(0.5);
                }
                await FrameAsync();
            }
            await SecondsAsync(0.5);
            Print($"tour: {label} at {cell} on {map.Id} \"{map.Name}\", {_main.Map!.Triangles} map triangles; {await RenderCostAsync()}");
            // T-1015: the live events the server says are on (a server started with --calendar-now in a schedule), as the HUD marks them.
            Print($"tour: live events on: {(Session.Events.Active.Count == 0 ? "none" : string.Join(", ", Session.Events.Active.Select(e => e.Id)))}; HUD marks: [{string.Join(", ", _main.Hud!.EventTexts)}]");
            Print("tour: " + TourCameraLine());
            await ShotAsync("-" + label);
        }
        Print($"tour: {stops.Length} stops");
        Session.Logout(Clocks.Wall());
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.LoginScreen, 10, "bye logout");
    }

    /// <summary>T-1043: the camera at this stop, and every tall model in view: its size as drawn, whether its feet and its top are on screen, and whether it is see-through.</summary>
    private string TourCameraLine()
    {
        var camera = _main.Camera!;
        var own = Own();
        var rect = _main.GetViewport().GetVisibleRect().Size;
        var line = $"camera zone scale {CurrentMap().CameraScaleAt(own.Cell.X, own.Cell.Y):0.##}, now {camera.ZoneScale:0.00}, distance {camera.EffectiveDistance:0.0} (own zoom {camera.Distance:0.0})";
        foreach (var entity in Session.World.Entities)
        {
            if (entity.Kind != Game.Shared.Protocol.EntityKinds.Monster || entity.Dead || !(entity.DisplayHeight > Game.Client.Core.World.EntitySizing.TallHeight)) continue;
            var ground = _main.Map!.Ground.At(entity.X, entity.Z);
            var feet = camera.Camera.UnprojectPosition(new Vector3((float)entity.X, ground, (float)entity.Z));
            var top = camera.Camera.UnprojectPosition(new Vector3((float)entity.X, ground + (float)entity.DisplayHeight, (float)entity.Z));
            var whole = top.Y >= 0 && feet.Y <= rect.Y && top.X >= 0 && top.X <= rect.X;
            line += $"; {entity.DisplayKey} at {entity.Cell} is {entity.DisplayHeight:0.00} tall and {entity.DisplayRadius * 2:0.00} wide, {own.Cell.Y - entity.Cell.Y} cell(s) north: top at y {top.Y:0} of {rect.Y:0}, "
                    + (whole ? "whole on screen" : "CUT OFF") + (entity.SeeThrough > 0 ? $", see-through {entity.SeeThrough:0.00}" : string.Empty);
        }
        return line + $"; {_main.Presenter!.SeeThroughCount} see-through";
    }

    /// <summary>T-1043: auto-attacks the nearest living tall monster (else the nearest of any size) and says from where the first swing landed. No content id.</summary>
    private async Task TourAttackAsync()
    {
        var own = Own();
        var target = Session.World.Entities.Where(e => e.Kind == Game.Shared.Protocol.EntityKinds.Monster && !e.Dead)
            .OrderBy(e => e.DisplayHeight > Game.Client.Core.World.EntitySizing.TallHeight ? 0 : 1)   // a tall model first: the one the stop is about
            .ThenBy(e => GridDistance.Chebyshev(e.Cell, own.Cell)).ThenBy(e => e.Id).FirstOrDefault();
        Check(target is not null, "a living monster is in view to attack");
        var hp = target!.Hp ?? 1;
        Session.TapEntity(target.Id);
        var clock = Stopwatch.StartNew();
        var nearest = int.MaxValue;
        while (clock.Elapsed.TotalSeconds < 30 && Session.World.Find(target.Id) is { Dead: false } seen && (seen.Hp ?? 1) >= hp)
        {
            nearest = Math.Min(nearest, GridDistance.Chebyshev(seen.Cell, Own().Cell));
            await FrameAsync();
        }
        var from = GridDistance.Chebyshev(target.Cell, Own().Cell);
        Check(clock.Elapsed.TotalSeconds < 30, $"the first hit on {target.DisplayKey} landed within 30 s (at {Own().Cell}, it at {target.Cell})");
        Print($"tour: attacked {target.DisplayKey} at {target.Cell} from {Own().Cell}: {from} cell(s) from its cell, never nearer than {Math.Min(nearest, from)}; {(Own().IsWalking ? "still walking" : "standing")}");
        await ShotAsync("-attack-" + (target.DisplayKey ?? "monster").Split('.')[^1]);
    }

    /// <summary>
    /// T-1081: waits until a ground zone the server showed is drawn as a decal, attacking the nearest living monster drawn as <paramref name="provoke"/> (a display key of the
    /// run's) when one is named, so a monster that only hits back lays its zone. Says what is drawn (side, time left, armed) and the frame's cost, and takes a picture.
    /// </summary>
    private async Task TourZoneAsync(string? provoke)
    {
        var decals = _main.ZoneDecals!;
        var clock = Stopwatch.StartNew();
        while (decals.Count == 0 && clock.Elapsed.TotalSeconds < TourZoneSeconds)
        {
            if (Session.Ui.Dead)
            {
                Print("tour: died while waiting for a zone, respawning");
                _main.Hud!.PressPanelButton();
                await SecondsAsync(1);
            }
            if (provoke is not null && !Own().IsWalking)
            {
                var own = Own();
                var target = Session.World.Entities.Where(e => e.Kind == Game.Shared.Protocol.EntityKinds.Monster && !e.Dead && e.DisplayKey == provoke)
                    .OrderBy(e => GridDistance.Chebyshev(e.Cell, own.Cell)).ThenBy(e => e.Id).FirstOrDefault();
                if (target is not null) Session.TapEntity(target.Id);
            }
            await SecondsAsync(0.5);
        }
        Check(decals.Count > 0, $"a ground zone was drawn within {TourZoneSeconds:0} s");
        await SecondsAsync(0.7);   // past its fade-in
        var now = Clocks.View();
        foreach (var zone in Session.World.Zones)
            Print($"tour: zone {zone.Id} at {zone.Cell} radius {zone.Radius}, {(zone.Friend ? "a friend's" : "a foe's")}, {(zone.Armed(now) ? "armed" : "arming")}, {zone.Remaining(now):0.0} s left ({zone.FractionLeft(now):P0}), opacity {zone.Opacity(now):0.00}, vfx {zone.Vfx ?? "none"}");
        Print($"tour: {decals.Count} zone decal(s) drawn, own cell {Own().Cell}; {await RenderCostAsync()}");
        await ShotAsync("-zone");
    }

    /// <summary>T-1043: walks behind the nearest tall living monster (the cell north of it, else its own cell) and says whether it is drawn see-through. No content id.</summary>
    private async Task TourBehindAsync()
    {
        var own = Own();
        var target = Session.World.Entities.Where(e => e.Kind == Game.Shared.Protocol.EntityKinds.Monster && !e.Dead && e.DisplayHeight > Game.Client.Core.World.EntitySizing.TallHeight)
            .OrderBy(e => GridDistance.Chebyshev(e.Cell, own.Cell)).ThenBy(e => e.Id).FirstOrDefault();
        Check(target is not null, "a tall living monster is in view to walk behind");
        var map = CurrentMap();
        var clock = Stopwatch.StartNew();
        // It may stroll: the cell is taken again from where it stands until the character is behind it and it is see-through.
        while (target!.SeeThrough < _main.Config.OccluderFade - 0.01 && clock.Elapsed.TotalSeconds < 40)
        {
            var cell = map.IsWalkable(target.Cell.X, target.Cell.Y - 1) ? new GridCell(target.Cell.X, target.Cell.Y - 1) : target.Cell;
            if (!Own().Cell.Equals(cell) && !Own().IsWalking) Session.TapGround(cell, Clocks.View());
            await SecondsAsync(0.25);
        }
        Check(target.SeeThrough > 0, $"{target.DisplayKey} at {target.Cell} is see-through with the character at {Own().Cell}");
        Print($"tour: behind {target.DisplayKey} at {target.Cell}, standing at {Own().Cell}; " + TourCameraLine());
        await ShotAsync("-behind-" + (target.DisplayKey ?? "monster").Split('.')[^1]);
    }
}
