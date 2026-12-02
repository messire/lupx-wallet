using FluentAssertions;
using LupexWallet.Debts.Application;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Debts;

/// <summary>
/// What an expense takes from each account it touches (ADR-0012 §2, ADR-0013 §5): account C — its own share, the other
/// accounts — their spill parts, in the account currency. Used to release fund reserves per account (B9).
/// </summary>
public sealed class AccountShareTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly WalletId Wallet = new(Guid.NewGuid());
    private static readonly AccountId AccountC = AccountId.New();
    private static readonly AccountId EurAccount = AccountId.New();

    private static OperationFact Fact(decimal amount, decimal appliedDelta, AccountId? accountId, params OperationPartFact[] parts) =>
        new(OperationId.New(), Wallet, OperationTypeId.New(), Usd, amount, appliedDelta, new DateOnly(2026, 11, 1),
            IsTransferLeg: false, IsCorrection: false, IsDeleted: false, accountId, parts);

    [Fact]
    public void Of_ExpenseWithSpill_GivesAccountCItsOwnShare_AndEachPartItsAmount()
    {
        var shares = AccountShare.Of(Fact(100m, -60m, AccountC, new OperationPartFact(EurAccount, Eur, -36m, 40m, 0.9m, false)));

        shares.Should().BeEquivalentTo(new[] { new AccountShare(AccountC, 60m), new AccountShare(EurAccount, 36m) });
    }

    [Fact]
    public void Of_ExpenseFullyCoveredBySpill_SkipsAccountC()
    {
        var shares = AccountShare.Of(Fact(50m, 0m, AccountC, new OperationPartFact(EurAccount, Eur, -45m, 50m, 0.9m, false)));

        shares.Should().ContainSingle().Which.Should().Be(new AccountShare(EurAccount, 45m));
    }

    [Fact]
    public void Of_OperationWithoutAccount_IsAttributedToTheMigratedWalletAccount()
    {
        var shares = AccountShare.Of(Fact(30m, -30m, accountId: null));

        shares.Should().ContainSingle().Which.Should().Be(new AccountShare(AccountId.OfMigratedWallet(Wallet), 30m));
    }

    [Fact]
    public void Of_RecordedOperation_ComputesTheOwnShareFromTheCoveredAmounts()
    {
        var operation = new RecordedOperation(
            OperationId.New(), Wallet, Usd, 100m, new DateOnly(2026, 11, 1), AccountC,
            [new OperationPartFact(EurAccount, Eur, -36m, 40m, 0.9m, false)]);

        AccountShare.Of(operation).Should().BeEquivalentTo(new[] { new AccountShare(AccountC, 60m), new AccountShare(EurAccount, 36m) });
    }

    [Fact]
    public void Of_NonExpense_GivesNothing()
    {
        AccountShare.Of(Fact(30m, 30m, AccountC)).Should().BeEmpty();
    }
}
