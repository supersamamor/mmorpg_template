using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Game.Client.Core;
using Game.Client.Core.Accounts;
using Game.Client.Core.Net;
using Game.Shared.Protocol;
using Game.Shared.Random;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// T-820's run, against two worlds (two server processes) on one database: sign in, pick world A on the server select, create a character, play it there, go back, pick world B, see no
/// characters there, create one with the same name; back on A, play; another device of the same account plays B's character, and A's game ends with <c>bye replaced</c>, said in
/// words, leading back to the server select; then B is played from here, a dropped socket resumes on B, and the select remembers B. Every step goes through the screens.
/// </summary>
public sealed class WorldRuns
{
    private readonly Main _main;
    private readonly string _alpha;
    private readonly string _beta;
    private readonly Func<string, Task> _shot;

    /// <summary>Prepares the run; the worlds are the script's <c>--world-id</c>s, A being the one at the configured address; <paramref name="shot"/> saves a picture.</summary>
    public WorldRuns(Main main, string alpha, string beta, Func<string, Task> shot)
    {
        _main = main;
        _alpha = alpha;
        _beta = beta;
        _shot = shot;
    }

    private ClientSession Session => _main.Session!;

    private AccountPanel Screen => _main.Hud!.Accounts!;

    /// <summary>With <c>--e2e-worlds</c>, the two world ids named after <c>--e2e-world-ids</c>; otherwise null.</summary>
    public static (string Alpha, string Beta)? Args(string[] args)
    {
        if (Array.IndexOf(args, "--e2e-worlds") < 0) return null;
        var at = Array.IndexOf(args, "--e2e-world-ids");
        if (at < 0 || at + 2 >= args.Length) throw new InvalidOperationException("the worlds run needs --e2e-world-ids <world A> <world B>");
        return (args[at + 1], args[at + 2]);
    }

    /// <summary>The whole run.</summary>
    public async Task RunAsync()
    {
        var accounts = Session.Accounts;
        var screen = Screen;
        await FramesAsync(3);
        var tag = Tag();
        var username = "e2e-worlds-" + tag;
        var password = Guid.NewGuid().ToString("N");   // thrown away with the run
        var name = "Twin" + tag;
        screen.Username.Text = username;
        screen.Password.Text = password;
        Press(screen.RegisterButton);
        await UntilAsync(() => accounts.Screen == AccountScreen.Worlds && !accounts.Busy, 15, "the server select after registering");
        await FramesAsync(3);
        var alpha = Row(_alpha);
        var beta = Row(_beta);
        Check(alpha.Text.Contains(UiText.WorldStatus("normal")) && alpha.Text.Contains("0 characters") && beta.Text.Contains("0 characters"), $"both worlds are open with no characters: \"{alpha.Text}\", \"{beta.Text}\"");
        Check(accounts.Chosen == _alpha, "with nothing stored, the world signed in on is chosen, was " + accounts.Chosen);
        Print($"worlds: the server select lists {screen.WorldRows.Count} worlds; {_alpha}: \"{Flat(alpha.Text)}\", {_beta}: \"{Flat(beta.Text)}\"");
        await MeasureAsync();

        // World A: a character, played there.
        Press(screen.WorldButtons.Enter);
        await UntilAsync(() => accounts.Screen == AccountScreen.Characters && !accounts.Busy, 10, "world A's character list");
        Check(accounts.World?.Id == _alpha && accounts.Characters.Count == 0, "world A has no characters yet");
        Check(screen.Text.Contains(UiText.CharactersOn(accounts.World!.Name)), "the list names its world: \"" + screen.Text + "\"");
        await LookRuns.CreateAsync(_main, name);
        var onAlpha = accounts.Characters.Single();
        await PlayAsync(0, _alpha);
        Session.Logout(Clocks.Wall());
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.LoginScreen && accounts.Screen == AccountScreen.Characters && !accounts.Busy, 10, "back at world A's character list");

