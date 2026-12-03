namespace LupexWallet.BalanceHistory.Api;

// DTO по контракту docs/api/openapi.yaml (схемы BalanceSnapshot, BalanceSnapshotPage,
// WalletDisplayBalancePoint, WalletDisplayBalancePointPage, Money).

public sealed record MoneyResponse(string Amount, Guid CurrencyId);

public sealed record CursorPageMeta(string? NextCursor, bool HasMore);

/// <summary>A snapshot or balance of one account (accountId set; ratesAsOfDate/excludedAccountIds are wallet-only and omitted).</summary>
public sealed record BalanceSnapshotResponse(Guid WalletId, Guid? AccountId, DateOnly Date, MoneyResponse Balance);

/// <summary>The wallet balance in its display currency (GET …/balance without accountId): accountId = null.</summary>
public sealed record WalletBalanceResponse(
    Guid WalletId, Guid? AccountId, DateOnly Date, MoneyResponse Balance, DateOnly? RatesAsOfDate, IReadOnlyList<Guid> ExcludedAccountIds);

public sealed record BalanceSnapshotPageResponse(IReadOnlyList<BalanceSnapshotResponse> Data, CursorPageMeta Pagination);

public sealed record WalletDisplayBalancePointResponse(
    DateOnly Date, MoneyResponse Balance, DateOnly? RatesAsOfDate, IReadOnlyList<Guid> ExcludedAccountIds);

public sealed record WalletDisplayBalancePointPageResponse(
    Guid WalletId, Guid DisplayCurrencyId, IReadOnlyList<WalletDisplayBalancePointResponse> Data, CursorPageMeta Pagination);
