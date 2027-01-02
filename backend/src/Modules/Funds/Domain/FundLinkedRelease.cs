using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Domain;

/// <summary>
/// Reserve released from one position of a fund by one spending of the fund or one linked loan payment (ADR-0010 §4,
/// B9; ADR-0013 §5; ADR-0032 §4). Child entity of <see cref="Fund"/>. <see cref="Amount"/> is what is released now, in the
/// currency of the position: it decreases when the expense is soft-deleted and the reserve comes back, and grows again when
/// the expense is restored (partially — within the account's free funds). <see cref="WalletId"/> and <see cref="AccountId"/>
/// are those of the position (denormalized; <see cref="AccountId"/> null for a general position). Identified by the fund,
/// the operation and the position (<see cref="AllocationId"/>; issue #157 — before it, by the account, migration
/// ReservePositions).
/// </summary>
public sealed class FundLinkedRelease
{
    public FundId FundId { get; private set; }
    public OperationId OperationId { get; private set; }
    public Guid AllocationId { get; private set; }
    public WalletId WalletId { get; private set; }
    public AccountId? AccountId { get; private set; }
    public decimal Amount { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private FundLinkedRelease()
    {
        // EF Core only.
    }

    internal static FundLinkedRelease Create(FundId fundId, OperationId operationId, FundAllocation position, DateTimeOffset now) => new()
    {
        FundId = fundId,
        OperationId = operationId,
        AllocationId = position.Id,
        WalletId = position.WalletId,
        AccountId = position.AccountId,
        Amount = 0m,
        CreatedAt = now,
        UpdatedAt = now,
    };

    internal void SetAmount(decimal amount, DateTimeOffset now)
    {
        Amount = amount;
        UpdatedAt = now;
    }
}
