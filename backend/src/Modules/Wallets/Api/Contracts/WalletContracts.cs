namespace LupexWallet.Wallets.Api;

// DTO по контракту docs/api/openapi.yaml (схемы Wallet, WalletCreateRequest, WalletPage, Money).

public sealed record MoneyResponse(string Amount, Guid CurrencyId);

/// <summary>
/// Schema Wallet (stage 2, ADR-0012 §1, ADR-0013 §4). CurrentBalance — the wallet balance in the display currency.
/// The deprecated single-account fields currencyId/initialBalance are removed (ADR-0014 §7, ADR-0013 §10):
/// currencies and initial balances are per account (Accounts).
/// </summary>
public sealed record WalletResponse(
    Guid Id,
    string Name,
    Guid WalletTypeId,
    string? PurposeDescription,
    Guid DisplayCurrencyId,
    Guid PrimaryAccountId,
    DateOnly AccountingStartDate,
    MoneyResponse CurrentBalance,
    DateOnly? BalanceRatesAsOfDate,
    IReadOnlyList<Guid> ExcludedAccountIds,
    IReadOnlyList<AccountResponse> Accounts,
    bool IncludeInTotal,
    bool IsPrimary,
    bool IsArchived,
    int DisplayOrder,
    string? Color,
    string? Icon,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>Schema Account (ADR-0012 §1, К8).</summary>
public sealed record AccountResponse(
    Guid Id,
    Guid WalletId,
    Guid CurrencyId,
    MoneyResponse InitialBalance,
    MoneyResponse CurrentBalance,
    DateOnly AccountingStartDate,
    bool HasHistory,
    bool IsArchived,
    DateTimeOffset CreatedAt);

/// <summary>Schema AccountCreateRequest: currency by code (activated like on wallet creation); start date defaults to today (К4).</summary>
public sealed record AccountCreateRequest(
    string CurrencyCode,
    decimal InitialBalanceAmount,
    DateOnly? AccountingStartDate);

/// <summary>CurrencyCode: an active or available currency; an available inactive one becomes active (ADR-0004 §7).</summary>
public sealed record WalletCreateRequest(
    string Name,
    Guid WalletTypeId,
    string CurrencyCode,
    decimal InitialBalanceAmount,
    DateOnly AccountingStartDate,
    string? PurposeDescription,
    bool? IncludeInTotal,
    int? DisplayOrder,
    string? Color,
    string? Icon);

public sealed record CursorPageMeta(string? NextCursor, bool HasMore);

public sealed record WalletPageResponse(IReadOnlyList<WalletResponse> Data, CursorPageMeta Pagination);

/// <summary>UC-02 (PATCH /wallets/{id}) — not a partial merge despite PATCH: all fields are passed in full (see UpdateWalletCommand). IncludeInTotal is ignored (stays true) for the primary wallet (Q8). PrimaryAccountId — optional, null keeps the primary account (ADR-0032 §1); DisplayCurrencyId — deprecated, means "make the active account of this currency primary".</summary>
public sealed record WalletUpdateRequest(
    string Name,
    Guid WalletTypeId,
    string? PurposeDescription,
    bool IncludeInTotal,
    int DisplayOrder,
    string? Color,
    string? Icon,
    Guid? DisplayCurrencyId = null,
    Guid? PrimaryAccountId = null);
