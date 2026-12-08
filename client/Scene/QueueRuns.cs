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
/// The scripted runs of T-1021, each two dev-login clients against a real server on a content copy the script makes (nothing of the content is written here: the
/// maps, the monster, the door and the amounts are the script's).
/// <list type="bullet">
/// <item><b>The queue</b>. <c>--e2e-queue &lt;ally&gt; &lt;dungeon map&gt; &lt;pay&gt;</c> (the first to queue): opens the queue panel from the party panel, reads its role and that
/// its role is in short supply in the dungeon's row, queues, asks the script for the second client, sees the found group's prompt say the bonus is its own,
/// confirms, is taken into the dungeon without walking, sees the bonus's mark on the HUD, kills the script's monster, is paid the clear reward with the bonus
/// (<c>pay</c>), and is put outside without the bonus. <c>--e2e-queue-join &lt;first&gt; &lt;dungeon map&gt; &lt;pay&gt;</c> (the second): sees no short role in the row (the
/// first one waits), queues, confirms a group without the bonus, is taken in, and is paid the plain reward. With <c>--screenshot</c> the first client saves the
/// panel with the marks, the panel while waiting and the prompt.</item>
/// <item><b>The duo trial</b>. <c>--e2e-trial &lt;partner&gt; &lt;door x&gt; &lt;door y&gt; &lt;trial map&gt; &lt;pay&gt;</c>: walks onto the door without a bond and reads the refusal,
/// asks the partner to be its duo, walks in when bonded, sees the partner in the same instance, kills the script's monster, is checked in for the day by the
/// clear and paid, and is put outside. <c>--e2e-trial-join &lt;asker&gt; ...</c> (the partner): accepts, follows through the door, and is checked in and paid too.</item>
/// </list>
/// </summary>
public sealed class QueueRuns
{
    private readonly Main _main;
    private readonly string _monster;
    private readonly Func<string, Task> _shot;
    private GridCell? _seen;

    /// <summary>Prepares the runs; <paramref name="monster"/> is what the first client kills (the script's <c>--e2e-monster</c>).</summary>
    public QueueRuns(Main main, string monster, Func<string, Task> shot)
    {
        _main = main;
        _monster = monster;
        _shot = shot;
    }

    private ClientSession Session => _main.Session!;

    private WorldView World => Session.World;

    // ---- the queue ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>The first to queue: the short role.</summary>
    public async Task FirstAsync(string ally, string dungeon, long pay)
    {
        await EnterAsync();
        var outside = World.MapId!;
        var panel = await OpenQueueAsync();
        var queue = Session.DungeonQueue;
        var row = queue.Dungeons.FirstOrDefault(d => d.Id == dungeon) ?? throw new InvalidOperationException("the queue does not list " + dungeon + ": " + panel.Text);
        var role = queue.Role ?? throw new InvalidOperationException("the server did not say the role");
        var offer = queue.Offer ?? throw new InvalidOperationException("the server did not say what a short role gets");
        Check(row.Short.Contains(role), $"nobody waits, so the role this character fills ({role}) is in short supply: " + panel.Text);
        Check(panel.Text.Contains(UiText.QueueShort(row.Short, offer.Name)) && panel.Text.Contains(UiText.QueueRole(role)), "the panel says the role and the short roles in words: " + panel.Text);
        Print("queue: " + panel.Text);
        await _shot("-roles");

        Press(panel.JoinButtonOf(dungeon) ?? throw new InvalidOperationException("no Queue up on the row of " + dungeon + ": " + panel.Text));
        await UntilAsync(() => queue.State == QueueStates.Queued, 15, "being queued");
        Check(panel.LeaveButton.IsVisibleInTree() && panel.JoinButtonOf(dungeon) is null, "queued: Leave queue instead of Queue up");
        await SecondsAsync(2.2);
        Check(queue.Waited(Clocks.Wall()) >= 2 && panel.Text.Contains("Waiting 0:0"), "the wait is counted: " + panel.Text);
        Print("queue: " + panel.Text);
        await _shot("-waiting");
        Print("@ queue-second:" + _main.Config.DevName);

        await UntilAsync(() => panel.PromptShown && queue.Match is not null, 120, "the found group's prompt");
        Check(queue.Match!.Id == dungeon && queue.Match.Bonus && panel.PromptText.Contains(offer.Name), "the prompt names the dungeon and the bonus: " + panel.PromptText);
        Print("queue: " + panel.PromptText);
        await _shot("-match");
        var before = Session.Inventory.Currency;
        Press(panel.AcceptButton);
        if (panel.Open) Press(panel.CloseButton);

        // Taken in: no door was walked through.
        await UntilAsync(() => World.MapId == dungeon && _main.LoadedMap == dungeon && World.Own is not null, 60, "being taken into the dungeon");
        Check(Session.Party.InParty && Session.Party.Members.Count == 2 && Session.Party.Members.Any(m => m.Name == ally), "the group is one party");
        await UntilAsync(() => queue.Bonus is not null, 15, "the bonus on this run");
        await UntilAsync(() => _main.Hud!.EventTexts.Any(t => t.StartsWith(UiText.StatusLetter(offer.Name), StringComparison.Ordinal)), 10, "the bonus's mark on the HUD");
        Print($"queue: inside {dungeon} with {ally}; carrying {queue.Bonus!.Name}; HUD marks: {string.Join(", ", _main.Hud!.EventTexts)}");

        await KillAsync(dungeon);
        await UntilAsync(() => Session.Inventory.Currency - before >= pay, 20, $"the clear reward with the bonus ({pay}); got {Session.Inventory.Currency - before}");
        Check(Session.Inventory.Currency - before == pay, $"paid {Session.Inventory.Currency - before}, expected {pay}");
        Print($"queue: cleared; paid {pay} with {queue.Bonus?.Name}");

        await UntilAsync(() => World.MapId == outside && _main.LoadedMap == outside && World.Own is not null, 60, "being put outside after the clear");
        await UntilAsync(() => queue.Bonus is null, 15, "the bonus ending with the run");
        Check(_main.Hud!.EventTexts.Count == 0, "no mark outside: " + string.Join(", ", _main.Hud.EventTexts));
        Print("queue: outside again, the bonus is over");
        await LeaveAsync();
    }

