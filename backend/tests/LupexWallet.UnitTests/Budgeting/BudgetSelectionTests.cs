using FluentAssertions;
using LupexWallet.Budgeting.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Budgeting;

/// <summary>R1b (ADR-0020 §2/§8): the month budget choice and the necessary flag of an expense category.</summary>
public sealed class BudgetSelectionTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly ExpenseCategoryId Food = ExpenseCategoryId.New();
    private static readonly ExpenseCategoryId Rent = ExpenseCategoryId.New();
    private static readonly DateOnly December = new(2026, 12, 1);

    private static BudgetSelectionCandidate Candidate(CurrencyId currency, params ExpenseCategoryId[] categories) =>
        new(BudgetId.New(), currency, categories);

    [Fact]
    public void One_consistent_set_is_used_automatically()
    {
        var usd = Candidate(Usd, Food);
        var eur = Candidate(Eur, Rent);

        var resolution = BudgetSelectionPolicy.Resolve(December, [usd, eur], null);

        resolution.Mode.Should().Be(BudgetSelectionMode.Automatic);
        resolution.Status.Should().Be(BudgetSelectionStatus.Consistent);
        resolution.EffectiveBudgetIds.Should().BeEquivalentTo([usd.BudgetId, eur.BudgetId]);
        resolution.Uses(usd.BudgetId, Food).Should().BeTrue();
    }

    [Fact]
    public void Overlap_without_a_choice_is_a_conflict_of_the_overlapping_category_only()
    {
        var usd = Candidate(Usd, Food, Rent);
        var eur = Candidate(Eur, Food);

        var resolution = BudgetSelectionPolicy.Resolve(December, [usd, eur], null);

        resolution.Status.Should().Be(BudgetSelectionStatus.Conflict);
        resolution.ConflictCategoryIds.Should().Equal(Food);
        resolution.Uses(usd.BudgetId, Food).Should().BeFalse();
        resolution.Uses(eur.BudgetId, Food).Should().BeFalse();
        resolution.Uses(usd.BudgetId, Rent).Should().BeTrue();
    }

    [Fact]
    public void Explicit_choice_resolves_the_overlap_and_reports_missing_and_not_selected()
    {
        var usd = Candidate(Usd, Food);
        var eur = Candidate(Eur, Food);
        var deleted = BudgetId.New();

        var resolution = BudgetSelectionPolicy.Resolve(December, [usd, eur], [usd.BudgetId, deleted]);

        resolution.Mode.Should().Be(BudgetSelectionMode.Explicit);
        resolution.Status.Should().Be(BudgetSelectionStatus.Consistent);
        resolution.EffectiveBudgetIds.Should().Equal(usd.BudgetId);
        resolution.MissingBudgetIds.Should().Equal(deleted);
        resolution.NotSelectedBudgetIds.Should().Equal(eur.BudgetId);
    }

    [Fact]
    public void Month_without_budgets_is_empty()
    {
        BudgetSelectionPolicy.Resolve(December, [], null).Status.Should().Be(BudgetSelectionStatus.Empty);
    }

    [Fact]
    public void Selection_is_normalized_and_a_no_op_replace_raises_nothing()
    {
        var a = BudgetId.New();
        var b = BudgetId.New();
        var selection = BudgetMonthSelection.Create(new BudgetMonth(2026, 12), [b, a, a]);

        selection.Month.Should().Be(December);
        selection.BudgetIds.Should().BeEquivalentTo([a, b]).And.HaveCount(2);
        selection.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<BudgetMonthSelectionChanged>();

        selection.ClearDomainEvents();
        selection.Replace([a, b]);
        selection.DomainEvents.Should().BeEmpty();

        selection.Replace([a]);
        var changed = selection.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<BudgetMonthSelectionChanged>().Subject;
        changed.NewBudgetIds.Should().Equal(a);
    }

    [Fact]
    public void Empty_or_too_large_selection_is_rejected()
    {
        FluentActions.Invoking(() => BudgetMonthSelection.Create(new BudgetMonth(2026, 12), []))
            .Should().Throw<BudgetSelectionEmptyException>();
        FluentActions.Invoking(() => BudgetMonthSelection.Create(
                new BudgetMonth(2026, 12), Enumerable.Range(0, BudgetMonthSelection.MaxBudgets + 1).Select(_ => BudgetId.New()).ToList()))
            .Should().Throw<BudgetSelectionTooLargeException>();
    }

    [Fact]
    public void Necessary_flag_is_false_by_default_and_changes_alone_with_an_event()
    {
        var category = ExpenseCategory.Create(ExpenseCategoryId.New(), "Продукты", [OperationTypeId.New()]);
        category.IsNecessary.Should().BeFalse();
        category.ClearDomainEvents();

        category.Update(null, null, isNecessary: true);

        category.IsNecessary.Should().BeTrue();
        category.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<ExpenseCategoryUpdated>();

        category.ClearDomainEvents();
        category.Update(null, null, isNecessary: null);
        category.IsNecessary.Should().BeTrue("PATCH без поля не меняет признак");
        category.DomainEvents.Should().BeEmpty();
    }
}
