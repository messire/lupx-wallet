using LupexWallet.ExchangeRates.Application;
using LupexWallet.Funds.Application;
using LupexWallet.Operations.Application;
using LupexWallet.Planning.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Reporting.Application;

/// <summary>A wallet of the plan scope; a deleted wallet keeps its id, with no name (ADR-0019 §9).</summary>
public sealed record SpendingPlanScopeWallet(Guid Id, string? Name, bool IsDeleted);

/// <summary>An operation type of the plan scope (it counts with its descendants): name, full path, archive flag.</summary>
public sealed record SpendingPlanScopeType(Guid Id, string Name, string Path, bool IsArchived);

public sealed record SpendingPlanScopeView(IReadOnlyList<SpendingPlanScopeWallet> Wallets, IReadOnlyList<SpendingPlanScopeType> OperationTypes);

/// <summary>One plan as of asOf: the calculation and its explicit scope.</summary>
public sealed record SpendingPlanPacingView(SpendingPlanPacingResult Pacing, SpendingPlanScopeView Scope);

public sealed record SpendingPlanListView(DateOnly AsOf, IReadOnlyList<SpendingPlanPacingView> Items);

public sealed record SpendingPlanDetailView(DateOnly AsOf, SpendingPlanPacingView Plan);

/// <summary>
/// GET /reporting/spending-plans (ADR-0019 §10): summaries of every non-deleted plan — Active first, then Future, then
/// Completed, by end date inside a group. The ledger is read once per merged fact window of the plans (disjoint intervals,
/// not the whole span between distant plans); the rates once per plan currency and window. One consistent snapshot
/// (ADR-0017 §9).
/// </summary>
public sealed record GetSpendingPlansSummaryQuery : IRequest<SpendingPlanListView>, ISnapshotQuery<SpendingPlanListView>;

/// <summary>GET /reporting/spending-plans/{id}: summary, days and exclusions; null — no such non-deleted plan (404).</summary>
public sealed record GetSpendingPlanPacingQuery(Guid Id) : IRequest<SpendingPlanDetailView?>, ISnapshotQuery<SpendingPlanDetailView?>;

