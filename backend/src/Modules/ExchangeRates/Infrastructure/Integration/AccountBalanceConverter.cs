using LupexWallet.ExchangeRates.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.ExchangeRates.Infrastructure;

/// <summary>
/// Implementation of Wallets' consumer-owned port IAccountBalanceConverter (ADR-0001 §2 way d, ADR-0013 §4):
/// sum of account balances in the wallet display currency at the latest known rates, cross rates included
/// (ADR-0012 §5). An account without a rate is left out and listed. Reads the database only (ADR-0004 §8).
/// </summary>
public sealed class AccountBalanceConverter(IExchangeRateLookup lookup) : IAccountBalanceConverter
{
    public async Task<ConvertedAccountsTotal> ConvertLatestAsync(
        IReadOnlyList<AccountAmount> amounts, CurrencyId targetCurrencyId, CancellationToken cancellationToken)
    {
        var total = 0m;
        DateOnly? ratesAsOfDate = null;
        var excluded = new List<AccountId>();
        var ratesByCurrency = new Dictionary<CurrencyId, (decimal Rate, DateOnly Date)?>();

        foreach (var amount in amounts)
        {
            if (amount.CurrencyId == targetCurrencyId)
            {
                total += amount.Amount;
                continue;
            }

            if (!ratesByCurrency.TryGetValue(amount.CurrencyId, out var rate))
            {
                rate = await lookup.GetLatestRateWithDateAsync(amount.CurrencyId, targetCurrencyId, cancellationToken);
                ratesByCurrency[amount.CurrencyId] = rate;
            }

            if (rate is not { } applied)
            {
                excluded.Add(amount.AccountId);
                continue;
            }

            total += amount.Amount * applied.Rate;
            ratesAsOfDate = ratesAsOfDate is { } current && current < applied.Date ? current : applied.Date;
        }

        return new ConvertedAccountsTotal(total, ratesAsOfDate, excluded);
    }
}
