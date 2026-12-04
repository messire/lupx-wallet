using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Domain;

/// <summary>
/// Spending towards the fund's target (ADR-0010 §4, B13; the former debt repayment): a link between the fund and
/// the regular expense operation that paid it. Child entity of <see cref="Fund"/>, keyed by the operation (one operation
/// is a spending of at most one fund). Issue #46 (ADR-0014 §4, Р5): wallet, account, amount, currency and date are not
/// stored here — they are read from the transaction facts every time (the operation may have been edited), and whether
/// the spending counts is decided from them too (a soft-deleted operation stops counting, a restored one counts again).
/// Only what the user entered and the transaction does not know is kept: <see cref="ManualRate"/> — units of the fund
/// currency per one unit of <see cref="ManualRateCurrencyId"/>, the operation currency at linking. The manual rate
/// applies only while the operation stays in that currency; otherwise (and without a manual rate) the current rate is
/// used on read (ADR-0012 М8; open question 11, variant A).
/// </summary>
public sealed class FundSpending
{
    public FundId FundId { get; private set; }
    public OperationId OperationId { get; private set; }

    /// <summary>Units of the fund currency per one unit of <see cref="ManualRateCurrencyId"/>; null — the current rate.</summary>
    public decimal? ManualRate { get; private set; }

    /// <summary>The currency the manual rate is given for (the operation currency at linking); null without a manual rate.</summary>
    public CurrencyId? ManualRateCurrencyId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    private FundSpending()
    {
        // EF Core only.
    }

    internal static FundSpending Create(
        FundId fundId, OperationId operationId, decimal? manualRate, CurrencyId operationCurrencyId, DateTimeOffset now) => new()
    {
        FundId = fundId,
        OperationId = operationId,
        ManualRate = manualRate,
        ManualRateCurrencyId = manualRate is null ? null : operationCurrencyId,
        CreatedAt = now,
    };

    /// <summary>The manual rate, if it applies to an operation now in <paramref name="operationCurrencyId"/>.</summary>
    public decimal? ManualRateFor(CurrencyId operationCurrencyId) =>
        ManualRateCurrencyId == operationCurrencyId ? ManualRate : null;
}
