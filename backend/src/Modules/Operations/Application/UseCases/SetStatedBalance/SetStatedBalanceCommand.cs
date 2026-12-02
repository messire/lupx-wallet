using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Operations.Application;

/// <summary>
/// UC-24 (docs/api/openapi.yaml: PUT /wallets/{walletId}/accounts/{accountId}/stated-balances/{date} and the
/// compatibility path PUT /wallets/{walletId}/stated-balances/{date}) — the user states the balance of an account at
/// the end of a day; the discrepancy with the operations is recorded as a balance correction on that account
/// (ADR-0003, §6; ADR-0012 §1). Without <see cref="AccountId"/> the wallet must have exactly one account.
/// </summary>
public sealed record SetStatedBalanceCommand(Guid WalletId, DateOnly Date, decimal Amount, Guid? AccountId = null)
    : IRequest<SetStatedBalanceResult>, ICommand<SetStatedBalanceResult>;

/// <summary>The correction row of the date; <see cref="Created"/> is false when an earlier statement was replaced.</summary>
public sealed record SetStatedBalanceResult(OperationDto Operation, bool Created);

public sealed class SetStatedBalanceCommandHandler(
    IOperationRepository repository,
    IOperationsUnitOfWork unitOfWork,
    IWalletBalanceGateway walletBalanceGateway,
    IAccountCorrectionsReconciler correctionsReconciler) : IRequestHandler<SetStatedBalanceCommand, SetStatedBalanceResult>
{
    public async Task<SetStatedBalanceResult> Handle(SetStatedBalanceCommand request, CancellationToken cancellationToken)
    {
        var walletId = new WalletId(request.WalletId);
        await unitOfWork.AcquireWalletLocksAsync([walletId], cancellationToken);

        var account = await ResolveAccountAsync(walletId, request.AccountId, cancellationToken);

        OperationDateValidator.EnsureStatedBalanceDateInRange(request.Date, account.AccountingStartDate);

        var statedBalance = new Money(request.Amount, account.CurrencyId);
        var correction = await repository.GetCorrectionAsync(account.Id, request.Date, cancellationToken);
        var created = correction is null;

        if (correction is null)
        {
            correction = Operation.CreateCorrection(
                OperationId.New(), walletId, account.Id, account.CurrencyId, request.Date, statedBalance.Amount);
            repository.Add(correction);
        }
        else
        {
            correction.ReplaceStatedBalance(statedBalance);
        }

        // Recalculates every correction of the account (this one included) and yields the net balance change.
        var correctionsChange = await correctionsReconciler.ReconcileAsync(account.Id, [correction], cancellationToken);
        if (correctionsChange != 0m)
        {
            await walletBalanceGateway.ApplyAccountDeltaAsync(
                account.Id, new Money(correctionsChange, account.CurrencyId), cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        return new SetStatedBalanceResult(OperationDto.FromDomain(correction), created);
    }

    private async Task<AccountBalanceInfo> ResolveAccountAsync(WalletId walletId, Guid? accountId, CancellationToken cancellationToken)
    {
        if (accountId is { } id)
        {
            var account = await walletBalanceGateway.GetAccountAsync(new AccountId(id), cancellationToken);
            return account is not null && account.WalletId == walletId
                ? account
                : throw new AccountReferenceNotFoundException(id);
        }

        var accounts = await walletBalanceGateway.GetAccountsAsync(walletId, cancellationToken);
        return accounts.Count switch
        {
            0 => throw new WalletReferenceNotFoundException(walletId.Value),
            1 => accounts[0],
            _ => throw new AccountRequiredException(
                "В кошельке несколько счетов — укажите баланс счёта: PUT /wallets/{walletId}/accounts/{accountId}/stated-balances/{date}."),
        };
    }
}
