using System.Diagnostics;
using Game.Client.Core;
using Game.Client.Core.Audio;
using Game.Shared.Vocabulary;
using Game.Client.Core.Net;
using Game.Client.Core.Ui;
using Game.Client.Core.Ui.Kit;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// The scripted run for the UI shell (T-211), against a real local server: every screen shape and UI scale lays out without anything cut off or smaller than a
/// finger, touch and mouse gestures reach the right place (UI taps never reach the world; a long-press shows the info panel and does not tap; a pinch zooms and
/// does not tap), the hotbar gives feedback and sends nothing, the size button stores its choice, and what the UI costs (§9). Started by
/// <c>run-e2e.ps1 -Run ui</c>.
/// </summary>
public sealed class UiRuns
{
    private const string LongName = "Extraordinarily Long Monster Name";

    private bool _chatSizesShown;

    private readonly Main _main;
    private readonly string? _screenshot;
    private readonly string[] _views;
    private readonly bool _shots;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    /// <summary>
    /// Prepares the run. <paramref name="views"/> (T-1046) names the parts to run, separated by commas: a part runs when its name contains one of them, and all
    /// run when it is empty. <paramref name="shots"/>: lay the named sample states out at the window's own size and save a picture of each, and nothing else.
    /// </summary>
    public UiRuns(Main main, string? screenshot, string? views = null, bool shots = false)
    {
        _main = main;
        _screenshot = screenshot;
        _views = (views ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _shots = shots;
    }

    /// <summary>True when the part named <paramref name="name"/> runs: no filter was given, or one of its words is in the name.</summary>
    private bool Wanted(string name)
    {
        if (_views.Length == 0) return true;
        foreach (var view in _views)
            if (name.Contains(view, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private ClientSession Session => _main.Session!;

    private Hud Hud => _main.Hud!;

    private ClientConfig Config => _main.Config;

    /// <summary>Runs the whole script; throws on the first difference.</summary>
    public async Task RunAsync()
    {
        Print($"ui: platform {ScreenProbe.Platform}, window {_main.GetWindow().Size.X}x{_main.GetWindow().Size.Y}, canvas {Hud.Metrics.CanvasWidth:0}x{Hud.Metrics.CanvasHeight:0}, {Hud.Metrics.UnitsPerDp:0.00} units per dp, scale {Hud.Scale}, safe {Describe(Hud.Metrics.Safe)}, debug notch {(Config.DebugNotch ? "on" : "off")}");
        var originalScale = Hud.Scale;

        await LoginAsync();
        if (_shots)
        {
            await ShotsAsync();
            return;
        }
        if (_views.Length > 0) Print("ui: only the parts named " + string.Join(", ", _views) + " (the acceptance run is the one with no filter)");
        await LayoutMatrixAsync("playing");
        Hud.SampleAnnouncement = true;   // T-806: the longest announcement, where it shows while there is one
        await LayoutMatrixAsync("announcement shown");
        Hud.SampleAnnouncement = false;
        Hud.SampleChatLines = true;   // T-901: the last chat lines on their band
        await LayoutMatrixAsync("chat lines shown");
        Hud.SampleChatLines = false;
        // T-1046: the HUD's own states: quiet, busy (a boss, a party of five, a risk mode, every slot state), the Menu sheet and the status sheet open.
        foreach (var (state, name) in new[] { (HudSampleState.Quiet, "hud quiet"), (HudSampleState.Busy, "hud busy"), (HudSampleState.Menu, "hud menu open"), (HudSampleState.StatusSheet, "hud status sheet open") })
        {
            _hudState = state;
            await LayoutMatrixAsync(name);
        }
        _hudState = HudSampleState.None;
        if (Wanted("hud menu open")) await MenuAsync();
        await PanelsLayoutAsync();
        Hud.SetScale(originalScale, false);
        Hud.ForceRefresh();
        await FramesAsync(3);

        if (Wanted("input")) await PinchAndWheelAsync();
        if (Wanted("input")) await UiTouchesAsync();
        if (Wanted("input")) await LongPressAsync();
        if (Wanted("hotbar")) await HotbarAsync();
        if (Wanted("scale button")) await ScaleButtonAsync(originalScale);
        if (Wanted("sound panel")) await SoundPanelAsync();
        if (Wanted("bag open")) await BagPanelAsync();
        if (Wanted("shop open") || Wanted("full map")) await ShopPanelAsync();
        if (Wanted("input")) await TapAsync();
        if (Wanted("measure")) await MeasureAsync();
        if (Wanted("minimap")) await MinimapAsync();
        if (Wanted("screenshot")) await ShotAsync();
        if (Wanted("kit gallery")) await KitGalleryAsync();

        Session.Logout(Clocks.Wall());
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.LoginScreen, 10, "bye logout");
        await FramesAsync(3);
        Check(Hud.Accounts!.Open && Hud.Accounts.SignInButton.IsVisibleInTree(), "the sign-in screen shows");
        if (Wanted("account screens")) await AccountScreensAsync();
        Hud.ShowRefusal(UiText.CleartextRefused);
        await LayoutMatrixAsync("longest refusal text");
        Hud.SetScale(originalScale, false);
        Print($"ui: the client's part took {_clock.Elapsed.TotalSeconds:0} s" + (_views.Length > 0 ? " with a filter" : string.Empty));
    }

    private HudSampleState _hudState;

    /// <summary>T-1046: more states of the view a layout matrix checks, each shown and checked on every screen and scale after the view's own.</summary>
    private (string Name, Action Show)[]? _subStates;

    private static string SkillStateName(SkillSampleState state) => state switch
    {
        SkillSampleState.Armed => "a skill selected, Put on bar waiting",
        SkillSampleState.Locked => "a locked skill",
        SkillSampleState.NoPoints => "no points left",
        SkillSampleState.Passive => "a passive skill",
        _ => "a skill at its highest level",
    };

    private static string BagStateName(BagSampleState state) => state switch
    {
        BagSampleState.Gear => "gear picked",
        BagSampleState.Supply => "a supply picked",
        BagSampleState.Worn => "a worn slot picked",
        BagSampleState.NoTrade => "cannot be traded",
        BagSampleState.Empty => "an empty bag",
        BagSampleState.FullHeavy => "full and heavy",
        BagSampleState.WornPage => "the Worn page",
        BagSampleState.Offer => "the refine offer",
        BagSampleState.CardTargets => "a card's targets",
        _ => "Drop asking",
    };

    private static string StorageStateName(StorageSampleState state) => state switch
    {
        StorageSampleState.Moving => "moving a stack in",
        StorageSampleState.Empty => "an empty storage",
        StorageSampleState.Refused => "a refused move",
        StorageSampleState.Greyed => "a rank that may not move",
        _ => "the log",
    };

    private static string ShopStateName(ShopSampleState state) => state switch
    {
        ShopSampleState.Buy => "Buy with the longest names",
        ShopSampleState.SellFull => "Sell with a full bag",
        ShopSampleState.SellEmpty => "Sell with nothing to sell",
        ShopSampleState.CannotAfford => "refused: cannot afford",
        ShopSampleState.BagFull => "refused: bag full",
        _ => "refused: too heavy",
    };

    // ---- pictures (T-1046) ----

    /// <summary>
    /// The sample states a picture can be taken of, by name. To add one: a method that shows the state, and a line here. <c>Show</c> lays the state out on the
    /// real window; <c>Clear</c> takes it away again.
    /// </summary>
    private (string Name, Func<Task> Show, Action Clear)[] ShotStates() =>
    [
        ("hud-quiet", () => ShotHudAsync(HudSampleState.Quiet), Hud.ForceRefresh),
        ("hud-boss", () => ShotHudAsync(HudSampleState.Busy), Hud.ForceRefresh),
        ("hud-menu", () => ShotHudAsync(HudSampleState.Menu), Hud.ForceRefresh),
        ("hud-statuses", () => ShotHudAsync(HudSampleState.StatusSheet), Hud.ForceRefresh),
        ("hud-worst", () => ShotHudAsync(HudSampleState.Worst), Hud.ForceRefresh),
        // T-1082: each page of the skill arc (a boss fight, every slot state) and the mirrored HUD.
        ("skillbar-page1", () => ShotPageAsync(0, false), ClearPageShot),
        ("skillbar-page2", () => ShotPageAsync(1, false), ClearPageShot),
        ("skillbar-page3", () => ShotPageAsync(2, false), ClearPageShot),
        ("skillbar-mirrored", () => ShotPageAsync(1, true), ClearPageShot),
        ("skills", () => ShotSkillsAsync(SkillSampleState.Armed), () => Hud.Skills!.ClearSamples()),
        ("shop-buy", () => ShotShopAsync(ShopSampleState.Buy), () => Hud.Shop!.ClearSamples()),
        ("shop-sell", () => ShotShopAsync(ShopSampleState.SellFull), () => Hud.Shop!.ClearSamples()),
        ("bag", () => ShotBagAsync(BagSampleState.Gear), () => Hud.Bag!.ClearSamples()),
        ("bag-worn", () => ShotBagAsync(BagSampleState.WornPage), () => Hud.Bag!.ClearSamples()),
        ("bag-full", () => ShotBagAsync(BagSampleState.FullHeavy), () => Hud.Bag!.ClearSamples()),
        ("storage", () => ShotStorageAsync(StorageSampleState.Moving), () => Hud.Storage!.ClearSamples()),
        ("storage-empty", () => ShotStorageAsync(StorageSampleState.Empty), () => Hud.Storage!.ClearSamples()),
        ("quests-untouched", ShotQuestsAsync, () => Hud.Quests!.ClearSamples()),
        ("support", ShotSupportAsync, () => Hud.Support!.ClearSamples()),   // T-1097: the support sheet with a run going
    ];

    private async Task ShotSupportAsync()
    {
        Hud.Support!.ShowSamples(LongName);
        await FramesAsync(6);
    }

    private async Task ShotBagAsync(BagSampleState state)
    {
        Hud.Bag!.ShowSample(state, UiText.KitSample.ItemName);
        await FramesAsync(6);
    }

    private async Task ShotStorageAsync(StorageSampleState state)
    {
        Hud.Storage!.ShowSample(state, UiText.KitSample.ItemName);
        await FramesAsync(6);
    }

    /// <summary>A panel that was not redesigned (the quest log, filled with its sample), as it looks with the shared theme.</summary>
    private async Task ShotQuestsAsync()
    {
        Hud.Quests!.ShowSamples(LongName);
        await FramesAsync(6);
    }

    private async Task ShotShopAsync(ShopSampleState state)
    {
        Hud.Shop!.ShowSample(state, UiText.KitSample.ItemName);
        await FramesAsync(6);
    }

    private async Task ShotSkillsAsync(SkillSampleState state)
    {
        Hud.Skills!.ShowStateSample(state, UiText.KitSample.SkillName);
        await FramesAsync(6);
    }

    private bool? _stickRightBefore;

    /// <summary>T-1082: the HUD in a boss fight on page <paramref name="page"/> of the skill bar, mirrored (the stick on the right) when asked.</summary>
    private async Task ShotPageAsync(int page, bool mirrored)
    {
        if (page >= Session.Hotbar.PageCount) Print($"shots: the bar has {Session.Hotbar.PageCount} pages: page {page + 1} shows the last");
        Session.Hotbar.ShowPage(Math.Min(page, Session.Hotbar.PageCount - 1));
        _stickRightBefore ??= Hud.StickRight;
        if (Hud.StickRight != mirrored) Hud.SetStickRight(mirrored);   // the scripted runs keep their preferences in their own file
        await FramesAsync(2);
        Hud.ShowHudSample(HudSampleState.Busy, LongName);
        await FramesAsync(6);
        Print($"shots: skill page {Session.Hotbar.Page + 1} of {Session.Hotbar.PageCount}, mirrored {Hud.StickRight}: the page button at {Hud.PageButton.GetGlobalRect()} reads \"{Hud.PageWords}\" ({Hud.PageButton.TooltipText})");
    }

    private void ClearPageShot()
    {
        Session.Hotbar.ShowPage(0);
        if (_stickRightBefore is { } right && Hud.StickRight != right) Hud.SetStickRight(right);
        Hud.ForceRefresh();
    }

    private async Task ShotHudAsync(HudSampleState state)
    {
        Hud.ShowHudSample(state, LongName);
        await FramesAsync(6);
    }

    /// <summary>
    /// <c>run-e2e.ps1 -Run shots -Windowed -Screenshot path</c>: every named sample state (all of them with no <c>-UiViews</c>) at the window's size and the
    /// configured UI scale, one PNG each. In the path, <c>{0}</c> stands for the state's name; without it the name goes before the extension. No layout matrix.
    /// </summary>
    private async Task ShotsAsync()
    {
        Check(_screenshot is not null, "shots needs -Screenshot <path>");
        if (DisplayServer.GetName() == "headless")
        {
            Print("shots: headless draws nothing: run it with -Windowed");
            return;
        }
        OS.LowProcessorUsageMode = false;
        await SecondsAsync(1.5);   // the map and the own character's still are in
        var taken = 0;
        foreach (var (name, show, clear) in ShotStates())
        {
            if (!Wanted(name)) continue;
            await show();
            var problems = Hud.FindProblems();
            var draws = await DrawCallsAsync(0.4);
            Hud.SetVisible(false);
            await FramesAsync(2);
            var without = await DrawCallsAsync(0.3);
            Hud.SetVisible(true);
            await FramesAsync(2);
            var path = _screenshot!.Contains("{0}", StringComparison.Ordinal) ? _screenshot.Replace("{0}", name, StringComparison.Ordinal)
                : System.IO.Path.ChangeExtension(_screenshot, null) + "-" + name + System.IO.Path.GetExtension(_screenshot);
            await SaveAsync(path, name);
            Print($"shots: {name}: {problems.Count} layout problems; draw calls {draws:0.0} with the UI, {without:0.0} without, the UI adds {draws - without:0.0}; {Hud.NodeCount} UI nodes");
            foreach (var line in problems.Take(6)) Print("shots: PROBLEM " + line);
            clear();
            await FramesAsync(3);
            if (!name.StartsWith("hud", StringComparison.Ordinal))
            {
                // T-1046: what the panel itself costs: the frame with it open against the same frame with it closed.
                var closed = await DrawCallsAsync(0.3);
                Print($"shots: {name}: the open panel adds {draws - closed:0.0} draw calls to the HUD's {closed - without:0.0}");
            }
            taken++;
        }
        OS.LowProcessorUsageMode = true;
        Check(taken > 0, "no sample state is named " + string.Join(", ", _views) + "; there are: " + string.Join(", ", ShotStates().Select(s => s.Name)));
        Print($"shots: {taken} pictures at {_main.GetWindow().Size.X}x{_main.GetWindow().Size.Y}, UI scale {Hud.Scale}");
    }

    /// <summary>
    /// The Menu sheet (T-1046): the Menu button opens it and a touch on it never reaches the world; a tile opens its panel and closes the sheet, and a second
    /// press of the same tile closes the panel; Options holds the UI size and the corner map's switch; Log out asks once more, and the safe answer sends nothing.
    /// </summary>
    private async Task MenuAsync()
    {
        Hud.ForceRefresh();
        await FramesAsync(3);
        var menu = Hud.Menu;
        Hud.MenuButton.EmitSignal(BaseButton.SignalName.Pressed);
        await FramesAsync(2);
        Check(menu.Open && Hud.Blocks(menu.Tile(MenuTile.Bag).GetGlobalRect().GetCenter()), "the Menu button opens the sheet, and a touch on a tile never reaches the world");
        Check(Hud.Blocks(new Vector2((float)Hud.Metrics.Safe.X + 4, (float)(Hud.Metrics.Safe.Y + Hud.Metrics.Safe.Height / 2))), "nor does a touch on the veil beside it");
        var reached = new List<string>();
        foreach (var (tile, open) in new (MenuTile, Func<bool>)[]
                 {
                     (MenuTile.Bag, () => Hud.Bag!.Open), (MenuTile.Skills, () => Hud.Skills!.Open), (MenuTile.Quests, () => Hud.Quests!.Open), (MenuTile.Party, () => Hud.Party!.Open),
                     (MenuTile.Duo, () => Hud.Duo!.Open), (MenuTile.Guild, () => Hud.Guild!.Open), (MenuTile.Map, () => Hud.Minimap!.Open), (MenuTile.Options, () => Hud.SoundPanelShown),
                     (MenuTile.Stats, () => Hud.Stats!.Open), (MenuTile.Outfits, () => Hud.Wardrobe!.Open), (MenuTile.Queue, () => Hud.Queue!.Open), (MenuTile.Overtime, () => Hud.Risk!.Open),
                     (MenuTile.War, () => Hud.War!.Open), (MenuTile.Chat, () => Hud.Chat!.Open),
                 })
        {
            if (!menu.Open) Hud.SetMenu(true);
            await FramesAsync(1);
            Check(!open(), $"{tile} is closed before its tile is pressed");
            menu.Tile(tile).EmitSignal(BaseButton.SignalName.Pressed);
            await FramesAsync(3);
            Check(open() && !menu.Open, $"the {tile} tile opens its panel and closes the sheet");
            menu.Tile(tile).EmitSignal(BaseButton.SignalName.Pressed);
            await FramesAsync(3);
            Check(!open(), $"a second press of the {tile} tile closes the panel again");
            reached.Add(MenuTiles.Word(tile));
        }
        Check(reached.Count == MenuTiles.All.Count, "every tile was tried");
        Hud.SetMenu(true);
        await FramesAsync(1);
        menu.LogoutButton.EmitSignal(BaseButton.SignalName.Pressed);
        await FramesAsync(2);
        Check(Hud.LogoutConfirm.Open && !menu.Open && Session.Connection.Phase == ConnectionPhase.Online, "Log out asks once more and sends nothing yet");
        Check(Hud.FindProblems().Count == 0, "the question fits: " + string.Join("; ", Hud.FindProblems().Take(3)));
        Hud.LogoutConfirm.Buttons.Safe.EmitSignal(BaseButton.SignalName.Pressed);
        await FramesAsync(2);
        Check(!Hud.LogoutConfirm.Open && Session.Connection.Phase == ConnectionPhase.Online, "the safe answer keeps the character in the world");
        Print($"menu: {reached.Count} tiles, each opened and closed its panel ({string.Join(", ", reached)}); footer \"{menu.Footer}\"; Log out asked once more and Stay sent nothing");
    }

    /// <summary>
    /// The stats panel and the quest log (T-406), each filled with its longest words at every screen shape and scale; the long quest tracker is part of every
    /// matrix (<see cref="Scene.Hud.ShowSamples"/>), where <see cref="Scene.Hud.FindProblems"/> also checks that it overlaps nothing.
    /// </summary>
    private async Task PanelsLayoutAsync()
    {
        var scaleBefore = Hud.Scale;
        var stats = Hud.Stats!;
        stats.ShowSamples();
        await FramesAsync(3);
        await LayoutMatrixAsync("stats panel open");
        stats.ClearSamples();
        var quests = Hud.Quests!;
        quests.ShowSamples(LongName);
        await FramesAsync(3);
        await LayoutMatrixAsync("quest log open");
        quests.ShowChecklistSamples(LongName);   // T-1016: the log's second page, the daily checklist, with its longest names and numbers
        await FramesAsync(3);
        await LayoutMatrixAsync("daily checklist open");
        quests.ClearSamples();
        // T-901: the chat panel with its longest lines and the line actions, with the on-screen keyboard up (a landscape phone keyboard takes about half the height or more;
        // 0.6 is the worst case planned for), and without it.
        var chat = Hud.Chat!;
        chat.ShowSamples(LongName);
        chat.SimulatedKeyboard = 0.6f;
        await FramesAsync(3);
        await LayoutMatrixAsync("chat open, keyboard up");
        chat.SimulatedKeyboard = null;
        await LayoutMatrixAsync("chat open");
        Check(Hud.Blocks(chat.SendButton.GetGlobalRect().GetCenter()), "a touch on the chat panel never reaches the world");
        chat.ClearSamples();
        // T-902: the party panel with a full party of the longest names and the leader's buttons on every row, the invite prompt over it, and four marks at the screen's edges.
        var party = Hud.Party!;
        party.ShowSamples();
        await FramesAsync(3);
        await LayoutMatrixAsync("party panel, invite prompt and marks");
        Check(Hud.Blocks(party.LeaveButton.GetGlobalRect().GetCenter()), "a touch on the party panel never reaches the world");
        Check(Hud.Blocks(party.AcceptButton.GetGlobalRect().GetCenter()), "a touch on the invite prompt never reaches the world");
        party.ClearSamples();
        // T-1097: the support sheet at its fullest: the longest member name, a full skill-bar page of the longest skill names as switches, the longest heal share, a run going.
        var support = Hud.Support!;
        support.ShowSamples(LongName);
        await FramesAsync(3);
        await LayoutMatrixAsync("support sheet");
        Check(Hud.Blocks(support.GoButton.GetGlobalRect().GetCenter()), "a touch on the support sheet never reaches the world");
        support.ClearSamples();
        // T-1019: the duo panel's three pages with the longest words: a bond with every unlock and the break confirmation open, a card with nine options a field of the
        // longest names, and a full page of the discover list; the ask prompt over each.
        var duo = Hud.Duo!;
        foreach (var page in new[] { DuoPanel.Page.Bond, DuoPanel.Page.Card, DuoPanel.Page.Find })
        {
            duo.ShowSamples(page);
            await FramesAsync(3);
            await LayoutMatrixAsync("duo panel, " + page.ToString().ToLowerInvariant() + " page, and the ask prompt");
        }
        Check(Hud.Blocks(duo.CloseButton.GetGlobalRect().GetCenter()), "a touch on the duo panel never reaches the world");
        Check(Hud.Blocks(duo.AcceptButton.GetGlobalRect().GetCenter()), "a touch on the duo ask prompt never reaches the world");
        duo.ClearSamples();
        // T-1021: the dungeon queue's panel with three dungeons of the longest names, every role short, one closed and one queued, and the match prompt over it.
        var queue = Hud.Queue!;
        queue.ShowSamples();
        await FramesAsync(3);
        await LayoutMatrixAsync("dungeon queue panel and the match prompt");
        Check(Hud.Blocks(queue.CloseButton.GetGlobalRect().GetCenter()), "a touch on the queue panel never reaches the world");
        Check(Hud.Blocks(queue.AcceptButton.GetGlobalRect().GetCenter()), "a touch on the match prompt never reaches the world");
        queue.ClearSamples();
        // T-1026: the guild war's panel with three wars of the longest names (a sign-up, a match against the longest guild name, an idle one, each with the
        // longest time) and, over it, the result with the largest numbers in the score line's place.
        var war = Hud.War!;
        war.ShowSamples();
        await FramesAsync(3);
        await LayoutMatrixAsync("guild war panel and the result");
        Check(Hud.Blocks(war.CloseButton.GetGlobalRect().GetCenter()), "a touch on the war panel never reaches the world");
        Check(Hud.Blocks(war.OkButton.GetGlobalRect().GetCenter()), "a touch on the result's OK never reaches the world");
        war.ClearSamples();
        // T-1023: the risk panel at its fullest: two modes of the longest names, the confirmation and a pouch of long item names.
        var risk = Hud.Risk!;
        risk.ShowSamples();
        await FramesAsync(3);
        await LayoutMatrixAsync("risk mode panel with the confirmation and the pouch");
        Check(Hud.Blocks(risk.CloseButton.GetGlobalRect().GetCenter()), "a touch on the risk panel never reaches the world");
        Check(Hud.Blocks(risk.ConfirmButton.GetGlobalRect().GetCenter()), "a touch on the risk confirmation never reaches the world");
        risk.ClearSamples();
        // T-1025: the channel list at its fullest: twenty channels with the largest numbers, every one with party members and the duo partner on it, one the
        // own and one full, and the longest wait.
        var channels = Hud.Channels!;
        channels.ShowSamples();
        await FramesAsync(3);
        await LayoutMatrixAsync("channel list");
        Check(Hud.Blocks(channels.CloseButton.GetGlobalRect().GetCenter()), "a touch on the channel list never reaches the world");
        Check(channels.SwitchButtonOf(1) is { } sampleSwitch && Hud.Blocks(sampleSwitch.GetGlobalRect().GetCenter()), "a touch on a channel's Switch never reaches the world");
        Check(channels.SwitchButtonOf(2) is null && channels.SwitchButtonOf(3) is null, "the own channel and a full one have no Switch");
        channels.ClearSamples();
        // T-1024: the stall window at its fullest, twice: a list being put together (twelve rows of the longest item line with the units and a price field, the
        // rules of the largest numbers, the sign and Open stall), and another player's stall (twelve of the longest listings with the crafter's name and Buy).
        var stall = Hud.Stall!;
        stall.ShowSamples(other: false);
        await FramesAsync(3);
        await LayoutMatrixAsync("stall window, setting up");
        Check(Hud.Blocks(stall.CloseButton.GetGlobalRect().GetCenter()), "a touch on the stall window never reaches the world");
        Check(Hud.Blocks(stall.PrimaryButton.GetGlobalRect().GetCenter()), "a touch on Open stall never reaches the world");
        stall.ShowSamples(other: true);
        await FramesAsync(3);
        await LayoutMatrixAsync("stall window, another player's stall");
        Check(Hud.Blocks(stall.CloseButton.GetGlobalRect().GetCenter()), "a touch on a stall's listings never reaches the world");
        stall.ClearSamples();
        // T-904: the guild panel with the longest guild, rank and member names, a notice of the longest length, the leader's buttons on every row and the invite prompt over it;
        // then the founding form with the emblem picker.
        var guild = Hud.Guild!;
        guild.ShowSamples();
        await FramesAsync(3);
        await LayoutMatrixAsync("guild panel and invite prompt");
        Check(Hud.Blocks(guild.LeaveButton.GetGlobalRect().GetCenter()), "a touch on the guild panel never reaches the world");
        Check(Hud.Blocks(guild.AcceptButton.GetGlobalRect().GetCenter()), "a touch on the guild invite prompt never reaches the world");
        guild.ShowFoundingSample();
        await FramesAsync(3);
        await LayoutMatrixAsync("guild founding with the emblem picker");
        Check(guild.EmblemButtons.Count > 0 && Hud.Blocks(guild.EmblemButtons[^1].GetGlobalRect().GetCenter()), "the emblem picker shows and takes its touches");
        guild.ClearSamples();
        // T-905: the guild storage window full (the size's entries of the longest lines, the largest currency) with the quantity picker, then its log of the longest lines.
        // T-1046: rebuilt on the kit: both grids full with a stack on its way in, then nothing stored, a refused move and a rank that may not move anything.
        var storage = Hud.GuildStorage!;
        _subStates = new[] { StorageSampleState.Moving, StorageSampleState.Empty, StorageSampleState.Refused, StorageSampleState.Greyed }
            .Select(state => (StorageStateName(state), (Action)(() => storage.ShowSample(state, LongName)))).ToArray();
        storage.ShowSample(StorageSampleState.Moving, LongName);
        await FramesAsync(3);
        await LayoutMatrixAsync("guild storage with the quantity picker");
        _subStates = null;
        storage.ShowSample(StorageSampleState.Moving, LongName);
        await FramesAsync(3);
        Check(Hud.Blocks(storage.CloseButton.GetGlobalRect().GetCenter()) && Hud.Blocks(storage.PutCoinsButton.GetGlobalRect().GetCenter()), "a touch on the storage window never reaches the world");
        Check(!storage.MoveInButton.Disabled && storage.MoveOutButton.Disabled && storage.Chosen == 999, "a stack picked in the bag lights Move to storage alone, the stepper at the whole stack");
        storage.ShowSample(StorageSampleState.Greyed, LongName);
        await FramesAsync(3);
        Check(storage.MoveInButton.Disabled && storage.MoveOutButton.Disabled && storage.Reason == UiText.StorageRankNeeded(GuildPermissions.StorageItems) && !storage.TakeCoinsButton.IsVisibleInTree(),
            "a rank that may not take out sees both move buttons off with the reason in words, and no Take out");
        storage.ShowSample(StorageSampleState.Log, LongName);
        await FramesAsync(3);
        await LayoutMatrixAsync("guild storage log");
        Check(storage.LogShown && storage.LogButton.IsVisibleInTree() && Hud.Blocks(storage.LogButton.GetGlobalRect().GetCenter()), "the log button shows and takes its touches");
        storage.ClearSamples();
        // T-818: the personal storage window full (the size's entries of the longest lines, the largest currency) with the quantity picker and the longest refusal under its heading.
        var personal = Hud.Storage!;
        var longestRefusal = StorageReasons.All.Select(UiText.StorageRefused).MaxBy(words => words.Length)!;
        _subStates = new[] { StorageSampleState.Moving, StorageSampleState.Empty, StorageSampleState.Refused }
            .Select(state => (StorageStateName(state) + " with the longest refusal", (Action)(() => personal.ShowSample(state, LongName, longestRefusal)))).ToArray();
        personal.ShowSample(StorageSampleState.Moving, LongName, longestRefusal);
        await FramesAsync(3);
        await LayoutMatrixAsync("personal storage with a refusal and the quantity picker");
        _subStates = null;
        personal.ShowSample(StorageSampleState.Refused, LongName, longestRefusal);
        await FramesAsync(3);
        Check(Hud.Blocks(personal.CloseButton.GetGlobalRect().GetCenter()) && Hud.Blocks(personal.PutCoinsButton.GetGlobalRect().GetCenter()), "a touch on the personal storage window never reaches the world");
        Check(personal.Notice == longestRefusal && personal.MoveInButton.Disabled && !personal.MoveOutButton.Disabled, "a refused move's words stay beside the buttons, and an item of the storage lights Move to bag alone");
        Check(!personal.LogButton.IsVisibleInTree(), "a personal storage has no log");
        personal.ShowSample(StorageSampleState.Empty, LongName);
        await FramesAsync(3);
        Check(personal.StorageCells.Count == 0 && personal.BagCells.Count > 0, "an empty storage shows no cell, and the bag's side what may go in");
        for (var i = 0; i < 20; i++) personal.Refresh(ConnectionPhase.Online);
        var storageBytes = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 240; i++) personal.Refresh(ConnectionPhase.Online);
        storageBytes = GC.GetAllocatedBytesForCurrentThread() - storageBytes;
        Check(storageBytes == 0, $"the storage window's refresh allocates nothing while nothing changes ({storageBytes} bytes)");
        Print($"storage: the states of the window pass their checks; 240 refreshes with nothing changed allocated {storageBytes} bytes; {Hud.NodeCount} UI nodes with the window open (T-1046)");
        personal.ShowSample(StorageSampleState.Moving, LongName, longestRefusal);
        var personalRedraw = System.Diagnostics.Stopwatch.StartNew();
        personal.ShowSample(StorageSampleState.Moving, LongName, longestRefusal);
        Print($"storage: redraw of the full personal storage window {personalRedraw.Elapsed.TotalMilliseconds:0.0} ms (main thread, once per change)");
        personal.ClearSamples();
        // T-810: the rank editor with five ranks of the longest names, every box ticked, the longest member counts and the longest refusal under the heading; then scrolled to its end.
        var ranks = Hud.GuildRanks!;
        ranks.ShowSamples();
        await FramesAsync(3);
        await LayoutMatrixAsync("guild rank editor with a refusal");
        Check(ranks.SaveButton.IsVisibleInTree() && Hud.Blocks(ranks.SaveButton.GetGlobalRect().GetCenter()), "a touch on the rank editor never reaches the world");
        // T-810, for ARCHITECTURE §9: a second fill of the full storage window and of the full editor (their rows exist then), as a renewal or a change redraws them.
        storage.ShowSample(StorageSampleState.Log, LongName);
        ranks.ShowSamples();
        var redraw = System.Diagnostics.Stopwatch.StartNew();
        storage.ShowSample(StorageSampleState.Log, LongName);
        var storageMs = redraw.Elapsed.TotalMilliseconds;
        redraw.Restart();
        ranks.ShowSamples();
        Print($"guild: redraw of the full storage log {storageMs:0.0} ms, of the full rank editor {redraw.Elapsed.TotalMilliseconds:0.0} ms (main thread, once per change)");
        storage.ClearSamples();
        ranks.ClearSamples();
        // T-903: the trade window with both offers full of the longest lines, the longest name and state, the currency field and the footer, the ask prompt over it; then the bag's
        // list of what can be offered with the quantity picker in the columns' place.
        var trade = Hud.Trade!;
        trade.ShowSamples(picker: false);
        await FramesAsync(3);
        await SampleShotAsync("-trade-crafter", "the trade window, every entry with a crafter's line (T-1022)");
        await LayoutMatrixAsync("trade window and ask prompt");
        Check(Hud.Blocks(trade.ConfirmButton.GetGlobalRect().GetCenter()), "a touch on the trade window never reaches the world");
        Check(Hud.Blocks(trade.AcceptButton.GetGlobalRect().GetCenter()), "a touch on the ask prompt never reaches the world");
        trade.ShowSamples(picker: true);
        await FramesAsync(3);
        await LayoutMatrixAsync("trade window, picking with the quantity picker");
        trade.ClearSamples();
        var wardrobe = Hud.Wardrobe!;   // T-708: five slots of the longest names, the switch and the line under them
        wardrobe.ShowSamples(LongName);
        await FramesAsync(3);
        await LayoutMatrixAsync("wardrobe open");
        Check(Hud.Blocks(wardrobe.HideButton.GetGlobalRect().GetCenter()), "a touch on the wardrobe never reaches the world");
        wardrobe.ClearSamples();
        // T-1031: the skill panel with its job list: rows of the longest names and descriptions, open and closed, one selected with Change job offered; then the question
        // that names the job, with its confirmation and Cancel.
        var skills = Hud.Skills!;
        skills.ShowSamples(LongName, confirming: false);
        await FramesAsync(3);
        await LayoutMatrixAsync("skill panel with the job list");
        Check(skills.JobRows.Count > 0 && skills.JobButtons.Change.IsVisibleInTree() && Hud.Blocks(skills.JobButtons.Change.GetGlobalRect().GetCenter()), "the job list shows, and a touch on the skill panel never reaches the world");
        skills.ShowSamples(LongName, confirming: true);
        await FramesAsync(3);
        await LayoutMatrixAsync("skill panel, a job change asked once more");
        Check(skills.JobButtons.Confirm.IsVisibleInTree() && skills.JobButtons.Cancel.IsVisibleInTree() && !skills.JobButtons.Change.IsVisibleInTree(), "the question shows its confirmation and Cancel");
        // ARCHITECTURE §9: a redraw of the full list (once per change), and the per-frame refresh while nothing changes, which must allocate nothing.
        var jobRedraw = System.Diagnostics.Stopwatch.StartNew();
        skills.ShowSamples(LongName, confirming: true);
        var jobRedrawMs = jobRedraw.Elapsed.TotalMilliseconds;
        for (var i = 0; i < 20; i++) skills.Refresh();   // warm up
        var jobBytes = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 240; i++) skills.Refresh();
        jobBytes = GC.GetAllocatedBytesForCurrentThread() - jobBytes;
        Print($"jobs: redraw of a job list of {skills.JobRows.Count} rows {jobRedrawMs:0.0} ms (main thread, once per change); 240 refreshes with nothing changed allocated {jobBytes} bytes; one touch target per row, made once and kept, the rows painted with the tree (T-1046); {Hud.NodeCount} UI nodes in all (T-1031)");
        Check(jobBytes == 0, $"the skill panel's refresh allocates nothing while nothing changes ({jobBytes} bytes)");
        // T-1046: the tree, the detail and the bar in every state of the design's "States" strip, each on every screen: a skill selected with Put on bar waiting
        // for a slot, a skill that needs another first, no points left, a passive skill, and a skill at its highest level off the bar.
        _subStates = Enum.GetValues<SkillSampleState>().Select(state => (SkillStateName(state), (Action)(() => skills.ShowStateSample(state, LongName)))).ToArray();
        skills.ShowStateSample(SkillSampleState.Armed, LongName);
        await FramesAsync(3);
        await LayoutMatrixAsync("skill panel states");
        _subStates = null;
        if (Wanted("skill panel states"))
        {
            skills.ShowStateSample(SkillSampleState.Armed, LongName);
            await FramesAsync(3);
            Check(skills.PlacementArmed && skills.PutOnBarButton.IsVisibleInTree() && skills.LearnButton.IsVisibleInTree() && !skills.LearnButton.Disabled, "armed: Learn is on and Put on bar waits for a slot");
            skills.ShowStateSample(SkillSampleState.Locked, LongName);
            await FramesAsync(3);
            Check(skills.LearnButton.Disabled && skills.LearnButton.Text == UiText.LearnFirst(LongName) && !skills.PutOnBarButton.IsVisibleInTree(), "locked: Learn is off and names the skill to learn first");
            skills.ShowStateSample(SkillSampleState.NoPoints, LongName);
            await FramesAsync(3);
            Check(skills.LearnButton.Disabled && skills.LearnButton.Text == UiText.LearnNeedsPoint(4) && skills.StatusText.Contains(UiText.SkillPoints(0), StringComparison.Ordinal), "no points: Learn is off and says it needs a point");
            skills.ShowStateSample(SkillSampleState.Passive, LongName);
            await FramesAsync(3);
            Check(!skills.LearnButton.Disabled && !skills.PutOnBarButton.IsVisibleInTree() && skills.StatusText.Contains(UiText.PassiveWorks, StringComparison.Ordinal), "passive: Learn works, there is no Put on bar, and the line says it works by itself");
            skills.ShowStateSample(SkillSampleState.Max, LongName);
            await FramesAsync(3);
            Check(!skills.LearnButton.IsVisibleInTree() && skills.PutOnBarButton.IsVisibleInTree(), "highest level: no Learn; Put on bar is the main button");
            // The same rule as the job list: a refresh with nothing changed allocates nothing, and draws nothing.
            for (var i = 0; i < 20; i++) skills.Refresh();
            var stateBytes = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 240; i++) skills.Refresh();
            stateBytes = GC.GetAllocatedBytesForCurrentThread() - stateBytes;
            Check(stateBytes == 0, $"the skill panel's refresh allocates nothing while nothing changes, with a skill selected ({stateBytes} bytes)");
            Print($"skills: the five states of the panel pass their checks; 240 refreshes with nothing changed allocated {stateBytes} bytes; {Hud.NodeCount} UI nodes with the panel open (T-1046)");
        }
        skills.ClearSamples();
        Hud.SetScale(scaleBefore, false);
        Hud.ForceRefresh();
        await FramesAsync(3);
    }

