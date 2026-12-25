using System.Net;
using System.Security.Cryptography;
using System.Text;
using Game.Server.Accounts;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Server.Admin;

/// <summary>
/// The service credential the panel proves itself with (ARCHITECTURE §12.1). Only its SHA-256 is kept; a candidate is hashed the same way and the two digests are compared with
/// <see cref="CryptographicOperations.FixedTimeEquals"/>, so the time taken depends neither on how much of it is right nor on its length. It never appears in a log line, an
/// exception or <see cref="ToString"/>.
/// </summary>
public sealed class ServiceCredential
{
    private readonly byte[] _digest;

    /// <summary>Keeps the digest of <paramref name="secret"/> (trimmed); throws when it is shorter than <see cref="AdminOptions.MinCredentialLength"/>.</summary>
    public ServiceCredential(string secret)
    {
        ArgumentNullException.ThrowIfNull(secret);
        secret = secret.Trim();
        if (secret.Length < AdminOptions.MinCredentialLength) throw new ArgumentException($"A service credential has at least {AdminOptions.MinCredentialLength} characters.", nameof(secret));
        _digest = Digest(secret);
        Key = Convert.ToHexString(SHA256.HashData(_digest))[..16]; // a name for the rate limit's table: a hash of the digest, so it gives nothing away
    }

    /// <summary>A short, non-secret name of this credential (for the rate limit; never the credential or its digest).</summary>
    public string Key { get; }

    /// <summary>True when <paramref name="candidate"/> is the credential. Constant time in the candidate's content and length.</summary>
    public bool Matches(string? candidate) => CryptographicOperations.FixedTimeEquals(_digest, Digest(candidate ?? string.Empty));

    /// <summary>The credential from an <c>Authorization: Bearer ...</c> header value, or null.</summary>
    public static string? FromHeader(string? authorization) =>
        authorization is { } value && value.StartsWith(AdminHeaders.CredentialScheme, StringComparison.Ordinal) ? value[AdminHeaders.CredentialScheme.Length..].Trim() : null;

    /// <inheritdoc />
    public override string ToString() => "ServiceCredential { *** }";

    private static byte[] Digest(string text) => SHA256.HashData(Encoding.UTF8.GetBytes(text));
}

/// <summary>
/// Which worlds a staff member's role reaches (T-821, ADR-004 point 9): every world, or a list of world ids. The panel sends it in <see cref="AdminHeaders.StaffWorlds"/> from the identity
/// provider's groups, as it sends the role; the server checks its shape and that it reaches what is asked (<see cref="AdminCommandTable"/>).
/// </summary>
public sealed class StaffScope
{
    private readonly HashSet<string> _worlds;

    private StaffScope(bool everyWorld, IEnumerable<string> worlds)
    {
        EveryWorld = everyWorld;
        _worlds = new HashSet<string>(worlds, StringComparer.Ordinal);
    }

    /// <summary>Every world.</summary>
    public static StaffScope Every { get; } = new(true, []);

    /// <summary>These worlds only (each a world id).</summary>
    public static StaffScope Of(params string[] worlds)
    {
        if (worlds.Length == 0 || worlds.Any(w => !WorldIds.IsValid(w))) throw new ArgumentException("A scope names one world id or more.", nameof(worlds));
        return new StaffScope(false, worlds);
    }

    /// <summary>True for every world.</summary>
    public bool EveryWorld { get; }

    /// <summary>The worlds named (empty for every world).</summary>
    public IReadOnlyCollection<string> Worlds => _worlds;

    /// <summary>True when the scope reaches <paramref name="world"/>.</summary>
    public bool Includes(string world) => EveryWorld || _worlds.Contains(world);

    /// <summary>
    /// The scope of a header value: missing is every world (callers from before T-821, which had no scope); <c>*</c> is every world; else 1 to <see cref="AdminHeaders.MaxScopeWorlds"/>
    /// world ids separated by <c>,</c> (spaces around them allowed), each once. Anything else is null: <c>invalid_staff</c>.
    /// </summary>
    public static StaffScope? Parse(string? header)
    {
        if (header is null) return Every;
        var text = header.Trim();
        if (text == AdminHeaders.EveryWorld) return Every;
        var parts = text.Split(',').Select(p => p.Trim()).ToList();
        if (parts.Count is 0 or > AdminHeaders.MaxScopeWorlds || parts.Any(p => !WorldIds.IsValid(p)) || parts.Distinct(StringComparer.Ordinal).Count() != parts.Count) return null;
        return new StaffScope(false, parts);
    }

    /// <summary>The header value: <c>*</c> or the ids in order.</summary>
    public override string ToString() => EveryWorld ? AdminHeaders.EveryWorld : string.Join(',', _worlds.Order(StringComparer.Ordinal));
}

