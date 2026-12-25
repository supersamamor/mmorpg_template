using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Game.Content.ClientExport;
using Game.Content.Registry;
using Game.Server.Accounts;
using Game.Server.Hosting;
using Game.Server.Net;
using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Inventory;
using Game.Server.World.Saving;
using Game.Shared.Protocol;
using Game.Shared.World;
using Game.Tests.Server;
using Game.Tests.World;

namespace Game.Tests.Network;

/// <summary>
/// The real server stack in-process: the sample content, the real pipeline, instances ticking at 10 Hz on their own threads, and the gateway
/// on a random loopback port. The gateway's clock is a <see cref="ManualClock"/>, so timeouts and the rate limit only move when a test says so.
/// </summary>
public sealed class GatewayRig : IAsyncDisposable
{
    public const string CertificatePassword = "test-only";

    public readonly ContentDatabase Content;
    public readonly string ContentHash;
    public readonly ManualClock Clock = new();
    public readonly ListLog Log = new();
    public readonly GameWorld World;
    public readonly Game.Server.World.Calendar.WorldTime Time = new();   // T-1015: never set unless a test sets it, so the calendar stays unknown and no live event is on
    public readonly Gateway Gateway;
    public readonly Game.Server.World.Duo.DuoRoster Duos = new();   // T-1019: what every instance's duo system reads; a test that runs the duo service gives it this one
    public readonly Game.Server.World.Party.PartyRoster Parties = new();            // T-1021: likewise for the party service and the dungeon queue
    public readonly Game.Server.World.DungeonQueue.QueueRoster QueueRoster = new();   // T-1021: what every instance's queue system reads and answers
    public readonly Game.Server.World.War.WarRoster WarRoster = new();   // T-1026: what every instance's war system reads and answers
    public readonly Game.Shared.Time.IClock TickClock = new SystemClock();   // the clock the tick systems run on (item and duo cooldowns)
    public readonly NewCharacters Start;
    private readonly InstanceRunners _runners;   // T-1020: one per instance, a private instance's from the moment it is made, as Program runs them
    private readonly List<TestClient> _clients = new();
    private GatewayHost? _host;
    private string? _certificateFile;

    private GatewayRig(GatewayOptions options, ContentDatabase content, AccountRigOptions? accounts)
    {
        Content = content;
        var clock = TickClock;
        ContentHash = ClientBundleExporter.Hash(Content);
        var progressions = Progressions;
        CharacterKeeper? keeper = null;
        if (accounts?.Characters is { } characters)
        {
            // T-702: saved characters, as Program wires them.
            Saves = new CharacterSaves(characters, accounts.SaveOptions ?? new CharacterSaveOptions(), clock, accounts.Time, Log);
            Saves.StartAsync().GetAwaiter().GetResult();
            Saves.Open(new CharacterLoader(Content, Saves.NextItemId));
            Inventories = new InMemoryInventoryStore(Saves.NextItemId);
            keeper = new CharacterKeeper(Saves, progressions, Inventories, SavePoints, clock, accounts.Time);
        }
        World = new GameWorld(Content.Grids.Values, ServerPipeline.Create(Content, progressions, Inventories, clock, SavePoints, keeper, Parties, worldTime: Time, duos: Duos, queue: QueueRoster, wars: WarRoster), 1, clock, Log) { Keeper = keeper };
        Start = new NewCharacters(Content);
        ILoginService? login = null;
        var tokens = new ResumeTokens();
        if (accounts is not null)
        {
            Accounts = new AccountService(accounts.Store, accounts.Hasher, new HashQueue(4, 64, TestTimeouts.RealWait), accounts.Limits, Content.Balance, Content.Appearance, Clock, accounts.Time, Log,
                accounts.World) { Worlds = accounts.Worlds };
            login = new AccountLogin(Accounts, new DevLogin(options.Development, options.MaxNameLength, tokens));
        }
        Gateway = new Gateway(World, Start, options, Clock, Log, ContentHash, login, tokens, progress: new OwnProgress(Content, progressions),
            inventory: new OwnInventory(Content.Balance.Inventory, Inventories), keeper: keeper);
        if (accounts?.Worlds is { } worlds && Accounts is not null) Gateway.Presence = new Game.Server.Worlds.WorldPresence(worlds, Accounts.World.Id);   // T-819, as Program wires it
        if (Accounts is not null) Accounts.InWorld = id => Gateway.HoldsCharacter(id) || Saves?.Holds(id) == true;
        if (Accounts is not null) Accounts.SessionsEnded = Gateway.EndSessions;
        if (Accounts is not null)   // T-1024, as Program wires it: a character's stall that stands without its owner closes before the character is deleted
            Accounts.Vacate = async (id, cancellation) =>
            {
                if (!Gateway.EndOfflineStall(id)) return;
                for (var waited = 0; waited < 5000 && (Gateway.HoldsCharacter(id) || Saves?.Holds(id) == true); waited += 20) await Task.Delay(20, cancellation);
            };
        _runners = new InstanceRunners(World, clock, Log);   // after the gateway: its subscriptions to a new instance come first
    }

