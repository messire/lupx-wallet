using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Domain;

/// <summary>Domain events of the Fund aggregate (ADR-0010 §4, §8).</summary>
public sealed record FundCreated(FundId FundId) : DomainEvent;

public sealed record FundUpdated(FundId FundId) : DomainEvent;

public sealed record FundClosed(FundId FundId) : DomainEvent;

public sealed record FundDeleted(FundId FundId) : DomainEvent;

/// <summary>An allocation was created or increased. Amounts are in the fund currency.</summary>
public sealed record FundReserved(
    FundId FundId, WalletId WalletId, CurrencyId CurrencyId, decimal Amount, decimal OldAllocation, decimal NewAllocation) : DomainEvent
{
    public FundReserveReason Reason { get; init; } = FundReserveReason.Manual;

    /// <summary>The deleted spending/payment operation whose released reserve came back; null for a manual reserve.</summary>
    public OperationId? OperationId { get; init; }
}

/// <summary>
/// A spending expense was recorded and linked to the fund (ADR-0010 §4; the former DebtRepaymentRecorded).
/// Amount is in the fund currency.
/// </summary>
public sealed record FundSpendingRecorded(FundId FundId, WalletId WalletId, OperationId OperationId, Money Amount) : DomainEvent
{
    public DateOnly SpendingDate { get; init; }
}

/// <summary>An allocation was decreased: by the user, by closing the fund, by a spending of the fund or a linked loan payment.</summary>
public sealed record FundReleased(
    FundId FundId,
    WalletId WalletId,
    CurrencyId CurrencyId,
    decimal Amount,
    decimal OldAllocation,
    decimal NewAllocation,
    FundReleaseReason Reason) : DomainEvent
{
    /// <summary>The spending/payment operation that released the reserve (reason LinkedPayment); otherwise null.</summary>
    public OperationId? OperationId { get; init; }
}
