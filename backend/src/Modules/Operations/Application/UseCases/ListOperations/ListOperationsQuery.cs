using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Operations.Application;

public sealed record OperationPageDto(IReadOnlyList<OperationDto> Data, string? NextCursor, bool HasMore);

/// <summary>
/// UC-11/UC-12/UC-16 list (docs/api/openapi.yaml: GET /operations): transactions of every kind, a transfer as one row.
/// <see cref="IncludeTypeDescendants"/> with <see cref="OperationTypeId"/> — the transactions of the whole branch of the
/// type (ADR-0018 §2); otherwise only of the type itself. <see cref="Search"/> (issue #130) — a case-insensitive substring
/// of the description, combined with every other filter, applied before pagination.
/// </summary>
public sealed record ListOperationsQuery(
    Guid? WalletId,
    Guid? OperationTypeId,
    DateOnly? DateFrom,
    DateOnly? DateTo,
    string? Cursor,
    int Limit,
    Guid? AccountId = null,
    OperationKind? Kind = null,
    bool IncludeTypeDescendants = false,
    string? Search = null) : IRequest<OperationPageDto>, IQuery<OperationPageDto>;

public sealed class ListOperationsQueryHandler(IOperationRepository repository, IOperationTypeTreeLookup operationTypeTree)
    : IRequestHandler<ListOperationsQuery, OperationPageDto>
{
    public async Task<OperationPageDto> Handle(ListOperationsQuery request, CancellationToken cancellationToken)
    {
        var cursor = OperationCursor.TryDecode(request.Cursor);
        var limit = Math.Clamp(request.Limit <= 0 ? 20 : request.Limit, 1, 100);

        var filter = new OperationListFilter(
            request.WalletId is { } w ? new WalletId(w) : null,
            request.OperationTypeId is { } ot ? new OperationTypeId(ot) : null,
            request.DateFrom,
            request.DateTo,
            request.AccountId is { } a ? new AccountId(a) : null,
            request.Kind,
            request.IncludeTypeDescendants && request.OperationTypeId is { } root
                ? await operationTypeTree.GetBranchIdsAsync(new OperationTypeId(root), cancellationToken)
                : null,
            string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim());

        var page = await repository.ListAsync(filter, cursor, limit, cancellationToken);

        var items = page.Items.Select(OperationDto.FromDomain).ToList();
        var nextCursor = page.Items.Count > 0 ? OperationCursor.Of(page.Items[^1]).Encode() : null;

        return new OperationPageDto(items, page.HasMore ? nextCursor : null, page.HasMore);
    }
}
