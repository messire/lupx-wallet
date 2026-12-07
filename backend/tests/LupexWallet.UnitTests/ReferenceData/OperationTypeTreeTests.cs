using FluentAssertions;
using LupexWallet.ReferenceData.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.ReferenceData;

/// <summary>
/// ADR-0018 §1, §5: инварианты дерева типов операций — родитель того же направления и активный, корни ручных
/// корректировок, запрет циклов, уникальность имён среди активных соседей, ручной порядок, архив/восстановление ветки,
/// проверки слияния.
/// </summary>
public sealed class OperationTypeTreeTests
{
    private static OperationTypeTree Expense() => new(OperationKind.Expense, []);

    private static OperationType Add(OperationTypeTree tree, string name, OperationType? parent = null) =>
        tree.AddNew(OperationTypeId.New(), name, parent?.Id, null, null);

    [Fact]
    public void AddNew_AppendsAsLastSibling_AndKeepsParent()
    {
        var tree = Expense();
        var food = Add(tree, "Еда");
        var sweets = Add(tree, "Сладкое", food);
        var veg = Add(tree, "Овощи", food);

        tree.ChildrenOf(food.Id).Should().Equal(sweets, veg);
        sweets.ParentId.Should().Be(food.Id);
        veg.SortOrder.Should().BeGreaterThan(sweets.SortOrder);
    }

    [Fact]
    public void AddNew_FourLevels_PathIsFull()
    {
        var tree = Expense();
        var a = Add(tree, "Еда");
        var b = Add(tree, "Сладкое", a);
        var c = Add(tree, "К чаю", b);
        var d = Add(tree, "Печенье", c);

        tree.PathOf(d.Id).Should().Be("Еда / Сладкое / К чаю / Печенье");
        tree.DescendantsOf(a.Id).Should().BeEquivalentTo([b, c, d]);
    }

    [Fact]
    public void AddNew_SameNameAmongActiveSiblings_IgnoringCaseAndSpaces_Throws()
    {
        var tree = Expense();
        var food = Add(tree, "Еда");
        Add(tree, "Сладкое", food);

        var act = () => Add(tree, "  сладкое ", food);

        act.Should().Throw<OperationTypeNameConflictException>();
    }

    [Fact]
    public void AddNew_SameNameInOtherBranch_IsAllowed()
    {
        var tree = Expense();
        var food = Add(tree, "Еда");
        var cafe = Add(tree, "Кафе");
        Add(tree, "Десерты", food);

        var act = () => Add(tree, "Десерты", cafe);

        act.Should().NotThrow();
    }

    [Fact]
    public void AddNew_SameNameAsArchivedSibling_IsAllowed()
    {
        var tree = Expense();
        var old = Add(tree, "Еда");
        tree.ArchiveBranch(old);

        var act = () => Add(tree, "Еда");

        act.Should().NotThrow();
    }

    [Fact]
    public void AddNew_UnderArchivedParent_Throws()
    {
        var tree = Expense();
        var food = Add(tree, "Еда");
        tree.ArchiveBranch(food);

        var act = () => Add(tree, "Сладкое", food);

        act.Should().Throw<OperationTypeInactiveException>();
    }

    [Fact]
    public void AddNew_MissingParent_Throws()
    {
        var act = () => Expense().AddNew(OperationTypeId.New(), "X", OperationTypeId.New(), null, null);

        act.Should().Throw<OperationTypeParentNotFoundException>();
    }

    [Fact]
    public void AddNew_DeltaAdjustmentChild_Throws()
    {
        var tree = new OperationTypeTree(OperationKind.DeltaAdjustment, []);
        var root = Add(tree, "Правка");

        var act = () => Add(tree, "Подправка", root);

        act.Should().Throw<OperationTypeDirectionMismatchException>();
    }

    [Theory]
    [InlineData("bad icon")]
    [InlineData("UPPER")]
    [InlineData("a-very-long-icon-name-that-is-more-than-forty-chars")]
    public void AddNew_InvalidIcon_Throws(string icon)
    {
        var act = () => Expense().AddNew(OperationTypeId.New(), "Еда", null, icon, null);

        act.Should().Throw<OperationTypeAppearanceInvalidException>();
    }

    [Theory]
    [InlineData("red")]
    [InlineData("#12345")]
    [InlineData("#GGGGGG")]
    public void AddNew_InvalidColor_Throws(string color)
    {
        var act = () => Expense().AddNew(OperationTypeId.New(), "Еда", null, null, color);

        act.Should().Throw<OperationTypeAppearanceInvalidException>();
    }

    [Fact]
    public void AddNew_ValidAppearance_IsKept_ColorUpperCase()
    {
        var node = Expense().AddNew(OperationTypeId.New(), "Еда", null, "shopping-cart", "#a1b2c3");

        node.Icon.Should().Be("shopping-cart");
        node.Color.Should().Be("#A1B2C3");
    }

