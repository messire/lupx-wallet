using LupexWallet.BalanceHistory.Application;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.Funds.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Reporting.Application;

/// <summary>
/// docs/api/openapi.yaml, TotalAmount schema (Money is expanded into Amount+CurrencyId
/// here and reassembled in Reporting.Api, the same way WalletDto does for Wallet.CurrentBalance).
/// ADR-0010 §7, B9: the current total is the free amount (reserves of active funds reduce it), so
/// <see cref="Amount"/> = <see cref="FreeAmount"/>; the actual balance and the reserve are shown next to it.
/// Reserves have no history, so a historical total has no reserve: Amount = ActualAmount, Reserved/Free are null.
/// Stage 2 (ADR-0012, ADR-0013): summed over the accounts of the "include in total" wallets, archived
/// accounts included (К8); an account without a rate is in <see cref="ExcludedAccounts"/>, a wallet
/// none of whose accounts entered the sum — also in <see cref="ExcludedWallets"/> (compatibility).
/// </summary>
public sealed record TotalAmountDto(
    DateOnly? Date,
    decimal Amount,
    Guid CurrencyId,
    DateOnly RatesAsOfDate,
    IReadOnlyList<ExcludedWalletDto> ExcludedWallets,
    IReadOnlyList<ExcludedAccountDto> ExcludedAccounts,
    decimal ActualAmount,
    decimal? ReservedAmount,
    decimal? FreeAmount);

/// <summary>
/// GET /api/v1/reporting/total-amount. No Date — current total (UC-19); with Date —
/// historical (UC-21). Null means no wallet exists yet in the system (no primary wallet,
/// hence no display currency) — Reporting.Api turns this into 404, the same approach
/// GetWalletQuery uses for a non-existent wallet.
/// </summary>
public sealed record GetTotalAmountQuery(DateOnly? Date) : IRequest<TotalAmountDto?>, IQuery<TotalAmountDto?>
{
    /// <summary>
    /// #138: the currency of the total (internal: GET /reporting/daily-finance?currencyId=); null — the display currency of
    /// the primary wallet. Must be a known currency (the caller validates it).
    /// </summary>
    public Guid? CurrencyId { get; init; }
}

