using Game.Server.Net;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Server.Admin;

/// <summary>
/// Whether this world takes new logins (T-821): staff's <c>close_logins</c>, T-806's maintenance and a lost world row (T-824) are three reasons apart, and the gateway's one switch
/// (<see cref="Gateway.InMaintenance"/>, which <c>hello</c> checks and the world's row publishes as "open for logins") is on while any is. So ending maintenance does not open a world
/// staff closed, opening logins does not end maintenance, and nothing opens a process that lost its row. One per server, with or without the admin API
/// (<see cref="AdminRoad.Logins"/>). Thread-safe.
/// </summary>
public sealed class WorldLogins(Gateway gateway)
{
    private readonly object _lock = new();
    private bool _closed;
    private bool _maintenance;
    private bool _rowLost;

    /// <summary>True while staff have closed the world to logins (<c>close_logins</c>).</summary>
    public bool ClosedByStaff
    {
        get { lock (_lock) return _closed; }
    }

    /// <summary>True once another process took this world's row (T-824); never false again in this process.</summary>
    public bool RowLost
    {
        get { lock (_lock) return _rowLost; }
    }

    /// <summary>True while new logins are refused, for any reason.</summary>
    public bool Closed => gateway.InMaintenance;

    /// <summary>Closes or opens the world to logins as staff asked; returns whether staff had it closed before.</summary>
    public bool SetClosedByStaff(bool closed)
    {
        lock (_lock)
        {
            var before = _closed;
            _closed = closed;
            Apply();
            return before;
        }
    }

    /// <summary>Maintenance mode on or off (T-806's commands).</summary>
    public void SetMaintenance(bool on)
    {
        lock (_lock)
        {
            _maintenance = on;
            Apply();
        }
    }

    /// <summary>
    /// Another process took this world's row (<c>WorldBeacon.RowLost</c>, T-824, ADR-002 row 651): no new login from now until this process stops; the games running go on.
    /// </summary>
    public void LoseRow()
    {
        lock (_lock)
        {
            _rowLost = true;
            Apply();
        }
    }

    private void Apply() => gateway.InMaintenance = _closed || _maintenance || _rowLost;
}

/// <summary>
/// What the five live world commands share (T-821, ADR-004 points 9 and 10): one at a time per server, so the audit row's before is what the change replaced; the row is written first, so
/// a database that does not answer changes nothing (<c>unavailable</c>); then the change, which touches no tick state (the gateway's limit and switch and <c>LocalWorld</c> are safe from any
/// thread). The world's row shows it at the next heartbeat. A change to what it is already is still done and audited (<c>changed</c> false): staff asked, and the row says so.
/// </summary>
internal static class WorldChange
{
    public static async Task<AdminResult> RunAsync(AdminCall call, AdminRoad road, string action, Func<Dictionary<string, object?>> before, Dictionary<string, object?> after,
        Func<bool> apply, CancellationToken cancellation)
    {
        await road.WorldGate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            var world = road.Local.Id;
            var was = before();
            var audit = await road.Store.AppendAuditAsync(road.Draft(call, action, AdminTargetKinds.World, world, was, after), CancellationToken.None).ConfigureAwait(false);
            var changed = apply();
            road.Gateway.Log.Info($"[admin] world '{world}': {action} ({(changed ? "changed" : "as it was")}); the list shows it at the next heartbeat.");
            return Moderation.Result(AdminOutcomes.Done, audit, AdminTargetKinds.World, world, new() { ["changed"] = changed });
        }
        finally
        {
            road.WorldGate.Release();
        }
    }
}

/// <summary>
/// <c>set_player_limit</c> (T-821, <c>admin</c>, world scope): <c>limit</c> (0 to <see cref="AdminCommandFields.MaxPlayerLimit"/>) becomes this world's player limit now
/// (<see cref="Gateway.SetPlayerLimit"/>). Lowering it ends no game: new logins wait (<c>server_full</c>) until the players fall below it. <c>--net-max-sessions</c> stays the start value.
/// </summary>
public sealed class SetPlayerLimitCommand : IAdminCommand
{
    /// <inheritdoc />
    public string Action => AdminActions.SetPlayerLimit;

