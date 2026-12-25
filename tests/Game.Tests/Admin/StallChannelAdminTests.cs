using System.Text.Json;
using Game.Server.Accounts;
using Game.Server.Admin;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Accounts;
using Game.Tests.Network;
using Game.Tests.Vending;

namespace Game.Tests.Admin;

/// <summary>
/// T-1050 over a real gateway with its admin API: the open stalls and one stall's listings from memory (paged, within the world scope), <c>close_stall</c> for a stall
/// whose owner plays and one whose owner logged out, <c>move_character_channel</c>'s refusals in words, each channel's load in the status, the character's place, and the
/// role table: refused below <c>gm</c> with nothing changed, audited when run.
/// </summary>
[Collection(TimingCollection.Name)]   // real connections and a stall that stands after its owner logs out
public class StallChannelAdminTests
{
    /// <summary>A rig with every command whose store also knows the characters made here (as the database would), and one character, Lyra, playing.</summary>
    private static async Task<(AdminRig Rig, MemoryAdminStore Audit, Guid Character, TestClient Player)> PlayingAsync(string name = "ada", string character = "Lyra",
        Game.Content.Registry.ContentDatabase? content = null)
    {
        var memory = new MemoryAccountStore();
        var audit = new MemoryAdminStore(memory);
        var store = new KnownCharacters(audit);
        var rig = await AdminRig.StartAsync(o => o with { RateLimitBurst = 500 }, store: store, accounts: new AccountRigOptions(memory, new FakeHasher(), new AccountLimits(),
            new FakeTime { Now = DateTimeOffset.UtcNow }), commands: AdminCommandTable.AllCommands(), content: content);
        var (id, player) = await JoinAsync(rig, store, name, character);
        rig.Http.Staff = ("oidc|kim", "Kim", StaffRoles.Gm);
        return (rig, audit, id, player);
    }

    private static async Task<(Guid Id, TestClient Player)> JoinAsync(AdminRig rig, KnownCharacters store, string name, string character)
    {
        var session = (await rig.Game.Accounts!.RegisterAsync(name, ServiceRig.Password, "a", default)).Value!.Token;
        var made = (await rig.Game.Accounts.CreateAsync(session, character, default)).Value!.Id;
        var account = rig.Accounts!.AccountList.Single(a => a.Username == name).Id;
        store.Add(new AdminCharacter(Guid.Parse(made), account, 0, character, character.ToLowerInvariant(), "job.novice", DateTime.UtcNow, null, WorldIds.Main));
        var player = await rig.Game.PlayAsync(session, made);
        await player.WaitForAsync<WelcomeMessage>();
        return (Guid.Parse(made), player);
    }

    /// <summary>Asks for the stalls until the board (made at the end of a tick) shows what the test waits for.</summary>
    private static async Task BoardAsync(AdminRig rig, Func<JsonElement, bool> done, string what)
    {
        for (var deadline = Environment.TickCount64 + TestTimeouts.RealWaitMs; ; await Task.Delay(20))
        {
            var (status, body, _) = await rig.Http.GetAsync(AdminPaths.Stalls);
            if (status == 200 && done(body.GetProperty("items"))) return;
            if (Environment.TickCount64 > deadline) throw new ShouldAssertException($"timed out waiting for {what}: {body}");
        }
    }

    private static Dictionary<string, object> Body(Guid character, params (string Key, object Value)[] more)
    {
        var body = new Dictionary<string, object> { ["character_id"] = character.ToString(), ["reason"] = "ticket 77: stall left open" };
        foreach (var (key, value) in more) body[key] = value;
        return body;
    }

