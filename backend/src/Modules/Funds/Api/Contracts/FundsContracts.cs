namespace LupexWallet.Funds.Api;

// DTOs of docs/api/openapi.yaml, tag Funds (schemas Fund, FundAllocation, FundSpending, FundCreateRequest,
// FundUpdateRequest, FundAllocationRequest, FundSpendingCreateRequest, WalletReservation, FundPage).
// Amounts are strings (ADR-0005).

public sealed record MoneyResponse(string Amount, Guid CurrencyId);

/// <summary>
/// A reserve position (#157): Id — stable; AccountId null — the whole wallet. Amount and Deficit — in the position currency;
/// ConvertedAmount — in the fund currency, null without a rate. Coverage and MissingRates — the current coverage of ADR-0032 §3 (#158).
/// </summary>
public sealed record FundAllocationResponse(
    Guid Id, Guid WalletId, Guid? AccountId, MoneyResponse Amount, MoneyResponse? ConvertedAmount, MoneyResponse Deficit)
{
    public IReadOnlyList<FundAllocationCoverageResponse> Coverage { get; init; } = [];

    public IReadOnlyList<MissingRateResponse> MissingRates { get; init; } = [];
}

/// <summary>A covered part: Amount in the account currency, PositionAmount in the position currency (#158).</summary>
public sealed record FundAllocationCoverageResponse(Guid AccountId, MoneyResponse Amount, MoneyResponse PositionAmount);

/// <summary>A pair without a current rate and the amount (in the "from" currency) it leaves unvalued (ADR-0032 §3, #158).</summary>
public sealed record MissingRateResponse(Guid FromCurrencyId, Guid ToCurrencyId, MoneyResponse Amount);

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
    DateTimeOffset? ClosedAt)
{
    // ---- ADR-0020 §4 ----
    public MoneyResponse Covered { get; init; } = null!;
    public DateOnly? TargetDate { get; init; }
    public int Priority { get; init; }

    // ---- #125 ----
    public string Kind { get; init; } = "Unclassified";
    public bool IsOverdue { get; init; }
    public bool InDebtQueue { get; init; }
}

public sealed record CursorPageMeta(string? NextCursor, bool HasMore);

public sealed record FundPageResponse(IReadOnlyList<FundResponse> Data, CursorPageMeta Pagination);

/// <summary>
/// Amounts are nullable so a missing field is answered with 400, not read as zero. TargetDate, Priority (default 0). #139: the removed
/// strategy fields (strategy, contribution) of an old client are ignored.
/// </summary>
public sealed record FundCreateRequest(
    string? Name,
    decimal? TargetAmount,
    Guid CurrencyId,
    string? CreditorName,
    DateOnly? StartDate,
    Guid? LinkedLoanId,
    DateOnly? TargetDate = null,
    int? Priority = null,
    string? Kind = null);

/// <summary>PATCH /funds/{id}: an absent targetDate, priority or creditorName keeps the stored value (critic M8).</summary>
public sealed record FundUpdateRequest(
    string? Name,
    decimal? TargetAmount,
    Guid CurrencyId,
    string? CreditorName,
    DateOnly? StartDate,
    Guid? LinkedLoanId,
    DateOnly? TargetDate = null,
    int? Priority = null,
    string? Kind = null);

/// <summary>
/// POST /funds/{id}/reserve and /release (nullable fields so a missing value is answered with 400). The legacy body —
/// AccountId and Amount in the account currency (issue #46, Р3) — keeps working. #161 (ADR-0032 §2, §4): a reserve may name
/// WalletId and CurrencyId — without AccountId it is a position of the whole wallet, with AccountId an addressed position in
/// CurrencyId (default — the account currency); a release may name AllocationId — that position, in its own currency.
/// </summary>
public sealed record FundAllocationRequest(
    Guid? AccountId,
    decimal? Amount,
    Guid? WalletId = null,
    Guid? CurrencyId = null,
    Guid? AllocationId = null);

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
    IReadOnlyList<OperationPartRequest>? Parts = null,
    string? Description = null);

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
    IReadOnlyList<Guid> ExcludedAccountIds)
{
    /// <summary>Uncovered rest of the general positions, in the wallet currency; included in Reserved and Deficit (#158).</summary>
    public MoneyResponse? GeneralDeficit { get; init; }

    public IReadOnlyList<MissingRateResponse> MissingRates { get; init; } = [];
}
