using Game.Server.Accounts;
using Game.Server.Hosting;
using Game.Server.Net;
using Game.Server.Worlds;
using Game.Shared.Accounts;
using Game.Shared.Definitions;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Tests.Accounts;
using Game.Tests.Network;
using Game.Tests.World;

namespace Game.Tests.Worlds;

/// <summary>
/// T-819 (ADR-004) without a database: the world options and their refusals, the status terms from content's thresholds, the live player limit, <c>bye wrong_world</c>, a creation on a closed
/// world, the endpoints' shapes, and a process with no world options being world <c>main</c> as before.
/// </summary>
public sealed class WorldTests
{
    private static readonly WorldsBalanceDef Content = TestGrids.SampleContent.Balance.Worlds;

    private static WorldOptions Parse(params string[] args) => WorldOptions.Parse(args, _ => null, out var error) ?? throw new InvalidOperationException(error);

    // ---- options ----------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Without_options_the_process_is_world_main_named_by_content()
    {
        var options = Parse();
        (options.Id, options.PublicAddress, options.HeartbeatMs, options.NewCharacters).ShouldBe((WorldIds.Main, null, 5_000, true));
        options.NameOr(Content).ShouldBe(Content.DefaultName);
        Content.DefaultName.ShouldBe("Sinag Central", "the sample's balance.yaml names it, not code");
        options.Problems(development: false, Content).ShouldBeEmpty();
        var world = new LocalWorld(options, Content);
        (world.Id, world.Name, world.OpenForCharacters).ShouldBe((WorldIds.Main, "Sinag Central", true));
    }

    [Fact]
    public void Options_come_from_the_command_line_over_the_environment()
    {
        var env = new Dictionary<string, string> { ["GAME_WORLD_ID"] = "env-world", ["GAME_WORLD_NAME"] = "Env", ["GAME_PUBLIC_ADDRESS"] = "wss://env.example/ws" };
        var options = WorldOptions.Parse(["--world-id", "north-2", "--world-heartbeat-ms", "2000", "--world-new-characters", "false"], k => env.GetValueOrDefault(k), out var error)!;
        error.ShouldBeNull();
        (options.Id, options.Name, options.PublicAddress, options.HeartbeatMs, options.NewCharacters).ShouldBe(("north-2", "Env", "wss://env.example/ws", 2_000, false));
        options.Problems(development: false, Content).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("--world-color", "red")]
    [InlineData("--world-heartbeat-ms", "soon")]
    [InlineData("--world-new-characters", "maybe")]
    [InlineData("--world-id")]
    public void Unknown_or_unparsable_options_are_refused(params string[] args)
    {
        WorldOptions.Parse(args, _ => null, out var error).ShouldBeNull();
        error.ShouldNotBeNullOrEmpty();
    }

    [Theory]
    [InlineData("--world-id", "Main", "--world-id")]                                  // upper case
    [InlineData("--world-id", "-north", "--world-id")]
    [InlineData("--world-id", "north_2", "--world-id")]
    [InlineData("--world-id", "abcdefghijklmnopqrstuvwxy", "--world-id")]               // 25 characters
    [InlineData("--world-name", "A name far too long to fit", "--world-name")]
    [InlineData("--world-name", " Padded", "--world-name")]
    [InlineData("--public-address", "https://example.org/ws", "--public-address")]
    [InlineData("--public-address", "not an address", "--public-address")]
    [InlineData("--public-address", "wss://user@example.org/ws", "--public-address")]
    [InlineData("--public-address", "ws://example.org/ws", "outside development --public-address must be wss://")]
    [InlineData("--world-heartbeat-ms", "100", "--world-heartbeat-ms")]
    [InlineData("--world-heartbeat-ms", "7501", "--world-heartbeat-ms")]               // more than half of offline_after_ms (15000)
    public void A_bad_value_is_a_start_error(string option, string value, string said)
    {
        var problems = Parse(option, value).Problems(development: false, Content);
        problems.ShouldHaveSingleItem().ShouldContain(said);
    }

    [Fact]
    public void Development_also_takes_a_plain_ws_address()
    {
        Parse("--public-address", "ws://127.0.0.1:7781/ws").Problems(development: true, Content).ShouldBeEmpty();
        Parse("--public-address", "wss://play.example.org/ws").Problems(development: false, Content).ShouldBeEmpty();
    }