    [Fact]
    public void Move_UnderOwnDescendant_ThrowsCycle()
    {
        var tree = Expense();
        var a = Add(tree, "A");
        var b = Add(tree, "B", a);
        var c = Add(tree, "C", b);

        var act = () => tree.Move(a, c.Id, 0);

        act.Should().Throw<OperationTypeCycleException>();
        a.ParentId.Should().BeNull();
    }

    [Fact]
    public void Move_UnderItself_ThrowsCycle()
    {
        var tree = Expense();
        var a = Add(tree, "A");

        var act = () => tree.Move(a, a.Id, 0);

        act.Should().Throw<OperationTypeCycleException>();
    }

    [Fact]
    public void Move_BranchToOtherParent_KeepsIdsAndChildren_RenumbersOldSiblings()
    {
        var tree = Expense();
        var food = Add(tree, "Еда");
        var sweets = Add(tree, "Сладкое", food);
        var tea = Add(tree, "К чаю", sweets);
        var veg = Add(tree, "Овощи", food);
        var cafe = Add(tree, "Кафе");
        var sweetsId = sweets.Id;

        tree.Move(sweets, cafe.Id, 0);

        sweets.Id.Should().Be(sweetsId);
        sweets.ParentId.Should().Be(cafe.Id);
        tea.ParentId.Should().Be(sweets.Id);
        tree.ChildrenOf(food.Id).Should().Equal(veg);
        veg.SortOrder.Should().Be(0);
        sweets.DomainEvents.OfType<OperationTypeMoved>().Should().ContainSingle();
    }

    [Fact]
    public void Move_ToRoot_AtIndex()
    {
        var tree = Expense();
        var a = Add(tree, "A");
        var b = Add(tree, "B");
        var child = Add(tree, "C", a);

        tree.Move(child, null, 1);

        tree.ChildrenOf(null).Should().Equal(a, child, b);
    }

    [Fact]
    public void Move_ReorderSiblings_IndexClampedToEnd()
    {
        var tree = Expense();
        var a = Add(tree, "A");
        var b = Add(tree, "B");
        var c = Add(tree, "C");

        tree.Move(a, null, 99);
        tree.ChildrenOf(null).Should().Equal(b, c, a);

        tree.Move(c, null, 0);
        tree.ChildrenOf(null).Should().Equal(c, b, a);
        tree.ChildrenOf(null).Select(x => x.SortOrder).Should().Equal(0, 1, 2);
    }

    [Fact]
    public void Move_ActiveNode_IndexCountsOnlyActiveSiblings()
    {
        var tree = Expense();
        var a = Add(tree, "A");
        var archived = Add(tree, "Old");
        var b = Add(tree, "B");
        var c = Add(tree, "C");
        tree.ArchiveBranch(archived);

        // Active siblings without c: [A, B]; index 1 → before B (after the archived one).
        tree.Move(c, null, 1);

        tree.ChildrenOf(null).Where(x => x.IsActive).Should().Equal(a, c, b);
    }

