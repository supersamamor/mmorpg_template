using System.Net;
using System.Security.Claims;
using Game.Admin;
using Game.Admin.Auth;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Microsoft.Extensions.Configuration;

namespace Game.Tests.AdminPanel;

/// <summary>
/// T-821 in the panel: the worlds and the world-scoped groups in the settings, the role and scope a sign-in gets, the world picker (only the scope's worlds), the scope header and the picked
/// world's address on every call, a confirmation sent to the world it was made for, and account-wide commands shown as such.
/// </summary>
public class PanelWorldTests
{
    private const string Commands =
        """{"commands":[{"action":"kick","lowest_role":"support","scope":"world"},{"action":"ban","lowest_role":"gm","scope":"every_world"},{"action":"announce","lowest_role":"gm","scope":"world"}],"read_role":"support","roles":["support","gm","admin"]}""";

    private static OidcSettings Groups => new()
    {
        Roles = new Dictionary<string, IReadOnlyList<string>> { [StaffRoles.Support] = ["all-support"], [StaffRoles.Admin] = ["all-admin"] },
        WorldRoles =
        [
            new("gm-east", StaffRoles.Gm, ["east"]),
            new("gm-west", StaffRoles.Gm, ["west"]),
            new("admin-west", StaffRoles.Admin, ["west"]),
        ],
    };

    [Theory]
    [InlineData("support", null, "all-support")]
    [InlineData("gm", "east", "gm-east")]
    [InlineData("gm", "east,west", "gm-west", "gm-east")]
    [InlineData("gm", "east", "gm-east", "all-support")]
    [InlineData("admin", "west", "admin-west", "gm-east")]
    [InlineData("admin", null, "admin-west", "all-admin")]
    [InlineData(null, null, "gm-north")]
    public void The_highest_role_wins_with_the_worlds_of_the_groups_that_give_it(string? role, string? worlds, params string[] groups)
    {
        var grant = RoleMapping.GrantOf(groups.Select(g => new Claim("groups", g)), Groups);
        if (role is null)
        {
            grant.ShouldBeNull();
            return;
        }
        grant!.Value.Role.ShouldBe(role);
        (grant.Value.Worlds is null ? null : string.Join(',', grant.Value.Worlds)).ShouldBe(worlds);
        RoleMapping.RoleOf(groups.Select(g => new Claim("groups", g)), Groups).ShouldBe(role);
    }

