using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Debts.Application;

/// <summary>
/// Operation facts behind linked repayments/payments, read through Operations' port
/// (ADR-0010 §3). Amounts and statuses are derived from them on every read instead of being
/// synced by events: a soft-deleted operation stops counting, a restored one counts again, an
/// edited amount is picked up as is.
/// </summary>
public sealed class PaymentFacts(IReadOnlyDictionary<OperationId, OperationFact> facts)
{
    public static readonly PaymentFacts Empty = new(new Dictionary<OperationId, OperationFact>());

    public OperationFact? Find(OperationId operationId) => facts.GetValueOrDefault(operationId);

    /// <summary>
    /// The operation exists, is not deleted and is still an expense. Stage 2 (ADR-0012 §2): an expense fully covered
    /// by other accounts leaves account C untouched (AppliedDelta = 0) — its negative spill parts make it an expense.
    /// </summary>
    public bool IsLiveExpense(OperationId operationId) =>
        Find(operationId) is { IsDeleted: false } fact
        && (fact.AppliedDelta < 0m || (fact.Parts?.Any(p => p.Amount < 0m) ?? false));

    /// <summary>
    /// A payment counts while its operation exists, is not deleted, is still an expense
    /// (negative effect) and is still in the obligation's currency.
    /// </summary>
    public bool IsCounted(OperationId operationId, CurrencyId currencyId) =>
        IsLiveExpense(operationId) && Find(operationId)!.CurrencyId == currencyId;

    public decimal CountedAmount(OperationId operationId, CurrencyId currencyId) =>
        IsCounted(operationId, currencyId) ? Find(operationId)!.Amount : 0m;

    public decimal CountedTotal(IEnumerable<OperationId> operationIds, CurrencyId currencyId) =>
        operationIds.Sum(id => CountedAmount(id, currencyId));

    /// <summary>
    /// What the operation takes from each account it touches, in the account currency, positive (ADR-0012 §2,
    /// ADR-0013 §5: account C — its own share −AppliedDelta, other accounts — their spill parts). Used to release fund
    /// reserves per account (B9). An operation without AccountId (not filled before stage 2 W1) is attributed to the
    /// account of the migrated wallet (ADR-0013 §2: account id = wallet id). Empty for an unknown operation.
    /// </summary>
    public IReadOnlyList<AccountShare> AccountShares(OperationId operationId) =>
        Find(operationId) is { } fact ? AccountShare.Of(fact) : [];
}

/// <summary>What an expense takes from one account, in the account currency (positive).</summary>
public sealed record AccountShare(AccountId AccountId, decimal Amount)
{
    public static IReadOnlyList<AccountShare> Of(OperationFact fact) =>
        Of(fact.AccountId ?? AccountId.OfMigratedWallet(fact.WalletId), -fact.AppliedDelta, fact.Parts);

    /// <param name="ownShare">The share of account C, in its currency (positive for an expense).</param>
    public static IReadOnlyList<AccountShare> Of(AccountId accountId, decimal ownShare, IReadOnlyList<OperationPartFact>? parts)
    {
        var result = new List<AccountShare>();
        if (ownShare > 0m)
        {
            result.Add(new AccountShare(accountId, ownShare));
        }

        foreach (var part in parts ?? [])
        {
            // The API lists account C as the first part; the port lists only the other accounts — skip C either way.
            if (part.AccountId == accountId || part.Amount >= 0m)
            {
                continue;
            }

            var existing = result.FindIndex(s => s.AccountId == part.AccountId);
            if (existing >= 0)
            {
                result[existing] = result[existing] with { Amount = result[existing].Amount - part.Amount };
            }
            else
            {
                result.Add(new AccountShare(part.AccountId, -part.Amount));
            }
        }

        return result;
    }

    /// <summary>
    /// Shares of a just recorded operation (the port does not return AppliedDelta): account C keeps
    /// Amount − Σ CoveredAmount of the parts (ADR-0013 §5).
    /// </summary>
    public static IReadOnlyList<AccountShare> Of(RecordedOperation operation)
    {
        var accountId = operation.AccountId ?? AccountId.OfMigratedWallet(operation.WalletId);
        var covered = (operation.Parts ?? []).Where(p => p.AccountId != accountId).Sum(p => p.CoveredAmount);
        return Of(accountId, operation.Amount - covered, operation.Parts);
    }
}

public sealed class PaymentFactsReader(IOperationFactsLookup lookup)
{
    public async Task<PaymentFacts> ReadAsync(IEnumerable<OperationId> operationIds, CancellationToken cancellationToken)
    {
        var ids = operationIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return PaymentFacts.Empty;
        }

        var facts = await lookup.GetByIdsAsync(ids, cancellationToken);
        return new PaymentFacts(facts.ToDictionary(x => x.OperationId));
    }
}
