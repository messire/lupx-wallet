using LupexWallet.Operations.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Operations.Application;

/// <summary>UC-13 (docs/api/openapi.yaml: PATCH /operations/{id}) — edits an income, an expense or a delta adjustment;
/// a transfer and a correction answer 409. Cascading history recalculation (Q4) is BalanceHistory's responsibility,
/// reacting to OperationUpdated (ADR-0003). A WalletId change is a move, equivalent to deleting from the old wallet and
/// creating on the new one.</summary>
/// <param name="CurrencyId">New operation currency; null — the current one.</param>
/// <param name="Parts">Explicit spill parts; null — recomputed when the amount, date, wallet, currency or kind changes, kept otherwise.</param>
/// <param name="Description">Issue #130: <see cref="DescriptionChange.Keep"/> (default) — the field was absent, unchanged;
/// set — replaced, null or blank clears it.</param>
public sealed record UpdateOperationCommand(
    Guid Id,
    Guid WalletId,
    Guid OperationTypeId,
    decimal Amount,
    DateOnly OperationDate,
    AdjustmentMode? AdjustmentMode,
    OperationsDomainException? AdjustmentModeError = null,
    Guid? CurrencyId = null,
    IReadOnlyList<OperationPartInput>? Parts = null,
    DescriptionChange Description = default) : IRequest<OperationDto>, ICommand<OperationDto>;

public sealed class UpdateOperationCommandHandler(
    IOperationRepository repository,
    IOperationsUnitOfWork unitOfWork,
    IOperationTypeLookup operationTypeLookup,
    IWalletBalanceGateway walletBalanceGateway,
    IAccountCorrectionsReconciler correctionsReconciler,
    OperationAccountResolver accountResolver,
    ExpenseSplitPlanner splitPlanner,
    IBusinessDateProvider businessDateProvider) : IRequestHandler<UpdateOperationCommand, OperationDto>
{
    public async Task<OperationDto> Handle(UpdateOperationCommand request, CancellationToken cancellationToken)
    {
        var newWalletId = new WalletId(request.WalletId);

        // Locks come first, in ascending WalletId order, before anything is read: the current wallets and the new one.
        var operation = await LockedOperationLoader.LoadAsync(
            repository, unitOfWork, new OperationId(request.Id), [newWalletId], cancellationToken);

        // A correction, a transfer or a soft-deleted operation is not editable (incl. moving to another wallet;
        // ADR-0002, §3; ADR-0003, §6; ADR-0014 §3); fail before any IWalletBalanceGateway call so no balance is touched.
        operation.EnsureEditable();

        // A rejected adjustmentMode is reported only now, so a correction or a deleted operation answers 409 first.
        if (request.AdjustmentModeError is not null)
        {
            throw request.AdjustmentModeError;
        }

        var operationTypeId = new OperationTypeId(request.OperationTypeId);
        var kind = await RegularOperationTypes.ResolveKindAsync(operationTypeLookup, operationTypeId, cancellationToken);

        var walletAccounts = await accountResolver.GetWalletAccountsAsync(newWalletId, cancellationToken);
        var moved = newWalletId != operation.WalletId;
        var currencyId = request.CurrencyId is { } requested ? new CurrencyId(requested) : operation.CurrencyId;

        Operation.ValidateRegularInput(kind, request.Amount, request.AdjustmentMode);
        OperationSpillRules.EnsurePartsAllowed(kind, request.Parts);
        if (request.Description.IsSet)
        {
            // Fail on a malformed or misplaced description before an account is created or unarchived.
            OperationDescription.NormalizeFor(kind, request.Description.Value);
        }
        else if (operation.Description is not null && !OperationDescription.IsAllowedFor(kind))
        {
            // The kept description cannot move to a delta adjustment: the client clears it explicitly.
            throw new OperationDescriptionNotAllowedException();
        }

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

        OperationDateValidator.EnsureInRange(request.OperationDate, account.AccountingStartDate, (await businessDateProvider.GetAsync(cancellationToken)).Today);

        var splitInputsChanged = moved
            || account.Id != operation.AccountId
            || currencyId != operation.CurrencyId
            || request.Amount != operation.Amount.Amount
            || request.OperationDate != operation.OperationDate
            || kind != operation.Kind;

        IReadOnlyList<SpillPartSpec>? parts;
        if (kind != OperationKind.Expense)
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
            parts = null; // the spill stays as it is (М11: other changes do not recompute it)
        }

        // The previous postings are reversed on their accounts and the new ones applied: one net delta per account.
        var changes = new AccountBalanceChanges().Add(operation, -1);
        operation.UpdateRegular(
            kind, newWalletId, account.Id, operationTypeId, new Money(request.Amount, currencyId), request.OperationDate, parts,
            request.Description);
        changes.Add(operation, 1);

        await changes.ApplyAsync(walletBalanceGateway, correctionsReconciler, [operation], cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return OperationDto.FromDomain(operation);
    }
}
