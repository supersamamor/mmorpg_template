using Game.Server.World;
using Game.Server.World.Calendar;
using Game.Shared.Calendar;
using Game.Shared.Time;

namespace Game.Server.Calendar;

/// <summary>The real wall clock (T-1014): the system's UTC time, optionally shifted for local play (<c>--calendar-now</c>, development only). Host only.</summary>
public sealed class SystemWallClock(TimeProvider time, long offsetMs = 0) : IWallClock
{
    private readonly TimeProvider _time = time ?? throw new ArgumentNullException(nameof(time));

    /// <summary>A clock that reads <paramref name="startAt"/> now and runs on from there.</summary>
    public static SystemWallClock StartingAt(TimeProvider time, DateTimeOffset startAt) =>
        new(time, startAt.ToUnixTimeMilliseconds() - time.GetUtcNow().ToUnixTimeMilliseconds());

    /// <inheritdoc />
    public long UtcNowMilliseconds => _time.GetUtcNow().ToUnixTimeMilliseconds() + offsetMs;
}

/// <summary>
/// The world process's calendar service (T-1014, ARCHITECTURE §6.12): one per <c>Game.Server</c>, not per map instance. Every <c>calendar.check_interval_ms</c>
/// it reads the wall clock, off the tick threads, and puts the instant into the <see cref="WorldTime"/> every instance's <see cref="CalendarSystem"/> reads at
/// the start of its tick. It decides nothing: schedules, resets and their events are worked out on each instance, from that one instant, so no tick thread ever
/// reads a clock and all instances agree. Tests call <see cref="Sample"/> by hand instead of <see cref="Start"/>.
/// </summary>
public sealed class CalendarService : IAsyncDisposable
{
    private readonly IWallClock _clock;
    private readonly int _intervalMs;
    private readonly IServerLog? _log;
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;

    /// <summary>Creates the service. Throws <see cref="ArgumentOutOfRangeException"/> for an interval outside <see cref="CalendarRules"/>' bounds.</summary>
    public CalendarService(IWallClock clock, WorldTime time, int checkIntervalMs, IServerLog? log = null)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        Time = time ?? throw new ArgumentNullException(nameof(time));
        if (checkIntervalMs < CalendarRules.MinCheckIntervalMs || checkIntervalMs > CalendarRules.MaxCheckIntervalMs)
            throw new ArgumentOutOfRangeException(nameof(checkIntervalMs), $"calendar.check_interval_ms must be from {CalendarRules.MinCheckIntervalMs} to {CalendarRules.MaxCheckIntervalMs}.");
        _intervalMs = checkIntervalMs;
        _log = log;
    }

    /// <summary>The wall time the instances read.</summary>
    public WorldTime Time { get; }

    /// <summary>Reads the wall clock once and returns the instant now in effect (never earlier than the last one).</summary>
    public long Sample() => Time.Advance(_clock.UtcNowMilliseconds);

    /// <summary>Takes a first reading now, so the instances' first ticks have a time, and starts the periodic ones.</summary>
    public void Start()
    {
        if (_loop is not null) throw new InvalidOperationException("Already started.");
        Sample();
        _loop = Task.Run(() => LoopAsync(_stop.Token));
    }

    private async Task LoopAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(_intervalMs));
        try
        {
            while (await timer.WaitForNextTickAsync(stop).ConfigureAwait(false))
            {
                try
                {
                    Sample();
                }
                catch (Exception e)
                {
                    _log?.Error("The wall clock could not be read; the calendar keeps its last time.", e);
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        if (_loop is { } loop) await loop.ConfigureAwait(false);
        _stop.Dispose();
    }
}