/// <summary>
/// Adapter of the owners' ports to <see cref="SpendingPlanPacingCalculator"/>: asOf is read once from the business-date port (ADR-0020 §1), the
/// ports are read strictly one after another (one snapshot, one connection).
/// </summary>
public sealed class SpendingPlanPacingReader(
    IBusinessDateProvider businessDateProvider,
    ISpendingPlansSource plansSource,
    IWalletScopeSource walletScopeSource,
    IOperationLedgerLookup ledgerLookup,
    IOperationTypeTreeLookup typeTree,
    IExchangeRateLookup exchangeRateLookup,
    ICurrencyLookup currencyLookup)
{
    /// <summary>asOf of the spending-plan reports: the business date (ADR-0020 §1).</summary>
    public async Task<DateOnly> TodayAsync(CancellationToken cancellationToken) => (await businessDateProvider.GetAsync(cancellationToken)).Today;

    public async Task<IReadOnlyList<SpendingPlanPacingView>> ReadAsync(
        IReadOnlyList<SpendingPlanParameters> plans, DateOnly asOf, CancellationToken cancellationToken)
    {
        if (plans.Count == 0)
        {
            return [];
        }

        var wallets = await walletScopeSource.GetWalletsWithAccountsAsync(cancellationToken);
        var tree = await typeTree.ListAsync(cancellationToken);

        // The ledger is read per merged fact window, strictly one after another (one snapshot): the volume is bounded by
        // the covered days, not by the span between distant plans (R3). Windows are disjoint, so no fact repeats.
        var factWindows = SpendingPlanPacingCalculator.FactWindows(plans, asOf);
        var ledger = new List<OperationFact>();
        foreach (var (from, to) in factWindows)
        {
            ledger.AddRange(await ledgerLookup.ListLedgerAsync(from, to, cancellationToken));
        }

        // Historical rates of every expense currency over the dates of its facts — one batched read per currency and
        // window (not over the gaps between windows), once per plan currency.
        var historical = ledger
            .Where(f => !f.IsDeleted && f.Kind == OperationKind.Expense)
            .Select(f => (f.CurrencyId, f.OperationDate))
            .Distinct()
            .ToList();
        var tables = new Dictionary<CurrencyId, PlanRateTable>();
        foreach (var currencyId in plans.Select(p => p.CurrencyId).Distinct())
        {
            tables[currencyId] = await PlanRateTable.LoadAsync(
                exchangeRateLookup, currencyLookup, currencyId, asOf, [], historical, cancellationToken, factWindows);
        }

        var walletNames = wallets.ToDictionary(w => w.WalletId.Value, w => w.Name);
        var nodes = tree.ToDictionary(n => n.Id);
        return plans
            .Select(p => new SpendingPlanPacingView(
                SpendingPlanPacingCalculator.Calculate(p, asOf, ledger, tree, tables[p.CurrencyId]),
                new SpendingPlanScopeView(
                    p.WalletIds.Select(id => walletNames.TryGetValue(id, out var name)
                        ? new SpendingPlanScopeWallet(id, name, false)
                        : new SpendingPlanScopeWallet(id, null, true)).ToList(),
                    p.OperationTypeIds.Select(id => ScopeType(id, nodes)).ToList())))
            .ToList();
    }

    public Task<IReadOnlyList<SpendingPlanParameters>> ListPlansAsync(CancellationToken cancellationToken) =>
        plansSource.ListAsync(cancellationToken);

    public Task<SpendingPlanParameters?> GetPlanAsync(Guid id, CancellationToken cancellationToken) =>
        plansSource.GetAsync(new SpendingPlanId(id), cancellationToken);

    private static SpendingPlanScopeType ScopeType(Guid id, IReadOnlyDictionary<OperationTypeId, OperationTypeTreeNode> nodes)
    {
        if (!nodes.TryGetValue(new OperationTypeId(id), out var node))
        {
            return new SpendingPlanScopeType(id, string.Empty, string.Empty, true);
        }

        // Full path from the root, "Еда / Сладкое" (as ReferenceData's OperationTypeTree.PathOf); a loop is cut.
        var names = new List<string>();
        var visited = new HashSet<OperationTypeId>();
        OperationTypeTreeNode? current = node;
        while (current is not null && visited.Add(current.Id))
        {
            names.Add(current.Name);
            current = current.ParentId is { } parentId ? nodes.GetValueOrDefault(parentId) : null;
        }

        names.Reverse();
        return new SpendingPlanScopeType(id, node.Name, string.Join(" / ", names), !node.IsActive);
    }
}

public sealed class GetSpendingPlansSummaryQueryHandler(SpendingPlanPacingReader reader)
    : IRequestHandler<GetSpendingPlansSummaryQuery, SpendingPlanListView>
{
    public async Task<SpendingPlanListView> Handle(GetSpendingPlansSummaryQuery request, CancellationToken cancellationToken)
    {
        var asOf = await reader.TodayAsync(cancellationToken);
        var plans = await reader.ListPlansAsync(cancellationToken);
        var items = await reader.ReadAsync(plans, asOf, cancellationToken);
        return new SpendingPlanListView(
            asOf,
            items
                .OrderBy(i => i.Pacing.Summary.Status switch
                {
                    SpendingPlanPacingStatus.Active => 0,
                    SpendingPlanPacingStatus.Future => 1,
                    _ => 2,
                })
                .ThenBy(i => i.Pacing.Plan.EndDate)
                .ThenBy(i => i.Pacing.Plan.CreatedAt)
                .ThenBy(i => i.Pacing.Plan.Id.Value)
                .ToList());
    }
}

public sealed class GetSpendingPlanPacingQueryHandler(SpendingPlanPacingReader reader)
    : IRequestHandler<GetSpendingPlanPacingQuery, SpendingPlanDetailView?>
{
    public async Task<SpendingPlanDetailView?> Handle(GetSpendingPlanPacingQuery request, CancellationToken cancellationToken)
    {
        var asOf = await reader.TodayAsync(cancellationToken);
        var plan = await reader.GetPlanAsync(request.Id, cancellationToken);
        if (plan is null)
        {
            return null;
        }

        var items = await reader.ReadAsync([plan], asOf, cancellationToken);
        return new SpendingPlanDetailView(asOf, items[0]);
    }
}