/// <summary>
/// The staff member a request is made for, as the panel says (ARCHITECTURE §12.2): the identity provider's subject, a display name, a role and (T-821) the worlds it reaches. The server
/// checks the shape and that the role is a role; that the person is who the panel says, and holds that role on those worlds, it takes from the panel, which signed them in with OIDC and MFA
/// (docs/ADMIN_API.md "Trust").
/// </summary>
/// <param name="Id">The stable id (the OIDC subject).</param>
/// <param name="Name">The display name.</param>
/// <param name="Role">A "Staff roles" term.</param>
public sealed record StaffIdentity(string Id, string Name, string Role)
{
    /// <summary>The longest id.</summary>
    public const int MaxIdLength = 128;

    /// <summary>The longest display name.</summary>
    public const int MaxNameLength = 64;

    /// <summary>The worlds the role reaches (T-821); every world unless said.</summary>
    public StaffScope Scope { get; init; } = StaffScope.Every;

    /// <summary>
    /// The staff member from the headers, or an "Admin errors" term: <c>invalid_staff</c> for a missing or malformed id or name, or a malformed world scope; <c>unknown_role</c> for a
    /// missing role or one that is not a role. The name is percent-decoded (headers are ASCII). A missing scope is every world (<see cref="StaffScope.Parse"/>).
    /// </summary>
    public static StaffIdentity? Parse(string? id, string? name, string? role, out string? error, string? worlds = null)
    {
        error = null;
        if (id is null || id.Length is 0 or > MaxIdLength || !id.All(IsIdChar))
        {
            error = AdminErrors.InvalidStaff;
            return null;
        }
        string? decoded = null;
        try
        {
            if (name is not null) decoded = Uri.UnescapeDataString(name).Trim();
        }
        catch (UriFormatException)
        {
            decoded = null;
        }
        if (decoded is null || decoded.Length is 0 or > MaxNameLength || decoded.Any(char.IsControl))
        {
            error = AdminErrors.InvalidStaff;
            return null;
        }
        if (role is null || !StaffRoles.All.Contains(role))
        {
            error = AdminErrors.UnknownRole;
            return null;
        }
        if (StaffScope.Parse(worlds) is not { } scope)
        {
            error = AdminErrors.InvalidStaff;
            return null;
        }
        return new StaffIdentity(id, decoded, role) { Scope = scope };
    }

    /// <summary>The id only: display names are for the panel and the audit log, not the server's log.</summary>
    public override string ToString() => Scope.EveryWorld ? $"staff {Id} ({Role})" : $"staff {Id} ({Role} on {Scope})";

    private static bool IsIdChar(char c) => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '.' or '_' or '-' or '@' or ':' or '|';
}

/// <summary>
/// The admin API's rate limits: one token bucket per credential for every request it makes, and one per address for requests whose credential is missing or wrong, so guessing
/// is slow and the panel cannot be starved by someone without the credential. Both tables are bounded. Thread-safe; time comes from <paramref name="time"/>.
/// </summary>
public sealed class AdminRateLimit(AdminOptions options, TimeProvider time)
{
    /// <summary>The most addresses (and credentials) kept; past it a table starts over (a flood from that many addresses is a network problem, not a guessing one).</summary>
    public const int MaxKeys = 4_096;

    private readonly object _lock = new();
    private readonly DateTimeOffset _start = time.GetUtcNow();
    private readonly Dictionary<string, Bucket> _credentials = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Bucket> _failures = new(StringComparer.Ordinal);

    private double NowMs => (time.GetUtcNow() - _start).TotalMilliseconds; // a clock set back only stops the refill for a while

    /// <summary>Takes a request of the credential; false (with when to retry) when it is over its rate.</summary>
    public bool AllowRequest(string credentialKey, out int retryAfterSeconds)
    {
        lock (_lock)
            return Take(_credentials, credentialKey, options.RateLimitPerSecond / 1000.0, options.RateLimitBurst, out retryAfterSeconds);
    }

    /// <summary>True while the address may still try a credential (it has failed less than its burst lately).</summary>
    public bool MayTry(IPAddress? address, out int retryAfterSeconds)
    {
        lock (_lock)
        {
            retryAfterSeconds = 0;
            if (!_failures.TryGetValue(AddressKeys.Of(address), out var bucket)) return true;
            bucket.Refill(NowMs, options.FailuresPerMinute / 60_000.0, options.FailureBurst);
            if (bucket.Tokens >= 1) return true;
            retryAfterSeconds = bucket.SecondsToOne(options.FailuresPerMinute / 60_000.0);
            return false;
        }
    }

    /// <summary>Counts a request with a missing or wrong credential against its address.</summary>
    public void CountFailure(IPAddress? address)
    {
        lock (_lock) Take(_failures, AddressKeys.Of(address), options.FailuresPerMinute / 60_000.0, options.FailureBurst, out _);
    }

