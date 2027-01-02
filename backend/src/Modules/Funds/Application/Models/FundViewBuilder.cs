using LupexWallet.Debts.Application;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Builds fund and wallet views with the coverage deficit (ADR-0010 §4; ADR-0012 М3, М8, §4): reads the current
/// account balances (IWalletTotalsSource, one query), the reserves of all active funds per account and the facts of
/// the spending operations (one query for all funds) — a spending of a deleted operation does not count. Reserves and
/// spendings in other currencies are converted into the fund currency, wallet sums into the display currency, at the
/// current rates (one lookup per currency pair per request); amounts without a rate are left out and reported.
/// </summary>
public sealed class FundViewBuilder(
    ReserveCoverageReader coverageReader,
    IWalletTotalsSource walletTotalsSource,
    PaymentFactsReader factsReader,
    IExchangeRateLookup exchangeRateLookup,
    IBusinessDateProvider businessDateProvider)
{
    public async Task<FundDto> BuildAsync(Fund fund, CancellationToken cancellationToken) =>
        (await BuildAsync([fund], cancellationToken))[0];

    public async Task<IReadOnlyList<FundDto>> BuildAsync(IReadOnlyList<Fund> funds, CancellationToken cancellationToken)
    {
        if (funds.Count == 0)
        {
            return [];
        }

        var converter = new CurrentRateConverter(exchangeRateLookup, businessDateProvider);
        var coverage = await GetPositionCoverageAsync(converter, cancellationToken);
        var facts = await factsReader.ReadAsync(funds.SelectMany(f => f.Spendings.Select(s => s.OperationId)), cancellationToken);
        var today = (await businessDateProvider.GetAsync(cancellationToken)).Today;

        var result = new List<FundDto>(funds.Count);
        foreach (var fund in funds)
        {
            var dto = await ToDtoAsync(fund, coverage, facts, converter, cancellationToken);
            result.Add(WithPlanning(dto, fund, today));
        }

        return result;
    }

    private static FundDto WithPlanning(FundDto dto, Fund fund, DateOnly today) =>
        dto with
        {
            Kind = fund.Kind,
            IsOverdue = fund.Kind == FundKind.Debt && fund.IsActive && fund.TargetDate is { } due && due < today && dto.RemainingAmount > 0m,
            InDebtQueue = fund.IsQueuedDebt,
            CoveredAmount = Math.Min(dto.TargetAmount, dto.SpentAmount + dto.ReservedAmount),
            TargetDate = fund.TargetDate,
            Priority = fund.Priority,
        };

    /// <summary>All wallets, including archived (their reserve is always 0, archiving requires releasing it).</summary>
    public async Task<IReadOnlyList<WalletReservationDto>> BuildWalletSummariesAsync(CancellationToken cancellationToken)
    {
        var wallets = await walletTotalsSource.GetAllWithAccountsAsync(cancellationToken);
        var converter = new CurrentRateConverter(exchangeRateLookup, businessDateProvider);
        var positions = await coverageReader.ListPositionsAsync(null, cancellationToken);
        var coverage = await coverageReader.ComputeAsync(wallets, positions, cancellationToken, converter);

        var result = new List<WalletReservationDto>(wallets.Count);
        foreach (var wallet in wallets)
        {
            result.Add(await ToSummaryAsync(wallet, coverage[wallet.WalletId], converter, cancellationToken));
        }

        return result;
    }

    public async Task<WalletReservationDto?> BuildWalletSummaryAsync(WalletId walletId, CancellationToken cancellationToken)
    {
        var wallets = await walletTotalsSource.GetAllWithAccountsAsync(cancellationToken);
        var wallet = wallets.FirstOrDefault(w => w.WalletId == walletId);
        if (wallet is null)
        {
            return null;
        }

        var converter = new CurrentRateConverter(exchangeRateLookup, businessDateProvider);
        var positions = await coverageReader.ListPositionsAsync(walletId, cancellationToken);
        var coverage = await coverageReader.ComputeAsync([wallet], positions, cancellationToken, converter);
        return await ToSummaryAsync(wallet, coverage[walletId], converter, cancellationToken);
    }

    /// <summary>
    /// Sum of the spendings that currently count, in the fund currency (ADR-0010 §4; ADR-0012 М8), at the current
    /// rates; a spending in a currency without a rate and without a manual rate does not count.
    /// </summary>
    public async Task<decimal> CountedSpentAsync(
        Fund fund, PaymentFacts facts, CancellationToken cancellationToken, OperationId? except = null) =>
        await FundSpendingValuation.CountedSpentAsync(
            fund, facts, new CurrentRateConverter(exchangeRateLookup, businessDateProvider).Into(fund.CurrencyId), cancellationToken, except);

    /// <summary>One spending as it is now, with its value in the fund currency at the current rate; null without its transaction.</summary>
    public Task<FundSpendingValue?> ValueSpendingAsync(
        Fund fund, FundSpending spending, PaymentFacts facts, CancellationToken cancellationToken) =>
        FundSpendingValuation.ValueAsync(
            fund, spending, facts, new CurrentRateConverter(exchangeRateLookup, businessDateProvider).Into(fund.CurrencyId), cancellationToken);

    private static async Task<WalletReservationDto> ToSummaryAsync(
        WalletAccountsTotalInfo wallet,
        WalletCoverage walletCoverage,
        CurrentRateConverter converter,
        CancellationToken cancellationToken)
    {
        var scope = converter.Into(wallet.DisplayCurrencyId);
        var accounts = new List<AccountReservationDto>(wallet.Accounts.Count);
        var excluded = new List<Guid>();
        var summary = default(CoverageSummary);

        foreach (var account in wallet.Accounts)
        {
            // ADR-0032 §3: reserved = addressed positions + covered parts of general ones (+ their uncovered rest on the primary account).
            var coverage = ReservationCoverage.ForAccount(account.CurrentBalance, walletCoverage.Account(account.AccountId)?.Reserved ?? 0m);
            var accountReserved = coverage.Reserved;
            var accountDeficit = coverage.Deficit;
            accounts.Add(new AccountReservationDto(
                account.AccountId.Value,
                account.CurrencyId.Value,
                account.IsArchived,
                account.CurrentBalance,
                accountReserved,
                coverage.Free,
                accountDeficit));

            var convertedBalance = await scope.ConvertAsync(account.CurrentBalance, account.CurrencyId, cancellationToken);
            var convertedReserved = await scope.ConvertAsync(accountReserved, account.CurrencyId, cancellationToken);
            var convertedDeficit = await scope.ConvertAsync(accountDeficit, account.CurrencyId, cancellationToken);
            if (convertedBalance is not { } b || convertedReserved is not { } r || convertedDeficit is not { } d)
            {
                excluded.Add(account.AccountId.Value);
                continue;
            }

            // Per account: a surplus on one account does not cover a reserve on another (as in /reporting/free-funds).
            summary = summary.Add(b, r, d);
        }

        return new WalletReservationDto(
            wallet.WalletId.Value,
            wallet.DisplayCurrencyId.Value,
            summary.Balance,
            summary.Reserved,
            summary.Free,
            summary.Deficit,
            accounts,
            scope.RatesAsOfDate,
            excluded)
        {
            GeneralDeficitAmount = walletCoverage.GeneralDeficit,
            MissingRates = walletCoverage.MissingRates.Select(ToDto).ToList(),
        };
    }

    private static MissingRateDto ToDto(MissingCoverageRate missing) =>
        new(missing.FromCurrencyId.Value, missing.ToCurrencyId.Value, missing.Amount);

    /// <summary>
    /// The coverage of every position of the active funds (ADR-0032 §3): one positions query; the wallets with their balances
    /// are read only when there is a position.
    /// </summary>
    private async Task<IReadOnlyDictionary<Guid, PositionCoverage>> GetPositionCoverageAsync(
        CurrentRateConverter converter, CancellationToken cancellationToken)
    {
        var positions = await coverageReader.ListPositionsAsync(null, cancellationToken);
        if (positions.Count == 0)
        {
            return new Dictionary<Guid, PositionCoverage>();
        }

        var walletIds = positions.Select(p => p.WalletId).ToHashSet();
        var wallets = (await walletTotalsSource.GetAllWithAccountsAsync(cancellationToken)).Where(w => walletIds.Contains(w.WalletId)).ToList();
        var coverage = await coverageReader.ComputeAsync(wallets, positions, cancellationToken, converter);
        return coverage.Values.SelectMany(w => w.Positions).ToDictionary(p => p.Position.Id);
    }

    private static async Task<FundDto> ToDtoAsync(
        Fund fund,
        IReadOnlyDictionary<Guid, PositionCoverage> coverage,
        PaymentFacts facts,
        CurrentRateConverter converter,
        CancellationToken cancellationToken)
    {
        var scope = converter.Into(fund.CurrencyId);

        var allocations = new List<FundAllocationDto>();
        decimal reserved = 0m, deficit = 0m;
        foreach (var allocation in fund.Allocations.Where(a => a.Amount != 0m).OrderBy(a => a.CreatedAt))
        {
            // ADR-0032 §3: parts, deficit (position currency) and missing rates of the position; a closed fund reserves nothing.
            var position = fund.IsActive ? coverage.GetValueOrDefault(allocation.Id) : null;
            var allocationDeficit = position?.Deficit ?? 0m;
            var converted = await scope.ConvertAsync(allocation.Amount, allocation.CurrencyId, cancellationToken);
            allocations.Add(new FundAllocationDto(
                allocation.Id,
                allocation.WalletId.Value,
                allocation.AccountId?.Value,
                allocation.CurrencyId.Value,
                allocation.Amount,
                converted,
                allocationDeficit)
            {
                Coverage = position?.Parts.Select(p => new FundAllocationCoverageDto(p.AccountId.Value, p.CurrencyId.Value, p.Amount, p.PositionAmount)).ToList() ?? [],
                MissingRates = position?.MissingRates.Select(ToDto).ToList() ?? [],
            });

            if (converted is { } value)
            {
                reserved += value;
                deficit += allocationDeficit == 0m
                    ? 0m
                    : await scope.ConvertAsync(allocationDeficit, allocation.CurrencyId, cancellationToken) ?? 0m;
            }
        }

        var values = new List<FundSpendingValue>(fund.Spendings.Count);
        foreach (var spending in fund.Spendings)
        {
            if (await FundSpendingValuation.ValueAsync(fund, spending, facts, scope, cancellationToken) is { } value)
            {
                values.Add(value);
            }
        }

        var spendings = values
            .OrderBy(v => v.SpendingDate).ThenBy(v => v.Spending.CreatedAt)
            .Select(v => new FundSpendingDto(
                v.Spending.OperationId.Value,
                v.WalletId.Value,
                v.AccountId.Value,
                v.Amount,
                v.CurrencyId.Value,
                v.ManualRate,
                v.ConvertedAmount,
                v.SpendingDate,
                v.IsCounted))
            .ToList();

        var spent = values.Sum(v => v.CountedConverted);
        var remaining = fund.Remaining(spent);
        return new FundDto(
            fund.Id.Value,
            fund.Name,
            fund.CurrencyId.Value,
            fund.TargetAmount,
            reserved,
            spent,
            Math.Min(1m, (spent + reserved) / fund.TargetAmount),
            remaining,
            Math.Max(remaining - reserved, 0m),
            deficit,
            fund.IsReached(spent),
            fund.CreditorName,
            fund.StartDate,
            fund.LinkedLoanId,
            fund.Status,
            fund.HasAllocationHistory,
            fund.HasSpendings,
            allocations,
            spendings,
            scope.RatesAsOfDate,
            scope.MissingCurrencyIds.Select(c => c.Value).ToList(),
            fund.CreatedAt,
            fund.UpdatedAt,
            fund.ClosedAt);
    }
}
