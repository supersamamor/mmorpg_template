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

    /// <summary>
    /// A new character walks to each stop the run names, in order, and at each takes a picture (windowed) and the frame's draw calls and triangles. A stop is
    /// <c>label@x,y</c>, a walkable cell of the map the character is on by then; the stop <c>warp</c> takes the nearest warp of that map. Used to look at a
    /// map's dressing from the game's own camera and to measure it (ARCHITECTURE §9); it checks only that every stop was reached.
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
            await ShotAsync("-" + label);
        }
        Print($"tour: {stops.Length} stops");
        Session.Logout(Clocks.Wall());
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.LoginScreen, 10, "bye logout");
    }
}
