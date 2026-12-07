using LupexWallet.SharedKernel;

namespace LupexWallet.Planning.Application;

/// <summary>
/// Read-only port published by Planning for Reporting's spending-plan read model (ADR-0019 §1, ADR-0001 way 3): the
/// parameters of non-deleted spending plans. Implemented in Planning.Infrastructure; one query per call.
/// </summary>
public interface ISpendingPlansSource
{
    /// <summary>All non-deleted plans (finished included).</summary>
    Task<IReadOnlyList<SpendingPlanParameters>> ListAsync(CancellationToken cancellationToken);

    /// <summary>The non-deleted plan, or null.</summary>
    Task<SpendingPlanParameters?> GetAsync(SpendingPlanId id, CancellationToken cancellationToken);
}

/// <summary>Parameters of a spending plan; empty id lists mean «all wallets» / «all expenses».</summary>
public sealed record SpendingPlanParameters(
    SpendingPlanId Id,
    string Name,
    CurrencyId CurrencyId,
    decimal Amount,
    DateOnly StartDate,
    DateOnly EndDate,
    DateOnly? FinishedOn,
    IReadOnlyList<Guid> WalletIds,
    IReadOnlyList<Guid> OperationTypeIds,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);
