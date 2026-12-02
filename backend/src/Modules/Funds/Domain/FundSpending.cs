using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Domain;

/// <summary>
/// Spending towards the fund's target (ADR-0010 §4, B13; the former debt repayment): a link between the fund and
/// the regular expense operation that paid it. Child entity of <see cref="Fund"/>. The amount is in the operation
/// currency (<see cref="CurrencyId"/>, ADR-0012 М8 — not necessarily the fund currency); <see cref="AccountId"/> is
/// account C of the operation. <see cref="ManualRate"/> — units of the fund currency per one unit of the operation
/// currency given by the user; null — the current rate is applied on read (open question 11, variant A). Amount,
/// account and date are as recorded; whether the spending counts is decided from the operation facts on read
/// (a soft-deleted operation stops counting, a restored one counts again).
/// </summary>
public sealed class FundSpending
{
    public Guid Id { get; private set; }
    public FundId FundId { get; private set; }
    public OperationId OperationId { get; private set; }
    public WalletId WalletId { get; private set; }
    public AccountId AccountId { get; private set; }
    public decimal Amount { get; private set; }
    public CurrencyId CurrencyId { get; private set; }
    public decimal? ManualRate { get; private set; }
    public DateOnly SpendingDate { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private FundSpending()
    {
        // EF Core only.
    }

    internal static FundSpending Create(
        FundId fundId,
        OperationId operationId,
        WalletId walletId,
        AccountId accountId,
        Money amount,
        decimal? manualRate,
        DateOnly spendingDate,
        DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        FundId = fundId,
        OperationId = operationId,
        WalletId = walletId,
        AccountId = accountId,
        Amount = amount.Amount,
        CurrencyId = amount.CurrencyId,
        ManualRate = manualRate,
        SpendingDate = spendingDate,
        CreatedAt = now,
    };
}
