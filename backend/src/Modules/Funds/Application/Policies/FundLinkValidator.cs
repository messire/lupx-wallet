using LupexWallet.Debts.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Checks the optional loan link of a fund through the Debts-owned read port (ADR-0010 §4, B14):
/// the loan must exist, be in the fund currency and, for a new link, not be cancelled.
/// </summary>
public sealed class FundLinkValidator(IDebtObligationsLookup obligations)
{
    /// <param name="isNewLink">False when the link is unchanged: an already linked loan may have been cancelled since.</param>
    public async Task EnsureValidAsync(Guid? linkedLoanId, CurrencyId fundCurrencyId, bool isNewLink, CancellationToken cancellationToken)
    {
        if (linkedLoanId is not { } loanId)
        {
            return;
        }

        var loan = await obligations.FindLoanAsync(loanId, cancellationToken) ?? throw new FundLinkedLoanNotFoundException();
        if (loan.CurrencyId != fundCurrencyId)
        {
            throw new FundLinkCurrencyMismatchException();
        }

        if (isNewLink && loan.IsCancelled)
        {
            throw new FundLinkedObligationCancelledException();
        }
    }
}