    /// <summary>The second to queue: its role is no longer short.</summary>
    public async Task SecondAsync(string first, string dungeon, long pay)
    {
        await EnterAsync();
        var outside = World.MapId!;
        var panel = await OpenQueueAsync();
        var queue = Session.DungeonQueue;
        var row = queue.Dungeons.FirstOrDefault(d => d.Id == dungeon) ?? throw new InvalidOperationException("the queue does not list " + dungeon);
        Check(queue.Role is { } role && !row.Short.Contains(role), "one of this role waits already: it is not in short supply now: " + panel.Text);
        Print("queue: second sees " + panel.Text);
        var before = Session.Inventory.Currency;
        Press(panel.JoinButtonOf(dungeon) ?? throw new InvalidOperationException("no Queue up on the row of " + dungeon));
        await UntilAsync(() => panel.PromptShown && queue.Match is not null, 30, "the found group's prompt");
        Check(!queue.Match!.Bonus && queue.Offer is { } offer && !panel.PromptText.Contains(offer.Name), "no bonus for a role that was not short: " + panel.PromptText);
        Press(panel.AcceptButton);
        if (panel.Open) Press(panel.CloseButton);
        await UntilAsync(() => World.MapId == dungeon && _main.LoadedMap == dungeon && World.Own is not null, 60, "being taken into the dungeon");
        await UntilAsync(() => World.Entities.Any(e => e.Kind == EntityKinds.Player && e.Id != World.OwnId), 30, "the first in view: one instance");
        Check(Session.Party.InParty && Session.Party.Members.Any(m => m.Name == first), "in the first one's party");
        await UntilAsync(() => World.MapId == outside && _main.LoadedMap == outside && World.Own is not null, 300, "being put outside after the clear");
        Check(queue.Bonus is null, "never carried the bonus");
        Check(Session.Inventory.Currency - before == pay, $"paid {Session.Inventory.Currency - before}, expected the plain reward {pay}");
        Print($"queue: second paid {pay}, no bonus");
        await SecondsAsync(1);
        await LeaveAsync();
    }

    // ---- the duo trial -----------------------------------------------------------------------------------------------------------------------

