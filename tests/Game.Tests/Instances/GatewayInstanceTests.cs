using Game.Server.Accounts;
using Game.Server.Net;
using Game.Server.World;
using Game.Server.World.Saving;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Accounts;
using Game.Tests.Network;
using Game.Tests.Saving;

namespace Game.Tests.Instances;

/// <summary>
/// T-1020 on the real server stack (sockets, instances on their own threads, the real content): what a player sees of a party dungeon. Entering is a map
/// change like any other; a refusal reaches its owner with its reason; a connection that drops inside keeps its place for the grace period; and a character
/// that logs out inside, or whose grace period ends inside, is saved at the dungeon's exit and comes back there.
/// </summary>
[Collection(TimingCollection.Name)]
public sealed class GatewayInstanceTests
{
    private const string AfterHours = "map.after_hours_floor", Office = "map.office_floor";
    private static readonly GridCell Entry = new(3, 2), Exit = new(30, 5);

    private static async Task<MapInstance> EnterAsync(GatewayRig rig, TestClient client)
    {
        var id = new EntityId(client.Id);
        rig.World.Warp(id, AfterHours, Entry).ShouldBeTrue();
        await client.WaitForAsync<SnapshotMessage>(s => s.MapId == AfterHours);
        rig.World.TryGetInstanceOf(id, out var instance).ShouldBeTrue();
        return instance!;
    }

    [Fact]
    public async Task Entering_is_a_map_change_with_everything_a_fresh_view_brings_and_the_dungeon_ticks_on_a_thread_of_its_own()
    {
        await using var rig = await GatewayRig.StartAsync();
        var (a, b) = (await rig.JoinAsync("first"), await rig.JoinAsync("second"));

        var mine = await EnterAsync(rig, a);
        var theirs = await EnterAsync(rig, b);

        mine.Private.ShouldNotBeNull();
        theirs.ShouldNotBeSameAs(mine, "two players in no party: an instance each");
        rig.World.PrivateInstances.ShouldBe(2);
        var snapshot = a.Messages.OfType<SnapshotMessage>().Last();
        (snapshot.MapId, snapshot.Id).ShouldBe((AfterHours, a.Id));
        snapshot.Entities.Single(e => e.Id == a.Id).Cell.ShouldBe(Entry);
        snapshot.Entities.Select(e => e.Id).ShouldNotContain(b.Id, "the other player is in a dungeon of its own");
        var start = mine.TickNumber;
        await Poll.UntilAsync(() => mine.TickNumber, t => t > start + 5, "the instance ticking");
        // The messages that go by the map still find the player (its skills, stats and events came with the view).
        var index = a.Messages.IndexOf(snapshot);
        await Poll.UntilAsync(() => a.Messages.Skip(index).OfType<StatsMessage>().Any(), ok => ok, "the stats that follow a snapshot");
        // And intents reach the instance: a walk inside it.
        var target = new GridCell(Entry.X + 1, Entry.Y + 1);
        await a.SendAsync(new MoveMessage(target));
        await Poll.UntilAsync(() => a.Seen(a.Id)?.Cell, c => c?.Equals(target) == true, "the walk inside");
    }

    [Fact]
    public async Task A_refused_entry_reaches_its_owner_as_a_rejected_move_with_the_reason()
    {
        await using var rig = await GatewayRig.StartAsync();
        rig.Time.Advance(InstanceKit.Day1);
        var client = await rig.JoinAsync();
        var id = new EntityId(client.Id);
        var day = Game.Server.World.Reload.ServerContent.Build(rig.Content).Calendar.GameDay(InstanceKit.Day1);
        await Poll.UntilAsync(() => rig.World.GetInstance(rig.Start.MapId).Calendar.Known, known => known, "the calendar");
        rig.Progressions.TryGet(id, out var state).ShouldBeTrue();
        state!.DungeonClears[AfterHours] = day;   // it cleared the floor earlier today

        rig.World.Warp(id, AfterHours, Entry).ShouldBeTrue();

        var rejected = await client.WaitForAsync<RejectedMessage>(r => r.Intent == MessageTypes.Move);
        (rejected.Reason, rejected.Cell).ShouldBe((InstanceReasons.LockedOut, Entry));
        rig.World.LocationOf(id).ShouldBe(rig.Start.MapId);
        rig.World.PrivateInstances.ShouldBe(0);
    }

