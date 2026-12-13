using LupexWallet.Debts.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Debts.Application;

// ---- Create (B3: created on its own, no operation) ----
public sealed record CreateLoanCommand(Guid CreditorId, string Name, Guid CurrencyId, decimal AmountToRepay, DateOnly StartDate)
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
        var creditorId = new CreditorId(request.CreditorId);
        var currencyId = new CurrencyId(request.CurrencyId);
        await references.EnsureCreditorAsync(creditorId, currentCreditorId: null, cancellationToken);
        await references.EnsureCurrencyAsync(currencyId, cancellationToken);
        var walletId = request.DefaultWalletId is { } w ? new WalletId(w) : (WalletId?)null;
        var expenseTypeId = request.ExpenseOperationTypeId is { } t ? new OperationTypeId(t) : (OperationTypeId?)null;
        await references.EnsureDefaultWalletAsync(walletId, currentWalletId: null, cancellationToken);
        await references.EnsureExpenseTypeAsync(expenseTypeId, currentOperationTypeId: null, cancellationToken);

        var loan = Loan.Create(
            LoanId.New(), creditorId, request.Name, new Money(request.AmountToRepay, currencyId), request.StartDate, walletId, expenseTypeId);
        repository.Add(loan);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return DebtsDtoMapper.ToDto(loan, PaymentFacts.Empty, (await businessDateProvider.GetAsync(cancellationToken)).Today);
    }
}

// ---- Update terms ----
public sealed record UpdateLoanCommand(Guid Id, Guid CreditorId, string Name, decimal AmountToRepay, DateOnly StartDate)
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
        var creditorId = new CreditorId(request.CreditorId);
        await references.EnsureCreditorAsync(creditorId, loan.CreditorId, cancellationToken);
        var walletId = request.DefaultWalletId is { } w ? new WalletId(w) : (WalletId?)null;
        var expenseTypeId = request.ExpenseOperationTypeId is { } t ? new OperationTypeId(t) : (OperationTypeId?)null;
        await references.EnsureDefaultWalletAsync(walletId, loan.DefaultWalletId, cancellationToken);
        await references.EnsureExpenseTypeAsync(expenseTypeId, loan.ExpenseOperationTypeId, cancellationToken);

        loan.Update(creditorId, request.Name, request.AmountToRepay, request.StartDate, walletId, expenseTypeId);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await LoanCommands.ToDtoAsync(loan, factsReader, cancellationToken);
    }
}

// ---- Replace the schedule (reschedule dates, change amounts) ----
public sealed record ReplaceLoanScheduleCommand(Guid Id, IReadOnlyList<LoanScheduleEntry> Items)
    : IRequest<LoanDto>, ICommand<LoanDto>;

public sealed class ReplaceLoanScheduleCommandHandler(ILoanRepository repository, IDebtsUnitOfWork unitOfWork, PaymentFactsReader factsReader)
    : IRequestHandler<ReplaceLoanScheduleCommand, LoanDto>
{
    public async Task<LoanDto> Handle(ReplaceLoanScheduleCommand request, CancellationToken cancellationToken)
    {
        var loan = await LoanCommands.LoadAsync(repository, request.Id, cancellationToken);
        loan.ReplaceSchedule(request.Items);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await LoanCommands.ToDtoAsync(loan, factsReader, cancellationToken);
    }
}

// ---- Generate N equal monthly payments ----
public sealed record GenerateLoanScheduleCommand(Guid Id, DateOnly FirstPaymentDate, int NumberOfPayments)
    : IRequest<LoanDto>, ICommand<LoanDto>;

public sealed class GenerateLoanScheduleCommandHandler(ILoanRepository repository, IDebtsUnitOfWork unitOfWork, PaymentFactsReader factsReader)
    : IRequestHandler<GenerateLoanScheduleCommand, LoanDto>
{
    public async Task<LoanDto> Handle(GenerateLoanScheduleCommand request, CancellationToken cancellationToken)
    {
        var loan = await LoanCommands.LoadAsync(repository, request.Id, cancellationToken);
        loan.GenerateSchedule(request.FirstPaymentDate, request.NumberOfPayments);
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
public sealed record ListLoansQuery(Guid? CreditorId, string? Cursor, int Limit) : IRequest<LoanPageDto>, IQuery<LoanPageDto>;

public sealed class ListLoansQueryHandler(ILoanRepository repository, PaymentFactsReader factsReader)
    : IRequestHandler<ListLoansQuery, LoanPageDto>
{
    public async Task<LoanPageDto> Handle(ListLoansQuery request, CancellationToken cancellationToken)
    {
        var page = await repository.ListAsync(
            request.CreditorId is { } c ? new CreditorId(c) : null,
            CreatedAtCursor.TryDecode(request.Cursor), CreatedAtCursor.ClampLimit(request.Limit), cancellationToken);

        var facts = await factsReader.ReadAsync(page.Items.SelectMany(l => l.Payments.Select(p => p.OperationId)), cancellationToken);
        var today = await factsReader.TodayAsync(cancellationToken);
        var nextCursor = page.HasMore && page.Items.Count > 0 ? CreatedAtCursor.Encode(page.Items[^1].CreatedAt) : null;
        return new LoanPageDto(page.Items.Select(l => DebtsDtoMapper.ToDto(l, facts, today)).ToList(), nextCursor, page.HasMore);
    }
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
