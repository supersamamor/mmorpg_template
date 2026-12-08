using Game.Shared.Definitions;
using Game.Shared.Duo;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Server.Duo;

/// <summary>A bond as the store read it (T-1019): its number, the two characters (permanent ids) with their names, and its affinity state.</summary>
public sealed record DuoBondRecord(long Id, Guid A, string AName, Guid B, string BName, long Affinity, long Day, int DayPoints, long CheckInDay)
{
    /// <summary>The other one of the two.</summary>
    public Guid Other(Guid me) => me == A ? B : A;

    /// <summary>The name of <paramref name="who"/> (one of the two).</summary>
    public string NameOf(Guid who) => who == A ? AName : BName;
}

/// <summary>What the store holds about one character (T-1019): its card (null before it stored one), when a bond of it was last broken, and its bond.</summary>
public sealed record DuoStored(DuoCardRecord? Card, DateTime? UnbondedAt, DuoBondRecord? Bond);

/// <summary>Points to count on a bond (T-1019): the game day, the points before any bonus, the live events' bonus, and whether it is a check-in (its points are the content's).</summary>
public sealed record DuoEarning(long GameDay, int Points, int BonusPercent, bool CheckIn);

/// <summary>What counting did (T-1019): the bond as it is now, the affinity gained, and whether a check-in among the earnings was the day's first.</summary>
public sealed record DuoEarnResult(DuoBondRecord Bond, long Gained, bool CheckedIn);

/// <summary>
/// Where profile cards and bonds are kept (T-1019, ARCHITECTURE §6.16): PostgreSQL (<c>PostgresDuoStore</c>: <c>duo_profiles</c>, <c>duo_bonds</c>) on a server with
/// a database, memory (<see cref="MemoryDuoStore"/>) on one without. Every change is one transaction (rule 10): a bond is made or refused as a whole, breaking one
/// removes it and stamps both characters in one step, and points are counted on the row as it is then (<see cref="DuoRules"/>). Throws
/// <see cref="Accounts.StoreUnavailableException"/> when the database does not answer.
/// </summary>
public interface IDuoStore
{
    /// <summary>True for a store that also keeps characters that are never saved (development's dev logins): only the one in memory.</summary>
    bool KeepsUnsavedCharacters { get; }

    /// <summary>What is kept about <paramref name="character"/>; <paramref name="name"/> is its name now (a store without a character table keeps it).</summary>
    Task<DuoStored> LoadAsync(Guid character, string name, CancellationToken cancellation);

    /// <summary>Stores the card (checked already). False when the character is gone.</summary>
    Task<bool> SaveCardAsync(Guid character, DuoCardRecord card, DateTime now, CancellationToken cancellation);

    /// <summary>
    /// Bonds <paramref name="asker"/> and <paramref name="asked"/>. Refusals ("Duo reasons"): <c>already_bonded</c> (either has a bond), <c>cooldown</c> (either broke
    /// one less than <paramref name="rebondCooldownMs"/> ago), <c>unavailable</c> (either is gone, deleted, or of another world).
    /// </summary>
    Task<(string? Refusal, DuoBondRecord? Bond)> BondAsync(Guid asker, Guid asked, DateTime now, long rebondCooldownMs, CancellationToken cancellation);

    /// <summary>Breaks the bond of <paramref name="character"/> and stamps both with <paramref name="now"/>; the bond it was, or null when it had none.</summary>
    Task<DuoBondRecord?> BreakAsync(Guid character, DateTime now, CancellationToken cancellation);

    /// <summary>Counts <paramref name="earnings"/> on the bond, in order, by <see cref="DuoRules"/> and <paramref name="rules"/>; null when the bond is gone.</summary>
    Task<DuoEarnResult?> EarnAsync(long bond, IReadOnlyList<DuoEarning> earnings, DuoBalanceDef rules, CancellationToken cancellation);
}

/// <summary>
/// Cards and bonds in this process's memory (T-1019): what a server without a database has (development's dev logins, the scripted two-client run), and what the
/// service's tests run on. Nothing outlives the process. Thread-safe.
/// </summary>
public sealed class MemoryDuoStore : IDuoStore
{
    private readonly object _lock = new();
    private readonly Dictionary<Guid, Entry> _characters = new();
    private readonly Dictionary<long, Bond> _bonds = new();
    private long _nextId;

    /// <inheritdoc />
    public bool KeepsUnsavedCharacters => true;

    /// <summary>Bonds held now (tests).</summary>
    public int BondCount
    {
        get
        {
            lock (_lock) return _bonds.Count;
        }
    }

    /// <inheritdoc />
    public Task<DuoStored> LoadAsync(Guid character, string name, CancellationToken cancellation)
    {
        lock (_lock)
        {
            var entry = Of(character);
            entry.Name = name;
            return Task.FromResult(new DuoStored(entry.Card, entry.UnbondedAt, entry.Bond is { } id ? Record(_bonds[id]) : null));
        }
    }

