using System.Diagnostics;
using System.Globalization;
using Game.Client.Core;
using Game.Client.Core.Net;
using Game.Client.Core.World;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// The scripted dungeon run (T-1020), two dev-login clients against a real server whose content copy starts new characters beside a dungeon's door:
/// <list type="bullet">
/// <item><c>--e2e-dungeon &lt;ally&gt; &lt;door x&gt; &lt;door y&gt; &lt;dungeon map&gt;</c> (the leader): enters, asks the script for the second client, invites it through the party panel,
/// walks onto the door's cell and sees the map change to the dungeon, waits until the ally stands in the same instance (it is in view), kills the monster the
/// script names (<c>--e2e-monster</c>: the one whose death clears the dungeon in the content copy), is put back outside when the cleared instance closes, and
/// walks onto the door again to see the refusal the server gives a character that has cleared the dungeon today, in words.</item>
/// <item><c>--e2e-dungeon-join &lt;leader&gt; &lt;door x&gt; &lt;door y&gt; &lt;dungeon map&gt;</c> (the ally): enters, answers the invite, follows the leader through the door once the party
/// panel says the leader is on the dungeon's map, sees the leader inside, and is put back outside with it.</item>
/// </list>
/// The script reads the door and the map out of <c>content/</c>; nothing of the content is written here.
/// </summary>
public sealed class DungeonRuns
{
    private readonly Main _main;
    private readonly string _monster;
    private readonly GridCell _door;
    private readonly string _dungeon;

    /// <summary>Prepares the runs: the door's cell on the start map, the dungeon's map id and the monster to kill (the script's, never written here).</summary>
    public DungeonRuns(Main main, string monster, GridCell door, string dungeon)
    {
        _main = main;
        _monster = monster;
        _door = door;
        _dungeon = dungeon;
    }

    private ClientSession Session => _main.Session!;

    private WorldView World => Session.World;

    /// <summary>The leader.</summary>
    public async Task LeaderAsync(string ally)
    {
        await EnterAsync();
        var outside = World.MapId!;
        var start = Own().Cell;
        Print($"dungeon: leader {_main.Config.DevName} on {outside} at {start}; asking for {ally}");
        Print("@ dungeon-second:" + _main.Config.DevName);
        var hud = _main.Hud!;
        Press(hud.Chat!.OpenButton);
        await FramesAsync(2);
        Press(hud.Chat.PartyButton);
        await FramesAsync(2);
        var panel = hud.Party!;
        var sent = false;
        void Notice(PartyNoticeMessage n) => sent |= n.Notice == PartyNotices.InviteSent;
        Session.PartyNoticeReceived += Notice;
        for (var tries = 0; !sent; tries++)
        {
            if (tries > 40) throw new TimeoutException("the ally never came online");
            panel.NameField.Text = ally;
            Press(panel.InviteButton);
            await SecondsAsync(1.5);
        }
        Session.PartyNoticeReceived -= Notice;
        await UntilAsync(() => Session.Party.InParty && Session.Party.Members.Count == 2, 30, "the ally joining");
        Press(panel.CloseButton);
        Print("dungeon: party of two");

        // Through the door: the ordinary map change, into the party's own instance.
        Session.TapGround(_door, Clocks.View());
        await UntilAsync(() => World.MapId == _dungeon && _main.LoadedMap == _dungeon && World.Own is not null, 30, "the map change into the dungeon");
        var arrival = Own().Cell;
        Print($"dungeon: inside {_dungeon} at {arrival}");
        await UntilAsync(() => World.Entities.Any(e => e.Kind == EntityKinds.Player && e.Id != World.OwnId), 60, "the ally arriving in the same instance");
        Print("dungeon: the ally is in view: one instance for the party");

        // The clear: the script's monster dies.
        var clock = Stopwatch.StartNew();
        var killed = false;
        while (!killed)
        {
            if (clock.Elapsed.TotalSeconds > 180) throw new TimeoutException($"{_monster} was not killed; map {World.MapId}, own {World.Own?.Cell}, flash {Session.Ui.Flash}");
            Check(World.MapId == _dungeon, "still inside while the monster lives");
            var monster = World.Entities.FirstOrDefault(e => e.Kind == EntityKinds.Monster && !e.Dead && e.DisplayKey == _monster);
            if (monster is null)
            {
                // Not in view yet (or it blinked away): walk on toward where it was last seen, else east along the entry room's row.
                Session.TapGround(_seen ?? StepToward(new GridCell(CurrentMap().Width / 2, arrival.Y)), Clocks.View());
                await SecondsAsync(1.5);
                continue;
            }
            _seen = monster.Cell;
            Session.TapEntity(monster.Id);
            await SecondsAsync(0.5);
            if (Session.Ui.Target != monster.Id && World.Find(monster.Id) is { Dead: false })
            {
                // Refused: the entry room is a safe zone, and nobody attacks out of one. A few steps toward it first.
                Session.TapGround(StepToward(monster.Cell), Clocks.View());
                await SecondsAsync(1.5);
                continue;
            }
            var fight = Stopwatch.StartNew();
            while (World.Find(monster.Id) is { Dead: false } && !Session.Ui.Dead && fight.Elapsed.TotalSeconds < 6) await FramesAsync(1);
            killed = World.Find(monster.Id) is null or { Dead: true };
            if (Session.Ui.Dead) throw new InvalidOperationException("the leader died in the weak-monster copy");
        }
        Print($"dungeon: {_monster} is dead after {clock.Elapsed.TotalSeconds:0.0} s");

        // Cleared: the instance stays open for the copy's few seconds, then both are put outside, at the exit.
        await UntilAsync(() => World.MapId == outside && _main.LoadedMap == outside && World.Own is not null, 60, "being put outside after the clear");
        Check(Own().Cell.Equals(start), $"the exit is where the content copy starts its characters: {Own().Cell}, not {start}");
        Print($"dungeon: cleared and closed; back on {outside} at {Own().Cell}");

        // Once a day: the door stays shut now, and the reason is on screen.
        await SecondsAsync(1);
        Session.TapGround(_door, Clocks.View());
        var refusal = UiText.InstanceRefused(InstanceReasons.LockedOut);
        await UntilAsync(() => Session.Ui.Flash == refusal, 20, "the lockout's words (" + refusal + ")");
        Check(World.MapId == outside, "a refused door leaves the player outside");
        Print("dungeon: the door says: " + Session.Ui.Flash);
        await LeaveAsync();
    }