    /// <summary>The account service (T-701), when the rig was started with one.</summary>
    public AccountService? Accounts { get; }

    /// <summary>The players' inventories (the inventory systems write them; the gateway's own inventory messages read them).</summary>
    public InMemoryInventoryStore Inventories { get; } = new();

    /// <summary>The players' save points.</summary>
    public Game.Server.World.Dialogue.InMemorySavePointStore SavePoints { get; } = new();

    /// <summary>The saved characters (T-702), when the rig was started with a store for them.</summary>
    public CharacterSaves? Saves { get; }

    /// <summary>How the last shutdown's saves ended.</summary>
    public DrainReport? Drained { get; private set; }

    /// <summary>The players' progression (levels, points, skills): tests may set a character up here.</summary>
    public InMemoryProgressionStore Progressions { get; } = new();

    public GatewayHost Host => _host ?? throw new InvalidOperationException("Not started.");

    public Uri Endpoint => Host.Endpoint;

    /// <summary>Starts a rig. <paramref name="tls"/> generates a throw-away self-signed certificate (never stored in the repo).</summary>
    /// <param name="setupWorld">Runs before the instances start ticking (subscribe to their events here).</param>
    /// <param name="content">Content to run instead of the sample content (a test that needs different monster numbers builds it).</param>
    public static async Task<GatewayRig> StartAsync(Func<GatewayOptions, GatewayOptions>? configure = null, bool development = true, bool tls = false,
        Action<GameWorld>? setupWorld = null, ContentDatabase? content = null, AccountRigOptions? accounts = null)
    {
        var options = new GatewayOptions { Development = development, BindAddress = "127.0.0.1", Port = 0, SweepIntervalMs = 10, CloseTimeoutMs = 1_000 };
        string? certificate = null;
        if (tls)
        {
            certificate = Path.Combine(Path.GetTempPath(), $"game-tests-{Guid.NewGuid():N}.pfx");
            WriteSelfSignedCertificate(certificate);
            options = options with { CertificatePath = certificate };
        }
        if (configure is not null) options = configure(options);
        var rig = new GatewayRig(options, content ?? TestGrids.SampleContent, accounts) { _certificateFile = certificate };
        setupWorld?.Invoke(rig.World);
        rig._host = await GatewayHost.StartAsync(rig.Gateway, name => name == options.CertificatePasswordEnv ? CertificatePassword : null,
            rig.Accounts is null ? null : new AccountEndpoints(rig.Accounts, rig.Log));
        rig._runners.Start();
        rig.Gateway.Start();
        return rig;
    }

    /// <summary>The same content with one monster's max HP changed (T-408): a test that needs a target no fight can finish before it is stopped.</summary>
    public static ContentDatabase WithMonsterHp(ContentDatabase db, string monsterId, double maxHp)
    {
        var monster = db.Monsters.Get(monsterId);
        var changed = monster with { Stats = new Dictionary<string, double>(monster.Stats) { ["max_hp"] = maxHp } };
        var monsters = new Registry<Game.Shared.Definitions.MonsterDef>(db.Monsters.All.Select(m => m.Id == monsterId ? changed : m));
        return new ContentDatabase(db.Jobs, db.Skills, db.Items, monsters, db.Statuses, db.Quests, db.Npcs, db.Dialogue, db.Drops, db.Maps,
            db.ExpTables, db.Formulas, db.Elements, db.Balance, db.Appearance, grids: db.Grids);
    }