        // World B: no characters there; the same name is free.
        Press(screen.WorldButtons.ChangeServer);
        await UntilAsync(() => accounts.Screen == AccountScreen.Worlds && !accounts.Busy, 10, "the server select");
        await FramesAsync(3);
        Check(Row(_alpha).Text.Contains("1 character") && accounts.Chosen == _alpha, "world A has its character and is chosen as the last one played");
        Press(Row(_beta).Choose);
        await FramesAsync(2);
        Check(accounts.Chosen == _beta && Row(_beta).Choose.Text == UiText.ChosenWorld, "world B is chosen");
        Press(screen.WorldButtons.Enter);
        await UntilAsync(() => accounts.Screen == AccountScreen.Characters && !accounts.Busy, 10, "world B's character list");
        Check(accounts.World?.Id == _beta && accounts.Characters.Count == 0, "world B shows none of world A's characters");
        await LookRuns.CreateAsync(_main, name);
        var onBeta = accounts.Characters.Single();
        Check(onBeta.Name == onAlpha.Name && onBeta.Id != onAlpha.Id, "a character of the same name is made on world B");
        Print($"worlds: \"{name}\" exists on both worlds as two characters");
        await ShotAsync("-beta");

        // Back to A and play; another device plays B's character, so A's game ends (one character in play across worlds).
        Press(screen.WorldButtons.ChangeServer);
        await UntilAsync(() => accounts.Screen == AccountScreen.Worlds && !accounts.Busy, 10, "the server select");
        Press(Row(_alpha).Choose);
        Press(screen.WorldButtons.Enter);
        await UntilAsync(() => accounts.Screen == AccountScreen.Characters && accounts.World?.Id == _alpha && !accounts.Busy, 10, "world A's character list");
        await PlayAsync(0, _alpha);
        var other = new ClientSession(_main.Config, _main.Bundle!, new GodotSocket(_main.Config.SocketPollMs), new Pcg32Random((ulong)System.Random.Shared.NextInt64()),
            new GodotAccountTransport(_main, 10));
        try
        {
            other.Accounts.SignIn(username, password);
            await OtherAsync(other, () => other.Accounts.Screen == AccountScreen.Worlds && !other.Accounts.Busy, "the other device's server select");
            other.Accounts.Choose(_beta);
            other.Accounts.EnterWorld();
            await OtherAsync(other, () => other.Accounts.Screen == AccountScreen.Characters && !other.Accounts.Busy, "the other device's list on world B");
            other.Play(other.Accounts.Characters.Single().Id, Clocks.Wall());
            await OtherAsync(other, () => other.Connection.Phase == ConnectionPhase.Online && other.World.Own is not null, "the other device playing on world B");
            Check(other.PlayUrl == other.Accounts.World!.Address, "the other device plays at world B's address");
            Print($"worlds: another device plays \"{name}\" on {_beta} at {other.PlayUrl}");
            await OtherAsync(other, () => Session.Connection.Phase == ConnectionPhase.Stopped, "world A's game to end", 20);
            Check(Session.Connection.Notice == ConnectionNotice.Replaced, "world A's game ended with bye replaced, was " + Session.Connection.Notice);
            var hud = _main.Hud!;
            await OtherAsync(other, () => hud.PanelText.Contains(UiText.Notice(ConnectionNotice.Replaced)), "the words for it");
            Print("worlds: world A's game ended: \"" + hud.PanelText + "\"");
            await ShotAsync("-replaced");
            hud.PressPanelButton();
            await OtherAsync(other, () => accounts.Screen == AccountScreen.Worlds && !accounts.Busy && Session.Connection.Phase == ConnectionPhase.LoginScreen, "the server select after it");
            await FramesAsync(3);
            Check(screen.Text.Contains(UiText.Notice(ConnectionNotice.Replaced)), "the server select still says why: \"" + screen.Text + "\"");
            other.Logout(Clocks.Wall());
            await OtherAsync(other, () => other.Connection.Phase == ConnectionPhase.LoginScreen, "the other device leaving");
        }
        finally
        {
            other.Accounts.SignOut();
        }