    private GridCell? _seen;

    /// <summary>The ally.</summary>
    public async Task AllyAsync(string leader)
    {
        await EnterAsync();
        var outside = World.MapId!;
        Print($"dungeon: ally {_main.Config.DevName} on {outside}; waiting for {leader}'s invite");
        var panel = _main.Hud!.Party!;
        await UntilAsync(() => panel.PromptShown && Session.Party.Invite?.Name == leader, 90, "the invite prompt");
        Press(panel.AcceptButton);
        await UntilAsync(() => Session.Party.InParty && Session.Party.Members.Count == 2, 15, "joining");
        await UntilAsync(() => Session.Party.Members.FirstOrDefault(m => !m.Mine) is { Known: true } m && m.Map == _dungeon, 60, "the leader entering the dungeon");
        Session.TapGround(_door, Clocks.View());
        await UntilAsync(() => World.MapId == _dungeon && _main.LoadedMap == _dungeon && World.Own is not null, 30, "the map change into the dungeon");
        await UntilAsync(() => World.Entities.Any(e => e.Kind == EntityKinds.Player && e.Id != World.OwnId), 30, "the leader in view");
        Print("dungeon: inside with the leader");
        await UntilAsync(() => World.MapId == outside && _main.LoadedMap == outside && World.Own is not null, 240, "being put outside after the clear");
        Print($"dungeon: put outside with the party at {Own().Cell}");
        await SecondsAsync(1);
        Session.Logout(Clocks.Wall());
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.LoginScreen, 10, "bye logout");
    }

    private EntityView Own() => World.Own ?? throw new InvalidOperationException("not in the world");

    private Game.Client.Core.Bundle.MapData CurrentMap() =>
        World.MapId is { } id && _main.Bundle!.TryGetMap(id, out var map) && map is not null ? map : throw new InvalidOperationException("no map " + World.MapId);

    private GridCell StepToward(GridCell target)
    {
        var map = CurrentMap();
        var own = Own().Cell;
        double dx = target.X - own.X, dy = target.Y - own.Y;
        var length = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
        for (var reach = Math.Min(4, length); reach >= 1; reach--)
        {
            var cell = new GridCell(own.X + (int)Math.Round(dx / length * reach), own.Y + (int)Math.Round(dy / length * reach));
            if (map.IsWalkable(cell.X, cell.Y)) return cell;
        }
        return own;
    }

    private async Task EnterAsync()
    {
        await FramesAsync(3);
        Session.Login(_main.Config.DevName, Clocks.Wall());
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.Online && World.Own is not null && _main.LoadedMap == World.MapId, 20, "entering the world");
        await FramesAsync(3);
    }

    private async Task LeaveAsync()
    {
        Session.Logout(Clocks.Wall());
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.LoginScreen, 10, "bye logout");
        await FramesAsync(3);
    }

    private static void Press(Button button)
    {
        Check(button.IsVisibleInTree() && !button.Disabled, $"the button \"{button.Text}\" can be pressed");
        button.EmitSignal(BaseButton.SignalName.Pressed);
    }

    private async Task FramesAsync(int count)
    {
        for (var i = 0; i < count; i++) await _main.ToSignal(_main.GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task SecondsAsync(double seconds)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < seconds) await FramesAsync(1);
    }

    private async Task UntilAsync(Func<bool> condition, double seconds, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed.TotalSeconds > seconds)
                throw new TimeoutException($"timed out after {seconds} s waiting for {what}; phase {Session.Connection.Phase}; map {World.MapId} (loaded {_main.LoadedMap}), own {World.Own?.Cell}; party " +
                                           string.Join(", ", Session.Party.Members.Select(m => $"{m.Name} {m.Map} {m.Cell}")) + "; flash " + Session.Ui.Flash);
            await FramesAsync(1);
        }
    }

    /// <summary>What follows <paramref name="flag"/>: the other client's name, the door's cell and the dungeon's map id.</summary>
    public static (string Name, GridCell Door, string Dungeon)? Args(string[] args, string flag)
    {
        var at = Array.IndexOf(args, flag);
        if (at < 0 || at + 4 >= args.Length) return null;
        return (args[at + 1], new GridCell(int.Parse(args[at + 2], CultureInfo.InvariantCulture), int.Parse(args[at + 3], CultureInfo.InvariantCulture)), args[at + 4]);
    }

    private static void Check(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException("check failed: " + what);
    }

    private static void Print(string line) => GD.Print("[e2e] " + line);
}
