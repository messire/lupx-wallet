using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Application;

/// <summary>
/// Consumer-owned port (ADR-0001 §2, way d; ADR-0012 М10, К2 = Б; ADR-0013 §3): reserves of active funds per
/// account, in the account currency, and the free funds computed from them. The expense spill takes from other accounts
/// only their free funds (balance − reserves). Declared here because Funds.Application references Operations.Application — a direct
/// reference back would form a cycle. Exactly one implementation is expected — Funds.Infrastructure (W1).
/// An empty implementation list is a DI configuration error, not "nothing reserved".
/// </summary>
public interface IAccountReservedAmountSource
{
    /// <summary>Reserved amount per requested account; accounts without a reserve may be omitted (= 0).</summary>
    Task<IReadOnlyDictionary<AccountId, decimal>> GetReservedAsync(
        IReadOnlyCollection<AccountId> accountIds, CancellationToken cancellationToken);

    /// <summary>
    /// Free funds per given account (balance − reserves, in the account currency; may be negative) for the balances passed
    /// by the caller (e.g. with the effect of an edited operation taken out). Computed by the single calculator of
    /// Funds.Application (ReservationCoverage, #174 R2) so that Operations keeps no copy of the rule.
    /// </summary>
    Task<IReadOnlyDictionary<AccountId, decimal>> GetFreeAsync(
        IReadOnlyDictionary<AccountId, decimal> balances, CancellationToken cancellationToken);
}
