using LupexWallet.Debts.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Application;

/// <summary>
/// The value of a fund spending as it is now (ADR-0010 §4; ADR-0012 М8; open question 11, variant A): wallet, account,
/// amount, currency and date come from the transaction facts (the operation may have been edited; issue #46, Р5 — the
/// link keeps no copies). In the fund currency: as is for the fund currency, by the manual rate while the operation stays
/// in the currency the rate was given for, otherwise at the current rate (null without one).
/// </summary>
/// <param name="AccountId">Account C of the operation (its Main posting).</param>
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
    /// <summary>
    /// The spending valued from its transaction; null when the facts have no such transaction. That is unreachable for
    /// consistent data — transactions are never physically deleted (ADR-0002 §3) and the migration check V7 confirms every
    /// link has one — such a spending is not shown and does not count.
    /// </summary>
    public static async Task<FundSpendingValue?> ValueAsync(
        Fund fund,
        FundSpending spending,
        PaymentFacts facts,
        CurrentRateConverter.ConversionScope scope,
        CancellationToken cancellationToken)
    {
        if (facts.Find(spending.OperationId) is not { } fact)
        {
            return null;
        }

        var isCounted = facts.IsLiveExpense(spending.OperationId);
        var manualRate = spending.ManualRateFor(fact.CurrencyId);
        decimal? converted = fact.CurrencyId == fund.CurrencyId ? fact.Amount
            : manualRate is { } rate ? fact.Amount * rate
            : await scope.ConvertAsync(fact.Amount, fact.CurrencyId, cancellationToken, countsInTotals: isCounted);

        var primary = fact.PrimaryPosting;
        return new FundSpendingValue(
            spending,
            primary.WalletId,
            primary.AccountId,
            fact.Amount,
            fact.CurrencyId,
            spending.ManualRate,
            converted,
            fact.OperationDate,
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
            total += (await ValueAsync(fund, spending, facts, scope, cancellationToken))?.CountedConverted ?? 0m;
        }

        return total;
    }
}
