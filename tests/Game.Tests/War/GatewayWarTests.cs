using Game.Server.Party;
using Game.Server.War;
using Game.Server.World.War;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Tests.Network;

namespace Game.Tests.War;

/// <summary>
/// T-1026 on the real server stack (sockets, instances on their own threads, the real content, the development guilds of <c>--war-dev-guilds</c>): a client asks
/// how the wars stand and is told the sample war; every refusal reaches its owner over the wire with its intent and reason; an attack on a player gets through
/// the gateway to the tick, which refuses it outside a war.
/// </summary>
[Collection(TimingCollection.Name)]
public sealed class GatewayWarTests
{
    private static async Task<(GatewayRig Rig, WarService Wars)> StartAsync()
    {
        var rig = await GatewayRig.StartAsync();
        var directory = new GatewayPartyDirectory(rig.Gateway, null);
        var guilds = MemoryWarGuilds.Parse("Night Owls=ada,bo;Day Shift=cy", directory, out var error);
        error.ShouldBeNull();
        var wars = new WarService(WarContent.From(rig.Content), new WarOptions { PulseMs = 50 }, rig.WarRoster, guilds!, directory,
            Game.Content.Calendar.CalendarCompiler.Compile(rig.Content), rig.Time, TimeProvider.System, rig.TickClock, rig.Log);
        rig.Gateway.War = wars;
        wars.Start();
        return (rig, wars);
    }

    [Fact]
    public async Task A_client_is_told_how_the_wars_stand_and_every_refusal_comes_back_with_its_reason()
    {
        var (rig, wars) = await StartAsync();
        await using var _ = rig;
        await using var __ = wars;
        var ada = await rig.JoinAsync("ada");
        var bo = await rig.JoinAsync("bo");
        var eve = await rig.JoinAsync("eve");

        await ada.SendAsync(new WarLookMessage());
        var seen = await ada.WaitForAsync<WarMessage>();
        (seen.Guild, seen.Leader).ShouldBe(("Night Owls", true), "the first name of a development guild leads it");
        var war = seen.Wars.ShouldHaveSingleItem();
        (war.Id, war.Name, war.MapName, war.Phase, war.TeamSize, war.Guilds, war.SignedUp, war.Match).ShouldBe(
            ("war.hostile_takeover", "Hostile Takeover", "The Boardroom Floor", WarPhases.Idle, 20, 0, false, null));
        await bo.SendAsync(new WarLookMessage());
        var member = await bo.WaitForAsync<WarMessage>();
        (member.Guild, member.Leader).ShouldBe(("Night Owls", false));
        await eve.SendAsync(new WarLookMessage());
        (await eve.WaitForAsync<WarMessage>()).Guild.ShouldBeNull();

        async Task<WarRefusedMessage> RefusedAsync(TestClient who, ClientMessage sent)
        {
            var before = who.Messages.OfType<WarRefusedMessage>().Count();
            await who.SendAsync(sent);
            await Poll.UntilAsync(() => who.Messages.OfType<WarRefusedMessage>().Count(), n => n > before, "the refusal of " + sent.Type);
            return who.Messages.OfType<WarRefusedMessage>().Last();
        }

        var closed = await RefusedAsync(ada, new WarSignUpMessage("war.hostile_takeover"));
        (closed.Intent, closed.Reason).ShouldBe((MessageTypes.WarSignUp, WarReasons.NotOpen));   // the rig's calendar is never set: no schedule is on
        (await RefusedAsync(bo, new WarSignUpMessage("war.hostile_takeover"))).Reason.ShouldBe(WarReasons.NotLeader);
        (await RefusedAsync(eve, new WarWithdrawMessage("war.hostile_takeover"))).Reason.ShouldBe(WarReasons.NoGuild);
        (await RefusedAsync(ada, new WarSignUpMessage("war.nothing"))).Reason.ShouldBe(WarReasons.UnknownWar);
        (await RefusedAsync(ada, new WarJoinMessage("war.hostile_takeover"))).Reason.ShouldBe(WarReasons.NotRunning);
        var leave = await RefusedAsync(ada, new WarLeaveMessage());
        (leave.Intent, leave.Reason).ShouldBe((MessageTypes.WarLeave, WarReasons.NotInside));
        rig.Log.Lines.Where(l => l.StartsWith("ERROR", StringComparison.Ordinal) && l.Contains("[war]", StringComparison.Ordinal)).ShouldBeEmpty();
    }

    [Fact]
    public async Task An_attack_on_a_player_reaches_the_tick_and_is_refused_there_outside_a_war()
    {
        await using var rig = await GatewayRig.StartAsync();
        var ada = await rig.JoinAsync("ada");
        var bo = await rig.JoinAsync("bo");
        await Poll.UntilAsync(() => ada.Seen(bo.Id) is not null, seen => seen, "the other player in view");
        await ada.SendAsync(new AttackMessage(bo.Id));
        var rejected = await ada.WaitForAsync<RejectedMessage>(r => r.Intent == MessageTypes.Attack);
        (rejected.Reason, rejected.Target).ShouldBe((AttackReasons.InvalidTarget, bo.Id), "combat's answer: the two are of one side");
        await ada.SendAsync(new AttackMessage(ada.Id));
        (await ada.WaitForAsync<RejectedMessage>(r => r.Intent == MessageTypes.Attack && r.Target == ada.Id)).Reason.ShouldBe(AttackReasons.InvalidTarget);
    }

    [Fact]
    public async Task A_server_without_wars_ignores_their_messages()
    {
        await using var rig = await GatewayRig.StartAsync();
        var ada = await rig.JoinAsync("ada");
        await ada.SendAsync(new WarLookMessage());
        await ada.SendAsync(new WarJoinMessage("war.hostile_takeover"));
        await ada.SendAsync(new PingMessage(7));
        (await ada.WaitForAsync<PongMessage>()).Seq.ShouldBe(7);
        ada.Messages.OfType<WarMessage>().ShouldBeEmpty();
        ada.Messages.OfType<WarRefusedMessage>().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("", "no guild given")]
    [InlineData("Night Owls", "is not Guild=Name,Name")]
    [InlineData("Night Owls=", "is not Guild=Name,Name")]
    [InlineData("A=ada;B=ada", "is in two guilds")]
    public void A_malformed_list_of_development_guilds_is_refused(string spec, string says)
    {
        MemoryWarGuilds.Parse(spec, new Game.Tests.Party.FakePartyDirectory(), out var error).ShouldBeNull();
        error.ShouldNotBeNull();
        error.ShouldContain(says);
    }

    [Fact]
    public void The_development_guilds_are_for_development_servers_without_a_database()
    {
        var options = Game.Server.Hosting.ServerOptions.Parse(["--war-dev-guilds", "A=ada;B=bo"], out var error);
        error.ShouldBeNull();
        options!.WarDevGuilds.ShouldBe("A=ada;B=bo");
        options.WarDevGuildProblems(development: true, database: false).ShouldBeEmpty();
        options.WarDevGuildProblems(development: false, database: false).ShouldHaveSingleItem().ShouldContain("development servers only");
        options.WarDevGuildProblems(development: true, database: true).ShouldHaveSingleItem().ShouldContain("without a database");
        Game.Server.Hosting.ServerOptions.Parse([], out _)!.WarDevGuildProblems(development: false, database: true).ShouldBeEmpty();
    }
}
