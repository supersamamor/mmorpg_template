using Game.Shared.Premium;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Server.Admin;

/// <summary>
/// <c>premium_grant</c> (T-1053, ADR-008 R14, <c>admin</c>, every world): gives the account <c>amount</c> premium currency, earned (never paid), for support. The ledger row and the audit
/// row (before and after: the balance, paid and earned) are one transaction. The admin request id is the ledger id: the same request again gives nothing and answers the first change.
/// </summary>
public sealed class PremiumGrantCommand : IAdminCommand
{
    /// <inheritdoc />
    public string Action => AdminActions.PremiumGrant;

    /// <inheritdoc />
    public Task<AdminResult> RunAsync(AdminCall call, AdminRoad road, CancellationToken cancellation) => PremiumChanges.RunAsync(call, road, Action, grant: true, cancellation);
}

/// <summary>
/// <c>premium_revoke</c> (T-1053, ADR-008 R14, <c>gm</c>, every world): takes <c>amount</c> premium currency from the account, never more than it holds (<c>not_enough</c>), paid first. The
/// ledger row and the audit row are one transaction; the same request again takes nothing. Refunds from a store go by their order id instead (T-1054), down to zero.
/// </summary>
public sealed class PremiumRevokeCommand : IAdminCommand
{
    /// <inheritdoc />
    public string Action => AdminActions.PremiumRevoke;

    /// <inheritdoc />
    public Task<AdminResult> RunAsync(AdminCall call, AdminRoad road, CancellationToken cancellation) => PremiumChanges.RunAsync(call, road, Action, grant: false, cancellation);
}

/// <summary>The two premium commands' one road.</summary>
internal static class PremiumChanges
{
    public static async Task<AdminResult> RunAsync(AdminCall call, AdminRoad road, string action, bool grant, CancellationToken cancellation)
    {
        if (!AdminFields.Id(call.Body, AdminCommandFields.AccountId, out var account)
            || !AdminFields.Number(call.Body, AdminCommandFields.Amount, 1, PremiumBalance.MaxChange, out long amount))
            return AdminResult.Refused(AdminErrors.InvalidRequest);
        if (road.Premium is not { } wallet) return AdminResult.Refused(AdminErrors.Unavailable);
        if (await road.Store.GetAccountAsync(account, cancellation).ConfigureAwait(false) is null) return AdminResult.Refused(AdminErrors.UnknownTarget);
        var target = account.ToString();
        AuditDraft Audit(PremiumBalance before, PremiumBalance after) => road.Draft(call, action, AdminTargetKinds.Account, target, Values(before), Values(after));
        // Not cut off halfway: once committed, the answer must say so.
        var result = grant
            ? await wallet.StaffGrantAsync(account, call.RequestId, amount, Audit, CancellationToken.None).ConfigureAwait(false)
            : await wallet.StaffRevokeAsync(account, call.RequestId, amount, Audit, CancellationToken.None).ConfigureAwait(false);
        if (result.Outcome == PremiumOutcomes.Refused)
            return AdminResult.Refused(result.Refusal switch
            {
                PremiumRefusals.NotEnough => AdminErrors.NotEnough,
                PremiumRefusals.BalanceFull => AdminErrors.CurrencyLimit,
                _ => AdminErrors.InvalidRequest,   // invalid_id or id_conflict: a request id used before for another account or amount
            });
        var repeated = result.Outcome == PremiumOutcomes.Repeated;
        // A repeat changed nothing: no audit id in the answer, so the runner neither logs it as run nor raises AdminActionApplied again; the first row's is in the result.
        return new AdminResult(AdminOutcomes.Done, repeated ? null : result.AuditId, null, new Dictionary<string, object?>
        {
            ["target_kind"] = AdminTargetKinds.Account,
            ["target_id"] = target,
            ["ledger_id"] = result.Entry?.Id,
            ["balance"] = result.Balance.Total,
            ["repeated"] = repeated,
            ["first_audit_id"] = repeated ? result.AuditId : null,
        });
    }

    private static Dictionary<string, object?> Values(PremiumBalance balance) => new()
    {
        ["premium_balance"] = balance.Total,
        ["paid"] = balance.Paid,
        ["earned"] = balance.Earned,
    };
}
