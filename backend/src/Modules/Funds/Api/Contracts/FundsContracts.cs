namespace LupexWallet.Funds.Api;

// DTOs of docs/api/openapi.yaml, tag Funds (schemas Fund, FundAllocation, FundSpending, FundCreateRequest,
// FundUpdateRequest, FundAllocationRequest, FundSpendingCreateRequest, WalletReservation, FundPage).
// Amounts are strings (ADR-0005).

public sealed record MoneyResponse(string Amount, Guid CurrencyId);

public sealed record FundAllocationResponse(Guid WalletId, MoneyResponse Amount, MoneyResponse Deficit);

public sealed record FundSpendingResponse(Guid OperationId, Guid WalletId, MoneyResponse Amount, DateOnly SpendingDate, bool IsCounted);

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

public sealed record FundAllocationRequest(Guid WalletId, decimal? Amount);

/// <summary>POST /funds/{id}/spendings — the body of the former debt repayment; fields are nullable to answer a missing one with 400.</summary>
public sealed record FundSpendingCreateRequest(Guid? WalletId, Guid? OperationTypeId, decimal? Amount, DateOnly? SpendingDate);

public sealed record WalletReservationResponse(
    Guid WalletId,
    Guid CurrencyId,
    MoneyResponse Balance,
    MoneyResponse Reserved,
    MoneyResponse Free,
    MoneyResponse Deficit);
