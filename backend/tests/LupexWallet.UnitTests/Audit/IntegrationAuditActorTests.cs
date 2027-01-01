using FluentAssertions;
using LupexWallet.Audit.Application;
using LupexWallet.Audit.Domain;
using LupexWallet.Audit.Infrastructure;
using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.SharedKernel;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.Audit;

/// <summary>ADR-0034 §7: the audit actor Integration — domain VO, accessor and AuditRecorder mapping.</summary>
public sealed class IntegrationAuditActorTests
{
    [Fact]
    public void Integration_KeepsIdNameAndCorrelation()
    {
        var actor = AuditActor.Integration("chatgpt", "WalletChatGPT", "draft-1");

        actor.Kind.Should().Be(AuditActorKind.Integration);
        actor.IntegrationId.Should().Be("chatgpt");
        actor.IntegrationName.Should().Be("WalletChatGPT");
        actor.CorrelationId.Should().Be("draft-1");
        actor.SystemProcessName.Should().BeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Integration_WithoutId_Throws(string? id)
    {
        var act = () => AuditActor.Integration(id!, "WalletChatGPT", null);

        act.Should().Throw<AuditIntegrationIdRequiredException>();
    }

    [Fact]
    public void Integration_WithoutName_UsesTheIdAndTruncatesLongValues()
    {
        var actor = AuditActor.Integration(new string('a', 100), null, new string('c', 300));

        actor.IntegrationId.Should().HaveLength(AuditActor.IntegrationIdMaxLength);
        actor.IntegrationName.Should().Be(new string('a', 100), "the name falls back to the given id");
        actor.CorrelationId.Should().HaveLength(AuditActor.CorrelationIdMaxLength);
    }

    [Fact]
    public void UserAndSystem_HaveNoIntegrationFields()
    {
        AuditActor.User().IntegrationId.Should().BeNull();
        AuditActor.System("Job").CorrelationId.Should().BeNull();
    }

    [Fact]
    public void Accessor_DefaultsToUser_AndSetIntegrationActorMarksTheScope()
    {
        var accessor = new AuditActorAccessor();
        accessor.Current.Should().Be(AuditActorContext.User);
        accessor.Current.IsIntegration.Should().BeFalse();

        accessor.SetIntegrationActor("chatgpt", "WalletChatGPT", "trace-1");

        accessor.Current.IsIntegration.Should().BeTrue();
        accessor.Current.IsSystem.Should().BeFalse();
        accessor.Current.IntegrationId.Should().Be("chatgpt");
        accessor.Current.IntegrationName.Should().Be("WalletChatGPT");
        accessor.Current.CorrelationId.Should().Be("trace-1");
    }

    [Fact]
    public void Accessor_RejectsAnEmptyIntegrationId()
    {
        var act = () => new AuditActorAccessor().SetIntegrationActor(" ", "x", null);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task Recorder_WritesTheIntegrationActor()
    {
        var repository = Substitute.For<IAuditEntryRepository>();
        var accessor = new AuditActorAccessor();
        accessor.SetIntegrationActor("chatgpt", "WalletChatGPT", "trace-1");
        var recorder = new AuditRecorder(
            repository, Substitute.For<IAuditUnitOfWork>(), accessor,
            new DispatchDomainEventsInterceptor(Substitute.For<IDomainEventDispatcher>()));
        AuditEntry? recorded = null;
        repository.When(r => r.Add(Arg.Any<AuditEntry>())).Do(call => recorded = call.Arg<AuditEntry>());

        await recorder.RecordAsync("Operation", Guid.NewGuid(), "Created", [], CancellationToken.None);

        recorded!.Actor.Should().Be(AuditActor.Integration("chatgpt", "WalletChatGPT", "trace-1"));
        AuditEntryDto.FromDomain(recorded).Should().Match<AuditEntryDto>(d =>
            d.ActorKind == AuditActorKind.Integration && d.ActorIntegrationId == "chatgpt"
            && d.ActorIntegrationName == "WalletChatGPT" && d.CorrelationId == "trace-1");
    }
}
