using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Read-only port published by Funds for Reporting (ADR-0017 §7, §8; ADR-0001 §2, way c: port owned by the data owner):
/// the active funds with their target, what is left to it, the loan link and the current allocations per account —
/// for the reserves block of the financial plan and the upper bound of the uncertain releases. Not for a modelled
/// release: the allocations are as stored now, never changed here.
/// </summary>
public interface IFundReservesSource
{
    /// <summary>
    /// Active funds, ordered by <see cref="FundReserveView.CreatedAt"/> (oldest first, the order of a linked release —
    /// ADR-0017 §7). Only non-zero allocations, in the account currency, ordered by their creation.
    /// </summary>
    Task<IReadOnlyList<FundReserveView>> ListActiveFundReservesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Which of <paramref name="operationIds"/> are spendings of a fund (any status — the link of a fact does not depend
    /// on the fund being closed), for FinancialPlanActualItem.fundId (ADR-0017 §5: a link explains a fact, never adds a
    /// second one). Exactly one query, whatever the input.
    /// </summary>
    Task<IReadOnlyList<FundSpendingLink>> ListSpendingLinksAsync(IReadOnlyCollection<OperationId> operationIds, CancellationToken cancellationToken);

    /// <summary>
    /// #126/#127 (Codex review of #133): the date from which the reserve journal of each of <paramref name="fundIds"/> is complete,
    /// whatever the fund status (closing a goal never changes the completeness of its historical actuals); null — complete from its
    /// start; an unknown id is absent. Exactly one query, whatever the input.
    /// </summary>
    Task<IReadOnlyDictionary<FundId, DateOnly?>> ListReserveJournalStartsAsync(IReadOnlyCollection<FundId> fundIds, CancellationToken cancellationToken);
}

/// <summary>An operation linked to a fund as its spending (one operation is a spending of at most one fund).</summary>
public sealed record FundSpendingLink(OperationId OperationId, FundId FundId)
{
    /// <summary>#126: the fund was a Debt when the spending was recorded (critic C2: never by the current type) — an actual debt return.</summary>
    public bool IsDebt { get; init; }
}

/// <param name="TargetAmount">Target in the fund currency.</param>
/// <param name="RemainingToTarget">
/// Target minus the counted spendings (fund currency, never below zero) — the same value as <c>remaining</c> of
/// GET /funds/{id}: spendings in other currencies at the current rate (or the manual one), a spending of a deleted
/// operation does not count.
/// </param>
/// <param name="MissingRateCurrencyIds">
/// Currencies of the counted spendings left out of <paramref name="RemainingToTarget"/> for want of a rate (ADR-0004
/// §9: never 1:1) — the consumer marks the value as partial.
/// </param>
public sealed record FundReserveView(
    FundId FundId,
    string Name,
    CurrencyId CurrencyId,
    decimal TargetAmount,
    decimal RemainingToTarget,
    Guid? LinkedLoanId,
    DateTimeOffset CreatedAt,
    IReadOnlyList<FundReserveAllocation> Allocations,
    IReadOnlyList<CurrencyId> MissingRateCurrencyIds)
{
    /// <summary>#125: Goal, Debt or Unclassified.</summary>
    public string Kind { get; init; } = "Unclassified";

    /// <summary>#126: an active Debt without a loan link — a member of the debt repayment queue.</summary>
    public bool InDebtQueue { get; init; }

    /// <summary>Order of the queue (higher first, then the fund id).</summary>
    public int Priority { get; init; }

    /// <summary>The return date of a debt / the target date of a goal (never a payment date).</summary>
    public DateOnly? TargetDate { get; init; }

    /// <summary>#126: the reserve journal of the fund is complete from this business date; null — from its start.</summary>
    public DateOnly? ReserveJournalFrom { get; init; }

    /// <summary>
    /// Contract #159/#160 (C0, ADR-0032 §2): all non-zero positions of the fund, addressed and general (AccountId null), nominal in
    /// the position currency. Filled by #160 (FundReserveViewBuilder); until then empty. <see cref="Allocations"/> (addressed only)
    /// stays until #160 moves its consumers to this list.
    /// </summary>
    public IReadOnlyList<FundReservePosition> Positions { get; init; } = [];
}

/// <summary>A current allocation of the fund on one account (ADR-0012 М3): the amount is in the account currency.</summary>
public sealed record FundReserveAllocation(WalletId WalletId, AccountId AccountId, CurrencyId CurrencyId, decimal Amount);

/// <summary>
/// A non-zero reserve position of the fund (ADR-0032 §2; contract #159/#160, C0): AccountId null — the whole wallet; Amount — the
/// nominal in CurrencyId (the position currency).
/// </summary>
public sealed record FundReservePosition(Guid AllocationId, WalletId WalletId, AccountId? AccountId, CurrencyId CurrencyId, decimal Amount);