    [Fact]
    public void The_server_command_line_hands_the_world_options_on()
    {
        var parsed = ServerOptions.Parse(["--world-id", "east", "--net-port", "0", "--public-address", "wss://e.example/ws", "--world-name", "East"], out var error)!;
        error.ShouldBeNull();
        parsed.WorldArgs.ShouldBe(["--world-id", "east", "--public-address", "wss://e.example/ws", "--world-name", "East"]);
        parsed.NetArgs.ShouldBe(["--net-port", "0"]);
        ServerOptions.Parse([], out _)!.WorldArgs.ShouldBeEmpty();
    }

    // ---- status terms --------------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0, 100, true, false, 0L, WorldStatuses.Normal)]
    [InlineData(59, 100, true, false, 0L, WorldStatuses.Normal)]
    [InlineData(60, 100, true, false, 0L, WorldStatuses.Busy)]      // busy_percent 60 here
    [InlineData(99, 100, true, false, 0L, WorldStatuses.Busy)]
    [InlineData(100, 100, true, false, 0L, WorldStatuses.Full)]
    [InlineData(5, 3, true, false, 0L, WorldStatuses.Full)]          // a limit lowered under the players held
    [InlineData(0, 0, true, false, 0L, WorldStatuses.Full)]          // a limit of 0 lets nobody in
    [InlineData(0, 100, false, false, 0L, WorldStatuses.Closed)]     // maintenance
    [InlineData(100, 100, false, false, 0L, WorldStatuses.Closed)]
    [InlineData(0, 100, true, false, 3_999L, WorldStatuses.Normal)]  // offline_after_ms 4000 here
    [InlineData(0, 100, true, false, 4_000L, WorldStatuses.Offline)] // silent too long: a dead row
    [InlineData(0, 100, false, true, 0L, WorldStatuses.Offline)]     // stopped cleanly
    public void Every_status_term_follows_contents_thresholds(int players, int limit, bool open, bool stopped, long silentMs, string status)
    {
        var content = new WorldsBalanceDef { BusyPercent = 60, OfflineAfterMs = 4_000 };
        var listing = new WorldListing(new WorldBeat("w", "W", null, players, limit, open, true), stopped, silentMs, 0);
        WorldStatus.Of(listing, content).ShouldBe(status);
        WorldStatuses.All.Contains(status).ShouldBeTrue();
    }

    [Fact]
    public void The_sample_thresholds_are_contents()
    {
        (Content.BusyPercent, Content.OfflineAfterMs).ShouldBe((75, 15_000));
        WorldStatus.Of(new WorldListing(new WorldBeat("w", "W", null, 75, 100, true, true), false, 0, 0), Content).ShouldBe(WorldStatuses.Busy);
        WorldStatus.Of(new WorldListing(new WorldBeat("w", "W", null, 74, 100, true, true), false, 14_999, 0), Content).ShouldBe(WorldStatuses.Normal);
    }

    // ---- the live player limit ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Lowering_the_player_limit_live_kicks_nobody_and_new_logins_wait()
    {
        await using var rig = await GatewayRig.StartAsync(o => o with { MaxSessions = 3 });
        rig.Gateway.PlayerLimit.ShouldBe(3, "the start value is --net-max-sessions");
        var a = await rig.JoinAsync("a");
        var b = await rig.JoinAsync("b");
        rig.Gateway.SetPlayerLimit(1);
        rig.Gateway.PlayerLimit.ShouldBe(1);
        await Task.Delay(200);
        (a.Closed, b.Closed).ShouldBe((false, false), "lowering it never ends a game");
        var c = await rig.ConnectAsync();
        await c.SendAsync(new HelloMessage(ProtocolVersion.Current, "c", rig.ContentHash));
        (await c.WaitForByeAsync()).ShouldBe(ByeReasons.ServerFull);
        rig.Gateway.SetPlayerLimit(3);
        await rig.JoinAsync("d");
        Should.Throw<ArgumentOutOfRangeException>(() => rig.Gateway.SetPlayerLimit(-1));
        rig.Gateway.SetPlayerLimit(0);
        rig.Gateway.PlayerLimit.ShouldBe(0, "zero closes the world to new logins");
        rig.Log.Lines.ShouldContain(l => l.Contains("the player limit is now 0"));
    }

