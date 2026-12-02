using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Operations.Application;

/// <summary>
/// The effect of a command on account balances (ADR-0012 §1–§2): collects the signed changes per account — the
/// operation's AppliedDelta on account C and its spill parts on their accounts — then, for every touched account,
/// recalculates the balance corrections (ADR-0003, §6) and applies one net delta through
/// <see cref="IWalletBalanceGateway.ApplyAccountDeltaAsync"/>. A zero net delta leaves the account untouched.
/// </summary>
internal sealed class AccountBalanceChanges
{
    private readonly List<AccountId> _order = [];
    private readonly Dictionary<AccountId, Money> _deltas = [];

    /// <summary>Adds the operation's effect (<paramref name="sign"/> = 1) or its reversal (−1).</summary>
    public AccountBalanceChanges Add(Operation operation, int sign)
    {
        Add(operation.AccountId, new Money(operation.AppliedDelta.Amount * sign, operation.CurrencyId));
        foreach (var part in operation.SpillParts)
        {
            Add(part.AccountId, new Money(part.Amount * sign, part.CurrencyId));
        }

        return this;
    }

    public AccountBalanceChanges Add(AccountId accountId, Money delta)
    {
        if (_deltas.TryGetValue(accountId, out var existing))
        {
            _deltas[accountId] = existing.Add(delta);
        }
        else
        {
            _order.Add(accountId);
            _deltas[accountId] = delta;
        }

        return this;
    }

    /// <param name="pendingOperations">Operations the command created or changed and has not saved yet.</param>
    public async Task ApplyAsync(
        IWalletBalanceGateway walletBalanceGateway,
        IAccountCorrectionsReconciler correctionsReconciler,
        IReadOnlyCollection<Operation> pendingOperations,
        CancellationToken cancellationToken)
    {
        foreach (var accountId in _order)
        {
            var delta = _deltas[accountId];
            var correctionsChange = await correctionsReconciler.ReconcileAsync(accountId, pendingOperations, cancellationToken);
            var total = delta.Add(new Money(correctionsChange, delta.CurrencyId));
            if (total.Amount != 0m)
            {
                await walletBalanceGateway.ApplyAccountDeltaAsync(accountId, total, cancellationToken);
            }
        }
    }
}
