namespace Game.Server.Worlds;

/// <summary>What a world writes in its row (ADR-004 point 6): who it is and how it stands now.</summary>
/// <param name="Id">The world id.</param>
/// <param name="Name">The name players see.</param>
/// <param name="PublicAddress">The address players connect to, or null.</param>
/// <param name="Players">Players as the player limit counts them (T-214): characters held, in their grace period too, and logins joining.</param>
/// <param name="PlayerLimit">The player limit in effect.</param>
/// <param name="OpenForLogins">False in maintenance.</param>
/// <param name="OpenForCharacters">False while it takes no new characters.</param>
public sealed record WorldBeat(string Id, string Name, string? PublicAddress, int Players, int PlayerLimit, bool OpenForLogins, bool OpenForCharacters);

/// <summary>A world's row as the list reads it.</summary>
/// <param name="Beat">What the world last wrote.</param>
/// <param name="Stopped">True when it stopped cleanly.</param>
/// <param name="SilentMs">How long ago the row was last written, by the database's clock.</param>
/// <param name="Characters">The asking account's characters there (not deleted); 0 when no account asked.</param>
public sealed record WorldListing(WorldBeat Beat, bool Stopped, long SilentMs, int Characters);

/// <summary>How starting a world's row ended.</summary>
public enum WorldStartOutcome
{
    /// <summary>The row is this process's.</summary>
    Started,

    /// <summary>Another process with the same world id wrote its row within <c>worlds.offline_after_ms</c> and did not stop: this one must not start.</summary>
    AlreadyRunning,
}

/// <summary>
/// The world list and the account's presence across worlds (T-819), shared by every world in one database. Implemented on PostgreSQL by <c>PostgresWorldStore</c>. Throws
/// <c>StoreUnavailableException</c> when the database does not answer. Never called on a tick thread.
/// </summary>
public interface IWorldStore
{
    /// <summary>
    /// Takes the world's row for the process <paramref name="instance"/> and writes <paramref name="beat"/>, unless another process holds it: one that wrote it less than
    /// <paramref name="staleAfterMs"/> ago and has not stopped.
    /// </summary>
    Task<WorldStartOutcome> StartAsync(WorldBeat beat, Guid instance, int staleAfterMs, CancellationToken cancellation);

    /// <summary>Writes the row again, if it is still <paramref name="instance"/>'s; false when another process has taken it since (this one was silent too long).</summary>
    Task<bool> BeatAsync(WorldBeat beat, Guid instance, CancellationToken cancellation);

    /// <summary>Marks the row stopped (the list shows it <c>offline</c> at once), if it is still <paramref name="instance"/>'s.</summary>
    Task StopAsync(string world, Guid instance, CancellationToken cancellation);

    /// <summary>Every world's row, by id, with <paramref name="account"/>'s character count on each (null: none counted).</summary>
    Task<IReadOnlyList<WorldListing>> ListAsync(Guid? account, CancellationToken cancellation);

    /// <summary>One world's row, or null when it has never run.</summary>
    Task<WorldListing?> FindAsync(string world, CancellationToken cancellation);

    /// <summary>The account begins a game on <paramref name="world"/> (ADR-004 point 5): every other world ends the game it has there at its next look.</summary>
    Task TakeAccountAsync(Guid account, string world, CancellationToken cancellation);

    /// <summary>Of <paramref name="accounts"/>, those whose newest game began on a world other than <paramref name="world"/>.</summary>
    Task<IReadOnlyList<Guid>> PlayingElsewhereAsync(IReadOnlyCollection<Guid> accounts, string world, CancellationToken cancellation);
}
