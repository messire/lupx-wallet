using LupexWallet.Wallets.Domain;

namespace LupexWallet.Wallets.Application;

/// <summary>
/// Wallet read model (docs/api/openapi.yaml, schema Wallet; ADR-0013 §4, §10). CurrentBalanceAmount is the
/// sum of all accounts (archived included, К8) in the display currency at the latest known rates; accounts
/// without a rate are left out and listed in ExcludedAccountIds. CurrencyId and InitialBalanceAmount are the
/// deprecated pre-stage-2 fields: CurrencyId = DisplayCurrencyId, InitialBalanceAmount = the initial balance of
/// the account in the display currency, 0 when there is none.
/// </summary>
public sealed record WalletDto(
    Guid Id,
    string Name,
    Guid WalletTypeId,
    string? PurposeDescription,
    Guid DisplayCurrencyId,
    decimal InitialBalanceAmount,
    DateOnly AccountingStartDate,
    decimal CurrentBalanceAmount,
    DateOnly? BalanceRatesAsOfDate,
    IReadOnlyList<Guid> ExcludedAccountIds,
    IReadOnlyList<AccountDto> Accounts,
    bool IncludeInTotal,
    bool IsPrimary,
    bool IsArchived,
    int DisplayOrder,
    string? Color,
    string? Icon,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    /// <summary>Deprecated (stage 2): equals <see cref="DisplayCurrencyId"/>.</summary>
    public Guid CurrencyId => DisplayCurrencyId;
}

/// <summary>Account read model (docs/api/openapi.yaml, schema Account).</summary>
public sealed record AccountDto(
    Guid Id,
    Guid WalletId,
    Guid CurrencyId,
    decimal InitialBalanceAmount,
    decimal CurrentBalanceAmount,
    DateOnly AccountingStartDate,
    bool HasHistory,
    bool IsArchived,
    DateTimeOffset CreatedAt)
{
    public static AccountDto FromDomain(Account account, bool hasHistory) => new(
        account.Id.Value,
        account.WalletId.Value,
        account.CurrencyId.Value,
        account.InitialBalance.Amount,
        account.CurrentBalance.Amount,
        account.AccountingStartDate,
        hasHistory,
        account.IsArchived,
        account.CreatedAt);
}
