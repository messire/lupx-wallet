using LupexWallet.Operations.Domain;

namespace LupexWallet.Operations.Application;

/// <summary>
/// See OperationDateOutOfRangeException for the rationale behind the bounds. «Today» is the business date of the caller
/// (ADR-0020 §1, <see cref="LupexWallet.SharedKernel.IBusinessDateProvider"/>), not the UTC date.
/// </summary>
public static class OperationDateValidator
{
    public static void EnsureInRange(DateOnly operationDate, DateOnly accountingStartDate, DateOnly today)
    {
        if (operationDate < accountingStartDate || operationDate > today)
        {
            throw new OperationDateOutOfRangeException(operationDate, accountingStartDate, today);
        }
    }

    /// <summary>The same bounds for the date of a stated balance, with a message about the balance date.</summary>
    public static void EnsureStatedBalanceDateInRange(DateOnly date, DateOnly accountingStartDate, DateOnly today)
    {
        if (date < accountingStartDate || date > today)
        {
            throw new StatedBalanceDateOutOfRangeException(date, accountingStartDate, today);
        }
    }
}
