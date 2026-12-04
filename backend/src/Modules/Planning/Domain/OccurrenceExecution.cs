using LupexWallet.SharedKernel;

namespace LupexWallet.Planning.Domain;

/// <summary>
/// Link between an occurrence and the real operation that executed it (ADR-0010 §6). Holds no copy of the
/// operation's amount, date, wallet or currency (issue #46, Р5): the executed amount is always the current
/// amount of the operation, read through IOperationFactsLookup (see OccurrenceProjector), so editing,
/// soft-deleting or restoring the operation is reflected without syncing.
/// The legacy column <c>planning.occurrence_executions.amount</c> stays in the table (nullable, not mapped)
/// until the contract migration (issue #46, ВОПРОС 1).
/// </summary>
public sealed class OccurrenceExecution
{
    public Guid Id { get; private set; }
    public DateOnly OccurrenceDate { get; private set; }
    public OperationId OperationId { get; private set; }
    public DateTimeOffset ExecutedAt { get; private set; }

    private OccurrenceExecution()
    {
        // Только для EF Core.
    }

    internal OccurrenceExecution(DateOnly occurrenceDate, OperationId operationId, DateTimeOffset executedAt)
    {
        Id = Guid.NewGuid();
        OccurrenceDate = occurrenceDate;
        OperationId = operationId;
        ExecutedAt = executedAt;
    }
}
