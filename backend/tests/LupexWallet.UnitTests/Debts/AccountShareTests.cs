using FluentAssertions;
using LupexWallet.Debts.Application;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Debts;

/// <summary>
/// What an expense takes from each account it touches (ADR-0012 §2, ADR-0013 §5; issue #46, ADR-0014 §4: the postings
/// with a negative amount): account C — its own share, the other accounts — their spill postings, in the account
/// currency. Used to release fund reserves per account (B9).
/// </summary>
public sealed class AccountShareTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly WalletId Wallet = new(Guid.NewGuid());
    private static readonly AccountId AccountC = AccountId.New();
    private static readonly AccountId EurAccount = AccountId.New();

    private static PostingFact EurSpill(decimal taken, decimal covered) => TransactionFacts.Spill(EurAccount, Wallet, Eur, taken, covered);

    [Fact]
    public void Of_ExpenseWithSpill_GivesAccountCItsOwnShare_AndEachSpillItsAmount()
    {
        var shares = AccountShare.Of(TransactionFacts.Expense(OperationId.New(), Wallet, AccountC, Usd, 100m, spills: EurSpill(36m, 40m)));

        shares.Should().Equal(new AccountShare(AccountC, 60m), new AccountShare(EurAccount, 36m));
    }

    [Fact]
    public void Of_ExpenseFullyCoveredBySpill_SkipsAccountC()
    {
        var shares = AccountShare.Of(TransactionFacts.Expense(OperationId.New(), Wallet, AccountC, Usd, 50m, spills: EurSpill(45m, 50m)));

        shares.Should().ContainSingle().Which.Should().Be(new AccountShare(EurAccount, 45m));
    }

    [Fact]
    public void Of_RecordedOperation_TakesItsNegativePostings()
    {
        var operation = TransactionFacts.Recorded(OperationId.New(), Wallet, AccountC, Usd, 100m, new DateOnly(2026, 11, 1), EurSpill(36m, 40m));

        AccountShare.Of(operation).Should().Equal(new AccountShare(AccountC, 60m), new AccountShare(EurAccount, 36m));
    }

    [Fact]
    public void Of_Income_GivesNothing()
    {
        AccountShare.Of(TransactionFacts.Income(OperationId.New(), Wallet, AccountC, Usd, 30m)).Should().BeEmpty();
    }

    [Fact]
    public void PaymentFacts_ExpenseIsDecidedByKind_NotBySign()
    {
        // ADR-0014 §4 (issue #46, §1): a negative delta adjustment is not an expense; an expense fully covered by other
        // accounts (Main posting 0) is one; a deleted expense does not count.
        var adjustment = TransactionFacts.DeltaAdjustment(OperationId.New(), Wallet, AccountC, Usd, -40m);
        var covered = TransactionFacts.Expense(OperationId.New(), Wallet, AccountC, Usd, 50m, spills: EurSpill(45m, 50m));
        var deleted = TransactionFacts.Expense(OperationId.New(), Wallet, AccountC, Usd, 20m, isDeleted: true);
        var facts = new PaymentFacts(new[] { adjustment, covered, deleted }.ToDictionary(f => f.OperationId));

        facts.IsLiveExpense(adjustment.OperationId).Should().BeFalse();
        facts.IsLiveExpense(covered.OperationId).Should().BeTrue();
        facts.IsLiveExpense(deleted.OperationId).Should().BeFalse();
        facts.IsLiveExpense(OperationId.New()).Should().BeFalse();
        facts.CountedTotal([adjustment.OperationId, covered.OperationId, deleted.OperationId], Usd).Should().Be(50m);
        facts.CountedTotal([covered.OperationId], Eur).Should().Be(0m, "a payment counts only in the obligation's currency");
    }
}
