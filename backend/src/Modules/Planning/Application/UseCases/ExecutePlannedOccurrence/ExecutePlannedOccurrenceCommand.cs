using LupexWallet.Funds.Application;
using LupexWallet.Operations.Application;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Planning.Application;

/// <summary>
/// POST /planned-transactions/{id}/occurrences/{date}/execute (ADR-0010 §6). Creates a regular operation
/// through Operations' IOperationRecorder in the same transaction and links it to the occurrence.
/// Defaults: the plan wallet, the remaining expected amount, the effective date of the occurrence.
/// Stage 2 (ADR-0012 «Последствия», §2): the wallet may be of any currency — the operation is recorded in the plan
/// currency on the wallet's account of that currency (created when missing, К1); an expense is spilled over the other
/// accounts as POST /operations does, or by the explicit <see cref="Parts"/>.
/// Release blocker #96 (ADR-0020 §2, §4): an occurrence of a plan linked to a fund (<c>FundId</c>) is a spending of that
/// fund — the operation is recorded by Funds' <see cref="IFundPaymentRecorder"/> (the workflow of POST /funds/{id}/spendings:
/// spent ↑, the fund reserve released on every account the operation touched, Funds' checks), still one operation in the
/// same transaction. A plan without a fund link is executed as before.
/// </summary>
public sealed record ExecutePlannedOccurrenceCommand(
    Guid PlannedTransactionId,
    DateOnly OccurrenceDate,
    Guid? WalletId,
    decimal? Amount,
    DateOnly? OperationDate) : IRequest<PlannedOccurrenceExecutionResultDto>, ICommand<PlannedOccurrenceExecutionResultDto>
{
    /// <summary>Explicit spill parts from other accounts (expense only, ADR-0012 М7); null — the server computes them.</summary>
    public IReadOnlyList<OperationPartInput>? Parts { get; init; }

    /// <summary>
    /// Only for a plan linked to a fund in another currency (ADR-0012 М8): units of the fund currency per one unit of the plan
    /// currency; null — the current rate. Ignored otherwise.
    /// </summary>
    public decimal? ManualRate { get; init; }
}

public sealed class ExecutePlannedOccurrenceCommandHandler(
    IPlannedTransactionRepository repository,
    IPlanningUnitOfWork unitOfWork,
    PlannedOccurrenceReader reader,
    PlannedTransactionReferences references,
    IOperationRecorder operationRecorder,
    IFundPaymentRecorder fundPaymentRecorder) : IRequestHandler<ExecutePlannedOccurrenceCommand, PlannedOccurrenceExecutionResultDto>
{
    public async Task<PlannedOccurrenceExecutionResultDto> Handle(ExecutePlannedOccurrenceCommand request, CancellationToken cancellationToken)
    {
        var planId = new PlannedTransactionId(request.PlannedTransactionId);

        // Lock order (review v0.4.0, R7): the wallet lock first, the plan row second — as Wallets commands do (the
        // wallet lock, then their Planning subscribers update plan rows). The wallet is known before the plan is
        // locked: the requested one, or the plan's default read without a lock and checked again under it.
        var lockedWalletId = request.WalletId is { } requestedWallet ? new WalletId(requestedWallet) : await FindDefaultWalletAsync(planId, cancellationToken);
        if (lockedWalletId is { } walletToLock)
        {
            await unitOfWork.AcquireWalletLockAsync(walletToLock, cancellationToken);
        }

        var plan = await repository.GetForUpdateAsync(planId, cancellationToken)
            ?? throw new PlannedTransactionNotFoundException();

        if (request.WalletId is null && plan.WalletId != lockedWalletId)
        {
            // The default wallet changed between the read and the lock (e.g. the wallet was deleted and unlinked
            // from the plan meanwhile): the held lock is the wrong one.
            throw new PlannedTransactionModifiedConcurrentlyException();
        }

        var current = await reader.ProjectOneAsync(plan, request.OccurrenceDate, cancellationToken);
        plan.EnsureCanExecute(current);

        // Everything Operations would reject is checked here first, so the client gets Planning's 400.
        var walletId = request.WalletId is { } requested ? new WalletId(requested)
            : plan.WalletId ?? throw new PlannedExecutionWalletRequiredException();
        var accounts = await references.GetWalletAccountsAsync(walletId, cancellationToken);
        await references.ResolveDirectionAsync(plan.OperationTypeId, currentOperationTypeId: null, cancellationToken);

        var amount = request.Amount ?? current.ExpectedAmount;
        if (amount <= 0)
        {
            throw new PlannedAmountMustBePositiveException();
        }

        var operationDate = request.OperationDate ?? current.EffectiveDate;
        var today = await reader.TodayAsync(cancellationToken);
        // Same bounds as Operations' OperationDateValidator, on the account of the plan currency. Without such an account
        // it is created with the wallet's date (К1) and Operations checks the date itself.
        if (accounts.FirstOrDefault(a => a.CurrencyId == plan.CurrencyId) is { } account
            && (operationDate < account.AccountingStartDate || operationDate > today))
        {
            throw new PlannedExecutionDateOutOfRangeException(operationDate, account.AccountingStartDate, today);
        }

        if (request.ManualRate is { } manualRate && manualRate <= 0m)
        {
            throw new PlanningRequestInvalidException("Курс к валюте фонда должен быть больше нуля.");
        }

        // A fund payment goes through the fund's spending workflow (#96): one operation, spent ↑ and the reserve released.
        var recorded = plan.FundId is { } fundId
            ? await fundPaymentRecorder.RecordAsync(
                new FundPaymentRequest(
                    fundId, walletId, plan.OperationTypeId, plan.CurrencyId, amount, operationDate, request.ManualRate, request.Parts),
                cancellationToken)
            : await operationRecorder.RecordAsync(
                new OperationRecordRequest(walletId, plan.OperationTypeId, plan.CurrencyId, amount, operationDate, request.Parts),
                cancellationToken);
        plan.RecordExecution(current, recorded.OperationId, recorded.Amount);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var updated = await reader.ProjectOneAsync(plan, request.OccurrenceDate, cancellationToken);
        return new PlannedOccurrenceExecutionResultDto(PlannedOccurrenceDto.From(plan, updated), recorded.OperationId.Value);
    }

    private async Task<WalletId?> FindDefaultWalletAsync(PlannedTransactionId planId, CancellationToken cancellationToken)
    {
        var (exists, walletId) = await repository.FindWalletIdAsync(planId, cancellationToken);
        return exists ? walletId : throw new PlannedTransactionNotFoundException();
    }
}
