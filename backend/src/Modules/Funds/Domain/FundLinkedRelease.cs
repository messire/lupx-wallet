using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Domain;

/// <summary>
/// Reserve released from a fund on one account by one spending of the fund or one linked loan payment (ADR-0010 §4,
/// B9; ADR-0013 §5: on every account the operation touches). Child entity of <see cref="Fund"/>. <see cref="Amount"/>
/// is what is released now, in the account currency: it decreases when the expense is soft-deleted and the reserve
/// comes back, and grows again when the expense is restored (partially — within the account's free funds). <see cref="WalletId"/>
/// is the account's wallet (denormalized). Identified by the fund, the operation and the account (issue #46, Р8: no
/// surrogate id).
/// </summary>
public sealed class FundLinkedRelease
{
    public FundId FundId { get; private set; }
    public OperationId OperationId { get; private set; }
    public WalletId WalletId { get; private set; }
    public AccountId AccountId { get; private set; }
    public decimal Amount { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private FundLinkedRelease()
    {
        // EF Core only.
    }

    internal static FundLinkedRelease Create(
        FundId fundId, OperationId operationId, WalletId walletId, AccountId accountId, DateTimeOffset now) => new()
    {
        FundId = fundId,
        OperationId = operationId,
        WalletId = walletId,
        AccountId = accountId,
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