    [Fact]
    public async Task The_player_limit_may_be_changed_from_many_threads_at_once()
    {
        await using var rig = await GatewayRig.StartAsync(o => o with { MaxSessions = 10 });
        await Task.WhenAll(Enumerable.Range(0, 64).Select(i => Task.Run(() => rig.Gateway.SetPlayerLimit(i % 8))));
        rig.Gateway.PlayerLimit.ShouldBeInRange(0, 7);
        rig.Gateway.SetPlayerLimit(5);
        rig.Gateway.PlayerLimit.ShouldBe(5);
    }

    // ---- accounts, characters and hello -------------------------------------------------------------------------------------------------------

    private static async Task<(GatewayRig Rig, MemoryAccountStore Store, string Token)> AccountRigAsync(LocalWorld? world = null)
    {
        var store = new MemoryAccountStore();
        var rig = await GatewayRig.StartAsync(accounts: new AccountRigOptions(store, new FakeHasher(), new AccountLimits(), new FakeTime()) { World = world });
        var token = (await rig.Accounts!.RegisterAsync("ada", ServiceRig.Password, "a", default)).Value!.Token;
        return (rig, store, token);
    }

    [Fact]
    public async Task A_character_of_another_world_is_bye_wrong_world()
    {
        var (rig, store, token) = await AccountRigAsync();
        await using var _ = rig;
        var account = store.AccountList.Single().Id;
        var (_, elsewhere) = await store.CreateCharacterAsync(account, "east", Guid.NewGuid(), "Wren", CharacterNameRules.Key("Wren"), "job.wanderer", 3, null, DateTime.UtcNow, default);
        var client = await rig.PlayAsync(token, elsewhere!.Id.ToString("D"));
        (await client.WaitForByeAsync()).ShouldBe(ByeReasons.WrongWorld);
        rig.Gateway.CharacterCount.ShouldBe(0);
        // Its own world's character still plays.
        var mine = (await rig.Accounts!.CreateAsync(token, "Lyra", default)).Value!.Id;
        var ok = await rig.PlayAsync(token, mine);
        await ok.WaitForAsync<WelcomeMessage>();
    }

    [Fact]
    public async Task A_world_closed_to_new_characters_refuses_a_creation_and_its_characters_still_list()
    {
        var world = new LocalWorld("west", "West");
        var (rig, _, token) = await AccountRigAsync(world);
        await using var _ = rig;
        var lyra = (await rig.Accounts!.CreateAsync(token, "Lyra", default)).Value!;
        world.OpenForCharacters = false;
        (await rig.Accounts.CreateAsync(token, "Mira", default)).Error.ShouldBe(AccountErrors.WorldClosed);
        (await rig.Accounts.ListAsync(token, default)).Value!.Characters.ShouldHaveSingleItem().Id.ShouldBe(lyra.Id);
        world.OpenForCharacters = true;
        (await rig.Accounts.CreateAsync(token, "Mira", default)).Error.ShouldBeNull();
        AccountEndpoints.StatusOf(AccountErrors.WorldClosed).ShouldBe(409);
        AccountEndpoints.StatusOf(AccountErrors.UnknownWorld).ShouldBe(404);
    }

