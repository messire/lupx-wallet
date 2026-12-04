namespace LupexWallet.ReferenceData.Api;

// DTO по контракту docs/api/openapi.yaml (схемы ReferenceItem, OperationType, Currency,
// OperationBehaviorKind — вычисляемый список, ADR-0014 §2 — AvailableCurrency и их *CreateRequest/*Page варианты).

public sealed record CursorPageMeta(string? NextCursor, bool HasMore);

public sealed record ReferenceItemResponse(Guid Id, string Name, bool IsActive);
public sealed record ReferenceItemCreateRequest(string Name);
public sealed record ReferenceItemPageResponse(IReadOnlyList<ReferenceItemResponse> Data, CursorPageMeta Pagination);

/// <summary><see cref="BehaviorKind"/> — OperationTypeBehavior code (ADR-0014 §2); "Transfer" only on deactivated legacy types.</summary>
public sealed record OperationTypeResponse(Guid Id, string Name, string BehaviorKind, bool IsActive);
public sealed record OperationTypeCreateRequest(string Name, string? BehaviorKind);
public sealed record OperationTypePageResponse(IReadOnlyList<OperationTypeResponse> Data, CursorPageMeta Pagination);

public sealed record CurrencyResponse(Guid Id, string Code, string Name);
public sealed record CurrencyCreateRequest(string Code);
public sealed record AvailableCurrencyResponse(string Code, string Name, bool IsActive);
public sealed record CurrencyPageResponse(IReadOnlyList<CurrencyResponse> Data, CursorPageMeta Pagination);

/// <summary>Element of the computed list GET /operation-behavior-kinds (ADR-0014 §2).</summary>
public sealed record OperationBehaviorKindResponse(string Code, string Name);
