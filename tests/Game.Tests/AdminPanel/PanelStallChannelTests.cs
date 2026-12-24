using System.Text.Json;
using Game.Admin.Api;
using Game.Server.Admin;
using Game.Shared.Vocabulary;
using Game.Tests.World;

namespace Game.Tests.AdminPanel;

/// <summary>
/// T-1050: the stalls pages, the channels on the Server page, a character's place, and the close_stall and move_character_channel forms, against a fake server that
/// lists the commands with the real server's lowest roles: every role sees the pages, only a role that may run a command sees its button, a command is sent once as
/// confirmed, and refusals are in words.
/// </summary>
public class PanelStallChannelTests
{
    private static readonly Guid AccountId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid CharacterId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly string MapId = TestGrids.SampleContent.Maps.All.First().Id;
    private static readonly string JobId = TestGrids.SampleContent.Jobs.All.First().Id;
    private static readonly string ItemId = TestGrids.SampleContent.Items.All.First().Id;

    private static string CommandList => JsonSerializer.Serialize(new
    {
        commands = AdminCommandTable.LowestRole.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => new { action = c.Key, lowest_role = c.Value }),
        read_role = "support",
        roles = StaffRoles.All.Ordered,
    });

    private static string Row => $$"""{"character_id":"{{CharacterId}}","name":"Lyra","map_id":"{{MapId}}","channel":2,"stall":17,"sign":"supplies","items":1,"owner_online":false}""";

    private static string Character(bool stallOpen)
    {
        var open = stallOpen ? "true" : "false";
        return $$$"""{"character":{"id":"{{{CharacterId}}}","account_id":"{{{AccountId}}}","slot":0,"name":"Lyra","job_id":"{{{JobId}}}","created_at":"2026-11-02T10:00:00Z","deleted_at":null,"online":true},"state":null,"place":{"map_id":"{{{MapId}}}","channel":2,"stall_open":{{{open}}},"away":{{{open}}}}}""";
    }

    private static FakeAnswer? Data(Received r, bool empty, bool stallOpen)
    {
        if (r.Method != "GET") return null;
        var path = r.PathAndQuery.Split('?')[0];
        return path switch
        {
            "/admin/v1/commands" => new FakeAnswer(Body: CommandList),
            "/admin/v1/status" => new FakeAnswer(Body: FakeAdminServer.StatusJson[..^1] +
                $$""","channels":[{"map_id":"{{MapId}}","channel":1,"players":60,"limit":60,"max_channels":6,"tick_p50_micros":1500,"tick_p99_micros":4200},{"map_id":"{{MapId}}","channel":2,"players":12,"limit":60,"max_channels":6,"tick_p50_micros":900,"tick_p99_micros":2000}]}"""),
            "/admin/v1/stalls" => new FakeAnswer(Body: empty ? """{"items":[],"next":null}""" : $$"""{"items":[{{Row}}],"next":"17"}"""),
            _ when path == $"/admin/v1/stalls/{CharacterId}" =>
                new FakeAnswer(Body: $$"""{"stall":{{Row}},"listings":[{"entry_id":901,"item_id":"{{ItemId}}","quantity":3,"price":250,"refine":0,"cards":[]}],"proceeds":475}"""),
            _ when path == $"/admin/v1/characters/{CharacterId}" => new FakeAnswer(Body: Character(stallOpen)),
            _ when path == $"/admin/v1/characters/{CharacterId}/staff-changes" => new FakeAnswer(Body: """{"items":[],"next":null}"""),
            _ => null,
        };
    }

    private static async Task<(FakeAdminServer Server, PanelRig Panel, PanelBrowser Browser)> StartAsync(string role, Func<Received, FakeAnswer?>? post = null, bool empty = false,
        bool stallOpen = true)
    {
        var server = await FakeAdminServer.StartAsync();
        server.Answer = r => r.Method == "POST" ? post?.Invoke(r) : Data(r, empty, stallOpen);
        var panel = await PanelRig.StartAsync(server.Address);
        var browser = panel.Browser();
        await browser.SignInAsync(role);
        return (server, panel, browser);
    }

    [Theory]
    [InlineData("support", false)]
    [InlineData("gm", true)]
    [InlineData("admin", true)]
    public async Task Every_role_sees_the_stalls_and_only_a_gm_or_above_sees_the_close_and_move_buttons(string role, bool buttons)
    {
        var (server, panel, browser) = await StartAsync(role);
        await using var s = server;
        await using var p = panel;
        using var b = browser;

        var list = await browser.GetAsync("/stalls");
        list.Status.ShouldBe(200);
        list.Html.ShouldContain($"href=\"/stalls/{CharacterId}\"");
        list.Html.ShouldContain($"href=\"/characters/{CharacterId}\"");
        list.Text.ShouldContain("Lyra");
        list.Text.ShouldContain("supplies");
        list.Text.ShouldContain("away");
        list.Html.ShouldContain("href=\"/stalls?after=17\"");
        list.Html.ShouldContain("href=\"/stalls\"", customMessage: "the header links the page");

        var stall = await browser.GetAsync($"/stalls/{CharacterId}");
        stall.Status.ShouldBe(200);
        stall.Html.ShouldContain("data-fact=\"proceeds\">475<");
        stall.Text.ShouldContain(TestGrids.SampleContent.Items.Get(ItemId).Name);
        stall.Text.ShouldContain("250");

        var character = await browser.GetAsync($"/characters/{CharacterId}");
        character.Html.ShouldContain("data-fact=\"place\"");
        character.Text.ShouldContain("channel 2, stall open, nobody plays it");
        character.Html.ShouldContain($"href=\"/stalls/{CharacterId}\"");

        foreach (var page in new[] { stall, character })
        {
            var close = page.CommandTag(AdminActions.CloseStall);
            if (buttons)
            {
                close.ShouldContain("href=\"/commands/close_stall?");
                close.ShouldContain($"character_id={CharacterId}\"");
            }
            else close.ShouldBeEmpty("support sees the page, not the button");
        }
        var move = character.CommandTag(AdminActions.MoveCharacterChannel);
        if (buttons) move.ShouldStartWith("<a ");
        else move.ShouldBeEmpty();
    }

    [Fact]
    public async Task No_open_stall_says_so()
    {
        var (server, panel, browser) = await StartAsync("support", empty: true);
        await using var s = server;
        await using var p = panel;
        using var b = browser;
        var page = await browser.GetAsync("/stalls");
        page.Html.ShouldContain("data-empty");
        page.Text.ShouldContain("No stall is open");
        (await browser.GetAsync($"/stalls/{Guid.NewGuid()}")).Text.ShouldContain(ErrorWords.For(AdminErrors.NotFound));
    }

    [Fact]
    public async Task A_character_without_a_stall_offers_no_close()
    {
        var (server, panel, browser) = await StartAsync("gm", stallOpen: false);
        await using var s = server;
        await using var p = panel;
        using var b = browser;
        var page = await browser.GetAsync($"/characters/{CharacterId}");
        page.CommandTag(AdminActions.CloseStall).ShouldBeEmpty();
        page.CommandTag(AdminActions.MoveCharacterChannel).ShouldStartWith("<a ");
    }

    [Fact]
    public async Task The_server_page_shows_each_channels_load()
    {
        var (server, panel, browser) = await StartAsync("support");
        await using var s = server;
        await using var p = panel;
        using var b = browser;
        var page = await browser.GetAsync("/server");
        page.Html.ShouldContain($"data-channel-row=\"{MapId}:1\"");
        page.Html.ShouldContain($"data-channel-row=\"{MapId}:2\"");
        page.Text.ShouldContain("60 · full");
        page.Text.ShouldContain("1 of at most 6");
        page.Text.ShouldContain("4.20");
    }

    [Fact]
    public async Task Close_stall_is_confirmed_with_what_the_stall_holds_and_sent_once()
    {
        var (server, panel, browser) = await StartAsync("gm", r => new FakeAnswer(Body:
            """{"outcome":"done","request_id":"srv-5","audit_id":31,"error":null,"result":{"stall":17,"proceeds_paid":0,"proceeds_held":475}}"""));
        await using var s = server;
        await using var p = panel;
        using var b = browser;
        var path = $"/commands/close_stall?character_id={CharacterId}";
        var form = await browser.GetAsync(path);
        form.Html.ShouldContain($"value=\"{CharacterId}\"");
        var review = await browser.SubmitCommandAsync(path, form, ("step", "review"), (AdminCommandFieldsCharacter, CharacterId.ToString()), ("reason", "ticket 88: left open"));
        review.Text.ShouldContain("Character Lyra");
        review.Text.ShouldContain("channel 2, standing as its stall with nobody playing it");
        review.Text.ShouldContain("Stall 17 (supplies): 1 listings, 475 held for the owner.");
        review.Text.ShouldContain("Nothing is deleted");
        server.Requests.ShouldNotContain(r => r.Method == "POST");

        var done = await browser.SubmitCommandAsync(path, review, ("step", "confirm"));
        done.Html.ShouldContain("data-outcome=\"done\"");
        done.Text.ShouldContain("audit row 31");
        var sent = server.Requests.Single(r => r.Method == "POST");
        sent.PathAndQuery.ShouldBe("/admin/v1/commands/close_stall");
        JsonDocument.Parse(sent.Body).RootElement.EnumerateObject().Select(x => (x.Name, x.Value.GetString()))
            .ShouldBe([("character_id", CharacterId.ToString()), ("reason", "ticket 88: left open")]);
        (await browser.SubmitCommandAsync(path, review, ("step", "confirm"))).Text.ShouldContain("was used already or has expired");
        server.Requests.Count(r => r.Method == "POST").ShouldBe(1);
    }

    [Fact]
    public async Task A_refused_channel_move_is_shown_in_words()
    {
        var (server, panel, browser) = await StartAsync("gm", r => new FakeAnswer(409,
            """{"outcome":"refused","request_id":"srv-6","audit_id":null,"error":"channel_full","result":null}"""));
        await using var s = server;
        await using var p = panel;
        using var b = browser;
        var path = $"/commands/move_character_channel?character_id={CharacterId}";
        var form = await browser.GetAsync(path);
        form.Text.ShouldContain("Channel");
        var bad = await browser.SubmitCommandAsync(path, form, ("step", "review"), (AdminCommandFieldsCharacter, CharacterId.ToString()), ("channel", "0"), ("reason", "r"));
        bad.Text.ShouldContain("channel must be a whole number from 1");
        var review = await browser.SubmitCommandAsync(path, form, ("step", "review"), (AdminCommandFieldsCharacter, CharacterId.ToString()), ("channel", "1"),
            ("reason", "reuniting a party"));
        review.Text.ShouldContain("Now on");
        review.Text.ShouldContain("\"channel\": 1");
        var done = await browser.SubmitCommandAsync(path, review, ("step", "confirm"));
        done.Html.ShouldContain("data-outcome=\"refused\"");
        done.Text.ShouldContain(ErrorWords.For(AdminErrors.ChannelFull));
        ErrorWords.For(AdminErrors.ChannelFull).ShouldNotContain("channel_full");
    }

    private const string AdminCommandFieldsCharacter = Game.Shared.Protocol.AdminCommandFields.CharacterId;
}
