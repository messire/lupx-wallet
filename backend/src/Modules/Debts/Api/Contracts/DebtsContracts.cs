namespace LupexWallet.Debts.Api;

// DTOs per docs/api/openapi.yaml (tags Creditors, Loans: Creditor, Loan and their requests/pages).
// Amounts in responses are strings (ADR-0005); requests accept strings or numbers (web JSON defaults).

public sealed record CursorPageMeta(string? NextCursor, bool HasMore);

public sealed record MoneyResponse(string Amount, Guid CurrencyId);

public sealed record CreditorResponse(Guid Id, string Name, bool IsActive);
public sealed record CreditorCreateRequest(string Name);
public sealed record CreditorUpdateRequest(string Name);
public sealed record CreditorPageResponse(IReadOnlyList<CreditorResponse> Data, CursorPageMeta Pagination);

/// <summary>Payment of openapi.yaml: keyed by operationId (issue #46 — no id of its own).</summary>
public sealed record PaymentResponse(
    Guid OperationId, Guid WalletId, MoneyResponse Amount, DateOnly PaymentDate,
    bool IsCounted, bool IsOperationDeleted, DateTimeOffset CreatedAt);

/// <summary>
/// Nullable fields so a missing value is answered with 400, not read as zero/default. Parts — explicit spill parts
/// from other accounts (ADR-0012 М7, К9), as in OperationCreateRequest.
/// </summary>
public sealed record PaymentCreateRequest(
    Guid? WalletId, Guid? OperationTypeId, decimal? Amount, DateOnly? PaymentDate, IReadOnlyList<OperationPartRequest>? Parts = null);

/// <summary>OperationPartRequest of openapi.yaml: Amount in the account currency, CoveredAmount in the operation currency.</summary>
public sealed record OperationPartRequest(Guid? AccountId, decimal? Amount, decimal? CoveredAmount);

public sealed record LoanScheduleItemResponse(
    DateOnly DueDate, MoneyResponse Amount, MoneyResponse PaidAmount, MoneyResponse OutstandingAmount, string Status);

public sealed record LoanResponse(
    Guid Id, Guid CreditorId, string Name, Guid CurrencyId,
    MoneyResponse AmountToRepay, MoneyResponse PaidAmount, MoneyResponse RemainingAmount, MoneyResponse ScheduledAmount,
    DateOnly StartDate, string Status, LoanScheduleItemResponse? NextPayment,
    IReadOnlyList<LoanScheduleItemResponse> Schedule, IReadOnlyList<PaymentResponse> Payments,
    DateTimeOffset? CancelledAt, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    Guid? DefaultWalletId, Guid? ExpenseOperationTypeId);

/// <summary>R1b (ADR-0020 §2): defaultWalletId and expenseOperationTypeId are optional; null/absent — not set.</summary>
public sealed record LoanCreateRequest(
    Guid? CreditorId, string? Name, Guid? CurrencyId, decimal? AmountToRepay, DateOnly? StartDate,
    Guid? DefaultWalletId = null, Guid? ExpenseOperationTypeId = null);

/// <summary>All fields in full (PATCH convention): an absent defaultWalletId/expenseOperationTypeId clears it.</summary>
public sealed record LoanUpdateRequest(
    Guid? CreditorId, string? Name, decimal? AmountToRepay, DateOnly? StartDate,
    Guid? DefaultWalletId = null, Guid? ExpenseOperationTypeId = null);
public sealed record LoanPageResponse(IReadOnlyList<LoanResponse> Data, CursorPageMeta Pagination);

public sealed record LoanScheduleItemRequest(DateOnly? DueDate, decimal? Amount);
public sealed record LoanScheduleReplaceRequest(IReadOnlyList<LoanScheduleItemRequest>? Items);
public sealed record LoanScheduleGenerateRequest(DateOnly? FirstPaymentDate, int? NumberOfPayments);
