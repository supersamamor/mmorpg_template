using System.Collections.Concurrent;
using Game.Server.Accounts;
using Game.Server.Net;
using Game.Server.World;
using Game.Shared.Protocol;

namespace Game.Server.Worlds;

/// <summary>
/// One character in play per account across worlds (ADR-004 point 5, T-819). A login on this world writes the account's presence (<see cref="TakeAsync"/>) before its character is claimed;
/// at every heartbeat this world asks the database which of the accounts playing here have begun a game on another world since, and ends their games here (<c>bye replaced</c>, saved like
/// any leave, <see cref="Gateway.EndAccount"/>). One small query per heartbeat for the whole world: nothing per tick or per message. Thread-safe.
/// </summary>
public sealed class WorldPresence(IWorldStore store, string world)
{
    private long _sequence;
    private readonly ConcurrentDictionary<Guid, long> _began = new();

    /// <summary>The account begins a game here. Throws <see cref="StoreUnavailableException"/> when the database does not answer: the login is refused then.</summary>
    public async Task TakeAsync(Guid account, CancellationToken cancellation)
    {
        await store.TakeAccountAsync(account, world, cancellation).ConfigureAwait(false);
        _began[account] = Interlocked.Increment(ref _sequence);   // after the write: a look that began before it never ends this game
    }

    /// <summary>
    /// Ends the games here of accounts that began one on another world, and returns how many characters left. A game that began here again after the question was asked is kept: the database's
    /// answer is older than it.
    /// </summary>
    public async Task<int> EndElsewhereAsync(Gateway gateway, CancellationToken cancellation)
    {
        var playing = gateway.PlayingAccounts();
        foreach (var gone in _began.Keys.Except(playing).ToList()) _began.TryRemove(gone, out _);
        if (playing.Count == 0) return 0;
        var asked = Interlocked.Read(ref _sequence);
        var elsewhere = await store.PlayingElsewhereAsync(playing, world, cancellation).ConfigureAwait(false);
        var ended = 0;
        foreach (var account in elsewhere)
        {
            if (_began.TryGetValue(account, out var at) && at > asked) continue;
            ended += gateway.EndAccount(account, ByeReasons.Replaced, null, "its account began a game on another world");
            gateway.Log.Info($"[world] account {account} plays on another world now: its game on world {world} ended.");
        }
        return ended;
    }
}

