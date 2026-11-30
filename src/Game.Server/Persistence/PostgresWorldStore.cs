using Game.Server.Accounts;
using Game.Server.Worlds;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Game.Server.Persistence;

/// <summary>
/// The world list and account presence in PostgreSQL (T-819): <c>worlds</c> and <c>account_presence</c>. Every time is the database's clock (<c>now()</c>), so worlds on different machines
/// judge "offline" alike. Taking a world's row is one statement (an insert, or an update only where the row is stopped or stale), so of two processes with one world id starting at once,
/// exactly one gets it.
/// </summary>
public sealed class PostgresWorldStore(GameDatabase database) : IWorldStore
{
    /// <inheritdoc />
    public Task<WorldStartOutcome> StartAsync(WorldBeat beat, Guid instance, int staleAfterMs, CancellationToken cancellation) => RunAsync(async db =>
    {
        var taken = await db.Database.SqlQuery<Guid>(
            $"""
             INSERT INTO worlds (id, name, public_address, players, player_limit, open_for_logins, open_for_characters, instance, started_at, seen_at, stopped_at)
             VALUES ({beat.Id}, {beat.Name}, {beat.PublicAddress}, {beat.Players}, {beat.PlayerLimit}, {beat.OpenForLogins}, {beat.OpenForCharacters}, {instance}, now(), now(), NULL)
             ON CONFLICT (id) DO UPDATE SET name = EXCLUDED.name, public_address = EXCLUDED.public_address, players = EXCLUDED.players, player_limit = EXCLUDED.player_limit,
                 open_for_logins = EXCLUDED.open_for_logins, open_for_characters = EXCLUDED.open_for_characters, instance = EXCLUDED.instance, started_at = now(), seen_at = now(), stopped_at = NULL
             WHERE worlds.stopped_at IS NOT NULL OR worlds.instance = EXCLUDED.instance OR worlds.seen_at <= now() - {staleAfterMs} * interval '1 millisecond'
             RETURNING instance AS "Value"
             """).ToListAsync(cancellation).ConfigureAwait(false);
        return taken.Count == 1 && taken[0] == instance ? WorldStartOutcome.Started : WorldStartOutcome.AlreadyRunning;
    });

    /// <inheritdoc />
    public Task<bool> BeatAsync(WorldBeat beat, Guid instance, CancellationToken cancellation) => RunAsync(async db =>
        await db.Database.ExecuteSqlAsync(
            $"""
             UPDATE worlds SET name = {beat.Name}, public_address = {beat.PublicAddress}, players = {beat.Players}, player_limit = {beat.PlayerLimit},
                 open_for_logins = {beat.OpenForLogins}, open_for_characters = {beat.OpenForCharacters}, seen_at = now(), stopped_at = NULL
             WHERE id = {beat.Id} AND instance = {instance}
             """, cancellation).ConfigureAwait(false) == 1);

    /// <inheritdoc />
    public Task StopAsync(string world, Guid instance, CancellationToken cancellation) => RunAsync(db =>
        db.Database.ExecuteSqlAsync($"UPDATE worlds SET stopped_at = now(), players = 0 WHERE id = {world} AND instance = {instance}", cancellation));

    /// <inheritdoc />
    public Task<IReadOnlyList<WorldListing>> ListAsync(Guid? account, CancellationToken cancellation) => RunAsync<IReadOnlyList<WorldListing>>(async db =>
    {
        var rows = await db.Database.SqlQuery<ListingRow>(
            $"""
             SELECT w.id AS "Id", w.name AS "Name", w.public_address AS "PublicAddress", w.players AS "Players", w.player_limit AS "PlayerLimit", w.open_for_logins AS "OpenForLogins",
                    w.open_for_characters AS "OpenForCharacters", w.stopped_at IS NOT NULL AS "Stopped",
                    GREATEST(0, (extract(epoch FROM now() - w.seen_at) * 1000))::bigint AS "SilentMs",
                    (SELECT count(*) FROM characters c WHERE c.world_id = w.id AND c.account_id = {account} AND c.deleted_at IS NULL)::int AS "Characters"
             FROM worlds w ORDER BY w.id
             """).ToListAsync(cancellation).ConfigureAwait(false);
        return rows.Select(Listing).ToList();
    });

    /// <inheritdoc />
    public Task<WorldListing?> FindAsync(string world, CancellationToken cancellation) => RunAsync(async db =>
    {
        var rows = await db.Database.SqlQuery<ListingRow>(
            $"""
             SELECT w.id AS "Id", w.name AS "Name", w.public_address AS "PublicAddress", w.players AS "Players", w.player_limit AS "PlayerLimit", w.open_for_logins AS "OpenForLogins",
                    w.open_for_characters AS "OpenForCharacters", w.stopped_at IS NOT NULL AS "Stopped",
                    GREATEST(0, (extract(epoch FROM now() - w.seen_at) * 1000))::bigint AS "SilentMs", 0 AS "Characters"
             FROM worlds w WHERE w.id = {world}
             """).ToListAsync(cancellation).ConfigureAwait(false);
        return rows.Count == 0 ? null : Listing(rows[0]);
    });

    /// <inheritdoc />
    public Task TakeAccountAsync(Guid account, string world, CancellationToken cancellation) => RunAsync(db =>
        db.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO account_presence (account_id, world_id, since) VALUES ({account}, {world}, now())
             ON CONFLICT (account_id) DO UPDATE SET world_id = EXCLUDED.world_id, since = EXCLUDED.since
             """, cancellation));

    /// <inheritdoc />
    public Task<IReadOnlyList<Guid>> PlayingElsewhereAsync(IReadOnlyCollection<Guid> accounts, string world, CancellationToken cancellation) => RunAsync<IReadOnlyList<Guid>>(async db =>
    {
        var ids = accounts.ToArray();
        return await db.AccountPresence.AsNoTracking().Where(p => ids.Contains(p.AccountId) && p.WorldId != world).Select(p => p.AccountId).ToListAsync(cancellation).ConfigureAwait(false);
    });

    private static WorldListing Listing(ListingRow r) =>
        new(new WorldBeat(r.Id, r.Name, r.PublicAddress, r.Players, r.PlayerLimit, r.OpenForLogins, r.OpenForCharacters), r.Stopped, r.SilentMs, r.Characters);

    /// <summary>One row of the list query.</summary>
    private sealed class ListingRow
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? PublicAddress { get; set; }
        public int Players { get; set; }
        public int PlayerLimit { get; set; }
        public bool OpenForLogins { get; set; }
        public bool OpenForCharacters { get; set; }
        public bool Stopped { get; set; }
        public long SilentMs { get; set; }
        public int Characters { get; set; }
    }

    private async Task<T> RunAsync<T>(Func<GameDb, Task<T>> work)
    {
        try
        {
            await using var db = database.Open();
            return await work(db).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException && GameDatabase.CauseOf(e) is { } cause)
        {
            throw new StoreUnavailableException(cause is PostgresException p ? $"database error {p.SqlState}" : $"database not answering ({cause.GetType().Name})");
        }
    }
}