    private bool Take(Dictionary<string, Bucket> table, string key, double perMs, int burst, out int retryAfterSeconds)
    {
        if (!table.TryGetValue(key, out var bucket))
        {
            if (table.Count >= MaxKeys) table.Clear();
            table[key] = bucket = new Bucket(burst, NowMs);
        }
        bucket.Refill(NowMs, perMs, burst);
        retryAfterSeconds = 0;
        if (bucket.Tokens >= 1)
        {
            bucket.Tokens -= 1;
            return true;
        }
        retryAfterSeconds = bucket.SecondsToOne(perMs);
        return false;
    }

    private sealed class Bucket(double tokens, double atMs)
    {
        public double Tokens = tokens;
        private double _atMs = atMs;

        public void Refill(double nowMs, double perMs, int burst)
        {
            if (nowMs <= _atMs) return;
            Tokens = Math.Min(burst, Tokens + (nowMs - _atMs) * perMs);
            _atMs = nowMs;
        }

        public int SecondsToOne(double perMs) => Math.Max(1, (int)Math.Ceiling((1 - Tokens) / perMs / 1000.0));
    }
}

/// <summary>What a world-scoped role must reach for a command to run (T-821): the world answering, and for some commands its target too.</summary>
public enum AdminScopeTarget
{
    /// <summary>The world answering (announcements, maintenance, the live settings).</summary>
    World,

    /// <summary>The world answering and the world of the command's <c>character_id</c> (item, currency and place fixes).</summary>
    Character,

    /// <summary>The world answering, where the command's <c>account_id</c> plays now (kick: it ends the game here and the account's sessions).</summary>
    Player,

    /// <summary>Account-wide: every world only (bans, mutes, the deletion and export queue, chat reports).</summary>
    EveryWorld,
}

/// <summary>One row of <see cref="AdminCommandTable"/>: the lowest role, and what a world-scoped role must reach.</summary>
/// <param name="LowestRole">A "Staff roles" term.</param>
/// <param name="Target">What the scope must reach.</param>
public sealed record AdminCommandRule(string LowestRole, AdminScopeTarget Target)
{
    /// <summary>Its "Admin scopes" term: <c>every_world</c> for an account-wide command, else <c>world</c>.</summary>
    public string Scope => Target == AdminScopeTarget.EveryWorld ? AdminScopes.EveryWorld : AdminScopes.World;
}

/// <summary>
/// Every admin command, the lowest role that may run it (ARCHITECTURE §12.2) and the world scope it needs (T-821, ADR-004 point 9), in one place. The server checks it for every command,
/// whatever the panel shows; reads need any role, and the account-wide reads an every-world scope (<see cref="IsAccountWideRead"/>). T-806 and T-821 add their commands here.
/// </summary>
public static class AdminCommandTable
{
    /// <summary>The rule of each "Admin actions" term.</summary>
    public static readonly IReadOnlyDictionary<string, AdminCommandRule> Rules = new Dictionary<string, AdminCommandRule>(StringComparer.Ordinal)
    {
        [AdminActions.Kick] = new(StaffRoles.Support, AdminScopeTarget.Player),
        // T-806 (ARCHITECTURE §12.2): support mutes and handles the store-compliance queue; gm bans, fixes items, currency and places, and announces; admin runs maintenance.
        // T-821 (ADR-004 point 9): bans, mutes, the queue and chat reports follow the person into every world, so they need an every-world scope.
        [AdminActions.Mute] = new(StaffRoles.Support, AdminScopeTarget.EveryWorld),
        [AdminActions.Unmute] = new(StaffRoles.Support, AdminScopeTarget.EveryWorld),
        [AdminActions.OpenRequest] = new(StaffRoles.Support, AdminScopeTarget.EveryWorld),
        [AdminActions.CompleteRequest] = new(StaffRoles.Support, AdminScopeTarget.EveryWorld),
        [AdminActions.CancelRequest] = new(StaffRoles.Support, AdminScopeTarget.EveryWorld),
        [AdminActions.CloseReport] = new(StaffRoles.Support, AdminScopeTarget.EveryWorld),   // T-901: support reads and closes players' reports of chat lines (and mutes)
        [AdminActions.Ban] = new(StaffRoles.Gm, AdminScopeTarget.EveryWorld),
        [AdminActions.Unban] = new(StaffRoles.Gm, AdminScopeTarget.EveryWorld),
        [AdminActions.GiveItem] = new(StaffRoles.Gm, AdminScopeTarget.Character),
        [AdminActions.RemoveItem] = new(StaffRoles.Gm, AdminScopeTarget.Character),
        [AdminActions.ChangeCurrency] = new(StaffRoles.Gm, AdminScopeTarget.Character),
        [AdminActions.Unstick] = new(StaffRoles.Gm, AdminScopeTarget.Character),
        [AdminActions.Announce] = new(StaffRoles.Gm, AdminScopeTarget.World),
        [AdminActions.StartMaintenance] = new(StaffRoles.Admin, AdminScopeTarget.World),
        [AdminActions.EndMaintenance] = new(StaffRoles.Admin, AdminScopeTarget.World),
        // T-821: a world's live settings are the admin's, as maintenance is.
        [AdminActions.SetPlayerLimit] = new(StaffRoles.Admin, AdminScopeTarget.World),
        [AdminActions.OpenLogins] = new(StaffRoles.Admin, AdminScopeTarget.World),
        [AdminActions.CloseLogins] = new(StaffRoles.Admin, AdminScopeTarget.World),
        [AdminActions.OpenNewCharacters] = new(StaffRoles.Admin, AdminScopeTarget.World),
        [AdminActions.CloseNewCharacters] = new(StaffRoles.Admin, AdminScopeTarget.World),
        // T-1050: a stall or a character's channel is a fix to one character in this world, as unstick is.
        [AdminActions.CloseStall] = new(StaffRoles.Gm, AdminScopeTarget.Character),
        [AdminActions.MoveCharacterChannel] = new(StaffRoles.Gm, AdminScopeTarget.Character),
        // T-1053 (ADR-008 R14): the premium currency is the account's on every world, so its commands need an every-world scope. Giving it is the admin's (it is worth real money);
        // taking it back (support, a refund staff settle by hand) is the gm's, as currency fixes are.
        [AdminActions.PremiumGrant] = new(StaffRoles.Admin, AdminScopeTarget.EveryWorld),
        [AdminActions.PremiumRevoke] = new(StaffRoles.Gm, AdminScopeTarget.EveryWorld),
    };