    [Fact]
    public void Move_SamePosition_RaisesNoMovedEvent()
    {
        var tree = Expense();
        Add(tree, "A");
        var b = Add(tree, "B");
        b.ClearDomainEvents();

        tree.Move(b, null, 1);

        b.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void Move_NameTakenUnderNewParent_Throws()
    {
        var tree = Expense();
        var food = Add(tree, "Еда");
        var cafe = Add(tree, "Кафе");
        Add(tree, "Десерты", food);
        var cafeDesserts = Add(tree, "Десерты", cafe);

        var act = () => tree.Move(cafeDesserts, food.Id, 0);

        act.Should().Throw<OperationTypeNameConflictException>();
    }

    [Fact]
    public void Move_WithRename_ChecksOnlyTheFinalNameAtTheNewParent()
    {
        var tree = Expense();
        var food = Add(tree, "Еда");
        var cafe = Add(tree, "Кафе");
        Add(tree, "Десерты", food);
        Add(tree, "Выпечка", cafe);
        var cafeDesserts = Add(tree, "Десерты", cafe);

        // The old name is taken at the new parent and the new name at the old one: the final state is valid.
        tree.Move(cafeDesserts, food.Id, int.MaxValue, " Выпечка ");

        cafeDesserts.Name.Should().Be("Выпечка");
        cafeDesserts.ParentId.Should().Be(food.Id);
        tree.ChildrenOf(food.Id).Last().Should().Be(cafeDesserts);
    }

    [Fact]
    public void Move_WithRename_FinalNameTakenAtNewParent_ThrowsAndChangesNothing()
    {
        var tree = Expense();
        var food = Add(tree, "Еда");
        var cafe = Add(tree, "Кафе");
        Add(tree, "Торты", food);
        var cafeDesserts = Add(tree, "Десерты", cafe);

        var act = () => tree.Move(cafeDesserts, food.Id, 0, "торты");

        act.Should().Throw<OperationTypeNameConflictException>();
        cafeDesserts.Name.Should().Be("Десерты");
        cafeDesserts.ParentId.Should().Be(cafe.Id);
    }

    [Fact]
    public void Move_NodeOfOtherDirection_Throws()
    {
        var expense = Expense();
        var income = new OperationTypeTree(OperationKind.Income, []);
        var salary = Add(income, "Зарплата");

        var act = () => expense.Move(salary, null, 0);

        act.Should().Throw<OperationTypeDirectionMismatchException>();
    }

    [Fact]
    public void ArchiveBranch_ArchivesActiveDescendants_KeepsAlreadyArchived()
    {
        var tree = Expense();
        var food = Add(tree, "Еда");
        var sweets = Add(tree, "Сладкое", food);
        var old = Add(tree, "Старое", food);
        tree.ArchiveBranch(old);
        old.ClearDomainEvents();

        var archived = tree.ArchiveBranch(food);

        archived.Should().BeEquivalentTo([food, sweets]);
        old.DomainEvents.Should().BeEmpty("ранее архивный узел не архивируется повторно");
        new[] { food, sweets, old }.Should().OnlyContain(x => !x.IsActive);
    }

    [Fact]
    public void Restore_RestoresArchivedAncestors_NotDescendantsByDefault()
    {
        var tree = Expense();
        var food = Add(tree, "Еда");
        var sweets = Add(tree, "Сладкое", food);
        var tea = Add(tree, "К чаю", sweets);
        tree.ArchiveBranch(food);

        var restored = tree.Restore(sweets, includeDescendants: false);

        restored.Should().Equal(food, sweets);
        tea.IsActive.Should().BeFalse();
    }

    [Fact]
    public void Restore_WithDescendants_RestoresBranch()
    {
        var tree = Expense();
        var food = Add(tree, "Еда");
        var sweets = Add(tree, "Сладкое", food);
        tree.ArchiveBranch(food);

        tree.Restore(food, includeDescendants: true);

        sweets.IsActive.Should().BeTrue();
        sweets.DomainEvents.OfType<OperationTypeRestored>().Should().ContainSingle();
    }

    [Fact]
    public void Restore_NameTakenByActiveSibling_ThrowsAndChangesNothing()
    {
        var tree = Expense();
        var old = Add(tree, "Еда");
        tree.ArchiveBranch(old);
        Add(tree, "еда");

        var act = () => tree.Restore(old, includeDescendants: false);

        act.Should().Throw<OperationTypeNameConflictException>();
        old.IsActive.Should().BeFalse();
    }

    [Fact]
    public void CheckMerge_IntoDescendant_IsBlocked()
    {
        var tree = Expense();
        var a = Add(tree, "A");
        var b = Add(tree, "B", a);

        tree.CheckMerge(a, b).CanMerge.Should().BeFalse();
        tree.CheckMerge(a, a).CanMerge.Should().BeFalse();
    }

    [Fact]
    public void CheckMerge_InactiveTarget_IsBlocked()
    {
        var tree = Expense();
        var a = Add(tree, "A");
        var b = Add(tree, "B");
        tree.ArchiveBranch(b);

        tree.CheckMerge(a, b).BlockingReasons.Should().NotBeEmpty();
    }

    [Fact]
    public void CheckMerge_ChildNameConflict_IsReported()
    {
        var tree = Expense();
        var a = Add(tree, "A");
        var b = Add(tree, "B");
        Add(tree, "Общее", a);
        Add(tree, "общее", b);

        var check = tree.CheckMerge(a, b);

        check.NameConflicts.Should().Equal("Общее");
        check.CanMerge.Should().BeFalse();
    }

    [Fact]
    public void Merge_MovesChildrenUnderTargetAppended_ArchivesSource()
    {
        var tree = Expense();
        var source = Add(tree, "Продукты");
        var x = Add(tree, "Молоко", source);
        var target = Add(tree, "Еда");
        var existing = Add(tree, "Хлеб", target);

        tree.Merge(source, target, movedOperations: 5, movedPlans: 2);

        tree.ChildrenOf(target.Id).Should().Equal(existing, x);
        source.IsActive.Should().BeFalse();
        var merged = source.DomainEvents.OfType<OperationTypeMerged>().Should().ContainSingle().Subject;
        merged.TargetId.Should().Be(target.Id);
        (merged.MovedOperations, merged.MovedPlans, merged.MovedChildren).Should().Be((5, 2, 1));
    }

    [Fact]
    public void Merge_ChildIntoParent_IsAllowed()
    {
        var tree = Expense();
        var parent = Add(tree, "Еда");
        var child = Add(tree, "Продукты", parent);
        var grandChild = Add(tree, "Молоко", child);

        tree.Merge(child, parent, 0, 0);

        grandChild.ParentId.Should().Be(parent.Id);
        child.IsActive.Should().BeFalse();
    }

    [Fact]
    public void EnsureCanBeDeleted_WithChildren_Throws()
    {
        var node = OperationType.Create(OperationTypeId.New(), "Еда", OperationKind.Expense);

        var act = () => node.EnsureCanBeDeleted(isUsed: false, hasChildren: true);

        act.Should().Throw<OperationTypeHasChildrenException>();
    }
}