public sealed class GetTotalAmountQueryHandler(
    IWalletTotalsSource walletTotalsSource,
    IWalletBalanceOnDateLookup balanceOnDateLookup,
    IExchangeRateLookup exchangeRateLookup,
    ICurrencyLookup currencyLookup,
    IFundReservationsLookup fundReservationsLookup,
    IBusinessDateProvider businessDateProvider) : IRequestHandler<GetTotalAmountQuery, TotalAmountDto?>
{
    public async Task<TotalAmountDto?> Handle(GetTotalAmountQuery request, CancellationToken cancellationToken)
    {
        var wallets = await walletTotalsSource.GetAllWithAccountsAsync(cancellationToken);
        var primary = wallets.FirstOrDefault(w => w.IsPrimary);
        if (primary is null)
        {
            return null;
        }

        // Primary currency = display currency of the primary wallet (ADR-0012 §4, question 10).
        var targetCurrencyId = request.CurrencyId is { } requested ? new CurrencyId(requested) : primary.DisplayCurrencyId;
        var exclusions = new AccountExclusions();

        // Reserves exist only now (no history): a historical total is the actual balance only.
        var reservedByAccount = request.Date is null
            ? (await fundReservationsLookup.GetReservedByAccountAsync(wallets, cancellationToken))
                .GroupBy(r => r.AccountId)
                .ToDictionary(g => g.Key, g => g.Sum(r => r.Reserved))
            : [];

        // Legacy scope (ADR-0020 §3: kept exactly): every account of the "include in total" wallets, archived accounts and
        // wallets included (К8, Q16). Shared policies: scope and position (cash/reserved/free).
        var scope = ReportingScopePolicy.Resolve(PlanScopeKind.IncludedInTotal, wallets.Select(GetFreeFundsQueryHandler.ToScopeWallet));
        var includedWallets = wallets.Where(w => scope.WalletIds.Contains(w.WalletId)).ToList();
        var positions = new List<PositionAccount>();
        foreach (var wallet in includedWallets)
        {
            foreach (var account in wallet.Accounts.Where(a => scope.ContainsAccount(wallet.WalletId, a.AccountId)))
            {
                decimal accountAmount;
                if (request.Date is { } date)
                {
                    var balance = await balanceOnDateLookup.GetAccountBalanceOnDateAsync(account.AccountId, date, cancellationToken);
                    if (balance is null)
                    {
                        // Не ожидается в норме (счет уже перечислен через IWalletTotalsSource),
                        // но исключаем с явной причиной вместо падения — на случай рассинхронизации
                        // между модулями Wallets/BalanceHistory.
                        exclusions.Add(wallet.WalletId, account, "Не удалось получить баланс счёта на указанную дату.");
                        continue;
                    }

                    accountAmount = balance.Value;
                }
                else
                {
                    accountAmount = account.CurrentBalance;
                }

                positions.Add(new PositionAccount(
                    wallet.WalletId, account.AccountId, account.CurrencyId, accountAmount, reservedByAccount.GetValueOrDefault(account.AccountId)));
            }
        }

        // One rate per currency per request (several accounts may share a currency); an account already in the primary
        // currency needs no rate (1:1). Cross rates for pairs without a direct quote are resolved by ExchangeRates (ADR-0013 §6).
        // Current total: the actual date of the latest known rate, as free-funds and the forecast report it
        // (LatestRateConverter): total-amount.amount = free-funds.freeAmount, so the dates match too
        // (ADR-0010 §7; review v0.4.0, R9). A failed refresh shows the stale date, not today.
        var rates = new Dictionary<CurrencyId, (decimal Rate, DateOnly Date)?>();
        foreach (var currencyId in positions.Select(p => p.CurrencyId).Where(c => c != targetCurrencyId).Distinct())
        {
            rates[currencyId] = request.Date is { } historicalDate
                ? await exchangeRateLookup.GetHistoricalRateAsync(currencyId, targetCurrencyId, historicalDate, cancellationToken)
                : await exchangeRateLookup.GetLatestRateWithDateAsync(currencyId, targetCurrencyId, cancellationToken);
        }

        var position = PositionPolicy.Calculate(positions, c => c == targetCurrencyId ? 1m : rates[c]?.Rate);
        foreach (var account in position.Excluded)
        {
            exclusions.Add(account.WalletId, account.AccountId, account.CurrencyId, await NoRateReasonAsync(account.CurrencyId, request.Date, cancellationToken));
        }

        // Несколько разных фактических дат курса возможны только при нескольких разных
        // не-основных валютах (GetHistoricalRateAsync возвращает ближайший более ранний курс,
        // если на запрошенную дату курса нет) — ratesAsOfDate в ответе один на весь
        // расчет (openapi.yaml: TotalAmount.ratesAsOfDate — одиночное поле), поэтому берем
        // самую раннюю из фактически примененных дат (наиболее консервативная оценка
        // "насколько устарели данные", а не самую позднюю, которая скрыла бы устаревший курс).
        DateOnly? earliestAppliedRateDate = rates.Values.Where(r => r is not null).Select(r => (DateOnly?)r!.Value.Date).DefaultIfEmpty(null).Min();
        var ratesAsOfDate = earliestAppliedRateDate ?? request.Date ?? (await businessDateProvider.GetAsync(cancellationToken)).Today;
        var excludedWallets = exclusions.FullyExcludedWallets(includedWallets);

        if (request.Date is not null)
        {
            return new TotalAmountDto(
                request.Date, position.Cash, targetCurrencyId.Value, ratesAsOfDate, excludedWallets, exclusions.Accounts, position.Cash, null, null);
        }

        return new TotalAmountDto(
            null, position.Free, targetCurrencyId.Value, ratesAsOfDate, excludedWallets, exclusions.Accounts,
            position.Cash, position.Reserved, position.Free);
    }

    private async Task<string> NoRateReasonAsync(CurrencyId currencyId, DateOnly? date, CancellationToken cancellationToken)
    {
        // The reason is shown to the user: use the currency code, falling back to the id only if the lookup misses.
        var currency = (await currencyLookup.GetAsync(currencyId, cancellationToken))?.Code ?? currencyId.Value.ToString();
        return date is { } d
            ? $"Курс валюты {currency} на дату {d:yyyy-MM-dd} недоступен."
            : $"Курс валюты {currency} недоступен.";
    }
}