    [Fact]
    public void The_settings_read_the_worlds_and_the_world_groups()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Worlds:east:Url"] = "https://10.8.0.1:7781",
            ["Worlds:east:Name"] = "Eastmarch",
            ["Worlds:west:Url"] = "https://10.8.0.2:7781",
            ["Oidc:WorldRoles:0:Group"] = "gm-east",
            ["Oidc:WorldRoles:0:Role"] = "gm",
            ["Oidc:WorldRoles:0:Worlds"] = "east",
            ["Oidc:WorldRoles:1:Group"] = "gm-both",
            ["Oidc:WorldRoles:1:Role"] = "gm",
            ["Oidc:WorldRoles:1:Worlds:0"] = "east",
            ["Oidc:WorldRoles:1:Worlds:1"] = "west",
        }).Build();
        var problems = new List<string>();
        var settings = PanelSettings.Read(configuration, problems);
        problems.ShouldBeEmpty();
        settings.Worlds.Select(w => (w.Id, w.Name, w.Url)).ShouldBe([("east", "Eastmarch", "https://10.8.0.1:7781"), ("west", null, "https://10.8.0.2:7781")]);
        settings.Oidc.WorldRoles.Select(g => $"{g.Group}:{g.Role}:{string.Join(",", g.Worlds)}").ShouldBe(["gm-east:gm:east", "gm-both:gm:east,west"]);

        // Without a Worlds section: one world, Server:Url's, called Server:World (main).
        var one = PanelSettings.Read(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Server:Url"] = "http://127.0.0.1:7781" }).Build(), problems);
        one.Worlds.ShouldBe([new PanelWorld(WorldIds.Main, null, "http://127.0.0.1:7781")]);
    }

    [Fact]
    public void Bad_world_settings_are_refused()
    {
        var good = new PanelSettings
        {
            DevelopmentSignIn = true,
            ConfiguredWorlds = [new PanelWorld("east", "Eastmarch", "http://127.0.0.1:7781"), new PanelWorld("west", null, "http://127.0.0.1:7791")],
        };
        good.Problems(true, PanelRig.Environment()).ShouldBeEmpty();
        void Refused(PanelSettings settings, string part) => settings.Problems(true, PanelRig.Environment()).ShouldContain(p => p.Contains(part), part);
        Refused(good with { ConfiguredWorlds = [new PanelWorld("East", null, "http://127.0.0.1:7781")] }, "is not a world id");
        Refused(good with { ConfiguredWorlds = [new PanelWorld("east", null, "http://127.0.0.1:7781"), new PanelWorld("west", null, "http://127.0.0.1:7781")] }, "same Url");
        Refused(good with { ConfiguredWorlds = [new PanelWorld("east", null, "http://10.0.0.1:7781")] }, "Worlds:east:Url must be https://");
        Refused(good with { ConfiguredWorlds = [new PanelWorld("east", null, "https://10.0.0.1:7781/admin")] }, "no path");
        Refused(good with { ConfiguredWorlds = [], ServerWorld = "Main" }, "Server:World must be a world id");
        var provider = good with
        {
            Oidc = Groups with { Authority = "https://idp.invalid", ClientId = "staff-panel", WorldRoles = [new("gm-north", "gm", ["north"]), new("", "owner", [])] },
        };
        Refused(provider, "names 'north', which is not one of the panel's worlds");
        Refused(provider, "Oidc:WorldRoles:1:Group is missing");
        Refused(provider, "Oidc:WorldRoles:1:Role is not a staff role");
        Refused(provider, "Oidc:WorldRoles:1:Worlds must name 1 to 32 worlds");
        // A provider whose only groups are world groups is fine.
        (good with { Oidc = new OidcSettings { Authority = "https://idp.invalid", ClientId = "c", WorldRoles = [new("gm-east", "gm", ["east"])] } })
            .Problems(true, PanelRig.Environment()).ShouldBeEmpty();
    }

    private static async Task<(FakeAdminServer East, FakeAdminServer West, PanelRig Panel)> TwoWorldsAsync()
    {
        var east = await FakeAdminServer.StartAsync();
        var west = await FakeAdminServer.StartAsync();
        foreach (var server in new[] { east, west })
            server.Answer = r => r.PathAndQuery == AdminPaths.Commands ? new FakeAnswer(Body: Commands) : null;
        var panel = await PanelRig.StartAsync(east.Address, new Dictionary<string, string?>
        {
            ["Worlds:east:Url"] = east.Address.GetLeftPart(UriPartial.Authority),
            ["Worlds:east:Name"] = "Eastmarch",
            ["Worlds:west:Url"] = west.Address.GetLeftPart(UriPartial.Authority),
            ["Worlds:west:Name"] = "Westfold",
        });
        return (east, west, panel);
    }

    private static string Picker(Page page) =>
        System.Text.RegularExpressions.Regex.Match(page.Html, "<select name=\"world\" data-world-picker[^>]*>.*?</select>", System.Text.RegularExpressions.RegexOptions.Singleline).Value;

    [Fact]
    public async Task The_picker_shows_only_the_scopes_worlds_and_every_call_carries_the_scope_to_the_picked_world()
    {
        var (east, west, panel) = await TwoWorldsAsync();
        await using var e = east;
        await using var w = west;
        await using var p = panel;

        // Every world: both in the picker; the first is picked; calls go to east's address with "*".
        using (var all = panel.Browser())
        {
            await all.SignInAsync(StaffRoles.Gm);
            var page = await all.GetAsync("/server");
            Picker(page).ShouldContain("value=\"east\"");
            Picker(page).ShouldContain("value=\"west\"");
            east.Requests.Select(r => r.Headers.GetValueOrDefault(AdminHeaders.StaffWorlds)).ShouldContain(AdminHeaders.EveryWorld);
            west.Requests.ShouldBeEmpty();

            // Picking west: from now on calls go to west.
            var picked = await all.PostAsync(SignInPaths.PickWorld, new Dictionary<string, string>(page.Hidden(SignInPaths.PickWorld)) { ["world"] = "west" });
            (picked.Status, picked.Location).ShouldBe((302, "/server"));
            (await all.GetAsync("/server")).Text.ShouldContain("Westfold (west)");
            west.Requests.ShouldContain(r => r.PathAndQuery == AdminPaths.Status);
        }

        // A GM of west only: the picker is just west (no select), and calls go to west with "west"; picking east changes nothing.
        var before = east.Requests.Count;
        using var mine = panel.Browser();
        await mine.SignInAsync(StaffRoles.Gm, worlds: "west");
        var server = await mine.GetAsync("/server");
        Picker(server).ShouldBeEmpty();
        server.Html.ShouldContain("data-world-picker=\"west\"");
        server.Html.ShouldNotContain("Eastmarch");
        server.Text.ShouldContain("gm on west");
        west.Requests.Last().Headers[AdminHeaders.StaffWorlds].ShouldBe("west");
        var token = server.Hidden(SignInPaths.SignOut);   // any form's antiforgery token
        await mine.PostAsync(SignInPaths.PickWorld, new Dictionary<string, string>(token) { ["world"] = "east", ["returnUrl"] = "/server" });
        await mine.GetAsync("/");
        east.Requests.Count.ShouldBe(before, "a GM of west never calls east");

        // Account-wide commands are greyed out for a world scope and say so; the server checks anyway.
        var commands = await mine.GetAsync("/commands");
        commands.CommandTag(AdminActions.Ban).ShouldStartWith("<button");
        commands.CommandTag(AdminActions.Ban).ShouldContain("disabled");
        commands.Text.ShouldContain("needs every world");
        commands.Html.ShouldContain("data-account-wide=\"ban\"");
        commands.CommandTag(AdminActions.Announce).ShouldStartWith("<a");
        commands.Text.ShouldContain("account-wide (every world)");

        // A world the panel does not have, or one outside the scope, cannot be given at a development sign-in.
        using var bad = panel.Browser();
        var signIn = await bad.GetAsync("/signin");
        var form = signIn.Hidden("/signin/development");
        form["role"] = StaffRoles.Gm;
        form["worlds"] = "north";
        (await bad.PostAsync("/signin/development", form)).Status.ShouldBe(400);
    }

    [Fact]
    public async Task A_confirmation_goes_to_the_world_it_was_made_for()
    {
        var (east, west, panel) = await TwoWorldsAsync();
        await using var e = east;
        await using var w = west;
        await using var p = panel;
        foreach (var server in new[] { east, west })
        {
            var commands = server.Answer;
            server.Answer = r => r.Method == "POST"
                ? new FakeAnswer(Body: """{"outcome":"done","request_id":"srv","audit_id":5,"error":null,"result":{}}""")
                : commands!(r);
        }
        using var browser = panel.Browser();
        await browser.SignInAsync(StaffRoles.Gm);
        const string path = "/commands/announce";
        var form = await browser.GetAsync(path);
        form.Html.ShouldContain("data-world=\"east\"");
        var review = await browser.SubmitCommandAsync(path, form, ("step", "review"), ("text", "Hello east"), ("reason", "a test"));
        review.Text.ShouldContain("World: Eastmarch (east)");
        // Another tab picks west before this one confirms: the command still goes to east, where it was shown.
        await browser.PostAsync(SignInPaths.PickWorld, new Dictionary<string, string>(review.Hidden(SignInPaths.PickWorld)) { ["world"] = "west" });
        var done = await browser.SubmitCommandAsync(path, review, ("step", "confirm"));
        done.Status.ShouldBe(200);
        east.Requests.Count(r => r.Method == "POST").ShouldBe(1);
        west.Requests.Count(r => r.Method == "POST").ShouldBe(0);
    }

    [Fact]
    public async Task A_world_scope_does_not_ask_for_what_is_account_wide()
    {
        var (east, west, panel) = await TwoWorldsAsync();
        await using var e = east;
        await using var w = west;
        await using var p = panel;
        var account = Guid.NewGuid();
        var answer = $$"""{"account":{"id":"{{account}}","username":"ada","created_at":"2026-11-20T00:00:00Z","password_changed_at":"2026-11-20T00:00:00Z","erase_after":null,"characters":1,"sessions":0,"online":false},"characters":[{"id":"{{Guid.NewGuid()}}","account_id":"{{account}}","world":"west","slot":0,"name":"Lyra","job_id":"job.a","created_at":"2026-11-20T00:00:00Z","deleted_at":null,"online":false}]}""";
        west.Answer = r => r.PathAndQuery == AdminPaths.Commands ? new FakeAnswer(Body: Commands)
            : r.PathAndQuery == $"{AdminPaths.Accounts}/{account}" ? new FakeAnswer(Body: answer) : null;
        using var browser = panel.Browser();
        await browser.SignInAsync(StaffRoles.Gm, worlds: "west");
        var page = await browser.GetAsync($"/accounts/{account}");
        page.Status.ShouldBe(200);
        page.Text.ShouldContain("Bans, mutes and support requests are account-wide");
        page.Text.ShouldContain("Lyra");
        west.Requests.ShouldNotContain(r => r.PathAndQuery.EndsWith(AdminPaths.ModerationSuffix, StringComparison.Ordinal));
        var reports = await browser.GetAsync("/chat-reports");
        reports.Text.ShouldContain("Chat reports are account-wide");
        west.Requests.ShouldNotContain(r => r.PathAndQuery.StartsWith(AdminPaths.ChatReports, StringComparison.Ordinal));
    }
}