    [Fact]
    public async Task A_connection_that_drops_inside_keeps_its_place_for_the_grace_period_and_resumes_inside()
    {
        await using var rig = await GatewayRig.StartAsync(o => o with { IdleTimeoutMs = 10 * o.GracePeriodMs });
        var player = await rig.JoinAsync("player");
        var id = new EntityId(player.Id);
        var instance = await EnterAsync(rig, player);
        var token = player.Token;

        player.Dispose();
        await Poll.UntilAsync(() => rig.Gateway.CharactersInGrace, n => n == 1, "grace period");
        rig.Clock.Advance(rig.Gateway.Options.GracePeriodMs - 1);
        await Task.Delay(50);
        instance.TryGetEntity(id, out _).ShouldBeTrue("still inside");
        instance.Private!.Closing.ShouldBeFalse();

        var back = await rig.ResumeAsync(token);
        (await back.WaitForAsync<WelcomeMessage>()).MapId.ShouldBe(AfterHours);
        (await back.WaitForAsync<SnapshotMessage>()).MapId.ShouldBe(AfterHours);
        rig.World.TryGetInstanceOf(id, out var now).ShouldBeTrue();
        now.ShouldBeSameAs(instance);

        // After the grace period the character is gone from the instance (and from the world); the instance waits out its own empty grace.
        var again = back.Token;
        back.Dispose();
        await Poll.UntilAsync(() => rig.Gateway.CharactersInGrace, n => n == 1, "grace period again");
        rig.Clock.Advance(rig.Gateway.Options.GracePeriodMs);
        await Poll.UntilAsync(() => rig.World.LocationOf(id), where => where is null, "the character leaving");
        (await (await rig.ResumeAsync(again)).WaitForByeAsync()).ShouldNotBeNull();
        await Poll.UntilAsync(() => instance.Players.Count, n => n == 0, "the instance empty");
        instance.Dropped.ShouldBeFalse("it closes after the map's empty grace, not at once");
    }

    private static async Task<(GatewayRig Rig, MemoryCharacterStore Characters, string Session, string Character)> SavedAsync(Func<GatewayOptions, GatewayOptions>? configure = null)
    {
        var characters = new MemoryCharacterStore();
        var rig = await GatewayRig.StartAsync(configure, accounts: new AccountRigOptions(new MemoryAccountStore(), new FakeHasher(), new AccountLimits(), new FakeTime())
        {
            Characters = characters, SaveOptions = SaveRig.Fast with { LoginWaitMs = 2_000, ShutdownWaitMs = 5_000 },
        });
        var session = (await rig.Accounts!.RegisterAsync("ada", ServiceRig.Password, "a", default)).Value!.Token;
        return (rig, characters, session, (await rig.Accounts.CreateAsync(session, "Lyra", default)).Value!.Id);
    }

    [Fact]
    public async Task A_logout_inside_is_saved_at_the_exit_and_the_next_login_stands_there()
    {
        var (rig, characters, session, character) = await SavedAsync();
        await using var _ = rig;
        var first = await rig.PlayAsync(session, character);
        await first.WaitForAsync<SnapshotMessage>();
        await EnterAsync(rig, first);
        // Every save from inside says the exit, not only the last one.
        await Poll.UntilAsync(() => characters.StateOf(Guid.Parse(character))?.MapId, map => map == Office, "the save after arriving");
        characters.StateOf(Guid.Parse(character))!.Cell.ShouldBe(Exit);

        await first.SendAsync(new LogoutMessage());
        (await first.WaitForByeAsync()).ShouldBe(ByeReasons.Logout);
        var saved = characters.StateOf(Guid.Parse(character))!;
        (saved.MapId, saved.Cell).ShouldBe((Office, Exit));

        var second = await rig.PlayAsync(session, character);
        (await second.WaitForAsync<WelcomeMessage>()).MapId.ShouldBe(Office);
        (await second.WaitForAsync<SnapshotMessage>()).Entities.Single(e => e.Id == second.Id).Cell.ShouldBe(Exit);
        rig.World.TryGetInstanceOf(new EntityId(second.Id), out var where).ShouldBeTrue();
        where!.Private.ShouldBeNull();
    }

    [Fact]
    public async Task The_end_of_the_grace_period_inside_saves_the_exit_too()
    {
        var (rig, characters, session, character) = await SavedAsync(o => o with { GracePeriodMs = 1_000 });
        await using var _ = rig;
        var first = await rig.PlayAsync(session, character);
        await first.WaitForAsync<SnapshotMessage>();
        var instance = await EnterAsync(rig, first);
        var id = new EntityId(first.Id);

        first.Dispose();
        await Poll.UntilAsync(() => rig.Gateway.CharactersInGrace, n => n == 1, "grace");
        rig.Clock.Advance(2_000);
        await Poll.UntilAsync(() => rig.Saves!.Holds(Guid.Parse(character)), held => !held, "given up");

        var saved = characters.StateOf(Guid.Parse(character))!;
        (saved.MapId, saved.Cell).ShouldBe((Office, Exit));
        rig.World.LocationOf(id).ShouldBeNull();
        instance.Dropped.ShouldBeFalse();
    }
}
