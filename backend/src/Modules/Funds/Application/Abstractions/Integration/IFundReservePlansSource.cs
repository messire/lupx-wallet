using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Read-only port published by Funds for Reporting (ADR-0017 §8, §14; ADR-0001 §2, way c): occurrences of the reserve
/// plans of the active funds. The repetition rule stays in Funds (Funds.Domain.FundReservePlanSchedule); a closed fund
/// gives no occurrences. Coverage, shortfall and the account's availability are decided by the consumer.
/// </summary>
public interface IFundReservePlansSource
{
    /// <summary>
    /// Occurrences dated within [<paramref name="from"/>, <paramref name="to"/>] (empty when from &gt; to), ordered by
    /// <see cref="FundReserveOccurrence.Date"/>, then <see cref="FundReserveOccurrence.PlanCreatedAt"/>. A fixed number
    /// of queries.
    /// </summary>
    Task<IReadOnlyList<FundReserveOccurrence>> ListReserveOccurrencesAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);
}

/// <param name="WalletId">Wallet of the account; null if the account was deleted (the consumer treats it as unavailable).</param>
/// <param name="AccountCurrencyId">Currency of the account (= of <paramref name="Amount"/>), kept by the plan.</param>
/// <param name="Amount">The planned reserve, in the account currency.</param>
public sealed record FundReserveOccurrence(
    Guid ReservePlanId,
    FundId FundId,
    CurrencyId FundCurrencyId,
    AccountId AccountId,
    WalletId? WalletId,
    CurrencyId AccountCurrencyId,
    DateOnly Date,
    decimal Amount,
    DateTimeOffset PlanCreatedAt);
