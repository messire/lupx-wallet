using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Read-only port published by Funds for Reporting (ADR-0017 §8, §14; ADR-0020 §2, §4 — R3; ADR-0001 §2, way c): the open
/// occurrences of the reserve schedules of the active funds — manual reserve plans and automatic strategies, with their
/// execution state. The schedule rule stays in Funds (Funds.Domain.FundContributionSchedule); a closed fund gives no
/// occurrences. Coverage, shortfall, the Surplus amount and the account's availability in a scope are decided by the consumer.
/// </summary>
public interface IFundReservePlansSource
{
    /// <summary>
    /// Occurrences still expected on or after <paramref name="from"/> (the business date asOf of the consumer) up to
    /// <paramref name="to"/> (empty when from &gt; to): executed parts are left out, an open remainder of an earlier
    /// occurrence is dated <paramref name="from"/>. Ordered by date, then priority (higher first), then fund id and
    /// schedule id. A fixed number of queries.
    /// </summary>
    Task<IReadOnlyList<FundReserveOccurrence>> ListReserveOccurrencesAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>
    /// R5 (ADR-0020 §5–6): the executed contributions (fact of the plan/fact matrix) of every fund, closed ones included, whose
    /// occurrence date is in [<paramref name="from"/>, <paramref name="to"/>]: one row per execution record with a positive
    /// executed amount, in the account currency. One query.
    /// </summary>
    Task<IReadOnlyList<FundContributionFact>> ListContributionFactsAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);
}

/// <summary>An executed contribution: the fund, the occurrence date (key), the account and its currency, the executed amount.</summary>
public sealed record FundContributionFact(FundId FundId, DateOnly OriginalDate, AccountId AccountId, CurrencyId CurrencyId, decimal ExecutedAmount);

/// <param name="ReservePlanId">Schedule id of the occurrence key: the reserve plan, or the fund itself for a strategy.</param>
/// <param name="AccountId">
/// The account: of the plan (also a deleted or archived one), or the active account of the strategy's wallet + currency;
/// null — the strategy has no such account (the consumer treats it as unavailable).
/// </param>
/// <param name="WalletId">Wallet of the account; null if the account was deleted.</param>
/// <param name="AccountCurrencyId">Currency of the account (= of <paramref name="Amount"/>).</param>
/// <param name="Date">Where the forecast puts it: the original date, or asOf for an open remainder of an earlier one.</param>
/// <param name="Amount">
/// What is still expected, in the account currency; null for a Surplus occurrence (the consumer computes it) or when the
/// amount of an automatic strategy needs a missing rate (the consumer marks the reserve as partial).
/// </param>
public sealed record FundReserveOccurrence(
    Guid ReservePlanId,
    FundId FundId,
    CurrencyId FundCurrencyId,
    AccountId? AccountId,
    WalletId? WalletId,
    CurrencyId AccountCurrencyId,
    DateOnly Date,
    decimal? Amount,
    DateTimeOffset PlanCreatedAt)
{
    /// <summary>R3 key: revision and original date (with <see cref="ReservePlanId"/>).</summary>
    public int Revision { get; init; } = 1;

    public DateOnly OriginalDate { get; init; }

    /// <summary>The occurrence belongs to the fund's automatic strategy (schedule id = fund id), not to a manual plan.</summary>
    public bool IsStrategy { get; init; }

    /// <summary>The fund's strategy name: Manual, Fixed, Deadline or Surplus.</summary>
    public string Strategy { get; init; } = "Manual";

    public int Priority { get; init; }

    public bool IsSurplus { get; init; }

    /// <summary>The occurrence of a legacy plan on the release date, not reconciled yet (the consumer marks it partial).</summary>
    public bool NeedsReconciliation { get; init; }

    /// <summary>Already executed part of the occurrence (account currency).</summary>
    public decimal ExecutedAmount { get; init; }

    /// <summary>Planned, NeedsReconciliation or PartiallyExecuted (open occurrences only).</summary>
    public string Status { get; init; } = "Planned";
}
