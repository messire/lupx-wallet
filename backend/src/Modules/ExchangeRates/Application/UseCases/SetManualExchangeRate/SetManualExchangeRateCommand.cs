using MediatR;

namespace LupexWallet.ExchangeRates.Application;

/// <summary>
/// PUT /exchange-rates/manual (#142, ADR-0031): the user enters the rate of a pair — units of «to» per 1 unit of «from» — for
/// a date (the history) or without one (the latest rate). Rates are stored to the primary currency only (ADR-0004 §4), so a pair
/// that does not end in it is stored through its other leg (<see cref="ManualExchangeRatePolicy"/>). Entering a rate is not a
/// rate refresh: the rate service is not called and the daily countdown is not restarted.
///
/// Like RefreshExchangeRatesCommand it is not an <c>ICommand</c> and its handler lives in Infrastructure (it publishes
/// <c>ExchangeRateSetManually</c> through IDomainEventDispatcher); atomicity — one SaveChanges of the module's own DbContext.
/// </summary>
public sealed record SetManualExchangeRateCommand(Guid FromCurrencyId, Guid ToCurrencyId, decimal Rate, DateOnly? Date)
    : IRequest<SetManualExchangeRateResult>;

public enum SetManualExchangeRateStatus
{
    Saved,

    /// <summary>The request is wrong (400).</summary>
    Invalid,

    /// <summary>The rate cannot be stored in the current state: no primary wallet, or neither leg of the pair is known (409).</summary>
    Conflict,
}

/// <summary>The saved rate: the pair as entered and the stored pair (to the primary currency) it became.</summary>
public sealed record SetManualExchangeRateResult(
    SetManualExchangeRateStatus Status,
    string? Error,
    Guid FromCurrencyId,
    Guid ToCurrencyId,
    decimal Rate,
    DateOnly? Date,
    Guid StoredFromCurrencyId,
    Guid StoredToCurrencyId,
    decimal StoredRate)
{
    public static SetManualExchangeRateResult Fail(SetManualExchangeRateStatus status, string error, SetManualExchangeRateCommand command) =>
        new(status, error, command.FromCurrencyId, command.ToCurrencyId, command.Rate, command.Date, default, default, 0m);
}