    /// <summary>The lowest role for each "Admin actions" term (from <see cref="Rules"/>).</summary>
    public static readonly IReadOnlyDictionary<string, string> LowestRole = Rules.ToDictionary(r => r.Key, r => r.Value.LowestRole, StringComparer.Ordinal);

    /// <summary>Every command the server runs (T-804, T-806, T-821, T-1050, T-1053), one of each.</summary>
    public static IReadOnlyList<IAdminCommand> AllCommands() =>
    [
        new KickCommand(), new BanCommand(), new UnbanCommand(), new MuteCommand(), new UnmuteCommand(), new GiveItemCommand(), new RemoveItemCommand(), new ChangeCurrencyCommand(),
        new UnstickCommand(), new AnnounceCommand(), new StartMaintenanceCommand(), new EndMaintenanceCommand(), new OpenRequestCommand(), new CompleteRequestCommand(), new CancelRequestCommand(),
        new CloseReportCommand(), new SetPlayerLimitCommand(), new OpenLoginsCommand(), new CloseLoginsCommand(), new OpenNewCharactersCommand(), new CloseNewCharactersCommand(),
        new CloseStallCommand(), new MoveCharacterChannelCommand(), new PremiumGrantCommand(), new PremiumRevokeCommand(),
    ];

    /// <summary>The lowest role for reads (status, lookups, the audit log).</summary>
    public const string ReadRole = StaffRoles.Support;

    /// <summary>
    /// True for a read that is account-wide (T-821): the support queue, chat reports, an account's bans, mutes and requests, and its premium currency (T-1053). They need an every-world
    /// scope, as their commands do.
    /// <paramref name="rest"/> is the path after <see cref="AdminPaths.Root"/>.
    /// </summary>
    public static bool IsAccountWideRead(string rest) =>
        rest == AdminPaths.Requests[AdminPaths.Root.Length..] || rest == AdminPaths.ChatReports[AdminPaths.Root.Length..] || rest.EndsWith(AdminPaths.ModerationSuffix, StringComparison.Ordinal)
        || rest.EndsWith(AdminPaths.PremiumSuffix, StringComparison.Ordinal);

    /// <summary>The rule of <paramref name="action"/> with <paramref name="lowestRole"/>: its row of <see cref="Rules"/>, or every world for an action it does not know (a test's own table).</summary>
    public static AdminCommandRule RuleOf(string action, string lowestRole) =>
        Rules.TryGetValue(action, out var rule) ? rule with { LowestRole = lowestRole } : new AdminCommandRule(lowestRole, AdminScopeTarget.EveryWorld);

    /// <summary>True when <paramref name="role"/> may run <paramref name="action"/>; false for an unknown action or role.</summary>
    public static bool Allows(string action, string role) => LowestRole.TryGetValue(action, out var lowest) && StaffRoles.AtLeast(role, lowest);
}