    /// <summary>The asker of the trial run.</summary>
    public async Task TrialAsync(string partner, GridCell door, string trial, long pay)
    {
        await EnterAsync();
        var outside = World.MapId!;
        // No bond: the door says why not.
        Session.TapGround(door, Clocks.View());
        var refusal = UiText.InstanceRefused(InstanceReasons.NoBond);
        await UntilAsync(() => Session.Ui.Flash == refusal, 20, "the door's words without a bond (" + refusal + ")");
        Check(World.MapId == outside, "a refused door leaves the player outside");
        Print("trial: the door says: " + Session.Ui.Flash);

        Print("@ trial-second:" + _main.Config.DevName);
        var asked = false;
        void Notice(DuoNoticeMessage n) => asked |= n.Notice == DuoNotices.AskSent;
        Session.DuoNoticeReceived += Notice;
        for (var tries = 0; !asked; tries++)
        {
            if (tries > 40) throw new TimeoutException("the partner never came online");
            Session.AskDuo(partner);
            await SecondsAsync(1.5);
        }
        Session.DuoNoticeReceived -= Notice;
        await UntilAsync(() => Session.Duo.Bonded, 60, "the partner's answer");
        Check(!Session.Duo.State!.CheckedIn, "not checked in yet today");
        var before = Session.Inventory.Currency;

        // Step off the door's cell and on again: a warp cell is entered by walking onto it.
        await WalkThroughAsync(door, trial);
        Print($"trial: inside {trial} at {Own().Cell}");
        await UntilAsync(() => World.Entities.Any(e => e.Kind == EntityKinds.Player && e.Id != World.OwnId), 60, "the partner arriving in the same instance");
        await KillAsync(trial);
        await UntilAsync(() => Session.Duo.State is { CheckedIn: true }, 20, "the day's check-in by the clear");
        await UntilAsync(() => Session.Inventory.Currency - before >= pay, 20, "the trial's pay");
        Check(Session.Inventory.Currency - before == pay, $"paid {Session.Inventory.Currency - before}, expected {pay}");
        Print($"trial: cleared; checked in with {partner} (affinity {Session.Duo.State!.Affinity}); paid {pay}");
        await UntilAsync(() => World.MapId == outside && _main.LoadedMap == outside && World.Own is not null, 60, "being put outside after the clear");
        Print("trial: outside again");
        await LeaveAsync();
    }

    /// <summary>The partner of the trial run.</summary>
    public async Task TrialPartnerAsync(string asker, GridCell door, string trial, long pay)
    {
        await EnterAsync();
        var outside = World.MapId!;
        await UntilAsync(() => Session.Duo.Ask?.Name == asker, 120, "the ask");
        Session.AnswerDuo(true);
        await UntilAsync(() => Session.Duo.Bonded, 15, "the bond");
        var before = Session.Inventory.Currency;
        await WalkThroughAsync(door, trial);
        await UntilAsync(() => World.MapId == outside && _main.LoadedMap == outside && World.Own is not null, 300, "being put outside after the clear");
        await UntilAsync(() => Session.Duo.State is { CheckedIn: true }, 15, "the check-in");
        Check(Session.Inventory.Currency - before == pay, $"paid {Session.Inventory.Currency - before}, expected {pay}");
        Print($"trial: partner checked in and paid {pay}");
        await SecondsAsync(1);
        await LeaveAsync();
    }

    // ---- shared steps ------------------------------------------------------------------------------------------------------------------------

    private async Task<QueuePanel> OpenQueueAsync()
    {
        var hud = _main.Hud!;
        Press(hud.Chat!.OpenButton);
        await FramesAsync(2);
        Press(hud.Chat.PartyButton);
        await FramesAsync(2);
        Press(hud.Party!.QueueButton);
        await FramesAsync(2);
        var panel = hud.Queue!;
        Check(panel.Open && !hud.Party.Open, "Queue opens the queue panel in the party panel's place");
        await UntilAsync(() => Session.DungeonQueue.Known && Session.DungeonQueue.Role is not null, 20, "the queue from the server");
        await FramesAsync(3);
        return panel;
    }

    /// <summary>Walks onto <paramref name="door"/> (from beside it, if the character stands on it) until the map is <paramref name="map"/>.</summary>
    private async Task WalkThroughAsync(GridCell door, string map)
    {
        var clock = Stopwatch.StartNew();
        while (!(World.MapId == map && _main.LoadedMap == map && World.Own is not null))
        {
            if (clock.Elapsed.TotalSeconds > 60) throw new TimeoutException($"never got through the door at {door}; map {World.MapId}, own {World.Own?.Cell}, flash {Session.Ui.Flash}");
            if (World.Own is { } own && World.MapId != map)
            {
                if (own.Cell.Equals(door))
                {
                    // Standing on the door after a refusal: a warp cell is entered by walking onto it, so one step off first.
                    var map0 = CurrentMap();
                    var beside = new[] { (-1, 0), (0, -1), (1, 0), (0, 1), (-1, -1), (-1, 1) }.Select(d => new GridCell(door.X + d.Item1, door.Y + d.Item2)).First(c => map0.IsWalkable(c.X, c.Y));
                    Session.TapGround(beside, Clocks.View());
                    await SecondsAsync(1.5);
                }
                Session.TapGround(door, Clocks.View());
            }
            await SecondsAsync(2);
        }
    }

