using LupexWallet.Debts.Application;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Reporting.Application;

/// <summary>One open loan; ConvertedAmount is null when its currency has no rate.</summary>
public sealed record ObligationRemainingDto(
    Guid Id, string Name, Guid CreditorId, string CreditorName, Guid CurrencyId, decimal RemainingAmount, decimal? ConvertedAmount);

/// <summary>
/// Loans summary in the primary-wallet currency (ADR-0010 §3, §7). Since debts were merged into funds
/// (B13; open question 5, variant A) only the loans block is left: funds with a creditor are shown on the
/// funds page. Latest known rates; items without a rate are left out of the total and listed in MissingRates.
/// </summary>
public sealed record DebtsSummaryReportDto(
    Guid CurrencyId,
    decimal TotalLoanRemainingAmount,
    int LoanCount,
    IReadOnlyList<ObligationRemainingDto> Loans,
    DateOnly RatesAsOfDate,
    string RateSource,
    IReadOnlyList<AppliedRateDto> Rates,
    IReadOnlyList<MissingRateDto> MissingRates);

/// <summary>GET /reporting/debts-summary. Null — no primary wallet yet.</summary>
public sealed record GetDebtsSummaryQuery : IRequest<DebtsSummaryReportDto?>, IQuery<DebtsSummaryReportDto?>;

public sealed class GetDebtsSummaryQueryHandler(
    IWalletTotalsSource walletTotalsSource,
    IDebtObligationsLookup debtObligationsLookup,
    IExchangeRateLookup exchangeRateLookup,
    ICurrencyLookup currencyLookup,
    IBusinessDateProvider businessDateProvider) : IRequestHandler<GetDebtsSummaryQuery, DebtsSummaryReportDto?>
{
    public async Task<DebtsSummaryReportDto?> Handle(GetDebtsSummaryQuery request, CancellationToken cancellationToken)
    {
        var primary = (await walletTotalsSource.GetAllWithAccountsAsync(cancellationToken)).FirstOrDefault(w => w.IsPrimary);
        if (primary is null)
        {
            return null;
        }

        var converter = new LatestRateConverter(exchangeRateLookup, currencyLookup, primary.DisplayCurrencyId);
        var obligations = await debtObligationsLookup.ListOpenObligationsAsync(cancellationToken);

        var loans = new List<ObligationRemainingDto>();
        foreach (var o in obligations)
        {
            loans.Add(new ObligationRemainingDto(
                o.Id, o.Name, o.CreditorId, o.CreditorName, o.CurrencyId.Value, o.RemainingAmount,
                await converter.ConvertAsync(o.RemainingAmount, o.CurrencyId, cancellationToken)));
        }

        var today = (await businessDateProvider.GetAsync(cancellationToken)).Today;
        return new DebtsSummaryReportDto(
            primary.DisplayCurrencyId.Value,
            loans.Sum(l => l.ConvertedAmount ?? 0m),
            loans.Count,
            loans.OrderByDescending(l => l.ConvertedAmount ?? 0m).ThenBy(l => l.Name).ToList(),
            converter.RatesAsOfDate(today),
            LatestRateConverter.Source,
            converter.AppliedRates,
            await converter.MissingRatesAsync(cancellationToken));
    }
}
