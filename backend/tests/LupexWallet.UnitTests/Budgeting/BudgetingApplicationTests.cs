using FluentAssertions;
using LupexWallet.Budgeting.Application;
using LupexWallet.Budgeting.Domain;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.Operations.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.Budgeting;

public sealed class GetBudgetExecutionQueryHandlerTests
{
    private static readonly CurrencyId Eur = CurrencyId.New();
    private static readonly CurrencyId Usd = CurrencyId.New();
    private static readonly OperationTypeId Food = OperationTypeId.New();
    private static readonly OperationTypeId Fuel = OperationTypeId.New();
    private static readonly OperationTypeId Salary = OperationTypeId.New();
    private static readonly DateOnly Day1 = new(2026, 10, 1);

    private readonly IBudgetRepository _budgets = Substitute.For<IBudgetRepository>();
    private readonly IExpenseCategoryRepository _categories = Substitute.For<IExpenseCategoryRepository>();
    private readonly IOperationFactsLookup _facts = Substitute.For<IOperationFactsLookup>();
    private readonly IExchangeRateLookup _rates = Substitute.For<IExchangeRateLookup>();
    private readonly ICurrencyLookup _currencies = Substitute.For<ICurrencyLookup>();
    private readonly IOperationTypeTreeLookup _tree = Substitute.For<IOperationTypeTreeLookup>();

    public GetBudgetExecutionQueryHandlerTests()
    {
        _currencies.GetAsync(Eur, Arg.Any<CancellationToken>()).Returns(new CurrencyLookupResult(Eur, "EUR"));
        _currencies.GetAsync(Usd, Arg.Any<CancellationToken>()).Returns(new CurrencyLookupResult(Usd, "USD"));
    }

    /// <summary>An expense (ADR-0014 §4: the kind decides) of <paramref name="amount"/> on one account.</summary>
    private static OperationFact Fact(OperationTypeId? type, CurrencyId currency, decimal amount, DateOnly date) =>
        Fact(OperationKind.Expense, type, currency, amount, date, -amount);

    private static OperationFact Fact(
        OperationKind kind, OperationTypeId? type, CurrencyId currency, decimal amount, DateOnly date, decimal mainPosting,
        params PostingFact[] spills) =>
        new(OperationId.New(), kind, type, amount, currency, date, isDeleted: false,
            [new PostingFact(AccountId.New(), WalletId.New(), currency, mainPosting, PostingRole.Main), .. spills]);

    private GetBudgetExecutionQueryHandler Handler() =>
        new(_budgets, new ExpenseCategoryMembershipReader(_categories, _tree), _facts, _rates, _currencies);

