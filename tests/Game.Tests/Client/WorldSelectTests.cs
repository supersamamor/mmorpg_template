using System.Text;
using System.Text.Json;
using Game.Client.Core;
using Game.Client.Core.Accounts;
using Game.Client.Core.Bundle;
using Game.Client.Core.Net;
using Game.Client.Core.Ui;
using Game.Content.ClientExport;
using Game.Shared.Protocol;
using Game.Shared.Random;
using Game.Shared.Vocabulary;
using Game.Tests.World;
using ClientSession = Game.Client.Core.ClientSession;

namespace Game.Tests.Client;

/// <summary>T-820, the client's server select (ADR-004 point 8): the world list, the choice, entering a world, its characters and its address, and the ways back to it.</summary>
public class WorldSelectTests
{
    private sealed class FakeTransport : IAccountTransport
    {
        private AccountHttpResponse? _answer;

        public List<AccountHttpRequest> Sent { get; } = new();

        public AccountHttpRequest Last => Sent[^1];

        public void Send(AccountHttpRequest request) => Sent.Add(request);

        public bool TryDequeue(out AccountHttpResponse response)
        {
            response = _answer ?? default;
            if (_answer is null) return false;
            _answer = null;
            return true;
        }

        public void Answer(int status, string body = "") => _answer = new AccountHttpResponse(status, Encoding.UTF8.GetBytes(body));
    }

    private sealed class MemoryStore : IWorldChoiceStore
    {
        public readonly Dictionary<string, string> Kept = new();

        public string? Load(string accountKey) => Kept.TryGetValue(accountKey, out var world) ? world : null;

        public void Save(string accountKey, string worldId) => Kept[accountKey] = worldId;
    }

    private const string Token = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private const string Session = "{\"token\":\"" + Token + "\",\"expires_in\":86400}";
    private const string Empty = "{\"slots\":3,\"name_min\":3,\"name_max\":16,\"characters\":[]}";
    private const string One = "{\"slots\":3,\"name_min\":3,\"name_max\":16,\"characters\":[{\"id\":\"c1\",\"slot\":0,\"name\":\"Lyra\",\"job\":\"job.x\"}]}";

