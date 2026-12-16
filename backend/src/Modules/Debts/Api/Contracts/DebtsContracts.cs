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

/// <param name="Position">Item key with the loan (ADR-0026 §4).</param>
/// <param name="ChangeAmountUnavailableReason">ItemPaid | ItemExecuted | LoanCancelled | LoanRepaid; null — the amount can be changed.</param>
/// <param name="IsExecuted">ADR-0026 §10: executed item (status Paid, settled at creation without payments).</param>
public sealed record LoanScheduleItemResponse(
    int Position, DateOnly DueDate, MoneyResponse Amount, MoneyResponse PaidAmount, MoneyResponse OutstandingAmount, string Status,
    bool CanChangeAmount, string? ChangeAmountUnavailableReason, bool IsExecuted);

public sealed record LoanResponse(
    Guid Id, Guid CreditorId, string Name, Guid CurrencyId,
    MoneyResponse AmountToRepay, MoneyResponse PaidAmount, MoneyResponse RemainingAmount, MoneyResponse ScheduledAmount,
    DateOnly StartDate, string Status, LoanScheduleItemResponse? NextPayment,
    IReadOnlyList<LoanScheduleItemResponse> Schedule, IReadOnlyList<PaymentResponse> Payments,
    DateTimeOffset? CancelledAt, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    Guid? DefaultWalletId, Guid? ExpenseOperationTypeId,
    string ScheduleRevision, bool IsLegacy, string? LegacyKind, MoneyResponse ExecutedAmount);

/// <summary>
/// ADR-0026 §2: the loan is created with its schedule from the monthly payment, the first date and exactly one of
/// numberOfPayments / lastPaymentDate. amountToRepay is not accepted (it is Σ schedule). R1b: wallet and expense type optional.
/// </summary>
public sealed record LoanCreateRequest(
    Guid? CreditorId, string? Name, Guid? CurrencyId,
    decimal? MonthlyPaymentAmount, DateOnly? FirstPaymentDate, int? NumberOfPayments = null, DateOnly? LastPaymentDate = null,
    Guid? DefaultWalletId = null, Guid? ExpenseOperationTypeId = null, decimal? AmountToRepay = null);

/// <summary>Schedule terms (ADR-0026 §2): preview of a new schedule, «fill the schedule» of a legacy loan.</summary>
public sealed record LoanScheduleTermsRequest(
    decimal? MonthlyPaymentAmount, DateOnly? FirstPaymentDate, int? NumberOfPayments = null, DateOnly? LastPaymentDate = null);

/// <summary>Details only, all fields in full (PATCH convention): an absent defaultWalletId/expenseOperationTypeId clears it; startDate absent — unchanged.</summary>
public sealed record LoanUpdateRequest(
    Guid? CreditorId, string? Name, DateOnly? StartDate = null,
    Guid? DefaultWalletId = null, Guid? ExpenseOperationTypeId = null, decimal? AmountToRepay = null);
public sealed record LoanPageResponse(IReadOnlyList<LoanResponse> Data, CursorPageMeta Pagination);

/// <summary>Position null — a new item (ADR-0026 §5).</summary>
public sealed record LoanScheduleItemRequest(DateOnly? DueDate, decimal? Amount, int? Position = null);
public sealed record LoanScheduleReplaceRequest(
    IReadOnlyList<LoanScheduleItemRequest>? Items, string? ExpectedRevision = null, bool AcceptLegacyReconciliation = false);

/// <summary>«Fill the schedule» of a legacy loan with an empty schedule (ADR-0026 §7).</summary>
public sealed record LoanScheduleGenerateRequest(
    decimal? MonthlyPaymentAmount, DateOnly? FirstPaymentDate, int? NumberOfPayments = null, DateOnly? LastPaymentDate = null,
    string? ExpectedRevision = null, bool AcceptLegacyReconciliation = false);

/// <summary>ADR-0026 §3: scope Single | ThisAndFollowing; expectedRevision is required for the write, not for the preview.</summary>
public sealed record LoanScheduleAmountChangeRequest(
    decimal? Amount, string? Scope, string? ExpectedRevision = null, bool AcceptLegacyReconciliation = false);

public sealed record LoanScheduleTotalsResponse(
    MoneyResponse AmountToRepay, MoneyResponse ScheduledAmount, MoneyResponse PaidAmount, MoneyResponse RemainingAmount,
    MoneyResponse ExecutedAmount);

public sealed record LoanScheduleChangeRowResponse(
    int Position, DateOnly? OldDueDate, MoneyResponse? OldAmount, DateOnly? NewDueDate, MoneyResponse? NewAmount,
    MoneyResponse PaidAmount, string? Status, bool Affected, bool IsExecuted);

public sealed record LoanScheduleChangePreviewResponse(
    Guid LoanId, string Kind, string ScheduleRevision, bool IsLegacy, string? LegacyKind, bool RequiresLegacyReconciliation,
    int AffectedCount, int ExcludedPaidCount, LoanScheduleTotalsResponse Before, LoanScheduleTotalsResponse After,
    IReadOnlyList<LoanScheduleChangeRowResponse> Rows);

/// <param name="IsExecuted">ADR-0026 §10: due before the business date — stored executed at creation.</param>
public sealed record LoanSchedulePreviewItemResponse(int Position, DateOnly DueDate, string Amount, bool IsExecuted);

/// <param name="ExecutedCount">ADR-0026 §10: items stored executed at creation (due before the business date).</param>
/// <param name="RemainingAmount">Total − executed: the remaining amount right after creation.</param>
public sealed record LoanSchedulePreviewResponse(
    IReadOnlyList<LoanSchedulePreviewItemResponse> Items, int NumberOfPayments, DateOnly FirstPaymentDate, DateOnly LastPaymentDate,
    string TotalAmount, int ExecutedCount, string ExecutedAmount, string RemainingAmount);
