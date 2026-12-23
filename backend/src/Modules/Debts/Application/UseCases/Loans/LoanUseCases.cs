using LupexWallet.Debts.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Debts.Application;

// ---- Create (B3: created on its own, no operation; ADR-0026 §2: with its schedule, atomically) ----
public sealed record CreateLoanCommand(string CreditorName, string Name, Guid CurrencyId, LoanScheduleTerms Terms)
    : IRequest<LoanDto>, ICommand<LoanDto>
{
    /// <summary>R1b (ADR-0020 §2): wallet of the future payments; null — unknown.</summary>
    public Guid? DefaultWalletId { get; init; }

    /// <summary>R1b (ADR-0020 §2): expense type the payments count against in budgets; null — not mapped.</summary>
    public Guid? ExpenseOperationTypeId { get; init; }
}

public sealed class CreateLoanCommandHandler(
    ILoanRepository repository, IDebtsUnitOfWork unitOfWork, DebtsReferenceValidator references,
    IBusinessDateProvider businessDateProvider)
    : IRequestHandler<CreateLoanCommand, LoanDto>
{
    public async Task<LoanDto> Handle(CreateLoanCommand request, CancellationToken cancellationToken)
    {
        var currencyId = new CurrencyId(request.CurrencyId);
        await references.EnsureCurrencyAsync(currencyId, cancellationToken);
        var walletId = request.DefaultWalletId is { } w ? new WalletId(w) : (WalletId?)null;
        var expenseTypeId = request.ExpenseOperationTypeId is { } t ? new OperationTypeId(t) : (OperationTypeId?)null;
        await references.EnsureDefaultWalletAsync(walletId, currentWalletId: null, cancellationToken);
        await references.EnsureExpenseTypeAsync(expenseTypeId, currentOperationTypeId: null, cancellationToken);

        // ADR-0026 §10: items due before the business date of creation are stored executed.
        var today = (await businessDateProvider.GetAsync(cancellationToken)).Today;
        var loan = Loan.Create(LoanId.New(), request.CreditorName, request.Name, currencyId, request.Terms, today, walletId, expenseTypeId);
        repository.Add(loan);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return DebtsDtoMapper.ToDto(loan, PaymentFacts.Empty, today);
    }
}

// ---- Preview the schedule of new terms (ADR-0026 §2: the form shows the total and the derived term before saving) ----
public sealed record PreviewLoanScheduleTermsQuery(LoanScheduleTerms Terms) : IRequest<LoanSchedulePreviewDto>, IQuery<LoanSchedulePreviewDto>;

public sealed class PreviewLoanScheduleTermsQueryHandler(IBusinessDateProvider businessDateProvider)
    : IRequestHandler<PreviewLoanScheduleTermsQuery, LoanSchedulePreviewDto>
{
    public async Task<LoanSchedulePreviewDto> Handle(PreviewLoanScheduleTermsQuery request, CancellationToken cancellationToken)
    {
        // The same generation as creation (ADR-0026 §10): items due before the business date will be executed.
        var today = (await businessDateProvider.GetAsync(cancellationToken)).Today;
        var entries = request.Terms.GenerateForCreation(today);
        var total = entries.Sum(x => x.Amount);
        var executed = entries.Where(x => x.IsExecuted).ToList();
        return new LoanSchedulePreviewDto(
            entries.Select(x => new LoanScheduleTermsItemDto(x.Position, x.DueDate, x.Amount, x.IsExecuted)).ToList(),
            entries.Count, entries[0].DueDate, entries[^1].DueDate, total)
        {
            ExecutedCount = executed.Count,
            ExecutedAmount = executed.Sum(x => x.Amount),
            RemainingAmount = total - executed.Sum(x => x.Amount),
        };
    }
}

// ---- Update details (ADR-0026 §2: never the schedule or the amount to repay) ----
public sealed record UpdateLoanCommand(Guid Id, string CreditorName, string Name, DateOnly? StartDate)
    : IRequest<LoanDto>, ICommand<LoanDto>
{
    /// <summary>R1b: all fields are passed in full — null clears the default wallet.</summary>
    public Guid? DefaultWalletId { get; init; }

    /// <summary>R1b: null clears the expense type mapping.</summary>
    public Guid? ExpenseOperationTypeId { get; init; }
}

