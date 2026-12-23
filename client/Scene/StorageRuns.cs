using System.Diagnostics;
using Game.Client.Core;
using Game.Client.Core.Accounts;
using Game.Client.Core.Net;
using Game.Client.Core.World;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// The scripted personal storage run (T-818), <c>--e2e-storage --e2e-storage-ids &lt;storage npc&gt;</c>, against a server with a database: a new account's first character sells a draught at the
/// storage NPC's shop for coins, talks to it again and opens the storage, puts its first stack and all its coins in through the window, closes it, leaves the world and signs out; then it
/// signs in again, makes a second character, enters, opens the storage there, sees what the first put in (the storage is the account's), is refused in words when it asks for more coins
/// than there are, and takes the stack and the coins out through the window.
/// </summary>
public sealed class StorageRuns
{
    private readonly Main _main;
    private readonly string? _npc;

    /// <summary>Prepares the run; <paramref name="npc"/> is the script's content id of an NPC with a shop and a storage choice.</summary>
    public StorageRuns(Main main, string? npc)
    {
        _main = main;
        _npc = npc;
    }

    private ClientSession Session => _main.Session!;

    private StoragePanel Window => _main.Hud!.Storage!;

    /// <summary>The whole run.</summary>
    public async Task RunAsync()
    {
        if (_npc is null) throw new InvalidOperationException("the storage run needs --e2e-storage-ids <storage npc>");
        var accounts = Session.Accounts;
        var screen = _main.Hud!.Accounts!;
        await FramesAsync(3);
        var tag = Tag();
        var username = "e2e-store-" + tag;
        var password = Guid.NewGuid().ToString("N");   // thrown away with the run
        screen.Username.Text = username;
        screen.Password.Text = password;
        Press(screen.RegisterButton);
        await UntilAsync(() => screen.ReachCharacters() && !accounts.Busy, 15, "the character list after registering");
        await LookRuns.CreateAsync(_main, "Keep" + tag);
        await EnterAsync(0);

        // Coins from the shop, then the storage: the first stack and every coin go in through the window.
        await TalkAsync("wares");
        var stack = Session.Inventory.Entries.First(e => e.Slot is null && e.Quantity > 1);
        Session.ShopSell(stack.Id, 1);
        await UntilAsync(() => Session.Inventory.Currency > 0, 10, "the sale");
        Session.CloseDialogue();
        await SecondsAsync(1);
        var coins = Session.Inventory.Currency;
        await OpenStorageAsync();
        Check(Window.StorageCells.Count == 0 && !Window.LogButton.IsVisibleInTree(), "a new account's storage is empty and has no log: " + Window.Text);
        Check(Window.BagCells.Count > 0, "the bag's side lists what may go in");   // T-1046: both sides show at once (one at a time behind a switch on a small screen)
        var first = Session.Inventory.Entries.First(e => e.Slot is null && _main.Bundle!.Item(e.Item) is not { Tradeable: false });
        var (item, units) = (first.Item, first.Quantity);
        Press(Window.BagCells.First(c => c.Entry == first.Id).Button);
        await FramesAsync(2);
        Check(!Window.MoveInButton.Disabled && Window.MoveOutButton.Disabled && Window.Chosen == units, "an item picked in the bag lights Move to storage alone, the stepper at the whole stack");
        Press(Window.MoveInButton);   // a stack: all of it (the stepper starts at the most)
        await UntilAsync(() => Session.Storage.Storage is { Entries.Count: 1 }, 20, "the stack in the storage");
        Check(Session.Inventory.Entries.All(e => e.Id != Session.Storage.Storage!.Entries[0].Id), "the stack left the bag");
        await FramesAsync(2);
        Window.AmountField.Text = coins.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Press(Window.PutCoinsButton);
        await UntilAsync(() => Session.Storage.Storage is { Currency: > 0 } && Session.Inventory.Currency == 0, 20, "the coins in the storage");
        Print($"storage: the first character put {item} x{units} and {coins} coins in");
        Press(Window.CloseButton);
        await FramesAsync(2);
        Check(!Window.Open && Session.Dialogue.Service is null, "closing the window ends the service");

        // Out of the world and signed out; signed in again, a second character of the account takes it all out.
        Session.Logout(Clocks.Wall());
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.LoginScreen, 10, "bye logout");
        await UntilAsync(() => screen.ReachCharacters() && !accounts.Busy, 10, "the character list");
        Press(screen.WorldButtons.ChangeServer);   // T-820: signing out is on the server select
        await UntilAsync(() => accounts.Screen == AccountScreen.Worlds && !accounts.Busy, 10, "the server select");
        Press(screen.SignOutButton);
        await UntilAsync(() => accounts.Screen == AccountScreen.SignIn && !accounts.Busy, 10, "the sign-in screen");
        screen.Username.Text = username;
        screen.Password.Text = password;
        Press(screen.SignInButton);
        await UntilAsync(() => screen.ReachCharacters() && !accounts.Busy, 15, "the character list after signing in");
        await LookRuns.CreateAsync(_main, "Fetch" + tag);
        await EnterAsync(1);
        Check(Session.Inventory.Currency == 0, "the second character starts without coins");
        await OpenStorageAsync();
        await FramesAsync(2);
        var stored = Session.Storage.Storage!;
        Check(stored.Entries.Count == 1 && stored.Entries[0].Item == item && stored.Entries[0].Quantity == units && stored.Currency == coins,
            "the second character sees what the first put in: " + Window.Text);

