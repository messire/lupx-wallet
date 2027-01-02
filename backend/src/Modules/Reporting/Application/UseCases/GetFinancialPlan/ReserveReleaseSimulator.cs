using LupexWallet.Funds.Application;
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
/// #160: a forecast payment over the reserve positions (ADR-0032 §4): the wallet, the debited account and its currency, the unsigned
/// amount in that currency and the linked funds.
/// </summary>
public sealed record ForecastReleasePayment(
    string Key, DateOnly ProjectionDate, WalletId WalletId, AccountId AccountId, CurrencyId CurrencyId, decimal Amount, IReadOnlyList<FundId> FundIds);

/// <summary>
/// #160: the forecast release of one payment — the lines of <see cref="PaymentReleasePlanner.Plan"/> (position currency and the
/// account currency of the payment) or, with a needed rate missing, no line and the pairs with the amounts (an incomplete
/// estimate, never a false zero: the reserve stays).
/// </summary>
public sealed record ForecastReleaseOutcome(
    string Key, DateOnly ProjectionDate, IReadOnlyList<PlannedRelease> Releases, IReadOnlyList<MissingCoverageRate> MissingRates)
{
    public bool IsComplete => MissingRates.Count == 0;

    /// <summary>Released in the currency of the payment account (Σ SourceAmount).</summary>
    public decimal SourceReleased => Releases.Sum(r => r.SourceAmount);
}

/// <summary>#160: the outcomes of the forecast payments and the virtual positions left after them.</summary>
public sealed record ForecastReleaseSimulation(IReadOnlyList<ForecastReleaseOutcome> Outcomes, IReadOnlyList<ReleasableFund> RemainingFunds);

/// <summary>
/// Pure sequential release of reserves by forecast payments (ADR-0017 §7; ADR-0032 §4), the forecast counterpart of the fact:
/// payments in ProjectionDate order (stable for equal dates), each one planned by the single rule of a linked payment —
/// <see cref="PaymentReleasePlanner.Plan"/> (#160, contract #159/#160) — over the virtual positions left by the earlier payments,
/// so one reserve is never released twice (reserve 400, payments 300 and 300 → 300 and 100). The real positions are not changed.
/// </summary>
public static class ReserveReleaseSimulator
{
    /// <summary>A placeholder currency of the single-currency simulation (the amounts of one account or of one calculation currency).</summary>
    private static readonly CurrencyId SameCurrency = new(Guid.Empty);

    private static readonly WalletId SameWallet = new(Guid.Empty);

    /// <summary>
    /// #160: the forecast releases over the positions (addressed and whole-wallet, any currency) — payment by payment in date order,
    /// each through <see cref="PaymentReleasePlanner.Plan"/> with one share (the debited account) and <paramref name="rates"/> (one
    /// set of the plan, kind Current: a future date has no rate, ADR-0004). A payment whose plan misses a rate releases nothing and
    /// keeps the positions; its outcome names the pairs and the amounts.
    /// </summary>
    public static ForecastReleaseSimulation SimulatePayments(
        IReadOnlyList<ReleasableFund> funds, IReadOnlyList<ForecastReleasePayment> payments, ReleaseRates rates)
    {
        var state = funds.ToDictionary(f => f.FundId, f => f.Positions.ToDictionary(p => p.Id));
        var createdAt = funds.ToDictionary(f => f.FundId, f => f.CreatedAt);
        var outcomes = new List<ForecastReleaseOutcome>();
        foreach (var payment in payments.Select((p, i) => (p, i)).OrderBy(x => x.p.ProjectionDate).ThenBy(x => x.i).Select(x => x.p))
        {
            if (payment.Amount < 0m)
            {
                throw new ArgumentException("A payment amount is unsigned.", nameof(payments));
            }

            var linked = payment.FundIds
                .Distinct()
                .Where(state.ContainsKey)
                .Select(f => new ReleasableFund(f, createdAt[f], state[f].Values.ToList()))
                .ToList();
            var plan = payment.Amount == 0m || linked.Count == 0
                ? new PaymentReleasePlan([], [])
                : PaymentReleasePlanner.Plan(
                    new PaymentReleaseRequest(payment.WalletId, [new PaymentShare(payment.AccountId, payment.CurrencyId, payment.Amount)]),
                    linked,
                    rates);
            foreach (var release in plan.Releases)
            {
                var position = state[release.FundId][release.AllocationId];
                state[release.FundId][release.AllocationId] = position with { Amount = position.Amount - release.Amount };
            }

            outcomes.Add(new ForecastReleaseOutcome(payment.Key, payment.ProjectionDate, plan.Releases, plan.MissingRates));
        }

        return new ForecastReleaseSimulation(
            outcomes,
            funds.Select(f => f with { Positions = state[f.FundId].Values.ToList() }).ToList());
    }

    public static ReserveReleaseSimulation Simulate(
        IReadOnlyList<ReserveAllocationState> allocations, IReadOnlyList<ReserveReleaseRequest> payments) =>
        Simulate(allocations, [], payments);

    /// <summary>
    /// The single-currency simulation by (fund, account) (#95; the uncertain-release upper bound over one virtual account in the
    /// calculation currency): reserve, release and cash by date, fund and account. Before each payment (in ProjectionDate order) the
    /// planned reserves dated on or before its date are added to the releasable rest of their fund on their account; a reserve dated
    /// after the payment is not releasable by it. Each payment is planned by the same rule (<see cref="PaymentReleasePlanner.Plan"/>,
    /// #160): never more than the rest of the payment and than what is reserved of that fund on that account and not released yet.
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

            // One virtual position per (fund, account) in one placeholder currency: the planner's addressed step, no rate.
            var ids = new Dictionary<Guid, (FundId FundId, AccountId AccountId)>();
            var funds = payment.FundIds
                .Distinct()
                .Select(f => remaining.TryGetValue((f, payment.AccountId), out var a) ? a : null)
                .OfType<ReserveAllocationState>()
                .Select(a =>
                {
                    var id = new Guid(ids.Count + 1, 0, 0, new byte[8]);
                    ids[id] = (a.FundId, a.AccountId);
                    return new ReleasableFund(
                        a.FundId,
                        new DateTimeOffset(DateTime.SpecifyKind(a.FundCreatedAt, DateTimeKind.Utc)),
                        [new ReservePosition(id, a.FundId, SameWallet, a.AccountId, SameCurrency, a.Amount)]);
                })
                .ToList();
            var plan = funds.Count == 0 || payment.Amount == 0m
                ? new PaymentReleasePlan([], [])
                : PaymentReleasePlanner.Plan(
                    new PaymentReleaseRequest(SameWallet, [new PaymentShare(payment.AccountId, SameCurrency, payment.Amount)]),
                    funds,
                    ReleaseRates.None);

            var releases = new List<ReserveRelease>();
            foreach (var line in plan.Releases)
            {
                var key = ids[line.AllocationId];
                remaining[key] = remaining[key] with { Amount = remaining[key].Amount - line.Amount };
                releases.Add(new ReserveRelease(key.FundId, key.AccountId, line.Amount));
            }

            outcomes.Add(new ReserveReleaseOutcome(payment.Key, payment.ProjectionDate, releases));
        }

        return new ReserveReleaseSimulation(outcomes, remaining.Values.ToList());
    }
}
