using LupexWallet.ExchangeRates.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Operations.Application;

/// <summary>
/// Prepares the spill of an expense (ADR-0012 §2, ADR-0013 §5) with the data of other modules: free funds of the
/// accounts (balance − reserves, <see cref="IAccountReservedAmountSource.GetFreeAsync"/>, К2 = Б) and current rates
/// (<see cref="IExchangeRateLookup"/>, cross rates included). Computes the parts with <see cref="ExpenseSplitPolicy"/>
/// or validates the parts sent by the client (М7). Used by POST/PATCH /operations, POST /operations/expense-split and
/// <see cref="IOperationRecorder"/>.
/// </summary>
public sealed class ExpenseSplitPlanner(IAccountReservedAmountSource reservedAmountSource, IExchangeRateLookup exchangeRateLookup)
{
    /// <summary>Relative tolerance under which a client rate equals the current one (a proposal accepted as is).</summary>
    private const decimal SameRateTolerance = 0.000000001m;

    /// <param name="walletAccounts">All accounts of the wallet (current balances).</param>
    /// <param name="ownAccountId">Account C; null when it does not exist yet (proposal only, К1).</param>
    /// <param name="excludedEffects">Current effect of the operation being edited, per account — taken out of the balances.</param>
    public async Task<ExpenseSplitPlan> ComputeAsync(
        IReadOnlyList<AccountBalanceInfo> walletAccounts,
        AccountId? ownAccountId,
        CurrencyId currencyId,
        decimal amount,
        DateOnly? operationDate,
        IReadOnlyDictionary<AccountId, decimal> excludedEffects,
        CancellationToken cancellationToken)
    {
        decimal BalanceOf(AccountBalanceInfo account) =>
            account.CurrentBalance.Amount - excludedEffects.GetValueOrDefault(account.Id);

        // Free funds come from the single calculator of Funds (through the port), for the balances without the edited effect.
        var free = walletAccounts.Count == 0
            ? new AccountFreeFunds(new Dictionary<AccountId, decimal>(), new HashSet<AccountId>())
            : await reservedAmountSource.GetFreeAsync(
                walletAccounts[0].WalletId,
                walletAccounts.Select(a => new ReserveCoverageAccount(a.Id, a.CurrencyId, BalanceOf(a), !a.IsArchived && !a.IsWalletArchived)).ToList(),
                cancellationToken);

        decimal FreeOf(AccountBalanceInfo account) => free.Free[account.Id];

        var own = ownAccountId is { } ownId ? walletAccounts.FirstOrDefault(a => a.Id == ownId) : null;

        var candidates = new List<SpillCandidate>();
        foreach (var account in walletAccounts)
        {
            if (account.Id == ownAccountId || !IsSpillable(account, operationDate))
            {
                continue;
            }

            var accountFree = FreeOf(account);
            if (accountFree <= 0m || free.Unproven.Contains(account.Id))
            {
                // Unproven free part (ADR-0032 §3: a rate of the coverage is missing): no automatic spill from it — with free
                // funds it is reported like an account without a rate (the client sends the parts explicitly, М20).
                candidates.Add(new SpillCandidate(account.Id, account.CurrencyId, accountFree, null, null));
                continue;
            }

            var rate = await exchangeRateLookup.GetLatestRateWithDateAsync(currencyId, account.CurrencyId, cancellationToken);
            candidates.Add(new SpillCandidate(account.Id, account.CurrencyId, accountFree, rate?.Rate, rate?.RatesAsOfDate));
        }

        var split = ExpenseSplitPolicy.Compute(amount, own is null ? 0m : BalanceOf(own), candidates);
        return new ExpenseSplitPlan(split, own is null ? 0m : FreeOf(own));
    }

    /// <summary>
    /// Validates explicit parts (М7; type invalid-parts) and turns them into spill part specs: each account belongs to
    /// the wallet, is not account C, may spill (not archived, accounting started by the operation date), one part per
    /// account, positive amounts. Rate = Amount / CoveredAmount; manual when it differs from the current rate.
    /// The remaining rules (Σ CoveredAmount ≤ Amount) are the aggregate's.
    /// </summary>
    public async Task<IReadOnlyList<SpillPartSpec>> ToSpecsAsync(
        IReadOnlyList<OperationPartInput> parts,
        IReadOnlyList<AccountBalanceInfo> walletAccounts,
        AccountId ownAccountId,
        CurrencyId currencyId,
        DateOnly operationDate,
        CancellationToken cancellationToken)
    {
        if (parts.Select(p => p.AccountId).Distinct().Count() != parts.Count)
        {
            throw new InvalidSpillPartsException("С одного счёта может быть только одна часть списания.");
        }

        var specs = new List<SpillPartSpec>(parts.Count);
        foreach (var part in parts)
        {
            if (part.AccountId == ownAccountId)
            {
                throw new InvalidSpillPartsException("Часть списания не может относиться к счёту валюты операции — его доля считается как остаток.");
            }

            var account = walletAccounts.FirstOrDefault(a => a.Id == part.AccountId)
                ?? throw new InvalidSpillPartsException("Счёт части списания не найден в кошельке операции.");

            if (!ArchivedAccountRules.CanSpillFrom(account))
            {
                throw new InvalidSpillPartsException("С архивного счёта не списывается часть расхода.");
            }

            if (account.AccountingStartDate > operationDate)
            {
                throw new InvalidSpillPartsException("Дата операции раньше даты начала учёта счёта части списания.");
            }

            if (part.Amount <= 0m || part.CoveredAmount <= 0m)
            {
                throw new InvalidSpillPartsException("Суммы и курс части списания должны быть больше нуля.");
            }

            var rate = part.Amount / part.CoveredAmount;
            var current = await exchangeRateLookup.GetRateAsync(currencyId, account.CurrencyId, cancellationToken);
            var isManual = current is not { } currentRate || Math.Abs(rate - currentRate) > currentRate * SameRateTolerance;

            specs.Add(new SpillPartSpec(account.Id, account.CurrencyId, part.Amount, part.CoveredAmount, rate, isManual));
        }

        return specs;
    }

    /// <summary>Server-computed parts as specs (the current rate, not manual).</summary>
    public static IReadOnlyList<SpillPartSpec> ToSpecs(ExpenseSplit split) =>
        split.Parts.Select(p => new SpillPartSpec(p.AccountId, p.CurrencyId, p.Taken, p.Covered, p.Rate, IsManualRate: false)).ToList();

    private static bool IsSpillable(AccountBalanceInfo account, DateOnly? operationDate) =>
        ArchivedAccountRules.CanSpillFrom(account)
        && (operationDate is not { } date || account.AccountingStartDate <= date);
}

/// <param name="OwnAccountFree">Free funds of account C before the operation (0 when it does not exist yet).</param>
public sealed record ExpenseSplitPlan(ExpenseSplit Split, decimal OwnAccountFree);