    [Fact]
    public async Task Without_a_world_list_another_world_is_unknown()
    {
        var (rig, _, token) = await AccountRigAsync();
        await using var _ = rig;
        (await rig.Accounts!.CreateAsync(token, "Lyra", null, "east", default)).Error.ShouldBe(AccountErrors.UnknownWorld);
        (await rig.Accounts.ListAsync(token, "east", default)).Value!.Characters.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_process_with_no_world_options_is_world_main_as_before()
    {
        var (rig, store, token) = await AccountRigAsync();
        await using var _ = rig;
        rig.Accounts!.World.Id.ShouldBe(WorldIds.Main);
        var lyra = (await rig.Accounts.CreateAsync(token, "Lyra", default)).Value!;
        var list = (await rig.Accounts.ListAsync(token, default)).Value!;
        (list.World, list.Characters.Single().Id).ShouldBe((WorldIds.Main, lyra.Id));
        (await store.FindCharacterAsync(store.AccountList.Single().Id, Guid.Parse(lyra.Id), default))!.World.ShouldBe(WorldIds.Main);
        rig.Gateway.Presence.ShouldBeNull("no world list: nothing is written at a login");
        var client = await rig.PlayAsync(token, lyra.Id);
        await client.WaitForAsync<WelcomeMessage>();
        (await rig.Accounts.DeleteAsync(token, Guid.Parse(lyra.Id), "east", default)).Error.ShouldBe(AccountErrors.UnknownCharacter, "a deletion checks the world");
    }

    [Fact]
    public async Task The_endpoints_take_the_world_and_the_list_carries_no_player_counts()
    {
        var (rig, _, token) = await AccountRigAsync();
        await using var _ = rig;
        rig.Accounts!.LocalBeat = () => new WorldBeat(WorldIds.Main, "Greenhollow", null, 80, 100, true, true);
        using var http = new AccountHttp(rig.Endpoint);
        var made = await http.PostAsync(AccountPaths.Characters, new { name = "Lyra", world = "main" }, token);
        made.Status.ShouldBe(201);
        (await http.PostAsync(AccountPaths.Characters, new { name = "Mira", world = "East Side" }, token)).Status.ShouldBe(400, "not a world id");
        (await http.PostAsync(AccountPaths.Characters, new { name = "Mira", world = 3 }, token)).Status.ShouldBe(400);
        (await http.PostAsync(AccountPaths.Characters, new { name = "Mira", world = "east" }, token)).Body.GetProperty("error").GetString().ShouldBe(AccountErrors.UnknownWorld);

        var (status, body, _) = await http.SendAsync(HttpMethod.Get, AccountPaths.Worlds, token: token);
        status.ShouldBe(200);
        body.GetProperty("current").GetString().ShouldBe(WorldIds.Main);
        var world = body.GetProperty("worlds").EnumerateArray().Single();
        world.EnumerateObject().Select(p => p.Name).ShouldBe(["id", "name", "address", "status", "new_characters", "characters"], "no player count, no limit");
        (world.GetProperty("id").GetString(), world.GetProperty("status").GetString(), world.GetProperty("characters").GetInt32()).ShouldBe((WorldIds.Main, WorldStatuses.Busy, 1));
        world.GetProperty("address").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);
        (await http.SendAsync(HttpMethod.Get, AccountPaths.Worlds)).Status.ShouldBe(401, "signed in only");

        var listed = await http.SendAsync(HttpMethod.Get, AccountPaths.Characters + "?world=main", token: token);
        (listed.Status, listed.Body.GetProperty("world").GetString(), listed.Body.GetProperty("characters").GetArrayLength()).ShouldBe((200, WorldIds.Main, 1));
        (await http.SendAsync(HttpMethod.Get, AccountPaths.Characters + "?world=east", token: token)).Body.GetProperty("characters").GetArrayLength().ShouldBe(0);
        (await http.SendAsync(HttpMethod.Get, AccountPaths.Characters + "?world=EAST", token: token)).Status.ShouldBe(400);
        (await http.SendAsync(HttpMethod.Get, AccountPaths.Characters + "?world=a&world=b", token: token)).Status.ShouldBe(400);
        var id = made.Body.GetProperty("id").GetString();
        (await http.SendAsync(HttpMethod.Delete, AccountPaths.Characters + "/" + id + "?world=east", token: token)).Status.ShouldBe(404, "a deletion checks the character's world");
        (await http.SendAsync(HttpMethod.Delete, AccountPaths.Characters + "/" + id, token: token)).Status.ShouldBe(204, "left out, the world answering");
    }

    [Fact]
    public void A_creation_body_may_name_the_world()
    {
        AccountEndpoints.ParseCreate("""{"name":"Ada","world":"east"}"""u8).ShouldBe(new CreateCharacterRequest("Ada", null, "east"));
        AccountEndpoints.ParseCreate("""{"name":"Ada","world":null}"""u8).ShouldBe(new CreateCharacterRequest("Ada"));
        AccountEndpoints.ParseCreate("""{"name":"Ada","world":"east","world":"west"}"""u8).ShouldBeNull();
        AccountEndpoints.ParseCreate("""{"name":"Ada","world":""}"""u8).ShouldBeNull();
    }

    [Fact]
    public void World_ids_are_slugs()
    {
        foreach (var good in new[] { "main", "a", "north-2", new string('a', 24) }) WorldIds.IsValid(good).ShouldBeTrue(good);
        foreach (var bad in new[] { null, "", "-a", "a-", "A", "a_b", "a b", "é", new string('a', 25) }) WorldIds.IsValid(bad).ShouldBeFalse(bad ?? "null");
    }
}
