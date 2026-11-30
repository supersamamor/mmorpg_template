using System.Security.Claims;
using System.Text.Json;
using Game.Shared.Vocabulary;

namespace Game.Admin.Auth;

/// <summary>Turns the provider's claims into a staff member (ARCHITECTURE §12.2): the role from the configured groups, the id from <c>sub</c>, a display name.</summary>
public static class RoleMapping
{
    /// <summary>The longest staff id the server takes (docs/ADMIN_API.md).</summary>
    public const int MaxIdLength = 128;

    /// <summary>The longest display name the server takes.</summary>
    public const int MaxNameLength = 64;

    /// <summary>
    /// The highest role any value of the role claim gives, or null. Values are compared exactly (letter case too). A claim whose value is a JSON array of texts counts as
    /// each of them.
    /// </summary>
    public static string? RoleOf(IEnumerable<Claim> claims, OidcSettings settings) => GrantOf(claims, settings)?.Role;

    /// <summary>
    /// The role and its worlds (T-821): the highest role any group gives, from <c>Oidc:Roles</c> (every world) or <c>Oidc:WorldRoles</c> (some worlds); its worlds are every world when an
    /// every-world group gives that role, else every world named by the world groups that give it. A lower role a person also holds is not kept: one role and one scope per sign-in, so the
    /// server and the audit log see one (docs/ADMIN_PANEL.md "Roles per world"). Null when no group gives a role.
    /// </summary>
    public static (string Role, IReadOnlyList<string>? Worlds)? GrantOf(IEnumerable<Claim> claims, OidcSettings settings)
    {
        var groups = new HashSet<string>(claims.Where(c => c.Type == settings.RoleClaim).SelectMany(c => Values(c.Value)), StringComparer.Ordinal);
        foreach (var role in StaffRoles.All.Ordered.Reverse())
        {
            if (settings.Roles.TryGetValue(role, out var wanted) && wanted.Any(groups.Contains)) return (role, null);
            var worlds = settings.WorldRoles.Where(g => g.Role == role && groups.Contains(g.Group)).SelectMany(g => g.Worlds).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            if (worlds.Count > 0) return (role, worlds);
        }
        return null;
    }

    private static IEnumerable<string> Values(string value)
    {
        if (!value.StartsWith('[')) return [value];
        try
        {
            using var json = JsonDocument.Parse(value);
            return json.RootElement.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToList();
        }
        catch (JsonException)
        {
            return [value];
        }
    }

    /// <summary>True when <paramref name="id"/> fits the server's staff id: 1 to 128 of <c>A-Z a-z 0-9 . _ - @ : |</c>.</summary>
    public static bool IsStaffId(string? id) =>
        id is { Length: > 0 and <= MaxIdLength } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '@' or ':' or '|');

    /// <summary>A display name the server takes: no control characters, trimmed, at most 64; <paramref name="fallback"/> (cut to fit) when nothing is left.</summary>
    public static string DisplayName(string? name, string fallback)
    {
        var text = new string((name ?? string.Empty).Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (text.Length == 0) text = fallback;
        if (text.Length <= MaxNameLength) return text;
        var cut = char.IsHighSurrogate(text[MaxNameLength - 1]) ? MaxNameLength - 1 : MaxNameLength;
        return text[..cut].TrimEnd();
    }
}