    /// <summary>
    /// The sign-in and character-select screens (T-701), each with the longest words it can show, at every screen shape and scale. Every button and field in them
    /// is at least the touch target: the same check as the rest of the HUD (<c>FindProblems</c>).
    /// </summary>
    private async Task AccountScreensAsync()
    {
        var accounts = Hud.Accounts!;
        accounts.ShowSamples(Game.Client.Core.Accounts.AccountScreen.SignIn, LongName);
        await FramesAsync(3);
        Check(accounts.Password.Secret, "the password field hides what is typed");
        Check(Hud.Blocks(accounts.SignInButton.GetGlobalRect().GetCenter()), "a touch on the sign-in screen never reaches the world");
        await LayoutMatrixAsync("sign-in screen");
        // T-820: the server select with a row for every status (20 wide letters each, the marks, the most characters), and with none.
        accounts.ShowWorldSamples(empty: false);
        await FramesAsync(3);
        var worldRows = accounts.WorldRows;
        Check(worldRows.Count == WorldStatuses.All.Count && accounts.WorldButtons.Enter.IsVisibleInTree() && accounts.SignOutButton.IsVisibleInTree(), "the server select shows a row per status, Enter and Sign out");
        Check(worldRows.All(r => r.Choose.Disabled == (r.Id.EndsWith(WorldStatuses.Closed) || r.Id.EndsWith(WorldStatuses.Offline))), "a closed or offline world's button cannot be pressed, every other one can");
        Check(Hud.Blocks(accounts.WorldButtons.Enter.GetGlobalRect().GetCenter()), "a touch on the server select never reaches the world");
        await LayoutMatrixAsync("server select");
        // ARCHITECTURE §9: a frame with the server select open allocates nothing (the HUD's refresh, the session's update, the list's own refresh not due).
        for (var i = 0; i < 20; i++) { Session.Update(Clocks.Wall(), Clocks.View()); Hud.Refresh(); }   // warm up
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 240; i++) { Session.Update(Clocks.Wall(), Clocks.View()); Hud.Refresh(); }
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Print($"accounts: 240 frames with the server select open allocated {allocated} bytes (T-820)");
        Check(allocated == 0, $"a frame with the server select open allocates nothing ({allocated} bytes)");
        accounts.ShowWorldSamples(empty: true);
        await FramesAsync(3);
        Check(accounts.WorldRows.Count == 0 && accounts.WorldButtons.Enter.Disabled && accounts.NoWorldsShown, "an empty server select says so and offers nothing to enter");
        await LayoutMatrixAsync("server select, empty");
        accounts.ShowSamples(Game.Client.Core.Accounts.AccountScreen.Characters, LongName);
        await FramesAsync(3);
        Check(accounts.Rows.Count == 3 && accounts.NewButton.IsVisibleInTree(), "the character screen shows its slots and the new-character button");
        Check(accounts.Pictures.Count == 3 && accounts.Pictures.All(p => p.Looks is not null), "every character in the list has its picture");
        await LayoutMatrixAsync("character select");
        accounts.ShowSamples(Game.Client.Core.Accounts.AccountScreen.Password, LongName);
        await FramesAsync(3);
        var passwords = accounts.PasswordScreen;
        Check(passwords.Current.Secret && passwords.New.Secret && passwords.Repeat.Secret && passwords.Change.IsVisibleInTree(), "the password screen hides what is typed and shows its buttons");
        await LayoutMatrixAsync("password screen");
        accounts.ShowSamples(Game.Client.Core.Accounts.AccountScreen.DeleteAccount, LongName);
        await FramesAsync(3);
        Check(accounts.DeletionScreen.Password.Secret && accounts.DeletionScreen.Confirm.IsVisibleInTree(), "the deletion screen hides what is typed and shows its buttons");
        await LayoutMatrixAsync("deletion screen");
        accounts.ClearSamples();
        accounts.ShowCreationSamples(LongName);
        await FramesAsync(3);
        var creation = accounts.Creation!;
        Check(creation.Open && creation.CreateButton.IsVisibleInTree() && creation.OptionButton("sample5") is not null, "the creation screen shows its choices and its buttons");
        Check(Hud.Blocks(creation.BackButton.GetGlobalRect().GetCenter()) && (creation.Preview is null || Hud.Blocks(creation.Preview.Frame.GetGlobalRect().GetCenter())), "a touch on the creation screen never reaches the world");
        await LayoutMatrixAsync("character creation");
        accounts.ClearSamples();
        await FramesAsync(3);
        Print("accounts: the sign-in, server-select, character-select, password, deletion and creation screens fit every screen shape and scale, every button and field at least the touch target");
    }

    /// <summary>The sound settings: the panel fits at every screen shape, the buttons change the mixer and the engine's buses, and the choice is stored.</summary>
    private async Task SoundPanelAsync()
    {
        var audio = _main.Audio!;
        var mixer = audio.Director.Mixer;
        Hud.SetSoundPanel(true);
        await FramesAsync(2);
        Check(Hud.SoundPanelShown, "the sound panel opens");
        var scaleBefore = Hud.Scale;
        await LayoutMatrixAsync("sound panel open");
        Hud.SetScale(scaleBefore, false); // the matrix leaves the last fake screen laid out: back to the real one
        Hud.ForceRefresh();
        await FramesAsync(3);
        var buttons = Hud.SoundButtons; // the four buses in order, then mute
        var sfx = BusMixer.IndexOf(AudioBuses.Sfx);
        var before = mixer.Volume(AudioBuses.Sfx);
        buttons[sfx].EmitSignal(BaseButton.SignalName.Pressed);
        await FramesAsync(3);
        Check(Math.Abs(mixer.Volume(AudioBuses.Sfx) - Hud.NextVolume(before)) < 1e-9, $"the effects button goes {before} -> {Hud.NextVolume(before)}");
        var busIndex = AudioServer.GetBusIndex(AudioBuses.Sfx);
        Check(Math.Abs(AudioServer.GetBusVolumeDb(busIndex) - BusMixer.ToDb(mixer.Volume(AudioBuses.Sfx))) < 0.01, "and the engine bus follows");
        Check(Math.Abs(UserPrefsStore.Load().Volumes[sfx] - mixer.Volume(AudioBuses.Sfx)) < 1e-6, "and the choice is stored");
        buttons[4].EmitSignal(BaseButton.SignalName.Pressed);
        await FramesAsync(3);
        Check(mixer.Muted && AudioServer.IsBusMute(busIndex) && AudioServer.IsBusMute(AudioServer.GetBusIndex(AudioBuses.Music)), "mute silences every bus");
        Check(UserPrefsStore.Load().Muted, "and is stored");
        buttons[4].EmitSignal(BaseButton.SignalName.Pressed);
        await FramesAsync(3);
        Check(!mixer.Muted, "unmuting brings the sound back");
        Check(Hud.FindProblems().Count == 0, "and the panel still fits");
        Print($"sound: panel fits every screen; effects volume {before} -> {mixer.Volume(AudioBuses.Sfx)} reached the engine bus and the preferences; mute and unmute worked");
        Hud.SetSoundPanel(false);
        await FramesAsync(2);
    }

    /// <summary>
    /// The bag (T-401): it fits every screen shape and scale filled with the longest words, it opens with its button, it lists the real inventory, a tap selects
    /// an item and shows its actions, and what it costs to draw while open.
    /// </summary>
    private async Task BagPanelAsync()
    {
        var bag = Hud.Bag!;
        var scaleBefore = Hud.Scale;
        // T-1046: every state of the design on every screen: gear picked (comparison, refine pips, card slots, "Refined by"), a supply, a worn slot, an item
        // that cannot be traded, an empty bag, a full and heavy one, the Worn page, the longest refine offer, a card's targets and the drop confirmation.
        _subStates = Enum.GetValues<BagSampleState>().Select(state => (BagStateName(state), (Action)(() => bag.ShowSample(state, LongName)))).ToArray();
        bag.ShowSamples(LongName);
        await FramesAsync(3);
        await SampleShotAsync("-bag-crafter", "the bag's samples with a crafter's line (T-1022)");
        await LayoutMatrixAsync("bag open");
        _subStates = null;
        bag.ShowSample(BagSampleState.Gear, LongName);
        await FramesAsync(3);
        Check(bag.CrafterText.Length > 0 && bag.SheetText.Contains(UiText.CardSlotsHeading(2), StringComparison.Ordinal) && bag.Actions.Equip.Visible && bag.Actions.Drop.Visible && bag.CardAndRefine.Refine.Visible,
            "gear picked: the crafter's stamp, the card slots, Equip, Upgrade and Drop: " + bag.SheetText);
        bag.ShowSample(BagSampleState.FullHeavy, LongName);
        await FramesAsync(3);
        Check(bag.FooterText.Contains(UiText.BagCount(100, 100, true), StringComparison.Ordinal) && bag.FooterText.Contains(UiText.LoadWords(WeightStates.Overweight), StringComparison.Ordinal),
            "full and heavy: the word Full and the weight state in words: " + bag.FooterText);
        bag.ShowSample(BagSampleState.Worn, LongName);
        await FramesAsync(3);
        Check(bag.Actions.Unequip.Visible && !bag.Actions.Drop.Visible, "a worn slot picked offers Take off and no Drop");
        bag.ShowSample(BagSampleState.DropAsk, LongName);
        await FramesAsync(3);
        Check(bag.DropConfirm.Open && Hud.Blocks(bag.DropConfirm.Buttons.Action.GetGlobalRect().GetCenter()), "Drop asks once for a refined piece, and the question takes its touches");
        bag.ShowSample(BagSampleState.Empty, LongName);
        await FramesAsync(3);
        Check(bag.ItemButtons.Count == 0 && bag.FooterText.Length > 0, "an empty bag shows no cell and keeps its footer");
        for (var i = 0; i < 20; i++) bag.Refresh();
        var bagBytes = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 240; i++) bag.Refresh();
        bagBytes = GC.GetAllocatedBytesForCurrentThread() - bagBytes;
        Check(bagBytes == 0, $"the bag's refresh allocates nothing while nothing changes ({bagBytes} bytes)");
        Print($"bag: the states of the panel pass their checks; 240 refreshes with nothing changed allocated {bagBytes} bytes; {Hud.NodeCount} UI nodes with the panel open (T-1046)");
        bag.ClearSamples();
        Hud.SetScale(scaleBefore, false);
        Hud.ForceRefresh();
        await FramesAsync(3);

        await UntilAsync(() => Session.Inventory.Known, 10, "the own inventory");
        Hud.BagButton.EmitSignal(BaseButton.SignalName.Pressed);
        await FramesAsync(3);
        Check(bag.Open, "the bag button opens the bag");
        var carried = Session.Inventory.Entries.Count(e => e.Slot is null);
        Check(bag.ItemButtons.Count(b => b.Button.Visible) == carried, $"one button per carried entry ({carried})");
        foreach (var (slot, _) in bag.SlotButtons)
            if (Session.Inventory.InSlot(slot) is { } worn) Check(bag.SlotText(slot).Contains(_main.Bundle!.NameOf(worn.Item)), $"the {slot} slot names what is worn");
        if (bag.ItemButtons.FirstOrDefault() is { Button: { } first, Entry: var entry })
        {
            first.EmitSignal(BaseButton.SignalName.Pressed);
            await FramesAsync(2);
            Check(Session.Inventory.Selected == entry, "a tap selects the item");
            Check(bag.Actions.Drop.Visible, "and offers its actions");
            first.EmitSignal(BaseButton.SignalName.Pressed);
            await FramesAsync(2);
            Check(Session.Inventory.Selected is null, "a second tap clears the selection");
        }
        Check(Hud.FindProblems().Count == 0, "the open bag fits this screen");
        Check(Hud.Blocks(bag.ItemButtons.Count > 0 ? bag.ItemButtons[0].Button.GetGlobalRect().GetCenter() : Hud.BagButton.GetGlobalRect().GetCenter()), "a touch on the bag never reaches the world");

        OS.LowProcessorUsageMode = false;
        await FramesAsync(5);
        double sum = 0, max = 0;
        var frames = 0;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < 2)
        {
            await FramesAsync(1);
            var draws = Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
            sum += draws;
            max = Math.Max(max, draws);
            frames++;
        }
        var nodes = Hud.NodeCount;
        if (_screenshot is not null && DisplayServer.GetName() != "headless")
            await SaveAsync(System.IO.Path.ChangeExtension(_screenshot, null) + "-bag" + System.IO.Path.GetExtension(_screenshot), "bag open");
        OS.LowProcessorUsageMode = true;
        Hud.BagButton.EmitSignal(BaseButton.SignalName.Pressed);
        await FramesAsync(2);
        Check(!bag.Open, "the bag button closes it again");
        Print($"bag: fits every screen; {carried} carried entries shown; with the bag open draw calls avg {(frames > 0 ? sum / frames : 0):0.0}, max {max:0}; {nodes} UI nodes");
    }

    /// <summary>
    /// The shop panel (T-603): filled with the longest words (a long item name, the largest prices, the picker) it fits every screen shape and scale, and every button in it
    /// (rows, tabs, picker, Buy, Close) is at least the touch target: the same check as the rest of the HUD (<c>FindProblems</c>).
    /// </summary>
    private async Task ShopPanelAsync()
    {
        var shop = Hud.Shop!;
        var scaleBefore = Hud.Scale;
        // T-1046: every state of the design on every screen: Buy with the longest names (a card whose price is out of reach, gear compared with what is
        // worn), Sell with a full bag, Sell with nothing to sell, and the three refusals (cannot afford, bag full, too heavy).
        _subStates = Enum.GetValues<ShopSampleState>().Select(state => (ShopStateName(state), (Action)(() => shop.ShowSample(state, LongName)))).ToArray();
        shop.ShowSamples(LongName);
        await FramesAsync(3);
        await LayoutMatrixAsync("shop open");
        _subStates = null;
        shop.ShowSamples(LongName);
        await FramesAsync(3);
        Check(shop.Open && shop.Rows.Count >= 12, "the shop panel shows its sample rows");
        Check(Hud.Blocks(shop.Rows[0].Button.GetGlobalRect().GetCenter()), "a touch on a shop row never reaches the world");
        shop.ShowSample(ShopSampleState.CannotAfford, LongName);
        await FramesAsync(3);
        Check(shop.Picker.Action.Disabled && shop.Picker.Most.Disabled && shop.Warning.Length > 0, "cannot afford: Buy and Max are off and the sheet says why");
        shop.ShowSample(ShopSampleState.BagFull, LongName);
        await FramesAsync(3);
        Check(shop.Picker.Action.Disabled && shop.Warning == UiText.ShopBagFull(100, 100), "bag full: Buy is off with the reason");
        shop.ShowSample(ShopSampleState.TooHeavy, LongName);
        await FramesAsync(3);
        Check(!shop.Picker.Action.Disabled && shop.Warning.Contains(UiText.ShopTooHeavy, StringComparison.Ordinal), "too heavy: the hint shows and Buy stays on (the server decides)");
        shop.ShowSample(ShopSampleState.SellEmpty, LongName);
        await FramesAsync(3);
        Check(shop.Rows.Count == 0 && !shop.Picker.Action.IsVisibleInTree(), "nothing to sell: no cells and no Sell button");
        for (var i = 0; i < 20; i++) shop.Refresh();
        var shopBytes = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 240; i++) shop.Refresh();
        shopBytes = GC.GetAllocatedBytesForCurrentThread() - shopBytes;
        Check(shopBytes == 0, $"the shop's refresh allocates nothing while nothing changes ({shopBytes} bytes)");
        Print($"shop: the six states of the panel pass their checks; 240 refreshes with nothing changed allocated {shopBytes} bytes; {Hud.NodeCount} UI nodes with the panel open (T-1046)");
        shop.ClearSamples();
        // T-812: the full map, over the safe area with its title, line and Close, at every screen shape and scale.
        Hud.Minimap!.SetOpen(true);
        await FramesAsync(3);
        Check(Hud.Minimap.Open, "the full map opens on a map with a picture");
        await LayoutMatrixAsync("full map open");
        // T-1025: and with the channel button of a map with channels in its heading, at its longest ("Channel 20").
        Hud.Minimap.ShowChannelSample(true);
        await FramesAsync(3);
        Check(Hud.Minimap.ChannelButton.IsVisibleInTree() && Hud.Blocks(Hud.Minimap.ChannelButton.GetGlobalRect().GetCenter()), "the full map's channel button shows on a map with channels and takes its touch");
        await LayoutMatrixAsync("full map open on a map with channels");
        Hud.Minimap.ShowChannelSample(false);
        Hud.Minimap.SetOpen(false);
        Hud.SetScale(scaleBefore, false);
        Hud.ForceRefresh();
        await FramesAsync(3);
        Check(!shop.Open, "the sample shop closes again");
        Print("shop: the panel fits every screen shape and scale with the longest words, every button at least the touch target");
    }

    /// <summary>
    /// The component kit (T-1046): every kit control in its states with the longest words, the confirmation and the tooltip open over it, at every screen shape and
    /// scale; the stepper's ends; and that the game's theme gave the kit its pictures. The gallery is built here and freed again, so the measurements before it and
    /// a game never carry it.
    /// </summary>
    private async Task KitGalleryAsync()
    {
        var scaleBefore = Hud.Scale;
        var clock = Stopwatch.StartNew();
        var gallery = Hud.KitGallery;
        gallery.ShowSamples(LongName, sheets: false);
        await FramesAsync(4);
        await SampleShotAsync("-kit", "the kit gallery");
        Check(Hud.Blocks(gallery.Frame.CloseButton.GetGlobalRect().GetCenter()), "a touch on the kit's panel frame never reaches the world");
        var (minus, plus, max) = gallery.Stepper.Buttons;
        var changes = 0;
        gallery.Stepper.Changed += _ => changes++;
        gallery.Stepper.SetMax(7);
        gallery.Stepper.SetValue(1);
        Check(minus.Disabled && !plus.Disabled, "the stepper's minus is off at 1");
        plus.EmitSignal(BaseButton.SignalName.Pressed);
        Check(gallery.Stepper.Value == 2 && changes == 1, "plus adds one and says so once");
        max.EmitSignal(BaseButton.SignalName.Pressed);
        Check(gallery.Stepper.Value == 7 && plus.Disabled && max.Disabled && changes == 2, "Max jumps to the most allowed, where plus and Max are off");
        gallery.Tabs.Tabs[1].EmitSignal(BaseButton.SignalName.Pressed);
        Check(gallery.Tabs.Selected == 1 && gallery.Tabs.Tabs[1].Chosen && !gallery.Tabs.Tabs[0].Chosen, "a tapped tab becomes the chosen one");
        // What the kit costs to draw (windowed; headless counts nothing): the whole gallery, about 250 controls from one atlas, against the HUD alone.
        async Task<double> DrawCallsAsync()
        {
            await FramesAsync(3);
            double sum = 0;
            for (var i = 0; i < 20; i++)
            {
                await FramesAsync(1);
                sum += Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
            }
            return sum / 20;
        }
        double drawsWith = 0, drawsWithout = 0;
        if (DisplayServer.GetName() != "headless")
        {
            OS.LowProcessorUsageMode = false;
            drawsWith = await DrawCallsAsync();
            gallery.Frame.Visible = false;
            drawsWithout = await DrawCallsAsync();
            gallery.Frame.Visible = true;
            OS.LowProcessorUsageMode = true;
        }
        gallery.ShowSamples(LongName, sheets: true);
        await FramesAsync(3);
        await SampleShotAsync("-kit-sheets", "the kit gallery with the confirmation and the tooltip");
        Check(gallery.Confirm.Open && gallery.Tooltip.Open, "the confirmation and the tooltip are open over the gallery");
        var nodes = gallery.NodeCount;
        await LayoutMatrixAsync("kit gallery with the confirmation and the tooltip");
        var found = Hud.Skin.PieceCount;
        Print($"kit: {found} of {Game.Client.Core.Ui.Kit.UiKeys.All.Count} ui pieces from theme '{Config.Theme}'; the gallery is {nodes} nodes and adds {drawsWith - drawsWithout:0.0} draw calls ({drawsWith:0.0} with it, {drawsWithout:0.0} without); {clock.Elapsed.TotalSeconds:0.0} s for this view");
        Check(found == 0 || found == Game.Client.Core.Ui.Kit.UiKeys.All.Count, "a theme with UI art has a picture for every ui key the kit uses");
        Hud.DropKitGallery();
        Hud.SetScale(scaleBefore, false);
        Hud.ForceRefresh();
        await FramesAsync(3);
    }

    // ---- layout ----

    /// <summary>Phones as the layout sees them: a small 16:9, the common 19.5:9, a large one, and an iPhone (44 pt).</summary>
    private static readonly (string Name, double WidthDp, double HeightDp, double CanvasRows, UiPlatform Platform)[] Screens =
    [
        ("640x360 dp (16:9)", 640, 360, 720, UiPlatform.Android),
        ("780x360 dp (19.5:9)", 780, 360, 720, UiPlatform.Android),
        ("891x411 dp (19.5:9)", 891, 411, 720, UiPlatform.Android),
        ("844x390 pt (iPhone)", 844, 390, 720, UiPlatform.Ios),
        ("1280x720 desktop", 1280, 720, 720, UiPlatform.Desktop),
        ("1560x720 desktop", 1560, 720, 720, UiPlatform.Desktop),
    ];

    private async Task LayoutMatrixAsync(string what)
    {
        if (!Wanted(what)) return;
        var started = _clock.Elapsed.TotalSeconds;
        var hudState = _hudState;   // T-1046: one of the HUD's own states, or (None) the worst case of every part
        var scales = new List<double>();
        for (var i = 0; i < UiScale.StepCount(Config.UiScaleMin, Config.UiScaleMax, Config.UiScaleStep); i++) scales.Add(Config.UiScaleMin + i * Config.UiScaleStep);
        var combinations = 0;
        var failures = new List<string>();
        var corners = new List<string>();
        var riskMarks = new List<string>();   // T-1046: where the risk mode has no room for its chip and is a mark in the status row
        var dragStates = 0;
        var subStates = 0;
        foreach (var screen in Screens)
            foreach (var notch in new[] { false, true })
                foreach (var scale in scales)
                {
                    var unitsPerDp = screen.CanvasRows / screen.HeightDp;
                    var insets = notch ? new Insets(Config.DebugNotchLeftDp, Config.DebugNotchTopDp, Config.DebugNotchRightDp, Config.DebugNotchBottomDp).Scaled(unitsPerDp) : default;
                    var metrics = new ScreenMetrics(screen.WidthDp * unitsPerDp, screen.HeightDp * unitsPerDp, unitsPerDp, screen.Platform, insets);
                    Hud.ApplyMetrics(metrics, scale);
                    if (hudState == HudSampleState.None) Hud.ShowSamples(LongName);
                    else Hud.ShowHudSample(hudState, LongName);
                    // The first screen comes after the window's own (a tiny one when headless), and the containers need a few frames to wrap text at the new width.
                    await FramesAsync(combinations == 0 ? 6 : 3);
                    combinations++;
                    foreach (var problem in Hud.FindProblems()) failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}: {problem}");
                    if (_subStates is not null)
                        foreach (var (name, show) in _subStates)
                        {
                            show();
                            await FramesAsync(3);
                            foreach (var problem in Hud.FindProblems()) failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}, {name}: {problem}");
                            subStates++;
                        }
                    // T-812: the corner map lies over no other part of the HUD, and where it shows is printed once (the "playing" pass).
                    foreach (var name in Hud.MinimapOverlaps()) failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}: the corner map covers {name}");
                    // T-1015: the live events' marks (three sampled, the risk mode's among them) are in the status row, each with room, or named by the event chip.
                    foreach (var name in Hud.EventOverlaps()) failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}: {name}");
                    if (hudState == HudSampleState.None && Hud.EventTexts.Count != Game.Client.Core.Events.EventBook.MaxShown) failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}: {Hud.EventTexts.Count} event marks shown");
                    if (what == "playing" && Hud.Layout.RiskPlace == RiskPlace.Mark) riskMarks.Add($"{screen.Name} notch {(notch ? "on" : "off")} {scale}");
                    // T-1046: the Menu sheet and the status sheet take every touch while they are open.
                    if (hudState == HudSampleState.Menu && !(Hud.Menu.Open && Hud.Blocks(Hud.Menu.LogoutButton.GetGlobalRect().GetCenter())))
                        failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}: the Menu sheet is not open or lets a touch through");
                    if (hudState == HudSampleState.StatusSheet && !(Hud.StatusSheet.Open && Hud.StatusSheet.Count > 0 && Hud.Blocks(Hud.StatusSheet.Sheet.GetGlobalRect().GetCenter())))
                        failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}: the status sheet is not open, is empty or lets a touch through");
                    // T-1046: a skill of the bar dragged over the remove target, in the busy HUD: the target takes the Attack button's place and nothing else moves.
                    if (hudState == HudSampleState.Busy && Hud.HotbarSlots.Count > 0)
                    {
                        Hud.ShowDragSample(-1, remove: true);
                        await FramesAsync(2);
                        if (!Hud.DragGhost.IsVisibleInTree() || !Hud.OverRemoveTarget || !Hud.RemoveShown)
                            failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}: a drag over the remove target shows ghost {Hud.DragGhost.IsVisibleInTree()}, over it {Hud.OverRemoveTarget}, target shown {Hud.RemoveShown}");
                        foreach (var problem in Hud.FindProblems()) failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}, a drag over the remove target: {problem}");
                        dragStates++;
                        Hud.ClearDragSample();
                        await FramesAsync(1);
                    }
                    if (what == "playing")
                        corners.Add($"{screen.Name} notch {(notch ? "on" : "off")} {scale}: " +
                            (Hud.Minimap is { CornerShown: true } m ? $"{m.Corner.Size.X / unitsPerDp:0} dp" : "Menu, Map"));
                    if (failures.Count > 0 && Hud.Chat is { Open: true } open && !_chatSizesShown)
                    {
                        _chatSizesShown = true;
                        Print($"layout: chat panel parts at {screen.Name}, scale {scale}: {open.Sizes}");
                    }
                    // The quest tracker, long and one-line, must lie over no other HUD button or the target frame (T-406, T-408): a failure, not a note.
                    foreach (var name in Hud.TrackerOverlaps()) failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}: the quest tracker: {name}");
                    // The autopilot indicator (T-605) shows only online: it is checked in the "playing" pass below, without the offline banner.
                    if (what == "playing")
                    {
                        // Online (no banner then; ShowSamples is the offline state): the paused indicator with its longest line (T-605) lies over nothing and passes every rule.
                        Hud.ShowAutopilotSample(Hud.AutopilotSample.Indicator);
                        await FramesAsync(2);
                        foreach (var problem in Hud.FindProblems()) failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}, the autopilot indicator shown: {problem}");
                        foreach (var covered in Hud.AutopilotOverlaps()) failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}: the autopilot indicator covers {covered}");
                        // T-811: and as a real run draws it, online with a run on: the client takes a running status as the server's message would come, and the HUD's own refresh
                        // shows the indicator. Nothing in the HUD's samples holds it, so this can never pass with the indicator hidden. One status is enough: the indicator clips its text
                        // to its fixed size, and auto-battle's lines ("Stop auto-battle: returning" over "Around where it started") go on the same control.
                        foreach (var status in new[] { new Game.Shared.Protocol.AutopilotMessage(AutopilotModes.Running, LongName + " of the Far Northern Reaches", AutopilotActivities.Travelling, null) })
                        {
                            Session.Autopilot.Apply(status);
                            await FramesAsync(2);
                            var kind = status.Quest is null ? "auto-battle" : "quest autopilot";
                            // T-1046: the indicator has its own place under the target frame on every screen: it never steps aside. Checked with a message showing and with none.
                            foreach (var clear in new[] { false, true })
                            {
                                Hud.ClearFlashSample(clear);
                                await FramesAsync(2);
                                var shown = true;
                                if (Hud.Autopilot.IsVisibleInTree() != shown)
                                    failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}: the {kind} indicator is {(shown ? "not shown" : "shown over the flash line")}");
                                foreach (var problem in Hud.FindProblems()) failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}, {kind} running: {problem}");
                                foreach (var covered in Hud.AutopilotOverlaps()) failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}: the {kind} indicator covers {covered}");
                            }
                            Hud.ClearFlashSample(false);
                        }
                        Session.Autopilot.Apply(new Game.Shared.Protocol.AutopilotMessage(AutopilotModes.Off, null, null, AutopilotStops.Stopped));
                        Hud.ShowAutopilotSample(Hud.AutopilotSample.Offline);
                        await FramesAsync(1);
                    }
                    // T-815: a drag on the skill bar, as drawn: the ghost with the longest name over the first and the last slot and past the bar's right end (where it is
                    // kept inside the safe area), the slot under the finger lit. The same rules as the rest of the HUD, with no allowance.
                    if (what == "playing" && Hud.HotbarSlots.Count > 0)
                    {
                        foreach (var over in new[] { 0, Hud.HotbarSlots.Count - 1, -1 })
                        {
                            Hud.ShowDragSample(over);
                            await FramesAsync(2);
                            var where = over < 0 ? "past the bar's end" : $"over slot {over + 1}";
                            if (!Hud.DragGhost.IsVisibleInTree() || Hud.DragOver != over)
                                failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}: a drag {where} shows ghost {Hud.DragGhost.IsVisibleInTree()}, lit {Hud.DragOver}");
                            foreach (var problem in Hud.FindProblems()) failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}, a drag {where}: {problem}");
                            dragStates++;
                        }
                        // T-816: a bar drag over the remove target (T-1046: in the Attack button's place while the drag runs).
                        Hud.ShowDragSample(-1, remove: true);
                        await FramesAsync(2);
                        if (!Hud.DragGhost.IsVisibleInTree() || !Hud.OverRemoveTarget || !Hud.RemoveShown)
                            failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}: a drag over the remove target shows ghost {Hud.DragGhost.IsVisibleInTree()}, over it {Hud.OverRemoveTarget}, target shown {Hud.RemoveShown}");
                        foreach (var problem in Hud.FindProblems()) failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}, a drag over the remove target: {problem}");
                        dragStates++;
                        Hud.ClearDragSample();
                        await FramesAsync(1);
                        // T-816: a skill lifted from the Skills panel, the panel see-through: over the panel, over the first and the last slot, and over the remove target.
                        foreach (var over in new[] { -2, 0, Hud.HotbarSlots.Count - 1, -1 })
                        {
                            Hud.ShowRowDragSample(over);
                            await FramesAsync(2);
                            var where = over == -2 ? "over the panel" : over == -1 ? "over the remove target" : $"over slot {over + 1}";
                            var lit = over >= 0 ? over : -1;
                            if (!Hud.DragGhost.IsVisibleInTree() || !Hud.RowDragging || Hud.DragOver != lit || Hud.OverRemoveTarget != (over == -1) || Hud.Skills is not { Lifted: true })
                                failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}: a lift from the panel {where} shows ghost {Hud.DragGhost.IsVisibleInTree()}, lifted {Hud.RowDragging}, lit {Hud.DragOver}, remove {Hud.OverRemoveTarget}, see-through {Hud.Skills?.Lifted}");
                            foreach (var problem in Hud.FindProblems()) failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}, a lift from the panel {where}: {problem}");
                            dragStates++;
                        }
                        Hud.ClearRowDragSample();
                        await FramesAsync(1);
                    }
                    // T-901: the chat strip lies over no other part of the HUD, and with the keyboard up the open panel's field and buttons stay above it.
                    foreach (var name in Hud.ChatStripOverlaps()) failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}: the chat strip: {name}");
                    if (Hud.Chat is { Open: true, SimulatedKeyboard: { } share } chat)
                        foreach (var problem in chat.KeyboardProblems((float)(metrics.CanvasHeight * (1 - share))))
                            failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}: with the keyboard up, {problem}");
                    // The tracker with no quest (the words that open the log) lies over nothing either. Its place does not depend on its words (T-1046).
                    if (hudState == HudSampleState.None)
                    {
                        Hud.ShowTrackerWords(UiText.QuestsButton, string.Empty);
                        await FramesAsync(1);
                        foreach (var name in Hud.TrackerOverlaps()) failures.Add($"{what}, {screen.Name}, notch {(notch ? "on" : "off")}, scale {scale}: the one-line quest tracker: {name}");
                    }
                }
        if (corners.Count > 0) Print("layout: the corner map (T-812): " + string.Join("; ", corners));
        if (what == "playing")
            Print($"layout: live event marks (T-1015): {Game.Client.Core.Events.EventBook.MaxShown} sampled on every screen; the risk mode is a mark in the status row (no room for its chip) at " +
                  (riskMarks.Count > 0 ? string.Join("; ", riskMarks) : "none") + $"; {Hud.NodeCount} UI nodes with them");
        if (dragStates > 0) Print($"layout: {what}: {dragStates} skill bar drag states (T-815: over the first and last slot and past the bar's end; T-816: over the remove target, and lifted from the Skills panel over the panel, the first and last slot and the remove target)");
        if (_subStates is not null) Print($"layout: {what}: {subStates} state checks ({_subStates.Length} states on each of {combinations} combinations: {string.Join("; ", _subStates.Select(s => s.Name))})");
        Print($"layout: {what}: {combinations} combinations ({Screens.Length} screens x notch on/off x {scales.Count} scales), {failures.Count} problems, {_clock.Elapsed.TotalSeconds - started:0.0} s");
        if (hudState != HudSampleState.None) Hud.ForceRefresh();
        foreach (var line in failures.Take(12)) Print("layout: PROBLEM " + line);
        if (failures.Count > 12)
            Print("layout: the problems are at: " + string.Join("; ", failures.Select(f => f.Split(": ")[0]).GroupBy(f => f).Select(g => g.Key + " (" + g.Count() + ")").Take(40)));
        Check(failures.Count == 0, $"{what}: nothing cut off, outside the safe area, or under the touch minimum ({failures.Count} problems)");
    }

    // ---- input ----

    private async Task PinchAndWheelAsync()
    {
        Check(Session.Ui.Marker is null && Session.Ui.Target is null, "starts with no marker and no target");
        var camera = _main.Camera!;
        var start = camera.Distance;
        var center = _main.GetViewport().GetVisibleRect().Size / 2;
        var dp = (float)Hud.UnitsPerDp; // distances in dp, as the thresholds are
        Touch(0, center + new Vector2(-12 * dp, 0), true);
        Touch(1, center + new Vector2(12 * dp, 0), true);
        for (var i = 1; i <= 10; i++) Drag(1, center + new Vector2((12 + 1.5f * i) * dp, 0));
        var zoomedIn = camera.Distance;
        Check(zoomedIn < start, $"fingers moving apart bring the camera closer ({start:0.0} -> {zoomedIn:0.0})");
        for (var i = 10; i >= 0; i--) Drag(1, center + new Vector2((12 + 1.5f * i - 7) * dp, 0));
        Touch(1, center + new Vector2(5 * dp, 0), false);
        Touch(0, center + new Vector2(-12 * dp, 0), false);
        var zoomedOut = camera.Distance;
        Check(zoomedOut > zoomedIn, $"fingers moving together take it away again ({zoomedIn:0.0} -> {zoomedOut:0.0})");
        Check(zoomedIn >= Config.CameraDistanceMin - 1e-3 && zoomedOut <= Config.CameraDistanceMax + 1e-3, "a pinch stays inside the zoom clamp");
        await FramesAsync(2);
        Check(Session.Ui.Marker is null && Session.Ui.Target is null, "a pinch fires no tap");

        for (var i = 0; i < 40; i++) Wheel(MouseButton.WheelUp);
        Check(Math.Abs(camera.Distance - Config.CameraDistanceMin) < 1e-3, $"the wheel stops at the closest zoom ({camera.Distance:0.00})");
        for (var i = 0; i < 80; i++) Wheel(MouseButton.WheelDown);
        Check(Math.Abs(camera.Distance - Config.CameraDistanceMax) < 1e-3, $"and at the farthest ({camera.Distance:0.00})");
        camera.Zoom(Config.CameraDistance / camera.Distance);
        Print($"input: pinch {start:0.0} -> {zoomedIn:0.0} -> {zoomedOut:0.0}, wheel clamps at {Config.CameraDistanceMin}..{Config.CameraDistanceMax}; no tap from either");
    }

    private async Task UiTouchesAsync()
    {
        var version = Session.Ui.Version;
        // T-1046: the ID card, the tracker and the skill slots (none of them does anything that reaches the world; Attack, Menu and Bag are pressed elsewhere).
        var targets = new List<Button> { Hud.Tracker };
        targets.AddRange(Hud.HotbarSlots);
        foreach (var button in new[] { Hud.MenuButton, Hud.BagButton, Hud.AttackButton }) Check(Hud.Blocks(button.GetGlobalRect().GetCenter()), "a touch on Menu, Bag or Attack is blocked from the world");
        foreach (var button in targets)
        {
            var at = button.GetGlobalRect().GetCenter();
            Check(Hud.Blocks(at), $"a touch on the control at {at} is blocked from the world");
            Touch(0, at, true);
            await FramesAsync(1);
            Touch(0, at, false);
        }
        await FramesAsync(2);
        Check(Session.Ui.Marker is null && Session.Ui.Target is null && Session.Ui.Version == version, "taps on the UI never reach the world");
        Check(!Hud.Blocks(_main.GetViewport().GetVisibleRect().Size / 2), "the middle of the screen belongs to the world");
        Print($"input: {targets.Count} touches on UI controls: all blocked, none reached the world");
    }

    private async Task LongPressAsync()
    {
        var own = Session.World.Own!;
        var at = _main.Camera!.Camera.UnprojectPosition(new Vector3((float)own.X, 0.45f, (float)own.Z));
        Check(!Hud.Blocks(at), "the player is not under a control");
        Touch(0, at, true);
        await SecondsAsync(Config.LongPressSeconds + 0.3);
        Check(Hud.InfoShown, "holding still shows the info panel");
        var expected = Session.World.Own is { } e ? _main.Bundle!.NameOf(e.DisplayKey) : string.Empty;
        Check(Hud.InfoText.StartsWith(expected, StringComparison.Ordinal), $"the panel names what is under the finger (\"{Hud.InfoText}\", expected \"{expected}\")");
        Touch(0, at, false);
        await FramesAsync(2);
        Check(Session.Ui.Marker is null && Session.Ui.Target is null, "lifting after a long-press fires no tap");
        Check(Hud.InfoShown, "and the panel stays");

        // A touch elsewhere dismisses it, and is a tap of its own.
        var elsewhere = at + new Vector2(0, 160);
        Touch(0, elsewhere, true);
        Check(!Hud.InfoShown, "a new touch hides the panel");
        Touch(0, elsewhere, false);
        await FramesAsync(1);
        Check(Session.Ui.Marker is not null, "and that touch is an ordinary tap");
        Print($"input: long-press on the player showed \"{Hud.InfoText}\"; the lift fired no tap; the next touch hid the panel and tapped");
        await UntilAsync(() => Session.Ui.Marker is null, 10, "the tap's walk ending");
    }

    private async Task HotbarAsync()
    {
        var slots = Hud.HotbarSlots;
        Check(slots.Count == Session.Hotbar.PageSize, $"the arc shows one page of the configured {Config.HotbarSlots} slots: {Session.Hotbar.PageSize}");   // T-1082
        var before = Hud.HotbarPresses;
        slots[1].EmitSignal(BaseButton.SignalName.Pressed);
        await FramesAsync(2);
        Check(Hud.HotbarPresses == before + 1 && Hud.LastHotbarPress == HotbarPress.Empty, "pressing a slot reaches the model, which says it is empty");
        int presses;
        Check(Session.Ui.Marker is null && Session.Ui.Target is null, "and sends no intent");
        var minimum = TouchTargetRules.MinTarget(Hud.Metrics.Platform) * Hud.Metrics.UnitsPerDp - 0.6;
        foreach (var slot in slots) Check(slot.Size.X >= minimum && slot.Size.Y >= minimum, $"a slot is at least {TouchTargetRules.MinTarget(Hud.Metrics.Platform)} dp");
        // T-1046: Attack with nothing to attack on the screen sends nothing and says so, as a refusal.
        if (!Session.World.Entities.Any(e => e.Kind == Game.Shared.Protocol.EntityKinds.Monster && !e.Dead))
        {
            Hud.AttackButton.EmitSignal(BaseButton.SignalName.Pressed);
            await FramesAsync(2);
            Check(Session.Ui.Target is null && Session.Ui.Flash == UiText.AttackNothing && Hud.MessageText == UiText.AttackNothing && Hud.MessageKindShown == Game.Client.Core.Ui.Kit.MessageKind.Refusal,
                $"Attack with no monster in view says so on the message line as a refusal (\"{Hud.MessageText}\", {Hud.MessageKindShown})");
        }

        // T-1082: the page button turns the arc's pages, the number and the pips say which, and after the last comes the first.
        if (Session.Hotbar.PageCount > 1)
        {
            Check(Hud.PageButton.IsVisibleInTree() && Hud.PageShown == (0, Session.Hotbar.PageCount) && Hud.PageWords == "1",
                $"the page button shows page 1 of {Session.Hotbar.PageCount} (\"{Hud.PageWords}\", {Hud.PageShown})");
            Check(Hud.PageButton.Size.X >= minimum && Hud.PageButton.Size.Y >= minimum, $"the page button is at least {TouchTargetRules.MinTarget(Hud.Metrics.Platform)} dp");
            var switches = Hud.PageSwitches;
            for (var page = 1; page <= Session.Hotbar.PageCount; page++)
            {
                Hud.PageButton.EmitSignal(BaseButton.SignalName.Pressed);
                await FramesAsync(2);
                var expected = page % Session.Hotbar.PageCount;
                Check(Session.Hotbar.Page == expected && Hud.PageShown.Page == expected && Hud.PageWords == UiText.SkillPageNumber(expected) &&
                      Hud.PageButton.TooltipText == UiText.SkillPageName(expected, Session.Hotbar.PageCount),
                    $"a tap on the page button shows page {expected + 1} (\"{Hud.PageWords}\", \"{Hud.PageButton.TooltipText}\")");
            }
            Check(Hud.PageSwitches == switches + Session.Hotbar.PageCount, "every tap turned the page");
            Print($"hotbar: {Session.Hotbar.PageCount} pages of {Session.Hotbar.PageSize}; the page button at {Hud.PageButton.GetGlobalRect()} turned them all and back to the first");
        }

        // T-815: a hold on an empty slot starts no drag, and its lift is still the slot's press.
        var starts = Hud.DragStarts;
        var empty = slots[1];
        empty.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = empty.Size / 2 });
        await SecondsAsync(Config.LongPressSeconds + 0.2);
        Check(!Hud.Dragging && Hud.DragStarts == starts, "holding an empty slot starts no drag");
        empty.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = empty.Size / 2 });
        presses = Hud.HotbarPresses;
        empty.EmitSignal(BaseButton.SignalName.Pressed);
        await FramesAsync(1);
        Check(Hud.HotbarPresses == presses + 1, "and its lift is still a press");
        before = Hud.HotbarPresses - 1;

        // T-815, ARCHITECTURE §9: moving a drag allocates nothing. The ghost is moved along the whole bar and back, 240 pointer moves, every one through the slot hit test.
        Hud.ShowDragSample(0);
        await FramesAsync(1);
        var from = slots[0].GetGlobalRect().GetCenter();
        var to = slots[^1].GetGlobalRect().GetCenter() + new Vector2(slots[0].Size.X, 0);
        for (var i = 0; i < 20; i++) Hud.DragPointer(from.Lerp(to, i / 19f));   // warm up
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 240; i++) Hud.DragPointer(from.Lerp(to, Mathf.PingPong(i / 60f, 1f)));
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Hud.ClearDragSample();
        await FramesAsync(1);
        Print($"hotbar: a drag moved 240 times along the bar allocated {allocated} bytes (T-815)");
        Check(allocated == 0, $"moving a drag allocates nothing ({allocated} bytes)");

        // T-816, §9: a skill lifted from the Skills panel and moved from the panel along the bar to the remove target and back: no allocation either.
        Hud.ShowRowDragSample(-2);
        await FramesAsync(1);
        var lifted = Hud.DragGhost.GetGlobalRect().GetCenter();
        var target = Hud.RemoveTarget.GetGlobalRect().GetCenter();
        Vector2 Along(float t) => t < 0.5f ? lifted.Lerp(to, t * 2) : to.Lerp(target, t * 2 - 1);
        for (var i = 0; i < 20; i++) Hud.RowPointer(Along(i / 19f));   // warm up
        allocated = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 240; i++) Hud.RowPointer(Along(Mathf.PingPong(i / 60f, 1f)));
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Hud.ClearRowDragSample();
        await FramesAsync(1);
        Print($"hotbar: a lift from the Skills panel moved 240 times over the panel, the bar and the remove target allocated {allocated} bytes (T-816)");
        Check(allocated == 0, $"moving a lift from the panel allocates nothing ({allocated} bytes)");

        if (DisplayServer.GetName() != "headless")
        {
            // A real mouse click on a slot, through the engine's own input, in window pixels.
            var canvas = slots[2].GetGlobalRect().GetCenter();
            var pixel = canvas * (Vector2)_main.GetWindow().Size / _main.GetViewport().GetVisibleRect().Size;
            foreach (var pressed in new[] { true, false })
            {
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = pixel, GlobalPosition = pixel });
                Input.FlushBufferedEvents();
                await FramesAsync(2);
            }
            Check(Hud.HotbarPresses == before + 2, "a real mouse click on a slot presses it");
            Check(Session.Ui.Marker is null && Session.Ui.Target is null, "and does not tap the ground behind it");
            Print($"hotbar: {slots.Count} slots, empty; a real click at window pixel {pixel} pressed slot 3 and the world saw nothing");
        }
        else
        {
            Print($"hotbar: {slots.Count} slots, empty; a press reached the model and sent nothing (the real click needs a window: skipped headless)");
        }
    }

    private async Task ScaleButtonAsync(double originalScale)
    {
        var scale = Hud.Scale;
        // T-1046: the UI size lives in Options, which the Menu sheet opens.
        Hud.Menu.Tile(MenuTile.Options).EmitSignal(BaseButton.SignalName.Pressed);
        await FramesAsync(2);
        Check(Hud.SoundPanelShown && Hud.UiSizeButton.IsVisibleInTree() && Hud.Blocks(Hud.UiSizeButton.GetGlobalRect().GetCenter()), "Menu, Options shows the UI size button");
        Hud.UiSizeButton.EmitSignal(BaseButton.SignalName.Pressed);
        await FramesAsync(2);
        var next = UiScale.Next(scale, Config.UiScaleMin, Config.UiScaleMax, Config.UiScaleStep);
        Check(Math.Abs(Hud.Scale - next) < 1e-9, $"the size button goes {scale} -> {next}");
        Check(Hud.FindProblems().Count == 0, "and the layout still fits");
        Check(Math.Abs(UserPrefsStore.Load().EffectiveUiScale(Config) - next) < 1e-9, "the choice is stored in the user's preferences");
        Hud.SetScale(originalScale, true);
        Hud.SetSoundPanel(false);
        await FramesAsync(2);
        Print($"scale: size button (Menu, Options) {scale} -> {next}, stored; put back to {originalScale}");
    }

    private async Task TapAsync()
    {
        var own = Session.World.Own!;
        var cell = new Game.Shared.World.GridCell(own.Cell.X + 2, own.Cell.Y);
        var at = _main.Camera!.Camera.UnprojectPosition(new Vector3(cell.X + 0.5f, 0, cell.Y + 0.5f));
        if (Hud.Blocks(at)) at = _main.GetViewport().GetVisibleRect().Size / 2;
        Touch(0, at, true);
        await FramesAsync(1);
        Touch(0, at, false);
        await FramesAsync(1);
        Check(Session.Ui.Marker is not null, "a plain tap on the ground still moves");
        Print("input: a plain tap on the ground still sends a move");
    }

    // ---- cost ----

    private async Task MeasureAsync()
    {
        OS.LowProcessorUsageMode = false;
        await SecondsAsync(2);
        _main.CountAllocations = true;
        var frames = 0;
        var canvasBefore = Hud.CanvasDraws;
        double sumWith = 0, maxWith = 0;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < 4)
        {
            await FramesAsync(1);
            var draws = Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
            sumWith += draws;
            maxWith = Math.Max(maxWith, draws);
            frames++;
        }
        _main.CountAllocations = false;
        var canvasAfter = Hud.CanvasDraws;
        var seconds = clock.Elapsed.TotalSeconds;
        var fps = frames / seconds;
        var (quietBytes, quietFrames, _, _) = _main.Allocations;

        Hud.SetVisible(false);
        await FramesAsync(3);
        double sumWithout = 0;
        var framesWithout = 0;
        clock.Restart();
        while (clock.Elapsed.TotalSeconds < 2)
        {
            await FramesAsync(1);
            sumWithout += Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
            framesWithout++;
        }
        Hud.SetVisible(true);
        await FramesAsync(2);
        OS.LowProcessorUsageMode = true;

        Print($"measure: cap {Config.FpsCap}, {frames} frames in {seconds:0.0} s = {fps:0.0} fps with the HUD showing");
        Print($"measure: draw calls with the HUD avg {sumWith / frames:0.0}, max {maxWith:0}; without {sumWithout / framesWithout:0.0}; the UI adds {sumWith / frames - sumWithout / framesWithout:0.0}");
        Print($"measure: the frame path allocated {quietBytes} bytes in {quietFrames} frames with no message ({(quietFrames > 0 ? quietBytes / (double)quietFrames : 0):0.0} bytes per frame, HUD included)");
        Print($"measure: {Hud.NodeCount} UI nodes; the HUD's canvases redrew {canvasAfter.Static - canvasBefore.Static} (static) and {canvasAfter.Fast - canvasBefore.Fast} (fast) times in those {frames} frames; the portrait renders every frame: {Hud.PortraitRendering}");
        // The HUD's own share of the frame path: its refresh alone, 240 times with nothing new, as the skill panel's is measured.
        for (var i = 0; i < 20; i++) Hud.Refresh();   // warm up
        var refreshBytes = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 240; i++) Hud.Refresh();
        refreshBytes = GC.GetAllocatedBytesForCurrentThread() - refreshBytes;
        Print($"measure: 240 refreshes of the HUD while playing, with nothing new, allocated {refreshBytes} bytes");
        Check(!Hud.PortraitRendering, "the ID card's portrait is a still: its view does not render every frame");
        Check(canvasAfter.Static - canvasBefore.Static <= frames / 4, $"the HUD's static canvas redraws only when something changed ({canvasAfter.Static - canvasBefore.Static} times in {frames} frames)");
    }

    /// <summary>
    /// The minimap (T-812) on the real window: the corner map shows with the player's mark, a tap on it opens the full map, which takes touches, and a tap on the full map sends one
    /// walk (the server's <c>move</c>) and closes it; the options switch hides the corner map and the choice is stored. What it costs: the per-frame refresh's time, its redraws while
    /// nothing moves, and (windowed) the draw calls with and without it. Windowed, a picture of each.
    /// </summary>
    private async Task MinimapAsync()
    {
        var minimap = Hud.Minimap!;
        Hud.ForceRefresh();
        await FramesAsync(4);
        Check(minimap.HasPicture, "the map has its minimap picture (theme key minimap.<map id>)");
        Check(minimap.CornerShown, $"the corner map shows on this {_main.GetWindow().Size.X}x{_main.GetWindow().Size.Y} window");
        Check(Hud.MinimapOverlaps().Count == 0, "and lies over nothing: " + string.Join(", ", Hud.MinimapOverlaps()));
        Check(minimap.CornerMarkOf(Core.Ui.MinimapMarkKind.Own) is not null, "with the player's mark on it");
        Check(Hud.Blocks(minimap.Corner.GetGlobalRect().GetCenter()), "a touch on the corner map never reaches the world");

        // Cost: the refresh every frame is the marks collected and compared; it redraws only when one moved by a pixel.
        OS.LowProcessorUsageMode = false;
        var calls = 2000;
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < calls; i++) minimap.Refresh(true);
        var perCall = clock.Elapsed.TotalMilliseconds * 1000 / calls;
        var drawsBefore = minimap.Draws.Corner;
        var frames = 0;
        clock.Restart();
        while (clock.Elapsed.TotalSeconds < 2)
        {
            await FramesAsync(1);
            frames++;
        }
        var redraws = minimap.Draws.Corner - drawsBefore;
        Check(redraws <= frames, "the corner map redraws at most once a frame");
        var drawCalls = await DrawCallsAsync(2);
        Hud.SetMinimapWanted(false);
        await FramesAsync(3);
        var drawCallsOff = await DrawCallsAsync(2);
        Hud.SetMinimapWanted(true);
        await FramesAsync(3);
        Print($"minimap: refresh {perCall:0.0} us a frame ({minimap.Marks.Count} marks), {redraws} redraws in {frames} frames with the world moving around it; draw calls avg {drawCalls:0.0} with the corner map, {drawCallsOff:0.0} without");

        if (_screenshot is not null && DisplayServer.GetName() != "headless")
            await SaveAsync(System.IO.Path.ChangeExtension(_screenshot, null) + "-minimap" + System.IO.Path.GetExtension(_screenshot), "the corner map");
        minimap.Corner.EmitSignal(BaseButton.SignalName.Pressed);
        await FramesAsync(3);
        Check(minimap.Open, "a tap on the corner map opens the full map");
        Check(Hud.Blocks(minimap.FullCanvas.GetGlobalRect().GetCenter()), "a touch on the full map never reaches the world");
        Check(Hud.FindProblems().Count == 0, "the full map fits: " + string.Join(", ", Hud.FindProblems()));
        if (_screenshot is not null && DisplayServer.GetName() != "headless")
            await SaveAsync(System.IO.Path.ChangeExtension(_screenshot, null) + "-full-map" + System.IO.Path.GetExtension(_screenshot), "the full map");
        var own = Session.World.Own!.Cell;
        var map = _main.Bundle!.TryGetMap(Session.World.MapId!, out var data) ? data! : throw new InvalidOperationException("no map");
        var goal = own;
        foreach (var (dx, dy) in new[] { (2, 0), (-2, 0), (0, 2), (0, -2) })
            if (map.IsWalkable(own.X + dx, own.Y + dy))
            {
                goal = new Game.Shared.World.GridCell(own.X + dx, own.Y + dy);
                break;
            }
        Check(!goal.Equals(own), "a walkable cell two away from the player");
        Check(minimap.TapFull(minimap.FullPointOf(goal.X, goal.Y)), "a tap on the full map is a walk");
        await FramesAsync(2);
        Check(Session.Ui.Marker is { } marked && marked.Equals(goal) && !minimap.Open, $"it asks to walk to {goal} (the marker shows) and closes the map");
        await UntilAsync(() => Session.World.Own!.Cell.Equals(goal), 10, "the walk the full map asked for");

        Hud.SetSoundPanel(true);
        await FramesAsync(2);
        Hud.MinimapSwitch.EmitSignal(BaseButton.SignalName.Pressed);
        await FramesAsync(3);
        Check(!minimap.CornerShown && !UserPrefsStore.Load().Minimap, "the options switch hides the corner map, and the choice is stored");
        Hud.MinimapSwitch.EmitSignal(BaseButton.SignalName.Pressed);
        await FramesAsync(3);
        Check(UserPrefsStore.Load().Minimap, "and shows it again, stored");
        Hud.SetSoundPanel(false);
        await FramesAsync(3);
        Check(minimap.CornerShown, "the corner map is back");
        OS.LowProcessorUsageMode = true;
        Print($"minimap: corner map {minimap.Corner.Size.X / Hud.UnitsPerDp:0} dp on the window; the full map walked to {goal}; the switch hid it and showed it again, stored");
    }

    private async Task<double> DrawCallsAsync(double seconds)
    {
        double sum = 0;
        var frames = 0;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < seconds)
        {
            await FramesAsync(1);
            sum += Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
            frames++;
        }
        return frames > 0 ? sum / frames : 0;
    }

    /// <summary>A picture of the samples on screen right now, on the real screen before a layout matrix lays out fake ones; nothing headless or without -Screenshot.</summary>
    private async Task SampleShotAsync(string suffix, string what)
    {
        if (_screenshot is null || DisplayServer.GetName() == "headless") return;
        await SaveAsync(System.IO.Path.ChangeExtension(_screenshot, null) + suffix + System.IO.Path.GetExtension(_screenshot), what);
    }

    private async Task ShotAsync()
    {
        if (_screenshot is null) return;
        if (DisplayServer.GetName() == "headless")
        {
            Print("screenshot: headless, skipped");
            return;
        }
        // Two pictures: the plain HUD, and the HUD stressed with the longest words it can be asked to show (the same text the layout check uses).
        Hud.ForceRefresh();
        Hud.HideInfo();
        OS.LowProcessorUsageMode = false;
        await FramesAsync(3);
        await SaveAsync(_screenshot, "plain");
        Hud.ShowSamples(LongName);
        await FramesAsync(4);
        await SaveAsync(System.IO.Path.ChangeExtension(_screenshot, null) + "-long-text" + System.IO.Path.GetExtension(_screenshot), "longest text");
        // And at the largest UI scale (T-408: on a 360 dp tall window the left column must stay clear of the Skills button there).
        var scaleBefore = Hud.Scale;
        Hud.SetScale(Config.UiScaleMax, false);
        Hud.ShowSamples(LongName);
        await FramesAsync(4);
        await SaveAsync(System.IO.Path.ChangeExtension(_screenshot, null) + "-max-scale" + System.IO.Path.GetExtension(_screenshot), $"longest text at UI scale {Config.UiScaleMax}");
        Hud.SetScale(scaleBefore, false);
        Hud.ForceRefresh();
        Hud.HideInfo();
        OS.LowProcessorUsageMode = true;
    }

    private async Task SaveAsync(string path, string what)
    {
        await _main.ToSignal(RenderingServer.Singleton, RenderingServerInstance.SignalName.FramePostDraw);
        await _main.ToSignal(RenderingServer.Singleton, RenderingServerInstance.SignalName.FramePostDraw);
        var error = _main.GetViewport().GetTexture().GetImage().SavePng(path);
        Print($"screenshot: {path} ({error}), {what}, {_main.GetWindow().Size.X}x{_main.GetWindow().Size.Y}, debug notch {(Config.DebugNotch ? "on" : "off")}");
    }

    // ---- helpers ----

    private async Task LoginAsync()
    {
        await FramesAsync(1);
        Check(Session.Connection.Phase == ConnectionPhase.LoginScreen, "starts on the login screen");
        Session.Login(Config.DevName, Clocks.Wall());
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.Online, 15, "welcome");
        await UntilAsync(() => Session.World.Own is not null && _main.LoadedMap == Session.World.MapId, 15, "first snapshot and map");
        await FramesAsync(5);
        Check(!Hud.PanelButtonShown, "the login panel is gone once playing");
        Print($"login: online on {Session.World.MapId}");
    }

    private void Touch(int index, Vector2 position, bool pressed) => _main.HandleInput(new InputEventScreenTouch { Index = index, Position = position, Pressed = pressed });

    private void Drag(int index, Vector2 position) => _main.HandleInput(new InputEventScreenDrag { Index = index, Position = position });

    private void Wheel(MouseButton button) => _main.HandleInput(new InputEventMouseButton { ButtonIndex = button, Pressed = true });

    private static string Describe((double X, double Y, double Width, double Height) rect) => $"({rect.X:0},{rect.Y:0} {rect.Width:0}x{rect.Height:0})";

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
            if (clock.Elapsed.TotalSeconds > seconds) throw new TimeoutException($"timed out after {seconds} s waiting for {what}; phase {Session.Connection.Phase}, notice {Session.Connection.Notice}");
            await FramesAsync(1);
        }
    }

    private static void Check(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException("check failed: " + what);
    }

    private static void Print(string line) => GD.Print("[e2e] " + line);
}
