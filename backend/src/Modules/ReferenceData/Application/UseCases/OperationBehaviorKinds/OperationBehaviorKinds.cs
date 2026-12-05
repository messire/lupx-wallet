using LupexWallet.ReferenceData.Domain;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.ReferenceData.Application;

/// <summary>An element of the computed list of operation type behaviors (ADR-0014 §2): code and display name.</summary>
public sealed record OperationBehaviorKindDto(OperationKind Code, string Name);

/// <summary>Read-only computed list: Income, Expense, DeltaAdjustment — no table and no ids (ADR-0014 §2).</summary>
public sealed record ListOperationBehaviorKindsQuery : IRequest<IReadOnlyList<OperationBehaviorKindDto>>, IQuery<IReadOnlyList<OperationBehaviorKindDto>>;

public sealed class ListOperationBehaviorKindsQueryHandler
    : IRequestHandler<ListOperationBehaviorKindsQuery, IReadOnlyList<OperationBehaviorKindDto>>
{
    public Task<IReadOnlyList<OperationBehaviorKindDto>> Handle(
        ListOperationBehaviorKindsQuery request, CancellationToken cancellationToken)
    {
        IReadOnlyList<OperationBehaviorKindDto> kinds = OperationTypeBehaviors.All
            .Select(x => new OperationBehaviorKindDto(x.Code, x.Name))
            .ToList();
        return Task.FromResult(kinds);
    }
}
