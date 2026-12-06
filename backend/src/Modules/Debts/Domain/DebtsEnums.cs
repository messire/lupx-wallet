namespace LupexWallet.Debts.Domain;

/// <summary>Status of a debt or a loan (ADR-0010 §3). Repaid is derived from counted payments, not stored.</summary>
public enum ObligationStatus
{
    Active,
    Repaid,
    Cancelled,
}

/// <summary>Computed status of a loan schedule item (ADR-0010 §3).</summary>
public enum LoanScheduleItemStatus
{
    /// <summary>Fully covered by counted payments.</summary>
    Paid,

    /// <summary>Partly covered, due date is today or later.</summary>
    Partial,

    /// <summary>Due date is before today and the item is not fully covered.</summary>
    Overdue,

    /// <summary>Not covered at all, due date is today or later.</summary>
    Expected,
}

/// <summary>
/// Status of a schedule item limited by the amount to repay (ADR-0017 §6 п. 9) — for the financial plan only;
/// the loan page keeps <see cref="LoanScheduleItemStatus"/>.
/// </summary>
public enum LoanScheduleItemProjectedStatus
{
    /// <summary>The payable part is fully covered by counted payments.</summary>
    Paid,

    /// <summary>Partly covered, due date is <c>asOf</c> or later.</summary>
    Partial,

    /// <summary>Due date is before <c>asOf</c> and the payable part is not fully covered.</summary>
    Overdue,

    /// <summary>Not covered at all, due date is <c>asOf</c> or later.</summary>
    Expected,

    /// <summary>The whole item is above the amount to repay: nothing to pay.</summary>
    OverLimit,

    /// <summary>The loan is cancelled and the payable part is not fully covered: nothing is expected.</summary>
    Cancelled,
}
