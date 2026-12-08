using Game.Server.Duo;
using Game.Server.Party;
using Game.Server.World;
using Game.Server.World.Duo;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Tests.Calendar;

namespace Game.Tests.Network;

/// <summary>
/// T-1019 on the real stack (sockets, instances on their own threads, the duo service over its memory store, as a server without a database runs it): two dev logins
/// are told what a card may say, one stores a card and is found on the discover list, the other asks and is accepted, a teleport below its level is refused by the
/// tick, a check-in gives the bond its affinity and completes nothing it should not, and Break Bond frees both at once.
/// </summary>
[Collection(TimingCollection.Name)]
public class GatewayDuoTests
{
    private static readonly long Tuesday = Cal.Mnl(2026, 11, 10, 10);   // no schedule of the sample content is on: no affinity bonus

    private static async Task<(GatewayRig Rig, DuoService Duo)> StartAsync()
    {
        var rig = await GatewayRig.StartAsync();
        rig.Time.Advance(Tuesday);
        var calendar = Game.Content.Calendar.CalendarCompiler.Compile(rig.Content);
        var duo = new DuoService(DuoContent.From(rig.Content), new DuoOptions { PulseMs = 100 }, new MemoryDuoStore(), rig.Duos, new GatewayPartyDirectory(rig.Gateway, null),
            i => rig.Gateway.Enqueue(i) == EnqueueResult.Accepted, rig.TickClock, () => rig.Time.TryGet(out var utcMs) ? calendar.GameDay(utcMs) : 0, TimeProvider.System, rig.Log);
        rig.Gateway.Duo = duo;
        duo.Start();
        return (rig, duo);
    }

    [Fact]
    public async Task Two_clients_find_each_other_bond_check_in_and_break_and_the_tick_refuses_what_the_level_has_not_unlocked()
    {
        var (rig, duo) = await StartAsync();
        await using var _ = rig;
        await using var __ = duo;
        var rules = rig.Content.Balance.Duo;

        var ada = await rig.JoinAsync("ada");
        var bo = await rig.JoinAsync("bo");
        var options = await ada.WaitForAsync<DuoProfileMessage>();
        (options.Playstyles.Count, options.Shifts.Count, options.Voices.Count, options.Tags.Count, options.MaxTags, options.Card.Looking)
            .ShouldBe((rules.Playstyles.Count, rules.Shifts.Count, rules.Voices.Count, rules.Tags.Count, rules.MaxTags, false));
        var alone = await ada.WaitForAsync<DuoMessage>();
        (alone.Partner, alone.Cap, alone.Unlocks.Count).ShouldBe((null, rules.Affinity.DailyCap, 3));
        alone.Unlocks.Select(u => (u.Kind, u.Name, u.Unlocked)).ShouldBe(
            [(DuoUnlocks.ExpStatus, "Tandem", false), (DuoUnlocks.Teleport, "Sabay Uwi", false), (DuoUnlocks.Revive, "Duo Revive", false)]);

        // A card is option ids; anything else is refused and changes nothing.
        await ada.SendAsync(new DuoCardMessage(new DuoCardRecord("playstyle.chill", "call me maybe", null, [], true)));
        (await ada.WaitForAsync<DuoRefusedMessage>()).Reason.ShouldBe(DuoReasons.InvalidCard);
        await ada.SendAsync(new DuoCardMessage(new DuoCardRecord("playstyle.chill", "shift.night", "voice.sometimes", ["dept.it"], true)));
        var stored = (await ada.WaitForAsync<DuoProfileMessage>(m => m.Card.Looking)).Card;
        (stored.Playstyle, stored.Shift, stored.Voice).ShouldBe(("playstyle.chill", "shift.night", "voice.sometimes"));

        await bo.SendAsync(new DuoDiscoverMessage(0));
        var entry = (await bo.WaitForAsync<DuoListMessage>()).Entries.ShouldHaveSingleItem();
        (entry.Id, entry.Name, entry.Card.Playstyle).ShouldBe((ada.Id, "ada", "playstyle.chill"));
        entry.Card.Tags.ShouldBe(["dept.it"]);

        await bo.SendAsync(new DuoAskMessage(null, entry.Id));
        var asked = await ada.WaitForAsync<DuoAskedMessage>();
        (asked.From, asked.Name).ShouldBe((bo.Id, "bo"));
        await ada.SendAsync(new DuoAnswerMessage(true));
        var bonded = await bo.WaitForAsync<DuoMessage>(m => m.Partner is not null);
        (bonded.Partner!.Name, bonded.Partner.Id, bonded.Partner.Online, bonded.Level, bonded.LevelName, bonded.Affinity).ShouldBe(("ada", ada.Id, true, 1, rules.Levels[0].Name, 0L));
        (await ada.WaitForAsync<DuoMessage>(m => m.Partner is not null)).Partner!.Name.ShouldBe("bo");

        // The tick decides what a level has unlocked.
        await ada.SendAsync(new DuoTeleportMessage());
        var locked = await ada.WaitForAsync<DuoRefusedMessage>(m => m.Intent == MessageTypes.DuoTeleport);
        locked.Reason.ShouldBe(DuoReasons.Locked);
        await bo.SendAsync(new DuoReviveMessage());
        (await bo.WaitForAsync<DuoRefusedMessage>(m => m.Intent == MessageTypes.DuoRevive)).Reason.ShouldBe(DuoReasons.Locked);

        // Both stand where new characters start: near each other.
        await ada.SendAsync(new DuoCheckInMessage());
        var checkedIn = await bo.WaitForAsync<DuoMessage>(m => m.CheckedIn);
        (checkedIn.Affinity, checkedIn.Today, checkedIn.Level).ShouldBe((rules.Affinity.CheckIn, rules.Affinity.CheckIn, 1));
        (await ada.WaitForAsync<DuoNoticeMessage>(m => m.Notice == DuoNotices.CheckedIn)).Name.ShouldBe("bo");

        await bo.SendAsync(new DuoBreakMessage());
        (await ada.WaitForAsync<DuoNoticeMessage>(m => m.Notice == DuoNotices.Broken)).Name.ShouldBe("bo");
        var free = await ada.WaitForAsync<DuoMessage>(m => m.Partner is null && m.RebondMs > 0);
        free.RebondMs.ShouldBeLessThanOrEqualTo(rules.RebondCooldownMs);
        await ada.SendAsync(new DuoAskMessage("bo", null));
        var wait = await ada.WaitForAsync<DuoRefusedMessage>(m => m.Intent == MessageTypes.DuoAsk);
        (wait.Reason, wait.RetryAfterSeconds > 0).ShouldBe((DuoReasons.Cooldown, true));
        rig.Duos.Any.ShouldBeFalse();
    }

    [Fact]
    public async Task A_server_without_the_duo_service_ignores_duo_messages()
    {
        await using var rig = await GatewayRig.StartAsync();
        var client = await rig.JoinAsync("solo");
        await client.SendAsync(new DuoCheckInMessage());
        await client.SendAsync(new DuoDiscoverMessage(0));
        await client.SendAsync(new PingMessage(7));
        (await client.WaitForAsync<PongMessage>()).Seq.ShouldBe(7);
        client.Messages.OfType<DuoRefusedMessage>().ShouldBeEmpty();
        client.Messages.OfType<DuoListMessage>().ShouldBeEmpty();
    }
}
