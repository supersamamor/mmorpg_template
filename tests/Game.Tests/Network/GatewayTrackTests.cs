using Game.Server.Accounts;
using Game.Server.World;
using Game.Server.World.Saving;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Accounts;
using Game.Tests.Calendar;
using Game.Tests.Saving;

namespace Game.Tests.Network;

/// <summary>
/// T-1016 on the real stack (sockets, instances on their own threads, the character store in memory): the owner is sent its daily tracks with its first view and
/// after every change, claims a milestone with <c>track_claim</c>, is refused by the server's rules, and finds it all again after a logout and a login.
/// </summary>
[Collection(TimingCollection.Name)]
public class GatewayTrackTests
{
    private const string Dtr = "track.dtr";
    private static readonly long Tuesday = Cal.Mnl(2026, 12, 8, 13);
    private static readonly long WednesdayNoon = Cal.Mnl(2026, 12, 9, 12);

    private static TrackRecord Shown(TrackMessage message) => message.Tracks.Single(t => t.Id == Dtr);

    [Fact]
    public async Task A_client_is_sent_its_checklist_on_joining_and_a_claim_the_server_refuses_changes_nothing()
    {
        await using var rig = await GatewayRig.StartAsync();
        rig.Time.Advance(Tuesday);

        var client = await rig.JoinAsync("dayshift");

        var first = Shown(await client.WaitForAsync<TrackMessage>(m => Shown(m).Vouchers == 2));   // after its first day began: the week's vouchers
        (first.Name, first.PointsName, first.Points, first.Max, first.VoucherName, first.Missed, first.ResetsAt).ShouldBe(("DTR", "KPI Points", 0, 100, "PTO Voucher", null, WednesdayNoon));
        first.Entries.Select(e => (e.Quest, e.Points, e.Done)).ShouldBe([("quest.dtr_time_in", 25, false), ("quest.dtr_coffee_run", 25, false), ("quest.dtr_clear_inbox", 25, false), ("quest.dtr_upgrade", 10, false),
            ("quest.dtr_duo_check_in", 5, false), ("quest.dtr_dungeon_run", 10, false)]);   // T-1019: the fifth entry; T-1020: the sixth, and the upgrade's 25 became 10, 5 and 10
        first.Milestones.Select(m => (m.Points, m.Claimed)).ShouldBe([(25, false), (50, false), (75, false), (100, false)]);
        var raw = string.Join("\n", client.Messages.OfType<TrackMessage>().Select(m => System.Text.Encoding.UTF8.GetString(Game.Server.Net.ProtocolJson.ToBytes(m))));
        raw.ShouldNotContain("item.", customMessage: "what a chest holds is the server's");
        raw.ShouldNotContain("reward");

        await client.SendAsync(new TrackClaimMessage(Dtr, 25));
        var refused = await client.WaitForAsync<RejectedMessage>(m => m.Intent == MessageTypes.TrackClaim);
        refused.Reason.ShouldBe(TrackReasons.NotEnoughPoints);
        await client.SendAsync(new TrackClaimMessage(Dtr, 0, Voucher: true));
        (await client.WaitForAsync<RejectedMessage>(m => m.Intent == MessageTypes.TrackClaim && m.Reason != TrackReasons.NotEnoughPoints)).Reason.ShouldBe(TrackReasons.NoMissedDay);
        await client.SendAsync(new TrackClaimMessage("track.none", 25));
        (await client.WaitForAsync<RejectedMessage>(m => m.Reason == TrackReasons.UnknownTrack)).Intent.ShouldBe(MessageTypes.TrackClaim);
        Shown(client.Messages.OfType<TrackMessage>().Last()).Milestones.ShouldAllBe(m => !m.Claimed);
    }

