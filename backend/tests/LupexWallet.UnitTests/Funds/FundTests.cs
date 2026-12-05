using FluentAssertions;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>Fund aggregate invariants (ADR-0010 §4, §8). The free-funds check lives in ReservationPolicy.</summary>
public sealed class FundTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly WalletId WalletA = new(Guid.NewGuid());
    private static readonly WalletId WalletB = new(Guid.NewGuid());

    private static Fund CreateFund(decimal target = 1000m, Guid? loanId = null) =>
        Fund.Create(FundId.New(), "Отпуск", target, Usd, creditorName: null, startDate: null, loanId);

    [Fact]
    public void Create_ValidFund_IsActiveWithoutReserve()
    {
        var fund = CreateFund();

        fund.Status.Should().Be(FundStatus.Active);
        fund.ReservedTotal().Should().Be(0m);
        fund.HasAllocationHistory.Should().BeFalse();
        fund.DomainEvents.Should().ContainSingle(e => e is FundCreated);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_EmptyName_Throws(string name)
    {
        var act = () => Fund.Create(FundId.New(), name, 1m, Usd, null, null, null);

        act.Should().Throw<FundNameRequiredException>();
    }

    [Fact]
    public void Create_TooLongName_Throws()
    {
        var act = () => Fund.Create(FundId.New(), new string('x', Fund.MaxNameLength + 1), 1m, Usd, null, null, null);

        act.Should().Throw<FundNameTooLongException>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_NonPositiveTarget_Throws(decimal target)
    {
        var act = () => CreateFund(target);

        act.Should().Throw<FundTargetAmountMustBePositiveException>();
    }

    [Fact]
    public void Create_WithCreditorAndStartDate_TrimsCreditor_BlankCreditorBecomesNull()
    {
        var date = new DateOnly(2026, 1, 15);
        var fund = Fund.Create(FundId.New(), "Долг Ивану", 500m, Usd, "  Иван  ", date, null);

        fund.CreditorName.Should().Be("Иван");
        fund.StartDate.Should().Be(date);
        Fund.Create(FundId.New(), "Отпуск", 1m, Usd, "   ", null, null).CreditorName.Should().BeNull();
    }

    [Fact]
    public void Create_TooLongCreditorName_Throws()
    {
        var act = () => Fund.Create(FundId.New(), "Долг", 1m, Usd, new string('x', Fund.MaxCreditorNameLength + 1), null, null);

        act.Should().Throw<FundCreditorNameTooLongException>();
    }

    [Fact]
    public void Reserve_SeveralWallets_SumsAllocations()
    {
        var fund = CreateFund();

        fund.Reserve(WalletA, Usd, 100m);
        fund.Reserve(WalletA, Usd, 50.5m);
        fund.Reserve(WalletB, Usd, 0.000001m);

        fund.AllocatedOn(WalletA).Should().Be(150.5m);
        fund.AllocatedOn(WalletB).Should().Be(0.000001m);
        fund.ReservedTotal().Should().Be(150.500001m);
        fund.Allocations.Should().HaveCount(2, "a second reserve on the same wallet increases its allocation");
        fund.DomainEvents.OfType<FundReserved>().Last().Should()
            .Match<FundReserved>(e => e.WalletId == WalletB && e.OldAllocation == 0m && e.NewAllocation == 0.000001m);
    }

    [Fact]
    public void Reserve_AccountInAnotherCurrency_KeepsTheAmountInTheAccountCurrency()
    {
        // ADR-0012 М3, open question 9 A: a reserve from an account of any currency, stored in the account currency.
        var fund = CreateFund();
        var eur = new CurrencyId(Guid.NewGuid());
        var eurAccount = AccountId.New();

        fund.Reserve(WalletA, eurAccount, eur, 10m);

        var allocation = fund.Allocations.Single();
        allocation.AccountId.Should().Be(eurAccount);
        allocation.WalletId.Should().Be(WalletA);
        allocation.CurrencyId.Should().Be(eur);
        allocation.Amount.Should().Be(10m);
        fund.DomainEvents.OfType<FundReserved>().Single().Should()
            .Match<FundReserved>(e => e.AccountId == eurAccount && e.CurrencyId == eur && e.NewAllocation == 10m);
    }

    [Fact]
    public void Reserve_TwoAccountsOfOneWallet_AreSeparateAllocations()
    {
        var fund = CreateFund();
        var eur = new CurrencyId(Guid.NewGuid());
        var eurAccount = AccountId.New();

        fund.Reserve(WalletA, Usd, 5m);
        fund.Reserve(WalletA, eurAccount, eur, 7m);
        fund.Release(eurAccount, 2m);

        fund.AllocatedOn(WalletA).Should().Be(5m);
        fund.AllocatedOn(eurAccount).Should().Be(5m);
        fund.Allocations.Should().HaveCount(2);
    }

    [Fact]
    public void Reserve_AgainOnAReleasedAllocation_ReusesIt_OnePerFundAndAccount()
    {
        // Issue #46 (Р7): an allocation is identified by the fund and the account; its currency is the account's and
        // never changes (ADR-0014 §7: FollowAccountCurrency is removed with the change of the wallet currency).
        var fund = CreateFund();
        fund.Reserve(WalletA, Usd, 5m);
        fund.Release(WalletA, 5m);

        fund.Reserve(WalletA, Usd, 3m);

        fund.Allocations.Should().ContainSingle().Which.Should().Match<FundAllocation>(a =>
            a.FundId == fund.Id && a.AccountId == WalletA.Account() && a.CurrencyId == Usd && a.Amount == 3m);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Reserve_NonPositiveAmount_Throws(decimal amount)
    {
        var fund = CreateFund();

        var act = () => fund.Reserve(WalletA, Usd, amount);

        act.Should().Throw<FundAmountMustBePositiveException>();
    }

    [Fact]
    public void Release_PartOfAllocation_DecreasesIt()
    {
        var fund = CreateFund();
        fund.Reserve(WalletA, Usd, 100m);

        fund.Release(WalletA, 40m);

        fund.AllocatedOn(WalletA).Should().Be(60m);
        fund.DomainEvents.OfType<FundReleased>().Single().Reason.Should().Be(FundReleaseReason.Manual);
    }

    [Fact]
    public void Release_MoreThanAllocation_Throws()
    {
        var fund = CreateFund();
        fund.Reserve(WalletA, Usd, 100m);

        var act = () => fund.Release(WalletA, 100.01m);

        act.Should().Throw<FundReleaseExceedsAllocationException>().Which.Allocated.Should().Be(100m);
    }

    [Fact]
    public void Release_WalletWithoutAllocation_Throws()
    {
        var fund = CreateFund();

        var act = () => fund.Release(WalletA, 1m);

        act.Should().Throw<FundReleaseExceedsAllocationException>();
    }

    [Fact]
    public void Release_WholeAllocation_KeepsTheHistory()
    {
        var fund = CreateFund();
        fund.Reserve(WalletA, Usd, 100m);

        fund.Release(WalletA, 100m);

        fund.ReservedTotal().Should().Be(0m);
        fund.HasAllocationHistory.Should().BeTrue();
        var act = () => fund.EnsureCanBeDeleted();
        act.Should().Throw<FundDeletionNotAllowedException>();
    }

    [Fact]
    public void ReleaseForPayment_CapsAtTheAllocation()
    {
        var fund = CreateFund();
        fund.Reserve(WalletA, Usd, 30m);

        var released = fund.ReleaseForPayment(WalletA, OperationId.New(), 50m);

        released.Should().Be(30m);
        fund.AllocatedOn(WalletA).Should().Be(0m);
        fund.DomainEvents.OfType<FundReleased>().Single().Reason.Should().Be(FundReleaseReason.LinkedPayment);
    }

    [Fact]
    public void ReleaseForPayment_LessThanAllocation_ReleasesTheAmount()
    {
        var fund = CreateFund();
        fund.Reserve(WalletA, Usd, 30m);

        fund.ReleaseForPayment(WalletA, OperationId.New(), 12m).Should().Be(12m);
        fund.AllocatedOn(WalletA).Should().Be(18m);
    }

    [Fact]
    public void ReleaseForPayment_OtherAccountOrClosedFund_ReleasesNothing()
    {
        var fund = CreateFund();
        fund.Reserve(WalletA, Usd, 30m);

        fund.ReleaseForPayment(WalletB, OperationId.New(), 10m).Should().Be(0m);
        fund.ReleaseForPayment(WalletA, AccountId.New(), OperationId.New(), 10m).Should().Be(0m, "another account of the same wallet");

        fund.Close();
        fund.ReleaseForPayment(WalletA, OperationId.New(), 10m).Should().Be(0m);
    }

    [Fact]
    public void Close_ReleasesAllAllocations()
    {
        var fund = CreateFund();
        fund.Reserve(WalletA, Usd, 30m);
        fund.Reserve(WalletB, Usd, 70m);
        fund.ClearDomainEvents();

        fund.Close();

        fund.Status.Should().Be(FundStatus.Closed);
        fund.ClosedAt.Should().NotBeNull();
        fund.ReservedTotal().Should().Be(0m);
        fund.DomainEvents.OfType<FundReleased>().Should().HaveCount(2)
            .And.OnlyContain(e => e.Reason == FundReleaseReason.FundClosed && e.NewAllocation == 0m);
        fund.DomainEvents.Should().ContainSingle(e => e is FundClosed);
    }

    [Fact]
    public void ClosedFund_RejectsChanges()
    {
        var fund = CreateFund();
        fund.Close();

        fund.Invoking(f => f.Reserve(WalletA, Usd, 1m)).Should().Throw<FundClosedException>();
        fund.Invoking(f => f.Release(WalletA, 1m)).Should().Throw<FundClosedException>();
        fund.Invoking(f => f.Update("Новое", 5m, Usd, null, null, null)).Should().Throw<FundClosedException>();
        fund.Invoking(f => f.Close()).Should().Throw<FundClosedException>();
    }

    [Fact]
    public void Update_CurrencyBeforeFirstReserve_IsAllowed()
    {
        var fund = CreateFund();
        var eur = new CurrencyId(Guid.NewGuid());

        var loanId = Guid.NewGuid();
        fund.Update(" Машина ", 5000m, eur, "Банк", new DateOnly(2026, 3, 1), loanId);

        fund.Name.Should().Be("Машина");
        fund.CurrencyId.Should().Be(eur);
        fund.TargetAmount.Should().Be(5000m);
        fund.CreditorName.Should().Be("Банк");
        fund.StartDate.Should().Be(new DateOnly(2026, 3, 1));
        fund.LinkedLoanId.Should().Be(loanId);
    }

    [Fact]
    public void Update_CurrencyAfterReserve_EvenReleased_Throws()
    {
        var fund = CreateFund();
        fund.Reserve(WalletA, Usd, 1m);
        fund.Release(WalletA, 1m);

        var act = () => fund.Update("Отпуск", 1000m, new CurrencyId(Guid.NewGuid()), null, null, null);

        act.Should().Throw<FundCurrencyChangeNotAllowedException>();
    }

    [Fact]
    public void Update_SameCurrencyAfterReserve_IsAllowed()
    {
        var fund = CreateFund();
        fund.Reserve(WalletA, Usd, 1m);

        fund.Update("Отпуск 2", 2000m, Usd, null, null, null);

        fund.TargetAmount.Should().Be(2000m);
    }

    [Fact]
    public void EnsureCanBeDeleted_WithoutAllocations_Passes()
    {
        var fund = CreateFund();

        fund.Invoking(f => f.EnsureCanBeDeleted()).Should().NotThrow();
    }
}
