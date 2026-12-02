using LupexWallet.Operations.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Operations.Application;

/// <summary>UC-11/UC-12/UC-24 (docs/api/openapi.yaml: POST /operations).</summary>
/// <param name="CurrencyId">Operation currency; null — the currency of the wallet's single account (ADR-0012).</param>
/// <param name="Parts">Explicit spill parts (expense only, М7); null — computed by the server; empty — no spill.</param>
public sealed record CreateOperationCommand(
    Guid WalletId,
    Guid OperationTypeId,
    decimal Amount,
    DateOnly OperationDate,
    AdjustmentMode? AdjustmentMode,
    Guid? CurrencyId = null,
    IReadOnlyList<OperationPartInput>? Parts = null) : IRequest<OperationDto>, ICommand<OperationDto>;

public sealed class CreateOperationCommandHandler(
    IOperationRepository repository,
    IOperationsUnitOfWork unitOfWork,
    IOperationTypeLookup operationTypeLookup,
    IWalletBalanceGateway walletBalanceGateway,
    IAccountCorrectionsReconciler correctionsReconciler,
    OperationAccountResolver accountResolver,
    ExpenseSplitPlanner splitPlanner) : IRequestHandler<CreateOperationCommand, OperationDto>
{
    public async Task<OperationDto> Handle(CreateOperationCommand request, CancellationToken cancellationToken)
    {
        var walletId = new WalletId(request.WalletId);
        await unitOfWork.AcquireWalletLocksAsync([walletId], cancellationToken);

        var operationTypeId = new OperationTypeId(request.OperationTypeId);
        var operationType = await operationTypeLookup.GetAsync(operationTypeId, cancellationToken)
            ?? throw new OperationTypeReferenceNotFoundException(request.OperationTypeId);

        if (!operationType.IsActive)
        {
            throw new OperationTypeReferenceInactiveException(request.OperationTypeId);
        }

        var effectKind = BehaviorKindMapping.Parse(operationType.BehaviorKindCode);

        var walletAccounts = await accountResolver.GetWalletAccountsAsync(walletId, cancellationToken);
        var currencyId = request.CurrencyId is { } requested
            ? new CurrencyId(requested)
            : walletAccounts.Count == 1 ? walletAccounts[0].CurrencyId : throw new CurrencyRequiredException();

        // Fail on the request shape before an account is created or unarchived.
        var intendedDelta = OperationEffectCalculator.ComputeIntendedDelta(
            effectKind, new Money(request.Amount, currencyId), request.AdjustmentMode);
        OperationSpillRules.EnsurePartsAllowed(effectKind, request.Parts);

        var (account, accounts) = await accountResolver.PrepareAsync(walletId, walletAccounts, currencyId, cancellationToken);
        OperationDateValidator.EnsureInRange(request.OperationDate, account.AccountingStartDate);

        var amount = new Money(request.Amount, currencyId);
        var parts = effectKind == OperationEffectKind.Expense
            ? await OperationSpillRules.ResolvePartsAsync(
                splitPlanner, request.Parts, accounts, account.Id, currencyId, request.Amount, request.OperationDate,
                excludedEffects: new Dictionary<AccountId, decimal>(), cancellationToken)
            : [];

        var appliedDelta = intendedDelta.Add(new Money(parts.Sum(p => p.CoveredAmount), currencyId));

        var operation = Operation.Create(
            OperationId.New(), walletId, account.Id, operationTypeId, effectKind, amount,
            request.OperationDate, request.AdjustmentMode, appliedDelta, parts);

        // One net delta per account: the operation itself plus the change of the account's balance corrections.
        await new AccountBalanceChanges().Add(operation, 1)
            .ApplyAsync(walletBalanceGateway, correctionsReconciler, [operation], cancellationToken);

        repository.Add(operation);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return OperationDto.FromDomain(operation);
    }
}
