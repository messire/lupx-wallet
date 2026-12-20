using FluentAssertions;
using LupexWallet.Budgeting.Application;
using LupexWallet.Budgeting.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Budgeting;

/// <summary>Issue #141, ADR-0010 §5: membership by branches of the tree and the budget execution on top of it.</summary>
public sealed class ExpenseCategoryMembershipResolverTests
{
    private static readonly CurrencyId Eur = CurrencyId.New();
    private static readonly DateOnly Day = new(2026, 12, 5);

    private readonly List<OperationTypeTreeNode> _tree = [];

    private OperationTypeId Node(string name, OperationTypeId? parent = null, bool isActive = true)
    {
        var id = OperationTypeId.New();
        _tree.Add(new OperationTypeTreeNode(id, parent, OperationKind.Expense, isActive, name));
        return id;
    }

    private void Move(OperationTypeId id, OperationTypeId? parent)
    {
        var index = _tree.FindIndex(n => n.Id == id);
        _tree[index] = _tree[index] with { ParentId = parent };
    }

    private static OperationFact Expense(OperationTypeId type, decimal amount) =>
        new(OperationId.New(), OperationKind.Expense, type, amount, Eur, Day, isDeleted: false,
            [new PostingFact(AccountId.New(), WalletId.New(), Eur, -amount, PostingRole.Main)]);

    private static Task<BudgetExecutionDto> Execute(Budget budget, ExpenseCategoryMembershipMap map, params OperationFact[] facts) =>
        BudgetExecutionPolicy.EvaluateAsync(
            budget, map, facts,
            (_, _, _, _) => Task.FromResult<AppliedRateDto?>(null),
            (_, _, _, _) => Task.FromResult("—"),
            "test", CancellationToken.None);

    private static Budget BudgetWith(params (ExpenseCategory Category, decimal Limit)[] limits)
    {
        var budget = Budget.Create(BudgetId.New(), new BudgetMonth(2026, 12), Eur);
        foreach (var (category, limit) in limits)
        {
            budget.SetLimit(category.Id, limit);
        }

        return budget;
    }

    [Fact]
    public async Task Acceptance1_SelectingTheParentCountsTheNodeAndAllDescendants_Once()
    {
        var drinks = Node("Еда и напитки");
        var meat = Node("Мясо", drinks);
        var chicken = Node("Курица", meat);
        var food = ExpenseCategory.Create(ExpenseCategoryId.New(), "Еда", [drinks]);
        var map = ExpenseCategoryMembershipResolver.Resolve([food], _tree);

        var result = await Execute(BudgetWith((food, 100m)), map, Expense(drinks, 10m), Expense(meat, 20m), Expense(chicken, 30m));

        result.Categories.Single().Actual.Should().Be(60m);
        result.UnbudgetedActual.Should().Be(0m);
        map.SelectedNodesOf(food.Id).Should().Equal(drinks);
        map.CoveredTypesOf(food.Id).Should().BeEquivalentTo([drinks, meat, chicken]);
    }

    [Fact]
    public async Task Acceptance2_OldDataWithListedDescendants_IsShownAsTheParentAndCountedOnce()
    {
        var drinks = Node("Еда и напитки");
        var meat = Node("Мясо", drinks);
        var chicken = Node("Курица", meat);
        var food = ExpenseCategory.Create(ExpenseCategoryId.New(), "Еда", [chicken, drinks, meat]);
        var map = ExpenseCategoryMembershipResolver.Resolve([food], _tree);

        var result = await Execute(BudgetWith((food, 100m)), map, Expense(drinks, 10m), Expense(meat, 20m), Expense(chicken, 30m));

        result.Categories.Single().Actual.Should().Be(60m);
        map.SelectedNodesOf(food.Id).Should().Equal(drinks);
    }

    [Fact]
    public async Task Acceptance3_ANewChildIsCountedWithoutEditingTheCategory()
    {
        var drinks = Node("Еда и напитки");
        var food = ExpenseCategory.Create(ExpenseCategoryId.New(), "Еда", [drinks]);
        var fish = Node("Рыба", drinks);
        var smoked = Node("Копчёная", fish);

        var result = await Execute(
            BudgetWith((food, 100m)), ExpenseCategoryMembershipResolver.Resolve([food], _tree), Expense(smoked, 7m), Expense(fish, 3m));

        result.Categories.Single().Actual.Should().Be(10m);
    }

