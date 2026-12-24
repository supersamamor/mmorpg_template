using Game.Server.Net;
using Game.Server.World.Admin;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Server.Admin;

/// <summary>What the stall and channel commands share (T-1050): the character they are about must be in this world now, found in memory (no database read).</summary>
internal static class LiveCharacter
{
    /// <summary>The gateway's link of the character with permanent id <paramref name="character"/> when the world holds it now (playing, in its grace period, or standing as its stall), else null.</summary>
    public static CharacterLink? Find(AdminRoad road, Guid character) =>
        road.Gateway.LinkOfCharacter(character) is { } link && road.World.LocationOf(link.Character) is not null ? link : null;
}

/// <summary>
/// <c>close_stall</c> (T-1050, <c>gm</c>, world scope of the character): closes the character's open vending stall, whether its owner plays or is away. It runs on the tick of the
/// instance that holds the stall, in turn with that tick's purchases (hard rule 10), and ends the stall as the owner's own close does: nothing is deleted, the listed items never left
/// the owner's bag, and the held proceeds are paid to an owner who plays or kept (saved with the character) for one who is away. A stall without its owner leaves nothing to stand for,
/// so that character then leaves the world, saved, as at the end of any such stall. The audit row is written after the step, before the answer (the change is not in the database).
/// Refused: <c>not_in_world</c>, <c>no_stall</c>.
/// </summary>
public sealed class CloseStallCommand : IAdminCommand
{
    /// <inheritdoc />
    public string Action => AdminActions.CloseStall;

    /// <inheritdoc />
    public async Task<AdminResult> RunAsync(AdminCall call, AdminRoad road, CancellationToken cancellation)
    {
        if (!AdminFields.Id(call.Body, AdminCommandFields.CharacterId, out var character)) return AdminResult.Refused(AdminErrors.InvalidRequest);
        if (LiveCharacter.Find(road, character) is not { } link) return AdminResult.Refused(AdminErrors.NotInWorld);
        var step = await road.SendAsync(new StaffStallClose(link.Character, Action), cancellation).ConfigureAwait(false);
        if (step.Error is { } refused) return AdminResult.Refused(refused);
        var seen = step.Values;
        var target = character.ToString();
        var before = new Dictionary<string, object?>
        {
            ["open"] = true, ["stall"] = seen["stall"], ["sign"] = seen["sign"], ["listings"] = seen["listings"], ["owner_online"] = seen["owner_online"], ["map"] = seen["map"],
            ["channel"] = seen["channel"], ["proceeds_held"] = (long)seen["proceeds_paid"]! + (long)seen["proceeds_held"]!,
        };
        var after = new Dictionary<string, object?> { ["open"] = false, ["proceeds_paid"] = seen["proceeds_paid"], ["proceeds_held"] = seen["proceeds_held"] };
        var audit = await road.Store.AppendAuditAsync(road.Draft(call, Action, AdminTargetKinds.Character, target, before, after), CancellationToken.None).ConfigureAwait(false);
        return Moderation.Result(AdminOutcomes.Done, audit, AdminTargetKinds.Character, target, new(seen));
    }
}

/// <summary>
/// <c>move_character_channel</c> (T-1050, <c>gm</c>, world scope of the character): moves a character playing here to channel <c>channel</c> of the map it is on, by the rules of a
/// player's own switch: refused <c>dead</c>, <c>in_combat</c>, <c>trading</c>, <c>stall_open</c> (close the stall first), <c>on_cooldown</c>, then under the world's lock
/// <c>unknown_channel</c>, <c>same_channel</c>, <c>channel_full</c>; on a map without channels <c>not_channeled</c>, and <c>not_in_world</c> when it is not here. A refusal changes
/// nothing and the player is told nothing; a move is the player's switch (same cell, a fresh view, the cooldown starts). The audit row is written after the move, before the answer.
/// </summary>
public sealed class MoveCharacterChannelCommand : IAdminCommand
{
    /// <inheritdoc />
    public string Action => AdminActions.MoveCharacterChannel;

    /// <inheritdoc />
    public async Task<AdminResult> RunAsync(AdminCall call, AdminRoad road, CancellationToken cancellation)
    {
        if (!AdminFields.Id(call.Body, AdminCommandFields.CharacterId, out var character)
            || !AdminFields.Number(call.Body, AdminCommandFields.Channel, 1, AdminCommandFields.MaxChannel, out long channel))
            return AdminResult.Refused(AdminErrors.InvalidRequest);
        if (LiveCharacter.Find(road, character) is not { } link) return AdminResult.Refused(AdminErrors.NotInWorld);
        var step = await road.SendAsync(new StaffChannelMove(link.Character, Action, (int)channel), cancellation).ConfigureAwait(false);
        if (step.Error is { } refused) return AdminResult.Refused(refused);
        var moved = step.Values;
        var target = character.ToString();
        var audit = await road.Store.AppendAuditAsync(road.Draft(call, Action, AdminTargetKinds.Character, target,
            new Dictionary<string, object?> { ["map"] = moved["map"], ["channel"] = moved["from_channel"] },
            new Dictionary<string, object?> { ["map"] = moved["map"], ["channel"] = moved["to_channel"] }), CancellationToken.None).ConfigureAwait(false);
        return Moderation.Result(AdminOutcomes.Done, audit, AdminTargetKinds.Character, target, new(moved));
    }
}
