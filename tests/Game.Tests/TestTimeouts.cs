namespace Game.Tests;

/// <summary>
/// T-1087: the one ceiling for a test's wait on something that really happens elsewhere: a message from the in-process gateway, a world tick on an instance thread, an
/// HTTP answer from an in-process host. A passing test never waits this long, because every such wait returns as soon as the thing happens (the test clients wake on
/// each message they receive); the ceiling only says how long a broken test hangs before it fails. It is generous because the full suite runs some 7000 tests in
/// parallel beside builds and generators: on 2026-12-25 a probe in loaded full runs saw the test process leave an empty work item unstarted for up to 5.8 s, and in a
/// heavier run 21.6 s (with 84 pool threads, so not a thread-pool floor), and 10-20 s deadlines on loopback connects, polls and in-process HTTP calls ran out.
/// <para>
/// Use it only for "wait until X happens". Never for "X does not happen within Y", and never to bound how fast something must be: those stay explicit and short,
/// or run on a <c>ManualClock</c>/<c>FakeTime</c>.
/// </para>
/// </summary>
public static class TestTimeouts
{
    /// <summary>The ceiling for one real wait, in milliseconds.</summary>
    public const int RealWaitMs = 60_000;

    /// <summary>The ceiling for one real wait.</summary>
    public static TimeSpan RealWait => TimeSpan.FromMilliseconds(RealWaitMs);

    /// <summary>
    /// The ceiling for a request that itself holds real waits on the far side (an admin command waits for a tick step and then a save; a panel page calls the
    /// server): three of them, so the far side's own ceiling always runs out first and the test sees its answer rather than a cut-off.
    /// </summary>
    public const int OuterWaitMs = 3 * RealWaitMs;

    /// <summary>The ceiling for a request that holds real waits on the far side.</summary>
    public static TimeSpan OuterWait => TimeSpan.FromMilliseconds(OuterWaitMs);
}