public sealed class UpdateLoanCommandHandler(
    ILoanRepository repository, IDebtsUnitOfWork unitOfWork, DebtsReferenceValidator references, PaymentFactsReader factsReader)
    : IRequestHandler<UpdateLoanCommand, LoanDto>
{
    public async Task<LoanDto> Handle(UpdateLoanCommand request, CancellationToken cancellationToken)
    {
        var loan = await LoanCommands.LoadAsync(repository, request.Id, cancellationToken);
        var walletId = request.DefaultWalletId is { } w ? new WalletId(w) : (WalletId?)null;
        var expenseTypeId = request.ExpenseOperationTypeId is { } t ? new OperationTypeId(t) : (OperationTypeId?)null;
        await references.EnsureDefaultWalletAsync(walletId, loan.DefaultWalletId, cancellationToken);
        await references.EnsureExpenseTypeAsync(expenseTypeId, loan.ExpenseOperationTypeId, cancellationToken);

        loan.UpdateDetails(request.CreditorName, request.Name, request.StartDate, walletId, expenseTypeId);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await LoanCommands.ToDtoAsync(loan, factsReader, cancellationToken);
    }
}

// ---- Cancel ----
public sealed record CancelLoanCommand(Guid Id) : IRequest<LoanDto>, ICommand<LoanDto>;

public sealed class CancelLoanCommandHandler(ILoanRepository repository, IDebtsUnitOfWork unitOfWork, PaymentFactsReader factsReader)
    : IRequestHandler<CancelLoanCommand, LoanDto>
{
    public async Task<LoanDto> Handle(CancelLoanCommand request, CancellationToken cancellationToken)
    {
        var loan = await LoanCommands.LoadAsync(repository, request.Id, cancellationToken);
        loan.Cancel();
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await LoanCommands.ToDtoAsync(loan, factsReader, cancellationToken);
    }
}

// ---- Delete (ADR-0010 §8: only without payments) ----
public sealed record DeleteLoanCommand(Guid Id) : IRequest, ICommand<Unit>;