    [Fact]
    public async Task A_server_without_a_calendar_still_sends_the_checklist()
    {
        await using var rig = await GatewayRig.StartAsync();   // the wall time is never set: no day, no reset, no vouchers

        var client = await rig.JoinAsync("nocalendar");

        var shown = Shown(await client.WaitForAsync<TrackMessage>());
        (shown.Points, shown.Vouchers, shown.ResetsAt).ShouldBe((0, 0, null));
    }

    [Fact]
    public async Task A_claim_pays_into_the_bag_and_a_logout_and_login_find_the_day_as_it_was()
    {
        var characters = new MemoryCharacterStore();
        await using var rig = await GatewayRig.StartAsync(accounts: new AccountRigOptions(new MemoryAccountStore(), new FakeHasher(), new AccountLimits(), new FakeTime())
        {
            Characters = characters, SaveOptions = SaveRig.Fast with { LoginWaitMs = 2_000, ShutdownWaitMs = 5_000 },
        });
        rig.Time.Advance(Tuesday);
        var ada = (await rig.Accounts!.RegisterAsync("ada", ServiceRig.Password, "a", default)).Value!.Token;
        var lyra = (await rig.Accounts.CreateAsync(ada, "Lyra", default)).Value!.Id;
        var first = await rig.PlayAsync(ada, lyra);
        await first.WaitForAsync<TrackMessage>(m => Shown(m).Vouchers == 2);
        var currency = first.Messages.OfType<InventoryMessage>().First().Currency;

        // One task's points, as the track system writes them on a completed daily quest (the quests themselves are played in TrackServerTests).
        rig.Progressions.TryGet(new EntityId(first.Id), out var state).ShouldBeTrue();
        state.Tracks[Dtr].Points = 25;
        await first.SendAsync(new TrackClaimMessage(Dtr, 25));

        var claimed = Shown(await first.WaitForAsync<TrackMessage>(m => Shown(m).Milestones[0].Claimed));
        (claimed.Points, claimed.Vouchers).ShouldBe((25, 2));
        var paid = await first.WaitForAsync<InventoryChangedMessage>(m => m.Cause == InventoryChanges.Quest);
        paid.Currency.ShouldBe(currency + 20);
        await first.SendAsync(new TrackClaimMessage(Dtr, 25));
        (await first.WaitForAsync<RejectedMessage>(m => m.Intent == MessageTypes.TrackClaim)).Reason.ShouldBe(TrackReasons.AlreadyClaimed);

        await first.SendAsync(new LogoutMessage());
        (await first.WaitForByeAsync()).ShouldBe(ByeReasons.Logout);
        await Poll.UntilAsync(() => characters.StateOf(Guid.Parse(lyra)), s => s?.Tracks.Any(t => t.TrackId == Dtr && t.Claimed.Count == 1) == true, "the logout's save landing");
        var saved = characters.StateOf(Guid.Parse(lyra)).ShouldNotBeNull();
        var track = saved.Tracks.Single(t => t.TrackId == Dtr);
        (track.Points, track.Vouchers, track.Pending).ShouldBe((25, 2, null));
        track.Claimed.ShouldBe([25]);
        saved.DailyQuestDay.ShouldBe(track.Day);

        var second = await rig.PlayAsync(ada, lyra);
        var back = Shown(await second.WaitForAsync<TrackMessage>());
        (back.Points, back.Vouchers, back.Missed).ShouldBe((25, 2, null));
        back.Milestones.Select(m => m.Claimed).ShouldBe([true, false, false, false]);
        second.Messages.OfType<InventoryMessage>().First().Currency.ShouldBe(currency + 20, "paid once, and kept");

        // The next game day begins while it plays: the day starts over, and yesterday is the missed day a voucher can make up for.
        rig.Time.Advance(WednesdayNoon);
        var next = Shown(await second.WaitForAsync<TrackMessage>(m => Shown(m).ResetsAt == WednesdayNoon + Cal.Day));
        (next.Points, next.Missed, next.Vouchers).ShouldBe((0, 25, 2));
        next.Milestones.ShouldAllBe(m => !m.Claimed);
    }
}
