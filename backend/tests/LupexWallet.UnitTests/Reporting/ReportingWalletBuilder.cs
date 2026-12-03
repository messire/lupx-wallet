using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// Builds the stage-2 view of IWalletTotalsSource.GetAllWithAccountsAsync (ADR-0013 §3) for Reporting
/// unit tests. A single-account wallet reuses the wallet id as the account id (migrated wallet, ADR-0013 §2).
/// </summary>
internal static class ReportingWalletBuilder
{
    public static AccountTotalInfo Account(CurrencyId currency, decimal balance, bool archived = false, AccountId? id = null) =>
        new(id ?? AccountId.New(), currency, balance, archived);

    public static WalletAccountsTotalInfo Wallet(
        WalletId id, CurrencyId displayCurrency, bool includeInTotal, bool isPrimary, params AccountTotalInfo[] accounts) =>
        new(id, displayCurrency, includeInTotal, isPrimary, IsArchived: false, accounts);

    /// <summary>A migrated single-account wallet: account id = wallet id, display currency = account currency.</summary>
    public static WalletAccountsTotalInfo SingleAccountWallet(
        WalletId id, CurrencyId currency, decimal balance, bool includeInTotal, bool isPrimary) =>
        Wallet(id, currency, includeInTotal, isPrimary, Account(currency, balance, id: AccountId.OfMigratedWallet(id)));
}
