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
/// per account — <see cref="Accounts"/> in the account currency.
/// </summary>
public sealed record WalletFreeFundsDto(
    Guid WalletId, Guid DisplayCurrencyId, bool IncludeInTotal, bool IsPrimary,
    decimal Balance, decimal Reserved, decimal Free, decimal Deficit,
    IReadOnlyList<AccountFreeFundsDto> Accounts,
    IReadOnlyList<Guid> ExcludedAccountIds)
{
    /// <summary>#160 (ADR-0032 §3): pairs without a rate in the reserve coverage of the wallet and the amounts (in From); Reserved is a lower bound.</summary>
    public IReadOnlyList<ReserveMissingRateDto> ReserveMissingRates { get; init; } = [];
}

/// <summary>#160: a reserve pair without a rate and the unvalued amount in <paramref name="FromCurrencyId"/>.</summary>
public sealed record ReserveMissingRateDto(Guid WalletId, Guid FromCurrencyId, Guid ToCurrencyId, decimal Amount);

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
    IReadOnlyList<WalletFreeFundsDto> Wallets)
{
    /// <summary>#160: the reserve pairs without a rate of the summary wallets — the summary reserved/free are then partial.</summary>
    public IReadOnlyList<ReserveMissingRateDto> ReserveMissingRates { get; init; } = [];
}

/// <summary>GET /reporting/free-funds. Null — no primary wallet yet (404, like the total amount).</summary>
public sealed record GetFreeFundsQuery : IRequest<FreeFundsDto?>, IQuery<FreeFundsDto?>;

public sealed class GetFreeFundsQueryHandler(
    IWalletTotalsSource walletTotalsSource,
    IFundReservationsLookup fundReservationsLookup,
    IExchangeRateLookup exchangeRateLookup,
    ICurrencyLookup currencyLookup,
    IBusinessDateProvider businessDateProvider) : IRequestHandler<GetFreeFundsQuery, FreeFundsDto?>
{
    public async Task<FreeFundsDto?> Handle(GetFreeFundsQuery request, CancellationToken cancellationToken)
    {
        var wallets = await walletTotalsSource.GetAllWithAccountsAsync(cancellationToken);
        var primary = wallets.FirstOrDefault(w => w.IsPrimary);
        if (primary is null)
        {
            return null;
        }

        var reservations = await fundReservationsLookup.GetReservedByAccountAsync(wallets, cancellationToken);
        var reservedByAccount = reservations
            .GroupBy(r => r.AccountId)
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Reserved));
        var missingByWallet = reservations
            .SelectMany(r => r.MissingRates.Select(m => new ReserveMissingRateDto(r.WalletId.Value, m.FromCurrencyId.Value, m.ToCurrencyId.Value, m.Amount)))
            .ToLookup(m => m.WalletId);

        // Legacy scope of the summary (ADR-0020 §3: kept exactly) — accounts of the "include in total" wallets, archived ones
        // included (К8): their balance and reserves are still real. Shared policies: scope, position (cash/reserved/free/deficit).
        var scope = ReportingScopePolicy.Resolve(PlanScopeKind.IncludedInTotal, wallets.Select(ToScopeWallet));
        var positions = wallets.ToDictionary(
            w => w.WalletId,
            w => w.Accounts
                .Select(a => new PositionAccount(w.WalletId, a.AccountId, a.CurrencyId, a.CurrentBalance, reservedByAccount.GetValueOrDefault(a.AccountId)))
                .ToList());

        // The summary converter (primary currency) reports only the rates the summary applied; wallet display currencies get
        // their own converters (one rate lookup per currency pair and converter).
        var summaryConverter = new LatestRateConverter(exchangeRateLookup, currencyLookup, primary.DisplayCurrencyId);
        var displayConverters = new Dictionary<CurrencyId, LatestRateConverter>();

        var rows = new List<WalletFreeFundsDto>();
        foreach (var wallet in wallets)
        {
            if (!displayConverters.TryGetValue(wallet.DisplayCurrencyId, out var displayConverter))
            {
                displayConverter = new LatestRateConverter(exchangeRateLookup, currencyLookup, wallet.DisplayCurrencyId);
                displayConverters[wallet.DisplayCurrencyId] = displayConverter;
            }

            var accounts = positions[wallet.WalletId];
            var walletPosition = PositionPolicy.Calculate(
                accounts, await displayConverter.PreloadAsync(accounts.Select(a => a.CurrencyId), cancellationToken));
            var archived = wallet.Accounts.ToDictionary(a => a.AccountId, a => a.IsArchived);

            rows.Add(new WalletFreeFundsDto(
                wallet.WalletId.Value, wallet.DisplayCurrencyId.Value,
                wallet.IncludeInTotal, wallet.IsPrimary,
                walletPosition.Cash, walletPosition.Reserved, walletPosition.Free, walletPosition.Deficit,
                accounts.Select(a => FreeFundsCalculator.ForAccount(a, archived[a.AccountId])).ToList(),
                walletPosition.Excluded.Select(a => a.AccountId.Value).ToList())
            {
                ReserveMissingRates = missingByWallet[wallet.WalletId.Value].ToList(),
            });
        }

        var scopeAccounts = wallets.SelectMany(w => positions[w.WalletId]).Where(a => scope.ContainsAccount(a.WalletId, a.AccountId)).ToList();
        var summary = PositionPolicy.Calculate(
            scopeAccounts, await summaryConverter.PreloadAsync(scopeAccounts.Select(a => a.CurrencyId), cancellationToken));
        var exclusions = new AccountExclusions();
        foreach (var account in summary.Excluded)
        {
            exclusions.Add(account.WalletId, account.AccountId, account.CurrencyId, await summaryConverter.NoRateReasonAsync(account.CurrencyId, cancellationToken));
        }

        var today = (await businessDateProvider.GetAsync(cancellationToken)).Today;
        return new FreeFundsDto(
            primary.DisplayCurrencyId.Value,
            summary.Cash,
            summary.Reserved,
            summary.Free,
            summary.Deficit,
            summaryConverter.RatesAsOfDate(today),
            LatestRateConverter.Source,
            summaryConverter.AppliedRates,
            exclusions.FullyExcludedWallets(wallets.Where(w => scope.WalletIds.Contains(w.WalletId))),
            exclusions.Accounts,
            rows.OrderByDescending(r => r.IsPrimary).ToList())
        {
            ReserveMissingRates = wallets
                .Where(w => scope.WalletIds.Contains(w.WalletId))
                .SelectMany(w => missingByWallet[w.WalletId.Value])
                .ToList(),
        };
    }

    /// <summary>The scope view of a wallet of <see cref="IWalletTotalsSource"/>.</summary>
    internal static ScopeWallet ToScopeWallet(WalletAccountsTotalInfo wallet) =>
        new(wallet.WalletId, wallet.IncludeInTotal, wallet.IsArchived, wallet.Accounts.Select(a => new ScopeAccount(a.AccountId, a.IsArchived)).ToList());
}

/// <summary>Per-account free-funds row (ADR-0010 §4 B7, §7; ADR-0012 М3) over the shared <see cref="PositionPolicy"/>.</summary>
public static class FreeFundsCalculator
{
    public static AccountFreeFundsDto ForAccount(PositionAccount account, bool isArchived) => new(
        account.AccountId.Value,
        account.CurrencyId.Value,
        isArchived,
        account.Balance,
        account.Reserved,
        PositionPolicy.Free(account),
        PositionPolicy.Deficit(account));
}
