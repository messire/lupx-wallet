using LupexWallet.Operations.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Operations.Infrastructure;

/// <summary>Facts of financial transactions for other modules (ADR-0014 §4): the kind and the postings, never a guessed sign.</summary>
public sealed class OperationFactsLookup(OperationsDbContext dbContext) : IOperationFactsLookup
{
    public async Task<IReadOnlyList<OperationFact>> GetByIdsAsync(
        IReadOnlyCollection<OperationId> operationIds, CancellationToken cancellationToken)
    {
        if (operationIds.Count == 0)
        {
            return [];
        }

        var ids = operationIds.ToList();
        var rows = await dbContext.Operations.AsNoTracking()
            .Where(x => ids.Contains(x.Id))
            .ToListAsync(cancellationToken);
        return rows.Select(ToFact).ToList();
    }

    public async Task<IReadOnlyList<OperationFact>> ListInRangeAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var rows = await dbContext.Operations.AsNoTracking()
            .Where(x => x.OperationDate >= from && x.OperationDate <= to && x.DeletedAt == null
                && (x.Kind == OperationKind.Income || x.Kind == OperationKind.Expense || x.Kind == OperationKind.DeltaAdjustment))
            .ToListAsync(cancellationToken);
        return rows.Select(ToFact).ToList();
    }

    internal static OperationFact ToFact(Operation x) => new(
        x.Id, x.Kind, x.OperationTypeId, x.Amount.Amount, x.CurrencyId, x.OperationDate, x.IsDeleted,
        x.Postings.Select(ToFact).ToList());

    internal static PostingFact ToFact(Posting p) => new(
        p.AccountId, p.WalletId, p.CurrencyId, p.Amount, p.Role, p.CoveredAmount, p.Rate, p.IsManualRate);
}
