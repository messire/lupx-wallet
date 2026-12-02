using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Domain;

namespace LupexWallet.Wallets.Application;

/// <summary>
/// Builds <see cref="WalletDto"/>/<see cref="AccountDto"/> (ADR-0013 §4): the wallet balance in the display
/// currency through <see cref="IAccountBalanceConverter"/> (implemented by ExchangeRates.Infrastructure) and
/// "has history" of each account through <see cref="IAccountHistorySource"/> (Operations.Infrastructure).
/// Nothing is stored — the balance follows the rates without new operations (ADR-0012 "Последствия").
/// </summary>
public sealed class WalletViewBuilder(
    IAccountBalanceConverter balanceConverter,
    IEnumerable<IAccountHistorySource> historySources)
{
    public async Task<WalletDto> BuildAsync(Wallet wallet, CancellationToken cancellationToken) =>
        (await BuildManyAsync([wallet], cancellationToken))[0];

    /// <summary>
    /// Several wallets (GET /wallets): "has history" of all their accounts is read in one batch (review W3 R4), not
    /// per account.
    /// </summary>
    public async Task<IReadOnlyList<WalletDto>> BuildManyAsync(IReadOnlyList<Wallet> wallets, CancellationToken cancellationToken)
    {
        var withHistory = await historySources.GetAccountsWithHistoryAsync(
            wallets.SelectMany(w => w.Accounts).Select(a => a.Id).ToList(), cancellationToken);

        var result = new List<WalletDto>(wallets.Count);
        foreach (var wallet in wallets)
        {
            result.Add(await BuildAsync(wallet, withHistory, cancellationToken));
        }

        return result;
    }

    private async Task<WalletDto> BuildAsync(Wallet wallet, IReadOnlySet<AccountId> withHistory, CancellationToken cancellationToken)
    {
        var accounts = wallet.Accounts;

        var converted = await balanceConverter.ConvertLatestAsync(
            accounts.Select(a => new AccountAmount(a.Id, a.CurrencyId, a.CurrentBalance.Amount)).ToList(),
            wallet.DisplayCurrencyId,
            cancellationToken);

        var accountDtos = accounts.Select(a => AccountDto.FromDomain(a, withHistory.Contains(a.Id))).ToList();

        var displayCurrencyAccount = wallet.FindAccountByCurrency(wallet.DisplayCurrencyId);

        return new WalletDto(
            wallet.Id.Value,
            wallet.Name,
            wallet.WalletTypeId.Value,
            wallet.PurposeDescription,
            wallet.DisplayCurrencyId.Value,
            displayCurrencyAccount?.InitialBalance.Amount ?? 0m,
            wallet.AccountingStartDate,
            converted.Total,
            converted.RatesAsOfDate,
            converted.ExcludedAccountIds.Select(id => id.Value).ToList(),
            accountDtos,
            wallet.IncludeInTotal,
            wallet.IsPrimary,
            wallet.IsArchived,
            wallet.DisplayOrder,
            wallet.Color,
            wallet.Icon,
            wallet.CreatedAt,
            wallet.UpdatedAt);
    }

    public async Task<AccountDto> BuildAccountAsync(Account account, CancellationToken cancellationToken) =>
        AccountDto.FromDomain(account, await historySources.AnyHasHistoryAsync(account.Id, cancellationToken));
}
