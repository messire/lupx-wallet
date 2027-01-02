using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Domain;

/// <summary>Domain events of the Fund aggregate (ADR-0010 §4, §8).</summary>
public sealed record FundCreated(FundId FundId) : DomainEvent;

public sealed record FundUpdated(FundId FundId) : DomainEvent;

public sealed record FundClosed(FundId FundId) : DomainEvent;

public sealed record FundDeleted(FundId FundId) : DomainEvent;

/// <summary>
/// A reserve position was created or increased (ADR-0032 §2): amounts are in the currency of the position
/// (<see cref="CurrencyId"/>); <see cref="AccountId"/> — the account of an addressed position, null for a general one;
/// <see cref="AllocationId"/> — the stable id of the position (#157).
/// </summary>
public sealed record FundReserved(
    FundId FundId,
    WalletId WalletId,
    AccountId? AccountId,
    CurrencyId CurrencyId,
    decimal Amount,
    decimal OldAllocation,
    decimal NewAllocation) : DomainEvent
{
    public FundReserveReason Reason { get; init; } = FundReserveReason.Manual;

    /// <summary>The deleted spending/payment operation whose released reserve came back; null for a manual reserve.</summary>
    public OperationId? OperationId { get; init; }

    /// <summary>#157: the position that was changed.</summary>
    public Guid AllocationId { get; init; }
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
/// A reserve position was decreased: by the user, by closing the fund, by a spending of the fund or a linked loan payment.
/// Amounts are in the currency of the position (<see cref="CurrencyId"/>); <see cref="AccountId"/> null for a general position.
/// </summary>
public sealed record FundReleased(
    FundId FundId,
    WalletId WalletId,
    AccountId? AccountId,
    CurrencyId CurrencyId,
    decimal Amount,
    decimal OldAllocation,
    decimal NewAllocation,
    FundReleaseReason Reason) : DomainEvent
{
    /// <summary>The spending/payment operation that released the reserve (reason LinkedPayment); otherwise null.</summary>
    public OperationId? OperationId { get; init; }

    /// <summary>#157: the position that was changed.</summary>
    public Guid AllocationId { get; init; }
}