        Window.AmountField.Text = (coins + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        Press(Window.TakeCoinsButton);
        await UntilAsync(() => Window.Notice == UiText.StorageRefused(StorageReasons.ItemGone), 15, "the refusal in words");
        Print("storage: asking for one coin more than there is was refused: " + Window.Notice);

        var entry = stored.Entries[0].Id;
        Press(Window.StorageCells[0].Button);
        await FramesAsync(2);
        Check(Window.MoveInButton.Disabled && !Window.MoveOutButton.Disabled, "an item picked in the storage lights Move to bag alone");
        Check(Window.Notice == UiText.StorageRefused(StorageReasons.ItemGone), "the refusal stays beside the buttons until the next move");
        Press(Window.MoveOutButton);
        await UntilAsync(() => Session.Storage.Storage is { Entries.Count: 0 } && Session.Inventory.Entries.Any(e => e.Id == entry && e.Quantity == units), 20, "the stack in the bag");
        Window.AmountField.Text = coins.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Press(Window.TakeCoinsButton);
        await UntilAsync(() => Session.Storage.Storage is { Currency: 0 } && Session.Inventory.Currency == coins, 20, "the coins in the bag");
        Check(Window.Notice.Length == 0, "the landed move cleared the refusal");
        Print($"storage: the second character took {item} x{units} (entry {entry}, the same id) and {coins} coins out");
        Press(Window.CloseButton);
        await FramesAsync(2);
        Session.Logout(Clocks.Wall());
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.LoginScreen, 10, "bye logout");
    }

    /// <summary>Talks to the storage NPC (in view at the map's start) and picks the choice whose words contain <paramref name="words"/>.</summary>
    private async Task TalkAsync(string words)
    {
        EntityView? npc = null;
        await UntilAsync(() => (npc = Session.World.Entities.FirstOrDefault(e => e.Kind == EntityKinds.Npc && e.DisplayKey == _npc)) is not null, 20, "the storage NPC");
        Session.TapNpc(npc!.Id);
        await UntilAsync(() => Session.Dialogue.Open && Session.Dialogue.Choices.Any(c => c.Text.Contains(words, StringComparison.OrdinalIgnoreCase)), 20, "its greeting");
        Session.ChooseDialogue(Session.Dialogue.Choices.First(c => c.Text.Contains(words, StringComparison.OrdinalIgnoreCase)).Index);
        await SecondsAsync(1);
    }

    private async Task OpenStorageAsync()
    {
        await TalkAsync("storage");
        await UntilAsync(() => Window.Open && Session.Storage.Storage is not null, 15, "the storage window");
        await FramesAsync(2);
    }

    private async Task EnterAsync(int row)
    {
        var screen = _main.Hud!.Accounts!;
        await UntilAsync(() => screen.Rows.Count > row && screen.Rows[row].Play.IsVisibleInTree(), 10, "the character in the list");
        Press(screen.Rows[row].Play);
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.Online && Session.World.Own is not null && _main.LoadedMap == Session.World.MapId, 20, "entering the world");
        await FramesAsync(3);
    }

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
                throw new TimeoutException($"timed out after {seconds} s waiting for {what}; phase {Session.Connection.Phase}; flash: {Session.Ui.Flash}; window: {Window.Text} {Window.Notice}");
            await FramesAsync(1);
        }
    }

    private static void Check(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException("check failed: " + what);
    }

    private static void Print(string line) => GD.Print("[e2e] " + line);
}
