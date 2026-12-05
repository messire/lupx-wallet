using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Operations.Application;

/// <summary>
/// GET /operations/{id} (docs/api/openapi.yaml): a transaction of any kind. The id of a former transfer leg (before
/// issue #46) resolves to its transfer through the id of the posting (ADR-0014 §5).
/// </summary>
public sealed record GetOperationQuery(Guid Id) : IRequest<OperationDto?>, IQuery<OperationDto?>;

public sealed class GetOperationQueryHandler(IOperationRepository repository) : IRequestHandler<GetOperationQuery, OperationDto?>
{
    public async Task<OperationDto?> Handle(GetOperationQuery request, CancellationToken cancellationToken)
    {
        var operation = await repository.GetByIdAsync(new OperationId(request.Id), cancellationToken)
            ?? await repository.FindByTransferPostingIdAsync(request.Id, cancellationToken);
        return operation is null ? null : OperationDto.FromDomain(operation);
    }
}
