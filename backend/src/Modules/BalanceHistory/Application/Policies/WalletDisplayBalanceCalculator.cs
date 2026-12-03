using LupexWallet.ExchangeRates.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.BalanceHistory.Application;

/// <summary>
/// Wallet balance in its display currency (ADR-0012 М13, К5; ADR-0013 §4, §8) — computed on request, nothing is
/// stored. Σ over the wallet's accounts (archived included, К8) of the account balance × the rate to the display
/// currency (IExchangeRateLookup; a pair without a direct rate — a cross rate through the primary currency,
/// ADR-0013 §6):
/// - on past dates (<see cref="CalculateAsync"/>) — the account balance on D (<see cref="AccountBalanceOnDateCalculator"/>)
///   at the historical rate of D (the rate of D, otherwise the latest known on D); the rates of the whole range are
///   loaded once per currency (IExchangeRateLookup.GetHistoricalRatesAsync);
/// - now (<see cref="ConvertLatestAsync"/>) — current balances at the latest known rates (the same as
///   Wallet.currentBalance, ADR-0013 §4).
/// Rules for both: an account in the display currency needs no rate; an account before its accounting start
/// date contributes 0 and needs no rate (Q13, К4); an account without a rate is left out and listed in
/// ExcludedAccountIds; RatesAsOfDate — the earliest date of the rates applied, null when no conversion was needed.
/// </summary>
public sealed class WalletDisplayBalanceCalculator(
    AccountBalanceOnDateCalculator balanceCalculator,
    IExchangeRateLookup exchangeRateLookup)
{
    public async Task<IReadOnlyList<WalletDisplayBalancePointDto>> CalculateAsync(
        IReadOnlyList<AccountBalanceInfo> accounts,
        CurrencyId displayCurrencyId,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        if (from > to)
        {
            return [];
        }

        var balancesByAccount = new List<(AccountBalanceInfo Account, IReadOnlyDictionary<DateOnly, decimal> Balances)>(accounts.Count);
        foreach (var account in accounts)
        {
            balancesByAccount.Add((account, await balanceCalculator.GetRangeAsync(account, from, to, cancellationToken)));
        }

        // Rates of the whole range, once per currency (review W3 R3): a fixed number of queries per currency instead of
        // one rate resolution per day and account.
        var ratesByCurrency = new Dictionary<CurrencyId, IReadOnlyDictionary<DateOnly, (decimal Rate, DateOnly RatesAsOfDate)>>();
        foreach (var currencyId in accounts.Where(a => a.AccountingStartDate <= to).Select(a => a.CurrencyId).Where(c => c != displayCurrencyId).Distinct())
        {
            ratesByCurrency[currencyId] = await exchangeRateLookup.GetHistoricalRatesAsync(
                currencyId, displayCurrencyId, from, to, cancellationToken);
        }

        var points = new List<WalletDisplayBalancePointDto>(to.DayNumber - from.DayNumber + 1);
        for (var date = from; date <= to; date = date.AddDays(1))
        {
            var onDate = date;
            var amounts = balancesByAccount
                .Where(x => onDate >= x.Account.AccountingStartDate)
                .Select(x => new AccountAmount(x.Account.Id, x.Account.CurrencyId, x.Balances[onDate]))
                .ToList();

            var total = await ConvertAsync(
                amounts,
                displayCurrencyId,
                (currencyId, _) => Task.FromResult(
                    ratesByCurrency[currencyId].TryGetValue(onDate, out var rate) ? rate : ((decimal, DateOnly)?)null),
                cancellationToken);

            points.Add(new WalletDisplayBalancePointDto(date, total.Total, total.RatesAsOfDate, total.ExcludedAccountIds));
        }

        return points;
    }

    /// <summary>Current balances at the latest known rates (GET …/balance without date and accountId).</summary>
    public async Task<WalletDisplayBalancePointDto> ConvertLatestAsync(
        IReadOnlyList<AccountAmount> currentBalances,
        CurrencyId displayCurrencyId,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        var total = await ConvertAsync(
            currentBalances,
            displayCurrencyId,
            (currencyId, ct) => exchangeRateLookup.GetLatestRateWithDateAsync(currencyId, displayCurrencyId, ct),
            cancellationToken);

        return new WalletDisplayBalancePointDto(today, total.Total, total.RatesAsOfDate, total.ExcludedAccountIds);
    }

    private static async Task<(decimal Total, DateOnly? RatesAsOfDate, IReadOnlyList<Guid> ExcludedAccountIds)> ConvertAsync(
        IReadOnlyList<AccountAmount> amounts,
        CurrencyId displayCurrencyId,
        Func<CurrencyId, CancellationToken, Task<(decimal Rate, DateOnly RatesAsOfDate)?>> rateOf,
        CancellationToken cancellationToken)
    {
        var total = 0m;
        DateOnly? ratesAsOfDate = null;
        var excluded = new List<Guid>();

        foreach (var amount in amounts)
        {
            if (amount.CurrencyId == displayCurrencyId)
            {
                total += amount.Amount;
                continue;
            }

            if (await rateOf(amount.CurrencyId, cancellationToken) is not { } rate)
            {
                excluded.Add(amount.AccountId.Value);
                continue;
            }

            total += amount.Amount * rate.Rate;
            if (ratesAsOfDate is null || rate.RatesAsOfDate < ratesAsOfDate)
            {
                ratesAsOfDate = rate.RatesAsOfDate;
            }
        }

        return (total, ratesAsOfDate, excluded);
    }
}
