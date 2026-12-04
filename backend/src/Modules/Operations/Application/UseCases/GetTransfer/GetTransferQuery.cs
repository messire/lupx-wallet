using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Operations.Application;

/// <summary>GET /transfers/{id} (docs/api/openapi.yaml): the transaction of kind Transfer with this id.</summary>
public sealed record GetTransferQuery(Guid Id) : IRequest<TransferDto?>, IQuery<TransferDto?>;

public sealed class GetTransferQueryHandler(IOperationRepository repository) : IRequestHandler<GetTransferQuery, TransferDto?>
{
    public async Task<TransferDto?> Handle(GetTransferQuery request, CancellationToken cancellationToken)
    {
        var operation = await repository.GetByIdAsync(new OperationId(request.Id), cancellationToken);
        return operation is { IsTransfer: true } ? TransferDto.FromDomain(operation) : null;
    }
}