    [Theory]
    [InlineData(AdminActions.CloseStall)]
    [InlineData(AdminActions.MoveCharacterChannel)]
    public async Task Support_is_refused_both_commands_and_nothing_is_changed_or_audited(string action)
    {
        var (rig, audit, character, player) = await PlayingAsync();
        await using var _ = rig;
        using var __ = player;
        await GatewayStallTests.OpenAsync(rig.Game, player);
        rig.Http.Staff = ("oidc|sam", "Sam", StaffRoles.Support);

        var (status, body, _) = await rig.Http.PostAsync(AdminPaths.Commands + "/" + action, Body(character, ("channel", 2)));

        (status, body.GetProperty("error").GetString()).ShouldBe((403, AdminErrors.Forbidden));
        audit.Audit.ShouldBeEmpty();
        rig.Game.Gateway.LinkOfCharacter(character)!.Vending.ShouldBeTrue("the stall is still open");
        var (_, commands, _) = await rig.Http.GetAsync(AdminPaths.Commands);
        commands.GetProperty("commands").EnumerateArray().Single(c => c.GetProperty("action").GetString() == action).GetProperty("lowest_role").GetString().ShouldBe(StaffRoles.Gm);
    }

    [Fact]
    public async Task A_gm_lists_the_stalls_reads_one_and_closes_it_while_its_owner_plays()
    {
        var (rig, audit, character, player) = await PlayingAsync();
        await using var _ = rig;
        using var __ = player;
        var (opened, entry) = await GatewayStallTests.OpenAsync(rig.Game, player, price: 40, quantity: 2);

        rig.Http.Staff = ("oidc|sam", "Sam", StaffRoles.Support);   // reading is any role's
        await BoardAsync(rig, items => items.GetArrayLength() == 1, "the stall on the board");
        var (status, list, _) = await rig.Http.GetAsync(AdminPaths.Stalls);
        status.ShouldBe(200);
        var row = list.GetProperty("items")[0];
        (row.GetProperty("character_id").GetGuid(), row.GetProperty("name").GetString(), row.GetProperty("stall").GetInt64(), row.GetProperty("sign").GetString())
            .ShouldBe((character, "Lyra", opened.Stall, StallSigns.Supplies));
        (row.GetProperty("map_id").GetString(), row.GetProperty("items").GetInt32(), row.GetProperty("owner_online").GetBoolean()).ShouldBe((rig.Game.Start.MapId, 1, true));
        row.GetProperty("channel").GetInt32().ShouldBe(rig.Game.World.ChannelOf(new Game.Server.World.EntityId(player.Id)));
        list.GetProperty("next").ValueKind.ShouldBe(JsonValueKind.Null);

        var (detailStatus, detail, _) = await rig.Http.GetAsync($"{AdminPaths.Stalls}/{character}");
        detailStatus.ShouldBe(200);
        var line = detail.GetProperty("listings").EnumerateArray().ShouldHaveSingleItem();
        (line.GetProperty("entry_id").GetInt64(), line.GetProperty("quantity").GetInt32(), line.GetProperty("price").GetInt64()).ShouldBe((entry, 2, 40L));
        detail.GetProperty("proceeds").GetInt64().ShouldBe(0);
        (await rig.Http.GetAsync($"{AdminPaths.Stalls}/{Guid.NewGuid()}")).Status.ShouldBe(404, "no stall of that character");

        rig.Http.Staff = ("oidc|kim", "Kim", StaffRoles.Gm);
        var (closeStatus, closed, _) = await rig.Http.PostAsync(AdminPaths.Commands + "/" + AdminActions.CloseStall, Body(character));
        closeStatus.ShouldBe(200, closed.ToString());
        closed.GetProperty("outcome").GetString().ShouldBe(AdminOutcomes.Done);
        var told = await player.WaitForAsync<StallMessage>(m => m.Notice == StallNotices.Closed);
        (told.Open, told.Reason).ShouldBe((false, StallEnds.Closed), "the owner is told its stall closed");
        var auditRow = audit.Audit.ShouldHaveSingleItem();
        (auditRow.Action, auditRow.TargetKind, auditRow.TargetId, auditRow.StaffRole, auditRow.Reason, auditRow.Id)
            .ShouldBe((AdminActions.CloseStall, AdminTargetKinds.Character, character.ToString(), StaffRoles.Gm, "ticket 77: stall left open", closed.GetProperty("audit_id").GetInt64()));
        auditRow.Before.ShouldContain($"\"stall\":{opened.Stall}");
        auditRow.After.ShouldContain("\"open\":false");
        rig.Game.World.LocationOf(new Game.Server.World.EntityId(player.Id)).ShouldNotBeNull("an owner who plays stays in the world");
        await BoardAsync(rig, items => items.GetArrayLength() == 0, "the board without it");

        var (again, refused, _) = await rig.Http.PostAsync(AdminPaths.Commands + "/" + AdminActions.CloseStall, Body(character));
        (again, refused.GetProperty("error").GetString()).ShouldBe((409, AdminErrors.NoStall));
        audit.Audit.Count.ShouldBe(1, "a refusal writes no row");
    }

