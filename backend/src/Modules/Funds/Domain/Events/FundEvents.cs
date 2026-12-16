using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Domain;

/// <summary>Domain events of the Fund aggregate (ADR-0010 §4, §8).</summary>
public sealed record FundCreated(FundId FundId) : DomainEvent;

public sealed record FundUpdated(FundId FundId) : DomainEvent
{
    /// <summary>
    /// #115 (ADR-0023 «Последствия», ADR-0024 §5): a field of the fund's planning changed — strategy, contribution amount, target,
    /// deadline, day, contribution account (wallet + currency) or start. An explicit change of the planned intent of its
    /// contributions (a rename alone is not); the revision of the schedule key cannot tell it (it grows only on a strategy,
    /// account, day or start change).
    /// </summary>
    public bool PlanningChanged { get; init; }
}

public sealed record FundClosed(FundId FundId) : DomainEvent;

public sealed record FundDeleted(FundId FundId) : DomainEvent;

/// <summary>
/// An allocation was created or increased. Stage 2 (ADR-0012 М3): the allocation is per account, amounts are in the
/// account currency (<see cref="CurrencyId"/>); <see cref="WalletId"/> is the account's wallet.
/// </summary>
public sealed record FundReserved(
    FundId FundId,
    WalletId WalletId,
    AccountId AccountId,
    CurrencyId CurrencyId,
    decimal Amount,
    decimal OldAllocation,
    decimal NewAllocation) : DomainEvent
{
    public FundReserveReason Reason { get; init; } = FundReserveReason.Manual;

    /// <summary>The deleted spending/payment operation whose released reserve came back; null for a manual reserve.</summary>
    public OperationId? OperationId { get; init; }

    /// <summary>R3: the execution record of the schedule occurrence the reserve executes (reason Contribution).</summary>
    public Guid? ContributionExecutionId { get; init; }
}

/// <summary>
/// A spending expense was recorded and linked to the fund (ADR-0010 §4; the former DebtRepaymentRecorded).
/// Amount is in the operation currency (ADR-0012 М8); AccountId — account C of the operation; ManualRate — units of
/// the fund currency per one unit of the operation currency, null for the current rate.
/// </summary>
public sealed record FundSpendingRecorded(FundId FundId, WalletId WalletId, OperationId OperationId, Money Amount) : DomainEvent
{
    public DateOnly SpendingDate { get; init; }

    public AccountId? AccountId { get; init; }

    public decimal? ManualRate { get; init; }
}

/// <summary>
/// An allocation was decreased: by the user, by closing the fund, by a spending of the fund or a linked loan payment.
/// Amounts are in the account currency (<see cref="CurrencyId"/>).
/// </summary>
public sealed record FundReleased(
    FundId FundId,
    WalletId WalletId,
    AccountId AccountId,
    CurrencyId CurrencyId,
    decimal Amount,
    decimal OldAllocation,
    decimal NewAllocation,
    FundReleaseReason Reason) : DomainEvent
{
    /// <summary>The spending/payment operation that released the reserve (reason LinkedPayment); otherwise null.</summary>
    public OperationId? OperationId { get; init; }
}

/// <summary>A reserve plan was added to the fund (ADR-0017 §14); <see cref="Values"/> — its fields, for the audit.</summary>
public sealed record FundReservePlanCreated(FundId FundId, FundReservePlanId ReservePlanId, FundReservePlanValues Values) : DomainEvent;

/// <summary>A reserve plan was replaced in full (ADR-0017 §14): old and new fields, for the audit of the changed ones.</summary>
public sealed record FundReservePlanUpdated(
    FundId FundId, FundReservePlanId ReservePlanId, FundReservePlanValues OldValues, FundReservePlanValues NewValues) : DomainEvent;

/// <summary>A reserve plan was deleted physically (ADR-0017 §14); <see cref="OldValues"/> — its last fields, for the audit.</summary>
public sealed record FundReservePlanDeleted(FundId FundId, FundReservePlanId ReservePlanId, FundReservePlanValues OldValues) : DomainEvent;

/// <summary>
/// An execution record of a schedule occurrence changed (R3, ADR-0020 §4): executed, reconciled, remainder cancelled or
/// restored. Amounts are in the account currency; <see cref="PlannedAmount"/> is null for a Surplus occurrence.
/// </summary>
public sealed record FundContributionChanged(
    FundId FundId,
    FundContributionExecutionId ExecutionId,
    FundContributionKey Key,
    FundContributionChange Change,
    decimal OldExecutedAmount,
    decimal NewExecutedAmount,
    decimal? PlannedAmount) : DomainEvent;
