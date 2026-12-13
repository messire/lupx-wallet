using FluentAssertions;
using LupexWallet.Operations.Application;
using LupexWallet.Planning.Application;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using NSubstitute;
using Xunit;
using static LupexWallet.UnitTests.Planning.PlanningTestData;

namespace LupexWallet.UnitTests.Planning;

/// <summary>
/// Issue #46 (ADR-0014 §4): an execution operation fulfils the plan by its kind and currency, never by the sign of a delta;
/// the executed amount is the current amount of the operation.
/// </summary>
public sealed class PlannedOccurrenceReaderTests
{
    private readonly IOperationFactsLookup _facts = Substitute.For<IOperationFactsLookup>();

    private static (PlannedTransaction Plan, DateOnly Date, OperationId OperationId) FullyExecuted(
        PlannedDirection direction = PlannedDirection.Expense)
    {
        var date = D(2026, 1, 15);
        var plan = Monthly(date, amount: 100m, direction: direction);
        var operationId = Execute(plan, date, 100m);
        return (plan, date, operationId);
    }

    private void FactIs(
        OperationId id, OperationKind kind, CurrencyId currency, decimal amount = 100m, bool isDeleted = false,
        decimal? mainPosting = null)
    {
        var account = AccountId.New();
        var wallet = new WalletId(Guid.NewGuid());
        var signed = mainPosting ?? (kind is OperationKind.Expense ? -amount : amount);
        _facts.GetByIdsAsync(Arg.Any<IReadOnlyCollection<OperationId>>(), Arg.Any<CancellationToken>())
            .Returns([new OperationFact(
                id, kind, kind is OperationKind.Income or OperationKind.Expense or OperationKind.DeltaAdjustment ? new OperationTypeId(Guid.NewGuid()) : null,
                amount, currency, D(2026, 1, 15), isDeleted,
                [new PostingFact(account, wallet, currency, signed, PostingRole.Main)])]);
    }

    private Task<PlannedOccurrence> ProjectAsync(PlannedTransaction plan, DateOnly date) =>
        new PlannedOccurrenceReader(_facts, TestBusinessDate.Utc).ProjectOneAsync(plan, date, CancellationToken.None);

    [Fact]
    public async Task ExpenseInPlanCurrency_FulfilsPlannedExpense()
    {
        var (plan, date, operationId) = FullyExecuted();
        FactIs(operationId, OperationKind.Expense, Currency);

        (await ProjectAsync(plan, date)).Status.Should().Be(PlannedOccurrenceStatus.Executed);
    }

    [Fact]
    public async Task ExpenseFullyCoveredByOtherAccounts_StillFulfilsPlan_DespiteZeroMainPosting()
    {
        // The Main posting may be 0 when everything is spilled (ADR-0014 §1): the kind decides, not the sign.
        var (plan, date, operationId) = FullyExecuted();
        FactIs(operationId, OperationKind.Expense, Currency, mainPosting: 0m);

        (await ProjectAsync(plan, date)).Status.Should().Be(PlannedOccurrenceStatus.Executed);
    }

    [Fact]
    public async Task IncomeInPlanCurrency_FulfilsPlannedIncome()
    {
        var (plan, date, operationId) = FullyExecuted(PlannedDirection.Income);
        FactIs(operationId, OperationKind.Income, Currency);

        (await ProjectAsync(plan, date)).Status.Should().Be(PlannedOccurrenceStatus.Executed);
    }

    [Fact]
    public async Task EditedIntoIncome_NoLongerFulfilsPlannedExpense_OccurrenceExpectedAgain()
    {
        var (plan, date, operationId) = FullyExecuted();
        FactIs(operationId, OperationKind.Income, Currency);

        var occurrence = await ProjectAsync(plan, date);

        occurrence.Status.Should().Be(PlannedOccurrenceStatus.Expected);
        occurrence.ExpectedAmount.Should().Be(100m);
        occurrence.Executions.Should().ContainSingle().Which.IsOperationDeleted.Should().BeTrue();
    }

    [Fact]
    public async Task EditedIntoNegativeDeltaAdjustment_IsNotAnExpense_DoesNotFulfilPlannedExpense()
    {
        // Issue #46: an expense is never inferred from a negative delta.
        var (plan, date, operationId) = FullyExecuted();
        FactIs(operationId, OperationKind.DeltaAdjustment, Currency, amount: -100m, mainPosting: -100m);

        (await ProjectAsync(plan, date)).Status.Should().Be(PlannedOccurrenceStatus.Expected);
    }

    [Fact]
    public async Task EditedIntoPositiveDeltaAdjustment_DoesNotFulfilPlannedIncome()
    {
        var (plan, date, operationId) = FullyExecuted(PlannedDirection.Income);
        FactIs(operationId, OperationKind.DeltaAdjustment, Currency, amount: 100m);

        (await ProjectAsync(plan, date)).Status.Should().Be(PlannedOccurrenceStatus.Expected);
    }

    [Fact]
    public async Task MovedToAnotherCurrency_NoLongerFulfilsPlan()
    {
        var (plan, date, operationId) = FullyExecuted();
        FactIs(operationId, OperationKind.Expense, new CurrencyId(Guid.NewGuid()));

        (await ProjectAsync(plan, date)).Status.Should().Be(PlannedOccurrenceStatus.Expected);
    }

    [Fact]
    public async Task EditedAmount_IsTakenFromTheOperation_NotFromTheExecution()
    {
        var (plan, date, operationId) = FullyExecuted();
        FactIs(operationId, OperationKind.Expense, Currency, amount: 70m);

        var occurrence = await ProjectAsync(plan, date);

        occurrence.Status.Should().Be(PlannedOccurrenceStatus.PartiallyExecuted);
        occurrence.ExecutedAmount.Should().Be(70m);
        occurrence.ExpectedAmount.Should().Be(30m);
    }

    [Fact]
    public async Task SoftDeletedOperation_ReturnsOccurrenceToExpected()
    {
        var (plan, date, operationId) = FullyExecuted();
        FactIs(operationId, OperationKind.Expense, Currency, isDeleted: true);

        var occurrence = await ProjectAsync(plan, date);

        occurrence.Status.Should().Be(PlannedOccurrenceStatus.Expected);
        occurrence.Executions.Should().ContainSingle().Which.IsOperationDeleted.Should().BeTrue();
    }

    [Theory]
    [InlineData(OperationKind.Transfer)]
    [InlineData(OperationKind.StatedBalanceCorrection)]
    public void TransfersAndCorrections_NeverFulfilAPlan(OperationKind kind)
    {
        var plan = Monthly(D(2026, 1, 15));
        var fact = new OperationFact(
            OperationId.New(), kind, null, 100m, Currency, D(2026, 1, 15), false,
            [new PostingFact(AccountId.New(), new WalletId(Guid.NewGuid()), Currency, -100m,
                kind == OperationKind.Transfer ? PostingRole.TransferSource : PostingRole.Main)]);

        PlannedOccurrenceReader.FulfilsPlan(fact, plan).Should().BeFalse();
    }
}
