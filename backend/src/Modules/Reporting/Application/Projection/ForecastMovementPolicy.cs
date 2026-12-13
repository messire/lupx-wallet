using LupexWallet.SharedKernel;

namespace LupexWallet.Reporting.Application;

/// <summary>
/// The overdue rule of the projection (ADR-0020 §2, ADR-0017 §5): only the remaining (unexecuted) part of a planned item is
/// forecast; an item whose date is before asOf is carried to asOf exactly once. Applied to the result of the owners'
/// schedule rules (Planning, Debts), which give the remaining amount.
/// </summary>
public static class OverduePolicy
{
    /// <summary>Something is still expected and the date is before asOf.</summary>
    public static bool IsOverdue(DateOnly date, decimal remaining, DateOnly asOf) => remaining > 0m && date < asOf;

    /// <summary>The forecast date: max(date, asOf).</summary>
    public static DateOnly Carry(DateOnly date, DateOnly asOf) => date < asOf ? asOf : date;

    /// <summary>The forecast date of the remaining part, or null when nothing remains (fully executed, skipped, cancelled).</summary>
    public static DateOnly? ProjectionDate(DateOnly date, decimal remaining, DateOnly asOf) =>
        remaining > 0m ? Carry(date, asOf) : null;
}

/// <summary>
/// A normalized forecast movement (ADR-0020 §2): identity, class, original and forecast date, the remaining amount in its
/// currency (unsigned) and the wallet it is bound to (null — walletless plan or loan payment).
/// </summary>
public sealed record ProjectedMovement(
    MovementIdentity Identity,
    MovementClass Class,
    DateOnly OriginalDate,
    DateOnly ProjectionDate,
    bool IsOverdue,
    decimal Amount,
    CurrencyId CurrencyId,
    WalletId? WalletId)
{
    /// <summary>Signed amount in the source currency: income +, expense −, reservation 0 for cash.</summary>
    public decimal SignedAmount => MovementClassifier.CashSign(Class) * Amount;
}

/// <summary>Builds and deduplicates <see cref="ProjectedMovement"/>s from the owners' planned items.</summary>
public static class ForecastMovementPolicy
{
    /// <summary>
    /// An occurrence of a planned transaction; null when nothing remains. <paramref name="remaining"/> is Planning's
    /// still expected amount (planned − executed − cancelled + overpaid), so an executed part is never forecast again.
    /// </summary>
    public static ProjectedMovement? FromOccurrence(
        PlannedTransactionId planId,
        DateOnly occurrenceDate,
        DateOnly effectiveDate,
        PlanDirection direction,
        decimal remaining,
        CurrencyId currencyId,
        WalletId? walletId,
        DateOnly asOf,
        bool? ownerOverdue = null) =>
        OverduePolicy.ProjectionDate(effectiveDate, remaining, asOf) is { } date
            ? new ProjectedMovement(
                MovementIdentity.Occurrence(planId, occurrenceDate),
                MovementClassifier.Of(direction),
                effectiveDate,
                date,
                ownerOverdue ?? OverduePolicy.IsOverdue(effectiveDate, remaining, asOf),
                remaining,
                currencyId,
                walletId)
            : null;

    /// <summary>
    /// An unpaid loan schedule item (always an expense, no wallet); null when nothing remains. <paramref name="identity"/> is
    /// <see cref="MovementIdentity.LoanItem"/> (or <see cref="MovementIdentity.LoanDue"/> for a port without positions).
    /// </summary>
    public static ProjectedMovement? FromLoanItem(
        MovementIdentity identity, DateOnly dueDate, decimal remaining, CurrencyId currencyId, DateOnly asOf, bool? ownerOverdue = null) =>
        OverduePolicy.ProjectionDate(dueDate, remaining, asOf) is { } date
            ? new ProjectedMovement(
                identity,
                MovementClass.Expense,
                dueDate,
                date,
                ownerOverdue ?? OverduePolicy.IsOverdue(dueDate, remaining, asOf),
                remaining,
                currencyId,
                null)
            : null;

    /// <summary>Movements with distinct identities (the first one wins): the same occurrence is never forecast twice.</summary>
    public static IReadOnlyList<ProjectedMovement> Distinct(IEnumerable<ProjectedMovement?> movements) =>
        movements.OfType<ProjectedMovement>().DistinctBy(m => m.Identity).ToList();
}
