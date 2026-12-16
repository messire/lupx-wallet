using LupexWallet.Debts.Domain;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Debts.Application;

// Schedule writes and their previews (ADR-0026 §3–§7, issue #121). A write: the loan row lock (GetForUpdateAsync) → share
// locks of the linked operations in ascending id (LockedPaymentFactsReader) → the revision recomputed and compared with the
// confirmed one (409 on a mismatch, nothing written) → the plan from this one snapshot → apply → one SaveChanges, all in the
// command transaction. A preview: the same planning function on a snapshot read (ISnapshotQuery), with its revision.

/// <summary>Change the payment amount of one item, or of it and every following open item.</summary>
public sealed record ChangeLoanScheduleAmountCommand(
    Guid Id, int Position, decimal Amount, LoanScheduleAmountScope Scope, string ExpectedRevision, bool AcceptLegacyReconciliation)
    : IRequest<LoanDto>, ICommand<LoanDto>;

public sealed class ChangeLoanScheduleAmountCommandHandler(
    ILoanRepository repository, IDebtsUnitOfWork unitOfWork, LockedPaymentFactsReader lockedFacts, PaymentFactsReader factsReader)
    : IRequestHandler<ChangeLoanScheduleAmountCommand, LoanDto>
{
    public Task<LoanDto> Handle(ChangeLoanScheduleAmountCommand request, CancellationToken cancellationToken) =>
        LoanScheduleWrite.ExecuteAsync(
            repository, unitOfWork, lockedFacts, factsReader, request.Id, request.ExpectedRevision,
            (loan, paid, today) => loan.ChangeScheduleAmount(
                request.Position, request.Amount, request.Scope, paid, today, request.AcceptLegacyReconciliation),
            cancellationToken);
}

/// <summary>Explicit structure edit of the schedule (PUT schedule).</summary>
public sealed record ReplaceLoanScheduleCommand(
    Guid Id, IReadOnlyList<LoanScheduleItemInput> Items, string ExpectedRevision, bool AcceptLegacyReconciliation)
    : IRequest<LoanDto>, ICommand<LoanDto>;

public sealed class ReplaceLoanScheduleCommandHandler(
    ILoanRepository repository, IDebtsUnitOfWork unitOfWork, LockedPaymentFactsReader lockedFacts, PaymentFactsReader factsReader)
    : IRequestHandler<ReplaceLoanScheduleCommand, LoanDto>
{
    public Task<LoanDto> Handle(ReplaceLoanScheduleCommand request, CancellationToken cancellationToken) =>
        LoanScheduleWrite.ExecuteAsync(
            repository, unitOfWork, lockedFacts, factsReader, request.Id, request.ExpectedRevision,
            (loan, paid, today) => loan.ReplaceSchedule(request.Items, paid, today, request.AcceptLegacyReconciliation),
            cancellationToken);
}

/// <summary>«Fill the schedule» of a legacy loan with an empty schedule (POST schedule/generate).</summary>
public sealed record GenerateLoanScheduleCommand(
    Guid Id, LoanScheduleTerms Terms, string ExpectedRevision, bool AcceptLegacyReconciliation)
    : IRequest<LoanDto>, ICommand<LoanDto>;

public sealed class GenerateLoanScheduleCommandHandler(
    ILoanRepository repository, IDebtsUnitOfWork unitOfWork, LockedPaymentFactsReader lockedFacts, PaymentFactsReader factsReader)
    : IRequestHandler<GenerateLoanScheduleCommand, LoanDto>
{
    public Task<LoanDto> Handle(GenerateLoanScheduleCommand request, CancellationToken cancellationToken) =>
        LoanScheduleWrite.ExecuteAsync(
            repository, unitOfWork, lockedFacts, factsReader, request.Id, request.ExpectedRevision,
            (loan, paid, today) => loan.FillSchedule(request.Terms, paid, today, request.AcceptLegacyReconciliation),
            cancellationToken);
}

/// <summary>
/// Preview of a schedule write; Kind selects the planning function, the other fields are its input. A snapshot query
/// (ADR-0017 §9, review #121 N3): the loan and the payment facts of Operations come from one RepeatableRead snapshot, so the
/// previewed revision always describes a state that existed.
/// </summary>
public sealed record PreviewLoanScheduleChangeQuery(Guid Id, LoanScheduleChangeKind Kind)
    : IRequest<LoanScheduleChangePreviewDto>, ISnapshotQuery<LoanScheduleChangePreviewDto>
{
    public int Position { get; init; }

    public decimal Amount { get; init; }

    public LoanScheduleAmountScope Scope { get; init; }

    public IReadOnlyList<LoanScheduleItemInput> Items { get; init; } = [];

    public LoanScheduleTerms? Terms { get; init; }
}

public sealed class PreviewLoanScheduleChangeQueryHandler(ILoanRepository repository, PaymentFactsReader factsReader)
    : IRequestHandler<PreviewLoanScheduleChangeQuery, LoanScheduleChangePreviewDto>
{
    public async Task<LoanScheduleChangePreviewDto> Handle(PreviewLoanScheduleChangeQuery request, CancellationToken cancellationToken)
    {
        var loan = await repository.GetByIdAsync(new LoanId(request.Id), cancellationToken)
            ?? throw new KeyNotFoundException($"Loan {request.Id} не найден.");
        var facts = await factsReader.ReadAsync(loan.Payments.Select(x => x.OperationId), cancellationToken);
        var paid = facts.CountedTotal(loan.Payments.Select(x => x.OperationId), loan.CurrencyId);
        var today = await factsReader.TodayAsync(cancellationToken);
        var plan = request.Kind switch
        {
            LoanScheduleChangeKind.Amount => loan.PlanAmountChange(request.Position, request.Amount, request.Scope, paid, today),
            LoanScheduleChangeKind.Structure => loan.PlanReplace(request.Items, paid, today),
            _ => loan.PlanFill(request.Terms ?? throw new ArgumentException("Terms are required.", nameof(request)), paid, today),
        };
        return LoanScheduleChangePreviewDto.From(loan, plan, LoanScheduleRevision.Compute(loan, facts));
    }
}

internal static class LoanScheduleWrite
{
    public static async Task<LoanDto> ExecuteAsync(
        ILoanRepository repository,
        IDebtsUnitOfWork unitOfWork,
        LockedPaymentFactsReader lockedFacts,
        PaymentFactsReader factsReader,
        Guid id,
        string expectedRevision,
        Action<Loan, decimal, DateOnly> write,
        CancellationToken cancellationToken)
    {
        var loan = await LoanCommands.LoadAsync(repository, id, cancellationToken);
        var facts = await lockedFacts.ReadAsync(loan.Payments.Select(x => x.OperationId), cancellationToken);
        if (!string.Equals(LoanScheduleRevision.Compute(loan, facts), expectedRevision, StringComparison.Ordinal))
        {
            throw new LoanScheduleRevisionMismatchException();
        }

        var paid = facts.CountedTotal(loan.Payments.Select(x => x.OperationId), loan.CurrencyId);
        var today = await factsReader.TodayAsync(cancellationToken);
        write(loan, paid, today);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return DebtsDtoMapper.ToDto(loan, facts, today);
    }
}