    [Fact]
    public async Task A_stall_whose_owner_logged_out_is_closed_and_its_character_leaves_the_world_saved()
    {
        var (rig, audit, character, player) = await PlayingAsync();
        await using var _ = rig;
        await GatewayStallTests.OpenAsync(rig.Game, player);
        var entity = new Game.Server.World.EntityId(player.Id);
        await player.SendAsync(new LogoutMessage());
        (await player.WaitForByeAsync()).ShouldBe(ByeReasons.Logout);
        player.Dispose();
        Poll.Until(() => rig.Game.Gateway.OfflineStalls, n => n == 1, "the stall without its owner");
        await BoardAsync(rig, items => items.GetArrayLength() == 1 && !items[0].GetProperty("owner_online").GetBoolean(), "the board says the owner is away");
        var (_, place, _) = await rig.Http.GetAsync($"{AdminPaths.Characters}/{character}");
        (place.GetProperty("place").GetProperty("stall_open").GetBoolean(), place.GetProperty("place").GetProperty("away").GetBoolean()).ShouldBe((true, true));

        var (status, body, _) = await rig.Http.PostAsync(AdminPaths.Commands + "/" + AdminActions.CloseStall, Body(character));

        status.ShouldBe(200, body.ToString());
        body.GetProperty("result").GetProperty("owner_online").GetBoolean().ShouldBeFalse();
        Poll.Until(() => rig.Game.World.LocationOf(entity), where => where is null, "the character left with its stall");
        rig.Game.Gateway.OfflineStalls.ShouldBe(0);
        audit.Audit.ShouldHaveSingleItem().Before.ShouldContain("\"owner_online\":false");
        var (gone, refused, _) = await rig.Http.PostAsync(AdminPaths.Commands + "/" + AdminActions.CloseStall, Body(character));
        (gone, refused.GetProperty("error").GetString()).ShouldBe((409, AdminErrors.NotInWorld));
    }

    [Fact]
    public async Task The_stall_list_pages_by_stall_number_and_answers_only_a_scope_that_reaches_this_world()
    {
        var (rig, _, first, player) = await PlayingAsync();
        await using var _ = rig;
        using var __ = player;
        var (second, other) = await JoinAsync(rig, (KnownCharacters)rig.Store, "bryn", "Bryn");
        using var ___ = other;
        var zone = StallKit.Cells(rig.Game.Content).Stall;
        var (a, _) = await GatewayStallTests.OpenAsync(rig.Game, player);
        var (b, _) = await GatewayStallTests.OpenAsync(rig.Game, other, cell: new GridCell(zone.X + 2, zone.Y));
        await BoardAsync(rig, items => items.GetArrayLength() == 2, "both stalls on the board");

        var (_, page1, _) = await rig.Http.GetAsync(AdminPaths.Stalls + "?limit=1");
        page1.GetProperty("items").EnumerateArray().Single().GetProperty("character_id").GetGuid().ShouldBe(a.Stall < b.Stall ? first : second, "oldest stall first");
        var next = page1.GetProperty("next").GetString()!;
        var (_, page2, _) = await rig.Http.GetAsync(AdminPaths.Stalls + "?limit=1&after=" + next);
        page2.GetProperty("items").EnumerateArray().Single().GetProperty("character_id").GetGuid().ShouldBe(a.Stall < b.Stall ? second : first);
        page2.GetProperty("next").ValueKind.ShouldBe(JsonValueKind.Null);
        (await rig.Http.GetAsync(AdminPaths.Stalls + "?after=x")).Status.ShouldBe(400);
        (await rig.Http.GetAsync(AdminPaths.Stalls + "?limit=0")).Status.ShouldBe(400);

        rig.Http.Worlds = "west";
        var (outside, refused, _) = await rig.Http.GetAsync(AdminPaths.Stalls);
        (outside, refused.GetProperty("error").GetString()).ShouldBe((403, AdminErrors.OutOfScope));
        (await rig.Http.GetAsync($"{AdminPaths.Stalls}/{first}")).Status.ShouldBe(403);
        rig.Http.Worlds = WorldIds.Main;
        (await rig.Http.GetAsync(AdminPaths.Stalls)).Status.ShouldBe(200, "a GM of this world only");
        var (closed, _, _) = await rig.Http.PostAsync(AdminPaths.Commands + "/" + AdminActions.CloseStall, Body(first));
        closed.ShouldBe(200, "the character is of this world");
    }

