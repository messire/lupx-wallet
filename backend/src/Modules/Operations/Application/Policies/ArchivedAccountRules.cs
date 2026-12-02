using LupexWallet.Wallets.Application;

namespace LupexWallet.Operations.Application;

/// <summary>
/// Rules for archived accounts (К8; К10 — owner's answer «Б», docs/PROGRESS.md, «Этап 2»), kept in one place so that
/// they are easy to change:
/// <list type="bullet">
/// <item>an operation or a transfer leg written to an archived account (the account of its currency — there is never a
/// second one, М1) returns the account from the archive;</item>
/// <item>archived accounts do not take part in the spill of an expense (neither computed nor explicit parts);</item>
/// <item>restoring a deleted operation or editing an operation that stays on its account does not unarchive it
/// (nothing new lands on the account).</item>
/// </list>
/// Unarchiving goes through <see cref="IWalletBalanceGateway.EnsureAccountAsync"/>: for К10 «Б» it returns the account of
/// the currency active again (the closest existing port member; ADR-0013 §3).
/// </summary>
public static class ArchivedAccountRules
{
    /// <summary>Whether the account can give money to the spill of an expense.</summary>
    public static bool CanSpillFrom(AccountBalanceInfo account) => !account.IsArchived;

    /// <summary>A new operation or transfer leg lands on <paramref name="account"/>: returns it, unarchived if it was archived.</summary>
    public static async Task<AccountBalanceInfo> PrepareForNewEntryAsync(
        IWalletBalanceGateway gateway, AccountBalanceInfo account, CancellationToken cancellationToken)
    {
        if (!account.IsArchived)
        {
            return account;
        }

        return await gateway.EnsureAccountAsync(account.WalletId, account.CurrencyId, cancellationToken);
    }
}
