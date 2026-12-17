using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Operations.Application;

/// <summary>
/// Issue #130 (docs/api/openapi.yaml: GET /operations/description-suggestions): descriptions already used in operations
/// of one operation type (the category chosen in the form), for autosuggest. Distinct case-insensitively, filtered by a
/// case-insensitive substring of <see cref="Query"/>, those starting with it first, then the most recently used.
/// Soft-deleted operations are not a source. Nothing is stored; free input does not need a suggestion.
/// </summary>
/// <param name="Limit">1..<see cref="MaxLimit"/>; anything else — <see cref="DefaultLimit"/>.</param>
public sealed record GetDescriptionSuggestionsQuery(Guid OperationTypeId, string? Query, int Limit = GetDescriptionSuggestionsQuery.DefaultLimit)
    : IRequest<IReadOnlyList<string>>, IQuery<IReadOnlyList<string>>
{
    public const int DefaultLimit = 10;
    public const int MaxLimit = 20;
}

public sealed class GetDescriptionSuggestionsQueryHandler(IOperationRepository repository)
    : IRequestHandler<GetDescriptionSuggestionsQuery, IReadOnlyList<string>>
{
    public Task<IReadOnlyList<string>> Handle(GetDescriptionSuggestionsQuery request, CancellationToken cancellationToken)
    {
        var limit = request.Limit is >= 1 and <= GetDescriptionSuggestionsQuery.MaxLimit
            ? request.Limit
            : GetDescriptionSuggestionsQuery.DefaultLimit;
        var query = string.IsNullOrWhiteSpace(request.Query) ? null : request.Query.Trim();
        return repository.GetDescriptionSuggestionsAsync(new OperationTypeId(request.OperationTypeId), query, limit, cancellationToken);
    }
}
