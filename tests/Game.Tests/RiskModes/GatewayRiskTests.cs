using Game.Server.World;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Network;

namespace Game.Tests.RiskModes;

/// <summary>
/// T-1023 on the real server stack (sockets, instances on their own threads, the real content): a client is told the game's modes with its first view, a toggle
/// goes to the tick and its answer comes back to its owner alone, and a refusal says which intent and why.
/// </summary>
[Collection(TimingCollection.Name)]
public sealed class GatewayRiskTests
{
    private const string Overtime = "risk_mode.overtime";

    [Fact]
    public async Task The_owner_is_told_its_modes_a_refused_switch_and_the_mode_going_on_and_nobody_else_is()
    {
        await using var rig = await GatewayRig.StartAsync();
        var ada = await rig.JoinAsync("ada");
        var bob = await rig.JoinAsync("bob");

        // With the first view: the modes there are, nothing on, an empty pouch. Words only: no percent, no interval.
        var first = await ada.WaitForAsync<RiskMessage>();
        (first.On, first.CooldownMs, first.PouchSlots, first.Pouch.Count, first.Notice).ShouldBe((null, 0, 20, 0, null));
        var mode = first.Modes.ShouldHaveSingleItem();
        (mode.Id, mode.Name, mode.PouchName).ShouldBe((Overtime, "Overtime", "Unbanked OT loot"));
        mode.RiskText.ShouldNotBeNullOrWhiteSpace();
        var bobFirst = bob.Messages.OfType<RiskMessage>().Count();

        // A new character stands in the safe zone: the switch is refused, as a rejection of that intent.
        await ada.SendAsync(new RiskToggleMessage(Overtime, true));
        var refused = await ada.WaitForAsync<RejectedMessage>(r => r.Intent == MessageTypes.RiskToggle);
        (refused.Reason, refused.Item).ShouldBe((RiskReasons.SafeZone, Overtime));

        // Outside it is taken.
        rig.World.Warp(new EntityId(ada.Id), rig.World.LocationOf(new EntityId(ada.Id))!, new GridCell(20, 12));
        await ada.WaitForAsync<SnapshotMessage>(s => s.Entities.Any(e => e.Id == ada.Id && e.Cell.Equals(new GridCell(20, 12))));
        await ada.SendAsync(new RiskToggleMessage(Overtime, true));
        var on = await ada.WaitForAsync<RiskMessage>(r => r.Notice == RiskNotices.On);
        (on.On, on.Pouch.Count).ShouldBe((Overtime, 0));
        on.CooldownMs.ShouldBeGreaterThan(0);

        await ada.SendAsync(new RiskToggleMessage("risk_mode.nowhere", false));
        (await ada.WaitForAsync<RejectedMessage>(r => r.Intent == MessageTypes.RiskToggle && r.Item == "risk_mode.nowhere")).Reason.ShouldBe(RiskReasons.NotOn);

        // A fresh view (a resync, a resume, a warp) says it again as it stands.
        await bob.SendAsync(new PingMessage(9));
        await bob.WaitForAsync<PongMessage>(p => p.Seq == 9);
        bob.Messages.OfType<RiskMessage>().Count().ShouldBe(bobFirst, "another player's mode is nobody else's message");
        bob.Messages.OfType<RejectedMessage>().ShouldNotContain(r => r.Intent == MessageTypes.RiskToggle);
    }
}
