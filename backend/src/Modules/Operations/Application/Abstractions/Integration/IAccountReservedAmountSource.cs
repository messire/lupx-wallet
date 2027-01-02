using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Application;

/// <summary>
/// Consumer-owned port (ADR-0001 §2, way d; ADR-0012 М10, К2 = Б; ADR-0013 §3; ADR-0032 §3): the free part of each account
/// of a wallet after the coverage of the reserves of active funds. The expense spill takes from other accounts only their
/// free funds. Declared here because Funds.Application references Operations.Application — a direct reference back would
/// form a cycle. Exactly one implementation is expected — Funds.Infrastructure (W1). An empty implementation list is a DI
/// configuration error, not "nothing reserved".
/// </summary>
public interface IAccountReservedAmountSource
{
    /// <summary>
    /// Free funds per given account of <paramref name="walletId"/> (balance − covered reserves, in the account currency; may be
    /// negative) for the balances passed by the caller (e.g. with the effect of an edited operation taken out). Computed by the
    /// single coverage calculator of Funds.Application (ReservationCoverage.ForWallet, ADR-0032 §3, #158), so that Operations
    /// keeps no copy of the rule. An account whose free part cannot be proven (a needed rate is missing) is listed in
    /// <see cref="AccountFreeFunds.Unproven"/> — no automatic spill from it.
    /// </summary>
    Task<AccountFreeFunds> GetFreeAsync(
        WalletId walletId, IReadOnlyList<ReserveCoverageAccount> accounts, CancellationToken cancellationToken);
}

/// <summary>An account of the wallet for the coverage: balance in its currency; IsActive — the account and the wallet are not archived.</summary>
public sealed record ReserveCoverageAccount(AccountId AccountId, CurrencyId CurrencyId, decimal Balance, bool IsActive);

/// <summary>Free funds per account (account currency) and the accounts whose free part is not proven (a missing rate, ADR-0032 §3).</summary>
public sealed record AccountFreeFunds(IReadOnlyDictionary<AccountId, decimal> Free, IReadOnlySet<AccountId> Unproven);
