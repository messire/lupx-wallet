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
/// R8 — a deleted payment gives no reserve back to an archived wallet or account. Since #159 (ADR-0032 §4, #174 clarification
/// 1) a deletion restores the whole nominal once, not limited by the free funds (the old «half comes back» scenario keeps its
/// setup with the new expected result), and a mixed operation with an archived addressed position is refused as a whole.
/// </summary>
public sealed class LinkedReserveReviewFixesTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly WalletId WalletA = new(Guid.NewGuid());
    private static readonly OperationId Payment = new(Guid.NewGuid());

    private static Fund LinkedFund() => Fund.Create(FundId.New(), "На кредит", 1000m, Usd, null, null, Guid.NewGuid());

    // ---- R4 ----

    [Fact]
    public void ReleaseForPayment_AfterRestore_ReleasesThePaymentOnceNotTwice()
    {
        // R4 (what a fund keeps released by an operation never exceeds the payment) holds by construction since #159: the lines
        // of an operation replace its distribution, they never add up.
        var fund = LinkedFund();
        fund.Reserve(WalletA, Usd, 150m);
        fund.ReleaseForPayment(WalletA, Payment, 100m).Should().Be(100m);
        fund.RestorePaymentRelease(Payment).Should().Be(100m);

        fund.ReleaseForPayment(WalletA, Payment, 100m).Should().Be(100m);
        fund.ReleaseForPayment(WalletA, Payment, 100m).Should().Be(100m, "the same lines again — a no-op");

        fund.AllocatedOn(WalletA).Should().Be(50m);
        fund.ReleasedBy(Payment, WalletA).Should().Be(100m, "the payment released 100, not 200");
        fund.RestorePaymentRelease(Payment).Should().Be(100m, "a deletion gives back only what the payment took");
    }

    // ---- R8 ----

    private static IWalletBalanceGateway Gateway(bool walletArchived = false, bool accountArchived = false, params AccountBalanceInfo[] others) =>
        FundsTestDoubles.Gateway(
        [
            FundsTestDoubles.AccountInfo(WalletA.Account(), WalletA, Usd, 500m, archived: accountArchived, walletArchived: walletArchived),
            .. others,
        ]);

    private static async Task<(decimal Restored, IFundsUnitOfWork UnitOfWork)> RestoreAsync(IWalletBalanceGateway gateway, params Fund[] funds)
    {
        var repository = Substitute.For<IFundRepository>();
        repository.GetActiveWithLinkedReleaseAsync(Payment, Arg.Any<CancellationToken>()).Returns(funds);
        var unitOfWork = Substitute.For<IFundsUnitOfWork>();
        var restored = await new RestoreLinkedReserveCommandHandler(
                unitOfWork, FundsTestDoubles.ReleaseService(repository, unitOfWork, gateway: gateway))
            .Handle(new RestoreLinkedReserveCommand(Payment.Value), CancellationToken.None);
        return (restored, unitOfWork);
    }

    [Fact]
    public async Task Restore_ArchivedWallet_GivesNothingBackAndKeepsTheReleaseRecord()
    {
        var fund = LinkedFund();
        fund.Reserve(WalletA, Usd, 100m);
        fund.ReleaseForPayment(WalletA, Payment, 100m);

        var (restored, unitOfWork) = await RestoreAsync(Gateway(walletArchived: true), fund);

        restored.Should().Be(0m);
        fund.AllocatedOn(WalletA).Should().Be(0m, "an archived wallet never holds a reserve");
        fund.ReleasedBy(Payment, WalletA).Should().Be(100m);
        await unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Restore_WalletShortOfFreeFunds_RestoresTheWholeNominal()
    {
        // The old R8 scenario «the wallet is short: half comes back» (ADR-0010 §4, review v0.4.0). New expected result: the whole
        // nominal comes back once — ADR-0032 §4 («отмена восстанавливает ровно эти суммы один раз») and §5 example 3 supersede
        // ADR-0010 §4 on this point (#174, clarification 1); the deficit is shown by the coverage (§3).
        var fund = LinkedFund();
        fund.Reserve(WalletA, Usd, 100m);
        fund.ReleaseForPayment(WalletA, Payment, 100m);
        var shortWallet = FundsTestDoubles.Gateway(FundsTestDoubles.AccountInfo(WalletA.Account(), WalletA, Usd, 50m));

        var (restored, unitOfWork) = await RestoreAsync(shortWallet, fund);

        restored.Should().Be(100m, "formerly 50 — only the free funds came back");
        fund.AllocatedOn(WalletA).Should().Be(100m);
        fund.ReleasedBy(Payment, WalletA).Should().Be(0m);
        await unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Restore_ArchivedAccountOfAnAddressedLine_GivesNothingBack()
    {
        var fund = LinkedFund();
        fund.Reserve(WalletA, Usd, 100m);
        fund.ReleaseForPayment(WalletA, Payment, 100m);

        var (restored, _) = await RestoreAsync(Gateway(accountArchived: true), fund);

        restored.Should().Be(0m);
        fund.AllocatedOn(WalletA).Should().Be(0m, "an archived account never holds a reserve");
        fund.ReleasedBy(Payment, WalletA).Should().Be(100m);
    }

    [Fact]
    public async Task Restore_MixedOperationWithAnArchivedAccount_RefusesTheWholeCancellation()
    {
        // #174 clarification 1: part of the lines cannot come back (archived account) — restoring only the rest would silently
        // skip part of the operation, so nothing changes and the deletion is refused (409).
        var fund = LinkedFund();
        var addressed = fund.Reserve(WalletA, WalletA.Account(), Usd, 100m);
        var general = fund.Reserve(WalletA, null, Usd, 100m);
        fund.ReleaseForPayment(Payment,
        [
            FundTestExtensions.SameCurrencyLine(addressed.Id, WalletA.Account(), 100m),
            FundTestExtensions.SameCurrencyLine(general.Id, WalletA.Account(), 40m),
        ]);
        fund.ClearDomainEvents();

        var act = () => RestoreAsync(Gateway(accountArchived: true), fund);

        (await act.Should().ThrowAsync<FundPaymentRestoreBlockedException>()).Which.AllocationIds.Should().Equal(addressed.Id);
        addressed.Amount.Should().Be(0m);
        general.Amount.Should().Be(60m);
        fund.DomainEvents.Should().BeEmpty();
        fund.ActivePaymentReleases(Payment).Should().HaveCount(2);
    }

    [Fact]
    public async Task Restore_GeneralPosition_IsNotBlockedByAnArchivedAccountThatPaidOrCoveredIt()
    {
        // ADR-0032 §4, last sentence: a general position is not bound to the account that temporarily covers it.
        var fund = LinkedFund();
        var general = fund.Reserve(WalletA, null, Usd, 100m);
        fund.ReleaseForPayment(Payment, [FundTestExtensions.SameCurrencyLine(general.Id, WalletA.Account(), 40m)]);
        var active = FundsTestDoubles.AccountInfo(AccountId.New(), WalletA, Usd, 0m);

        var (restored, _) = await RestoreAsync(Gateway(accountArchived: true, others: active), fund);

        restored.Should().Be(40m);
        general.Amount.Should().Be(100m);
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

    /// <summary>
    /// The release of the operation's current posting on the wallet's account, scaled by the R3 factor (what the target still
    /// needed / what the operation is worth) — the service scales the parts (#159; before it the command carried scaled shares).
    /// </summary>
    private static bool IsShare(ReleaseLinkedReserveCommand command, decimal amount, decimal paymentAmount) =>
        command.Context.Postings.Count == 1
        && command.Context.Postings[0].AccountId == WalletA.Account()
        && -command.Context.Postings[0].Amount == paymentAmount
        && command.Context.Factor * paymentAmount == amount;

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
                c.FundId == fund.Id.Value && c.LoanId == null && c.Context.WalletId == WalletA && IsShare(c, 30m, 50m)),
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
                c.LoanId == loanId && c.FundId == null && c.Context.WalletId == WalletA && IsShare(c, 30m, 100m)),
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

    [Fact]
    public async Task OperationUpdated_KindKeepsItsNonExpenseness_DoesNothing()
    {
        var (handler, sender) = UpdatedHandler(
            new LinkedObligationPayment(Guid.NewGuid(), 100m, IsObligationCancelled: false, RemainingWithoutPayment: 400m),
            Expense(Payment, 100m));

        await handler.Handle(Updated(OperationKind.Income, OperationKind.DeltaAdjustment), CancellationToken.None);

        sender.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task OperationUpdated_ExpenseStaysAnExpense_DistributesAgainAsAnEdit()
    {
        // #159 (ADR-0032 §4 «редактирование отменяет старое распределение и применяет новое атомарно»): before it, an edit kept
        // the release as it was.
        var loanId = Guid.NewGuid();
        var (handler, sender) = UpdatedHandler(
            new LinkedObligationPayment(loanId, 100m, IsObligationCancelled: false, RemainingWithoutPayment: 400m),
            Expense(Payment, 100m));

        await handler.Handle(Updated(OperationKind.Expense, OperationKind.Expense), CancellationToken.None);

        await sender.Received(1).Send(
            Arg.Is<ReleaseLinkedReserveCommand>(c =>
                c.LoanId == loanId && c.Context.Intent == PaymentReleaseIntent.Edit && !c.Context.DateChanged
                && c.Context.PreviousWalletIds.SequenceEqual(new[] { WalletA }) && IsShare(c, 100m, 100m)),
            Arg.Any<CancellationToken>());
        await sender.DidNotReceiveWithAnyArgs().Send(Arg.Any<RestoreLinkedReserveCommand>(), default);
    }

    [Fact]
    public async Task OperationUpdated_ExpenseWithNoMoneyFactChanged_SendsNothing()
    {
        // #159 (critic GPT_FIX 0201): a description-only edit never distributes, with or without a processed-facts row.
        var (handler, sender) = UpdatedHandler(
            new LinkedObligationPayment(Guid.NewGuid(), 100m, IsObligationCancelled: false, RemainingWithoutPayment: 400m),
            Expense(Payment, 100m));
        var updated = Updated(OperationKind.Expense, OperationKind.Expense);

        await handler.Handle(new(updated.DomainEvent with { MoneyFactsChanged = false }), CancellationToken.None);

        await sender.DidNotReceiveWithAnyArgs().Send(Arg.Any<ReleaseLinkedReserveCommand>(), default);
        await sender.DidNotReceiveWithAnyArgs().Send(Arg.Any<RestoreLinkedReserveCommand>(), default);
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
