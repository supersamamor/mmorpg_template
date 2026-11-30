using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Claims;
using Game.Admin.Api;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Admin.Auth;

/// <summary>
/// The signed-in staff member. It comes only from the sign-in (the protected cookie), never from a field, header or address the browser sends with a request.
/// </summary>
/// <param name="Id">The provider's subject; the server's <c>X-Staff-Id</c>.</param>
/// <param name="Name">The display name; <c>X-Staff-Name</c>.</param>
/// <param name="Role">A "Staff roles" term; <c>X-Staff-Role</c>.</param>
/// <param name="SessionId">This sign-in, so signing out can end it.</param>
/// <param name="ExpiresAt">When this sign-in ends.</param>
public sealed record Staff(string Id, string Name, string Role, string SessionId, DateTimeOffset ExpiresAt)
{
    /// <summary>The worlds the role reaches (T-821; <c>X-Staff-Worlds</c>): null for every world.</summary>
    public IReadOnlyList<string>? Worlds { get; init; }

    /// <summary>The world the panel calls for this staff member now: the one picked (<see cref="StaffSessions.Pick"/>), else the first of the panel's worlds in scope.</summary>
    public string World { get; init; } = WorldIds.Main;

    /// <summary>True for a role on every world.</summary>
    public bool EveryWorld => Worlds is null;

    /// <summary>True when the scope reaches <paramref name="world"/>.</summary>
    public bool InScope(string world) => Worlds is null || Worlds.Contains(world, StringComparer.Ordinal);

    /// <summary>The value of <c>X-Staff-Worlds</c>.</summary>
    public string ScopeHeader => Worlds is null ? AdminHeaders.EveryWorld : string.Join(',', Worlds);

    /// <summary>True when the role is at least <paramref name="lowest"/>. A lowest role the panel does not know is never reached: its button stays grey.</summary>
    public bool Reaches(string lowest) => StaffRoles.All.Contains(lowest) && StaffRoles.AtLeast(Role, lowest);

    /// <summary>
    /// True when the role reaches <paramref name="command"/>'s lowest role and the scope its scope (T-821): an account-wide command (<c>every_world</c>) needs every world. The server checks
    /// both anyway; this only greys out what would be refused.
    /// </summary>
    public bool MayRun(CommandInfo command) => Reaches(command.LowestRole) && (EveryWorld || command.Scope != AdminScopes.EveryWorld);

    /// <summary>The id, role and scope only: names stay out of logs.</summary>
    public override string ToString() => Worlds is null ? $"staff {Id} ({Role})" : $"staff {Id} ({Role} on {ScopeHeader})";
}

/// <summary>
/// The panel's sign-ins: what goes into the cookie, and whether one still holds. A signed-out sign-in is remembered until it would have ended, so a copy of its cookie
/// and a page still open stop working too (in this process: after a restart only the expiry holds).
/// </summary>
public sealed class StaffSessions(TimeProvider time, PanelSettings settings)
{
    private const string IdClaim = "panel:staff_id";
    private const string NameClaim = "panel:staff_name";
    private const string RoleClaim = "panel:staff_role";
    private const string SessionClaim = "panel:session";
    private const string ExpiresClaim = "panel:expires";
    private const string WorldsClaim = "panel:staff_worlds";

    private readonly ConcurrentDictionary<string, DateTimeOffset> _ended = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _picked = new(StringComparer.Ordinal);   // T-821: sign-in → the world picked (in this process; a restart starts at the first)

    /// <summary>When a sign-in made now ends.</summary>
    public DateTimeOffset NewExpiry() => time.GetUtcNow().AddMinutes(settings.SessionMinutes);

    /// <summary>A principal that holds the staff member and nothing else of what the provider sent; <paramref name="worlds"/> null is every world (T-821).</summary>
    public ClaimsPrincipal Principal(string id, string name, string role, DateTimeOffset expires, string scheme, IReadOnlyList<string>? worlds = null) => new(new ClaimsIdentity(
    [
        new Claim(IdClaim, id), new Claim(NameClaim, name), new Claim(RoleClaim, role), new Claim(SessionClaim, Guid.NewGuid().ToString("N")),
        new Claim(ExpiresClaim, expires.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)),
        new Claim(WorldsClaim, worlds is null ? AdminHeaders.EveryWorld : string.Join(',', worlds)),
    ], scheme, NameClaim, RoleClaim));

    /// <summary>The staff member of <paramref name="principal"/>, or null when it is none, has ended or was signed out.</summary>
    public Staff? Resolve(ClaimsPrincipal? principal)
    {
        if (principal?.Identity?.IsAuthenticated != true) return null;
        var id = principal.FindFirst(IdClaim)?.Value;
        var name = principal.FindFirst(NameClaim)?.Value;
        var role = principal.FindFirst(RoleClaim)?.Value;
        var session = principal.FindFirst(SessionClaim)?.Value;
        if (!RoleMapping.IsStaffId(id) || name is null || role is null || session is null || !StaffRoles.All.Contains(role)) return null;
        if (!long.TryParse(principal.FindFirst(ExpiresClaim)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)) return null;
        var expires = DateTimeOffset.FromUnixTimeSeconds(seconds);
        if (expires <= time.GetUtcNow() || _ended.ContainsKey(session)) return null;
        // T-821: the scope (a sign-in from before it has none: every world, as it was), and the world the panel calls, which must be one of the panel's in scope.
        var scope = principal.FindFirst(WorldsClaim)?.Value ?? AdminHeaders.EveryWorld;
        IReadOnlyList<string>? worlds = scope == AdminHeaders.EveryWorld ? null : scope.Split(',');
        if (worlds is not null && (worlds.Count == 0 || worlds.Any(w => !WorldIds.IsValid(w)))) return null;
        var staff = new Staff(id!, name, role, session, expires) { Worlds = worlds };
        var mine = Visible(staff);
        var world = _picked.TryGetValue(session, out var picked) && mine.Any(w => w.Id == picked) ? picked : mine.FirstOrDefault()?.Id ?? settings.Worlds[0].Id;
        return staff with { World = world };
    }

    /// <summary>The panel's worlds this staff member's scope reaches, in the configured order: what the picker offers.</summary>
    public IReadOnlyList<PanelWorld> Visible(Staff staff) => settings.Worlds.Where(w => staff.InScope(w.Id)).ToList();

    /// <summary>Picks the world the panel calls for this sign-in; false (nothing changed) when it is not one of <see cref="Visible"/>.</summary>
    public bool Pick(Staff staff, string? world)
    {
        if (world is null || !Visible(staff).Any(w => w.Id == world)) return false;
        _picked[staff.SessionId] = world;
        return true;
    }

    /// <summary>Ends a sign-in.</summary>
    public void End(Staff staff)
    {
        var now = time.GetUtcNow();
        foreach (var old in _ended.Where(e => e.Value <= now).ToList())
        {
            _ended.TryRemove(old.Key, out _);
            _picked.TryRemove(old.Key, out _);
        }
        _ended[staff.SessionId] = staff.ExpiresAt;
        _picked.TryRemove(staff.SessionId, out _);
    }
}
