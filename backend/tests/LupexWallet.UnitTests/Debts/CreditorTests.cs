using FluentAssertions;
using LupexWallet.Debts.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Debts;

/// <summary>
/// Creditor dictionary (ADR-0010 §3, B15: used by loans only). The Debt aggregate was merged into Fund on 2026-12-02
/// (B13): its tests moved to Funds/FundSpendingTests and Funds/RecordFundSpendingCommandHandlerTests.
/// </summary>
public sealed class CreditorTests
{
    [Fact]
    public void Creditor_RenameDeactivateDelete()
    {
        var creditor = Creditor.Create(CreditorId.New(), " Банк ");
        creditor.Name.Should().Be("Банк");
        creditor.IsActive.Should().BeTrue();

        creditor.ClearDomainEvents();
        creditor.Rename("Банк");
        creditor.DomainEvents.Should().BeEmpty("renaming to the same name is a no-op");

        creditor.Rename("Другой банк");
        creditor.Deactivate();
        creditor.IsActive.Should().BeFalse();
        creditor.DomainEvents.Should().HaveCount(2);

        creditor.Invoking(c => c.EnsureCanBeDeleted(isUsed: true)).Should().Throw<CreditorInUseException>();
        creditor.Invoking(c => c.EnsureCanBeDeleted(isUsed: false)).Should().NotThrow();
    }
}
