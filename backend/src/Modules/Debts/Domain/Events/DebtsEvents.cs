using LupexWallet.SharedKernel;

namespace LupexWallet.Debts.Domain;

// Domain events of the Debts module (ADR-0010 §3, §8): creditors and loans. Audit subscribes to all of them.
// Debts (Debt aggregate) were merged into funds on 2026-12-02 (ADR-0010 B13): their events are gone.
// Repaid/overdue states are derived from operation facts on read, so they have no events.

public sealed record CreditorCreated(CreditorId CreditorId) : DomainEvent;

public sealed record CreditorRenamed(CreditorId CreditorId) : DomainEvent;

public sealed record CreditorDeactivated(CreditorId CreditorId) : DomainEvent;

public sealed record CreditorDeleted(CreditorId CreditorId) : DomainEvent;

/// <summary>ADR-0026 §2: the loan is created with its schedule (carried for the audit).</summary>
public sealed record LoanCreated(LoanId LoanId) : DomainEvent
{
    public IReadOnlyList<LoanScheduleEntry> Schedule { get; init; } = [];
}

public sealed record LoanUpdated(LoanId LoanId) : DomainEvent;

public sealed record LoanCancelled(LoanId LoanId) : DomainEvent;

public sealed record LoanDeleted(LoanId LoanId) : DomainEvent;

/// <summary>The schedule was replaced (edited or generated); both versions are carried for the audit diff.</summary>
public sealed record LoanScheduleChanged(
    LoanId LoanId, IReadOnlyList<LoanScheduleEntry> PreviousSchedule, IReadOnlyList<LoanScheduleEntry> NewSchedule) : DomainEvent;

/// <summary>
/// A loan payment expense was recorded and linked; Funds releases reserves on it (ADR-0010 §4, B9). Amount is in the
/// loan currency (= the operation currency, К9). AccountShares — what the expense took from each account, in the
/// account currency (ADR-0012 §2); empty — the whole amount from the account of the migrated wallet (id = wallet id).
/// </summary>
public sealed record LoanPaymentRecorded(LoanId LoanId, WalletId WalletId, OperationId OperationId, Money Amount) : DomainEvent
{
    public DateOnly PaymentDate { get; init; }

    public IReadOnlyList<LoanPaymentAccountShare> AccountShares { get; init; } = [];
}

/// <summary>What a loan payment expense took from one account, in the account currency (positive).</summary>
public sealed record LoanPaymentAccountShare(AccountId AccountId, decimal Amount);