    /// <inheritdoc />
    public Task<AdminResult> RunAsync(AdminCall call, AdminRoad road, CancellationToken cancellation)
    {
        if (!AdminFields.Number(call.Body, AdminCommandFields.Limit, 0, AdminCommandFields.MaxPlayerLimit, out long limit)) return Task.FromResult(AdminResult.Refused(AdminErrors.InvalidRequest));
        var gateway = road.Gateway;
        return WorldChange.RunAsync(call, road, Action,
            () => new() { ["player_limit"] = gateway.PlayerLimit, ["players"] = gateway.SlotsInUse },
            new() { ["player_limit"] = (int)limit },
            () =>
            {
                var changed = gateway.PlayerLimit != (int)limit;
                gateway.SetPlayerLimit((int)limit);
                return changed;
            }, cancellation);
    }
}

/// <summary>
/// <c>close_logins</c> / <c>open_logins</c> (T-821, <c>admin</c>, world scope): no new login gets in (<c>bye maintenance</c> at its <c>hello</c>, as in maintenance; a resume still gets back in),
/// and the list shows the world <c>closed</c>; nobody playing is warned or sent away. Maintenance is apart (<see cref="WorldLogins"/>).
/// </summary>
public sealed class CloseLoginsCommand : IAdminCommand
{
    /// <inheritdoc />
    public string Action => AdminActions.CloseLogins;

    /// <inheritdoc />
    public Task<AdminResult> RunAsync(AdminCall call, AdminRoad road, CancellationToken cancellation) => LoginSwitch.SetAsync(call, road, Action, closed: true, cancellation);
}

/// <summary>
/// <c>open_logins</c> (T-821, <c>admin</c>, world scope): new logins get in again, unless maintenance is on (<see cref="CloseLoginsCommand"/>). Refused <c>row_lost</c> once this
/// process lost its world's row (T-824).
/// </summary>
public sealed class OpenLoginsCommand : IAdminCommand
{
    /// <inheritdoc />
    public string Action => AdminActions.OpenLogins;

    /// <inheritdoc />
    public Task<AdminResult> RunAsync(AdminCall call, AdminRoad road, CancellationToken cancellation) => LoginSwitch.SetAsync(call, road, Action, closed: false, cancellation);
}

internal static class LoginSwitch
{
    public static Task<AdminResult> SetAsync(AdminCall call, AdminRoad road, string action, bool closed, CancellationToken cancellation)
    {
        // T-824: opening could open nothing, so it says so. A loss that lands after this check still keeps the gateway closed (WorldLogins).
        if (!closed && road.Logins.RowLost) return Task.FromResult(AdminResult.Refused(AdminErrors.RowLost));
        return WorldChange.RunAsync(call, road, action,
            () => new() { ["logins_closed"] = road.Logins.ClosedByStaff, ["open_for_logins"] = !road.Logins.Closed },
            new() { ["logins_closed"] = closed },
            () => road.Logins.SetClosedByStaff(closed) != closed, cancellation);
    }
}

/// <summary>
/// <c>close_new_characters</c> (T-821, <c>admin</c>, world scope): no new character may be made on this world (<c>world_closed</c> at creation, from any world's gateway once the row says so);
/// the existing ones still play. <c>--world-new-characters</c> stays the start value.
/// </summary>
public sealed class CloseNewCharactersCommand : IAdminCommand
{
    /// <inheritdoc />
    public string Action => AdminActions.CloseNewCharacters;

    /// <inheritdoc />
    public Task<AdminResult> RunAsync(AdminCall call, AdminRoad road, CancellationToken cancellation) => CharacterSwitch.SetAsync(call, road, Action, open: false, cancellation);
}

/// <summary><c>open_new_characters</c> (T-821, <c>admin</c>, world scope): new characters may be made on this world again.</summary>
public sealed class OpenNewCharactersCommand : IAdminCommand
{
    /// <inheritdoc />
    public string Action => AdminActions.OpenNewCharacters;

    /// <inheritdoc />
    public Task<AdminResult> RunAsync(AdminCall call, AdminRoad road, CancellationToken cancellation) => CharacterSwitch.SetAsync(call, road, Action, open: true, cancellation);
}

internal static class CharacterSwitch
{
    public static Task<AdminResult> SetAsync(AdminCall call, AdminRoad road, string action, bool open, CancellationToken cancellation) =>
        WorldChange.RunAsync(call, road, action,
            () => new() { ["open_for_characters"] = road.Local.OpenForCharacters },
            new() { ["open_for_characters"] = open },
            () =>
            {
                var changed = road.Local.OpenForCharacters != open;
                road.Local.OpenForCharacters = open;
                return changed;
            }, cancellation);
}
