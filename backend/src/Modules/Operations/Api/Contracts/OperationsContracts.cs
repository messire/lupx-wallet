namespace LupexWallet.Operations.Api;

// DTO по контракту docs/api/openapi.yaml (схемы Operation, OperationPart, Transfer, Money, ExpenseSplit*, *CreateRequest/*Page).
// Суммы в запросах — decimal: веб-настройки System.Text.Json принимают и строку ("150.00"), как в контракте.

public sealed record MoneyResponse(string Amount, Guid CurrencyId);

public sealed record CursorPageMeta(string? NextCursor, bool HasMore);

/// <param name="Parts">Empty when only account C is touched; otherwise account C first, then the spill parts (ADR-0012 §2).</param>
public sealed record OperationResponse(
    Guid Id,
    Guid WalletId,
    Guid AccountId,
    Guid? OperationTypeId,
    MoneyResponse Amount,
    IReadOnlyList<OperationPartResponse> Parts,
    DateOnly OperationDate,
    string? AdjustmentMode,
    bool IsCorrection,
    MoneyResponse? StatedBalance,
    Guid? TransferId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    bool IsDeleted,
    DateTimeOffset? DeletedAt);

public sealed record OperationPartResponse(
    Guid AccountId, MoneyResponse Amount, MoneyResponse CoveredAmount, string Rate, bool IsManualRate);

public sealed record OperationPartRequest(Guid AccountId, decimal Amount, decimal CoveredAmount);

public sealed record OperationCreateRequest(
    Guid WalletId, Guid OperationTypeId, decimal Amount, DateOnly OperationDate, string? AdjustmentMode,
    Guid? CurrencyId = null, IReadOnlyList<OperationPartRequest>? Parts = null);

public sealed record OperationUpdateRequest(
    Guid WalletId, Guid OperationTypeId, decimal Amount, DateOnly OperationDate, string? AdjustmentMode,
    Guid? CurrencyId = null, IReadOnlyList<OperationPartRequest>? Parts = null);

/// <summary>
/// Nullable on purpose: "amount" is required by the contract, and a missing field must be answered with 400 instead of
/// silently stating a zero balance (the default of a non-nullable decimal).
/// </summary>
public sealed record StatedBalanceRequest(decimal? Amount);

public sealed record OperationPageResponse(IReadOnlyList<OperationResponse> Data, CursorPageMeta Pagination);

/// <param name="OperationDate">Optional date of the expense (review W3 N4): accounts whose accounting starts after it are not proposed.</param>
public sealed record ExpenseSplitRequest(
    Guid WalletId, Guid CurrencyId, decimal Amount, Guid? OperationId = null, DateOnly? OperationDate = null);

public sealed record ExpenseSplitProposalPartResponse(
    Guid? AccountId, Guid CurrencyId, MoneyResponse Amount, MoneyResponse CoveredAmount, string Rate, MoneyResponse Free);

public sealed record ExpenseSplitProposalResponse(
    Guid WalletId,
    MoneyResponse Amount,
    IReadOnlyList<ExpenseSplitProposalPartResponse> Parts,
    MoneyResponse UncoveredAmount,
    IReadOnlyList<Guid> AccountsWithoutRate,
    DateOnly? RatesAsOfDate);

public sealed record TransferResponse(
    Guid Id,
    Guid SourceWalletId,
    Guid TargetWalletId,
    Guid SourceAccountId,
    Guid TargetAccountId,
    Guid SourceOperationId,
    Guid TargetOperationId,
    MoneyResponse Amount,
    MoneyResponse TargetAmount,
    string Rate,
    DateOnly TransferDate,
    DateTimeOffset CreatedAt,
    bool IsDeleted,
    DateTimeOffset? DeletedAt);

/// <summary>Source: sourceAccountId (or deprecated sourceWalletId); target: targetAccountId, or targetWalletId + targetCurrencyId?.</summary>
public sealed record TransferCreateRequest(
    Guid? SourceWalletId,
    Guid? TargetWalletId,
    decimal Amount,
    DateOnly TransferDate,
    Guid? SourceAccountId = null,
    Guid? TargetAccountId = null,
    Guid? TargetCurrencyId = null,
    decimal? TargetAmount = null);

public sealed record TransferPageResponse(IReadOnlyList<TransferResponse> Data, CursorPageMeta Pagination);
