using LupexWallet.Operations.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Operations.Application;

/// <summary>
/// UC-11/UC-12/UC-24 (docs/api/openapi.yaml: POST /operations): an income, an expense or a delta adjustment — the kind
/// is the behavior of the operation type (ADR-0014 §2). A transfer is created by <see cref="CreateTransferCommand"/>.
/// </summary>
/// <param name="CurrencyId">Operation currency (required, ADR-0014 §7): the transaction lands on the account of this currency.</param>
/// <param name="Parts">Explicit spill parts (expense only, М7); null — computed by the server; empty — no spill.</param>
/// <param name="Description">Optional description (issue #130): income and expense only; blank — none.</param>
public sealed record CreateOperationCommand(
    Guid WalletId,
    Guid OperationTypeId,
    decimal Amount,
    DateOnly OperationDate,
    AdjustmentMode? AdjustmentMode,
    Guid CurrencyId,
    IReadOnlyList<OperationPartInput>? Parts = null,
    string? Description = null) : IRequest<OperationDto>, ICommand<OperationDto>;

public sealed class CreateOperationCommandHandler(
    IOperationRepository repository,
    IOperationsUnitOfWork unitOfWork,
    IOperationTypeLookup operationTypeLookup,
    IWalletBalanceGateway walletBalanceGateway,
    IAccountCorrectionsReconciler correctionsReconciler,
    OperationAccountResolver accountResolver,
    ExpenseSplitPlanner splitPlanner,
    IBusinessDateProvider businessDateProvider) : IRequestHandler<CreateOperationCommand, OperationDto>
{
    public async Task<OperationDto> Handle(CreateOperationCommand request, CancellationToken cancellationToken)
    {
        var walletId = new WalletId(request.WalletId);
        await unitOfWork.AcquireWalletLocksAsync([walletId], cancellationToken);

        var operationTypeId = new OperationTypeId(request.OperationTypeId);
        var kind = await RegularOperationTypes.ResolveKindAsync(operationTypeLookup, operationTypeId, cancellationToken);

        var walletAccounts = await accountResolver.GetWalletAccountsAsync(walletId, cancellationToken);
        var currencyId = new CurrencyId(request.CurrencyId);

        // Fail on the request shape before an account is created or unarchived.
        Operation.ValidateRegularInput(kind, request.Amount, request.AdjustmentMode);
        OperationSpillRules.EnsurePartsAllowed(kind, request.Parts);
        var description = OperationDescription.NormalizeFor(kind, request.Description);

        var (account, accounts) = await accountResolver.PrepareAsync(walletId, walletAccounts, currencyId, cancellationToken);
        OperationDateValidator.EnsureInRange(request.OperationDate, account.AccountingStartDate, (await businessDateProvider.GetAsync(cancellationToken)).Today);

        var id = OperationId.New();
        var amount = new Money(request.Amount, currencyId);
        var operation = kind switch
        {
            OperationKind.Income => Operation.CreateIncome(
                id, walletId, account.Id, operationTypeId, amount, request.OperationDate, description),
            OperationKind.DeltaAdjustment => Operation.CreateDeltaAdjustment(
                id, walletId, account.Id, operationTypeId, amount, request.OperationDate),
            OperationKind.Expense => Operation.CreateExpense(
                id, walletId, account.Id, operationTypeId, amount, request.OperationDate,
                await OperationSpillRules.ResolvePartsAsync(
                    splitPlanner, request.Parts, accounts, account.Id, currencyId, request.Amount, request.OperationDate,
                    excludedEffects: new Dictionary<AccountId, decimal>(), cancellationToken),
                description),
            _ => throw new DirectOperationCreationNotAllowedForBehaviorException(kind.ToString()),
        };

        // One net delta per account: the postings plus the change of the account's balance corrections.
        await new AccountBalanceChanges().Add(operation, 1)
            .ApplyAsync(walletBalanceGateway, correctionsReconciler, [operation], cancellationToken);

        repository.Add(operation);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return OperationDto.FromDomain(operation);
    }
}