    public static void WriteSelfSignedCertificate(string path)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddIpAddress(System.Net.IPAddress.Loopback);
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        File.WriteAllBytes(path, cert.Export(X509ContentType.Pfx, CertificatePassword));
    }

    /// <summary>Opens a connection (no hello yet); <paramref name="deflate"/> offers permessage-deflate.</summary>
    public async Task<TestClient> ConnectAsync(bool deflate = false)
    {
        var client = await TestClient.ConnectAsync(Endpoint, deflate);
        lock (_clients) _clients.Add(client);
        return client;
    }

    /// <summary>Connects, says hello and waits for the welcome and the first snapshot.</summary>
    public async Task<TestClient> JoinAsync(string name = "tester", bool deflate = false)
    {
        var client = await ConnectAsync(deflate);
        await client.SendAsync(new HelloMessage(ProtocolVersion.Current, name, ContentHash));
        await client.WaitForAsync<WelcomeMessage>();
        await client.WaitForAsync<SnapshotMessage>();
        return client;
    }

    /// <summary>Connects and says hello with a resume token (no name); the caller waits for the welcome or the bye.</summary>
    public async Task<TestClient> ResumeAsync(string token)
    {
        var client = await ConnectAsync();
        await client.SendAsync(new HelloMessage(ProtocolVersion.Current, null, ContentHash, token));
        return client;
    }

    /// <summary>Connects and says hello with an account's session token and a character; the caller waits for the welcome or the bye.</summary>
    public async Task<TestClient> PlayAsync(string session, string character)
    {
        var client = await ConnectAsync();
        await client.SendAsync(new HelloMessage(ProtocolVersion.Current, null, ContentHash, null, session, character));
        return client;
    }

    /// <summary>The session whose character is <paramref name="id"/>.</summary>
    public ClientSession SessionOf(long id) =>
        Poll.Until(() => Gateway.Sessions.FirstOrDefault(s => s.Entity?.Value == id), s => s is not null, "session of #" + id)!;

    /// <summary>A walkable cell near the start: the first of <paramref name="offsets"/> (dx, dy) that is walkable on the start map.</summary>
    public GridCell NearStart(params (int Dx, int Dy)[] offsets)
    {
        var grid = Content.GetGrid(Start.MapId);
        foreach (var (dx, dy) in offsets)
        {
            var cell = new GridCell(Start.Cell.X + dx, Start.Cell.Y + dy);
            if (grid.IsWalkable(cell.X, cell.Y)) return cell;
        }
        throw new InvalidOperationException("No walkable cell among the offsets.");
    }

    public async ValueTask DisposeAsync()
    {
        List<TestClient> clients;
        lock (_clients) clients = _clients.ToList();
        foreach (var client in clients) client.Dispose();
        await Gateway.ShutdownAsync();
        await Host.StopAsync();
        await Host.DisposeAsync();
        if (Saves is not null) Drained = await Saves.DrainAsync(TimeSpan.FromMilliseconds(Saves.Options.ShutdownWaitMs));
        _runners.Stop();
        if (_certificateFile is not null) File.Delete(_certificateFile);
    }
}

/// <summary>What a rig's account service runs on (T-701).</summary>
public sealed record AccountRigOptions(IAccountStore Store, IPasswordHasher Hasher, AccountLimits Limits, TimeProvider Time)
{
    /// <summary>Where characters are saved (T-702); null: they live in memory only.</summary>
    public ICharacterStore? Characters { get; init; }

    /// <summary>The world the rig is (T-819); null: world <c>main</c>.</summary>
    public Game.Server.Worlds.LocalWorld? World { get; init; }

    /// <summary>The world list and presence (T-819); null: none (one world, no cross-world check).</summary>
    public Game.Server.Worlds.IWorldStore? Worlds { get; init; }

    public CharacterSaveOptions? SaveOptions { get; init; }
}

/// <summary>
/// A protocol client on <see cref="ClientWebSocket"/>: collects every server message (decoded with <see cref="ProtocolJson"/>, as the Godot
/// client will), keeps a view model by applying snapshots and deltas, and answers the server's close frame.
/// </summary>
public sealed class TestClient : IDisposable
{
    private readonly ClientWebSocket _socket;
    private readonly List<ServerMessage> _messages = new();
    private readonly Dictionary<long, EntityRecord> _view = new();
    private readonly Task _receive;
    private TaskCompletionSource _received = new(TaskCreationOptions.RunContinuationsAsynchronously);   // completed and replaced on every message (T-1087)
    private long _bytes;
    private long _frames;
    private long _wire;

    private TestClient(ClientWebSocket socket)
    {
        _socket = socket;
        _receive = Task.Run(ReceiveLoopAsync);
    }

    public static async Task<TestClient> ConnectAsync(Uri endpoint, bool deflate = false)
    {
        var socket = new ClientWebSocket();
        if (deflate) socket.Options.DangerousDeflateOptions = new WebSocketDeflateOptions();
        socket.Options.RemoteCertificateValidationCallback = (_, _, _, _) => true; // the rig's throw-away self-signed certificate
        using var timeout = new CancellationTokenSource(TestTimeouts.RealWait);
        await socket.ConnectAsync(endpoint, timeout.Token);
        return new TestClient(socket);
    }

