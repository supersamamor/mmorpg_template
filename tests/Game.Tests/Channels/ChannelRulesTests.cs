using Game.Content.Validation;
using Game.Server.World.Channels;
using Game.Shared.Definitions;
using Game.Shared.World;
using Game.Tests.Guards;
using Game.Tests.World;
using Xunit.Abstractions;

namespace Game.Tests.Channels;

/// <summary>
/// T-1025 without a world: the pure arrival rule (<see cref="ChannelRules.Choose"/>), what the load checks refuse of a <c>channels</c> block and of the
/// <c>channels</c> section of <c>balance.yaml</c>, and what the sample content sets.
/// </summary>
public sealed class ChannelRulesTests(ITestOutputHelper output)
{
    private static ChannelLoad[] Open(params (int Number, int Players)[] channels) => channels.Select(c => new ChannelLoad(c.Number, c.Players)).ToArray();

    public static TheoryData<string, (int, int)[], int[], int> Arrivals => new()
    {
        { "an empty hub: channel 1", [(1, 0)], [], 1 },
        { "room on the only channel", [(1, 2)], [], 1 },
        { "the only channel is full: a new one", [(1, 3)], [], ChannelRules.OpenNew },
        { "the fullest with room, so channels fill before another opens", [(1, 1), (2, 2), (3, 0)], [], 2 },
        { "the lower number of two equally full", [(1, 1), (2, 3), (3, 1)], [], 1 },
        { "a full channel is passed over for one with room", [(1, 3), (2, 0)], [], 2 },
        { "all full and one more may open", [(1, 3), (2, 3)], [], ChannelRules.OpenNew },
        { "all full and no more may open: the least full", [(1, 4), (2, 3), (3, 5)], [], 2 },
        { "all full and equal: the lowest number", [(1, 3), (2, 3), (3, 3)], [], 1 },
        { "a preferred channel with room before a fuller one", [(1, 2), (2, 1)], [2], 2 },
        { "the first preferred channel that has room", [(1, 3), (2, 1), (3, 2)], [1, 2, 3], 2 },
        { "a preferred channel that is full: the fill rule", [(1, 3), (2, 1), (3, 2)], [1], 3 },
        { "a preferred channel that is not open is passed over", [(1, 2), (3, 1)], [2], 1 },
        { "a preferred channel never opens a new one by itself", [(1, 3), (2, 3)], [2], ChannelRules.OpenNew },
        { "the loads may come in any order", [(3, 1), (1, 1), (2, 2)], [], 2 },
    };

    [Theory]
    [MemberData(nameof(Arrivals))]
    public void An_arrival_goes_where_the_rule_says(string what, (int, int)[] open, int[] preferred, int expected) =>
        ChannelRules.Choose(Open(open), capacity: 3, max: 3, preferred).ShouldBe(expected, what);

    [Fact]
    public void A_new_channel_gets_the_lowest_free_number_from_2_and_the_rule_needs_channel_1()
    {
        ChannelRules.NextNumber(Open((1, 3))).ShouldBe(2);
        ChannelRules.NextNumber(Open((1, 3), (2, 3), (3, 3))).ShouldBe(4);
        ChannelRules.NextNumber(Open((1, 3), (3, 3))).ShouldBe(2, "a closed channel's number is given again");
        ChannelRules.NextNumber(Open((3, 3), (2, 1), (1, 3))).ShouldBe(4);
        Should.Throw<ArgumentException>(() => ChannelRules.Choose([], 3, 3, []));
        ChannelRules.HasRoom(2, 3).ShouldBeTrue();
        ChannelRules.HasRoom(3, 3).ShouldBeFalse();
    }

    // ---- content -------------------------------------------------------------------------------------------------------------------------------

    private const string Plaza = "maps/starter_meadow.yaml", AfterHours = "maps/after_hours_floor.yaml", Trial = "maps/coffee_break.yaml";

    public static TheoryData<string, string, string, string, string> BadBlocks => new()
    {
        { "room for nobody", Plaza, "  players: 60", "  players: 0", "channels.players" },
        { "more than a channel may hold", Plaza, "  players: 60", "  players: 1001", "channels.players" },
        { "one channel is no choice", Plaza, "  max: 6", "  max: 1", "channels.max" },
        { "more channels than a server runs", Plaza, "  max: 6", "  max: 21", "channels.max" },
        { "channels on a party dungeon", AfterHours, "instance: party", "instance: party\nchannels:\n  players: 5\n  max: 2", "channels" },
        { "channels on a duo's map", Trial, "instance: duo", "instance: duo\nchannels:\n  players: 2\n  max: 2", "channels" },
    };

    [Theory]
    [MemberData(nameof(BadBlocks))]
    public void What_a_channels_block_gets_wrong_is_an_error_at_load_with_its_file_and_path(string what, string file, string from, string to, string path)
    {
        using var temp = new GuardTempContent();
        temp.Edit(file, from, to);
        var issue = temp.Validate().Issues.Where(i => i.Severity == ValidationSeverity.Error && i.Code == ValidationCodes.MapRuleInvalid && i.Path == path).ToList();
        issue.Count.ShouldBe(1, what);
        issue[0].File.ShouldBe(file, what);
    }