    private async Task KillAsync(string map)
    {
        var arrival = Own().Cell;
        var clock = Stopwatch.StartNew();
        var killed = false;
        while (!killed)
        {
            if (clock.Elapsed.TotalSeconds > 240) throw new TimeoutException($"{_monster} was not killed; map {World.MapId}, own {World.Own?.Cell}, flash {Session.Ui.Flash}");
            Check(World.MapId == map, "still inside while the monster lives");
            var monster = World.Entities.FirstOrDefault(e => e.Kind == EntityKinds.Monster && !e.Dead && e.DisplayKey == _monster);
            if (monster is null)
            {
                Session.TapGround(_seen ?? StepToward(_goal ?? new GridCell(CurrentMap().Width / 2, arrival.Y)), Clocks.View());
                await SecondsAsync(1.5);
                continue;
            }
            _seen = monster.Cell;
            Session.TapEntity(monster.Id);
            await SecondsAsync(0.5);
            if (Session.Ui.Target != monster.Id && World.Find(monster.Id) is { Dead: false })
            {
                Session.TapGround(StepToward(monster.Cell), Clocks.View());   // out of the entry room's safe zone first
                await SecondsAsync(1.5);
                continue;
            }
            var fight = Stopwatch.StartNew();
            while (World.Find(monster.Id) is { Dead: false } && !Session.Ui.Dead && fight.Elapsed.TotalSeconds < 6) await FramesAsync(1);
            killed = World.Find(monster.Id) is null or { Dead: true };
            if (Session.Ui.Dead) throw new InvalidOperationException("died in the weak-monster copy");
        }
        Print($"{_monster} is dead after {clock.Elapsed.TotalSeconds:0.0} s");
    }

    private GridCell? _goal;

    /// <summary>Where the monster to kill stands, when the script knows (<c>--e2e-goal x y</c>): the walk there is a tap, the server finds the path.</summary>
    public QueueRuns Toward(GridCell? goal)
    {
        _goal = goal;
        return this;
    }

    private EntityView Own() => World.Own ?? throw new InvalidOperationException("not in the world");

    private Game.Client.Core.Bundle.MapData CurrentMap() =>
        World.MapId is { } id && _main.Bundle!.TryGetMap(id, out var map) && map is not null ? map : throw new InvalidOperationException("no map " + World.MapId);

    private GridCell StepToward(GridCell target)
    {
        var map = CurrentMap();
        var own = Own().Cell;
        if (_goal is { } goal && target.Equals(goal)) return goal;   // a far tap: the server walks the path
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
                throw new TimeoutException($"timed out after {seconds} s waiting for {what}; phase {Session.Connection.Phase}; map {World.MapId} (loaded {_main.LoadedMap}), own {World.Own?.Cell}; queue " +
                                           $"{Session.DungeonQueue.State}; flash {Session.Ui.Flash}");
            await FramesAsync(1);
        }
    }

    /// <summary>What follows <paramref name="flag"/> for a queue run: the other client's name, the dungeon's map id and the pay to expect.</summary>
    public static (string Name, string Dungeon, long Pay)? QueueArgs(string[] args, string flag)
    {
        var at = Array.IndexOf(args, flag);
        if (at < 0 || at + 3 >= args.Length) return null;
        return (args[at + 1], args[at + 2], long.Parse(args[at + 3], CultureInfo.InvariantCulture));
    }

    /// <summary>What follows <paramref name="flag"/> for a trial run: the other client's name, the door's cell, the trial's map id and the pay to expect.</summary>
    public static (string Name, GridCell Door, string Trial, long Pay)? TrialArgs(string[] args, string flag)
    {
        var at = Array.IndexOf(args, flag);
        if (at < 0 || at + 5 >= args.Length) return null;
        return (args[at + 1], new GridCell(int.Parse(args[at + 2], CultureInfo.InvariantCulture), int.Parse(args[at + 3], CultureInfo.InvariantCulture)), args[at + 4],
            long.Parse(args[at + 5], CultureInfo.InvariantCulture));
    }

    /// <summary>The cell after <c>--e2e-goal</c>, if given.</summary>
    public static GridCell? GoalArg(string[] args)
    {
        var at = Array.IndexOf(args, "--e2e-goal");
        return at >= 0 && at + 2 < args.Length ? new GridCell(int.Parse(args[at + 1], CultureInfo.InvariantCulture), int.Parse(args[at + 2], CultureInfo.InvariantCulture)) : null;
    }

    private static void Check(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException("check failed: " + what);
    }

    private static void Print(string line) => GD.Print("[e2e] " + line);
}