    /// <summary>Every message so far.</summary>
    public List<ServerMessage> Messages
    {
        get { lock (_messages) return _messages.ToList(); }
    }

    /// <summary>The map of the last snapshot.</summary>
    public string? Map { get; private set; }

    /// <summary>Payload bytes received.</summary>
    public long BytesReceived => Interlocked.Read(ref _bytes);

    /// <summary>Bytes on the wire for those messages: payload plus the WebSocket frame header (server frames are unmasked: 2 bytes up to
    /// 125, 4 up to 65535). TCP/IP and TLS overhead are not included.</summary>
    public long WireBytesReceived => Interlocked.Read(ref _wire);

    /// <summary>Messages received (each one WebSocket message).</summary>
    public long FramesReceived => Interlocked.Read(ref _frames);

    /// <summary>The close status the server sent, once the connection closed.</summary>
    public WebSocketCloseStatus? CloseStatus { get; private set; }

    /// <summary>True once the receive loop ended (closed or dropped).</summary>
    public bool Closed => _receive.IsCompleted;

    public long Id => Messages.OfType<WelcomeMessage>().First().Id;

    /// <summary>The resume token of the latest welcome.</summary>
    public string Token => Messages.OfType<WelcomeMessage>().Last().Token!;

    /// <summary>A copy of one entity's current record in this client's view, or null.</summary>
    public EntityRecord? Seen(long id)
    {
        lock (_messages) return _view.TryGetValue(id, out var r) ? r : null;
    }

    public IReadOnlyCollection<long> SeenIds
    {
        get { lock (_messages) return _view.Keys.ToList(); }
    }

    /// <summary>How many players it sees (itself included): the sample maps also have monsters (T-301).</summary>
    public int SeenPlayers
    {
        get { lock (_messages) return _view.Values.Count(r => r.Kind == EntityKinds.Player); }
    }

    public Task SendAsync(ClientMessage message) => SendRawAsync(ProtocolJson.ToBytes(message));

    public Task SendRawAsync(string text) => SendRawAsync(Encoding.UTF8.GetBytes(text));

    public async Task SendRawAsync(byte[] bytes, WebSocketMessageType type = WebSocketMessageType.Text)
    {
        using var timeout = new CancellationTokenSource(TestTimeouts.RealWait);
        await _socket.SendAsync(bytes, type, true, timeout.Token);
    }

    /// <summary>
    /// Waits for the first message of type <typeparamref name="T"/> matching <paramref name="match"/> (any received so far counts). T-1087: it wakes on every message
    /// this client receives, not on a timer, and fails at once when the connection has closed without it (no message can come after that).
    /// </summary>
    public async Task<T> WaitForAsync<T>(Func<T, bool>? match = null, int timeoutMs = TestTimeouts.RealWaitMs) where T : ServerMessage
    {
        using var stop = new CancellationTokenSource();
        var timeout = Task.Delay(timeoutMs, stop.Token);
        try
        {
            while (true)
            {
                var received = Volatile.Read(ref _received).Task;   // taken before the look, so a message that lands after the look still wakes this wait
                var closed = Closed;                               // likewise: once the receive loop has ended, Messages is complete
                if (Messages.OfType<T>().FirstOrDefault(m => match?.Invoke(m) ?? true) is { } found) return found;
                if (closed) throw new TimeoutException($"The connection closed (status {CloseStatus}) without a {typeof(T).Name}.");
                if (timeout.IsCompleted) throw new TimeoutException($"Timed out after {timeoutMs} ms waiting for {typeof(T).Name}.");
                await Task.WhenAny(received, _receive, timeout);
            }
        }
        finally
        {
            stop.Cancel();
        }
    }

    public async Task<string> WaitForByeAsync()
    {
        var bye = await WaitForAsync<ByeMessage>();
        await WaitClosedAsync();
        return bye.Reason;
    }

    /// <summary>Waits until the receive loop has ended (closed or dropped): it awaits the loop itself (T-1087).</summary>
    public async Task WaitClosedAsync(int timeoutMs = TestTimeouts.RealWaitMs)
    {
        using var stop = new CancellationTokenSource();
        await Task.WhenAny(_receive, Task.Delay(timeoutMs, stop.Token));
        stop.Cancel();
        if (!Closed) throw new TimeoutException($"Timed out after {timeoutMs} ms waiting for the connection to close.");
    }

    /// <summary>Closes from the client side (a clean close handshake).</summary>
    public async Task CloseAsync()
    {
        using var timeout = new CancellationTokenSource(TestTimeouts.RealWait);
        try
        {
            await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", timeout.Token);
        }
        catch (WebSocketException)
        {
        }
        await WaitClosedAsync();
    }

