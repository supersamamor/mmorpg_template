using Game.Client.Core;
using Game.Client.Core.Net;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Godot;

namespace Game.Client.Scene;

// T-1025: channels end to end (run-e2e.ps1 -Run channels), three client processes on one server, each a development login, on a content copy where a channel
// holds two characters. The leader and the mate fill channel 1; the third lands on channel 2 and sees neither. The third is refused the full channel, its own
// and one that is not open. The leader and the mate form a party; the mate takes the lift off the map; the leader switches to channel 2 through the list in
// the full map's heading and is held by the cooldown; the third switches to channel 1; the leader calls the mate back on the party channel, and the mate, whose
// own channel was 1 and for whom the fill rule says 1, lands on channel 2: its leader's. No map, number or id is in this code: the clients only read what the
// server says.
public sealed partial class AutoRun
{
    private const string ChannelSaid = "e2esaid";

    private int OthersInView() => World.Entities.Count(e => e.Kind == EntityKinds.Player && e.Id != World.OwnId);

    private string ChannelLine(int number) => UiText.ChannelName(number) + ": ";

    /// <summary>Asks for the list until <paramref name="done"/> holds (the open panel asks by itself every few seconds; a closed one never does).</summary>
    private async Task ChannelsUntilAsync(Func<bool> done, double seconds, string what)
    {
        var asked = double.MinValue;
        await UntilAsync(() =>
        {
            if (done()) return true;
            if (Clocks.Wall() - asked >= 2)
            {
                asked = Clocks.Wall();
                Session.LookAtChannels();
            }
            return false;
        }, seconds, what);
    }

    private int ChannelPlayers(int number) => Session.Channels.Channels.FirstOrDefault(c => c.Number == number)?.Players ?? -1;

    /// <summary>Sends a switch past the panel (which offers none to the own channel or a full one) and waits for the server's refusal on the flash line.</summary>
    private async Task ChannelRefusedAsync(int number, string reason)
    {
        var before = Session.Channels.Current;
        Session.SwitchChannel(number);
        await UntilAsync(() => Session.Ui.Flash == UiText.ChannelRefused(reason), 10, $"the refusal of channel {number} ({reason}); the flash line says \"{Session.Ui.Flash}\"");
        Check(Session.Channels.Current == before, "a refused switch changes nothing");
        Print($"channels: channel {number} refused: \"{Session.Ui.Flash}\"");
        await SecondsAsync(0.3);
    }

