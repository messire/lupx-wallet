using LupexWallet.Debts.Application;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.Planning.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Reporting.Application;

/// <summary>
/// CashFlowForecast read model (ADR-0010 §7, #10), computed on request and not stored. Calculation
/// currency = primary-wallet currency; latest known rates with their dates and source.
/// </summary>
public sealed record CashFlowForecastDto(
    Guid CurrencyId,
    DateOnly From,
    DateOnly To,
    int HorizonMonths,
    decimal StartBalance,
    decimal EndBalance,
    decimal MinBalance,
    DateOnly MinBalanceDate,
    DateOnly? FirstNegativeDate,
    IReadOnlyList<NegativePeriodDto> NegativePeriods,
    IReadOnlyList<ForecastDayDto> Days,
    DateOnly RatesAsOfDate,
    string RateSource,
    IReadOnlyList<AppliedRateDto> Rates,
    IReadOnlyList<string> Assumptions,
    IReadOnlyList<ExcludedWalletDto> ExcludedWallets,
    IReadOnlyList<MissingRateDto> MissingRates);

/// <summary>GET /reporting/cash-flow-forecast?months=1|3|6|12 (default 3). Null — no primary wallet yet.</summary>
public sealed record GetCashFlowForecastQuery(int Months = GetCashFlowForecastQuery.DefaultMonths)
    : IRequest<CashFlowForecastDto?>, IQuery<CashFlowForecastDto?>
{
    public const int DefaultMonths = 3;
    public static readonly IReadOnlyList<int> AllowedMonths = [1, 3, 6, 12];
}

