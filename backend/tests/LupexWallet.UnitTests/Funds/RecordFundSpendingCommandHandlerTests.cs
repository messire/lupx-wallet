using FluentAssertions;
using LupexWallet.Debts.Application;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>
/// POST /funds/{id}/spendings (ADR-0010 §4, B9, B13; the former debt repayment command): validation before the expense
/// is created, counting of linked operations from facts (a soft-deleted one does not count), atomic linking and the
/// release of the fund's reserve on the paying wallet.
/// </summary>
public sealed class RecordFundSpendingCommandHandlerTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private readonly IFundRepository _funds = Substitute.For<IFundRepository>();
    private readonly IFundsUnitOfWork _unitOfWork = Substitute.For<IFundsUnitOfWork>();
    private readonly IOperationFactsLookup _facts = Substitute.For<IOperationFactsLookup>();
    private readonly IOperationTypeLookup _types = Substitute.For<IOperationTypeLookup>();
    private readonly IWalletBalanceGateway _wallets = Substitute.For<IWalletBalanceGateway>();
    private readonly IWalletTotalsSource _walletTotals = Substitute.For<IWalletTotalsSource>();
    private readonly IOperationRecorder _recorder = Substitute.For<IOperationRecorder>();

    private readonly WalletId _walletId = WalletId.New();
    private readonly OperationTypeId _expenseType = OperationTypeId.New();
    private readonly Fund _fund = Fund.Create(FundId.New(), "Долг", 100m, Usd, "Иван", null, null);
    private readonly Dictionary<OperationId, OperationFact> _knownFacts = [];

    public RecordFundSpendingCommandHandlerTests()
    {
        _funds.GetByIdAsync(_fund.Id, Arg.Any<CancellationToken>()).Returns(_fund);
        _funds.GetReservedByWalletAsync(Arg.Any<CancellationToken>()).Returns([]);
        _walletTotals.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        _types.GetAsync(_expenseType, Arg.Any<CancellationToken>())
            .Returns(new OperationTypeLookupResult(_expenseType, "Погашение", new OperationBehaviorKindId(Guid.NewGuid()), "Expense", true));
        GivenWallet(Usd);
        _facts.GetByIdsAsync(Arg.Any<IReadOnlyCollection<OperationId>>(), Arg.Any<CancellationToken>()).Returns(ci =>
            ci.Arg<IReadOnlyCollection<OperationId>>().Select(id => _knownFacts.GetValueOrDefault(id)).OfType<OperationFact>().ToList());
        _recorder.RecordAsync(_walletId, _expenseType, Arg.Any<decimal>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                var id = OperationId.New();
                _knownFacts[id] = Fact(id, ci.ArgAt<decimal>(2), deleted: false);
                return new RecordedOperation(id, _walletId, Usd, ci.ArgAt<decimal>(2), ci.ArgAt<DateOnly>(3));
            });
    }

    private void GivenWallet(CurrencyId currency) =>
        _wallets.GetAsync(_walletId, Arg.Any<CancellationToken>()).Returns(new WalletBalanceInfo(
            _walletId, currency, new Money(0m, currency), new Money(1000m, currency), Today.AddYears(-1), IsArchived: false));

    private OperationFact Fact(OperationId id, decimal amount, bool deleted) =>
        new(id, _walletId, _expenseType, Usd, amount, -amount, Today, IsTransferLeg: false, IsCorrection: false, IsDeleted: deleted);

    private RecordFundSpendingCommandHandler Handler()
    {
        var reader = new PaymentFactsReader(_facts);
        return new RecordFundSpendingCommandHandler(
            _funds, _unitOfWork, reader, new FundSpendingRecorder(_types, _wallets, _recorder), new FundViewBuilder(_funds, _walletTotals, reader));
    }

    private RecordFundSpendingCommand Command(decimal amount, DateOnly? date = null, OperationTypeId? type = null) =>
        new(_fund.Id.Value, _walletId.Value, (type ?? _expenseType).Value, amount, date ?? Today);

    [Fact]
    public async Task Partial_RecordsExpenseLinksAndSaves()
    {
        var dto = await Handler().Handle(Command(40m), CancellationToken.None);

        await _recorder.Received(1).RecordAsync(_walletId, _expenseType, 40m, Today, Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).AcquireWalletLockAsync(_walletId, Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        dto.SpentAmount.Should().Be(40m);
        dto.RemainingAmount.Should().Be(60m);
        dto.IsReached.Should().BeFalse();
        dto.HasSpendings.Should().BeTrue();
        dto.Spendings.Should().ContainSingle(s => s.IsCounted && s.Amount == 40m && s.WalletId == _walletId.Value);
    }

    [Fact]
    public async Task WalletWithReserve_ReleasesTheReserveUpToTheAllocation_AndRemembersIt()
    {
        _fund.Reserve(_walletId, Usd, 30m);

        var dto = await Handler().Handle(Command(50m), CancellationToken.None);

        var operationId = new OperationId(dto.Spendings.Single().OperationId);
        _fund.AllocatedOn(_walletId).Should().Be(0m);
        _fund.ReleasedBy(operationId, _walletId).Should().Be(30m, "soft delete of the expense gives back what it released");
        dto.ReservedAmount.Should().Be(0m);
        dto.Progress.Should().Be(0.5m, "(spent 50 + reserved 0) / 100");
        dto.ToReserveAmount.Should().Be(50m);
    }

    [Fact]
    public async Task WalletWithoutReserve_IsAllowed_AndReleasesNothing()
    {
        var dto = await Handler().Handle(Command(10m), CancellationToken.None);

        _fund.LinkedReleases.Should().BeEmpty();
        dto.SpentAmount.Should().Be(10m);
    }

    [Fact]
    public async Task FullSpending_MakesFundReached_ButKeepsItActive()
    {
        var dto = await Handler().Handle(Command(100m), CancellationToken.None);

        dto.IsReached.Should().BeTrue();
        dto.RemainingAmount.Should().Be(0m);
        dto.Progress.Should().Be(1m);
        dto.Status.Should().Be(FundStatus.Active, "open question 2, variant A: the owner closes a reached fund manually");
    }

    [Fact]
    public async Task SoftDeletedEarlierSpending_DoesNotCount()
    {
        var deletedOperation = OperationId.New();
        _fund.RecordSpending(deletedOperation, _walletId, new Money(100m, Usd), Today, countedSpent: 0m);
        _knownFacts[deletedOperation] = Fact(deletedOperation, 100m, deleted: true);

        var dto = await Handler().Handle(Command(100m), CancellationToken.None);

        dto.IsReached.Should().BeTrue();
        dto.Spendings.Should().HaveCount(2);
        dto.Spendings.Single(s => s.OperationId == deletedOperation.Value).IsCounted.Should().BeFalse();
    }

    [Fact]
    public async Task AmountAboveRemaining_ThrowsBeforeRecordingTheExpense()
    {
        var act = () => Handler().Handle(Command(100.01m), CancellationToken.None);

        await act.Should().ThrowAsync<FundSpendingExceedsRemainingException>();
        await _recorder.DidNotReceiveWithAnyArgs().RecordAsync(default, default, default, default, default);
    }

    [Fact]
    public async Task ClosedFund_ThrowsBeforeRecordingTheExpense()
    {
        _fund.Close();
        var act = () => Handler().Handle(Command(10m), CancellationToken.None);

        await act.Should().ThrowAsync<FundClosedException>();
        await _recorder.DidNotReceiveWithAnyArgs().RecordAsync(default, default, default, default, default);
    }

    [Fact]
    public async Task WalletInOtherCurrency_Throws()
    {
        GivenWallet(new CurrencyId(Guid.NewGuid()));
        var act = () => Handler().Handle(Command(10m), CancellationToken.None);

        await act.Should().ThrowAsync<FundSpendingCurrencyMismatchException>();
        await _recorder.DidNotReceiveWithAnyArgs().RecordAsync(default, default, default, default, default);
    }

    [Fact]
    public async Task NonExpenseOperationType_Throws()
    {
        var incomeType = OperationTypeId.New();
        _types.GetAsync(incomeType, Arg.Any<CancellationToken>())
            .Returns(new OperationTypeLookupResult(incomeType, "Зарплата", new OperationBehaviorKindId(Guid.NewGuid()), "Income", true));

        var act = () => Handler().Handle(Command(10m, type: incomeType), CancellationToken.None);
        await act.Should().ThrowAsync<FundSpendingOperationTypeNotExpenseException>();
    }

    [Fact]
    public async Task InactiveOrUnknownOperationType_Throws()
    {
        var inactive = OperationTypeId.New();
        _types.GetAsync(inactive, Arg.Any<CancellationToken>())
            .Returns(new OperationTypeLookupResult(inactive, "Старый", new OperationBehaviorKindId(Guid.NewGuid()), "Expense", false));

        await Handler().Invoking(h => h.Handle(Command(10m, type: inactive), CancellationToken.None))
            .Should().ThrowAsync<FundSpendingOperationTypeInactiveException>();
        await Handler().Invoking(h => h.Handle(Command(10m, type: OperationTypeId.New()), CancellationToken.None))
            .Should().ThrowAsync<FundSpendingOperationTypeNotFoundException>();
    }

    [Fact]
    public async Task FutureDate_Throws()
    {
        var act = () => Handler().Handle(Command(10m, date: Today.AddDays(1)), CancellationToken.None);
        await act.Should().ThrowAsync<FundSpendingDateOutOfRangeException>();
    }

    [Fact]
    public async Task UnknownFund_ThrowsNotFound()
    {
        var act = () => Handler().Handle(Command(10m) with { FundId = Guid.NewGuid() }, CancellationToken.None);
        await act.Should().ThrowAsync<FundNotFoundException>();
    }
}
