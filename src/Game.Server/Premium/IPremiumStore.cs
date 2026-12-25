using Game.Server.Admin;
using Game.Shared.Premium;
using Game.Shared.Vocabulary;

namespace Game.Server.Premium;

/// <summary>
/// One row of an account's premium ledger (T-1053, ADR-008 R13), as stored: never changed or deleted. <see cref="Paid"/> + <see cref="Earned"/> + <see cref="Unrecovered"/> is
/// <see cref="Amount"/>; <see cref="Unrecovered"/> is only ever on a revoke (a refund of currency already spent, flagged for staff, R17).
/// </summary>
/// <param name="Id">The row's number: the order rows were written in.</param>
/// <param name="Account">The account.</param>
/// <param name="World">The world it applies in (a spend's), or null for the account-wide currency (grants and revokes).</param>
/// <param name="Kind">A "Premium ledger kinds" term.</param>
/// <param name="Reason">A "Premium ledger reasons" term.</param>
/// <param name="RefId">The order, callback, request or season id that makes the change unique (per reason; per account for a purchase).</param>
/// <param name="Amount">What was asked for: 1 or more.</param>
/// <param name="Paid">The paid part moved.</param>
/// <param name="Earned">The earned part moved.</param>
/// <param name="Unrecovered">What a revoke could not take (already spent).</param>
/// <param name="BalanceAfter">The account's whole balance after the row.</param>
/// <param name="EntryId">The premium catalogue entry a spend bought; null otherwise.</param>
/// <param name="StaffId">The staff member, for a staff grant or revoke.</param>
/// <param name="AuditId">The audit row written with it (staff).</param>
/// <param name="At">When (UTC).</param>
public sealed record PremiumLedgerEntry(long Id, Guid Account, string? World, string Kind, string Reason, string RefId, long Amount, long Paid, long Earned, long Unrecovered,
    long BalanceAfter, string? EntryId, string? StaffId, long? AuditId, DateTime At);

/// <summary>
/// A change to ask for (T-1053): whose, why (a "Premium ledger reasons" term), the id that makes it unique, how much and when. A spend names the world it is delivered in and the catalogue
/// entry; a staff change brings the audit row to write with it (<see cref="Audit"/>, from the balance before and after).
/// </summary>
public sealed record PremiumChange(Guid Account, string Reason, string RefId, long Amount, DateTime At)
{
    /// <summary>The longest order, callback or request id.</summary>
    public const int MaxRefIdLength = 128;

    /// <summary>The world a spend is delivered in (ADR-008 R9); null for account-wide grants and revokes.</summary>
    public string? World { get; init; }

    /// <summary>The premium catalogue entry a spend buys.</summary>
    public string? EntryId { get; init; }

    /// <summary>A staff change's audit row, written in the same transaction (ARCHITECTURE §12.3); null for a change staff did not make.</summary>
    public Func<PremiumBalance, PremiumBalance, AuditDraft>? Audit { get; init; }
}

/// <summary>What came of a change: a "Premium outcomes" term, a "Premium refusals" term when refused, the ledger row (the first one when repeated), the balance now and the audit row.</summary>
public sealed record PremiumResult(string Outcome, string? Refusal, PremiumLedgerEntry? Entry, PremiumBalance Balance, long? AuditId = null)
{
    /// <summary>Refused: nothing changed.</summary>
    public static PremiumResult Refused(string refusal, PremiumBalance balance) => new(PremiumOutcomes.Refused, refusal, null, balance);
}

/// <summary>
/// Where a spend delivers what it bought, inside the spend's transaction (hard rule 10, ADR-008 R13): on PostgreSQL <see cref="Database"/> is the transaction's context (add rows, they are
/// saved with the spend); in memory it is null. Answer null when delivered, or a refusal term (nothing is spent then); a throw rolls the spend back too. A delivery must not call the
/// premium store or wallet (the account's balance is held for it: the memory store's gate, the database's row lock).
/// </summary>
public sealed record PremiumDeliveryScope(Guid Account, string? World, string? EntryId, Persistence.GameDb? Database);

/// <summary>Delivers a spend's purchase in its transaction: null when delivered, else why not (the spend is rolled back).</summary>
public delegate Task<string?> PremiumDelivery(PremiumDeliveryScope scope, CancellationToken cancellation);