    [Fact]
    public async Task NearestExplicitAssignmentWins_ForTheWholeSubBranch_EvenWithoutItsLimit()
    {
        var drinks = Node("Еда и напитки");
        var meat = Node("Мясо", drinks);
        var alcohol = Node("Алкоголь", drinks);
        var beer = Node("Пиво", alcohol);
        var food = ExpenseCategory.Create(ExpenseCategoryId.New(), "Еда", [drinks]);
        var booze = ExpenseCategory.Create(ExpenseCategoryId.New(), "Алкоголь", [alcohol]);
        var map = ExpenseCategoryMembershipResolver.Resolve([food, booze], _tree);
        var facts = new[] { Expense(meat, 20m), Expense(alcohol, 5m), Expense(beer, 4m) };

        var both = await Execute(BudgetWith((food, 100m), (booze, 50m)), map, facts);
        both.Categories.Single(c => c.ExpenseCategoryId == food.Id.Value).Actual.Should().Be(20m);
        both.Categories.Single(c => c.ExpenseCategoryId == booze.Id.Value).Actual.Should().Be(9m);
        both.TotalActual.Should().Be(29m);

        // The exception has no limit this month: its expenses go to «Без бюджета», not to the parent's category.
        var onlyFood = await Execute(BudgetWith((food, 100m)), map, facts);
        onlyFood.Categories.Single().Actual.Should().Be(20m);
        onlyFood.UnbudgetedActual.Should().Be(9m);
        onlyFood.TotalActual.Should().Be(29m);

        map.CoveredTypesOf(food.Id).Should().BeEquivalentTo([drinks, meat]);
        map.CoveredTypesOf(booze.Id).Should().BeEquivalentTo([alcohol, beer]);
    }

    [Fact]
    public async Task RemovingTheException_ReturnsTheSubBranchToTheParent()
    {
        var drinks = Node("Еда и напитки");
        var alcohol = Node("Алкоголь", drinks);
        var food = ExpenseCategory.Create(ExpenseCategoryId.New(), "Еда", [drinks]);
        var booze = ExpenseCategory.Create(ExpenseCategoryId.New(), "Алкоголь", [alcohol]);
        booze.Update(null, []);

        var result = await Execute(
            BudgetWith((food, 100m)), ExpenseCategoryMembershipResolver.Resolve([food, booze], _tree), Expense(alcohol, 5m));

        result.Categories.Single().Actual.Should().Be(5m);
        result.UnbudgetedActual.Should().Be(0m);
    }

    [Fact]
    public async Task MovingABranch_ChangesTheInheritance_AndArchivedTypesKeepTheirHistory()
    {
        var drinks = Node("Еда и напитки");
        var home = Node("Дом");
        var snacks = Node("Снеки", drinks, isActive: false);
        var chips = Node("Чипсы", snacks);
        var food = ExpenseCategory.Create(ExpenseCategoryId.New(), "Еда", [drinks]);
        var house = ExpenseCategory.Create(ExpenseCategoryId.New(), "Дом", [home]);
        var budget = BudgetWith((food, 100m), (house, 100m));

        var before = await Execute(budget, ExpenseCategoryMembershipResolver.Resolve([food, house], _tree), Expense(snacks, 2m), Expense(chips, 3m));
        before.Categories.Single(c => c.ExpenseCategoryId == food.Id.Value).Actual.Should().Be(5m);

        Move(snacks, home);
        var after = await Execute(budget, ExpenseCategoryMembershipResolver.Resolve([food, house], _tree), Expense(snacks, 2m), Expense(chips, 3m));
        after.Categories.Single(c => c.ExpenseCategoryId == food.Id.Value).Actual.Should().Be(0m);
        after.Categories.Single(c => c.ExpenseCategoryId == house.Id.Value).Actual.Should().Be(5m);
        after.TotalActual.Should().Be(5m);
    }

    [Fact]
    public void AMoveUnderAnotherSelectedNodeOfTheSameCategory_HidesTheRedundantNode_AndAnotherMoveShowsItAgain()
    {
        var drinks = Node("Еда и напитки");
        var meat = Node("Мясо");
        var food = ExpenseCategory.Create(ExpenseCategoryId.New(), "Еда", [drinks, meat]);

        ExpenseCategoryMembershipResolver.Resolve([food], _tree).SelectedNodesOf(food.Id).Should().BeEquivalentTo([drinks, meat]);
        Move(meat, drinks);
        ExpenseCategoryMembershipResolver.Resolve([food], _tree).SelectedNodesOf(food.Id).Should().Equal(drinks);
    }

    [Fact]
    public void NormalizeSelection_KeepsAnExceptionWithinAnException_AndDropsCoveredDescendants()
    {
        var drinks = Node("Еда и напитки");
        var meat = Node("Мясо", drinks);
        var alcohol = Node("Алкоголь", drinks);
        var beer = Node("Пиво", alcohol);
        var self = ExpenseCategoryId.New();
        var other = ExpenseCategoryId.New();

        ExpenseCategoryMembershipResolver.NormalizeSelection(
                self, [meat, drinks, beer, drinks], new Dictionary<OperationTypeId, ExpenseCategoryId> { [alcohol] = other }, _tree)
            .Should().Equal(drinks, beer);
    }

    [Fact]
    public void TypesOutsideAnyCategory_AndUnknownTypes_HaveNoCategory()
    {
        var drinks = Node("Еда и напитки");
        var car = Node("Машина");
        var food = ExpenseCategory.Create(ExpenseCategoryId.New(), "Еда", [drinks]);
        var map = ExpenseCategoryMembershipResolver.Resolve([food], _tree);

        map.CategoryOf(car).Should().BeNull();
        map.CategoryOf(OperationTypeId.New()).Should().BeNull();
        map.CategoryOf(drinks).Should().Be(food.Id);
    }
}
