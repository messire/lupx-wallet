using LupexWallet.Debts.Application;
using LupexWallet.Funds.Application;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Planning.Application;

/// <summary>
/// PUT /planned-transactions/{id}/loan-link (ADR-0020 §2, R1b): the user's explicit link of a planned expense to a loan with
/// its state. Nothing is guessed by name, amount or date. Confirmed: the plan must be in the loan currency and must have no
/// execution that is not a payment of the loan (otherwise 409 with instructions; the history is never changed).
/// </summary>
public sealed record SetPlannedLoanLinkCommand(Guid PlannedTransactionId, Guid LoanId, LoanLinkState State)
    : IRequest<PlannedTransactionDto>, ICommand<PlannedTransactionDto>;

public sealed class SetPlannedLoanLinkCommandHandler(
    IPlannedTransactionRepository repository,
    IPlanningUnitOfWork unitOfWork,
    ILoanLinkLookup loanLinkLookup) : IRequestHandler<SetPlannedLoanLinkCommand, PlannedTransactionDto>
{
    public async Task<PlannedTransactionDto> Handle(SetPlannedLoanLinkCommand request, CancellationToken cancellationToken)
    {
        var plan = await repository.GetForUpdateAsync(new PlannedTransactionId(request.PlannedTransactionId), cancellationToken)
            ?? throw new PlannedTransactionNotFoundException();
        if (!plan.IsActive)
        {
            throw new PlannedTransactionFinishedException();
        }

        if (plan.Direction != PlannedDirection.Expense)
        {
            throw new PlannedLinkRequiresExpenseException();
        }

        var loanId = new LoanId(request.LoanId);
        var loan = await loanLinkLookup.GetAsync(loanId, cancellationToken) ?? throw new PlannedLoanNotFoundException();
        var changesLoan = plan.LoanId != loanId;
        if (loan.IsCancelled && (changesLoan || plan.LoanLinkState != request.State)
                             && request.State is LoanLinkState.Pending or LoanLinkState.Confirmed)
        {
            throw new PlannedLoanCancelledException();
        }

        if (request.State == LoanLinkState.Confirmed)
        {
            if (plan.CurrencyId != loan.CurrencyId)
            {
                throw new PlannedLoanLinkCurrencyMismatchException();
            }

            var payments = loan.PaymentOperationIds.ToHashSet();
            var incompatible = plan.Executions.Count(e => !payments.Contains(e.OperationId));
            if (incompatible > 0)
            {
                throw new PlannedLoanLinkIncompatibleExecutionsException(incompatible);
            }
        }

        plan.SetLoanLink(loanId, request.State);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return PlannedTransactionDto.FromDomain(plan);
    }
}

/// <summary>DELETE /planned-transactions/{id}/loan-link: the plan becomes an independent flow (also for a finished plan).</summary>
public sealed record RemovePlannedLoanLinkCommand(Guid PlannedTransactionId) : IRequest<PlannedTransactionDto>, ICommand<PlannedTransactionDto>;

public sealed class RemovePlannedLoanLinkCommandHandler(IPlannedTransactionRepository repository, IPlanningUnitOfWork unitOfWork)
    : IRequestHandler<RemovePlannedLoanLinkCommand, PlannedTransactionDto>
{
    public async Task<PlannedTransactionDto> Handle(RemovePlannedLoanLinkCommand request, CancellationToken cancellationToken)
    {
        var plan = await repository.GetForUpdateAsync(new PlannedTransactionId(request.PlannedTransactionId), cancellationToken)
            ?? throw new PlannedTransactionNotFoundException();
        plan.RemoveLoanLink();
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return PlannedTransactionDto.FromDomain(plan);
    }
}

/// <summary>
/// PUT /planned-transactions/{id}/fund-link (ADR-0020 §2, R1b): the plan is a payment of the fund goal. The fund must exist,
/// be active and not be the reserve of a loan (its payments go by the loan schedule — link the plan to the loan instead).
/// </summary>
public sealed record SetPlannedFundLinkCommand(Guid PlannedTransactionId, Guid FundId)
    : IRequest<PlannedTransactionDto>, ICommand<PlannedTransactionDto>;

public sealed class SetPlannedFundLinkCommandHandler(
    IPlannedTransactionRepository repository,
    IPlanningUnitOfWork unitOfWork,
    IFundLinkLookup fundLinkLookup) : IRequestHandler<SetPlannedFundLinkCommand, PlannedTransactionDto>
{
    public async Task<PlannedTransactionDto> Handle(SetPlannedFundLinkCommand request, CancellationToken cancellationToken)
    {
        var plan = await repository.GetForUpdateAsync(new PlannedTransactionId(request.PlannedTransactionId), cancellationToken)
            ?? throw new PlannedTransactionNotFoundException();
        if (!plan.IsActive)
        {
            throw new PlannedTransactionFinishedException();
        }

        if (plan.Direction != PlannedDirection.Expense)
        {
            throw new PlannedLinkRequiresExpenseException();
        }

        var fundId = new FundId(request.FundId);
        var fund = await fundLinkLookup.GetAsync(fundId, cancellationToken) ?? throw new PlannedFundNotFoundException();
        if (fund.LinkedLoanId is not null)
        {
            throw new PlannedFundLinkedToLoanException();
        }

        if (!fund.IsActive && plan.FundId != fundId)
        {
            throw new PlannedFundClosedException();
        }

        plan.SetFundLink(fundId);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return PlannedTransactionDto.FromDomain(plan);
    }
}

/// <summary>DELETE /planned-transactions/{id}/fund-link.</summary>
public sealed record RemovePlannedFundLinkCommand(Guid PlannedTransactionId) : IRequest<PlannedTransactionDto>, ICommand<PlannedTransactionDto>;

public sealed class RemovePlannedFundLinkCommandHandler(IPlannedTransactionRepository repository, IPlanningUnitOfWork unitOfWork)
    : IRequestHandler<RemovePlannedFundLinkCommand, PlannedTransactionDto>
{
    public async Task<PlannedTransactionDto> Handle(RemovePlannedFundLinkCommand request, CancellationToken cancellationToken)
    {
        var plan = await repository.GetForUpdateAsync(new PlannedTransactionId(request.PlannedTransactionId), cancellationToken)
            ?? throw new PlannedTransactionNotFoundException();
        plan.RemoveFundLink();
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return PlannedTransactionDto.FromDomain(plan);
    }
}