public sealed class GetCashFlowForecastQueryHandler(
    IWalletTotalsSource walletTotalsSource,
    IPlannedOccurrencesSource plannedOccurrencesSource,
    IDebtObligationsLookup debtObligationsLookup,
    IExchangeRateLookup exchangeRateLookup,
    ICurrencyLookup currencyLookup,
    IBusinessDateProvider businessDateProvider) : IRequestHandler<GetCashFlowForecastQuery, CashFlowForecastDto?>
{
    public async Task<CashFlowForecastDto?> Handle(GetCashFlowForecastQuery request, CancellationToken cancellationToken)
    {
        var wallets = await walletTotalsSource.GetAllWithAccountsAsync(cancellationToken);
        var primary = wallets.FirstOrDefault(w => w.IsPrimary);
        if (primary is null)
        {
            return null;
        }

        var today = (await businessDateProvider.GetAsync(cancellationToken)).Today;
        var to = today.AddMonths(request.Months);
        var converter = new LatestRateConverter(exchangeRateLookup, currencyLookup, primary.DisplayCurrencyId);

        // Start: actual balances of the accounts of the "include in total" wallets (archived accounts
        // included, К8) — reserves do not leave the account. An account without a rate is left out.
        var startBalance = 0m;
        var includedWallets = wallets.Where(w => w.IncludeInTotal).ToList();
        var exclusions = new AccountExclusions();
        foreach (var wallet in includedWallets)
        {
            foreach (var account in wallet.Accounts)
            {
                var rate = await converter.RateAsync(account.CurrencyId, cancellationToken);
                if (rate is null)
                {
                    exclusions.Add(wallet.WalletId, account, await converter.NoRateReasonAsync(account.CurrencyId, cancellationToken));
                    continue;
                }

                startBalance += account.CurrentBalance * rate.Value;
            }
        }

        // The forecast contract keeps its shape (no excludedAccounts): a wallet none of whose accounts
        // entered the start balance is in excludedWallets, as before; an account left out of a wallet that
        // still counts is reported in missingRates (one item per account), so no exclusion is silent.
        var excludedWallets = exclusions.FullyExcludedWallets(includedWallets);
        var fullyExcluded = excludedWallets.Select(w => w.WalletId).ToHashSet();
        foreach (var account in exclusions.Accounts.Where(a => !fullyExcluded.Contains(a.WalletId)))
        {
            converter.CountMissing(new CurrencyId(account.CurrencyId));
        }

        // A planned item bound to a wallet that is left out of the total (or excluded for a missing rate) does not move the total.
        var outsideTotal = wallets.Where(w => !w.IncludeInTotal).Select(w => w.WalletId)
            .Concat(excludedWallets.Select(w => new WalletId(w.WalletId)))
            .ToHashSet();

        var movements = new List<ForecastMovementDto>();
        var planned = await plannedOccurrencesSource.ListExpectedAsync(
            today.AddDays(-GetUpcomingPaymentsQuery.OverdueLookbackDays), to, cancellationToken);
        foreach (var o in planned)
        {
            if (o.WalletId is { } walletId && outsideTotal.Contains(walletId))
            {
                continue;
            }

            var converted = await converter.ConvertAsync(o.SignedAmount, o.CurrencyId, cancellationToken);
            if (converted is null)
            {
                continue;
            }

            movements.Add(new ForecastMovementDto(
                o.SignedAmount >= 0m ? MovementKinds.PlannedIncome : MovementKinds.PlannedExpense,
                Max(o.EffectiveDate, today), o.EffectiveDate, o.IsOverdue, o.SignedAmount, o.CurrencyId.Value, converted.Value,
                o.PlannedTransactionId.Value, o.WalletId?.Value, null, null));
        }

        foreach (var item in await debtObligationsLookup.ListUnpaidScheduleItemsAsync(to, cancellationToken))
        {
            var amount = -item.OutstandingAmount;
            var converted = await converter.ConvertAsync(amount, item.CurrencyId, cancellationToken);
            if (converted is null)
            {
                continue;
            }

            movements.Add(new ForecastMovementDto(
                MovementKinds.LoanPayment, Max(item.DueDate, today), item.DueDate, item.IsOverdue, amount, item.CurrencyId.Value,
                converted.Value, null, null, item.LoanId, item.LoanName));
        }

        var projection = CashFlowForecastCalculator.Project(today, to, startBalance, movements);
        var ratesAsOf = converter.RatesAsOfDate(today);

        return new CashFlowForecastDto(
            primary.DisplayCurrencyId.Value,
            today,
            to,
            request.Months,
            startBalance,
            projection.EndBalance,
            projection.MinBalance,
            projection.MinBalanceDate,
            projection.FirstNegativeDate,
            projection.NegativePeriods,
            projection.Days,
            ratesAsOf,
            LatestRateConverter.Source,
            converter.AppliedRates,
            Assumptions(ratesAsOf, converter.AppliedRates.Count > 0),
            excludedWallets,
            await converter.MissingRatesAsync(cancellationToken));
    }

    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;

    private static IReadOnlyList<string> Assumptions(DateOnly ratesAsOf, bool anyRates)
    {
        var list = new List<string>
        {
            "Начальный остаток — текущие фактические балансы счетов кошельков с признаком «в общей сумме» (включая архивные счета); резервы фондов деньги со счёта не выводят.",
            "Учитываются ожидаемые наступления плановых операций (с пропусками, переносами и частичным исполнением) и неоплаченные платежи по графикам кредитов.",
            $"Просроченные плановые операции (не старше {GetUpcomingPaymentsQuery.OverdueLookbackDays} дней) и платежи по кредитам учитываются на сегодня.",
            "Плановую операцию нельзя связать с кредитом, поэтому платёж по кредиту учитывается один раз — по графику.",
            "Плановые операции кошельков вне общей суммы не учитываются; плановые операции без кошелька учитываются.",
        };
        list.Add(anyRates
            ? $"Курсы валют — последние известные на {ratesAsOf:yyyy-MM-dd} (источник Frankfurter); будущие изменения курсов не учитываются."
            : "Все суммы в валюте основного кошелька — пересчёт курсов не потребовался.");
        return list;
    }
}
