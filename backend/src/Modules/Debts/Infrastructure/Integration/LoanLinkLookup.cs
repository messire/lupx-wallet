using LupexWallet.Debts.Application;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Debts.Infrastructure;

/// <summary>Implementation of the Debts-owned port <see cref="ILoanLinkLookup"/> (ADR-0020 §2, R1b).</summary>
public sealed class LoanLinkLookup(DebtsDbContext dbContext) : ILoanLinkLookup
{
    public async Task<LoanLinkInfo?> GetAsync(LoanId loanId, CancellationToken cancellationToken)
    {
        var loan = await dbContext.Loans.AsNoTracking().AsSplitQuery().FirstOrDefaultAsync(l => l.Id == loanId, cancellationToken);
        return loan is null
            ? null
            : new LoanLinkInfo(loan.Id, loan.Name, loan.CurrencyId, loan.IsCancelled, loan.Payments.Select(p => p.OperationId).ToList());
    }
}
