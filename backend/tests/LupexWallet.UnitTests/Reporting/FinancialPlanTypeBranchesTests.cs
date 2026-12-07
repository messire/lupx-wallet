using FluentAssertions;
using LupexWallet.ReferenceData.Application;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// ADR-0018 §2: итоги факта по веткам дерева типов (typeBranches финансового плана) — собственные и совокупные суммы
/// без двойного учёта; пример владельца Еда 100 / Сладкое 50 / К чаю 20 / Мороженое 30.
/// </summary>
public sealed class FinancialPlanTypeBranchesTests
{
    private static readonly DateOnly Day = new(2026, 12, 1);
    private static readonly OperationTypeId Food = OperationTypeId.New();
    private static readonly OperationTypeId Sweets = OperationTypeId.New();
    private static readonly OperationTypeId Tea = OperationTypeId.New();
    private static readonly OperationTypeId IceCream = OperationTypeId.New();
    private static readonly OperationTypeId Salary = OperationTypeId.New();

    private static readonly IReadOnlyList<OperationTypeTreeNode> Nodes =
    [
        new(Food, null, OperationKind.Expense, true),
        new(Sweets, Food, OperationKind.Expense, true),
        new(Tea, Sweets, OperationKind.Expense, true),
        new(IceCream, Sweets, OperationKind.Expense, false),
        new(Salary, null, OperationKind.Income, true),
    ];

    private static PlanActualItem Fact(
        OperationTypeId typeId, decimal amount, PlanDirection kind = PlanDirection.Expense, OperationId? id = null, LoanId? loanId = null, decimal? converted = -1m) =>
        new(
            id ?? OperationId.New(), kind, typeId, Day, WalletId.New(), CurrencyId.New(),
            new PlanAmount(amount, converted == -1m ? amount : converted, Day, PlanRateBasis.Latest),
            new PlanAmount(amount, amount, Day, PlanRateBasis.Historical),
            null, null, loanId, null);

    [Fact]
    public void OwnerExample_BranchTotalsWithoutDoubleCounting()
    {
        var actual = new[] { Fact(Food, 100m), Fact(Sweets, 50m), Fact(Tea, 20m), Fact(IceCream, 30m) };

        var branches = FinancialPlanTypeBranches.Build(actual, Nodes).ToDictionary(b => b.OperationTypeId);

        branches[Food].Should().Be(new PlanTypeBranch(Food, null, PlanDirection.Expense, 100m, 200m));
        branches[Sweets].Should().Be(new PlanTypeBranch(Sweets, Food, PlanDirection.Expense, 50m, 100m));
        branches[Tea].Branch.Should().Be(20m);
        branches[IceCream].Should().Be(new PlanTypeBranch(IceCream, Sweets, PlanDirection.Expense, 30m, 30m), "архивный тип сохраняет историю");
        branches.Values.Where(b => b.ParentId is null).Sum(b => b.Branch).Should().Be(200m, "общий расход 200, не 350");
    }

    [Fact]
    public void ParentWithoutOwnFacts_HasZeroOwnAndBranchOfChildren()
    {
        var branches = FinancialPlanTypeBranches.Build([Fact(Tea, 20m)], Nodes).ToDictionary(b => b.OperationTypeId);

        branches[Food].Own.Should().Be(0m);
        branches[Food].Branch.Should().Be(20m);
        branches.Should().NotContainKey(IceCream, "узлы с нулевой веткой не выводятся");
    }

    [Fact]
    public void SameOperationTwice_IsCountedOnce()
    {
        var id = OperationId.New();

        var branches = FinancialPlanTypeBranches.Build([Fact(Food, 100m, id: id), Fact(Food, 100m, id: id)], Nodes);

        branches.Single().Branch.Should().Be(100m);
    }

    [Fact]
    public void LoanPaymentsAndFactsWithoutRate_AreLeftOut()
    {
        var actual = new[] { Fact(Food, 100m, loanId: LoanId.New()), Fact(Food, 70m, converted: null), Fact(Food, 5m) };

        FinancialPlanTypeBranches.Build(actual, Nodes).Single().Branch.Should().Be(5m);
    }

    [Fact]
    public void IncomeAndExpense_AreSeparate()
    {
        var branches = FinancialPlanTypeBranches.Build([Fact(Salary, 1000m, PlanDirection.Income), Fact(Food, 10m)], Nodes);

        branches.Should().HaveCount(2);
        branches.Single(b => b.Direction == PlanDirection.Income).Branch.Should().Be(1000m);
    }
}
