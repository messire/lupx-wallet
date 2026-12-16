using FluentAssertions;
using LupexWallet.Debts.Application;
using LupexWallet.Debts.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Debts;

/// <summary>
/// The revision a schedule write is confirmed against (ADR-0026 §6): the schedule, the total/status and the payment facts —
/// an edit, a soft delete or a restore of a linked operation changes it although the loan itself is untouched.
/// </summary>
public sealed class LoanScheduleRevisionTests
{
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly WalletId Wallet = WalletId.New();
    private static readonly AccountId Account = AccountId.New();

    private static (Loan Loan, OperationId Op) LoanWithPayment()
    {
        var loan = LoanFixtures.New(Eur, 500m, new DateOnly(2026, 12, 1), 3);
        var op = OperationId.New();
        loan.RecordPayment(op, Wallet, new Money(500m, Eur), new DateOnly(2026, 12, 1), 0m);
        return (loan, op);
    }

    private static PaymentFacts Facts(OperationId op, decimal amount, bool deleted = false) =>
        new(new Dictionary<OperationId, OperationFact> { [op] = TransactionFacts.Expense(op, Wallet, Account, Eur, amount, isDeleted: deleted) });

    [Fact]
    public void LinkedOperation_Edit_SoftDelete_Restore_ChangeTheRevision_WithoutTouchingTheLoan()
    {
        var (loan, op) = LoanWithPayment();
        var updatedAt = loan.UpdatedAt;

        var original = LoanScheduleRevision.Compute(loan, Facts(op, 500m));
        var edited = LoanScheduleRevision.Compute(loan, Facts(op, 450m));
        var deleted = LoanScheduleRevision.Compute(loan, Facts(op, 500m, deleted: true));
        var restored = LoanScheduleRevision.Compute(loan, Facts(op, 500m));

        edited.Should().NotBe(original);
        deleted.Should().NotBe(original);
        restored.Should().Be(original);
        loan.UpdatedAt.Should().Be(updatedAt);
    }

    [Fact]
    public void ScheduleChange_And_Cancel_ChangeIt_Details_And_NumericScale_DoNot()
    {
        var (loan, op) = LoanWithPayment();
        var facts = Facts(op, 500m);
        var original = LoanScheduleRevision.Compute(loan, facts);

        LoanScheduleRevision.Compute(loan, Facts(op, 500.00m)).Should().Be(original, "numeric keeps its scale; the value is the same");
        loan.UpdateDetails(CreditorId.New(), "Другое имя", null, WalletId.New());
        LoanScheduleRevision.Compute(loan, facts).Should().Be(original);

        loan.ChangeScheduleAmount(2, 400m, LoanScheduleAmountScope.Single, 500m, new DateOnly(2026, 12, 16), false);
        var changed = LoanScheduleRevision.Compute(loan, facts);
        changed.Should().NotBe(original);

        loan.Cancel();
        LoanScheduleRevision.Compute(loan, facts).Should().NotBe(changed);
    }
}
