using LupexWallet.SharedKernel;

namespace LupexWallet.BalanceHistory.Application;

/// <summary>
/// A narrow read-only contract published by the BalanceHistory module for Reporting
/// (historical total, UC-21). "Top-down" direction (see IWalletTotalsSource in
/// Wallets.Application) — owner-declared port, ADR-0001, §2, way c. Balances are returned in
/// the account's own currency (Reporting handles conversion to the primary currency).
/// </summary>
public interface IWalletBalanceOnDateLookup
{
    /// <summary>
    /// Stage 2 (ADR-0012, ADR-0013 §3): account balance on a date in the account currency, using the same
    /// algorithm as GET /wallets/{id}/balance?accountId=&amp;date= (a date before the account's accounting start
    /// date → 0, Q13/К4; otherwise the snapshot if materialized, or InitialBalance + the account's deltas,
    /// spill parts included). Null — account not found.
    /// </summary>
    Task<decimal?> GetAccountBalanceOnDateAsync(AccountId accountId, DateOnly date, CancellationToken cancellationToken);
}
