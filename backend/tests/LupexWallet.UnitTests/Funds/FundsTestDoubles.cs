using LupexWallet.ExchangeRates.Application;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;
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

    /// <summary>The coverage reader (ADR-0032 §3) over the fakes; currency codes unknown (2 digits).</summary>
    public static ReserveCoverageReader Coverage(IFundRepository repository, IWalletTotalsSource wallets, IExchangeRateLookup rates) =>
        new(repository, wallets, rates, Substitute.For<LupexWallet.ReferenceData.Application.ICurrencyLookup>(), TestBusinessDate.Utc);

    /// <summary>The positions of the given funds (their real ids) plus one addressed position of another fund per extra entry.</summary>
    public static void ReturnsPositions(this IFundRepository repository, IEnumerable<Fund> funds, params AccountReservation[] others)
    {
        var positions = funds
            .SelectMany(f => f.Allocations.Where(a => a.Amount != 0m)
                .Select(a => new ReservePosition(a.Id, f.Id, a.WalletId, a.AccountId, a.CurrencyId, a.Amount)))
            .Concat(others.Select(r => new ReservePosition(Guid.NewGuid(), FundId.New(), r.WalletId, r.AccountId, r.CurrencyId, r.Reserved)))
            .ToList();
        repository.ListActivePositionsAsync(Arg.Any<WalletId?>(), Arg.Any<CancellationToken>())
            .Returns(ci => (IReadOnlyList<ReservePosition>)positions
                .Where(p => ci.Arg<WalletId?>() is not { } id || p.WalletId == id)
                .ToList());
    }

    /// <summary>
    /// Reserves of all active funds per account, as the repository reports them: one addressed position per entry (in the
    /// given currency) — the positions query of the coverage (#158).
    /// </summary>
    public static void ReturnsReserved(this IFundRepository repository, params AccountReservation[] reservations)
    {
        var positions = reservations
            .Select(r => new ReservePosition(Guid.NewGuid(), FundId.New(), r.WalletId, r.AccountId, r.CurrencyId, r.Reserved))
            .ToList();
        repository.ListActivePositionsAsync(Arg.Any<WalletId?>(), Arg.Any<CancellationToken>())
            .Returns(ci => (IReadOnlyList<ReservePosition>)positions
                .Where(p => ci.Arg<WalletId?>() is not { } id || p.WalletId == id)
                .ToList());
    }

    /// <summary>
    /// Rates on a date (GetHistoricalRateAsync, as of <see cref="RatesDate"/>): amount_to = amount_from × rate; the reverse pair is
    /// derived. The latest rates are not set — a fact never uses them (#159).
    /// </summary>
    public static IExchangeRateLookup HistoricalRates(params (CurrencyId From, CurrencyId To, decimal Rate)[] rates)
    {
        var lookup = Substitute.For<IExchangeRateLookup>();
        lookup.GetHistoricalRateAsync(Arg.Any<CurrencyId>(), Arg.Any<CurrencyId>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                var from = ci.ArgAt<CurrencyId>(0);
                var to = ci.ArgAt<CurrencyId>(1);
                foreach (var rate in rates)
                {
                    if (rate.From == from && rate.To == to)
                    {
                        return ((decimal, DateOnly)?)(rate.Rate, RatesDate);
                    }

                    if (rate.From == to && rate.To == from)
                    {
                        return ((decimal, DateOnly)?)(1m / rate.Rate, RatesDate);
                    }
                }

                return null;
            });
        return lookup;
    }

    /// <summary>Currency codes for the ordering and the digits of a payment release (unknown ones — 2 digits).</summary>
    public static LupexWallet.ReferenceData.Application.ICurrencyLookup Codes(params (CurrencyId Id, string Code)[] codes)
    {
        var lookup = Substitute.For<LupexWallet.ReferenceData.Application.ICurrencyLookup>();
        lookup.GetAllAsync(Arg.Any<CancellationToken>()).Returns(
            codes.Select(c => new LupexWallet.ReferenceData.Application.CurrencyLookupResult(c.Id, c.Code)).ToList());
        return lookup;
    }

    /// <summary>The payment release service (#159) over fakes: no rates, no codes, every wallet active unless a gateway is given.</summary>
    public static PaymentReleaseService ReleaseService(
        IFundRepository? repository = null,
        IFundsUnitOfWork? unitOfWork = null,
        IExchangeRateLookup? rates = null,
        LupexWallet.ReferenceData.Application.ICurrencyLookup? codes = null,
        IWalletBalanceGateway? gateway = null) =>
        new(
            repository ?? Substitute.For<IFundRepository>(),
            unitOfWork ?? Substitute.For<IFundsUnitOfWork>(),
            rates ?? NoRates(),
            codes ?? Codes(),
            gateway ?? ActiveWallets());

    /// <summary>A payment of <paramref name="amount"/> from the wallet's (migrated) account in its currency, one Main posting.</summary>
    public static PaymentReleaseContext PaymentContext(
        OperationId operationId, WalletId walletId, CurrencyId currencyId, decimal amount, DateOnly? date = null) =>
        new(operationId, walletId, currencyId, date ?? new DateOnly(2026, 1, 1),
            [new LupexWallet.Operations.Application.PostingFact(walletId.Account(), walletId, currencyId, -amount, PostingRole.Main)]);

    /// <summary>A gateway answering every wallet with one active account (the addressed accounts are looked up by id).</summary>
    public static IWalletBalanceGateway ActiveWallets()
    {
        var gateway = Substitute.For<IWalletBalanceGateway>();
        gateway.GetAccountsAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>()).Returns(ci => (IReadOnlyList<AccountBalanceInfo>)
        [
            AccountInfo(ci.Arg<WalletId>().Account(), ci.Arg<WalletId>(), new CurrencyId(Guid.Empty), 0m),
        ]);
        return gateway;
    }
}
