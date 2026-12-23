using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.ExchangeRates.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.ExchangeRates.Infrastructure;

/// <summary>
/// Handler of <see cref="SetManualExchangeRateCommand"/> (#142, ADR-0031); in Infrastructure and registered manually, like the
/// other writing handlers of the module (IDomainEventDispatcher). Without a date it writes the latest quote of the stored
/// pair, with a date — the history row of that date; both are marked manual. The rate service is not called.
/// </summary>
public sealed class SetManualExchangeRateCommandHandler(
    ILatestExchangeRateRepository latestRepository,
    IHistoricalExchangeRateRepository historicalRepository,
    IExchangeRatesUnitOfWork unitOfWork,
    IWalletCurrencySet walletCurrencySet,
    ICurrencyLookup currencyLookup,
    IBusinessDateProvider businessDateProvider,
    TimeProvider timeProvider,
    IDomainEventDispatcher eventDispatcher)
    : IRequestHandler<SetManualExchangeRateCommand, SetManualExchangeRateResult>
{
    public async Task<SetManualExchangeRateResult> Handle(SetManualExchangeRateCommand request, CancellationToken cancellationToken)
    {
        SetManualExchangeRateResult Fail(SetManualExchangeRateStatus status, string error) =>
            SetManualExchangeRateResult.Fail(status, error, request);

        if (request.FromCurrencyId == request.ToCurrencyId)
        {
            return Fail(SetManualExchangeRateStatus.Invalid, "Курс между одинаковыми валютами не задаётся.");
        }

        if (request.Rate <= 0m)
        {
            return Fail(SetManualExchangeRateStatus.Invalid, "Курс должен быть больше нуля.");
        }

        var today = (await businessDateProvider.GetAsync(cancellationToken)).Today;
        if (request.Date is { } requested && requested > today)
        {
            return Fail(SetManualExchangeRateStatus.Invalid, "Дата курса не может быть позже сегодняшней.");
        }

        var from = new CurrencyId(request.FromCurrencyId);
        var to = new CurrencyId(request.ToCurrencyId);
        var currencies = await currencyLookup.GetAllAsync(cancellationToken);
        if (currencies.All(c => c.Id != from) || currencies.All(c => c.Id != to))
        {
            return Fail(SetManualExchangeRateStatus.Invalid, "Валюта курса не найдена среди активных валют.");
        }

        if (await walletCurrencySet.GetPrimaryCurrencyIdAsync(cancellationToken) is not { } primary)
        {
            return Fail(SetManualExchangeRateStatus.Conflict, "Нет основного кошелька: курсы хранятся к его валюте.");
        }

        var leg = ManualExchangeRatePolicy.Resolve(
            from, to, request.Rate, primary,
            from == primary ? null : await StoredRateAsync(from, primary, request.Date, cancellationToken),
            to == primary ? null : await StoredRateAsync(to, primary, request.Date, cancellationToken));
        if (leg is null)
        {
            var primaryCode = currencies.First(c => c.Id == primary).Code;
            return Fail(
                SetManualExchangeRateStatus.Conflict,
                $"Курсы хранятся к основной валюте {primaryCode}: сначала укажите курс одной из валют пары к {primaryCode}.");
        }

        var value = new ExchangeRateValue(leg.Rate);
        var now = timeProvider.GetUtcNow();
        if (request.Date is { } date)
        {
            var stored = (await historicalRepository.GetRangeAsync(leg.FromCurrencyId, primary, date, date, cancellationToken)).SingleOrDefault();
            if (stored is null)
            {
                historicalRepository.Add(HistoricalExchangeRate.CreateManual(leg.FromCurrencyId, primary, date, value, now));
            }
            else
            {
                stored.SetManualRate(value, now);
            }
        }
        else
        {
            var stored = await latestRepository.FindAsync(leg.FromCurrencyId, primary, cancellationToken);
            if (stored is null)
            {
                latestRepository.Add(ExchangeRateQuote.CreateManual(leg.FromCurrencyId, primary, value, now));
            }
            else
            {
                stored.SetManualRate(value, now);
            }

            // The valuations of a day read the history first and take the latest quote only when it is newer: a row of today
            // already stored would keep hiding the rate just entered, so it follows the latest quote.
            var storedToday = (await historicalRepository.GetRangeAsync(leg.FromCurrencyId, primary, today, today, cancellationToken)).SingleOrDefault();
            storedToday?.SetManualRate(value, now);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await eventDispatcher.DispatchAsync(
            [new ExchangeRateSetManually(now, leg.FromCurrencyId, primary, leg.Rate, request.Date)], cancellationToken);

        return new SetManualExchangeRateResult(
            SetManualExchangeRateStatus.Saved, null, request.FromCurrencyId, request.ToCurrencyId, request.Rate, request.Date,
            leg.FromCurrencyId.Value, primary.Value, leg.Rate);
    }

    /// <summary>The stored rate currency → primary: of the date or the closest earlier one, or the latest quote without a date.</summary>
    private async Task<decimal?> StoredRateAsync(CurrencyId currency, CurrencyId primary, DateOnly? date, CancellationToken cancellationToken) =>
        date is { } d
            ? (await historicalRepository.FindClosestBeforeAsync(currency, primary, d, cancellationToken))?.Rate.Rate
            : (await latestRepository.FindAsync(currency, primary, cancellationToken))?.Rate.Rate;
}