    /// <summary>The leader.</summary>
    private async Task ChannelsLeaderRunAsync(string mate, string third)
    {
        await LoginAsync();
        var hud = _main.Hud!;
        var book = Session.Channels;
        await UntilAsync(() => book.Channeled, 10, "the channels of the start map, with its first view");
        var start = World.MapId;
        Check(book.Current == 1 && book.Channels.Count == 1, $"the first player is on channel 1, the only one ({book.Current} of {book.Channels.Count})");
        await FramesAsync(3);
        Check(hud.ConnectionText == UiText.ChannelName(1), "the HUD's connection line names the channel: " + hud.ConnectionText);
        Print($"channels: on {start}, channel {book.Current}; a channel holds {book.Capacity}; the HUD says \"{hud.ConnectionText}\"");

        // The way to the list: the full map's heading, on a map with channels.
        var minimap = hud.Minimap!;
        minimap.SetOpen(true);
        await FramesAsync(3);
        Check(minimap.Open && minimap.ChannelButton.IsVisibleInTree() && minimap.ChannelButton.Text == UiText.ChannelName(1), "the full map's heading has the channel button: " + minimap.ChannelButton.Text);
        await ShotAsync("-map");
        Press(minimap.ChannelButton);
        await FramesAsync(3);
        var panel = hud.Channels!;
        Check(panel.Open && !minimap.Open, "the channel button opens the list and closes the map");
        await UntilAsync(() => panel.Text.Contains(ChannelLine(1) + UiText.ChannelLoad(1, book.Capacity)), 10, "the list with the own channel: " + panel.Text);
        Check(panel.Text.Contains(UiText.ChannelHere) && panel.SwitchButtonOf(1) is null, "the own channel says so and has no Switch: " + panel.Text);
        Print("channels: list: " + panel.Text);

        // The mate fills channel 1; the third opens channel 2.
        Print("@ channels-second:" + _main.Config.DevName);
        await UntilAsync(() => OthersInView() == 1, 90, "the mate in view on channel 1");
        await UntilAsync(() => ChannelPlayers(1) == 2, 15, "the list counting the mate (the open panel asks again by itself)");
        Print("@ channels-third:" + _main.Config.DevName);
        await UntilAsync(() => book.Channels.Count == 2 && ChannelPlayers(2) == 1, 90, "channel 2 in the list, with the third on it");
        Check(OthersInView() == 1, "the third is not in channel 1's view: " + OthersInView());
        Check(panel.SwitchButtonOf(2) is not null, "channel 2 has room and a Switch: " + panel.Text);
        Print("channels: list: " + panel.Text);
        await SecondsAsync(6);   // the third tries the full channel 1 now, while both of us stand on it

        // The party: the leader and the mate, formed by name.
        var sent = false;
        void Notice(PartyNoticeMessage n) => sent |= n.Notice == PartyNotices.InviteSent;
        Session.PartyNoticeReceived += Notice;
        Session.InviteToParty(mate);
        await UntilAsync(() => sent, 10, "the invite going out");
        Session.PartyNoticeReceived -= Notice;
        await UntilAsync(() => Session.Party.InParty && Session.Party.Members.Count == 2, 30, "the mate joining");
        await ChannelsUntilAsync(() => book.Channels.FirstOrDefault(c => c.Number == 1)?.Party == 1, 15, "the list marking the party member on channel 1");
        await FramesAsync(3);
        Check(panel.Text.Contains(UiText.ChannelFriends(1, false)), "the row says who is there, in words: " + panel.Text);
        Print("channels: list: " + panel.Text);
        await ShotAsync("-list");

        // The mate leaves the map; the leader switches to channel 2 through the list.
        await UntilAsync(() => Session.Party.Members.FirstOrDefault(m => !m.Mine) is { Known: true } away && away.Map != start, 120, "the mate leaving the map");
        await ChannelsUntilAsync(() => ChannelPlayers(1) == 1, 15, "the list after the mate left");
        var cell = Own().Cell;
        Press(panel.SwitchButtonOf(2) ?? throw new InvalidOperationException("no Switch on channel 2: " + panel.Text));
        await UntilAsync(() => book.Current == 2, 10, "the switch to channel 2");
        await UntilAsync(() => OthersInView() == 1 && World.Own is not null, 10, "the third in view on channel 2");
        Check(World.MapId == start && Own().Cell.Equals(cell), $"the same map and the same cell: {World.MapId} {Own().Cell}, was {cell}");
        await FramesAsync(3);
        Check(hud.ConnectionText == UiText.ChannelName(2), "the HUD names channel 2: " + hud.ConnectionText);
        Check(Session.Ui.Flash == UiText.ChannelNotice(2), "and the flash line says so: " + Session.Ui.Flash);
        Check(panel.Open && panel.Text.Contains(UiText.ChannelStatus(2, (int)Math.Ceiling(book.CooldownLeft(Clocks.Wall())))), "the list is of channel 2 now, with the wait: " + panel.Text);
        Print($"channels: switched to channel 2 at {Own().Cell}; \"{Session.Ui.Flash}\"; {book.CooldownLeft(Clocks.Wall()):0} s until the next switch");
        await ChannelRefusedAsync(1, ChannelReasons.OnCooldown);

        // The third moves to channel 1; then the mate is called back, over the party channel, which crosses maps and channels.
        await ChannelsUntilAsync(() => ChannelPlayers(1) == 1 && ChannelPlayers(2) == 1, 60, "the third switching to channel 1");
        Check(OthersInView() == 0, "the third is gone from channel 2's view");
        Session.Chat.SetChannel(ChatChannels.Party);
        Check(Session.Say(ChannelSaid + " come back"), "the party line goes out");
        await UntilAsync(() => Session.Chat.Lines.Any(l => l.Channel == ChatChannels.Party && l.Name == mate && l.Text == ChannelSaid + " here"), 150, "the mate's answer from the plaza");
        await ChannelsUntilAsync(() => ChannelPlayers(2) == 2, 15, "the list counting the mate on channel 2");
        Check(ChannelPlayers(1) == 1 && book.Channels.First(c => c.Number == 2).Party == 1, "the mate is on its leader's channel, not on the one it left or the fill rule's: " + panel.Text);
        await UntilAsync(() => OthersInView() == 1, 10, "the mate in view");
        await FramesAsync(3);
        Print("channels: list: " + panel.Text);
        await ShotAsync("-party");
        Press(panel.CloseButton);
        Session.LeaveParty();
        await UntilAsync(() => !Session.Party.InParty, 15, "leaving the party");
        Session.Logout(Clocks.Wall());
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.LoginScreen, 10, "bye logout");
        Check(!book.Channeled, "no channel list is left once signed out");
        Print("channels: the leader is done");
    }

    /// <summary>The mate (<paramref name="role"/> <c>mate</c>) or the third (<c>third</c>).</summary>
    private async Task ChannelsJoinRunAsync(string leader, string role)
    {
        await LoginAsync();
        var hud = _main.Hud!;
        var book = Session.Channels;
        await UntilAsync(() => book.Channeled, 10, "the channels of the start map");
        var start = World.MapId!;
        if (role == "third")
        {
            Check(book.Current == 2 && book.Channels.Count == 2, $"channel 1 is full, so the third opened channel 2 ({book.Current} of {book.Channels.Count})");
            await SecondsAsync(1);
            Check(OthersInView() == 0, "nobody of channel 1 is in channel 2's view: " + OthersInView());
            Check(ChannelPlayers(1) == book.Capacity, "the list says channel 1 is full");
            await ChannelRefusedAsync(1, ChannelReasons.ChannelFull);
            await ChannelRefusedAsync(2, ChannelReasons.SameChannel);
            await ChannelRefusedAsync(Game.Shared.World.ChannelRules.MaxChannels + 1, ChannelReasons.UnknownChannel);
            // The leader comes over; then channel 1 has room, and the list's Switch takes the third there.
            await UntilAsync(() => OthersInView() == 1, 240, "the leader arriving on channel 2");
            hud.Minimap!.SetOpen(true);
            await FramesAsync(3);
            Press(hud.Minimap.ChannelButton);
            var panel = hud.Channels!;
            await UntilAsync(() => panel.Open && panel.SwitchButtonOf(1) is not null, 15, "the list with room on channel 1: " + panel.Text);
            Press(panel.SwitchButtonOf(1)!);
            await UntilAsync(() => book.Current == 1, 10, "the switch to channel 1");
            await FramesAsync(3);
            Check(OthersInView() == 0 && hud.ConnectionText == UiText.ChannelName(1), $"alone on channel 1: {OthersInView()} in view, the HUD says {hud.ConnectionText}");
            Print("channels: the third switched to channel 1: " + panel.Text);
            // It stays until the mate has come back, to the leader's channel and not to this one.
            await UntilAsync(() => ChannelPlayers(2) == 2, 180, "the mate landing on channel 2 (the open list asks by itself)");
            Check(ChannelPlayers(1) == 1 && OthersInView() == 0, "the mate did not come to channel 1: " + panel.Text);
            Print("channels: the third saw the mate land on channel 2: " + panel.Text);
            await UntilAsync(() => ChannelPlayers(2) < 2, 120, "the leader reading its own list and leaving (the third stays on channel 1 for it)");
        }
        else
        {
            Check(book.Current == 1, "the mate fills channel 1: " + book.Current);
            await UntilAsync(() => OthersInView() == 1, 10, "the leader in view");
            var party = hud.Party!;
            await UntilAsync(() => party.PromptShown && Session.Party.Invite?.Name == leader, 180, "the leader's invite");
            Press(party.AcceptButton);
            await UntilAsync(() => Session.Party.InParty && Session.Party.Members.Count == 2, 15, "joining the party");
            await SecondsAsync(3);   // the leader reads its list with the party member on it
            // Off the map by the nearest warp, and onto whatever map that is; its own channels, if it has any, are its own.
            await WarpAsync();
            var other = World.MapId!;
            await SecondsAsync(1);
            Check(!book.Channeled || book.MapId == other, $"the list is of the map the character stands on, or there is none: {book.MapId} on {other}");
            Print($"channels: the mate is on {other}" + (book.Channeled ? $", channel {book.Current} of {book.Channels.Count}" : ", which has no channels") + $"; the HUD says \"{hud.ConnectionText}\"");
            await UntilAsync(() => Session.Chat.Lines.Any(l => l.Channel == ChatChannels.Party && l.Name == leader && l.Text == ChannelSaid + " come back"), 240, "the leader's call on the party channel");
            await WarpAsync(Own().Cell);
            Check(World.MapId == start, "back on the start map: " + World.MapId);
            await UntilAsync(() => book.Channeled && book.MapId == start, 10, "the channels of the start map again");
            Check(book.Current == 2, $"the mate lands on its leader's channel: {book.Current}");
            await UntilAsync(() => OthersInView() == 1, 10, "the leader in view");
            await FramesAsync(3);
            Check(hud.ConnectionText == UiText.ChannelName(2), "the HUD names channel 2: " + hud.ConnectionText);
            Session.Chat.SetChannel(ChatChannels.Party);
            Check(Session.Say(ChannelSaid + " here"), "the answer goes out");
            Print("channels: the mate is back, on channel " + book.Current);
            await UntilAsync(() => !Session.Party.InParty, 60, "the party ending");
        }
        Session.Logout(Clocks.Wall());
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.LoginScreen, 10, "bye logout");
        Print($"channels: the {role} is done");
    }
}
