using Game.Server.World;
using Game.Server.World.Admin;
using Game.Server.World.Channels;
using Game.Server.World.Vending;
using Game.Shared.Items;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Tests.Channels;

/// <summary>
/// T-1050: staff move a character to another channel by the rules of a player's own switch, through the real pipeline (<see cref="ChannelRig"/>: two characters a channel,
/// three channels). A move is the player's switch; a refusal comes back in "Admin errors" terms and the player is told nothing.
/// </summary>
public sealed class StaffChannelMoveTests
{
    private static async Task<AdminStepResult> MoveAsync(ChannelRig rig, EntityId who, int channel)
    {
        var move = new StaffChannelMove(who, AdminActions.MoveCharacterChannel, channel);
        rig.Rig.Send(move);
        rig.Rig.Ticks(3);
        move.Done.IsCompleted.ShouldBeTrue("the move is decided in the tick it runs");
        return await move.Done;
    }

    [Fact]
    public async Task A_move_goes_to_the_same_cell_of_the_other_channel_and_starts_the_cooldown_as_a_switch_does()
    {
        var rig = new ChannelRig();
        var p = rig.Join(3);                     // 1:2 2:1
        var player = p[0];
        rig.Rig.Get(player).Cell = new GridCell(7, 7);
        rig.Clock.NowMilliseconds = 1_000_000;

        var moved = await MoveAsync(rig, player, 2);

        moved.Error.ShouldBeNull();
        (moved.Values["map"], moved.Values["from_channel"], moved.Values["to_channel"]).ShouldBe((ChannelKit.Hub, 1, 2));
        rig.Channel(player).ShouldBe(2);
        rig.Rig.Get(player).Cell.ShouldBe(new GridCell(7, 7));
        rig.Loads().ShouldBe("1:1 2:2");
        rig.Rig.Of<ChannelSwitched>().ShouldHaveSingleItem().ShouldBe(new ChannelSwitched(player, ChannelKit.Hub, 1, 2), "the player is told, as of its own switch");
        rig.Rig.Get(player).ChannelReadyAtMs.ShouldBe(1_030_000);
    }

    [Fact]
    public async Task A_move_is_refused_by_each_of_the_switch_rules_and_the_player_is_told_nothing()
    {
        var rig = new ChannelRig();
        var p = rig.Join(5);                     // 1:2 2:2 3:1
        var player = p[4];

        (await MoveAsync(rig, player, 4)).Error.ShouldBe(AdminErrors.UnknownChannel);
        (await MoveAsync(rig, player, 3)).Error.ShouldBe(AdminErrors.SameChannel);
        (await MoveAsync(rig, player, 1)).Error.ShouldBe(AdminErrors.ChannelFull);

        rig.Rig.Get(player).InCombatUntilMs = rig.ChannelInstance(3).TickNumber * 100 + 5_000;
        (await MoveAsync(rig, player, 1)).Error.ShouldBe(AdminErrors.InCombat, "a fight is checked before the channel");
        rig.Rig.Get(player).InCombatUntilMs = 0;
        rig.Rig.Get(player).Dead = true;
        (await MoveAsync(rig, player, 1)).Error.ShouldBe(AdminErrors.Dead);
        rig.Rig.Get(player).Dead = false;

        rig.Rig.Of<ChannelRefused>().ShouldBeEmpty("the player did not ask: it is told nothing of staff's refusals");
        rig.Rig.Of<ChannelsShown>().ShouldBeEmpty();
        (rig.Channel(player), rig.Rig.Get(player).ChannelReadyAtMs).ShouldBe((3, 0L), "nothing changed, no cooldown");
        rig.Loads().ShouldBe("1:2 2:2 3:1");

        (await MoveAsync(rig, player, 2)).Error.ShouldBe(AdminErrors.ChannelFull);
        rig.Leave(p[2]);                         // a place on channel 2
        (await MoveAsync(rig, player, 2)).Error.ShouldBeNull();
        (await MoveAsync(rig, player, 3)).Error.ShouldBe(AdminErrors.OnCooldown, "the cooldown holds for staff too");
    }

    [Fact]
    public async Task A_stall_owner_is_not_moved_and_a_map_without_channels_says_so()
    {
        var rig = new ChannelRig();
        var p = rig.Join(3);
        var seller = p[0];
        rig.Rig.Get(seller).Cell = ChannelKit.StallCell;
        rig.Rig.Get(seller).OpenService = ServiceIds.Vending;
        rig.Rig.Get(seller).ServiceBySkill = true;
        rig.Rig.Send(new OpenStall(seller, StallSigns.General, [new StallOffer(rig.Put(seller, ChannelKit.Blade), 1, 50)]));
        rig.Rig.Ticks(2);
        rig.Rig.Get(seller).IsVending.ShouldBeTrue();

        (await MoveAsync(rig, seller, 2)).Error.ShouldBe(AdminErrors.StallOpen);
        rig.Channel(seller).ShouldBe(1);

        rig.ToField(p[1]);
        (await MoveAsync(rig, p[1], 1)).Error.ShouldBe(AdminErrors.NotChanneled);
    }

    [Fact]
    public void Every_channel_reason_a_move_can_meet_has_its_admin_error()
    {
        foreach (var reason in ChannelReasons.All.Ordered.Where(r => r != ChannelReasons.RateLimited))
        {
            var error = ChannelSystem.AdminErrorOf(reason);
            AdminErrors.All.Contains(error).ShouldBeTrue(reason);
            error.ShouldBe(reason, "the same words");
        }
    }
}
