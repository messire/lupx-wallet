using LupexWallet.SharedKernel;

namespace LupexWallet.Reporting.Application;

/// <summary>Source of a movement of the projection (ADR-0020 §2).</summary>
public enum MovementSource
{
    /// <summary>A fact of the ledger: one operation, whatever the number of its postings and links.</summary>
    Operation,

    /// <summary>An occurrence of a planned transaction (key: occurrence date).</summary>
    PlannedOccurrence,

    /// <summary>An item of a loan schedule (key: position).</summary>
    LoanScheduleItem,

    /// <summary>An occurrence of a reserve plan of a fund (key: occurrence date).</summary>
    ReservePlanOccurrence,
}

/// <summary>
/// Identity of a movement (ADR-0020 §2): source + source ID + occurrence key. A fact is identified by its OperationId alone,
/// so it is counted exactly once regardless of the number of postings (spill, multi-currency) and of links to plans, loans
/// or funds; a planned item is identified by its source and occurrence, so the same occurrence is never forecast twice.
/// </summary>
public readonly record struct MovementIdentity(MovementSource Source, Guid SourceId, string OccurrenceKey)
{
    public static MovementIdentity Fact(OperationId operationId) => new(MovementSource.Operation, operationId.Value, string.Empty);

    public static MovementIdentity Occurrence(PlannedTransactionId planId, DateOnly occurrenceDate) =>
        new(MovementSource.PlannedOccurrence, planId.Value, $"{occurrenceDate:yyyy-MM-dd}");

    public static MovementIdentity LoanItem(LoanId loanId, int position) =>
        new(MovementSource.LoanScheduleItem, loanId.Value, position.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>
    /// A loan schedule item of a port that has no positions (IDebtObligationsLookup): due date and the ordinal of the item among
    /// the loan's unpaid items of that date.
    /// </summary>
    public static MovementIdentity LoanDue(Guid loanId, DateOnly dueDate, int ordinal) =>
        new(MovementSource.LoanScheduleItem, loanId, $"{dueDate:yyyy-MM-dd}#{ordinal}");

    public static MovementIdentity ReservePlan(Guid reservePlanId, DateOnly date) =>
        new(MovementSource.ReservePlanOccurrence, reservePlanId, $"{date:yyyy-MM-dd}");

    public override string ToString() => OccurrenceKey.Length == 0 ? $"{Source}:{SourceId}" : $"{Source}:{SourceId}:{OccurrenceKey}";
}

/// <summary>Economic meaning of a movement (ADR-0014 §4: by Kind only; ADR-0020 §2–§3).</summary>
public enum MovementClass
{
    Income,

    /// <summary>Spending: Kind = Expense, including actual loan payments and fund spendings.</summary>
    Expense,

    /// <summary>A transfer between accounts: neither income nor expense.</summary>
    Transfer,

    /// <summary>A stated-balance correction or a delta adjustment: neither income nor expense.</summary>
    Correction,

    /// <summary>A reservation (fund allocation, planned reserve): moves money from free to reserved, cash unchanged; not spending.</summary>
    Reservation,
}

/// <summary>The single classification rule of Reporting (ADR-0020 §2–§3).</summary>
public static class MovementClassifier
{
    public static MovementClass Of(PlanLedgerKind kind) => kind switch
    {
        PlanLedgerKind.Income => MovementClass.Income,
        PlanLedgerKind.Expense => MovementClass.Expense,
        PlanLedgerKind.Transfer => MovementClass.Transfer,
        PlanLedgerKind.DeltaAdjustment or PlanLedgerKind.StatedBalanceCorrection => MovementClass.Correction,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public static MovementClass Of(PlanDirection direction) =>
        direction == PlanDirection.Income ? MovementClass.Income : MovementClass.Expense;

    /// <summary>Only Kind = Expense is spending; transfers, corrections and reservations never are.</summary>
    public static bool IsSpending(MovementClass movementClass) => movementClass == MovementClass.Expense;

    /// <summary>Income or expense — the cash flow of the actual and forecast totals.</summary>
    public static bool IsIncomeOrExpense(MovementClass movementClass) =>
        movementClass is MovementClass.Income or MovementClass.Expense;

    /// <summary>Signed change of cash: income +, expense −; transfers/corrections are not flows, reservations keep cash.</summary>
    public static decimal CashSign(MovementClass movementClass) => movementClass switch
    {
        MovementClass.Income => 1m,
        MovementClass.Expense => -1m,
        _ => 0m,
    };
}
