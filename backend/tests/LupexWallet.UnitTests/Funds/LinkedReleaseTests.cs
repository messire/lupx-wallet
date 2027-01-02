using FluentAssertions;
using LupexWallet.Debts.Application;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>
/// ADR-0010 §4, B9; ADR-0032 §4 (#159): a linked payment releases the reserve and remembers it per operation, position and paying
/// account; the lines replace the distribution of the operation; deleting the expense restores exactly the released nominal once
/// (no free-funds limit); the loan link is validated against Debts.
/// </summary>
public sealed class LinkedReleaseTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly WalletId WalletA = new(Guid.NewGuid());
    private static readonly OperationId Payment = new(Guid.NewGuid());

    private static Fund LinkedFund() => Fund.Create(FundId.New(), "На кредит", 1000m, Usd, null, null, Guid.NewGuid());

    // ---- Domain (contract #159 §1.2; D1–D3) ----

    [Fact]
    public void ReleaseForPayment_RemembersTheReleasedAmountPerOperation()
    {
        var fund = LinkedFund();
        fund.Reserve(WalletA, Usd, 100m);

        var released = fund.ReleaseForPayment(WalletA, Payment, 30m);

        released.Should().Be(30m);
        fund.AllocatedOn(WalletA).Should().Be(70m);
        fund.ReleasedBy(Payment, WalletA).Should().Be(30m);
        fund.DomainEvents.OfType<FundReleased>().Last().Should().Match<FundReleased>(e =>
            e.Reason == FundReleaseReason.LinkedPayment && e.OperationId == Payment);
    }

    [Fact]
    public void ReleaseForPayment_NoAllocation_ReleasesNothingAndRemembersNothing()
    {
        var fund = LinkedFund();

        fund.ReleaseForPayment(WalletA, Payment, 30m).Should().Be(0m);
        fund.LinkedReleases.Should().BeEmpty();
    }

    [Fact]
    public void D1_ReleaseForPayment_SameLinesAgain_IsANoOpWithoutEvents()
    {
        var fund = LinkedFund();
        var position = fund.Reserve(WalletA, WalletA.Account(), Usd, 100m);
        var lines = new[] { FundTestExtensions.SameCurrencyLine(position.Id, WalletA.Account(), 40m) };
        fund.ReleaseForPayment(Payment, lines);
        fund.ClearDomainEvents();

        fund.ReleaseForPayment(Payment, lines).Should().ContainSingle().Which.Amount.Should().Be(40m);

        fund.DomainEvents.Should().BeEmpty();
        position.Amount.Should().Be(60m);
    }

    [Fact]
    public void D2_RestorePaymentRelease_Twice_RestoresExactlyOnce()
    {
        var fund = LinkedFund();
        var position = fund.Reserve(WalletA, WalletA.Account(), Usd, 100m);
        var general = fund.Reserve(WalletA, null, Eur, 200m);
        fund.ReleaseForPayment(Payment,
        [
            FundTestExtensions.SameCurrencyLine(position.Id, WalletA.Account(), 100m),
            new PaymentReleaseLine(general.Id, WalletA.Account(), 165m, 150m, 0.909090909m, ReleaseRateKind.Historical, new DateOnly(2026, 1, 1)),
        ]);
        fund.ClearDomainEvents();

        fund.RestorePaymentRelease(Payment).Should().Be(250m);
        fund.RestorePaymentRelease(Payment).Should().Be(0m);

        position.Amount.Should().Be(100m);
        general.Amount.Should().Be(200m);
        fund.DomainEvents.OfType<FundReserved>().Should().HaveCount(2)
            .And.OnlyContain(e => e.Reason == FundReserveReason.LinkedPaymentDeleted && e.OperationId == Payment);
        fund.LinkedReleases.Should().HaveCount(2).And.OnlyContain(r => r.Amount == 0m, "the lines stay as the history");
    }

    [Fact]
    public void D3_ClosedFund_ReleaseAndRestoreAreNoOps()
    {
        var fund = LinkedFund();
        var position = fund.Reserve(WalletA, WalletA.Account(), Usd, 100m);
        fund.ReleaseForPayment(Payment, [FundTestExtensions.SameCurrencyLine(position.Id, WalletA.Account(), 60m)]);
        fund.Close();
        fund.ClearDomainEvents();

        fund.ReleaseForPayment(OperationId.New(), [FundTestExtensions.SameCurrencyLine(position.Id, WalletA.Account(), 1m)]).Should().BeEmpty();
        fund.RestorePaymentRelease(Payment).Should().Be(0m);
        fund.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void ReleaseForPayment_NewLines_CancelTheOldDistributionAndApplyTheNewOne()
    {
        var fund = LinkedFund();
        var position = fund.Reserve(WalletA, WalletA.Account(), Usd, 100m);
        fund.ReleaseForPayment(Payment, [FundTestExtensions.SameCurrencyLine(position.Id, WalletA.Account(), 100m)]);
        fund.ClearDomainEvents();

        fund.ReleaseForPayment(Payment, [FundTestExtensions.SameCurrencyLine(position.Id, WalletA.Account(), 50m)]);

        position.Amount.Should().Be(50m);
        fund.DomainEvents.OfType<FundReserved>().Should().ContainSingle().Which.Amount.Should().Be(100m);
        fund.DomainEvents.OfType<FundReleased>().Should().ContainSingle().Which.Amount.Should().Be(50m);
        fund.LinkedReleases.Should().ContainSingle().Which.Amount.Should().Be(50m);
    }

    [Fact]
    public void ReleaseForPayment_LinesAboveTheNominalAfterTheCancellation_ThrowAndChangeNothing()
    {
        var fund = LinkedFund();
        var position = fund.Reserve(WalletA, WalletA.Account(), Usd, 100m);
        fund.ReleaseForPayment(Payment, [FundTestExtensions.SameCurrencyLine(position.Id, WalletA.Account(), 60m)]);
        fund.ClearDomainEvents();

        var act = () => fund.ReleaseForPayment(Payment, [FundTestExtensions.SameCurrencyLine(position.Id, WalletA.Account(), 101m)]);

        act.Should().Throw<FundReleaseExceedsAllocationException>().Which.Allocated.Should().Be(100m);
        position.Amount.Should().Be(40m);
        fund.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void ReleaseForPayment_PositionOfAnotherFund_Throws()
    {
        var fund = LinkedFund();

        var act = () => fund.ReleaseForPayment(Payment, [FundTestExtensions.SameCurrencyLine(Guid.NewGuid(), WalletA.Account(), 1m)]);

        act.Should().Throw<FundReleasePositionNotFoundException>();
    }

    [Fact]
    public void ReleaseForPayment_TwoSourceAccountsOfOnePosition_OneEventWithTheSum()
    {
        var fund = LinkedFund();
        var general = fund.Reserve(WalletA, null, Usd, 100m);
        var other = AccountId.New();
        fund.ClearDomainEvents();

        fund.ReleaseForPayment(Payment,
        [
            FundTestExtensions.SameCurrencyLine(general.Id, WalletA.Account(), 30m),
            new PaymentReleaseLine(general.Id, other, 20m, 22m, 1.1m, ReleaseRateKind.Payment, null),
        ]);

        fund.DomainEvents.OfType<FundReleased>().Should().ContainSingle().Which.Amount.Should().Be(52m);
        fund.LinkedReleases.Should().HaveCount(2);
        general.Amount.Should().Be(48m);
    }

    // ---- RestoreLinkedReserveCommand (ADR-0032 §4: exactly, once, without the free-funds limit) ----

    private static (RestoreLinkedReserveCommandHandler Handler, IFundsUnitOfWork UnitOfWork) RestoreHandler(
        IWalletBalanceGateway? gateway, params Fund[] funds)
    {
        var repository = Substitute.For<IFundRepository>();
        repository.GetActiveWithLinkedReleaseAsync(Payment, Arg.Any<CancellationToken>()).Returns(funds);
        var unitOfWork = Substitute.For<IFundsUnitOfWork>();
        var service = FundsTestDoubles.ReleaseService(repository, unitOfWork, gateway: gateway);
        return (new RestoreLinkedReserveCommandHandler(unitOfWork, service), unitOfWork);
    }

    [Fact]
    public async Task Restore_RestoresEverythingOldestFirstAndSaves()
    {
        var first = LinkedFund();
        first.Reserve(WalletA, Usd, 10m);
        first.ReleaseForPayment(WalletA, Payment, 10m);
        var second = LinkedFund();
        second.Reserve(WalletA, Usd, 20m);
        second.ReleaseForPayment(WalletA, Payment, 5m);
        var (handler, unitOfWork) = RestoreHandler(null, first, second);

        var restored = await handler.Handle(new RestoreLinkedReserveCommand(Payment.Value), CancellationToken.None);

        restored.Should().Be(15m);
        first.AllocatedOn(WalletA).Should().Be(10m);
        second.AllocatedOn(WalletA).Should().Be(20m);
        await unitOfWork.Received(1).AcquireWalletLockAsync(WalletA, Arg.Any<CancellationToken>());
        await unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Restore_NotEnoughFreeFunds_StillRestoresTheExactNominal()
    {
        // Before #159 (ADR-0010 §4, R8) only what fitted into the free funds (12) came back; ADR-0032 §4 («ровно эти суммы один
        // раз») and §5 example 3 supersede that: the nominal comes back, the deficit is shown by the coverage.
        var first = LinkedFund();
        first.Reserve(WalletA, Usd, 10m);
        first.ReleaseForPayment(WalletA, Payment, 10m);
        var second = LinkedFund();
        second.Reserve(WalletA, Usd, 10m);
        second.ReleaseForPayment(WalletA, Payment, 10m);
        var gateway = FundsTestDoubles.Gateway(FundsTestDoubles.AccountInfo(WalletA.Account(), WalletA, Usd, 12m));
        var (handler, _) = RestoreHandler(gateway, first, second);

        var restored = await handler.Handle(new RestoreLinkedReserveCommand(Payment.Value), CancellationToken.None);

        restored.Should().Be(20m);
        first.AllocatedOn(WalletA).Should().Be(10m);
        second.AllocatedOn(WalletA).Should().Be(10m);
        second.ReleasedBy(Payment, WalletA).Should().Be(0m);
    }

    [Fact]
    public async Task Restore_Repeated_WritesNothing()
    {
        var fund = LinkedFund();
        fund.Reserve(WalletA, Usd, 50m);
        fund.ReleaseForPayment(WalletA, Payment, 20m);
        var (handler, unitOfWork) = RestoreHandler(null, fund);
        (await handler.Handle(new RestoreLinkedReserveCommand(Payment.Value), CancellationToken.None)).Should().Be(20m);
        fund.ClearDomainEvents();
        unitOfWork.ClearReceivedCalls();

        (await handler.Handle(new RestoreLinkedReserveCommand(Payment.Value), CancellationToken.None)).Should().Be(0m);

        fund.DomainEvents.Should().BeEmpty();
        fund.AllocatedOn(WalletA).Should().Be(50m);
        await unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Restore_OperationReleasedNothing_IsANoOp()
    {
        var (handler, unitOfWork) = RestoreHandler(null);

        (await handler.Handle(new RestoreLinkedReserveCommand(Payment.Value), CancellationToken.None)).Should().Be(0m);
        await unitOfWork.DidNotReceive().AcquireWalletLockAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>());
    }

    // ---- FundLinkValidator ----

    private static FundLinkValidator Validator(ObligationReference? loan = null)
    {
        var lookup = Substitute.For<IDebtObligationsLookup>();
        lookup.FindLoanAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(loan);
        return new FundLinkValidator(lookup);
    }

    [Fact]
    public async Task Validator_UnknownLoan_Throws()
    {
        var act = () => Validator().EnsureValidAsync(Guid.NewGuid(), Usd, isNewLink: true, CancellationToken.None);
        await act.Should().ThrowAsync<FundLinkedLoanNotFoundException>();
    }

    [Fact]
    public async Task Validator_OtherCurrency_Throws()
    {
        var id = Guid.NewGuid();
        var act = () => Validator(loan: new ObligationReference(id, Eur, false))
            .EnsureValidAsync(id, Usd, isNewLink: true, CancellationToken.None);
        await act.Should().ThrowAsync<FundLinkCurrencyMismatchException>();
    }

    [Fact]
    public async Task Validator_CancelledLoan_NewLinkThrows_ExistingLinkPasses()
    {
        var id = Guid.NewGuid();
        var validator = Validator(loan: new ObligationReference(id, Usd, IsCancelled: true));

        await validator.Invoking(v => v.EnsureValidAsync(id, Usd, isNewLink: true, CancellationToken.None))
            .Should().ThrowAsync<FundLinkedObligationCancelledException>();
        await validator.Invoking(v => v.EnsureValidAsync(id, Usd, isNewLink: false, CancellationToken.None))
            .Should().NotThrowAsync();
    }

    [Fact]
    public async Task Validator_NoLink_DoesNotCallDebts()
    {
        var lookup = Substitute.For<IDebtObligationsLookup>();

        await new FundLinkValidator(lookup).EnsureValidAsync(null, Usd, isNewLink: true, CancellationToken.None);

        await lookup.DidNotReceiveWithAnyArgs().FindLoanAsync(default, default);
    }
}