    public void Dispose()
    {
        _socket.Abort();
        _socket.Dispose();
    }

    private async Task ReceiveLoopAsync()
    {
        var buffer = new byte[1 << 20];
        try
        {
            while (true)
            {
                var count = 0;
                ValueWebSocketReceiveResult result;
                do
                {
                    result = await _socket.ReceiveAsync(buffer.AsMemory(count), CancellationToken.None);
                    count += result.Count;
                } while (!result.EndOfMessage);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    CloseStatus = _socket.CloseStatus;
                    if (_socket.State == WebSocketState.CloseReceived)
                        await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
                    return;
                }
                Interlocked.Add(ref _bytes, count);
                Interlocked.Increment(ref _frames);
                Interlocked.Add(ref _wire, count + (count < 126 ? 2 : count < 65536 ? 4 : 10));
                var read = ProtocolJson.ReadServer(buffer.AsSpan(0, count));
                if (read.Message is not { } message) throw new InvalidDataException("Undecodable server message: " + Encoding.UTF8.GetString(buffer, 0, count));
                lock (_messages)
                {
                    _messages.Add(message);
                    Apply(message);
                }
                Interlocked.Exchange(ref _received, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
            }
        }
        catch (Exception e) when (e is WebSocketException or ObjectDisposedException or OperationCanceledException)
        {
        }
    }

    private void Apply(ServerMessage message)
    {
        switch (message)
        {
            case SnapshotMessage s:
                Map = s.MapId;
                _view.Clear();
                foreach (var e in s.Entities) _view[e.Id] = e;
                break;
            case DeltaMessage d:
                foreach (var e in d.Appeared) _view[e.Id] = e;
                foreach (var c in d.Changed)
                {
                    var r = _view[c.Id];
                    if ((c.Fields & ChangedFields.Cell) != 0) r = r with { Cell = c.Cell };
                    if ((c.Fields & ChangedFields.Facing) != 0) r = r with { Facing = c.Facing! };
                    if ((c.Fields & ChangedFields.Next) != 0) r = r with { Next = c.Next };
                    if ((c.Fields & ChangedFields.Speed) != 0) r = r with { Speed = c.Speed };
                    if ((c.Fields & ChangedFields.DisplayKey) != 0) r = r with { DisplayKey = c.DisplayKey };
                    if ((c.Fields & ChangedFields.Hp) != 0) r = r with { Hp = c.Hp };
                    if ((c.Fields & ChangedFields.Dead) != 0) r = r with { Dead = c.Dead };
                    if ((c.Fields & ChangedFields.Mine) != 0) r = r with { Mine = c.Mine };
                    if ((c.Fields & ChangedFields.Outfit) != 0) r = r with { Outfit = c.Outfit };
                    if ((c.Fields & ChangedFields.Stall) != 0) r = r with { Stall = c.Stall };   // T-1024
                    _view[c.Id] = r;
                }
                foreach (var id in d.Disappeared) _view.Remove(id);
                break;
        }
    }

    /// <summary>Every hit in every delta so far, in order.</summary>
    public List<HitRecord> Hits
    {
        get { lock (_messages) return _messages.OfType<DeltaMessage>().SelectMany(d => d.Hits ?? []).ToList(); }
    }

    /// <summary>A copy of every record in view.</summary>
    public List<EntityRecord> View
    {
        get { lock (_messages) return _view.Values.ToList(); }
    }
}

/// <summary>
/// Polling with a timeout instead of fixed sleeps, for state no event announces (the gateway's counters, the world's locations, a client's view). The ceiling is
/// <see cref="TestTimeouts.RealWaitMs"/> (T-1087): a passing poll returns as soon as the state is there; a short ceiling only made loaded runs fail.
/// </summary>
public static class Poll
{
    public static T Until<T>(Func<T> read, Func<T, bool> done, string what, int timeoutMs = TestTimeouts.RealWaitMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            var value = read();
            if (done(value)) return value;
            if (Environment.TickCount64 > deadline) throw new TimeoutException($"Timed out after {timeoutMs} ms waiting for {what} (last: {value}).");
            Thread.Sleep(5);
        }
    }

    public static async Task<T> UntilAsync<T>(Func<T> read, Func<T, bool> done, string what, int timeoutMs = TestTimeouts.RealWaitMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            var value = read();
            if (done(value)) return value;
            if (Environment.TickCount64 > deadline) throw new TimeoutException($"Timed out after {timeoutMs} ms waiting for {what} (last: {value}).");
            await Task.Delay(5);
        }
    }
}
