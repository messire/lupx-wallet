using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Operations.Application;

/// <summary>
/// UC-24 (docs/api/openapi.yaml: PUT /wallets/{walletId}/accounts/{accountId}/stated-balances/{date}) — the user
/// states the balance of an account at the end of a day; the discrepancy with the postings is recorded as a transaction
/// of kind StatedBalanceCorrection on that account (ADR-0003, §6; ADR-0012 §1; ADR-0014 §1). The path without an
/// account is removed (ADR-0014 §7).
/// </summary>
public sealed record SetStatedBalanceCommand(Guid WalletId, Guid AccountId, DateOnly Date, decimal Amount)
    : IRequest<SetStatedBalanceResult>, ICommand<SetStatedBalanceResult>;

/// <summary>The correction row of the date; <see cref="Created"/> is false when an earlier statement was replaced.</summary>
public sealed record SetStatedBalanceResult(OperationDto Operation, bool Created);

public sealed class SetStatedBalanceCommandHandler(
    IOperationRepository repository,
    IOperationsUnitOfWork unitOfWork,
    IWalletBalanceGateway walletBalanceGateway,
    IAccountCorrectionsReconciler correctionsReconciler,
    IBusinessDateProvider businessDateProvider) : IRequestHandler<SetStatedBalanceCommand, SetStatedBalanceResult>
{
    public async Task<SetStatedBalanceResult> Handle(SetStatedBalanceCommand request, CancellationToken cancellationToken)
    {
        var walletId = new WalletId(request.WalletId);
        await unitOfWork.AcquireWalletLocksAsync([walletId], cancellationToken);

        var account = await ResolveAccountAsync(walletId, request.AccountId, cancellationToken);

        OperationDateValidator.EnsureStatedBalanceDateInRange(request.Date, account.AccountingStartDate, (await businessDateProvider.GetAsync(cancellationToken)).Today);

        var statedBalance = new Money(request.Amount, account.CurrencyId);
        var correction = await repository.GetCorrectionAsync(account.Id, request.Date, cancellationToken);
        var created = correction is null;

        if (correction is null)
        {
            correction = Operation.CreateStatedBalanceCorrection(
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

    private async Task<AccountBalanceInfo> ResolveAccountAsync(WalletId walletId, Guid accountId, CancellationToken cancellationToken)
    {
        var account = await walletBalanceGateway.GetAccountAsync(new AccountId(accountId), cancellationToken);
        return account is not null && account.WalletId == walletId
            ? account
            : throw new AccountReferenceNotFoundException(accountId);
    }
}