// ---- GET /reporting/spending-plans/available-amount (ADR-0019 §7) ----

/// <summary>
/// Free funds of the chosen wallets (empty — every non-archived wallet) in <paramref name="CurrencyId"/>: balance minus the
/// active fund reserves per account (the <c>free</c> of GET /reporting/free-funds), at the latest rates. An account without
/// a rate is left out and listed; the value is then Partial.
/// </summary>
public sealed record GetSpendingPlanAvailableAmountQuery(Guid CurrencyId, IReadOnlyList<Guid> WalletIds)
    : IRequest<SpendingPlanAvailableAmountResult>, IQuery<SpendingPlanAvailableAmountResult>;

public sealed record SpendingPlanAvailableAmountDto(
    Guid CurrencyId, decimal Amount, bool Partial, IReadOnlyList<Guid> ExcludedAccountIds, DateOnly RatesAsOfDate);

/// <summary>A value or a validation error (400).</summary>
public sealed record SpendingPlanAvailableAmountResult(SpendingPlanAvailableAmountDto? Value, string? ValidationError);

public sealed class GetSpendingPlanAvailableAmountQueryHandler(
    IBusinessDateProvider businessDateProvider,
    IWalletTotalsSource walletTotalsSource,
    IFundReservationsLookup fundReservationsLookup,
    IExchangeRateLookup exchangeRateLookup,
    ICurrencyLookup currencyLookup) : IRequestHandler<GetSpendingPlanAvailableAmountQuery, SpendingPlanAvailableAmountResult>
{
    public async Task<SpendingPlanAvailableAmountResult> Handle(
        GetSpendingPlanAvailableAmountQuery request, CancellationToken cancellationToken)
    {
        var currencyId = new CurrencyId(request.CurrencyId);
        if (await currencyLookup.GetAsync(currencyId, cancellationToken) is null)
        {
            return new SpendingPlanAvailableAmountResult(null, "Валюта currencyId неизвестна или неактивна.");
        }

        var wallets = await walletTotalsSource.GetAllWithAccountsAsync(cancellationToken);
        var known = wallets.Select(w => w.WalletId.Value).ToHashSet();
        var unknown = request.WalletIds.Where(id => !known.Contains(id)).Distinct().ToList();
        if (unknown.Count > 0)
        {
            return new SpendingPlanAvailableAmountResult(null, $"Неизвестный кошелёк: {string.Join(", ", unknown)}.");
        }

        var chosen = request.WalletIds.ToHashSet();
        var scope = chosen.Count == 0
            ? wallets.Where(w => !w.IsArchived)
            : wallets.Where(w => chosen.Contains(w.WalletId.Value));

        var reserved = (await fundReservationsLookup.GetReservedByAccountAsync(wallets, cancellationToken))
            .GroupBy(r => r.AccountId)
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Reserved));
        var converter = new LatestRateConverter(exchangeRateLookup, currencyLookup, currencyId);
        var amount = 0m;
        var excluded = new List<Guid>();
        foreach (var account in scope.SelectMany(w => w.Accounts))
        {
            var free = Funds.Application.ReservationCoverage.Free(account.CurrentBalance, reserved.GetValueOrDefault(account.AccountId));
            var rate = await converter.RateAsync(account.CurrencyId, cancellationToken);
            if (rate is null)
            {
                excluded.Add(account.AccountId.Value);
                continue;
            }

            amount += free * rate.Value;
        }

        var today = (await businessDateProvider.GetAsync(cancellationToken)).Today;
        return new SpendingPlanAvailableAmountResult(
            new SpendingPlanAvailableAmountDto(request.CurrencyId, amount, excluded.Count > 0, excluded, converter.RatesAsOfDate(today)),
            null);
    }
}
