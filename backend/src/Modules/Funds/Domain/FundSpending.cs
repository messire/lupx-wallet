using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Domain;

/// <summary>
/// Spending towards the fund's target (ADR-0010 §4, B13; the former debt repayment): a link between
/// the fund and the regular expense operation that paid it. Child entity of <see cref="Fund"/>.
/// The amount and date are as recorded; whether the spending counts is decided from the operation
/// facts on read (a soft-deleted operation stops counting, a restored one counts again).
/// </summary>
public sealed class FundSpending
{
    public Guid Id { get; private set; }
    public FundId FundId { get; private set; }
    public OperationId OperationId { get; private set; }
    public WalletId WalletId { get; private set; }
    public decimal Amount { get; private set; }
    public DateOnly SpendingDate { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private FundSpending()
    {
        // EF Core only.
    }

    internal static FundSpending Create(
        FundId fundId, OperationId operationId, WalletId walletId, decimal amount, DateOnly spendingDate, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        FundId = fundId,
        OperationId = operationId,
        WalletId = walletId,
        Amount = amount,
        SpendingDate = spendingDate,
        CreatedAt = now,
    };
}
