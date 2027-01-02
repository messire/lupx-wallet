using FluentAssertions;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Operations;

/// <summary>
/// Issue #130: normalization and validation of the operation description (trim, blank → null, ≤ 255 code points, no lone
/// surrogate), the kinds that carry one (income, expense) and the PATCH semantics of an edit (keep / set / clear).
/// </summary>
public sealed class OperationDescriptionTests
{
    private static readonly CurrencyId Currency = new(Guid.NewGuid());
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private static Operation Expense(string? description) => Operation.CreateExpense(
        OperationId.New(), WalletId.New(), AccountId.New(), OperationTypeId.New(), new Money(10m, Currency), Today, [], description);

    private static void Edit(Operation operation, DescriptionChange change, OperationKind kind = OperationKind.Expense, decimal amount = 10m) =>
        operation.UpdateRegular(
            kind, operation.WalletId, operation.AccountId, operation.OperationTypeId!.Value, new Money(amount, Currency),
            operation.OperationDate, kind == OperationKind.Expense ? null : [], change);

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("\t\n ", null)]
    [InlineData("Guinness Draught", "Guinness Draught")]
    [InlineData("  Guinness Draught  ", "Guinness Draught")]
    [InlineData("Чайник  Bosch", "Чайник  Bosch")]
    public void Normalize_TrimsAndMapsBlankToNull(string? input, string? expected) =>
        OperationDescription.Normalize(input).Should().Be(expected);

    [Fact]
    public void Normalize_Accepts255Characters_Refuses256_WithoutCutting()
    {
        OperationDescription.Normalize(new string('a', 255)).Should().HaveLength(255);
        OperationDescription.Normalize(" " + new string('a', 255) + " ").Should().HaveLength(255, "the length is checked after trimming");

        var act = () => OperationDescription.Normalize(new string('a', 256));
        act.Should().Throw<OperationDescriptionInvalidException>().WithMessage("*255*");
    }

    [Fact]
    public void Normalize_CountsCodePoints_NotUtf16Units()
    {
        var emoji255 = string.Concat(Enumerable.Repeat("🍺", 255));
        emoji255.Length.Should().Be(510);
        OperationDescription.Normalize(emoji255).Should().Be(emoji255);
        OperationDescription.CodePointLength(emoji255).Should().Be(255);

        var act = () => OperationDescription.Normalize(emoji255 + "🍺");
        act.Should().Throw<OperationDescriptionInvalidException>();
    }

    [Theory]
    [InlineData("abc", 0xD800, "")]
    [InlineData("", 0xDC00, "abc")]
    [InlineData("a", 0xD800, "b")]
    public void Normalize_RefusesALoneSurrogate(string head, int surrogate, string tail)
    {
        // Built at run time: a lone surrogate in attribute metadata is replaced by U+FFFD by the compiler.
        var input = head + (char)surrogate + tail;
        var act = () => OperationDescription.Normalize(input);
        act.Should().Throw<OperationDescriptionInvalidException>();
    }

    [Theory]
    [InlineData(OperationKind.Income, true)]
    [InlineData(OperationKind.Expense, true)]
    [InlineData(OperationKind.DeltaAdjustment, false)]
    [InlineData(OperationKind.Transfer, false)]
    [InlineData(OperationKind.StatedBalanceCorrection, false)]
    public void NormalizeFor_OnlyIncomeAndExpense(OperationKind kind, bool allowed)
    {
        var act = () => OperationDescription.NormalizeFor(kind, "Guinness");
        if (allowed)
        {
            act().Should().Be("Guinness");
        }
        else
        {
            act.Should().Throw<OperationDescriptionNotAllowedException>();
            OperationDescription.NormalizeFor(kind, "  ").Should().BeNull("a blank description is no description");
        }
    }

    [Fact]
    public void Factories_StoreTheNormalizedDescription()
    {
        Expense("  Guinness Draught ").Description.Should().Be("Guinness Draught");
        Expense(null).Description.Should().BeNull();
        Operation.CreateIncome(OperationId.New(), WalletId.New(), AccountId.New(), OperationTypeId.New(), new Money(5m, Currency), Today, " ")
            .Description.Should().BeNull();
        Operation.CreateIncome(OperationId.New(), WalletId.New(), AccountId.New(), OperationTypeId.New(), new Money(5m, Currency), Today)
            .Description.Should().BeNull("existing callers (debts, funds, plan execution) pass none");

        var act = () => Expense(new string('x', 256));
        act.Should().Throw<OperationDescriptionInvalidException>();
    }

    [Fact]
    public void UpdateRegular_KeepSetClear()
    {
        var operation = Expense("Guinness Draught");

        Edit(operation, DescriptionChange.Keep, amount: 12m);
        operation.Description.Should().Be("Guinness Draught", "an absent field keeps the description");
        operation.Amount.Amount.Should().Be(12m);

        Edit(operation, DescriptionChange.Set(" Budweiser "));
        operation.Description.Should().Be("Budweiser");

        Edit(operation, DescriptionChange.Set(""));
        operation.Description.Should().BeNull();

        Edit(operation, DescriptionChange.Set("Budweiser"));
        Edit(operation, DescriptionChange.Set(null));
        operation.Description.Should().BeNull("explicit null clears");

        Edit(operation, DescriptionChange.Set("Budweiser"));
        var tooLong = () => Edit(operation, DescriptionChange.Set(new string('x', 256)));
        tooLong.Should().Throw<OperationDescriptionInvalidException>();
        operation.Description.Should().Be("Budweiser", "a refused edit changes nothing");
    }

    [Fact]
    public void UpdateRegular_ToADeltaAdjustment_NeedsTheDescriptionCleared()
    {
        var operation = Expense("Guinness");

        var keep = () => Edit(operation, DescriptionChange.Keep, OperationKind.DeltaAdjustment, -5m);
        keep.Should().Throw<OperationDescriptionNotAllowedException>();
        operation.Kind.Should().Be(OperationKind.Expense);

        Edit(operation, DescriptionChange.Set(null), OperationKind.DeltaAdjustment, -5m);
        operation.Kind.Should().Be(OperationKind.DeltaAdjustment);
        operation.Description.Should().BeNull();

        var set = () => Edit(operation, DescriptionChange.Set("x"), OperationKind.DeltaAdjustment, -5m);
        set.Should().Throw<OperationDescriptionNotAllowedException>();
    }

    [Fact]
    public void Description_DoesNotChangePostingsOrAmounts()
    {
        var plain = Expense(null);
        var described = Expense("Guinness Draught");
        described.Postings.Select(p => (p.Role, p.Amount)).Should().Equal(plain.Postings.Select(p => (p.Role, p.Amount)));
        described.Amount.Should().Be(plain.Amount);
    }

    [Fact]
    public void UpdatedEvent_DescriptionOnly_MoneyFactsUnchanged_AmountEdit_Changed()
    {
        // #159: Funds release nothing new for an edit that changed no money fact (ADR-0032, «Реализация #159»).
        var operation = Expense("Пиво");
        operation.ClearDomainEvents();
        Edit(operation, DescriptionChange.Set("Guinness"));
        operation.DomainEvents.OfType<OperationUpdated>().Single().MoneyFactsChanged.Should().BeFalse();

        operation.ClearDomainEvents();
        Edit(operation, DescriptionChange.Set("Guinness"), amount: 10.00m);
        operation.DomainEvents.OfType<OperationUpdated>().Single().MoneyFactsChanged.Should().BeFalse("100 and 100.00 are one fact");

        operation.ClearDomainEvents();
        Edit(operation, DescriptionChange.Set("Guinness"), amount: 12m);
        operation.DomainEvents.OfType<OperationUpdated>().Single().MoneyFactsChanged.Should().BeTrue();
    }
}
