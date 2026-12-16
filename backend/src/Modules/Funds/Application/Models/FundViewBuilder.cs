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
    IFundRepository repository,
    IWalletTotalsSource walletTotalsSource,
    PaymentFactsReader factsReader,
    IExchangeRateLookup exchangeRateLookup,
    IBusinessDateProvider businessDateProvider)
{
    private readonly FundScheduleBuilder scheduleBuilder = new(factsReader, exchangeRateLookup, businessDateProvider, walletTotalsSource);

    /// <summary>How far ahead the nearest contribution of a fund is looked for (R3).</summary>
    public const int NextContributionHorizonDays = 366;

    public async Task<FundDto> BuildAsync(Fund fund, CancellationToken cancellationToken) =>
        (await BuildAsync([fund], cancellationToken))[0];

    public async Task<IReadOnlyList<FundDto>> BuildAsync(IReadOnlyList<Fund> funds, CancellationToken cancellationToken)
    {
        if (funds.Count == 0)
        {
            return [];
        }

        var deficits = await GetAccountDeficitsAsync(cancellationToken);
        var facts = await factsReader.ReadAsync(funds.SelectMany(f => f.Spendings.Select(s => s.OperationId)), cancellationToken);
        var converter = new CurrentRateConverter(exchangeRateLookup, businessDateProvider);
        var today = (await businessDateProvider.GetAsync(cancellationToken)).Today;
        var schedules = await scheduleBuilder.BuildAsync(funds, today, today.AddDays(NextContributionHorizonDays), cancellationToken);
        var strategyAccounts = new Dictionary<FundId, AccountId?>();
        foreach (var fund in funds.Where(f => f.Strategy != FundStrategy.Manual))
        {
            strategyAccounts[fund.Id] = await scheduleBuilder.ResolveStrategyAccountAsync(fund, cancellationToken);
        }

        var result = new List<FundDto>(funds.Count);
        foreach (var fund in funds)
        {
            var dto = await ToDtoAsync(fund, deficits, facts, converter, cancellationToken);
            result.Add(WithPlanning(dto, fund, schedules[fund.Id], strategyAccounts.GetValueOrDefault(fund.Id), today));
        }

        return result;
    }

    private static FundDto WithPlanning(FundDto dto, Fund fund, FundScheduleResult schedule, AccountId? strategyAccount, DateOnly today)
    {
        var next = schedule.Contributions.FirstOrDefault();
        return dto with
        {
            Kind = fund.Kind,
            IsOverdue = fund.Kind == FundKind.Debt && fund.IsActive && fund.TargetDate is { } due && due < today && dto.RemainingAmount > 0m,
            InDebtQueue = fund.IsQueuedDebt,
            CoveredAmount = Math.Min(dto.TargetAmount, dto.SpentAmount + dto.ReservedAmount),
            TargetDate = fund.TargetDate,
            Priority = fund.Priority,
            Strategy = fund.Strategy,
            Contribution = fund.Strategy == FundStrategy.Manual
                ? null
                : new FundContributionSettingsDto(
                    fund.ContributionWalletId!.Value.Value,
                    fund.ContributionCurrencyId!.Value.Value,
                    strategyAccount?.Value,
                    fund.ContributionDay!.Value,
                    fund.ContributionAmount,
                    fund.ContributionStartDate,
                    fund.ScheduleRevision,
                    fund.ScheduleEffectiveFrom!.Value),
            NextContribution = next is null
                ? null
                : new FundNextContributionDto(
                    next.Key.ScheduleId, next.Kind, next.Key.Revision, next.Key.OriginalDate, next.ProjectionDate,
                    next.CurrencyId.Value, next.OutstandingAmount, next.Status),
            ScheduleDeficit = schedule.DeadlineDeficit,
        };
    }

    /// <summary>All wallets, including archived (their reserve is always 0, archiving requires releasing it).</summary>
    public async Task<IReadOnlyList<WalletReservationDto>> BuildWalletSummariesAsync(CancellationToken cancellationToken)
    {
        var wallets = await walletTotalsSource.GetAllWithAccountsAsync(cancellationToken);
        var reserved = await GetReservedAsync(cancellationToken);
        var converter = new CurrentRateConverter(exchangeRateLookup, businessDateProvider);

        var result = new List<WalletReservationDto>(wallets.Count);
        foreach (var wallet in wallets)
        {
            result.Add(await ToSummaryAsync(wallet, reserved, converter, cancellationToken));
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

        var reserved = await repository.GetReservedOnAccountsAsync(wallet.Accounts.Select(a => a.AccountId).ToList(), cancellationToken);
        return await ToSummaryAsync(wallet, reserved, new CurrentRateConverter(exchangeRateLookup, businessDateProvider), cancellationToken);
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
        IReadOnlyDictionary<AccountId, decimal> reservedByAccount,
        CurrentRateConverter converter,
        CancellationToken cancellationToken)
    {
        var scope = converter.Into(wallet.DisplayCurrencyId);
        var accounts = new List<AccountReservationDto>(wallet.Accounts.Count);
        var excluded = new List<Guid>();
        decimal balance = 0m, reserved = 0m, deficit = 0m;

        foreach (var account in wallet.Accounts)
        {
            var accountReserved = reservedByAccount.GetValueOrDefault(account.AccountId);
            var accountDeficit = ReservationCoverage.WalletDeficit(account.CurrentBalance, accountReserved);
            accounts.Add(new AccountReservationDto(
                account.AccountId.Value,
                account.CurrencyId.Value,
                account.IsArchived,
                account.CurrentBalance,
                accountReserved,
                ReservationCoverage.Free(account.CurrentBalance, accountReserved),
                accountDeficit));

            var convertedBalance = await scope.ConvertAsync(account.CurrentBalance, account.CurrencyId, cancellationToken);
            var convertedReserved = await scope.ConvertAsync(accountReserved, account.CurrencyId, cancellationToken);
            var convertedDeficit = await scope.ConvertAsync(accountDeficit, account.CurrencyId, cancellationToken);
            if (convertedBalance is not { } b || convertedReserved is not { } r || convertedDeficit is not { } d)
            {
                excluded.Add(account.AccountId.Value);
                continue;
            }

            balance += b;
            reserved += r;
            // Per account: a surplus on one account does not cover a reserve on another (as in /reporting/free-funds).
            deficit += d;
        }

        return new WalletReservationDto(
            wallet.WalletId.Value,
            wallet.DisplayCurrencyId.Value,
            balance,
            reserved,
            ReservationCoverage.Free(balance, reserved),
            deficit,
            accounts,
            scope.RatesAsOfDate,
            excluded);
    }

    private async Task<Dictionary<AccountId, decimal>> GetReservedAsync(CancellationToken cancellationToken) =>
        (await repository.GetReservedByAccountAsync(cancellationToken)).ToDictionary(r => r.AccountId, r => r.Reserved);

    /// <summary>Coverage deficit per account with reserves, in the account currency (ADR-0010 §4, B7: per account).</summary>
    private async Task<Dictionary<AccountId, decimal>> GetAccountDeficitsAsync(CancellationToken cancellationToken)
    {
        var reserved = await GetReservedAsync(cancellationToken);
        if (reserved.Count == 0)
        {
            return [];
        }

        var wallets = await walletTotalsSource.GetAllWithAccountsAsync(cancellationToken);
        return wallets
            .SelectMany(w => w.Accounts)
            .Where(a => reserved.ContainsKey(a.AccountId))
            .ToDictionary(a => a.AccountId, a => ReservationCoverage.WalletDeficit(a.CurrentBalance, reserved[a.AccountId]));
    }

    private static async Task<FundDto> ToDtoAsync(
        Fund fund,
        IReadOnlyDictionary<AccountId, decimal> accountDeficits,
        PaymentFacts facts,
        CurrentRateConverter converter,
        CancellationToken cancellationToken)
    {
        var scope = converter.Into(fund.CurrencyId);

        var allocations = new List<FundAllocationDto>();
        decimal reserved = 0m, deficit = 0m;
        foreach (var allocation in fund.Allocations.Where(a => a.Amount != 0m).OrderBy(a => a.CreatedAt))
        {
            var allocationDeficit = fund.IsActive
                ? ReservationCoverage.AllocationDeficit(allocation.Amount, accountDeficits.GetValueOrDefault(allocation.AccountId))
                : 0m;
            var converted = await scope.ConvertAsync(allocation.Amount, allocation.CurrencyId, cancellationToken);
            allocations.Add(new FundAllocationDto(
                allocation.WalletId.Value,
                allocation.AccountId.Value,
                allocation.CurrencyId.Value,
                allocation.Amount,
                converted,
                allocationDeficit));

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
