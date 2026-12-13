using FluentAssertions;
using LupexWallet.Funds.Application;
using LupexWallet.Operations.Application;
using LupexWallet.Planning.Application;
using LupexWallet.Planning.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using Xunit;
using static LupexWallet.UnitTests.Planning.PlanningTestData;

namespace LupexWallet.UnitTests.Planning;

/// <summary>Обработчики команд Planning: проверки ссылок, исполнение через IOperationRecorder, удаление/завершение.</summary>
public sealed class PlanningCommandHandlersTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private readonly IPlannedTransactionRepository _repository = Substitute.For<IPlannedTransactionRepository>();
    private readonly IPlanningUnitOfWork _unitOfWork = Substitute.For<IPlanningUnitOfWork>();
    private readonly IOperationTypeLookup _operationTypes = Substitute.For<IOperationTypeLookup>();
    private readonly ICurrencyLookup _currencies = Substitute.For<ICurrencyLookup>();
    private readonly IWalletBalanceGateway _wallets = Substitute.For<IWalletBalanceGateway>();
    private readonly IOperationFactsLookup _facts = Substitute.For<IOperationFactsLookup>();
    private readonly IOperationRecorder _recorder = Substitute.For<IOperationRecorder>();
    private readonly IFundPaymentRecorder _fundPayments = Substitute.For<IFundPaymentRecorder>();
    private readonly Dictionary<OperationId, OperationFact> _recordedFacts = [];

    public PlanningCommandHandlersTests()
    {
        _currencies.GetAsync(Currency, Arg.Any<CancellationToken>()).Returns(new CurrencyLookupResult(Currency, "USD"));
        // Facts of the operations the recorder "created": an execution keeps no copy of the amount (issue #46, Р5).
        _facts.GetByIdsAsync(Arg.Any<IReadOnlyCollection<OperationId>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<IReadOnlyCollection<OperationId>>()
                .Where(_recordedFacts.ContainsKey)
                .Select(id => _recordedFacts[id])
                .ToList());
    }

    private PlannedTransactionReferences References => new(_operationTypes, _currencies, _wallets);

    private OperationTypeId OperationType(OperationKind behavior, bool isActive = true)
    {
        var id = new OperationTypeId(Guid.NewGuid());
        _operationTypes.GetAsync(id, Arg.Any<CancellationToken>())
            .Returns(new OperationTypeLookupResult(id, "Тип", behavior, isActive));
        return id;
    }

    private WalletId Wallet(CurrencyId currencyId, DateOnly? accountingStartDate = null)
    {
        var id = WalletId.New();
        var start = accountingStartDate ?? Today.AddYears(-1);
        _wallets.GetAccountsAsync(id, Arg.Any<CancellationToken>()).Returns(
        [
            new AccountBalanceInfo(
                AccountId.OfMigratedWallet(id), id, currencyId, new Money(0m, currencyId), new Money(0m, currencyId), start, false, false),
        ]);
        return id;
    }

    private PlannedTransaction StoredPlan(OperationTypeId operationTypeId, DateOnly start, WalletId? walletId = null, decimal amount = 100m)
    {
        var plan = PlannedTransaction.Create(
            PlannedTransactionId.New(), operationTypeId, PlannedDirection.Expense, amount, Currency, walletId, null, start,
            RecurrenceRule.Create(RecurrenceFrequency.Monthly, 1, null, null));
        _repository.GetForUpdateAsync(plan.Id, Arg.Any<CancellationToken>()).Returns(plan);
        _repository.FindWalletIdAsync(plan.Id, Arg.Any<CancellationToken>()).Returns((true, walletId));
        return plan;
    }

    private ExecutePlannedOccurrenceCommandHandler ExecuteHandler() =>
        new(_repository, _unitOfWork, new PlannedOccurrenceReader(_facts, TestBusinessDate.Utc), References, _recorder, _fundPayments);

    private void RecorderReturns(WalletId walletId, decimal amount, DateOnly date, OperationId operationId)
    {
        IReadOnlyList<PostingFact> postings = [new PostingFact(AccountId.OfMigratedWallet(walletId), walletId, Currency, -amount, PostingRole.Main)];
        _recorder.RecordAsync(
                Arg.Is<OperationRecordRequest>(r => r.WalletId == walletId && r.Amount == amount && r.OperationDate == date),
                Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                _recordedFacts[operationId] = new OperationFact(
                    operationId, OperationKind.Expense, null, amount, Currency, date, false, postings);
                return new RecordedOperation(operationId, OperationKind.Expense, amount, Currency, date, postings);
            });
    }

    [Fact]
    public async Task Create_ResolvesDirectionFromOperationType()
    {
        var handler = new CreatePlannedTransactionCommandHandler(_repository, _unitOfWork, References);
        var income = OperationType(OperationKind.Income);

        var dto = await handler.Handle(
            new CreatePlannedTransactionCommand(income.Value, 10m, Currency.Value, null, "Зарплата", Today, null), CancellationToken.None);

        dto.Direction.Should().Be(PlannedDirection.Income);
        _repository.Received(1).Add(Arg.Any<PlannedTransaction>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(OperationKind.Transfer)]
    [InlineData(OperationKind.DeltaAdjustment)]
    public async Task Create_NonIncomeExpenseType_Throws(OperationKind behavior)
    {
        var handler = new CreatePlannedTransactionCommandHandler(_repository, _unitOfWork, References);
        var type = OperationType(behavior);

        await FluentActions.Awaiting(() => handler.Handle(
                new CreatePlannedTransactionCommand(type.Value, 10m, Currency.Value, null, null, Today, null), CancellationToken.None))
            .Should().ThrowAsync<PlannedOperationTypeBehaviorNotSupportedException>();
    }

    [Fact]
    public async Task Create_InactiveType_UnknownCurrency_UnknownWallet_Throw()
    {
        var handler = new CreatePlannedTransactionCommandHandler(_repository, _unitOfWork, References);

        await FluentActions.Awaiting(() => handler.Handle(
                new CreatePlannedTransactionCommand(OperationType(OperationKind.Expense, isActive: false).Value, 10m, Currency.Value, null, null, Today, null),
                CancellationToken.None))
            .Should().ThrowAsync<PlannedOperationTypeInactiveException>();

        await FluentActions.Awaiting(() => handler.Handle(
                new CreatePlannedTransactionCommand(OperationType(OperationKind.Expense).Value, 10m, Guid.NewGuid(), null, null, Today, null),
                CancellationToken.None))
            .Should().ThrowAsync<PlannedCurrencyNotFoundException>();

        _wallets.GetAccountsAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>()).Returns([]);
        await FluentActions.Awaiting(() => handler.Handle(
                new CreatePlannedTransactionCommand(OperationType(OperationKind.Expense).Value, 10m, Currency.Value, Guid.NewGuid(), null, Today, null),
                CancellationToken.None))
            .Should().ThrowAsync<PlannedWalletNotFoundException>();

        _repository.DidNotReceive().Add(Arg.Any<PlannedTransaction>());
    }

    [Fact]
    public async Task Create_WalletWithoutAnAccountOfThePlanCurrency_IsAllowed()
    {
        // ADR-0012 К9: the default wallet of a plan may hold any currencies.
        var handler = new CreatePlannedTransactionCommandHandler(_repository, _unitOfWork, References);
        var otherCurrencyWallet = Wallet(new CurrencyId(Guid.NewGuid()));

        var dto = await handler.Handle(
            new CreatePlannedTransactionCommand(OperationType(OperationKind.Expense).Value, 10m, Currency.Value, otherCurrencyWallet.Value, null, Today, null),
            CancellationToken.None);

        dto.WalletId.Should().Be(otherCurrencyWallet.Value);
        _repository.Received(1).Add(Arg.Any<PlannedTransaction>());
    }

    [Fact]
    public async Task Execute_Defaults_PlanWallet_RemainingAmount_EffectiveDate()
    {
        var walletId = Wallet(Currency);
        var plan = StoredPlan(OperationType(OperationKind.Expense), Today.AddMonths(-1), walletId, amount: 100m);
        var operationId = OperationId.New();
        RecorderReturns(walletId, 100m, Today.AddMonths(-1), operationId);

        var result = await ExecuteHandler().Handle(
            new ExecutePlannedOccurrenceCommand(plan.Id.Value, Today.AddMonths(-1), null, null, null), CancellationToken.None);

        result.OperationId.Should().Be(operationId.Value);
        result.Occurrence.Status.Should().Be(PlannedOccurrenceStatus.Executed);
        plan.Executions.Should().ContainSingle().Which.OperationId.Should().Be(operationId);
        await _recorder.Received(1).RecordAsync(
            new OperationRecordRequest(walletId, plan.OperationTypeId, Currency, 100m, Today.AddMonths(-1), null), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_TakesTheWalletLockBeforeThePlanRowLock()
    {
        // Review v0.4.0, R7: Wallets commands lock the wallet, then their Planning subscribers update plan rows.
        var walletId = Wallet(Currency);
        var plan = StoredPlan(OperationType(OperationKind.Expense), Today.AddMonths(-1), walletId, amount: 100m);
        RecorderReturns(walletId, 100m, Today.AddMonths(-1), OperationId.New());

        await ExecuteHandler().Handle(
            new ExecutePlannedOccurrenceCommand(plan.Id.Value, Today.AddMonths(-1), null, null, null), CancellationToken.None);

        Received.InOrder(() =>
        {
            _unitOfWork.AcquireWalletLockAsync(walletId, Arg.Any<CancellationToken>());
            _repository.GetForUpdateAsync(plan.Id, Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task Execute_RequestedWallet_IsLockedBeforeThePlanRow()
    {
        var planWallet = Wallet(Currency);
        var requested = Wallet(Currency);
        var plan = StoredPlan(OperationType(OperationKind.Expense), Today.AddMonths(-1), planWallet, amount: 100m);
        RecorderReturns(requested, 100m, Today.AddMonths(-1), OperationId.New());

        await ExecuteHandler().Handle(
            new ExecutePlannedOccurrenceCommand(plan.Id.Value, Today.AddMonths(-1), requested.Value, null, null), CancellationToken.None);

        Received.InOrder(() =>
        {
            _unitOfWork.AcquireWalletLockAsync(requested, Arg.Any<CancellationToken>());
            _repository.GetForUpdateAsync(plan.Id, Arg.Any<CancellationToken>());
        });
        await _unitOfWork.DidNotReceive().AcquireWalletLockAsync(planWallet, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_DefaultWalletChangedWhileWaitingForTheLock_IsConflict()
    {
        var walletId = Wallet(Currency);
        var plan = StoredPlan(OperationType(OperationKind.Expense), Today.AddMonths(-1), walletId, amount: 100m);
        var readBeforeTheLock = Wallet(Currency);
        _repository.FindWalletIdAsync(plan.Id, Arg.Any<CancellationToken>()).Returns((true, readBeforeTheLock));

        await FluentActions.Awaiting(() => ExecuteHandler().Handle(
                new ExecutePlannedOccurrenceCommand(plan.Id.Value, Today.AddMonths(-1), null, null, null), CancellationToken.None))
            .Should().ThrowAsync<PlannedTransactionModifiedConcurrentlyException>();
        await _recorder.DidNotReceiveWithAnyArgs().RecordAsync(default!, default);
    }

    [Fact]
    public async Task Execute_Partial_ThenRemainderDefault()
    {
        var walletId = Wallet(Currency);
        var date = Today.AddMonths(-2);
        var plan = StoredPlan(OperationType(OperationKind.Expense), date, walletId, amount: 100m);
        RecorderReturns(walletId, 30m, Today, OperationId.New());
        RecorderReturns(walletId, 70m, date, OperationId.New());

        var first = await ExecuteHandler().Handle(
            new ExecutePlannedOccurrenceCommand(plan.Id.Value, date, null, 30m, Today), CancellationToken.None);
        first.Occurrence.Status.Should().Be(PlannedOccurrenceStatus.PartiallyExecuted);
        first.Occurrence.ExpectedAmount.Should().Be(70m);

        var second = await ExecuteHandler().Handle(
            new ExecutePlannedOccurrenceCommand(plan.Id.Value, date, null, null, null), CancellationToken.None);
        second.Occurrence.Status.Should().Be(PlannedOccurrenceStatus.Executed);
    }

    [Fact]
    public async Task Execute_OfAPlanLinkedToAFund_IsAFundSpending_NotAPlainOperation()
    {
        // Release blocker #96: one operation through Funds' spending workflow (spent ↑, the reserve released).
        var walletId = Wallet(Currency);
        var plan = StoredPlan(OperationType(OperationKind.Expense), Today, walletId, amount: 400m);
        var fundId = FundId.New();
        plan.SetFundLink(fundId);
        var operationId = OperationId.New();
        IReadOnlyList<PostingFact> postings = [new PostingFact(AccountId.OfMigratedWallet(walletId), walletId, Currency, -400m, PostingRole.Main)];
        _fundPayments.RecordAsync(Arg.Any<FundPaymentRequest>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            _recordedFacts[operationId] = new OperationFact(operationId, OperationKind.Expense, null, 400m, Currency, Today, false, postings);
            return new RecordedOperation(operationId, OperationKind.Expense, 400m, Currency, Today, postings);
        });

        var result = await ExecuteHandler().Handle(
            new ExecutePlannedOccurrenceCommand(plan.Id.Value, Today, null, null, null) { ManualRate = 0.5m }, CancellationToken.None);

        result.OperationId.Should().Be(operationId.Value);
        result.Occurrence.Status.Should().Be(PlannedOccurrenceStatus.Executed);
        result.Occurrence.FundId.Should().Be(fundId.Value);
        await _fundPayments.Received(1).RecordAsync(
            new FundPaymentRequest(fundId, walletId, plan.OperationTypeId, Currency, 400m, Today, 0.5m, null), Arg.Any<CancellationToken>());
        await _recorder.DidNotReceiveWithAnyArgs().RecordAsync(default!, default);
    }

    [Fact]
    public async Task Execute_WithoutAFundLink_NeverCallsFunds()
    {
        var walletId = Wallet(Currency);
        var plan = StoredPlan(OperationType(OperationKind.Expense), Today, walletId, amount: 100m);
        RecorderReturns(walletId, 100m, Today, OperationId.New());

        await ExecuteHandler().Handle(new ExecutePlannedOccurrenceCommand(plan.Id.Value, Today, null, null, null), CancellationToken.None);

        await _fundPayments.DidNotReceiveWithAnyArgs().RecordAsync(default!, default);
    }

    [Fact]
    public async Task Execute_WithoutAnyWallet_Throws()
    {
        var plan = StoredPlan(OperationType(OperationKind.Expense), Today);

        await FluentActions.Awaiting(() => ExecuteHandler().Handle(
                new ExecutePlannedOccurrenceCommand(plan.Id.Value, Today, null, null, null), CancellationToken.None))
            .Should().ThrowAsync<PlannedExecutionWalletRequiredException>();
    }

    [Fact]
    public async Task Execute_WalletWithoutAnAccountOfThePlanCurrency_RecordsInThePlanCurrency_WithParts()
    {
        // ADR-0012 К9/К1: Operations creates the account of the plan currency and spills over the other accounts.
        var plan = StoredPlan(OperationType(OperationKind.Expense), Today);
        var otherWallet = Wallet(new CurrencyId(Guid.NewGuid()));
        var operationId = OperationId.New();
        RecorderReturns(otherWallet, 100m, Today, operationId);
        IReadOnlyList<OperationPartInput> parts = [new OperationPartInput(AccountId.OfMigratedWallet(otherWallet), 90m, 100m)];

        var result = await ExecuteHandler().Handle(
            new ExecutePlannedOccurrenceCommand(plan.Id.Value, Today, otherWallet.Value, null, null) { Parts = parts }, CancellationToken.None);

        result.OperationId.Should().Be(operationId.Value);
        await _recorder.Received(1).RecordAsync(
            new OperationRecordRequest(otherWallet, plan.OperationTypeId, Currency, 100m, Today, parts), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_FutureDefaultDate_OrBeforeAccountingStart_Throws()
    {
        var walletId = Wallet(Currency, accountingStartDate: Today.AddDays(-10));
        var start = Today.AddMonths(-1);
        var plan = StoredPlan(OperationType(OperationKind.Expense), start, walletId);

        await FluentActions.Awaiting(() => ExecuteHandler().Handle(
                new ExecutePlannedOccurrenceCommand(plan.Id.Value, start.AddMonths(2), null, null, null), CancellationToken.None))
            .Should().ThrowAsync<PlannedExecutionDateOutOfRangeException>();

        await FluentActions.Awaiting(() => ExecuteHandler().Handle(
                new ExecutePlannedOccurrenceCommand(plan.Id.Value, Today.AddMonths(-1), null, null, null), CancellationToken.None))
            .Should().ThrowAsync<PlannedExecutionDateOutOfRangeException>();
        await _recorder.DidNotReceiveWithAnyArgs().RecordAsync(default!, default);
    }

    [Fact]
    public async Task Execute_DeactivatedOperationType_Throws()
    {
        var walletId = Wallet(Currency);
        var plan = StoredPlan(OperationType(OperationKind.Expense, isActive: false), Today, walletId);

        await FluentActions.Awaiting(() => ExecuteHandler().Handle(
                new ExecutePlannedOccurrenceCommand(plan.Id.Value, Today, null, null, null), CancellationToken.None))
            .Should().ThrowAsync<PlannedOperationTypeInactiveException>();
    }

    [Fact]
    public async Task Execute_UnknownPlanOrDate_IsNotFound()
    {
        var plan = StoredPlan(OperationType(OperationKind.Expense), Today);

        await FluentActions.Awaiting(() => ExecuteHandler().Handle(
                new ExecutePlannedOccurrenceCommand(Guid.NewGuid(), Today, null, null, null), CancellationToken.None))
            .Should().ThrowAsync<PlannedTransactionNotFoundException>();
        await FluentActions.Awaiting(() => ExecuteHandler().Handle(
                new ExecutePlannedOccurrenceCommand(plan.Id.Value, Today.AddDays(1), null, null, null), CancellationToken.None))
            .Should().ThrowAsync<PlannedOccurrenceNotFoundException>();
    }

    [Fact]
    public async Task Delete_WithoutExecutions_Removes_WithExecutions_Finishes()
    {
        var handler = new DeletePlannedTransactionCommandHandler(_repository, _unitOfWork);

        var empty = StoredPlan(OperationType(OperationKind.Expense), Today);
        (await handler.Handle(new DeletePlannedTransactionCommand(empty.Id.Value), CancellationToken.None)).FinishedPlan.Should().BeNull();
        _repository.Received(1).Remove(empty);

        var executed = StoredPlan(OperationType(OperationKind.Expense), Today);
        Execute(executed, Today, 10m);
        var result = await handler.Handle(new DeletePlannedTransactionCommand(executed.Id.Value), CancellationToken.None);
        result.FinishedPlan!.Status.Should().Be(PlannedTransactionStatus.Finished);
        _repository.DidNotReceive().Remove(executed);
    }

    [Fact]
    public async Task OccurrenceRange_Invalid_Throws()
    {
        var handler = new ListPlannedOccurrencesQueryHandler(_repository, new PlannedOccurrenceReader(_facts, TestBusinessDate.Utc));

        await FluentActions.Awaiting(() => handler.Handle(new ListPlannedOccurrencesQuery(Today, Today.AddDays(-1), null), CancellationToken.None))
            .Should().ThrowAsync<PlannedOccurrenceRangeInvalidException>();
        await FluentActions.Awaiting(() => handler.Handle(
                new ListPlannedOccurrencesQuery(Today, Today.AddDays(ListPlannedOccurrencesQuery.MaxRangeDays), null), CancellationToken.None))
            .Should().ThrowAsync<PlannedOccurrenceRangeInvalidException>();
    }
}
