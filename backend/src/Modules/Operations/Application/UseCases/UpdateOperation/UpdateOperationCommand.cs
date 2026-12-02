using LupexWallet.Operations.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Operations.Application;

/// <summary>UC-13 (docs/api/openapi.yaml: PATCH /operations/{id}) — cascading history
/// recalculation (Q4) is BalanceHistory's responsibility, reacting to OperationUpdated
/// (ADR-0003). A WalletId change is a move, equivalent to deleting from the old
/// wallet and creating on the new one (see UpdateOperationCommandHandler.Handle).</summary>
/// <param name="CurrencyId">New operation currency; null — the current one (on a move to a wallet with one account — that account's).</param>
/// <param name="Parts">Explicit spill parts; null — recomputed when the amount, date, wallet, currency or kind changes, kept otherwise.</param>
public sealed record UpdateOperationCommand(
    Guid Id,
    Guid WalletId,
    Guid OperationTypeId,
    decimal Amount,
    DateOnly OperationDate,
    AdjustmentMode? AdjustmentMode,
    OperationsDomainException? AdjustmentModeError = null,
    Guid? CurrencyId = null,
    IReadOnlyList<OperationPartInput>? Parts = null) : IRequest<OperationDto>, ICommand<OperationDto>;

public sealed class UpdateOperationCommandHandler(
    IOperationRepository repository,
    IOperationsUnitOfWork unitOfWork,
    IOperationTypeLookup operationTypeLookup,
    IWalletBalanceGateway walletBalanceGateway,
    IAccountCorrectionsReconciler correctionsReconciler,
    OperationAccountResolver accountResolver,
    ExpenseSplitPlanner splitPlanner) : IRequestHandler<UpdateOperationCommand, OperationDto>
{
    public async Task<OperationDto> Handle(UpdateOperationCommand request, CancellationToken cancellationToken)
    {
        var operationId = new OperationId(request.Id);
        var newWalletId = new WalletId(request.WalletId);

        // Locks come first, in ascending WalletId order, before anything is read: the current
        // wallet is found without tracking, the aggregate is loaded only under the lock.
        var currentWalletId = await repository.FindWalletIdAsync(operationId, cancellationToken)
            ?? throw new KeyNotFoundException($"Operation {request.Id} не найдена.");
        await unitOfWork.AcquireWalletLocksAsync([currentWalletId, newWalletId], cancellationToken);

        var operation = await repository.GetByIdAsync(operationId, cancellationToken)
            ?? throw new KeyNotFoundException($"Operation {request.Id} не найдена.");

        // Moved to another wallet between the lookup and the lock: the held lock is the wrong one.
        if (operation.WalletId != currentWalletId)
        {
            throw new RecordModifiedConcurrentlyException();
        }

        // A correction, a transfer leg or a soft-deleted operation is not editable (incl. moving to
        // another wallet; ADR-0002, §3; ADR-0003, §6); fail before any IWalletBalanceGateway call so no balance is touched.
        operation.EnsureEditable();

        // A rejected adjustmentMode is reported only now, so a correction or a deleted operation answers 409 first.
        if (request.AdjustmentModeError is not null)
        {
            throw request.AdjustmentModeError;
        }

        var operationTypeId = new OperationTypeId(request.OperationTypeId);
        var operationType = await operationTypeLookup.GetAsync(operationTypeId, cancellationToken)
            ?? throw new OperationTypeReferenceNotFoundException(request.OperationTypeId);

        if (!operationType.IsActive)
        {
            throw new OperationTypeReferenceInactiveException(request.OperationTypeId);
        }

        var effectKind = BehaviorKindMapping.Parse(operationType.BehaviorKindCode);
        var previousEffectKind = await PreviousEffectKindAsync(operation, operationTypeId, effectKind, cancellationToken);

        var walletAccounts = await accountResolver.GetWalletAccountsAsync(newWalletId, cancellationToken);
        var moved = newWalletId != operation.WalletId;
        var currencyId = request.CurrencyId is { } requested
            ? new CurrencyId(requested)
            : moved && walletAccounts.Count == 1
                // Compatibility (ADR-0013 §10): moving to a wallet with one account follows that account's currency, as before.
                ? walletAccounts[0].CurrencyId
                : operation.CurrencyId;

        var intendedDelta = OperationEffectCalculator.ComputeIntendedDelta(
            effectKind, new Money(request.Amount, currencyId), request.AdjustmentMode);
        OperationSpillRules.EnsurePartsAllowed(effectKind, request.Parts);

        // The operation stays on its account (even an archived one), or lands on the account of the new wallet/currency.
        AccountBalanceInfo account;
        IReadOnlyList<AccountBalanceInfo> accounts;
        var current = walletAccounts.FirstOrDefault(a => a.Id == operation.AccountId);
        if (current is not null && current.CurrencyId == currencyId)
        {
            (account, accounts) = (current, walletAccounts);
        }
        else
        {
            (account, accounts) = await accountResolver.PrepareAsync(newWalletId, walletAccounts, currencyId, cancellationToken);
        }

        OperationDateValidator.EnsureInRange(request.OperationDate, account.AccountingStartDate);

        var amount = new Money(request.Amount, currencyId);
        var splitInputsChanged = moved
            || account.Id != operation.AccountId
            || currencyId != operation.CurrencyId
            || request.Amount != operation.Amount.Amount
            || request.OperationDate != operation.OperationDate
            || effectKind != previousEffectKind;

        IReadOnlyList<SpillPartSpec>? parts;
        if (effectKind != OperationEffectKind.Expense)
        {
            parts = [];
        }
        else if (request.Parts is not null || splitInputsChanged)
        {
            parts = await OperationSpillRules.ResolvePartsAsync(
                splitPlanner, request.Parts, accounts, account.Id, currencyId, request.Amount, request.OperationDate,
                OperationSpillRules.EffectOf(operation), cancellationToken);
        }
        else
        {
            parts = null; // the parts stay as they are (М11: other changes do not recompute them)
        }

        var covered = (parts ?? operation.SpillParts.Select(p => new SpillPartSpec(
            p.AccountId, p.CurrencyId, -p.Amount, p.CoveredAmount, p.Rate, p.IsManualRate)).ToList()).Sum(p => p.CoveredAmount);
        var appliedDelta = intendedDelta.Add(new Money(covered, currencyId));

        // The previous effect is reversed on the previous accounts and the new one applied: one net delta per account.
        var changes = new AccountBalanceChanges().Add(operation, -1);
        operation.Update(
            newWalletId, account.Id, operationTypeId, effectKind, amount, request.OperationDate, request.AdjustmentMode,
            appliedDelta, parts);
        changes.Add(operation, 1);

        await changes.ApplyAsync(walletBalanceGateway, correctionsReconciler, [operation], cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return OperationDto.FromDomain(operation);
    }

    private async Task<OperationEffectKind> PreviousEffectKindAsync(
        Operation operation, OperationTypeId newTypeId, OperationEffectKind newEffectKind, CancellationToken cancellationToken)
    {
        if (operation.OperationTypeId is not { } previousTypeId || previousTypeId == newTypeId)
        {
            return newEffectKind;
        }

        var previousType = await operationTypeLookup.GetAsync(previousTypeId, cancellationToken);
        return previousType is null ? newEffectKind : BehaviorKindMapping.Parse(previousType.BehaviorKindCode);
    }
}