    private (Budget Budget, ExpenseCategory Eating) Arrange(CurrencyId budgetCurrency, params OperationFact[] facts)
    {
        var budget = Budget.Create(BudgetId.New(), new BudgetMonth(2026, 10), budgetCurrency);
        var eating = ExpenseCategory.Create(ExpenseCategoryId.New(), "Питание", [Food]);
        var car = ExpenseCategory.Create(ExpenseCategoryId.New(), "Машина", [Fuel]); // no limit
        budget.SetLimit(eating.Id, 100m);
        _budgets.GetByIdAsync(budget.Id, Arg.Any<CancellationToken>()).Returns(budget);
        _categories.GetAllAsync(Arg.Any<CancellationToken>()).Returns([eating, car]);
        _facts.ListInRangeAsync(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), Arg.Any<CancellationToken>()).Returns(facts);
        return (budget, eating);
    }

    [Fact]
    public async Task UnknownBudget_ReturnsNull()
    {
        (await Handler().Handle(new GetBudgetExecutionQuery(Guid.NewGuid()), CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task SameCurrency_SplitsLimitedAndUnbudgeted_IgnoresIncomeAndUntyped()
    {
        var (budget, eating) = Arrange(Eur,
            Fact(Food, Eur, 60m, Day1),
            Fact(Food, Eur, 50m, Day1.AddDays(30)),
            Fact(Fuel, Eur, 20m, Day1),
            Fact(OperationKind.Income, Salary, Eur, 1000m, Day1, 1000m),
            Fact(null, Eur, 5m, Day1));

        var result = (await Handler().Handle(new GetBudgetExecutionQuery(budget.Id.Value), CancellationToken.None))!;

        var row = result.Categories.Should().ContainSingle().Subject;
        row.Should().Be(new CategoryExecutionDto(eating.Id.Value, "Питание", true, 100m, 110m, -10m, true));
        result.UnbudgetedActual.Should().Be(20m);
        (result.TotalLimit, result.TotalBudgetedActual, result.TotalRemaining, result.TotalActual).Should().Be((100m, 110m, -10m, 130m));
        result.Month.Should().Be("2026-10");
        await _rates.DidNotReceiveWithAnyArgs().GetHistoricalRateAsync(default, default, default, default);
    }

    [Fact]
    public async Task OnlyKindExpenseCounts_NegativeDeltaAdjustmentTransferAndCorrectionAreNotExpenses()
    {
        // Issue #46 / ADR-0014 §4: an expense is never inferred from a negative posting.
        var (budget, _) = Arrange(Eur,
            Fact(Food, Eur, 10m, Day1),
            Fact(OperationKind.DeltaAdjustment, Food, Eur, -40m, Day1, -40m),
            Fact(OperationKind.Transfer, null, Eur, 50m, Day1, -50m),
            Fact(OperationKind.StatedBalanceCorrection, null, Eur, -70m, Day1, -70m));

        var result = (await Handler().Handle(new GetBudgetExecutionQuery(budget.Id.Value), CancellationToken.None))!;

        result.Categories.Single().Actual.Should().Be(10m);
        result.UnbudgetedActual.Should().Be(0m);
        result.TotalActual.Should().Be(10m);
    }

    [Fact]
    public async Task ExpenseWithSpillPostings_CountsTheTransactionAmountOnce()
    {
        // 100 EUR: 30 from the EUR account (Main), 70 EUR covered by a USD account (Spill). The budget sees 100 EUR.
        var spill = new PostingFact(AccountId.New(), WalletId.New(), Usd, -80m, PostingRole.Spill, CoveredAmount: 70m, Rate: 80m / 70m);
        var (budget, _) = Arrange(Eur, Fact(OperationKind.Expense, Food, Eur, 100m, Day1, -30m, spill));

        var result = (await Handler().Handle(new GetBudgetExecutionQuery(budget.Id.Value), CancellationToken.None))!;

        result.Categories.Single().Actual.Should().Be(100m);
        await _rates.DidNotReceiveWithAnyArgs().GetHistoricalRateAsync(default, default, default, default);
    }

    [Fact]
    public async Task OtherCurrency_DirectRate_FallbackFlag_CachedPerCurrencyAndDate()
    {
        var saturday = new DateOnly(2026, 10, 3);
        var friday = new DateOnly(2026, 10, 2);
        var (budget, _) = Arrange(Eur, Fact(Food, Usd, 10m, saturday), Fact(Food, Usd, 30m, saturday));
        _rates.GetHistoricalRateAsync(Usd, Eur, saturday, Arg.Any<CancellationToken>()).Returns((0.5m, friday));

        var result = (await Handler().Handle(new GetBudgetExecutionQuery(budget.Id.Value), CancellationToken.None))!;

        result.Categories.Single().Actual.Should().Be(20m);
        result.AppliedRates.Should().Equal(new AppliedRateDto(Usd.Value, saturday, friday, 0.5m, IsFallback: true));
        await _rates.Received(1).GetHistoricalRateAsync(Usd, Eur, saturday, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OtherCurrency_OnlyInversePair_UsesReciprocal()
    {
        var (budget, _) = Arrange(Usd, Fact(Food, Eur, 10m, Day1));
        _rates.GetHistoricalRateAsync(Eur, Usd, Day1, Arg.Any<CancellationToken>()).Returns(((decimal, DateOnly)?)null);
        _rates.GetHistoricalRateAsync(Usd, Eur, Day1, Arg.Any<CancellationToken>()).Returns((0.5m, Day1));

        var result = (await Handler().Handle(new GetBudgetExecutionQuery(budget.Id.Value), CancellationToken.None))!;

        result.Categories.Single().Actual.Should().Be(20m);
        result.AppliedRates.Should().Equal(new AppliedRateDto(Eur.Value, Day1, Day1, 2m, IsFallback: false));
    }

    [Fact]
    public async Task NoRate_ExcludesOperationWithReason()
    {
        var fact = Fact(Food, Usd, 10m, Day1);
        var (budget, _) = Arrange(Eur, fact, Fact(Food, Eur, 1m, Day1));
        _rates.GetHistoricalRateAsync(default, default, default, default).ReturnsForAnyArgs(((decimal, DateOnly)?)null);

        var result = (await Handler().Handle(new GetBudgetExecutionQuery(budget.Id.Value), CancellationToken.None))!;

        result.Categories.Single().Actual.Should().Be(1m);
        result.ExcludedOperations.Should().Equal(new ExcludedOperationDto(
            fact.OperationId.Value, Usd.Value, Day1, 10m, "Курс валюты USD к EUR на дату 2026-10-01 недоступен."));
        result.AppliedRates.Should().BeEmpty();
    }
}

public sealed class ExpenseCategoryMembershipPolicyTests
{
    private readonly IOperationTypeLookup _types = Substitute.For<IOperationTypeLookup>();
    private readonly IExpenseCategoryRepository _categories = Substitute.For<IExpenseCategoryRepository>();
    private readonly IOperationTypeTreeLookup _tree = Substitute.For<IOperationTypeTreeLookup>();
    private readonly List<OperationTypeTreeNode> _nodes = [];

    public ExpenseCategoryMembershipPolicyTests() => _tree.ListAsync(Arg.Any<CancellationToken>()).Returns(_ => _nodes);

    private OperationTypeId AddType(OperationKind behavior, string name, OperationTypeId parent, bool isActive = true)
    {
        var id = AddType(behavior, name, isActive);
        _nodes.RemoveAll(n => n.Id == id);
        _nodes.Add(new OperationTypeTreeNode(id, parent, behavior, isActive, name));
        return id;
    }

    private OperationTypeId AddType(OperationKind behavior, string name, bool isActive = true)
    {
        var id = OperationTypeId.New();
        _types.GetAsync(id, Arg.Any<CancellationToken>()).Returns(new OperationTypeLookupResult(id, name, behavior, isActive));
        _nodes.Add(new OperationTypeTreeNode(id, null, behavior, isActive, name));
        return id;
    }

    private ExpenseCategoryMembershipPolicy Policy(params ExpenseCategory[] existing)
    {
        _categories.GetAllAsync(Arg.Any<CancellationToken>()).Returns(existing);
        return new ExpenseCategoryMembershipPolicy(_types, _categories, _tree);
    }

    [Fact]
    public async Task AStaleRowOfAnotherCategory_IsNotAnAssignment_ItIsDroppedThere_WhileALiveNodeStillConflicts()
    {
        // Review of #141: «Мясо» was selected next to «Еда и напитки» and then moved under it — covered, shown nowhere.
        var drinks = AddType(OperationKind.Expense, "Еда и напитки");
        var meat = AddType(OperationKind.Expense, "Мясо", drinks);
        var food = ExpenseCategory.Create(ExpenseCategoryId.New(), "Еда", [drinks, meat]);
        var policy = Policy(food);

        await FluentActions.Awaiting(() => policy.ValidateAsync(null, [meat.Value, drinks.Value], CancellationToken.None))
            .Should().ThrowAsync<OperationTypeAlreadyInCategoryException>("«Еда и напитки» is a live node of «Еда»");
        food.OperationTypeIds.Should().BeEquivalentTo([drinks, meat], "a rejected request changes nothing");

        (await policy.ValidateAsync(null, [meat.Value], CancellationToken.None)).Should().Equal(meat);
        food.OperationTypeIds.Should().Equal(drinks);
    }

    [Fact]
    public async Task Rejects_UnknownType_NonExpenseType_TypeOfAnotherCategory()
    {
        var food = AddType(OperationKind.Expense, "Еда");
        var salary = AddType(OperationKind.Income, "Зарплата");
        var other = ExpenseCategory.Create(ExpenseCategoryId.New(), "Питание", [food]);
        var policy = Policy(other);

        await FluentActions.Awaiting(() => policy.ValidateAsync(null, [Guid.NewGuid()], CancellationToken.None))
            .Should().ThrowAsync<OperationTypeNotFoundForCategoryException>();
        await FluentActions.Awaiting(() => policy.ValidateAsync(null, [salary.Value], CancellationToken.None))
            .Should().ThrowAsync<OperationTypeNotExpenseException>();
        await FluentActions.Awaiting(() => policy.ValidateAsync(null, [food.Value], CancellationToken.None))
            .Should().ThrowAsync<OperationTypeAlreadyInCategoryException>().WithMessage("*«Еда»*«Питание»*");
    }

    [Fact]
    public async Task OwnMembers_AreNotAConflict_AndAKeptInactiveTypeIsAllowedButNotANewOne()
    {
        var food = AddType(OperationKind.Expense, "Еда");
        var oldType = AddType(OperationKind.Expense, "Старое", isActive: false);
        var newInactive = AddType(OperationKind.Expense, "Новое неактивное", isActive: false);
        var self = ExpenseCategory.Create(ExpenseCategoryId.New(), "Питание", [food, oldType]);
        var policy = Policy(self);

        (await policy.ValidateAsync(self, [food.Value, oldType.Value, food.Value], CancellationToken.None))
            .Should().Equal(food, oldType);
        await FluentActions.Awaiting(() => policy.ValidateAsync(self, [newInactive.Value], CancellationToken.None))
            .Should().ThrowAsync<OperationTypeInactiveForCategoryException>();
    }

    [Fact]
    public async Task Normalizes_DescendantsOfASelectedNode_InEitherOrder_ButKeepsAnExceptionInsideAnotherCategory()
    {
        // Issue #141: «Еда и напитки» / «Мясо» / «Курица», «Алкоголь» explicitly in another category, «Пиво» under it.
        var drinks = AddType(OperationKind.Expense, "Еда и напитки");
        var meat = AddType(OperationKind.Expense, "Мясо", drinks);
        var chicken = AddType(OperationKind.Expense, "Курица", meat);
        var alcohol = AddType(OperationKind.Expense, "Алкоголь", drinks);
        var beer = AddType(OperationKind.Expense, "Пиво", alcohol);
        var alcoholCategory = ExpenseCategory.Create(ExpenseCategoryId.New(), "Алкоголь", [alcohol]);
        var policy = Policy(alcoholCategory);

        (await policy.ValidateAsync(null, [meat.Value, chicken.Value, drinks.Value], CancellationToken.None))
            .Should().Equal(drinks);
        (await policy.ValidateAsync(null, [drinks.Value, chicken.Value, meat.Value, drinks.Value], CancellationToken.None))
            .Should().Equal(drinks);
        (await policy.ValidateAsync(null, [meat.Value, chicken.Value], CancellationToken.None))
            .Should().Equal(meat);
        // «Пиво» is under the «Алкоголь» exception: selecting it in the parent's category is a new, nearer assignment.
        (await policy.ValidateAsync(null, [drinks.Value, beer.Value], CancellationToken.None))
            .Should().Equal(drinks, beer);
        // The same node explicitly in two categories is still a conflict.
        await FluentActions.Awaiting(() => policy.ValidateAsync(null, [drinks.Value, alcohol.Value], CancellationToken.None))
            .Should().ThrowAsync<OperationTypeAlreadyInCategoryException>();
    }
}
