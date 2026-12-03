using LupexWallet.ExchangeRates.Application;
using LupexWallet.Funds.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Reporting.Application;

/// <summary>One account's free funds (ADR-0010 §7, #12; ADR-0012 М3), in the account currency.</summary>
public sealed record AccountFreeFundsDto(
    Guid AccountId, Guid CurrencyId, bool IsArchived,
    decimal Balance, decimal Reserved, decimal Free, decimal Deficit);

/// <summary>
/// One wallet's free funds (ADR-0010 §7, #12): sums in the wallet display currency by the latest known
/// rates (ADR-0012 §4; accounts without a rate are left out and listed in <see cref="ExcludedAccountIds"/>),
/// per account — <see cref="Accounts"/> in the account currency. <see cref="CurrencyId"/> is deprecated
/// and equals <see cref="DisplayCurrencyId"/>.
/// </summary>
public sealed record WalletFreeFundsDto(
    Guid WalletId, Guid CurrencyId, Guid DisplayCurrencyId, bool IncludeInTotal, bool IsPrimary,
    decimal Balance, decimal Reserved, decimal Free, decimal Deficit,
    IReadOnlyList<AccountFreeFundsDto> Accounts,
    IReadOnlyList<Guid> ExcludedAccountIds);

/// <summary>
/// Free funds report (ADR-0010 §7, #12): per wallet (with accounts) and a summary over the accounts
/// of the "include in total" wallets in the primary currency (display currency of the primary wallet)
/// by the latest known rates. An account without a rate is left out of the summary with a reason
/// (<see cref="ExcludedAccounts"/>); a wallet none of whose accounts entered it — also in
/// <see cref="ExcludedWallets"/> (same rule as the total amount, ADR-0004 §9).
/// </summary>
public sealed record FreeFundsDto(
    Guid CurrencyId,
    decimal ActualAmount,
    decimal ReservedAmount,
    decimal FreeAmount,
    decimal DeficitAmount,
    DateOnly RatesAsOfDate,
    string RateSource,
    IReadOnlyList<AppliedRateDto> Rates,
    IReadOnlyList<ExcludedWalletDto> ExcludedWallets,
    IReadOnlyList<ExcludedAccountDto> ExcludedAccounts,
    IReadOnlyList<WalletFreeFundsDto> Wallets);

/// <summary>GET /reporting/free-funds. Null — no primary wallet yet (404, like the total amount).</summary>
public sealed record GetFreeFundsQuery : IRequest<FreeFundsDto?>, IQuery<FreeFundsDto?>;

public sealed class GetFreeFundsQueryHandler(
    IWalletTotalsSource walletTotalsSource,
    IFundReservationsLookup fundReservationsLookup,
    IExchangeRateLookup exchangeRateLookup,
    ICurrencyLookup currencyLookup) : IRequestHandler<GetFreeFundsQuery, FreeFundsDto?>
{
    public async Task<FreeFundsDto?> Handle(GetFreeFundsQuery request, CancellationToken cancellationToken)
    {
        var wallets = await walletTotalsSource.GetAllWithAccountsAsync(cancellationToken);
        var primary = wallets.FirstOrDefault(w => w.IsPrimary);
        if (primary is null)
        {
            return null;
        }

        var reservedByAccount = (await fundReservationsLookup.GetReservedByAccountAsync(cancellationToken))
            .GroupBy(r => r.AccountId)
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Reserved));

        // The summary converter (primary currency) reports only the rates the summary applied; wallet
        // display currencies get their own converters (one rate lookup per currency pair and converter).
        var summaryConverter = new LatestRateConverter(exchangeRateLookup, currencyLookup, primary.DisplayCurrencyId);
        var displayConverters = new Dictionary<CurrencyId, LatestRateConverter>();

        var summary = new FreeFundsCalculator.Summary();
        var exclusions = new AccountExclusions();
        var rows = new List<WalletFreeFundsDto>();
        foreach (var wallet in wallets)
        {
            if (!displayConverters.TryGetValue(wallet.DisplayCurrencyId, out var displayConverter))
            {
                displayConverter = new LatestRateConverter(exchangeRateLookup, currencyLookup, wallet.DisplayCurrencyId);
                displayConverters[wallet.DisplayCurrencyId] = displayConverter;
            }

            var walletSums = new FreeFundsCalculator.Summary();
            var accounts = new List<AccountFreeFundsDto>();
            var excludedAccountIds = new List<Guid>();

            // Archived accounts are listed and counted (К8): their balance and reserves are still real.
            foreach (var account in wallet.Accounts)
            {
                var row = FreeFundsCalculator.ForAccount(account, reservedByAccount.GetValueOrDefault(account.AccountId));
                accounts.Add(row);

                var displayRate = await displayConverter.RateAsync(account.CurrencyId, cancellationToken);
                if (displayRate is null)
                {
                    excludedAccountIds.Add(row.AccountId);
                }
                else
                {
                    walletSums.Add(row, displayRate.Value);
                }

                if (!wallet.IncludeInTotal)
                {
                    continue;
                }

                var rate = await summaryConverter.RateAsync(account.CurrencyId, cancellationToken);
                if (rate is null)
                {
                    exclusions.Add(wallet.WalletId, account, await summaryConverter.NoRateReasonAsync(account.CurrencyId, cancellationToken));
                    continue;
                }

                summary.Add(row, rate.Value);
            }

            rows.Add(new WalletFreeFundsDto(
                wallet.WalletId.Value, wallet.DisplayCurrencyId.Value, wallet.DisplayCurrencyId.Value,
                wallet.IncludeInTotal, wallet.IsPrimary,
                walletSums.Actual, walletSums.Reserved, walletSums.Free, walletSums.Deficit,
                accounts, excludedAccountIds));
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return new FreeFundsDto(
            primary.DisplayCurrencyId.Value,
            summary.Actual,
            summary.Reserved,
            summary.Free,
            summary.Deficit,
            summaryConverter.RatesAsOfDate(today),
            LatestRateConverter.Source,
            summaryConverter.AppliedRates,
            exclusions.FullyExcludedWallets(wallets.Where(w => w.IncludeInTotal)),
            exclusions.Accounts,
            rows.OrderByDescending(r => r.IsPrimary).ToList());
    }
}

/// <summary>Pure free-funds arithmetic (ADR-0010 §4 B7, §7), per account since stage 2 (ADR-0012 М3).</summary>
public static class FreeFundsCalculator
{
    public static AccountFreeFundsDto ForAccount(AccountTotalInfo account, decimal reserved) => new(
        account.AccountId.Value,
        account.CurrencyId.Value,
        account.IsArchived,
        account.CurrentBalance,
        reserved,
        ReservationCoverage.Free(account.CurrentBalance, reserved),
        ReservationCoverage.WalletDeficit(account.CurrentBalance, reserved));

    /// <summary>
    /// Converted sums; Free = Actual − Reserved exactly, so the headline total stays consistent.
    /// Deficit is the sum of account deficits: a surplus on one account does not cover a reserve on another
    /// (reserves are per account, ADR-0012 М3).
    /// </summary>
    public sealed class Summary
    {
        public decimal Actual { get; private set; }
        public decimal Reserved { get; private set; }
        public decimal Deficit { get; private set; }
        public decimal Free => Actual - Reserved;

        public void Add(AccountFreeFundsDto account, decimal rate)
        {
            Actual += account.Balance * rate;
            Reserved += account.Reserved * rate;
            Deficit += account.Deficit * rate;
        }
    }
}
