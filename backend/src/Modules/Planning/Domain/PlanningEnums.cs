namespace LupexWallet.Planning.Domain;

/// <summary>
/// Direction of a planned transaction, taken from the behavior of its operation type (ADR-0010 §6).
/// Local mirror of the ReferenceData behavior codes Income/Expense; transfers are out of scope.
/// </summary>
public enum PlannedDirection
{
    Income,
    Expense,
}

/// <summary>How often a planned transaction repeats (ADR-0010 §6, RecurrenceRule).</summary>
public enum RecurrenceFrequency
{
    Daily,
    Weekly,
    Monthly,
    Yearly,
}

public enum PlannedTransactionStatus
{
    Active,
    Finished,
}

/// <summary>Computed state of one occurrence; never stored.</summary>
public enum PlannedOccurrenceStatus
{
    Expected,
    PartiallyExecuted,
    Executed,
    Skipped,
}

/// <summary>Computed status of a spending plan (ADR-0019 §8); never stored.</summary>
public enum SpendingPlanStatus
{
    Future,
    Active,
    Completed,
}

/// <summary>
/// State of an explicit link between a planned expense and a loan (ADR-0020 §2, R1b). Only the user sets it; a link is never
/// created or guessed by name, amount or date. No link and <see cref="Independent"/> — two independent flows.
/// </summary>
public enum LoanLinkState
{
    /// <summary>Possible duplicate marked by the user: both flows stay, the affected metric is partial in the scope/period where both take part.</summary>
    Pending,

    /// <summary>The plan represents the loan schedule: only the loan flow counts; a separate execution of the plan is blocked.</summary>
    Confirmed,

    /// <summary>Not a duplicate: two independent flows.</summary>
    Rejected,

    /// <summary>Independent of the loan: two independent flows.</summary>
    Independent,
}
