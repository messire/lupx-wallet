using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Operations.Application;

/// <summary>Shared steps of the commands that record an expense with spill parts (ADR-0012 §2, ADR-0013 §5).</summary>
public static class OperationSpillRules
{
    /// <summary>Only an expense has spill parts (type invalid-parts); an empty list is allowed for any operation.</summary>
    public static void EnsurePartsAllowed(OperationEffectKind effectKind, IReadOnlyList<OperationPartInput>? parts)
    {
        if (effectKind != OperationEffectKind.Expense && parts is { Count: > 0 })
        {
            throw new InvalidSpillPartsException("Части списания с других счетов бывают только у расхода.");
        }
    }

    /// <summary>
    /// The spill parts of an expense: the explicit ones (validated), or computed by the server from the current balances
    /// (К3) — then a spill over an account without a rate is refused with 400 rate-required.
    /// </summary>
    public static async Task<IReadOnlyList<SpillPartSpec>> ResolvePartsAsync(
        ExpenseSplitPlanner planner,
        IReadOnlyList<OperationPartInput>? explicitParts,
        IReadOnlyList<AccountBalanceInfo> walletAccounts,
        AccountId ownAccountId,
        CurrencyId currencyId,
        decimal amount,
        DateOnly operationDate,
        IReadOnlyDictionary<AccountId, decimal> excludedEffects,
        CancellationToken cancellationToken)
    {
        if (explicitParts is not null)
        {
            return await planner.ToSpecsAsync(explicitParts, walletAccounts, ownAccountId, currencyId, operationDate, cancellationToken);
        }

        var plan = await planner.ComputeAsync(
            walletAccounts, ownAccountId, currencyId, amount, operationDate, excludedEffects, cancellationToken);

        if (plan.Split.RateRequired)
        {
            throw new RateRequiredException(
                "Денег счёта валюты операции не хватает, а для валюты другого счёта нет курса — укажите части списания с курсом (parts).");
        }

        return ExpenseSplitPlanner.ToSpecs(plan.Split);
    }

    /// <summary>The current effect of an operation per account (AppliedDelta on account C, the parts on theirs).</summary>
    public static IReadOnlyDictionary<AccountId, decimal> EffectOf(Operation operation)
    {
        var effects = new Dictionary<AccountId, decimal>();
        if (operation.IsDeleted || operation.IsCorrection)
        {
            return effects;
        }

        effects[operation.AccountId] = operation.AppliedDelta.Amount;
        foreach (var part in operation.SpillParts)
        {
            effects[part.AccountId] = effects.GetValueOrDefault(part.AccountId) + part.Amount;
        }

        return effects;
    }
}
