using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LupexWallet.Debts.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Debts.Application;

/// <summary>
/// Version of the state a schedule write is confirmed against (ADR-0026 §6): the schedule (position, date, amount, the
/// executed flag of ADR-0026 §10), the
/// cancellation, the stored amount to repay and every linked payment (is it counted, its counted amount). An edit, a soft
/// delete or a restore of a linked operation changes it without touching <c>Loan.UpdatedAt</c>. The business date and the
/// loan details (name, wallet, expense type) are not part of it. A short opaque string (SHA-256, 16 bytes, base64url).
/// </summary>
public static class LoanScheduleRevision
{
    public static string Compute(Loan loan, PaymentFacts facts)
    {
        var text = new StringBuilder()
            .Append(loan.Id.Value).Append('|')
            .Append(loan.IsCancelled ? 'C' : 'A').Append('|')
            .Append(Norm(loan.AmountToRepay.Amount)).Append('|');
        foreach (var item in loan.OrderedSchedule())
        {
            text.Append(item.Position.ToString(CultureInfo.InvariantCulture)).Append(':')
                .Append(item.DueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(':')
                .Append(Norm(item.Amount)).Append(item.IsExecuted ? ":E" : string.Empty).Append(';');
        }

        text.Append('|');
        foreach (var id in loan.Payments.Select(p => p.OperationId).OrderBy(x => x.Value))
        {
            var counted = facts.IsCounted(id, loan.CurrencyId);
            text.Append(id.Value).Append(':').Append(counted ? '1' : '0').Append(':')
                .Append(Norm(facts.CountedAmount(id, loan.CurrencyId))).Append(';');
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));
        return Convert.ToBase64String(hash, 0, 16).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>numeric keeps its scale (100 vs 100.00): the value without trailing zeros.</summary>
    private static string Norm(decimal value) => (value / 1.000000000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Payment facts of a loan held unchanged until the commit of a schedule write (ADR-0026 §6): read through Operations'
/// <see cref="IOperationFactLocks"/> after the loan row lock.
/// </summary>
public sealed class LockedPaymentFactsReader(IOperationFactLocks locks)
{
    public async Task<PaymentFacts> ReadAsync(IEnumerable<OperationId> operationIds, CancellationToken cancellationToken)
    {
        var ids = operationIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return PaymentFacts.Empty;
        }

        var facts = await locks.GetByIdsForShareAsync(ids, cancellationToken);
        return new PaymentFacts(facts.ToDictionary(x => x.OperationId));
    }
}
