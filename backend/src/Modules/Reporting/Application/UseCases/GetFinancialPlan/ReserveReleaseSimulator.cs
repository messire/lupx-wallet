using LupexWallet.SharedKernel;

namespace LupexWallet.Reporting.Application;

/// <summary>A virtual allocation of a fund on an account, in the account currency.</summary>
public sealed record ReserveAllocationState(FundId FundId, AccountId AccountId, DateTime FundCreatedAt, decimal Amount);

/// <summary>
/// A planned (forecast) reserve of a fund on an account from <paramref name="Date"/> on, in the account currency — the covered
/// part of a reserve plan occurrence (#95). It never changes the real allocations; it only becomes releasable from its date.
/// </summary>
public sealed record ReserveTopUp(FundId FundId, AccountId AccountId, DateTime FundCreatedAt, DateOnly Date, decimal Amount);

/// <summary>
/// A forecast payment with a known debited account and linked funds (ADR-0017 §7). <paramref name="Amount"/>
/// is unsigned, in the account currency.
/// </summary>
public sealed record ReserveReleaseRequest(string Key, DateOnly ProjectionDate, AccountId AccountId, decimal Amount, IReadOnlyList<FundId> FundIds);

public sealed record ReserveRelease(FundId FundId, AccountId AccountId, decimal Amount);

public sealed record ReserveReleaseOutcome(string Key, DateOnly ProjectionDate, IReadOnlyList<ReserveRelease> Releases)
{
    public decimal Released => Releases.Sum(r => r.Amount);
}

public sealed record ReserveReleaseSimulation(IReadOnlyList<ReserveReleaseOutcome> Outcomes, IReadOnlyList<ReserveAllocationState> RemainingAllocations)
{
    public decimal RemainingReserved => RemainingAllocations.Sum(a => a.Amount);
}

/// <summary>
/// Pure sequential release of reserves by forecast payments (ADR-0017 §7), the forecast counterpart of
/// ReleaseLinkedReserveCommand: payments in ProjectionDate order (stable for equal dates); per payment the
/// linked funds oldest-first (CreatedAt); each release is not more than the rest of the payment and not more
/// than the rest of the virtual allocation of that fund on that account, so one reserve is never released twice
/// (reserve 400, payments 300 and 300 → 300 and 100). Allocations themselves are not changed.
/// <para>
/// Since R1b (ADR-0020 §2, ADR-0022) a forecast payment has a known account when its plan or loan names a wallet
/// that has an account in the payment currency; FinancialPlanCalculator then uses this function (status <c>Released</c>).
/// </para>
/// </summary>
public static class ReserveReleaseSimulator
{
    public static ReserveReleaseSimulation Simulate(
        IReadOnlyList<ReserveAllocationState> allocations, IReadOnlyList<ReserveReleaseRequest> payments) =>
        Simulate(allocations, [], payments);

    /// <summary>
    /// The chronological simulation (#95, replaces the «current allocations only» limit of ADR-0022 §3): reserve, release and
    /// cash by date, fund and account. Before each payment (in ProjectionDate order) the planned reserves dated on or before its
    /// date are added to the releasable rest of their fund on their account; a reserve dated after the payment is not
    /// releasable by it. Each release is still bounded by the rest of the payment and by what is reserved (real + planned and
    /// covered) of that fund on that account and not released yet — a reserve is never released twice.
    /// </summary>
    public static ReserveReleaseSimulation Simulate(
        IReadOnlyList<ReserveAllocationState> allocations,
        IReadOnlyList<ReserveTopUp> topUps,
        IReadOnlyList<ReserveReleaseRequest> payments)
    {
        var remaining = allocations
            .GroupBy(a => (a.FundId, a.AccountId))
            .ToDictionary(g => g.Key, g => g.First() with { Amount = g.Sum(a => a.Amount) });
        var outcomes = new List<ReserveReleaseOutcome>();
        var pendingTopUps = new Queue<ReserveTopUp>(topUps.Where(t => t.Amount > 0m).OrderBy(t => t.Date));

        foreach (var payment in payments.Select((p, i) => (p, i)).OrderBy(x => x.p.ProjectionDate).ThenBy(x => x.i).Select(x => x.p))
        {
            while (pendingTopUps.TryPeek(out var topUp) && topUp.Date <= payment.ProjectionDate)
            {
                pendingTopUps.Dequeue();
                var key = (topUp.FundId, topUp.AccountId);
                remaining[key] = remaining.TryGetValue(key, out var current)
                    ? current with { Amount = current.Amount + topUp.Amount }
                    : new ReserveAllocationState(topUp.FundId, topUp.AccountId, topUp.FundCreatedAt, topUp.Amount);
            }

            if (payment.Amount < 0m)
            {
                throw new ArgumentException("A payment amount is unsigned.", nameof(payments));
            }

            var left = payment.Amount;
            var releases = new List<ReserveRelease>();
            var funds = payment.FundIds
                .Distinct()
                .Select(f => remaining.TryGetValue((f, payment.AccountId), out var a) ? a : null)
                .OfType<ReserveAllocationState>()
                .OrderBy(a => a.FundCreatedAt);

            foreach (var allocation in funds)
            {
                if (left <= 0m)
                {
                    break;
                }

                var current = remaining[(allocation.FundId, allocation.AccountId)];
                var release = Math.Min(left, current.Amount);
                if (release <= 0m)
                {
                    continue;
                }

                remaining[(current.FundId, current.AccountId)] = current with { Amount = current.Amount - release };
                releases.Add(new ReserveRelease(current.FundId, current.AccountId, release));
                left -= release;
            }

            outcomes.Add(new ReserveReleaseOutcome(payment.Key, payment.ProjectionDate, releases));
        }

        return new ReserveReleaseSimulation(
            outcomes,
            remaining.Values.ToList());
    }
}
