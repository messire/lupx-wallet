using LupexWallet.SharedKernel;

namespace LupexWallet.Wallets.Application;

/// <summary>
/// Consumer-owned port (ADR-0001 §2, way d; ADR-0013 §4): converts account balances into the wallet's
/// display currency at the latest known rates (ADR-0012 §4), cross rates through the primary currency
/// included (§5). Declared here because Wallets.Application cannot reference ExchangeRates.Application
/// (ExchangeRates.Application → Wallets.Application, a direct reference would form a cycle). Exactly one
/// implementation is expected — ExchangeRates.Infrastructure (W1); reads the database only (ADR-0004 §8).
/// </summary>
public interface IAccountBalanceConverter
{
    /// <summary>
    /// Sum of <paramref name="amounts"/> in <paramref name="targetCurrencyId"/>. An amount whose currency has
    /// no known rate to the target is left out of the total and listed in <see cref="ConvertedAccountsTotal.ExcludedAccountIds"/>.
    /// </summary>
    Task<ConvertedAccountsTotal> ConvertLatestAsync(
        IReadOnlyList<AccountAmount> amounts, CurrencyId targetCurrencyId, CancellationToken cancellationToken);
}

public sealed record AccountAmount(AccountId AccountId, CurrencyId CurrencyId, decimal Amount);

/// <param name="RatesAsOfDate">The earliest date of the rates applied; null when no conversion was needed.</param>
public sealed record ConvertedAccountsTotal(
    decimal Total,
    DateOnly? RatesAsOfDate,
    IReadOnlyList<AccountId> ExcludedAccountIds);