/// <summary>
/// The premium currency's store (T-1053, ADR-008 R9-R14, R17): a balance per account and its append-only ledger. Every change is one transaction that locks the account's balance, checks
/// that its reason and id were not used before (a repeat answers the first row and changes nothing; the same id for another account or amount is <c>id_conflict</c>), changes the balance
/// by the rules of <see cref="PremiumBalance"/> (never below zero), writes the row, and for a spend delivers what it bought, all or nothing. Implemented in memory
/// (<see cref="MemoryPremiumStore"/>) and on PostgreSQL (<c>PostgresPremiumStore</c>). Throws <see cref="Accounts.StoreUnavailableException"/> when the database does not answer.
/// </summary>
public interface IPremiumStore
{
    /// <summary>The account's balance (zero when it never had any).</summary>
    Task<PremiumBalance> BalanceAsync(Guid account, CancellationToken cancellation);

    /// <summary>The account's ledger rows, newest first: up to <paramref name="limit"/> rows older than <paramref name="beforeId"/> (all when null).</summary>
    Task<IReadOnlyList<PremiumLedgerEntry>> LedgerAsync(Guid account, long? beforeId, int limit, CancellationToken cancellation);

    /// <summary>A grant (a <see cref="PremiumReasons.Grants"/> reason): paid for <c>store_order</c>, earned otherwise. Refused: <c>invalid_amount</c>, <c>invalid_id</c>, <c>id_conflict</c>, <c>balance_full</c>.</summary>
    Task<PremiumResult> GrantAsync(PremiumChange change, CancellationToken cancellation);

    /// <summary>
    /// A spend (<c>purchase</c>, id unique per account) and the delivery of what it bought, in one transaction. Refused: <c>invalid_amount</c>, <c>invalid_id</c>, <c>id_conflict</c>,
    /// <c>not_enough</c>, <c>not_delivered</c> (or the delivery's own term).
    /// </summary>
    Task<PremiumResult> SpendAsync(PremiumChange change, PremiumDelivery delivery, CancellationToken cancellation);

    /// <summary>A staff revoke (<c>staff_revoke</c>): refused <c>not_enough</c> when the balance is less (staff see the balance; refunds go through <see cref="RefundAsync"/>).</summary>
    Task<PremiumResult> RevokeAsync(PremiumChange change, CancellationToken cancellation);

    /// <summary>
    /// A store order refunded or charged back (ADR-008 R17): revokes what the order granted, from its account, down to zero; what was already spent is the row's
    /// <see cref="PremiumLedgerEntry.Unrecovered"/>. A second notice of the order is <c>repeated</c>. Refused: <c>invalid_id</c>, <c>unknown_order</c>.
    /// </summary>
    Task<PremiumResult> RefundAsync(string orderId, DateTime at, CancellationToken cancellation);
}

/// <summary>The checks and repeat rules both stores share (T-1053), so memory and PostgreSQL answer alike.</summary>
public static class PremiumLedgerRules
{
    /// <summary>Why <paramref name="change"/> cannot be a change of <paramref name="kind"/> at all (before anything is read), or null.</summary>
    public static string? Check(PremiumChange change, string kind)
    {
        if (PremiumReasons.KindOf(change.Reason) != kind || !ValidId(change.RefId)) return PremiumRefusals.InvalidId;
        return PremiumBalance.IsValidAmount(change.Amount) ? null : PremiumRefusals.InvalidAmount;
    }

    /// <summary>True for an order, callback or request id: 1 to <see cref="PremiumChange.MaxRefIdLength"/> characters, no control characters, not only spaces.</summary>
    public static bool ValidId(string? id) =>
        !string.IsNullOrWhiteSpace(id) && id.Length <= PremiumChange.MaxRefIdLength && !id.Any(char.IsControl);

    /// <summary>
    /// The answer to a change whose reason and id were used before by <paramref name="first"/>: the first row (<c>repeated</c>) when it is the same account and amount, else
    /// <c>id_conflict</c>. Nothing changes either way.
    /// </summary>
    public static PremiumResult Repeat(PremiumLedgerEntry first, Guid account, long amount, PremiumBalance balance) =>
        first.Account == account && first.Amount == amount
            ? new PremiumResult(PremiumOutcomes.Repeated, null, first, balance, first.AuditId)
            : PremiumResult.Refused(PremiumRefusals.IdConflict, balance);
}