        // World B from here: played at its own address, and a resume goes back to it.
        Check(accounts.Chosen == _alpha, "the last world played here is still A");
        Press(Row(_beta).Choose);
        Press(screen.WorldButtons.Enter);
        await UntilAsync(() => accounts.Screen == AccountScreen.Characters && accounts.World?.Id == _beta && !accounts.Busy, 10, "world B's character list");
        await PlayAsync(0, _beta);
        _main.Socket!.Kill();
        await UntilAsync(() => Session.Connection.Phase != ConnectionPhase.Online, 10, "noticing the dropped socket");
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.Online && Session.World.Own is not null, 20, "the resume");
        Check(Session.PlayUrl == accounts.World!.Address, "the resume went to world B again");
        Print("worlds: resumed on " + _beta + " after a dropped socket");
        Session.Logout(Clocks.Wall());
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.LoginScreen && accounts.Screen == AccountScreen.Characters && !accounts.Busy, 10, "back at world B's character list");
        Press(screen.WorldButtons.ChangeServer);
        await UntilAsync(() => accounts.Screen == AccountScreen.Worlds && !accounts.Busy, 10, "the server select");
        Check(accounts.Chosen == _beta, "the select now chooses world B, the last one played");
        Press(screen.SignOutButton);
        await UntilAsync(() => accounts.Screen == AccountScreen.SignIn && !accounts.Busy, 10, "signing out");
        screen.Username.Text = username;
        screen.Password.Text = password;
        Press(screen.SignInButton);
        await UntilAsync(() => accounts.Screen == AccountScreen.Worlds && !accounts.Busy, 15, "the server select after signing in again");
        Check(accounts.Chosen == _beta, "after signing in again the device still chooses world B");
        Print("worlds: the device remembers world B for this account");
    }

    /// <summary>Plays the character in <paramref name="row"/> and checks the game socket went to the world's own address.</summary>
    private async Task PlayAsync(int row, string world)
    {
        var accounts = Session.Accounts;
        await UntilAsync(() => Screen.Rows.Count > row && Screen.Rows[row].Play.IsVisibleInTree(), 10, "the character in the list");
        Press(Screen.Rows[row].Play);
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.Online && Session.World.Own is not null && _main.LoadedMap == Session.World.MapId, 20, "entering world " + world);
        Check(accounts.World?.Id == world && accounts.World.Address is { Length: > 0 } && Session.PlayUrl == accounts.World.Address, $"the game socket went to world {world}'s address, was {Session.PlayUrl}");
        Print($"worlds: playing on {world} at {Session.PlayUrl} as entity {Session.World.OwnId}");
        await FramesAsync(3);
    }

    /// <summary>ARCHITECTURE §9: whole frames with the server select open, nothing arriving, allocate nothing.</summary>
    private async Task MeasureAsync()
    {
        await FramesAsync(30);   // warm up
        var (bytesBefore, framesBefore, _, _) = _main.Allocations;
        _main.CountAllocations = true;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < 3) await FramesAsync(1);
        _main.CountAllocations = false;
        var (bytesAfter, framesAfter, _, _) = _main.Allocations;
        var (bytes, frames) = (bytesAfter - bytesBefore, framesAfter - framesBefore);
        Print($"worlds: {frames} frames with the server select open allocated {bytes} bytes");
        Check(frames > 0 && bytes == 0, $"a frame with the server select open allocates nothing ({bytes} bytes in {frames} frames)");
    }

    private (string Id, string Text, Button Choose) Row(string id)
    {
        foreach (var row in Screen.WorldRows)
            if (row.Id == id) return row;
        throw new InvalidOperationException("the server select does not list world " + id + "; it lists " + string.Join(", ", Screen.WorldRows.Select(r => r.Id)));
    }

    /// <summary>Waits while a second session (another device of the account, in this process) runs alongside.</summary>
    private async Task OtherAsync(ClientSession other, Func<bool> condition, string what, double seconds = 15) =>
        await UntilAsync(() =>
        {
            other.Update(Clocks.Wall(), Clocks.View());
            return condition();
        }, seconds, what);

    private Task ShotAsync(string suffix) => _shot(suffix);

    private static string Flat(string text) => text.Replace("\n", " / ");

    private static string Tag() => new(System.Security.Cryptography.RandomNumberGenerator.GetItems<char>("abcdefghijklmnopqrstuvwxyz", 10));

    private static void Press(Button button)
    {
        Check(button.IsVisibleInTree() && !button.Disabled, $"the button \"{button.Text}\" can be pressed");
        button.EmitSignal(BaseButton.SignalName.Pressed);
    }

    private async Task FramesAsync(int count)
    {
        for (var i = 0; i < count; i++) await _main.ToSignal(_main.GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task UntilAsync(Func<bool> condition, double seconds, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed.TotalSeconds > seconds)
                throw new TimeoutException($"timed out after {seconds} s waiting for {what}; phase {Session.Connection.Phase}, notice {Session.Connection.Notice}; screen: {Screen.Text}");
            await FramesAsync(1);
        }
    }

    private static void Check(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException("check failed: " + what);
    }

    private static void Print(string line) => GD.Print("[e2e] " + line);
}