    [Fact]
    public async Task A_channel_move_is_refused_in_words_and_the_status_and_the_character_show_the_channels()
    {
        var (rig, audit, character, player) = await PlayingAsync();
        await using var _ = rig;
        using var __ = player;
        var entity = new Game.Server.World.EntityId(player.Id);
        rig.Game.World.IsChanneled(rig.Game.Start.MapId).ShouldBeTrue("the game's start map has channels");

        var (_, status, _) = await rig.Http.GetAsync(AdminPaths.Status);
        var channel = status.GetProperty("channels").EnumerateArray().Single(c => c.GetProperty("map_id").GetString() == rig.Game.Start.MapId);
        (channel.GetProperty("channel").GetInt32(), channel.GetProperty("players").GetInt32()).ShouldBe((1, 1));
        channel.GetProperty("limit").GetInt32().ShouldBe(rig.Game.Content.Maps.Get(rig.Game.Start.MapId).Channels!.Players);
        status.GetProperty("instances").EnumerateArray().Single(i => i.GetProperty("map_id").GetString() == rig.Game.Start.MapId).GetProperty("channel").GetInt32().ShouldBe(1);
        var (_, detail, _) = await rig.Http.GetAsync($"{AdminPaths.Characters}/{character}");
        (detail.GetProperty("place").GetProperty("map_id").GetString(), detail.GetProperty("place").GetProperty("channel").GetInt32()).ShouldBe((rig.Game.Start.MapId, 1));

        async Task<(int, string?)> MoveAsync(object channelField)
        {
            var (code, body, _) = await rig.Http.PostAsync(AdminPaths.Commands + "/" + AdminActions.MoveCharacterChannel, Body(character, ("channel", channelField)));
            return (code, body.GetProperty("error").GetString());
        }

        (await MoveAsync(1)).ShouldBe((409, AdminErrors.SameChannel));
        (await MoveAsync(2)).ShouldBe((409, AdminErrors.UnknownChannel), "only channel 1 is open");
        (await MoveAsync(0)).ShouldBe((400, AdminErrors.InvalidRequest));
        (await MoveAsync("2")).ShouldBe((400, AdminErrors.InvalidRequest));
        var (missing, body, _) = await rig.Http.PostAsync(AdminPaths.Commands + "/" + AdminActions.MoveCharacterChannel, Body(Guid.NewGuid(), ("channel", 2)));
        (missing, body.GetProperty("error").GetString()).ShouldBe((409, AdminErrors.NotInWorld));
        audit.Audit.ShouldBeEmpty("refused: nothing changed and no row");
        rig.Game.World.ChannelOf(entity).ShouldBe(1);
    }