/// <summary>
/// The world's row (ADR-004 point 6, T-819): taken at start (<see cref="ClaimAsync"/>; a second process with the same world id is refused while the first one's row is fresh), then written
/// every heartbeat from a task of its own, never a tick thread, with the gateway's players (as the player limit counts them), the live player limit, whether it is open for logins (not in
/// maintenance) and for new characters; marked offline at a clean stop. Each heartbeat also runs <see cref="WorldPresence.EndElsewhereAsync"/>. A row another process took is raised once
/// (<see cref="RowLost"/>, T-824).
/// </summary>
public sealed class WorldBeacon(IWorldStore store, LocalWorld world, int heartbeatMs, int offlineAfterMs, IServerLog log) : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private Gateway? _gateway;
    private WorldPresence? _presence;
    private Task? _loop;
    private bool _lost;
    private int _stopped;

    /// <summary>This process's mark on the row: the row is written only while it is still this one's.</summary>
    public Guid Instance { get; } = Guid.NewGuid();

    /// <summary>
    /// Raised once, on the heartbeat that found the row taken by another process (T-824, ADR-002 row 651); the row is not written again. Subscribe before <see cref="Start"/>.
    /// </summary>
    public event Action? RowLost;

    /// <summary>The world.</summary>
    public LocalWorld World => world;

    /// <summary>Heartbeats written.</summary>
    public int Beats => Volatile.Read(ref _beats);

    private int _beats;

    /// <summary>How often a start that found a fresh row looks at it again, in milliseconds.</summary>
    internal int RecheckMs { get; init; } = 500;

    /// <summary>
    /// Takes the world's row before anything else starts. A row another process wrote less than <c>worlds.offline_after_ms</c> ago and did not stop is watched until it goes stale: a crashed
    /// (or killed) predecessor never writes again, and its row is taken once stale, so a restart waits at most that long. If it is written again meanwhile, another process with this world
    /// id is alive: false (and logged), refused rather than let in, as a second <c>server_runs</c> holder is refused a character: two processes of one world would both run its maps and
    /// its characters' claims would fight. <paramref name="playerLimit"/> is the start value (<c>--net-max-sessions</c>).
    /// </summary>
    public async Task<bool> ClaimAsync(int playerLimit, bool openForLogins, CancellationToken cancellation)
    {
        var beat = new WorldBeat(world.Id, world.Name, world.PublicAddress, 0, playerLimit, openForLogins, world.OpenForCharacters);
        long? lastSilent = null;
        var waited = false;
        while (true)
        {
            if (await store.StartAsync(beat, Instance, offlineAfterMs, cancellation).ConfigureAwait(false) == WorldStartOutcome.Started)
            {
                log.Info($"[world] this is world '{world.Id}' ({world.Name}){(world.PublicAddress is null ? "" : $" at {world.PublicAddress}")}; its row is written every {heartbeatMs} ms.");
                return true;
            }
            var silent = (await store.FindAsync(world.Id, cancellation).ConfigureAwait(false))?.SilentMs ?? long.MaxValue;
            if (lastSilent is { } before && silent < before)
            {
                log.Error($"[world] another process is world '{world.Id}': it wrote its row again while this one waited. Stop it first.");
                return false;
            }
            if (!waited)
            {
                log.Warn($"[world] the row of world '{world.Id}' was written {silent} ms ago by another process that did not stop; waiting up to {Math.Max(0, offlineAfterMs - silent)} ms " +
                         "for it to go stale (a crashed process), or refusing to start if it is written again (a live one).");
                waited = true;
            }
            lastSilent = silent;
            await Task.Delay(RecheckMs, cancellation).ConfigureAwait(false);
        }
    }

    /// <summary>Starts the heartbeat for <paramref name="gateway"/> (after <see cref="ClaimAsync"/>), with the cross-world check when <paramref name="presence"/> is given.</summary>
    public void Start(Gateway gateway, WorldPresence? presence)
    {
        if (_loop is not null) throw new InvalidOperationException("Already started.");
        _gateway = gateway;
        _presence = presence;
        _loop = Task.Run(() => LoopAsync(_stop.Token));
    }

    /// <summary>What the row says now.</summary>
    public WorldBeat Beat(Gateway gateway) =>
        new(world.Id, world.Name, world.PublicAddress, gateway.SlotsInUse, gateway.PlayerLimit, !gateway.InMaintenance, world.OpenForCharacters);

    /// <summary>One heartbeat: the row, then the cross-world check. Tests call it directly; the loop calls it every <c>heartbeatMs</c>.</summary>
    public async Task BeatOnceAsync(CancellationToken cancellation)
    {
        var gateway = _gateway ?? throw new InvalidOperationException("Not started.");
        if (!_lost)
        {
            if (await store.BeatAsync(Beat(gateway), Instance, cancellation).ConfigureAwait(false)) Interlocked.Increment(ref _beats);
            else
            {
                _lost = true;   // another process took the world id after this one was silent too long: never write over it
                log.Error($"[world] the row of world '{world.Id}' was taken by another process (this one was silent for {offlineAfterMs} ms or more); it is no longer written from here.");
                RowLost?.Invoke();
            }
        }
        if (_presence is { } presence) await presence.EndElsewhereAsync(gateway, cancellation).ConfigureAwait(false);
    }

    private async Task LoopAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(heartbeatMs, stop).ConfigureAwait(false);
                await BeatOnceAsync(stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (StoreUnavailableException e)
            {
                log.Warn($"[world] the heartbeat could not reach the database: {e.Message}.");
            }
            catch (Exception e)
            {
                log.Error("[world] the heartbeat failed.", e);
            }
        }
    }

    /// <summary>Stops the heartbeat and marks the row offline (a clean stop). Safe to call more than once.</summary>
    public async Task StopAsync()
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 1) return;
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is { } loop) await loop.ConfigureAwait(false);
        try
        {
            if (!_lost) await store.StopAsync(world.Id, Instance, CancellationToken.None).ConfigureAwait(false);
            log.Info($"[world] world '{world.Id}' is marked offline.");
        }
        catch (StoreUnavailableException e)
        {
            log.Warn($"[world] world '{world.Id}' could not be marked offline ({e.Message}); the list shows it offline after {offlineAfterMs} ms.");
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _stop.Dispose();
    }
}
