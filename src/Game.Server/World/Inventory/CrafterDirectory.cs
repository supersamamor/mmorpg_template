using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Game.Server.Accounts;

namespace Game.Server.World.Inventory;

/// <summary>Where the names of stored characters come from (T-1022): the database. Not on a tick thread.</summary>
public interface ICrafterNameSource
{
    /// <summary>
    /// The current names of those of <paramref name="characters"/> that exist and are not deleted; an id without a character is left out. Throws
    /// <see cref="StoreUnavailableException"/> when the store cannot answer.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string>> NamesOfAsync(IReadOnlyCollection<Guid> characters, CancellationToken cancellation);
}

/// <summary>
/// Resolves a crafter's stamp to a name when an item is shown (T-1022, ARCHITECTURE §6.8). An item stores the refiner's character id, never its name
/// (<see cref="Game.Shared.Items.InventoryEntry.Crafter"/>); this is the one place the id becomes text, so a name that changes is shown as it is now and a character
/// that is deleted or erased shows nothing.
/// </summary>
/// <remarks>
/// <para><b>What it knows.</b> Every character that joins the world is entered with its name (<see cref="Enter"/>). The ids on items that come from the store are asked
/// for before those items are shown (<see cref="PrimeAsync"/>: a character's load, a withdrawal from a storage), so <see cref="NameOf"/> answers on a tick thread
/// without waiting. An id it has never been told about names nobody: nothing is shown, never a wrong name.</para>
/// <para><b>How long.</b> With a store, a name is trusted for <see cref="Lifetime"/>; an answer older than that is given once more while the store is asked again in
/// the background, so a deletion elsewhere (another world's server, the account eraser) stops being shown within that time. Without a store (development: dev logins)
/// names are kept for the run of the server, like everything else there.</para>
/// <para><b>Ids.</b> A stored character's id is its permanent one. A character that is not stored gets an id made from its name on a server without a store, so
/// two dev logins can see each other's stamps; on a server with a store it gets none, and its refines stamp nothing.</para>
/// <para>Thread-safe: tick threads read, connection tasks enter and prime.</para>
/// </remarks>
public sealed class CrafterDirectory
{
    /// <summary>How long a name read from the store is shown before it is read again.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private const string DevKeyPrefix = "dev:";   // not a secret: only a stable id for a name, as the duo bond does

    private readonly ConcurrentDictionary<Guid, Known> _names = new();
    private readonly ConcurrentDictionary<Guid, bool> _asking = new();
    private readonly ICrafterNameSource? _source;
    private readonly TimeProvider _time;

    /// <summary>Creates it over <paramref name="source"/> (null: a server without a database).</summary>
    public CrafterDirectory(ICrafterNameSource? source = null, TimeProvider? time = null)
    {
        _source = source;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>
    /// A character joins the world as <paramref name="name"/>: returns the id its refines stamp (class remarks), or null when it has none, and from here that id
    /// resolves to this name.
    /// </summary>
    public Guid? Enter(Guid? character, string? name)
    {
        Guid key;
        if (character is { } stored) key = stored;
        else if (_source is null && !string.IsNullOrEmpty(name)) key = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(DevKeyPrefix + name)).AsSpan(0, 16));
        else return null;
        if (!string.IsNullOrEmpty(name)) _names[key] = new Known(name, Now);
        return key;
    }

    /// <summary>The name to show for a stamp, or null: no stamp, or nobody by that id (deleted, erased, never heard of).</summary>
    public string? NameOf(Guid? crafter)
    {
        if (crafter is not { } id || !_names.TryGetValue(id, out var known)) return null;
        if (_source is not null && Now - known.At > Lifetime.Ticks && _asking.TryAdd(id, true)) _ = RefreshAsync(id);
        return known.Name;
    }

    /// <summary>
    /// Reads from the store the names of those of <paramref name="crafters"/> it does not know or has known for longer than <see cref="Lifetime"/>. Call it before
    /// items that came from the store are shown. A store that does not answer changes nothing: those stamps show what was known, or nothing.
    /// </summary>
    public async Task PrimeAsync(IEnumerable<Guid?> crafters, CancellationToken cancellation = default)
    {
        if (_source is null) return;
        var now = Now;
        List<Guid>? ask = null;
        foreach (var crafter in crafters)
            if (crafter is { } id && (!_names.TryGetValue(id, out var known) || now - known.At > Lifetime.Ticks) && !(ask ??= []).Contains(id)) ask.Add(id);
        if (ask is null) return;
        try
        {
            var names = await _source.NamesOfAsync(ask, cancellation).ConfigureAwait(false);
            now = Now;
            foreach (var id in ask) _names[id] = new Known(names.TryGetValue(id, out var name) ? name : null, now);
        }
        catch (StoreUnavailableException)
        {
        }
    }

    private async Task RefreshAsync(Guid id)
    {
        try
        {
            var names = await _source!.NamesOfAsync([id], CancellationToken.None).ConfigureAwait(false);
            _names[id] = new Known(names.TryGetValue(id, out var name) ? name : null, Now);
        }
        catch (StoreUnavailableException)
        {
        }
        finally
        {
            _asking.TryRemove(id, out _);
        }
    }

    private long Now => _time.GetUtcNow().UtcTicks;

    private sealed record Known(string? Name, long At);
}
