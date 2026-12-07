using Game.Server.Calendar;
using Game.Shared.Protocol;
using Game.Tests.Calendar;
using Game.Tests.World;

namespace Game.Tests.Network;

/// <summary>
/// T-1015 on the real stack: a client is sent the live events that are on with its first view and whenever the list changes, and hears a start and an end once, as an
/// <c>announcement</c> of kind <c>event</c>. What it is sent is names, words and end times: no bonus number.
/// </summary>
public class GatewayEventsTests
{
    private const string Night = "event.night_differential";
    // November since T-1018: in December the Pamasko Rush is on as well, and these tests are about the night differential alone.
    private static readonly long Evening = Cal.Mnl(2026, 11, 8, 21);
    private static readonly long AtNight = Cal.Mnl(2026, 11, 8, 23);
    private static readonly long Morning = Cal.Mnl(2026, 11, 9, 6);

    [Fact]
    public async Task A_client_that_joins_by_day_is_told_that_no_event_is_on()
    {
        await using var rig = await GatewayRig.StartAsync(setupWorld: world => world.ShouldNotBeNull());
        rig.Time.Advance(Cal.Mnl(2026, 11, 8, 10));

        var client = await rig.JoinAsync("dayshift");

        (await client.WaitForAsync<EventsMessage>()).Events.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_server_without_a_calendar_sends_an_empty_list()
    {
        await using var rig = await GatewayRig.StartAsync();   // the wall time is never set: the calendar stays unknown

        var client = await rig.JoinAsync("nocalendar");

        (await client.WaitForAsync<EventsMessage>()).Events.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_client_that_joins_at_night_gets_the_night_differential_with_its_end_and_hears_it_end_once()
    {
        GatewayRig? started = null;
        var said = 0;
        await using var rig = await GatewayRig.StartAsync(setupWorld: world => _ = new LiveEventAnnouncer(world, m =>
        {
            Interlocked.Increment(ref said);
            return started!.Gateway.Announce(m);
        }));
        started = rig;
        rig.Time.Advance(AtNight);
        var night = TestGrids.SampleContent.LiveEvents.Get(Night);

        var client = await rig.JoinAsync("graveyard");

        var first = await client.WaitForAsync<EventsMessage>();
        first.Events.ShouldBe([new ActiveEventRecord(Night, night.Name, night.Description, Morning)]);
        client.Messages.OfType<AnnouncementMessage>().ShouldBeEmpty("it was on before the client came: the list says so, nobody announces it");

        rig.Time.Advance(Morning);

        (await client.WaitForAsync<EventsMessage>(m => m.Events.Count == 0)).Events.ShouldBeEmpty();
        var announced = await client.WaitForAsync<AnnouncementMessage>();
        (announced.Kind, announced.Text, announced.InSeconds).ShouldBe((AnnouncementKinds.Event, night.EndAnnouncement, null));
        await Task.Delay(400);   // every instance has raised its own end by now
        client.Messages.OfType<AnnouncementMessage>().Count().ShouldBe(1, "one announcement for the whole world, not one per map");
        Volatile.Read(ref said).ShouldBe(1);
    }

    [Fact]
    public async Task A_client_that_is_playing_when_the_night_begins_gets_the_new_list_and_the_announcement()
    {
        GatewayRig? started = null;
        await using var rig = await GatewayRig.StartAsync(setupWorld: world => _ = new LiveEventAnnouncer(world, m => started!.Gateway.Announce(m)));
        started = rig;
        rig.Time.Advance(Evening);
        var night = TestGrids.SampleContent.LiveEvents.Get(Night);
        var client = await rig.JoinAsync("overtime");
        (await client.WaitForAsync<EventsMessage>()).Events.ShouldBeEmpty();

        rig.Time.Advance(Cal.Mnl(2026, 11, 8, 22));

        var list = await client.WaitForAsync<EventsMessage>(m => m.Events.Count == 1);
        list.Events.Single().ShouldBe(new ActiveEventRecord(Night, night.Name, night.Description, Morning));
        (await client.WaitForAsync<AnnouncementMessage>()).Text.ShouldBe(night.StartAnnouncement);
        var raw = string.Join("\n", client.Messages.OfType<EventsMessage>().Select(m => System.Text.Encoding.UTF8.GetString(Game.Server.Net.ProtocolJson.ToBytes(m))));
        raw.ShouldNotContain("percent");
    }
}
