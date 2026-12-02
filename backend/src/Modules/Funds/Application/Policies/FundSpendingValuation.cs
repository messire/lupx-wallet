using LupexWallet.Debts.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Application;

/// <summary>
/// The value of a fund spending as it is now (ADR-0010 §4; ADR-0012 М8; open question 11, variant A): wallet, account,
/// amount, currency and date come from the operation facts (the operation may have been edited), the recorded values
/// only if the operation is gone. In the fund currency: as is for the fund currency, by the manual rate while the
/// operation stays in the currency it was recorded in, otherwise at the current rate (null without one).
/// </summary>
public sealed record FundSpendingValue(
    FundSpending Spending,
    WalletId WalletId,
    AccountId AccountId,
    decimal Amount,
    CurrencyId CurrencyId,
    decimal? ManualRate,
    decimal? ConvertedAmount,
    DateOnly SpendingDate,
    bool IsCounted)
{
    /// <summary>What the spending adds to `spent`, in the fund currency (0 if not counted or without a rate).</summary>
    public decimal CountedConverted => IsCounted ? ConvertedAmount ?? 0m : 0m;
}

public static class FundSpendingValuation
{
    public static async Task<FundSpendingValue> ValueAsync(
        Fund fund,
        FundSpending spending,
        PaymentFacts facts,
        CurrentRateConverter.ConversionScope scope,
        CancellationToken cancellationToken)
    {
        var fact = facts.Find(spending.OperationId);
        var amount = fact?.Amount ?? spending.Amount;
        var currencyId = fact?.CurrencyId ?? spending.CurrencyId;
        var isCounted = facts.IsLiveExpense(spending.OperationId);

        // A manual rate belongs to the currency the spending was recorded in (units of the fund currency per one unit of it).
        var manualRate = currencyId == spending.CurrencyId ? spending.ManualRate : null;
        decimal? converted = currencyId == fund.CurrencyId ? amount
            : manualRate is { } rate ? amount * rate
            : await scope.ConvertAsync(amount, currencyId, cancellationToken, countsInTotals: isCounted);

        return new FundSpendingValue(
            spending,
            fact?.WalletId ?? spending.WalletId,
            fact?.AccountId ?? spending.AccountId,
            amount,
            currencyId,
            spending.ManualRate,
            converted,
            fact?.OperationDate ?? spending.SpendingDate,
            isCounted);
    }

    /// <summary>Sum of the spendings that currently count, in the fund currency (ADR-0010 §4; ADR-0012 М8).</summary>
    public static async Task<decimal> CountedSpentAsync(
        Fund fund,
        PaymentFacts facts,
        CurrentRateConverter.ConversionScope scope,
        CancellationToken cancellationToken,
        OperationId? except = null)
    {
        var total = 0m;
        foreach (var spending in fund.Spendings.Where(s => s.OperationId != except))
        {
            total += (await ValueAsync(fund, spending, facts, scope, cancellationToken)).CountedConverted;
        }

        return total;
    }
}