    /// <inheritdoc />
    public Task<bool> SaveCardAsync(Guid character, DuoCardRecord card, DateTime now, CancellationToken cancellation)
    {
        lock (_lock) Of(character).Card = card;
        return Task.FromResult(true);
    }

    /// <inheritdoc />
    public Task<(string? Refusal, DuoBondRecord? Bond)> BondAsync(Guid asker, Guid asked, DateTime now, long rebondCooldownMs, CancellationToken cancellation)
    {
        lock (_lock)
        {
            if (asker == asked || !_characters.TryGetValue(asker, out var a) || !_characters.TryGetValue(asked, out var b))
                return Task.FromResult<(string?, DuoBondRecord?)>((DuoReasons.Unavailable, null));
            if (a.Bond is not null || b.Bond is not null) return Task.FromResult<(string?, DuoBondRecord?)>((DuoReasons.AlreadyBonded, null));
            if (Waits(a, now, rebondCooldownMs) || Waits(b, now, rebondCooldownMs)) return Task.FromResult<(string?, DuoBondRecord?)>((DuoReasons.Cooldown, null));
            var bond = new Bond(++_nextId, asker, asked);
            _bonds[bond.Id] = bond;
            a.Bond = b.Bond = bond.Id;
            return Task.FromResult<(string?, DuoBondRecord?)>((null, Record(bond)));
        }
    }

    /// <inheritdoc />
    public Task<DuoBondRecord?> BreakAsync(Guid character, DateTime now, CancellationToken cancellation)
    {
        lock (_lock)
        {
            if (!_characters.TryGetValue(character, out var entry) || entry.Bond is not { } id) return Task.FromResult<DuoBondRecord?>(null);
            var bond = _bonds[id];
            var record = Record(bond);
            _bonds.Remove(id);
            foreach (var who in new[] { bond.A, bond.B })
            {
                var side = Of(who);
                side.Bond = null;
                side.UnbondedAt = now;
            }
            return Task.FromResult<DuoBondRecord?>(record);
        }
    }

    /// <inheritdoc />
    public Task<DuoEarnResult?> EarnAsync(long bond, IReadOnlyList<DuoEarning> earnings, DuoBalanceDef rules, CancellationToken cancellation)
    {
        lock (_lock)
        {
            if (!_bonds.TryGetValue(bond, out var row)) return Task.FromResult<DuoEarnResult?>(null);
            var (gained, checkedIn) = Count(rules, row.Affinity, earnings);
            return Task.FromResult<DuoEarnResult?>(new DuoEarnResult(Record(row), gained, checkedIn));
        }
    }

    /// <summary>Forgets a character and its bond (what erasing an account or deleting a character does in the database); the one who stays does not wait.</summary>
    public void Erase(Guid character)
    {
        lock (_lock)
        {
            if (!_characters.Remove(character, out var entry) || entry.Bond is not { } id) return;
            var bond = _bonds[id];
            _bonds.Remove(id);
            Of(bond.A == character ? bond.B : bond.A).Bond = null;
        }
    }

    /// <summary>Counts <paramref name="earnings"/> on <paramref name="state"/> in order: what both stores do with a bond's row.</summary>
    internal static (long Gained, bool CheckedIn) Count(DuoBalanceDef rules, DuoAffinity state, IReadOnlyList<DuoEarning> earnings)
    {
        long gained = 0;
        var checkedIn = false;
        foreach (var earning in earnings)
        {
            if (earning.CheckIn)
            {
                if (DuoRules.CheckIn(rules, state, earning.GameDay, earning.BonusPercent, out var more)) checkedIn = true;
                gained += more;
            }
            else gained += DuoRules.Earn(rules, state, earning.GameDay, earning.Points, earning.BonusPercent);
        }
        return (gained, checkedIn);
    }

    private Entry Of(Guid character)
    {
        if (!_characters.TryGetValue(character, out var entry)) _characters[character] = entry = new Entry();
        return entry;
    }

    private static bool Waits(Entry entry, DateTime now, long cooldownMs) => entry.UnbondedAt is { } at && at.AddMilliseconds(cooldownMs) > now;

    private DuoBondRecord Record(Bond bond) =>
        new(bond.Id, bond.A, Of(bond.A).Name, bond.B, Of(bond.B).Name, bond.Affinity.Affinity, bond.Affinity.Day, bond.Affinity.DayPoints, bond.Affinity.CheckInDay);

    private sealed class Entry
    {
        public string Name = string.Empty;
        public DuoCardRecord? Card;
        public DateTime? UnbondedAt;
        public long? Bond;
    }

    private sealed class Bond(long id, Guid a, Guid b)
    {
        public long Id { get; } = id;
        public Guid A { get; } = a;
        public Guid B { get; } = b;
        public DuoAffinity Affinity { get; } = new();
    }
}