public sealed class DeleteLoanCommandHandler(ILoanRepository repository, IDebtsUnitOfWork unitOfWork)
    : IRequestHandler<DeleteLoanCommand>
{
    public async Task Handle(DeleteLoanCommand request, CancellationToken cancellationToken)
    {
        var loan = await LoanCommands.LoadAsync(repository, request.Id, cancellationToken);
        loan.EnsureCanBeDeleted();
        loan.MarkAsDeleted();
        repository.Remove(loan);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

// ---- Record a payment (B4): expense in the loan currency from any wallet (К9), created in the same transaction ----
public sealed record RecordLoanPaymentCommand(Guid LoanId, Guid WalletId, Guid OperationTypeId, decimal Amount, DateOnly PaymentDate)
    : IRequest<LoanDto>, ICommand<LoanDto>
{
    /// <summary>Explicit spill parts from other accounts (ADR-0012 М7); null — the server computes them.</summary>
    public IReadOnlyList<OperationPartInput>? Parts { get; init; }
}

public sealed class RecordLoanPaymentCommandHandler(
    ILoanRepository repository,
    IDebtsUnitOfWork unitOfWork,
    PaymentFactsReader factsReader,
    ExpensePaymentRecorder paymentRecorder) : IRequestHandler<RecordLoanPaymentCommand, LoanDto>
{
    public async Task<LoanDto> Handle(RecordLoanPaymentCommand request, CancellationToken cancellationToken)
    {
        // Row lock: two concurrent payments must not both pass the "amount <= remaining" check.
        var loan = await LoanCommands.LoadAsync(repository, request.LoanId, cancellationToken);
        var walletId = new WalletId(request.WalletId);
        var operationTypeId = new OperationTypeId(request.OperationTypeId);

        var facts = await factsReader.ReadAsync(loan.Payments.Select(x => x.OperationId), cancellationToken);
        var counted = facts.CountedTotal(loan.Payments.Select(x => x.OperationId), loan.CurrencyId);

        await paymentRecorder.ValidateAsync(walletId, loan.CurrencyId, operationTypeId, request.PaymentDate, cancellationToken);
        loan.EnsureCanAcceptPayment(new Money(request.Amount, loan.CurrencyId), counted);

        var operation = await paymentRecorder.RecordAsync(
            walletId, operationTypeId, loan.CurrencyId, request.Amount, request.PaymentDate, request.Parts, cancellationToken);
        var shares = AccountShare.Of(operation).Select(s => new LoanPaymentAccountShare(s.AccountId, s.Amount)).ToList();
        loan.RecordPayment(
            operation.OperationId, walletId, new Money(operation.Amount, operation.CurrencyId), operation.OperationDate, counted, shares);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await LoanCommands.ToDtoAsync(loan, factsReader, cancellationToken);
    }
}

// ---- Get ----
public sealed record GetLoanQuery(Guid Id) : IRequest<LoanDto?>, IQuery<LoanDto?>;

public sealed class GetLoanQueryHandler(ILoanRepository repository, PaymentFactsReader factsReader)
    : IRequestHandler<GetLoanQuery, LoanDto?>
{
    public async Task<LoanDto?> Handle(GetLoanQuery request, CancellationToken cancellationToken)
    {
        var loan = await repository.GetByIdAsync(new LoanId(request.Id), cancellationToken);
        return loan is null ? null : await LoanCommands.ToDtoAsync(loan, factsReader, cancellationToken);
    }
}

// ---- List ----
public sealed record ListLoansQuery(string? CreditorName, string? Cursor, int Limit) : IRequest<LoanPageDto>, IQuery<LoanPageDto>;

public sealed class ListLoansQueryHandler(ILoanRepository repository, PaymentFactsReader factsReader)
    : IRequestHandler<ListLoansQuery, LoanPageDto>
{
    public async Task<LoanPageDto> Handle(ListLoansQuery request, CancellationToken cancellationToken)
    {
        var page = await repository.ListAsync(
            string.IsNullOrWhiteSpace(request.CreditorName) ? null : request.CreditorName.Trim(),
            CreatedAtCursor.TryDecode(request.Cursor), CreatedAtCursor.ClampLimit(request.Limit), cancellationToken);

        var facts = await factsReader.ReadAsync(page.Items.SelectMany(l => l.Payments.Select(p => p.OperationId)), cancellationToken);
        var today = await factsReader.TodayAsync(cancellationToken);
        var nextCursor = page.HasMore && page.Items.Count > 0 ? CreatedAtCursor.Encode(page.Items[^1].CreatedAt) : null;
        return new LoanPageDto(page.Items.Select(l => DebtsDtoMapper.ToDto(l, facts, today)).ToList(), nextCursor, page.HasMore);
    }
}

// ---- Creditor names for suggestions (issue #140: no dictionary, names of all saved loans, cancelled and repaid included) ----
public sealed record ListLoanCreditorNamesQuery : IRequest<IReadOnlyList<string>>, IQuery<IReadOnlyList<string>>;

public sealed class ListLoanCreditorNamesQueryHandler(ILoanRepository repository)
    : IRequestHandler<ListLoanCreditorNamesQuery, IReadOnlyList<string>>
{
    public Task<IReadOnlyList<string>> Handle(ListLoanCreditorNamesQuery request, CancellationToken cancellationToken) =>
        repository.ListCreditorNamesAsync(cancellationToken);
}

internal static class LoanCommands
{
    public static async Task<Loan> LoadAsync(ILoanRepository repository, Guid id, CancellationToken cancellationToken) =>
        await repository.GetForUpdateAsync(new LoanId(id), cancellationToken)
        ?? throw new KeyNotFoundException($"Loan {id} не найден.");

    public static async Task<LoanDto> ToDtoAsync(Loan loan, PaymentFactsReader factsReader, CancellationToken cancellationToken)
    {
        var facts = await factsReader.ReadAsync(loan.Payments.Select(x => x.OperationId), cancellationToken);
        return DebtsDtoMapper.ToDto(loan, facts, await factsReader.TodayAsync(cancellationToken));
    }
}
