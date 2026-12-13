using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Debts.Application;

/// <summary>
/// Operation facts behind linked payments and fund spendings, read through Operations' port (ADR-0010 §3). Amounts,
/// dates, wallets and statuses are derived from them on every read instead of being copied or synced by events: a
/// soft-deleted operation stops counting, a restored one counts again, an edited amount is picked up as is. Issue #46
/// (ADR-0014 §4): an expense is a transaction of kind Expense — never "a negative delta"; a delta adjustment, a transfer
/// or a stated-balance correction is not an expense whatever its sign.
/// </summary>
public sealed class PaymentFacts(IReadOnlyDictionary<OperationId, OperationFact> facts)
{
    public static readonly PaymentFacts Empty = new(new Dictionary<OperationId, OperationFact>());

    public OperationFact? Find(OperationId operationId) => facts.GetValueOrDefault(operationId);

    /// <summary>The operation exists, is not deleted and is an expense (<c>Kind == Expense</c>, ADR-0014 §4).</summary>
    public bool IsLiveExpense(OperationId operationId) =>
        Find(operationId) is { IsDeleted: false, Kind: OperationKind.Expense };

    /// <summary>
    /// A payment counts while its operation exists, is not deleted, is still an expense and is still in the obligation's
    /// currency.
    /// </summary>
    public bool IsCounted(OperationId operationId, CurrencyId currencyId) =>
        IsLiveExpense(operationId) && Find(operationId)!.CurrencyId == currencyId;

    public decimal CountedAmount(OperationId operationId, CurrencyId currencyId) =>
        IsCounted(operationId, currencyId) ? Find(operationId)!.Amount : 0m;

    public decimal CountedTotal(IEnumerable<OperationId> operationIds, CurrencyId currencyId) =>
        operationIds.Sum(id => CountedAmount(id, currencyId));

    /// <summary>
    /// What the operation takes from each account it touches, in the account currency, positive: its postings with a
    /// negative amount (ADR-0014 §4; ADR-0012 §2, ADR-0013 §5 — account C and the accounts of its spill). Used to release
    /// fund reserves per account (B9). Empty for an unknown operation.
    /// </summary>
    public IReadOnlyList<AccountShare> AccountShares(OperationId operationId) =>
        Find(operationId) is { } fact ? AccountShare.Of(fact.Postings) : [];
}

/// <summary>What an expense takes from one account, in the account currency (positive).</summary>
public sealed record AccountShare(AccountId AccountId, decimal Amount)
{
    public static IReadOnlyList<AccountShare> Of(OperationFact fact) => Of(fact.Postings);

    /// <summary>Shares of a just recorded operation: its postings with a negative amount.</summary>
    public static IReadOnlyList<AccountShare> Of(RecordedOperation operation) => Of(operation.Postings);

    /// <summary>
    /// Postings with a negative amount, per account in the order of the postings (account C first), amounts negated.
    /// A posting of 0 (account C of an expense fully covered by other accounts) takes nothing.
    /// </summary>
    public static IReadOnlyList<AccountShare> Of(IReadOnlyList<PostingFact> postings)
    {
        var result = new List<AccountShare>();
        foreach (var posting in postings.Where(p => p.Amount < 0m))
        {
            var existing = result.FindIndex(s => s.AccountId == posting.AccountId);
            if (existing >= 0)
            {
                result[existing] = result[existing] with { Amount = result[existing].Amount - posting.Amount };
            }
            else
            {
                result.Add(new AccountShare(posting.AccountId, -posting.Amount));
            }
        }

        return result;
    }
}

public sealed class PaymentFactsReader(IOperationFactsLookup lookup, IBusinessDateProvider businessDateProvider)
{
    /// <summary>The business date (ADR-0020 §1): «overdue» schedule items are those before today in the user's zone.</summary>
    public async Task<DateOnly> TodayAsync(CancellationToken cancellationToken) =>
        (await businessDateProvider.GetAsync(cancellationToken)).Today;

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
