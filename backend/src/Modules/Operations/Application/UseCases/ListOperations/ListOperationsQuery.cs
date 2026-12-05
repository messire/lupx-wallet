using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Operations.Application;

public sealed record OperationPageDto(IReadOnlyList<OperationDto> Data, string? NextCursor, bool HasMore);

/// <summary>UC-11/UC-12/UC-16 list (docs/api/openapi.yaml: GET /operations): transactions of every kind, a transfer as one row.</summary>
public sealed record ListOperationsQuery(
    Guid? WalletId,
    Guid? OperationTypeId,
    DateOnly? DateFrom,
    DateOnly? DateTo,
    string? Cursor,
    int Limit,
    Guid? AccountId = null,
    OperationKind? Kind = null) : IRequest<OperationPageDto>, IQuery<OperationPageDto>;

public sealed class ListOperationsQueryHandler(IOperationRepository repository) : IRequestHandler<ListOperationsQuery, OperationPageDto>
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
            request.Kind);

        var page = await repository.ListAsync(filter, cursor, limit, cancellationToken);

        var items = page.Items.Select(OperationDto.FromDomain).ToList();
        var nextCursor = page.Items.Count > 0 ? OperationCursor.Of(page.Items[^1]).Encode() : null;

        return new OperationPageDto(items, page.HasMore ? nextCursor : null, page.HasMore);
    }
}
