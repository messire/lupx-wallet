using LupexWallet.ExchangeRates.Application;
using LupexWallet.Funds.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;

namespace LupexWallet.UnitTests.Funds;

/// <summary>Fakes of the ports the Funds application layer reads: accounts, balances and current rates.</summary>
internal static class FundsTestDoubles
{
    public static readonly DateOnly RatesDate = new(2026, 11, 30);

    /// <summary>One single-account wallet per entry (account id = wallet id, a migrated wallet), all in <paramref name="currency"/>.</summary>
    public static IWalletTotalsSource Wallets(CurrencyId currency, params (WalletId Id, decimal Balance)[] wallets) =>
        WalletsWithAccounts(wallets
            .Select(w => (w.Id, currency, new[] { new AccountTotalInfo(w.Id.Account(), currency, w.Balance, false) }))
            .ToArray());

    public static IWalletTotalsSource WalletsWithAccounts(
        params (WalletId Id, CurrencyId DisplayCurrency, AccountTotalInfo[] Accounts)[] wallets)
    {
        var source = Substitute.For<IWalletTotalsSource>();
        source.GetAllWithAccountsAsync(Arg.Any<CancellationToken>()).Returns(
            wallets.Select(w => new WalletAccountsTotalInfo(w.Id, w.DisplayCurrency, true, false, false, w.Accounts)).ToList());
        return source;
    }

    /// <summary>Latest rates as of <see cref="RatesDate"/>: amount_to = amount_from × rate; the reverse pair is derived.</summary>
    public static IExchangeRateLookup Rates(params (CurrencyId From, CurrencyId To, decimal Rate)[] rates)
    {
        var lookup = Substitute.For<IExchangeRateLookup>();
        lookup.GetLatestRateWithDateAsync(Arg.Any<CurrencyId>(), Arg.Any<CurrencyId>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                var from = ci.ArgAt<CurrencyId>(0);
                var to = ci.ArgAt<CurrencyId>(1);
                if (from == to)
                {
                    return ((decimal, DateOnly)?)(1m, RatesDate);
                }

                foreach (var rate in rates)
                {
                    if (rate.From == from && rate.To == to)
                    {
                        return (rate.Rate, RatesDate);
                    }

                    if (rate.From == to && rate.To == from)
                    {
                        return (1m / rate.Rate, RatesDate);
                    }
                }

                return null;
            });
        return lookup;
    }

    public static IExchangeRateLookup NoRates() => Rates();

    public static AccountBalanceInfo AccountInfo(
        AccountId id, WalletId walletId, CurrencyId currency, decimal balance, bool archived = false, bool walletArchived = false) =>
        new(id, walletId, currency, new Money(0m, currency), new Money(balance, currency), new DateOnly(2026, 1, 1), archived, walletArchived);

    /// <summary>A balance gateway over the given accounts (by account and by wallet).</summary>
    public static IWalletBalanceGateway Gateway(params AccountBalanceInfo[] accounts)
    {
        var gateway = Substitute.For<IWalletBalanceGateway>();
        gateway.GetAccountsAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>()).Returns(ci =>
            (IReadOnlyList<AccountBalanceInfo>)accounts.Where(a => a.WalletId == ci.Arg<WalletId>()).ToList());
        gateway.GetAccountAsync(Arg.Any<AccountId>(), Arg.Any<CancellationToken>()).Returns(ci =>
            accounts.FirstOrDefault(a => a.Id == ci.Arg<AccountId>()));
        return gateway;
    }

    /// <summary>Reserves of all active funds per account, as the repository reports them.</summary>
    public static void ReturnsReserved(this IFundRepository repository, params AccountReservation[] reservations)
    {
        repository.GetReservedByAccountAsync(Arg.Any<CancellationToken>()).Returns(reservations);
        repository.GetReservedOnAccountsAsync(Arg.Any<IReadOnlyCollection<AccountId>>(), Arg.Any<CancellationToken>())
            .Returns(ci => (IReadOnlyDictionary<AccountId, decimal>)reservations
                .Where(r => ci.Arg<IReadOnlyCollection<AccountId>>().Contains(r.AccountId))
                .GroupBy(r => r.AccountId)
                .ToDictionary(g => g.Key, g => g.Sum(r => r.Reserved)));
        repository.GetReservedOnAccountAsync(Arg.Any<AccountId>(), Arg.Any<CancellationToken>())
            .Returns(ci => reservations.Where(r => r.AccountId == ci.Arg<AccountId>()).Sum(r => r.Reserved));
    }
}
