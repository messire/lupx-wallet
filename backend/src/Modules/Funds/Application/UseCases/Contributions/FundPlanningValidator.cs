using LupexWallet.Funds.Domain;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Funds.Application;

/// <summary>
/// The explicit account of an automatic strategy (ADR-0020 §2, §4: wallet + currency, no stored account id) must exist and
/// be able to take a reserve: unknown wallet or no account of the currency — 400; an archived account or wallet — 409 (as
/// a reserve plan). Checked when the strategy becomes automatic or its account changes.
/// </summary>
public sealed class FundPlanningValidator(IWalletBalanceGateway walletBalanceGateway)
{
    public async Task EnsureAccountAsync(FundPlanningValues planning, CancellationToken cancellationToken)
    {
        if (!planning.IsAutomatic)
        {
            return;
        }

        var accounts = await walletBalanceGateway.GetAccountsAsync(planning.ContributionWalletId!.Value, cancellationToken);
        if (accounts.Count == 0)
        {
            throw new FundWalletNotFoundException();
        }

        var account = accounts.FirstOrDefault(a => a.CurrencyId == planning.ContributionCurrencyId!.Value)
            ?? throw new FundContributionAccountNotFoundException();
        if (account.IsWalletArchived)
        {
            throw new FundWalletArchivedException();
        }

        if (account.IsArchived)
        {
            throw new FundAccountArchivedException();
        }
    }
}
