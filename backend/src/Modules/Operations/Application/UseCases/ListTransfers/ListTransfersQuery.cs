using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Operations.Application;

public sealed record TransferPageDto(IReadOnlyList<TransferDto> Data, string? NextCursor, bool HasMore);

/// <summary>
/// UC-16 list (docs/api/openapi.yaml: GET /transfers): transactions of kind Transfer (the same as
/// GET /operations?kind=Transfer), newest first; the wallet or account as source OR target.
/// </summary>
public sealed record ListTransfersQuery(Guid? WalletId, string? Cursor, int Limit, Guid? AccountId = null)
    : IRequest<TransferPageDto>, IQuery<TransferPageDto>;

public sealed class ListTransfersQueryHandler(IOperationRepository repository) : IRequestHandler<ListTransfersQuery, TransferPageDto>
{
    public async Task<TransferPageDto> Handle(ListTransfersQuery request, CancellationToken cancellationToken)
    {
        var cursor = OperationCursor.TryDecode(request.Cursor);
        var limit = Math.Clamp(request.Limit <= 0 ? 20 : request.Limit, 1, 100);

        var filter = new OperationListFilter(
            request.WalletId is { } w ? new WalletId(w) : null,
            OperationTypeId: null,
            DateFrom: null,
            DateTo: null,
            request.AccountId is { } a ? new AccountId(a) : null,
            OperationKind.Transfer);
        var page = await repository.ListAsync(filter, cursor, limit, cancellationToken);

        var items = page.Items.Select(TransferDto.FromDomain).ToList();
        var nextCursor = page.Items.Count > 0 ? OperationCursor.Of(page.Items[^1]).Encode() : null;

        return new TransferPageDto(items, page.HasMore ? nextCursor : null, page.HasMore);
    }
}
