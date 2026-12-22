using Game.Server.World;
using Game.Shared.Time;

namespace Game.Server.Hosting;

/// <summary>
/// The tick threads of a world (T-1020): one <see cref="InstanceRunner"/> per instance. The shared maps' runners start with <see cref="Start"/>; a private
/// instance's starts when the world makes it (after everyone who listens to its events has subscribed) and ends by itself when the instance is dropped.
/// Thread-safe.
/// </summary>
public sealed class InstanceRunners
{
    private readonly GameWorld _world;
    private readonly IClock _clock;
    private readonly IServerLog _log;
    private readonly bool _preciseTimer;
    private readonly List<InstanceRunner> _runners = new();
    private bool _started;
    private bool _stopped;

    /// <summary>Creates the runners of <paramref name="world"/>'s instances; nothing ticks before <see cref="Start"/>.</summary>
    public InstanceRunners(GameWorld world, IClock clock, IServerLog log, bool preciseTimer = true)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _clock = clock;
        _log = log;
        _preciseTimer = preciseTimer;
        world.OnInstance(Add);
        world.InstanceDropped += Dropped;
    }

    /// <summary>How many instances are being ticked (or will be, before <see cref="Start"/>).</summary>
    public int Count
    {
        get
        {
            lock (_runners) return _runners.Count;
        }
    }

    /// <summary>Starts every runner; from now on a private instance's runner starts as the instance is made.</summary>
    public void Start()
    {
        lock (_runners)
        {
            if (_started) throw new InvalidOperationException("Already started.");
            _started = true;
            foreach (var runner in _runners) runner.Start();
        }
    }

    /// <summary>Stops every runner after its current tick and waits for them; private instances made from now on are not ticked.</summary>
    public IReadOnlyList<InstanceRunner> Stop()
    {
        InstanceRunner[] all;
        lock (_runners)
        {
            _stopped = true;
            all = _runners.ToArray();
        }
        foreach (var runner in all) runner.Stop();
        return all;
    }

    private void Add(MapInstance instance)
    {
        var runner = new InstanceRunner(instance, _clock, _log, _preciseTimer);
        lock (_runners)
        {
            if (_stopped) return;
            _runners.Add(runner);
            if (!_started) return;
        }
        runner.Start();
        if (instance.Channel is { } channel) _log.Info($"[{instance.MapId}] channel {channel.Number} opened; {_world.ChannelsOf(instance.MapId).Count} open.");   // T-1025
        else _log.Info($"[{instance.MapId}] private instance {instance.Private?.Ordinal} opened for {instance.Private?.Owner}; {_world.PrivateInstances} open.");
    }

    private void Dropped(MapInstance instance)
    {
        lock (_runners) _runners.RemoveAll(r => ReferenceEquals(r.Instance, instance));
        if (instance.Channel is { } channel) _log.Info($"[{instance.MapId}] channel {channel.Number} closed (empty) after tick {instance.TickNumber}; {_world.ChannelsOf(instance.MapId).Count} open.");   // T-1025
        else _log.Info($"[{instance.MapId}] private instance {instance.Private?.Ordinal} closed ({instance.Private?.CloseReason}) after tick {instance.TickNumber}; {_world.PrivateInstances} open.");
    }
}