    [Fact]
    public async Task A_gm_moves_a_character_to_another_channel_and_it_is_audited()
    {
        // The plaza with two characters a channel: Lyra and Bryn on channel 1, Cato on channel 2.
        var (rig, audit, character, player) = await PlayingAsync(content: Game.Tests.Channels.GatewayChannelTests.Content(players: 2));
        await using var _ = rig;
        using var __ = player;
        var store = (KnownCharacters)rig.Store;
        var (brynId, bryn) = await JoinAsync(rig, store, "bryn", "Bryn");
        using var ___ = bryn;
        var (_, cato) = await JoinAsync(rig, store, "cato", "Cato");
        using var ____ = cato;
        var entity = new Game.Server.World.EntityId(player.Id);
        (rig.Game.World.ChannelOf(entity), rig.Game.World.ChannelOf(new Game.Server.World.EntityId(cato.Id))).ShouldBe((1, 2));

        var (status, body, _) = await rig.Http.PostAsync(AdminPaths.Commands + "/" + AdminActions.MoveCharacterChannel, Body(character, ("channel", 2)));

        status.ShouldBe(200, body.ToString());
        body.GetProperty("outcome").GetString().ShouldBe(AdminOutcomes.Done);
        var result = body.GetProperty("result");
        (result.GetProperty("map").GetString(), result.GetProperty("from_channel").GetInt32(), result.GetProperty("to_channel").GetInt32()).ShouldBe((rig.Game.Start.MapId, 1, 2));
        rig.Game.World.ChannelOf(entity).ShouldBe(2);
        (await player.WaitForAsync<ChannelsMessage>(m => m.Current == 2)).MapId.ShouldBe(rig.Game.Start.MapId, "the player sees its new channel");
        var row = audit.Audit.ShouldHaveSingleItem();
        (row.Action, row.TargetId, row.Id).ShouldBe((AdminActions.MoveCharacterChannel, character.ToString(), body.GetProperty("audit_id").GetInt64()));
        (row.Before, row.After).ShouldBe(($"{{\"map\":\"{rig.Game.Start.MapId}\",\"channel\":1}}", $"{{\"map\":\"{rig.Game.Start.MapId}\",\"channel\":2}}"));

        // Channel 2 now holds two: Bryn may not follow.
        var (full, refused, _) = await rig.Http.PostAsync(AdminPaths.Commands + "/" + AdminActions.MoveCharacterChannel, Body(brynId, ("channel", 2)));
        (full, refused.GetProperty("error").GetString()).ShouldBe((409, AdminErrors.ChannelFull));
        audit.Audit.Count.ShouldBe(1);
    }

    /// <summary>The memory store, which also finds the characters a test made (as the database finds every character).</summary>
    private sealed class KnownCharacters(MemoryAdminStore inner) : IAdminStore
    {
        private readonly Dictionary<Guid, AdminCharacter> _characters = new();

        public void Add(AdminCharacter character)
        {
            lock (_characters) _characters[character.Id] = character;
        }

        public Task<AdminCharacterDetail?> GetCharacterAsync(Guid id, CancellationToken cancellation)
        {
            lock (_characters) return Task.FromResult(_characters.TryGetValue(id, out var c) ? new AdminCharacterDetail(c, null) : null);
        }

        public Task<AdminPage<AdminAccount>> FindAccountsAsync(AccountQuery query, CancellationToken cancellation) => inner.FindAccountsAsync(query, cancellation);

        public Task<(AdminAccount Account, IReadOnlyList<AdminCharacter> Characters)?> GetAccountAsync(Guid id, CancellationToken cancellation) => inner.GetAccountAsync(id, cancellation);

        public Task<AdminPage<AdminCharacter>> FindCharactersAsync(CharacterQuery query, CancellationToken cancellation) => inner.FindCharactersAsync(query, cancellation);

        public Task<AdminPage<AuditRecord>> SearchAuditAsync(AuditQuery query, CancellationToken cancellation) => inner.SearchAuditAsync(query, cancellation);

        public Task<long> AppendAuditAsync(AuditDraft draft, CancellationToken cancellation) => inner.AppendAuditAsync(draft, cancellation);

        public Task<SessionsEnded?> EndSessionsAsync(Guid account, Func<int, AuditDraft> audit, CancellationToken cancellation) => inner.EndSessionsAsync(account, audit, cancellation);
    }
}
