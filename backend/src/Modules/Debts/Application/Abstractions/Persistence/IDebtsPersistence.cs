using LupexWallet.Debts.Domain;
using LupexWallet.SharedKernel;

namespace LupexWallet.Debts.Application;

public interface ILoanRepository
{
    void Add(Loan loan);
    void Remove(Loan loan);
    Task<Loan?> GetByIdAsync(LoanId id, CancellationToken cancellationToken);

    /// <summary>Locks the row until the transaction ends (SELECT ... FOR UPDATE), then loads the aggregate.</summary>
    Task<Loan?> GetForUpdateAsync(LoanId id, CancellationToken cancellationToken);

    /// <summary>
    /// Ordered by CreatedAt. <paramref name="creditorName"/> — the creditor filter (issue #140): the stored name equals it
    /// ignoring case and edge spaces.
    /// </summary>
    Task<PageResult<Loan>> ListAsync(string? creditorName, DateTimeOffset? afterCreatedAt, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// Creditor names of all loans, cancelled and repaid ones included (issue #140 — suggestions): one per name ignoring case
    /// and edge spaces (the spelling of the most recently changed loan), ordered by name.
    /// </summary>
    Task<IReadOnlyList<string>> ListCreditorNamesAsync(CancellationToken cancellationToken);
}

public interface IDebtsUnitOfWork
{
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public sealed record PageResult<T>(IReadOnlyList<T> Items, bool HasMore);