    private static string World(string id, string status, bool newCharacters = true, int characters = 0, string? address = null) =>
        $"{{\"id\":\"{id}\",\"name\":\"{char.ToUpperInvariant(id[0]) + id[1..]}\",\"address\":{(address is null ? "null" : "\"" + address + "\"")},\"status\":\"{status}\",\"new_characters\":{(newCharacters ? "true" : "false")},\"characters\":{characters}}}";

    private static string List(string current, params string[] worlds) => $"{{\"current\":\"{current}\",\"worlds\":[{string.Join(",", worlds)}]}}";

    /// <summary>Every status, each world at its own address; "alpha" answers.</summary>
    private static readonly string Every = List("alpha",
        World("alpha", WorldStatuses.Normal, characters: 1, address: "ws://127.0.0.1:7801/ws"),
        World("beta", WorldStatuses.Busy, newCharacters: false, address: "ws://127.0.0.1:7802/ws"),
        World("gamma", WorldStatuses.Full, address: "ws://127.0.0.1:7803/ws"),
        World("delta", WorldStatuses.Closed, characters: 2, address: "ws://127.0.0.1:7804/ws"),
        World("omega", WorldStatuses.Offline, characters: 3, address: "ws://127.0.0.1:7805/ws"));

    private static ClientConfig Config(bool release = false) => release
        ? new ClientConfig { ServerUrl = "wss://play.example.test/ws", AllowCleartext = false }
        : new ClientConfig { ServerUrl = "ws://127.0.0.1:7780/ws", AllowCleartext = true };

    private static (AccountFlow Flow, FakeTransport Http) AtSelect(string worlds, MemoryStore? store = null, string username = "ada", ClientConfig? config = null)
    {
        var http = new FakeTransport();
        var flow = new AccountFlow(config ?? Config(), http) { WorldStore = store };
        flow.SignIn(username, "secret-password");
        http.Answer(200, Session);
        flow.Update();
        (http.Last.Method, http.Last.Url).ShouldBe(("GET", (config ?? Config()).ServerUrl.StartsWith("wss") ? "https://play.example.test/account/worlds" : "http://127.0.0.1:7780/account/worlds"));
        http.Answer(200, worlds);
        flow.Update();
        flow.Screen.ShouldBe(AccountScreen.Worlds);
        return (flow, http);
    }

    private static void Enter(AccountFlow flow, FakeTransport http, string id, string list = Empty)
    {
        flow.Choose(id);
        flow.EnterWorld();
        http.Answer(200, list);
        flow.Update();
        (flow.Screen, flow.World?.Id).ShouldBe((AccountScreen.Characters, id));
    }

    // ---- the list's view model ----

    [Fact]
    public void Every_status_is_read_said_in_words_of_its_own_and_marked_as_it_must_be()
    {
        var answer = AccountJson.ReadWorlds(Encoding.UTF8.GetBytes(Every))!;
        answer.Current.ShouldBe("alpha");
        answer.Worlds.Select(w => w.Status).ShouldBe(WorldStatuses.All, ignoreOrder: true);
        answer.Worlds[0].ShouldBe(new WorldRecord("alpha", "Alpha", "ws://127.0.0.1:7801/ws", WorldStatuses.Normal, true, 1));
        var words = WorldStatuses.All.Select(UiText.WorldStatus).ToList();
        words.ShouldBeUnique();
        words.ShouldNotContain(UiText.WorldStatus("a-term-from-later"));
        foreach (var world in answer.Worlds)
        {
            var row = UiText.WorldRow(world.Name, world.Status, world.Characters, world.NewCharacters, AccountFlow.CanEnter(world));
            row.ShouldStartWith(world.Name + "\n");
            row.ShouldContain(UiText.WorldStatus(world.Status));
            row.ShouldContain(world.Characters == 1 ? "1 character" : world.Characters + " characters");
        }
        answer.Worlds.Where(AccountFlow.CanEnter).Select(w => w.Status).ShouldBe([WorldStatuses.Normal, WorldStatuses.Busy, WorldStatuses.Full]);
        answer.Worlds.Where(AccountFlow.CanCreateOn).Select(w => w.Id).ShouldBe(["alpha", "gamma"]);
        UiText.WorldRow("Beta", WorldStatuses.Busy, 0, false, true).ShouldContain("no new characters");
        UiText.WorldRow("Delta", WorldStatuses.Closed, 2, true, false).ShouldContain("cannot be entered");
        UiText.WorldRow("This server", WorldStatuses.Normal, -1, true, true).ShouldBe("This server\nOpen", "an unknown count is not said");
    }

    [Fact]
    public void A_row_that_is_not_a_world_is_left_out_and_a_long_name_is_cut()
    {
        var answer = AccountJson.ReadWorlds(Encoding.UTF8.GetBytes(List("main",
            World("main", WorldStatuses.Normal),
            "{\"id\":\"../admin\",\"name\":\"x\",\"address\":null,\"status\":\"normal\",\"new_characters\":true,\"characters\":0}",
            "{\"id\":\"long\",\"name\":\"" + new string('N', 60) + "\",\"status\":\"normal\",\"new_characters\":true,\"characters\":0}")))!;
        answer.Worlds.Select(w => w.Id).ShouldBe(["main", "long"]);
        answer.Worlds[1].Name.Length.ShouldBe(WorldIds.MaxNameLength);
        answer.Worlds[1].Address.ShouldBeNull("a missing address is the one signed in on");
        AccountJson.ReadWorlds(Encoding.UTF8.GetBytes("{\"worlds\":[{\"id\":\"main\"}]}")).ShouldBeNull();
    }

    [Fact]
    public void Signing_in_shows_the_select_with_every_world_and_nothing_entered()
    {
        var (flow, _) = AtSelect(Every);
        flow.Worlds.Count.ShouldBe(5);
        (flow.World, flow.Characters.Count, flow.NoWorldList).ShouldBe((null, 0, false));
        flow.PlayAddress.ShouldBe(Config().ServerUrl);
    }

    // ---- the default choice ----

    [Theory]
    [InlineData(null, "alpha", "alpha")]           // nothing stored: the world that answered
    [InlineData("gamma", "alpha", "gamma")]        // the last world played
    [InlineData("delta", "alpha", "alpha")]        // the last one is closed: not chosen
    [InlineData("gone", "omega", "alpha")]         // neither can be: the first that can be entered
    public void The_default_choice_is_the_last_world_played_then_the_one_that_answered_then_the_first_open(string? stored, string current, string expected)
    {
        var worlds = AccountJson.ReadWorlds(Encoding.UTF8.GetBytes(Every))!.Worlds;
        AccountFlow.DefaultChoice(worlds, stored, current).ShouldBe(expected);
        AccountFlow.DefaultChoice(worlds.Where(w => !AccountFlow.CanEnter(w)).ToList(), stored, current).ShouldBeNull("no world can be entered");
    }

    [Fact]
    public void The_device_remembers_the_last_world_per_account_and_chooses_it()
    {
        var store = new MemoryStore();
        var (flow, http) = AtSelect(Every, store);
        flow.Chosen.ShouldBe("alpha");
        Enter(flow, http, "gamma", One);
        store.Kept.ShouldBeEmpty("entering is not playing");
        flow.RememberPlayed();
        store.Kept.Values.Single().ShouldBe("gamma");
        store.Kept.Keys.Single().ShouldMatch("^[0-9a-f]{32}$", "the file names no account: a hash of the username");

        (flow, _) = AtSelect(Every, store, username: "  ADA ");
        flow.Chosen.ShouldBe("gamma", "the same account in another letter case");
        (flow, _) = AtSelect(Every, store, username: "bob");
        flow.Chosen.ShouldBe("alpha", "another account on the device has its own");
    }

    [Fact]
    public void The_stored_preference_is_read_back_and_a_bad_world_id_is_dropped()
    {
        var preferences = new UserPreferences();
        preferences.LastWorlds[AccountFlow.AccountKey("ada")] = "alpha";
        var read = UserPreferences.Parse(preferences.ToJson());
        read.LastWorlds.ShouldBe(preferences.LastWorlds);
        UserPreferences.Parse("{\"last_worlds\":{\"k\":\"Not A World\",\"j\":7,\"m\":\"main\"}}"u8).LastWorlds.ShouldBe(new Dictionary<string, string> { ["m"] = "main" });
    }

    // ---- what can be entered ----

    [Theory]
    [InlineData("delta")]
    [InlineData("omega")]
    public void A_closed_or_offline_world_is_listed_but_cannot_be_chosen_or_entered(string id)
    {
        var (flow, http) = AtSelect(Every);
        var sent = http.Sent.Count;
        flow.Choose(id);
        flow.Chosen.ShouldBe("alpha");
        flow.EnterWorld();
        http.Sent.Count.ShouldBe(sent + 1, "the chosen world is entered, never the closed one");
        http.Last.Url.ShouldEndWith("?world=alpha");
    }

    [Fact]
    public void A_world_that_takes_no_new_characters_offers_none_and_sends_none()
    {
        var (flow, http) = AtSelect(Every);
        Enter(flow, http, "beta");
        flow.CanCreate.ShouldBeFalse();
        flow.OpenCreation();
        flow.Screen.ShouldBe(AccountScreen.Characters);
        var sent = http.Sent.Count;
        flow.Create("Ada");
        http.Sent.Count.ShouldBe(sent);
    }

    [Fact]
    public void A_creation_refused_because_the_world_closed_is_said_in_words()
    {
        var (flow, http) = AtSelect(Every);
        Enter(flow, http, "alpha");
        flow.OpenCreation();
        flow.Create("Ada");
        http.Answer(409, "{\"error\":\"world_closed\"}");
        flow.Update();
        (flow.Notice, flow.Error, flow.Screen).ShouldBe((AccountNotice.Refused, AccountErrors.WorldClosed, AccountScreen.Creation));
        UiText.Account(flow.Notice, flow.Error, 0).ShouldContain("no new characters");
    }

    // ---- the world in the requests ----

    [Fact]
    public void The_world_is_named_in_every_character_request()
    {
        var (flow, http) = AtSelect(Every);
        Enter(flow, http, "gamma", One);
        http.Last.Url.ShouldBe("http://127.0.0.1:7780/account/characters?world=gamma");
        flow.OpenCreation();
        flow.Create("Ada");
        (http.Last.Method, http.Last.Url).ShouldBe(("POST", "http://127.0.0.1:7780/account/characters"));
        JsonDocument.Parse(http.Last.Body!).RootElement.GetProperty("world").GetString().ShouldBe("gamma");
        http.Answer(201, "{}");
        flow.Update();
        http.Last.Url.ShouldEndWith("/account/characters?world=gamma");   // and the list after it
        http.Answer(200, One);
        flow.Update();
        flow.Delete("c1");
        flow.Delete("c1");
        (http.Last.Method, http.Last.Url).ShouldBe(("DELETE", "http://127.0.0.1:7780/account/characters/c1?world=gamma"));
    }

    [Fact]
    public void Back_from_the_list_goes_to_the_select_and_asks_for_the_worlds_again()
    {
        var (flow, http) = AtSelect(Every);
        Enter(flow, http, "gamma", One);
        flow.OpenWorlds();
        (flow.Screen, flow.World, flow.Characters.Count).ShouldBe((AccountScreen.Worlds, null, 0));
        http.Last.Url.ShouldEndWith("/account/worlds");
        http.Answer(200, Every);
        flow.Update();
        flow.Chosen.ShouldBe("gamma", "the choice stays");
    }

    [Fact]
    public void A_server_without_a_world_list_is_one_world_whose_requests_name_none()
    {
        var http = new FakeTransport();
        var flow = new AccountFlow(Config(), http);
        flow.SignIn("ada", "secret-password");
        http.Answer(200, Session);
        flow.Update();
        http.Answer(404, string.Empty);
        flow.Update();
        (flow.Screen, flow.NoWorldList, flow.Worlds.Single(), flow.Chosen).ShouldBe((AccountScreen.Worlds, true, AccountFlow.ThisServer, string.Empty));
        flow.EnterWorld();
        http.Last.Url.ShouldBe("http://127.0.0.1:7780/account/characters");
        http.Answer(200, Empty);
        flow.Update();
        flow.Screen.ShouldBe(AccountScreen.Characters);
        flow.CanCreate.ShouldBeTrue();
        flow.Create("Ada");
        JsonDocument.Parse(http.Last.Body!).RootElement.TryGetProperty("world", out _).ShouldBeFalse();
        flow.PlayAddress.ShouldBe(Config().ServerUrl);
    }

    [Fact]
    public void A_world_gone_since_the_list_keeps_the_select()
    {
        var (flow, http) = AtSelect(Every);
        flow.EnterWorld();
        http.Answer(404, "{\"error\":\"unknown_world\"}");
        flow.Update();
        (flow.Screen, flow.World, flow.Error).ShouldBe((AccountScreen.Worlds, null, AccountErrors.UnknownWorld));
    }

    // ---- the address ----

    [Theory]
    [InlineData("ws://127.0.0.1:7801/ws", false, TransportVerdict.CleartextRefused)]
    [InlineData("http://play.example.test/ws", false, TransportVerdict.Invalid)]
    [InlineData("wss:///ws", false, TransportVerdict.Invalid)]
    [InlineData("wss://alpha.example.test/ws", false, null)]
    [InlineData("ws://127.0.0.1:7801/ws", true, null)]
    public void The_worlds_address_is_judged_by_the_transport_policy_before_anything_is_asked(string address, bool debug, TransportVerdict? refused)
    {
        var config = debug ? Config() : Config(release: true);
        var (flow, http) = AtSelect(List("alpha", World("alpha", WorldStatuses.Normal, address: address)), config: config);
        var sent = http.Sent.Count;
        flow.EnterWorld();
        flow.AddressRefusal.ShouldBe(refused);
        UiText.WorldAddressRefused(refused ?? TransportVerdict.Invalid).Length.ShouldBeGreaterThan(20);
        if (refused is null)
        {
            http.Sent.Count.ShouldBe(sent + 1);
            return;
        }
        (http.Sent.Count, flow.Screen, flow.World).ShouldBe((sent, AccountScreen.Worlds, null));
        flow.ClearRefusal();
        flow.AddressRefusal.ShouldBeNull();
    }

    // ---- the session: the address, the bye reasons, the resume ----

    private sealed class Socket : IClientSocket
    {
        public readonly Queue<SocketEvent> Events = new();
        public readonly List<string> Urls = new();

        public void Open(string url) => Urls.Add(url);

        public void Send(byte[] utf8) { }

        public void Close() { }

        public bool TryDequeue(out SocketEvent socketEvent) => Events.TryDequeue(out socketEvent);

        public void Push(ServerMessage message) => Events.Enqueue(new SocketEvent(SocketEventKind.Message, message));
    }

    private static DisplayBundle Bundle()
    {
        var file = ClientBundleExporter.Export(TestGrids.SampleContent);
        DisplayBundle.TryRead(file.FileBytes, out var bundle, out _).ShouldBe(BundleStatus.Ok);
        return bundle!;
    }

    /// <summary>A session signed in, on world "gamma" (at ws://127.0.0.1:7803/ws), playing c1.</summary>
    private static (ClientSession Session, Socket Socket, FakeTransport Http, MemoryStore Store) Playing()
    {
        var socket = new Socket();
        var http = new FakeTransport();
        var store = new MemoryStore();
        var session = new ClientSession(Config(), Bundle(), socket, new Pcg32Random(1), http);
        session.Accounts.WorldStore = store;
        session.Accounts.SignIn("ada", "secret-password");
        http.Answer(200, Session);
        session.Update(0, 0);
        http.Answer(200, Every);
        session.Update(0, 0);
        session.Accounts.Choose("gamma");
        session.Accounts.EnterWorld();
        http.Answer(200, One);
        session.Update(0, 0);
        session.Play("c1", 0);
        socket.Events.Enqueue(new SocketEvent(SocketEventKind.Opened));
        socket.Push(new WelcomeMessage(1, 1, "map.starter_meadow", 10, null, "resume-token"));
        session.Update(0, 0);
        session.Connection.Phase.ShouldBe(ConnectionPhase.Online);
        return (session, socket, http, store);
    }

    [Fact]
    public void Playing_connects_to_the_chosen_worlds_address_and_remembers_the_world()
    {
        var (session, socket, _, store) = Playing();
        socket.Urls.ShouldBe(["ws://127.0.0.1:7803/ws"]);
        session.PlayUrl.ShouldBe("ws://127.0.0.1:7803/ws");
        store.Kept.Values.Single().ShouldBe("gamma");
    }

    [Fact]
    public void A_release_build_never_opens_a_plain_world_address()
    {
        var socket = new Socket();
        var http = new FakeTransport();
        var session = new ClientSession(Config(release: true), Bundle(), socket, new Pcg32Random(1), http);
        session.Accounts.SignIn("ada", "secret-password");
        http.Answer(200, Session);
        session.Update(0, 0);
        http.Answer(200, Every);
        session.Update(0, 0);
        session.Accounts.EnterWorld();
        session.Accounts.AddressRefusal.ShouldBe(TransportVerdict.CleartextRefused);
        session.Play("c1", 0);
        session.Update(1, 1);
        (socket.Urls.Count, session.Connection.Phase).ShouldBe((0, ConnectionPhase.LoginScreen));
    }

    [Fact]
    public void A_resume_goes_back_to_the_same_world()
    {
        var (session, socket, _, _) = Playing();
        socket.Events.Enqueue(new SocketEvent(SocketEventKind.Closed));
        session.Update(1, 1);
        session.Update(10, 10);
        socket.Urls.ShouldBe(["ws://127.0.0.1:7803/ws", "ws://127.0.0.1:7803/ws"]);
    }

    [Fact]
    public void Bye_wrong_world_is_said_and_leads_back_to_the_select()
    {
        var (session, socket, http, _) = Playing();
        socket.Push(new ByeMessage(ByeReasons.WrongWorld));
        session.Update(1, 1);
        (session.Connection.Phase, session.Connection.Notice).ShouldBe((ConnectionPhase.LoginScreen, ConnectionNotice.WrongWorld));
        (session.Accounts.Screen, session.Accounts.World).ShouldBe((AccountScreen.Worlds, null));
        http.Last.Url.ShouldEndWith("/account/worlds");
        UiText.Notice(ConnectionNotice.WrongWorld).ShouldContain("another server");
    }

    [Fact]
    public void Bye_replaced_is_said_and_its_button_leads_back_to_the_select_still_saying_why()
    {
        var (session, socket, http, _) = Playing();
        socket.Push(new ByeMessage(ByeReasons.Replaced));
        session.Update(1, 1);
        (session.Connection.Phase, session.Accounts.Screen).ShouldBe((ConnectionPhase.Stopped, AccountScreen.Characters), "it waits for the player");
        session.BackToLogin();
        session.Update(1, 1);
        (session.Connection.Phase, session.Connection.Notice).ShouldBe((ConnectionPhase.LoginScreen, ConnectionNotice.Replaced));
        session.Accounts.Screen.ShouldBe(AccountScreen.Worlds);
        http.Last.Url.ShouldEndWith("/account/worlds");
        UiText.Notice(ConnectionNotice.Replaced).ShouldContain("another device or server");
    }

    [Fact]
    public void Any_other_end_of_a_game_goes_back_to_the_same_worlds_list()
    {
        var (session, socket, http, _) = Playing();
        socket.Push(new ByeMessage(ByeReasons.Logout));
        session.Update(1, 1);
        (session.Accounts.World?.Id, http.Last.Url).ShouldBe(("gamma", "http://127.0.0.1:7780/account/characters?world=gamma"));
    }

    // ---- the list's own refresh ----

    [Fact]
    public void The_list_refreshes_by_itself_while_the_select_shows_and_quietly()
    {
        var config = Config();
        config.WorldListRefreshSeconds = 30;
        var http = new FakeTransport();
        var flow = new AccountFlow(config, http);
        flow.Tick(100);
        flow.SignIn("ada", "secret-password");
        http.Answer(200, Session);
        flow.Update();
        http.Answer(200, Every);
        flow.Update();
        var sent = http.Sent.Count;
        flow.Tick(129);
        http.Sent.Count.ShouldBe(sent);
        flow.Tick(130);
        http.Sent.Count.ShouldBe(sent + 1);
        (flow.Busy, flow.Waiting).ShouldBe((true, false), "the screen does not wait for it");
        flow.EnterWorld();   // pressed while it is on its way: done once it has come
        http.Sent.Count.ShouldBe(sent + 1);
        http.Answer(200, Every);
        flow.Update();
        http.Last.Url.ShouldEndWith("/account/characters?world=alpha");
        http.Answer(200, Empty);
        flow.Update();
        flow.Screen.ShouldBe(AccountScreen.Characters);
        flow.Tick(1000);
        http.Sent.Count.ShouldBe(sent + 2, "not while the character list shows");
    }

    [Fact]
    public void Signing_out_while_the_list_refreshes_drops_the_token_at_once_and_ignores_the_list()
    {
        var (flow, http) = AtSelect(Every);
        flow.Tick(1000);
        flow.Busy.ShouldBeTrue();
        flow.SignOut();
        (flow.SignedIn, flow.Screen).ShouldBe((false, AccountScreen.SignIn));
        http.Answer(200, Every);
        flow.Update();
        (flow.Screen, flow.Worlds.Count).ShouldBe((AccountScreen.SignIn, 0));
        (http.Last.Url, http.Last.Token).ShouldBe(("http://127.0.0.1:7780/account/logout", Token), "the sign-out follows the refresh");
    }

    [Fact]
    public void A_frame_on_the_select_allocates_nothing()
    {
        var (flow, _) = AtSelect(Every);
        flow.Tick(1);   // schedules nothing new: the answer set the next refresh 30 s on
        AllocationProbe.MinAllocatedBytes(() =>
        {
            flow.Update();
            flow.Tick(2);
        }).ShouldBe(0);
    }

    [Fact]
    public void Password_and_deletion_open_from_the_select_and_lead_back_to_it()
    {
        var (flow, http) = AtSelect(Every);
        flow.OpenPassword();
        flow.Screen.ShouldBe(AccountScreen.Password);
        flow.ClosePassword();
        flow.Screen.ShouldBe(AccountScreen.Worlds);
        flow.OpenPassword();
        flow.ChangePassword("secret-password", "another-password", "another-password").ShouldBeTrue();
        http.Answer(200, Session);
        flow.Update();
        (flow.Screen, flow.Notice).ShouldBe((AccountScreen.Worlds, AccountNotice.PasswordChanged));
        flow.OpenDeleteAccount();
        flow.CloseDeleteAccount();
        flow.Screen.ShouldBe(AccountScreen.Worlds);
    }
}