    [Theory]
    [InlineData("switch_cooldown_seconds: 30", "switch_cooldown_seconds: -1", "channels.switch_cooldown_seconds")]
    [InlineData("switch_cooldown_seconds: 30", "switch_cooldown_seconds: 86401", "channels.switch_cooldown_seconds")]
    [InlineData("empty_close_seconds: 300", "empty_close_seconds: 0", "channels.empty_close_seconds")]
    [InlineData("empty_close_seconds: 300", "empty_close_seconds: 86401", "channels.empty_close_seconds")]
    [InlineData("remember_seconds: 1800", "remember_seconds: -1", "channels.remember_seconds")]
    [InlineData("remember_seconds: 1800", "remember_seconds: 86401", "channels.remember_seconds")]
    public void Channel_times_out_of_range_are_errors(string from, string to, string path)
    {
        using var temp = new GuardTempContent();
        temp.Edit("balance.yaml", from, to);
        var issue = temp.Validate().Issues.Single(i => i.Code == ValidationCodes.BalanceRange);
        (issue.File, issue.Path).ShouldBe(("balance.yaml", path));
    }

    [Fact]
    public void The_sample_content_runs_its_two_hubs_as_channels_and_nothing_else()
    {
        var db = TestGrids.SampleContent;
        var channels = ChannelContent.From(db);

        channels.MapIds.OrderBy(id => id, StringComparer.Ordinal).ShouldBe(["map.office_floor", "map.starter_meadow"]);
        foreach (var map in channels.MapIds)
        {
            channels.TryGet(map, out var spec).ShouldBeTrue();
            (spec.Players, spec.Max).ShouldBe((60, 6));
            spec.Players.ShouldBeGreaterThanOrEqualTo(db.Balance.Aoi.MaxVisible, "a full channel fills a phone's view, so little is cut");
        }
        channels.TryGet("map.skywalk", out _).ShouldBeFalse();
        (channels.SwitchCooldownMs, channels.EmptyCloseTicks, channels.RememberMs).ShouldBe((30_000, 3_000, 1_800_000));
        ChannelContent.None.MapIds.ShouldBeEmpty();
    }

    [Fact]
    public void Content_that_was_not_validated_is_refused_when_the_server_builds_it()
    {
        var bad = ChannelKit.Build(hub: m => m with { Channels = new MapChannelsDef { Players = 0, Max = 3 } });
        Should.Throw<ArgumentException>(() => ChannelContent.From(bad)).Message.ShouldContain("channels.players");
        var slow = ChannelKit.Build(balance: b => b with { Channels = b.Channels with { EmptyCloseSeconds = 0 } });
        Should.Throw<ArgumentException>(() => ChannelContent.From(slow)).Message.ShouldContain("channels.empty_close_seconds");
    }

    [Fact]
    public void What_a_channel_of_the_real_plaza_costs_to_open_and_what_the_list_weighs_on_the_wire()
    {
        // The game's own content with the plaza at one character a channel: the second and third login each open a channel (a full copy of the map: its
        // systems, its monsters and its NPCs after the first ticks). Printed for ARCHITECTURE §5.3.3; the bound is loose, this is not a budget test.
        var rig = new ChannelRig(GatewayChannelTests.Content(players: 1, max: 6));
        var plaza = rig.Rig.Content.Balance.NewCharacter.StartMapId;
        var start = new Game.Shared.World.GridCell(rig.Rig.Content.Balance.NewCharacter.StartX, rig.Rig.Content.Balance.NewCharacter.StartY);
        rig.Join(at: start, map: plaza);
        var times = new List<double>();
        for (var i = 0; i < 4; i++)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            rig.Join(at: start, map: plaza);
            times.Add(clock.Elapsed.TotalMilliseconds);
        }
        var channels = rig.World.ChannelsOf(plaza);
        channels.Count.ShouldBe(5);
        rig.World.TryGetChannel(plaza, 5, out var last).ShouldBeTrue();
        var entities = last!.Entities.Count;
        var message = new Game.Shared.Protocol.ChannelsMessage(plaza, 2, 60, 30,
            Enumerable.Range(1, 6).Select(n => new Game.Shared.Protocol.ChannelRecord(n, 60, 4, n == 2)).ToArray());
        var bytes = Game.Server.Net.ProtocolJson.ToBytes(message).Length;
        output.WriteLine($"opening a channel of {plaza} with its first two ticks: {string.Join(", ", times.Select(t => t.ToString("0.0")))} ms; {entities} entities in the new channel; " +
                         $"a channels message of six full channels with party and duo marks: {bytes} bytes");
        times.Max().ShouldBeLessThan(2_000);
        bytes.ShouldBeLessThan(400);
    }
}
