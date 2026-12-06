namespace LupexWallet.Funds.Api;

// DTOs of docs/api/openapi.yaml, tag Funds (schemas Fund, FundAllocation, FundSpending, FundCreateRequest,
// FundUpdateRequest, FundAllocationRequest, FundSpendingCreateRequest, WalletReservation, FundPage).
// Amounts are strings (ADR-0005).

public sealed record MoneyResponse(string Amount, Guid CurrencyId);

/// <summary>Amount and Deficit — in the account currency; ConvertedAmount — in the fund currency, null without a rate.</summary>
public sealed record FundAllocationResponse(
    Guid WalletId, Guid AccountId, MoneyResponse Amount, MoneyResponse? ConvertedAmount, MoneyResponse Deficit);

/// <summary>Amount — in the operation currency; ConvertedAmount — in the fund currency, null without a rate.</summary>
public sealed record FundSpendingResponse(
    Guid OperationId,
    Guid WalletId,
    Guid AccountId,
    MoneyResponse Amount,
    string? ManualRate,
    MoneyResponse? ConvertedAmount,
    DateOnly SpendingDate,
    bool IsCounted);

public sealed record FundResponse(
    Guid Id,
    string Name,
    Guid CurrencyId,
    MoneyResponse TargetAmount,
    MoneyResponse Reserved,
    MoneyResponse Spent,
    string Progress,
    MoneyResponse Remaining,
    MoneyResponse ToReserve,
    MoneyResponse Deficit,
    bool IsReached,
    string? CreditorName,
    DateOnly? StartDate,
    Guid? LinkedLoanId,
    string Status,
    bool HasAllocationHistory,
    bool HasSpendings,
    IReadOnlyList<FundAllocationResponse> Allocations,
    IReadOnlyList<FundSpendingResponse> Spendings,
    DateOnly? RatesAsOfDate,
    IReadOnlyList<Guid> MissingRateCurrencyIds,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ClosedAt);

public sealed record CursorPageMeta(string? NextCursor, bool HasMore);

public sealed record FundPageResponse(IReadOnlyList<FundResponse> Data, CursorPageMeta Pagination);

/// <summary>Amounts are nullable so a missing field is answered with 400, not read as zero.</summary>
public sealed record FundCreateRequest(
    string? Name, decimal? TargetAmount, Guid CurrencyId, string? CreditorName, DateOnly? StartDate, Guid? LinkedLoanId);

/// <summary>PATCH /funds/{id}: all fields are passed in full (like WalletUpdateRequest).</summary>
public sealed record FundUpdateRequest(
    string? Name, decimal? TargetAmount, Guid CurrencyId, string? CreditorName, DateOnly? StartDate, Guid? LinkedLoanId);

/// <summary>
/// The account (required; issue #46, Р3 — the deprecated walletId form of ADR-0013 §10 is removed) and the amount in the
/// account currency. Nullable fields so a missing value is answered with 400.
/// </summary>
public sealed record FundAllocationRequest(Guid? AccountId, decimal? Amount);

/// <summary>
/// POST /funds/{id}/spendings — the body of the former debt repayment; fields are nullable to answer a missing one with
/// 400. Stage 2 (ADR-0012 М8): CurrencyId (default — the fund currency), ManualRate (units of the fund currency per one
/// unit of the spending currency), Parts (explicit spill parts, as in OperationCreateRequest).
/// </summary>
public sealed record FundSpendingCreateRequest(
    Guid? WalletId,
    Guid? OperationTypeId,
    decimal? Amount,
    DateOnly? SpendingDate,
    Guid? CurrencyId = null,
    decimal? ManualRate = null,
    IReadOnlyList<OperationPartRequest>? Parts = null);

/// <summary>OperationPartRequest of openapi.yaml: Amount in the account currency, CoveredAmount in the operation currency.</summary>
public sealed record OperationPartRequest(Guid? AccountId, decimal? Amount, decimal? CoveredAmount);

/// <summary>Amounts of one account, in the account currency.</summary>
public sealed record AccountReservationResponse(
    Guid AccountId,
    Guid CurrencyId,
    bool IsArchived,
    MoneyResponse Balance,
    MoneyResponse Reserved,
    MoneyResponse Free,
    MoneyResponse Deficit);

/// <summary>Wallet amounts — in the display currency (CurrencyId) at the current rates; per account — in the account currency.</summary>
public sealed record WalletReservationResponse(
    Guid WalletId,
    Guid CurrencyId,
    MoneyResponse Balance,
    MoneyResponse Reserved,
    MoneyResponse Free,
    MoneyResponse Deficit,
    IReadOnlyList<AccountReservationResponse> Accounts,
    DateOnly? RatesAsOfDate,
    IReadOnlyList<Guid> ExcludedAccountIds);

/// <summary>Schema FundReservePlan (ADR-0017 §14): Amount — in the account currency; WalletId — null if the account was deleted.</summary>
public sealed record FundReservePlanResponse(
    Guid Id,
    Guid FundId,
    Guid AccountId,
    Guid? WalletId,
    MoneyResponse Amount,
    string Frequency,
    DateOnly StartDate,
    DateOnly? EndDate,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>Schema FundReservePlanRequest (POST and PATCH, in full); nullable so a missing field is answered with 400.</summary>
public sealed record FundReservePlanRequest(Guid? AccountId, decimal? Amount, string? Frequency, DateOnly? StartDate, DateOnly? EndDate);
