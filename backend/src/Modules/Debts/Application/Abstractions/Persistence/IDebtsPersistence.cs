using LupexWallet.Debts.Domain;
using LupexWallet.SharedKernel;

namespace LupexWallet.Debts.Application;

public interface ICreditorRepository
{
    void Add(Creditor creditor);
    void Remove(Creditor creditor);
    Task<Creditor?> GetByIdAsync(CreditorId id, CancellationToken cancellationToken);
    Task<IReadOnlyList<Creditor>> GetByIdsAsync(IReadOnlyCollection<CreditorId> ids, CancellationToken cancellationToken);

    /// <summary>Ordered by (Name, CreatedAt).</summary>
    Task<PageResult<Creditor>> ListAsync(bool includeInactive, CreditorCursor? afterCursor, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// Referenced by any loan, cancelled ones included, or by a legacy row of debts.debts (kept until the owner
    /// approves dropping it, ADR-0010 B16): its FK to the creditor would reject a physical delete.
    /// </summary>
    Task<bool> IsUsedAsync(CreditorId id, CancellationToken cancellationToken);
}

public interface ILoanRepository
{
    void Add(Loan loan);
    void Remove(Loan loan);
    Task<Loan?> GetByIdAsync(LoanId id, CancellationToken cancellationToken);

    /// <summary>Locks the row until the transaction ends (SELECT ... FOR UPDATE), then loads the aggregate.</summary>
    Task<Loan?> GetForUpdateAsync(LoanId id, CancellationToken cancellationToken);

    /// <summary>Ordered by CreatedAt.</summary>
    Task<PageResult<Loan>> ListAsync(CreditorId? creditorId, DateTimeOffset? afterCreatedAt, int limit, CancellationToken cancellationToken);
}

public interface IDebtsUnitOfWork
{
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public sealed record PageResult<T>(IReadOnlyList<T> Items, bool HasMore);
