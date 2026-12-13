using LupexWallet.Planning.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Reporting.Application;

/// <summary>Role of a planned occurrence in the forecast given its explicit link to a loan (ADR-0020 §2, ADR-0022 §3).</summary>
public enum LoanLinkRole
{
    /// <summary>No link, Rejected or Independent: the plan is a flow of its own, independent of any loan.</summary>
    Independent,

    /// <summary>Confirmed: the plan represents the loan schedule — only the loan flow counts, the plan is not forecast.</summary>
    RepresentsLoan,

    /// <summary>Pending: both flows stay; the metrics of the scope/period where both take part are partial.</summary>
    PossibleDuplicate,
}

/// <summary>An explicit Pending plan ↔ loan pair (a possible duplicate marked by the user).</summary>
public readonly record struct PendingLoanPair(PlannedTransactionId PlanId, LoanId LoanId, string LoanName);

/// <summary>
/// A forecast movement as the attribution sees it: a plan occurrence (<see cref="PlanId"/>) or a loan payment
/// (<see cref="LoanId"/>) at its projection date. A plan's own link is not a loan payment.
/// </summary>
public readonly record struct AttributedMovement(PlannedTransactionId? PlanId, LoanId? LoanId, DateOnly Date)
{
    public static AttributedMovement Plan(PlannedTransactionId planId, DateOnly date) => new(planId, null, date);

    public static AttributedMovement Loan(LoanId loanId, DateOnly date) => new(null, loanId, date);
}

/// <summary>
/// The single plan ↔ loan attribution of Reporting (ADR-0020 §2, ADR-0021/0022; release blocker #95): every forecast and list
/// of payments — the financial plan, the shared projection (main page, daily limit), the saved plan expansion and matrix, and
/// the legacy <c>cash-flow-forecast</c> / <c>upcoming-payments</c> — decides with these rules, never with its own filter:
/// <list type="bullet">
/// <item>Confirmed → the plan represents the loan schedule: its occurrences (executed, partially executed or remaining) are not a
/// flow, the loan payment is the only one (Loan 1000 + Confirmed plan 1000 → one payment of 1000).</item>
/// <item>Pending → both flows stay; a reason «Возможный дубль кредита «…»» marks the metrics of a range only when both the plan
/// and the loan have a forecast movement in that range and scope (<see cref="PossibleDuplicateReasons"/>).</item>
/// <item>Rejected, Independent, no link → independent flows, nothing partial. Links are never guessed.</item>
/// </list>
/// Pure, no I/O.
/// </summary>
public static class LoanLinkAttribution
{
    /// <summary>The partial reason of a possible duplicate (short UI label).</summary>
    public static string DuplicateReason(string loanName) => $"Возможный дубль кредита «{loanName}»";

    /// <summary>Role of a plan by its explicit link; a state without a loan (never stored) is independent.</summary>
    public static LoanLinkRole RoleOf(LoanId? loanId, PlanLoanLinkState? state) =>
        loanId is null
            ? LoanLinkRole.Independent
            : state switch
            {
                PlanLoanLinkState.Confirmed => LoanLinkRole.RepresentsLoan,
                PlanLoanLinkState.Pending => LoanLinkRole.PossibleDuplicate,
                _ => LoanLinkRole.Independent,
            };

    /// <summary>Role of a plan from the Planning ports (<see cref="PlanScheduleItem"/>, <see cref="ExpectedPlannedOccurrence"/>).</summary>
    public static LoanLinkRole RoleOf(LoanId? loanId, PlanScheduleLoanLinkState? state) => RoleOf(loanId, ToReporting(state));

    /// <summary>The link state of the Planning ports in Reporting terms (same members).</summary>
    public static PlanLoanLinkState? ToReporting(PlanScheduleLoanLinkState? state) => state is { } s ? (PlanLoanLinkState)(int)s : null;

    /// <summary>True when the plan is a forecast flow of its own (not Confirmed as the loan schedule).</summary>
    public static bool IsOwnFlow(LoanId? loanId, PlanLoanLinkState? state) => RoleOf(loanId, state) != LoanLinkRole.RepresentsLoan;

    /// <summary>
    /// Reasons of the Pending pairs taking part in [<paramref name="from"/>, <paramref name="to"/>]: both the plan and the loan have
    /// a forecast movement (of the same scope — the caller passes only the movements of its scope) dated there. Distinct, in the
    /// order of the pairs.
    /// </summary>
    public static IReadOnlyList<string> PossibleDuplicateReasons(
        IEnumerable<PendingLoanPair> pairs, IReadOnlyCollection<AttributedMovement> movements, DateOnly from, DateOnly to)
    {
        var reasons = new List<string>();
        foreach (var pair in pairs)
        {
            var plan = movements.Any(m => m.PlanId == pair.PlanId && m.Date >= from && m.Date <= to);
            var loan = movements.Any(m => m.LoanId == pair.LoanId && m.PlanId is null && m.Date >= from && m.Date <= to);
            if (plan && loan)
            {
                var reason = DuplicateReason(pair.LoanName);
                if (!reasons.Contains(reason))
                {
                    reasons.Add(reason);
                }
            }
        }

        return reasons;
    }
}

/// <summary>Completeness of a legacy report (cash-flow forecast, upcoming payments): status and the reasons of a partial value.</summary>
public sealed record ReportCoverageDto(PlanCoverageStatus Status, IReadOnlyList<string> Reasons)
{
    public static readonly ReportCoverageDto Complete = new(PlanCoverageStatus.Complete, []);

    public static ReportCoverageDto Of(IEnumerable<string> reasons)
    {
        var list = reasons.Distinct().ToList();
        return list.Count == 0 ? Complete : new ReportCoverageDto(PlanCoverageStatus.Partial, list);
    }
}
