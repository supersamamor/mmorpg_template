using Game.Client.Core;
using Game.Client.Core.Channels;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Tests.Client;

/// <summary>T-1025's client side without the engine: the channel book holds only what the server said, forgets it on another map, and the words of the list.</summary>
public sealed class ChannelClientTests
{
    private const string Plaza = "map.starter_meadow";

    private static ChannelsMessage Message(int current, int cooldown = 0, string map = Plaza, params ChannelRecord[] channels) =>
        new(map, current, 60, cooldown, channels.Length > 0 ? channels : [new ChannelRecord(1, 60), new ChannelRecord(2, 12, 2, true)]);

    [Fact]
    public void The_book_shows_what_the_server_sent_counts_the_wait_from_the_servers_number_and_says_when_a_switch_went_through()
    {
        var book = new ChannelBook();
        (book.Channeled, book.Current, book.Channels.Count, book.CooldownLeft(5)).ShouldBe((false, 0, 0, 0d));

        book.Apply(Message(1), 100).ShouldBeFalse("the first list of a map is an arrival, not a switch");
        (book.Channeled, book.MapId, book.Current, book.Capacity).ShouldBe((true, Plaza, 1, 60));
        book.Channels.ShouldBe([new ChannelRecord(1, 60), new ChannelRecord(2, 12, 2, true)]);
        book.IsFull(book.Channels[0]).ShouldBeTrue();
        book.IsFull(book.Channels[1]).ShouldBeFalse();

        var version = book.Version;
        book.Apply(Message(1), 110).ShouldBeFalse("the same channel again: a look");
        book.Version.ShouldBeGreaterThan(version);

        book.Apply(Message(2, cooldown: 30), 120).ShouldBeTrue("another channel of the same map: the switch went through");
        book.Current.ShouldBe(2);
        book.CooldownLeft(120).ShouldBe(30);
        book.CooldownLeft(132.5).ShouldBe(17.5);
        book.CooldownLeft(500).ShouldBe(0);
    }

    [Fact]
    public void A_view_of_another_map_empties_the_book_and_a_view_of_the_same_map_keeps_it()
    {
        var book = new ChannelBook();
        book.Apply(Message(2), 0);

        book.OnView(Plaza);
        (book.Channeled, book.Current).ShouldBe((true, 2), "a resync, or a switch's fresh view of the same map");

        var version = book.Version;
        book.OnView("map.skywalk");
        (book.Channeled, book.MapId, book.Current, book.Capacity, book.Channels.Count).ShouldBe((false, null, 0, 0, 0));
        book.Version.ShouldBeGreaterThan(version);

        version = book.Version;
        book.OnView("map.thistle_hollow");
        book.Clear();
        book.Version.ShouldBe(version, "nothing to forget: nothing redraws");

        // Arriving on another channeled map is an arrival, whatever the number.
        book.Apply(Message(2), 0);
        book.OnView("map.office_floor");
        book.Apply(Message(1, map: "map.office_floor"), 0).ShouldBeFalse();
    }

    [Fact]
    public void Every_reason_has_words_and_the_rows_say_how_full_and_who_is_there()
    {
        var fallback = UiText.ChannelRefused("something_new");
        foreach (var reason in ChannelReasons.All.Ordered) UiText.ChannelRefused(reason).ShouldNotBe(fallback, reason);
        fallback.ShouldNotBeNullOrWhiteSpace();

        UiText.ChannelName(2).ShouldBe("Channel 2");
        UiText.ChannelLoad(41, 60).ShouldBe("41 / 60 players");
        UiText.ChannelLoad(1, 60).ShouldBe("1 / 60 players", "of sixty: the count is of the channel's places");
        UiText.ChannelFriends(0, false).ShouldBeEmpty();
        UiText.ChannelFriends(1, false).ShouldBe("1 party member");
        UiText.ChannelFriends(3, false).ShouldBe("3 party members");
        UiText.ChannelFriends(0, true).ShouldBe("Your duo partner");
        UiText.ChannelFriends(2, true).ShouldBe("2 party members and your duo partner");
        UiText.ChannelStatus(2, 0).ShouldBe("You are on channel 2.");
        UiText.ChannelStatus(2, 12).ShouldBe("You are on channel 2. You can switch again in 12 s.");
        UiText.ChannelNotice(3).ShouldBe("You are on channel 3 now.");
    }
}
