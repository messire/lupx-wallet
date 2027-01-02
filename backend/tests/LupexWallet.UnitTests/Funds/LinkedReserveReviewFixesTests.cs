using FluentAssertions;
using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Debts.Application;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.Funds.Infrastructure;
using LupexWallet.Operations.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;
using NSubstitute;
using LupexWallet.UnitTests.Debts;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>
/// Review v0.4.0 (docs/reviews/v0.4.0-backend-review.md): R3 — a restored spending/payment releases a reserve only up
/// to what the fund/loan still needed; R4 — what a fund keeps released by an operation never exceeds the payment;
/// R8 — a deleted payment gives no reserve back to an archived wallet.
/// </summary>
public sealed class LinkedReserveReviewFixesTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly WalletId WalletA = new(Guid.NewGuid());
    private static readonly OperationId Payment = new(Guid.NewGuid());

    private static Fund LinkedFund() => Fund.Create(FundId.New(), "На кредит", 1000m, Usd, null, null, Guid.NewGuid());

    // ---- R4 ----

    [Fact]
    public void ReleaseForPayment_AfterPartialRestore_KeepsAtMostThePaymentAsReleased()
    {
        var fund = LinkedFund();
        fund.Reserve(WalletA, Usd, 100m);
        fund.ReleaseForPayment(WalletA, Payment, 100m).Should().Be(100m);
        fund.RestoreLinkedRelease(Payment, WalletA, maxAmount: 50m).Should().Be(50m, "the wallet is short: half comes back");
        fund.Reserve(WalletA, Usd, 50m);

        // The payment is restored: variant A releases the full payment amount again.
        fund.ReleaseForPayment(WalletA, Payment, 100m).Should().Be(100m);

        fund.AllocatedOn(WalletA).Should().Be(0m);
        fund.ReleasedBy(Payment, WalletA).Should().Be(100m, "the payment released 100, not 150");
        fund.RestoreLinkedRelease(Payment, WalletA, maxAmount: 1000m).Should().Be(100m, "a deletion gives back only what the payment took");
    }

    [Fact]
    public async Task ReleaseLinkedReserve_WithPaymentAmount_CapsTheRecordAtThePayment()
    {
        var fund = LinkedFund();
        fund.Reserve(WalletA, Usd, 100m);
        fund.ReleaseForPayment(WalletA, Payment, 80m);
        fund.RestoreLinkedRelease(Payment, WalletA, maxAmount: 30m);
        fund.ReleasedBy(Payment, WalletA).Should().Be(50m);

        var repository = Substitute.For<IFundRepository>();
        repository.GetActiveLinkedAsync(Arg.Any<Guid?>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).Returns([fund]);
        var handler = new ReleaseLinkedReserveCommandHandler(repository, Substitute.For<IFundsUnitOfWork>());

        var released = await handler.Handle(
            new ReleaseLinkedReserveCommand(Guid.NewGuid(), null, WalletA.Value, Payment.Value, [new LinkedReleaseShare(WalletA.Account(), 40m, 80m)]),
            CancellationToken.None);

        released.Should().Be(40m);
        fund.ReleasedBy(Payment, WalletA).Should().Be(80m);
    }

    // ---- R8 ----

    [Fact]
    public async Task Restore_ArchivedWallet_GivesNothingBackAndKeepsTheReleaseRecord()
    {
        var fund = LinkedFund();
        fund.Reserve(WalletA, Usd, 100m);
        fund.ReleaseForPayment(WalletA, Payment, 100m);
        var repository = Substitute.For<IFundRepository>();
        repository.GetActiveWithLinkedReleaseAsync(Payment, Arg.Any<CancellationToken>()).Returns([fund]);
        repository.GetReservedOnAccountAsync(WalletA.Account(), Arg.Any<CancellationToken>()).Returns(0m);
        var gateway = FundsTestDoubles.Gateway(
            FundsTestDoubles.AccountInfo(WalletA.Account(), WalletA, Usd, 500m, walletArchived: true));
        var unitOfWork = Substitute.For<IFundsUnitOfWork>();

        var restored = await new RestoreLinkedReserveCommandHandler(repository, unitOfWork, gateway)
            .Handle(new RestoreLinkedReserveCommand(Payment.Value), CancellationToken.None);

        restored.Should().Be(0m);
        fund.AllocatedOn(WalletA).Should().Be(0m, "an archived wallet never holds a reserve");
        fund.ReleasedBy(Payment, WalletA).Should().Be(100m);
        await unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    // ---- R3 ----

    private static (FundsOperationRestoredHandler Handler, ISender Sender) RestoredHandler(
        LinkedObligationPayment? payment, Fund? spendingFund = null, params OperationFact[] facts)
    {
        var sender = Substitute.For<ISender>();
        var lookup = Substitute.For<IDebtObligationsLookup>();
        lookup.FindPaymentByOperationAsync(Payment, Arg.Any<CancellationToken>()).Returns(payment);
        var funds = Substitute.For<IFundRepository>();
        funds.GetBySpendingOperationAsync(Payment, Arg.Any<CancellationToken>()).Returns(spendingFund);
        var factsLookup = Substitute.For<IOperationFactsLookup>();
        factsLookup.GetByIdsAsync(Arg.Any<IReadOnlyCollection<OperationId>>(), Arg.Any<CancellationToken>()).Returns(facts.ToList());
        var factsReader = new PaymentFactsReader(factsLookup, TestBusinessDate.Utc);
        var viewBuilder = new FundViewBuilder(FundsTestDoubles.Coverage(funds, FundsTestDoubles.Wallets(Usd), FundsTestDoubles.NoRates()), FundsTestDoubles.Wallets(Usd), factsReader, FundsTestDoubles.NoRates(), TestBusinessDate.Utc);
        return (new FundsOperationRestoredHandler(sender, funds, factsReader, lookup, viewBuilder), sender);
    }

    private static bool IsShare(ReleaseLinkedReserveCommand command, decimal amount, decimal paymentAmount) =>
        command.Shares.Count == 1
        && command.Shares[0].AccountId == WalletA.Account()
        && command.Shares[0].Amount == amount
        && command.Shares[0].PaymentAmount == paymentAmount;

    private static DomainEventNotification<OperationRestored> Restored() =>
        new(new OperationRestored(Payment, OperationKind.Expense, new DateOnly(2026, 1, 1), [WalletA.Account()], [WalletA]));

    private static OperationFact Expense(OperationId id, decimal amount) =>
        TransactionFacts.Expense(id, WalletA, WalletA.Account(), Usd, amount);

    /// <summary>
    /// Fund with target 100: the restored spending of 50 (Payment) and another counted spending of <paramref name="other"/>.
    /// The facts hold both transactions (the restored one is always found — no copies to fall back to, issue #46 Р5).
    /// </summary>
    private static (Fund Fund, OperationFact[] Facts) FundWithSpendings(decimal other)
    {
        var fund = Fund.Create(FundId.New(), "Долг", 100m, Usd, "Иван", null, null);
        var otherId = OperationId.New();
        fund.RecordSpending(Payment, WalletA, new Money(50m, Usd), new DateOnly(2026, 1, 1), 0m);
        fund.RecordSpending(otherId, WalletA, new Money(other, Usd), new DateOnly(2026, 1, 1), 0m);
        return (fund, [Expense(Payment, 50m), Expense(otherId, other)]);
    }

    [Fact]
    public async Task OperationRestored_SpendingOfFund_ReleasesOnlyWhatTheTargetStillNeeded()
    {
        var (fund, facts) = FundWithSpendings(other: 70m);
        var (handler, sender) = RestoredHandler(null, fund, facts);

        await handler.Handle(Restored(), CancellationToken.None);

        await sender.Received(1).Send(
            Arg.Is<ReleaseLinkedReserveCommand>(c =>
                c.FundId == fund.Id.Value && c.LoanId == null && c.WalletId == WalletA.Value && IsShare(c, 30m, 50m)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OperationRestored_SpendingOfFundAlreadyCoveredByOthers_ReleasesNothing()
    {
        var (fund, facts) = FundWithSpendings(other: 100m);
        var (handler, sender) = RestoredHandler(null, fund, facts);

        await handler.Handle(Restored(), CancellationToken.None);

        await sender.DidNotReceiveWithAnyArgs().Send(Arg.Any<ReleaseLinkedReserveCommand>(), default);
    }

    [Fact]
    public async Task OperationRestored_SpendingOfClosedFund_ReleasesNothing()
    {
        var (fund, facts) = FundWithSpendings(other: 10m);
        fund.Close();
        var (handler, sender) = RestoredHandler(null, fund, facts);

        await handler.Handle(Restored(), CancellationToken.None);

        await sender.DidNotReceiveWithAnyArgs().Send(Arg.Any<ReleaseLinkedReserveCommand>(), default);
    }

    [Fact]
    public async Task OperationRestored_LoanAlreadyRepaidByAnotherPayment_ReleasesNothing()
    {
        var (handler, sender) = RestoredHandler(
            new LinkedObligationPayment(Guid.NewGuid(), 100m, IsObligationCancelled: false, RemainingWithoutPayment: 0m));

        await handler.Handle(Restored(), CancellationToken.None);

        await sender.DidNotReceiveWithAnyArgs().Send(Arg.Any<ReleaseLinkedReserveCommand>(), default);
    }

    [Fact]
    public async Task OperationRestored_ReleasesOnlyWhatTheLoanStillNeeded()
    {
        var loanId = Guid.NewGuid();
        var (handler, sender) = RestoredHandler(
            new LinkedObligationPayment(loanId, 100m, IsObligationCancelled: false, RemainingWithoutPayment: 30m),
            spendingFund: null,
            Expense(Payment, 100m));

        await handler.Handle(Restored(), CancellationToken.None);

        await sender.Received(1).Send(
            Arg.Is<ReleaseLinkedReserveCommand>(c =>
                c.LoanId == loanId && c.FundId == null && c.WalletId == WalletA.Value && IsShare(c, 30m, 100m)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OperationRestored_CancelledLoan_ReleasesNothing()
    {
        var (handler, sender) = RestoredHandler(
            new LinkedObligationPayment(Guid.NewGuid(), 100m, IsObligationCancelled: true, RemainingWithoutPayment: 100m));

        await handler.Handle(Restored(), CancellationToken.None);

        await sender.DidNotReceiveWithAnyArgs().Send(Arg.Any<ReleaseLinkedReserveCommand>(), default);
    }

    [Fact]
    public async Task OperationRestored_LoanNeedsTheWholePayment_ReleasesThePaymentAmount()
    {
        var loanId = Guid.NewGuid();
        var (handler, sender) = RestoredHandler(
            new LinkedObligationPayment(loanId, 100m, IsObligationCancelled: false, RemainingWithoutPayment: 400m),
            spendingFund: null,
            Expense(Payment, 100m));

        await handler.Handle(Restored(), CancellationToken.None);

        await sender.Received(1).Send(
            Arg.Is<ReleaseLinkedReserveCommand>(c => c.LoanId == loanId && c.FundId == null && IsShare(c, 100m, 100m)),
            Arg.Any<CancellationToken>());
    }

    // ---- Review S7, R2: "not an expense" is handled as "deleted" ----

    private static (FundsOperationUpdatedHandler Handler, ISender Sender) UpdatedHandler(
        LinkedObligationPayment? payment, params OperationFact[] facts)
    {
        var sender = Substitute.For<ISender>();
        var lookup = Substitute.For<IDebtObligationsLookup>();
        lookup.FindPaymentByOperationAsync(Payment, Arg.Any<CancellationToken>()).Returns(payment);
        var funds = Substitute.For<IFundRepository>();
        var factsLookup = Substitute.For<IOperationFactsLookup>();
        factsLookup.GetByIdsAsync(Arg.Any<IReadOnlyCollection<OperationId>>(), Arg.Any<CancellationToken>()).Returns(facts.ToList());
        var factsReader = new PaymentFactsReader(factsLookup, TestBusinessDate.Utc);
        var viewBuilder = new FundViewBuilder(FundsTestDoubles.Coverage(funds, FundsTestDoubles.Wallets(Usd), FundsTestDoubles.NoRates()), FundsTestDoubles.Wallets(Usd), factsReader, FundsTestDoubles.NoRates(), TestBusinessDate.Utc);
        return (new FundsOperationUpdatedHandler(sender, funds, factsReader, lookup, viewBuilder), sender);
    }

    private static DomainEventNotification<OperationUpdated> Updated(OperationKind previous, OperationKind kind)
    {
        var date = new DateOnly(2026, 1, 1);
        return new(new OperationUpdated(
            Payment, kind, previous, date, date, [WalletA.Account()], [WalletA.Account()], [WalletA], [WalletA]));
    }

    [Theory]
    [InlineData(OperationKind.Income)]
    [InlineData(OperationKind.DeltaAdjustment)]
    public async Task OperationUpdated_ExpenseNoLongerAnExpense_GivesTheReserveBackLikeADeletion(OperationKind kind)
    {
        var (handler, sender) = UpdatedHandler(null);

        await handler.Handle(Updated(OperationKind.Expense, kind), CancellationToken.None);

        await sender.Received(1).Send(
            Arg.Is<RestoreLinkedReserveCommand>(c => c.OperationId == Payment.Value), Arg.Any<CancellationToken>());
        await sender.DidNotReceiveWithAnyArgs().Send(Arg.Any<ReleaseLinkedReserveCommand>(), default);
    }

    [Fact]
    public async Task OperationUpdated_BecomesAnExpenseAgain_ReleasesLikeARestore()
    {
        var loanId = Guid.NewGuid();
        var (handler, sender) = UpdatedHandler(
            new LinkedObligationPayment(loanId, 100m, IsObligationCancelled: false, RemainingWithoutPayment: 400m),
            Expense(Payment, 100m));

        await handler.Handle(Updated(OperationKind.Income, OperationKind.Expense), CancellationToken.None);

        await sender.Received(1).Send(
            Arg.Is<ReleaseLinkedReserveCommand>(c => c.LoanId == loanId && IsShare(c, 100m, 100m)), Arg.Any<CancellationToken>());
        await sender.DidNotReceiveWithAnyArgs().Send(Arg.Any<RestoreLinkedReserveCommand>(), default);
    }

    [Theory]
    [InlineData(OperationKind.Expense, OperationKind.Expense)]
    [InlineData(OperationKind.Income, OperationKind.DeltaAdjustment)]
    public async Task OperationUpdated_KindKeepsItsExpenseness_DoesNothing(OperationKind previous, OperationKind kind)
    {
        var (handler, sender) = UpdatedHandler(
            new LinkedObligationPayment(Guid.NewGuid(), 100m, IsObligationCancelled: false, RemainingWithoutPayment: 400m),
            Expense(Payment, 100m));

        await handler.Handle(Updated(previous, kind), CancellationToken.None);

        sender.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task OperationRestored_LoanPaymentThatIsNoLongerAnExpense_ReleasesNothing()
    {
        var (handler, sender) = RestoredHandler(
            new LinkedObligationPayment(Guid.NewGuid(), 100m, IsObligationCancelled: false, RemainingWithoutPayment: 400m),
            spendingFund: null,
            TransactionFacts.DeltaAdjustment(Payment, WalletA, WalletA.Account(), Usd, -100m));

        await handler.Handle(Restored(), CancellationToken.None);

        await sender.DidNotReceiveWithAnyArgs().Send(Arg.Any<ReleaseLinkedReserveCommand>(), default);
    }
}
