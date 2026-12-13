namespace LupexWallet.ReferenceData.Api;

// DTO по контракту docs/api/openapi.yaml (схемы ReferenceItem, OperationType, Currency,
// OperationBehaviorKind — вычисляемый список, ADR-0014 §2 — AvailableCurrency и их *CreateRequest/*Page варианты).

public sealed record CursorPageMeta(string? NextCursor, bool HasMore);

public sealed record ReferenceItemResponse(Guid Id, string Name, bool IsActive);
public sealed record ReferenceItemCreateRequest(string Name);
public sealed record ReferenceItemPageResponse(IReadOnlyList<ReferenceItemResponse> Data, CursorPageMeta Pagination);

/// <summary><see cref="BehaviorKind"/> — OperationTypeBehavior code (ADR-0014 §2); "Transfer" only on deactivated legacy types.</summary>
public sealed record OperationTypeResponse(
    Guid Id, string Name, string BehaviorKind, bool IsActive, Guid? ParentId, int SortOrder, string? Icon, string? Color);
public sealed record OperationTypeCreateRequest(string Name, string? BehaviorKind, Guid? ParentId = null, string? Icon = null, string? Color = null);

// ---- ADR-0018: дерево, перемещение, архив/восстановление, слияние ----
public sealed record OperationTypeTreeResponse(IReadOnlyList<OperationTypeResponse> Data);
public sealed record OperationTypeMoveRequest(Guid? ParentId, int Index);
public sealed record OperationTypeRestoreRequest(bool IncludeDescendants);
public sealed record OperationTypeMergeRequest(Guid TargetId);
public sealed record OperationTypeBudgetCategoryResponse(Guid Id, string Name);
public sealed record OperationTypeUsageResponse(
    int OperationCount, int DeletedOperationCount, int PlanCount, int ActivePlanCount, int ChildCount, int ActiveChildCount,
    OperationTypeBudgetCategoryResponse? BudgetCategory);
public sealed record OperationTypeBranchNodeResponse(Guid Id, string Name, string Path);
public sealed record OperationTypePlanRefResponse(Guid Id, string Name);
public sealed record OperationTypeArchivePreviewResponse(
    IReadOnlyList<OperationTypeBranchNodeResponse> Nodes, int ActivePlanCount, IReadOnlyList<OperationTypePlanRefResponse> Plans);
public sealed record OperationTypeMergeBudgetResponse(
    OperationTypeBudgetCategoryResponse? SourceCategory, OperationTypeBudgetCategoryResponse? TargetCategory, bool Conflict);
public sealed record OperationTypeMergePreviewResponse(
    OperationTypeResponse Source,
    OperationTypeResponse Target,
    IReadOnlyList<OperationTypeResponse> MovedChildren,
    int OperationCount,
    int DeletedOperationCount,
    int PlanCount,
    OperationTypeMergeBudgetResponse Budget,
    IReadOnlyList<string> NameConflicts,
    bool CanMerge,
    IReadOnlyList<string> BlockingReasons);
public sealed record OperationTypeMergeResponse(
    OperationTypeResponse Target, OperationTypeResponse ArchivedSource, int MovedOperations, int MovedPlans, int MovedChildren);
public sealed record OperationTypePageResponse(IReadOnlyList<OperationTypeResponse> Data, CursorPageMeta Pagination);

public sealed record CurrencyResponse(Guid Id, string Code, string Name);
public sealed record CurrencyCreateRequest(string Code);
public sealed record AvailableCurrencyResponse(string Code, string Name, bool IsActive);
public sealed record CurrencyPageResponse(IReadOnlyList<CurrencyResponse> Data, CursorPageMeta Pagination);

/// <summary>Element of the computed list GET /operation-behavior-kinds (ADR-0014 §2).</summary>
public sealed record OperationBehaviorKindResponse(string Code, string Name);

// ADR-0020 §1: user settings.
public sealed record UserSettingsResponse(string TimeZoneId, bool TimeZoneIsDefault, DateOnly BusinessDate, DateTimeOffset UpdatedAt);
public sealed record UserSettingsUpdateRequest(string? TimeZoneId);
