using LupexWallet.ExchangeRates.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Feeds the single coverage calculator (<see cref="ReservationCoverage.ForWallet"/>, ADR-0032 §3; #158) with data: the
/// positions of the active funds (one query), the balances the caller already has, one consistent set of current rates
/// (<see cref="CurrentRateConverter"/> over IExchangeRateLookup — the legs are read once per request, #174 R1) and the currency
/// codes (one query). Rates and codes are read only when a position needs a conversion or a general position exists, so
/// wallets with addressed reserves in the account currency cost no extra SQL.
/// </summary>
public sealed class ReserveCoverageReader(
    IFundRepository repository,
    IWalletTotalsSource walletTotalsSource,
    IExchangeRateLookup exchangeRateLookup,
    ICurrencyLookup currencyLookup,
    IBusinessDateProvider businessDateProvider)
{
    private IReadOnlyDictionary<CurrencyId, string>? _codes;

    /// <summary>The positions of the active funds (one wallet or all), non-zero.</summary>
    public Task<IReadOnlyList<ReservePosition>> ListPositionsAsync(WalletId? walletId, CancellationToken cancellationToken) =>
        repository.ListActivePositionsAsync(walletId, cancellationToken);

    /// <summary>The coverage of every given wallet (all accounts, archived included) over the positions.</summary>
    public async Task<IReadOnlyDictionary<WalletId, WalletCoverage>> ComputeAsync(
        IReadOnlyList<WalletAccountsTotalInfo> wallets,
        IReadOnlyList<ReservePosition> positions,
        CancellationToken cancellationToken,
        CurrentRateConverter? converter = null)
    {
        var byWallet = positions.ToLookup(p => p.WalletId);
        var inputs = wallets.Select(w => ToInput(w, byWallet[w.WalletId].ToList())).ToList();
        var rates = await RatesAsync(inputs, converter ?? new CurrentRateConverter(exchangeRateLookup, businessDateProvider), cancellationToken);
        return inputs.ToDictionary(i => i.WalletId, i => ReservationCoverage.ForWallet(i, rates));
    }

    /// <summary>
    /// The coverage of one wallet for the balances given by the caller (e.g. without the effect of an edited operation).
    /// The wallet (its currency and primary account) is read only when a general position needs it.
    /// </summary>
    public async Task<WalletCoverage> ComputeAsync(
        WalletId walletId, IReadOnlyList<CoverageAccount> accounts, CancellationToken cancellationToken)
    {
        var positions = await repository.ListActivePositionsAsync(walletId, cancellationToken);
        var currency = accounts.Count > 0 ? accounts[0].CurrencyId : default;
        AccountId? primary = null;
        if (positions.Any(p => p.AccountId is null))
        {
            var wallet = (await walletTotalsSource.GetAllWithAccountsAsync(cancellationToken)).FirstOrDefault(w => w.WalletId == walletId);
            if (wallet is not null)
            {
                currency = wallet.DisplayCurrencyId;
                primary = PrimaryOf(wallet);
            }
        }

        var input = new WalletCoverageInput(walletId, currency, primary, accounts, positions);
        var rates = await RatesAsync([input], new CurrentRateConverter(exchangeRateLookup, businessDateProvider), cancellationToken);
        return ReservationCoverage.ForWallet(input, rates);
    }

    /// <summary>
    /// The coverage of one wallet before and after a change of its positions, over the same set of rates (ADR-0032 §3: one
    /// consistent set within a calculation) — the reserve increase check; with the rates of the free parts into
    /// <paramref name="availableIn"/> for the amount still available.
    /// </summary>
    public async Task<(WalletCoverage Before, WalletCoverage After)> ComputeBeforeAfterAsync(
        WalletAccountsTotalInfo wallet,
        IReadOnlyList<ReservePosition> before,
        IReadOnlyList<ReservePosition> after,
        CurrencyId availableIn,
        CancellationToken cancellationToken)
    {
        var beforeInput = ToInput(wallet, before);
        var afterInput = ToInput(wallet, after);
        var rates = await RatesAsync(
            [beforeInput, afterInput], new CurrentRateConverter(exchangeRateLookup, businessDateProvider), cancellationToken,
            beforeInput.Accounts.Where(a => a.IsActive).Select(a => (a.CurrencyId, availableIn)));
        return (ReservationCoverage.ForWallet(beforeInput, rates), ReservationCoverage.ForWallet(afterInput, rates));
    }

    public static WalletCoverageInput ToInput(WalletAccountsTotalInfo wallet, IReadOnlyList<ReservePosition> positions) =>
        new(
            wallet.WalletId,
            wallet.DisplayCurrencyId,
            PrimaryOf(wallet),
            wallet.Accounts.Select(a => new CoverageAccount(a.AccountId, a.CurrencyId, a.CurrentBalance, !a.IsArchived && !wallet.IsArchived)).ToList(),
            positions);

    /// <summary>The primary account: the active account in the wallet currency (one account per currency, ADR-0032 §1).</summary>
    private static AccountId? PrimaryOf(WalletAccountsTotalInfo wallet) =>
        wallet.Accounts.FirstOrDefault(a => a.CurrencyId == wallet.DisplayCurrencyId && !a.IsArchived)?.AccountId;

    private async Task<CoverageRates> RatesAsync(
        IReadOnlyList<WalletCoverageInput> inputs,
        CurrentRateConverter converter,
        CancellationToken cancellationToken,
        IEnumerable<(CurrencyId From, CurrencyId To)>? extraPairs = null)
    {
        var pairs = new HashSet<(CurrencyId From, CurrencyId To)>(extraPairs ?? []);
        var needsCodes = false;
        foreach (var input in inputs)
        {
            var accounts = input.Accounts.ToDictionary(a => a.AccountId);
            foreach (var position in input.Positions)
            {
                if (position.AccountId is { } accountId)
                {
                    if (accounts.TryGetValue(accountId, out var account) && account.CurrencyId != position.CurrencyId)
                    {
                        pairs.Add((position.CurrencyId, account.CurrencyId));
                    }

                    continue;
                }

                needsCodes = true;
                pairs.Add((position.CurrencyId, input.WalletCurrencyId));
                foreach (var account in input.Accounts.Where(a => a.IsActive))
                {
                    pairs.Add((position.CurrencyId, account.CurrencyId));
                }
            }
        }

        pairs.RemoveWhere(p => p.From == p.To);
        if (pairs.Count == 0 && !needsCodes)
        {
            return CoverageRates.None;
        }

        var rates = new Dictionary<(CurrencyId, CurrencyId), decimal?>();
        foreach (var pair in pairs.OrderBy(p => p.From.Value).ThenBy(p => p.To.Value))
        {
            rates[pair] = (await converter.RateAsync(pair.From, pair.To, cancellationToken))?.Rate;
        }

        _codes ??= (await currencyLookup.GetAllAsync(cancellationToken)).ToDictionary(c => c.Id, c => c.Code);
        return new CoverageRates(rates, _codes);
    }
}
