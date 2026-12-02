using FluentAssertions;
using LupexWallet.Audit.Application;
using LupexWallet.Audit.Domain;
using LupexWallet.Audit.Infrastructure;
using LupexWallet.BalanceHistory.Domain;
using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.SharedKernel;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.BalanceHistory;

/// <summary>
/// Audit of snapshots (ADR-0006; ADR-0013 §8): entity_id stays the wallet (audit links by wallet keep working);
/// the snapshot's account is an explicit AccountId field next to SnapshotDate, so snapshots of several accounts
/// on one date are distinguishable.
/// </summary>
public sealed class BalanceSnapshotAuditHandlersTests
{
    private static readonly CurrencyId Currency = new(Guid.NewGuid());
    private static readonly DateOnly Date = new(2026, 3, 9);

    private readonly IAuditEntryRepository _repository = Substitute.For<IAuditEntryRepository>();
    private readonly List<AuditEntry> _recorded = [];

    private AuditRecorder CreateRecorder()
    {
        var actorAccessor = Substitute.For<IAuditActorAccessor>();
        actorAccessor.Current.Returns(AuditActorContext.User);
        _repository.When(r => r.Add(Arg.Any<AuditEntry>())).Do(call => _recorded.Add(call.Arg<AuditEntry>()));
        return new AuditRecorder(
            _repository, Substitute.For<IAuditUnitOfWork>(), actorAccessor,
            new DispatchDomainEventsInterceptor(Substitute.For<IDomainEventDispatcher>()));
    }

    [Fact]
    public async Task Created_RecordsAccountIdAsNewValue()
    {
        var walletId = WalletId.New();
        var accountId = AccountId.New();

        await new BalanceSnapshotCreatedAuditHandler(CreateRecorder()).Handle(
            new DomainEventNotification<BalanceSnapshotCreated>(new BalanceSnapshotCreated(walletId, Date, new Money(10m, Currency), accountId)),
            CancellationToken.None);

        var entry = _recorded.Should().ContainSingle().Subject;
        entry.EntityId.Should().Be(walletId.Value);
        entry.Action.Should().Be("SnapshotCreated");
        entry.Changes.Should().BeEquivalentTo(new[]
        {
            new AuditFieldChange("SnapshotDate", null, "2026-03-09"),
            new AuditFieldChange("Balance", null, "10"),
            new AuditFieldChange("AccountId", null, accountId.Value.ToString()),
        });
    }

    [Fact]
    public async Task Updated_RecordsAccountIdAsUnchangedField()
    {
        var accountId = AccountId.New();

        await new BalanceSnapshotUpdatedAuditHandler(CreateRecorder()).Handle(
            new DomainEventNotification<BalanceSnapshotUpdated>(new BalanceSnapshotUpdated(
                WalletId.New(), Date, new Money(1m, Currency), new Money(2m, Currency), accountId)),
            CancellationToken.None);

        _recorded.Single().Changes.Should().ContainEquivalentOf(
            new AuditFieldChange("AccountId", accountId.Value.ToString(), accountId.Value.ToString()));
    }

    [Fact]
    public async Task Deleted_RecordsAccountIdAsOldValue()
    {
        var accountId = AccountId.New();

        await new BalanceSnapshotDeletedAuditHandler(CreateRecorder()).Handle(
            new DomainEventNotification<BalanceSnapshotDeleted>(new BalanceSnapshotDeleted(
                WalletId.New(), Date, new Money(1m, Currency), accountId)),
            CancellationToken.None);

        _recorded.Single().Changes.Should().ContainEquivalentOf(new AuditFieldChange("AccountId", accountId.Value.ToString(), null));
    }
}
