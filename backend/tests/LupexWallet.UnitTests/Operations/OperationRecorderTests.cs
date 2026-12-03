using FluentAssertions;
using LupexWallet.Operations.Application;
using LupexWallet.Operations.Infrastructure;
using LupexWallet.SharedKernel;
using MediatR;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.Operations;

/// <summary>
/// OperationRecorder.RecordAsync(OperationRecordRequest) (ADR-0013 §3, ADR-0012 М17, К9): the request is sent as the
/// regular CreateOperationCommand (currency and explicit parts passed through, no adjustment mode) and the created
/// operation comes back with its account C and its spill parts.
/// </summary>
public sealed class OperationRecorderTests
{
    private readonly ISender _sender = Substitute.For<ISender>();

    private static OperationDto Dto(Guid accountId, IReadOnlyList<OperationSpillPartDto> parts) => new(
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 40m, Guid.NewGuid(), new DateOnly(2026, 11, 30), AdjustmentMode: null,
        TransferId: null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, IsDeleted: false, DeletedAt: null, IsCorrection: false,
        StatedBalanceAmount: null, accountId, AppliedDelta: -10m, parts);

    [Fact]
    public async Task RecordAsync_SendsCreateOperationCommandWithCurrencyAndParts_AndReturnsAccountAndParts()
    {
        var walletId = WalletId.New();
        var typeId = OperationTypeId.New();
        var currencyId = new CurrencyId(Guid.NewGuid());
        var spillAccount = AccountId.New();
        var explicitParts = new List<OperationPartInput> { new(spillAccount, 37.5m, 30m) };
        var date = new DateOnly(2026, 11, 30);
        var accountC = Guid.NewGuid();
        var part = new OperationSpillPartDto(spillAccount.Value, Guid.NewGuid(), -37.5m, 30m, 1.25m, IsManualRate: true);
        var dto = Dto(accountC, [part]);
        CreateOperationCommand? sent = null;
        _sender.Send(Arg.Do<CreateOperationCommand>(c => sent = c), Arg.Any<CancellationToken>()).Returns(dto);

        var recorded = await new OperationRecorder(_sender).RecordAsync(
            new OperationRecordRequest(walletId, typeId, currencyId, 40m, date, explicitParts), CancellationToken.None);

        sent.Should().NotBeNull();
        sent!.WalletId.Should().Be(walletId.Value);
        sent.OperationTypeId.Should().Be(typeId.Value);
        sent.Amount.Should().Be(40m);
        sent.OperationDate.Should().Be(date);
        sent.AdjustmentMode.Should().BeNull();
        sent.CurrencyId.Should().Be(currencyId.Value);
        sent.Parts.Should().BeSameAs(explicitParts);

        recorded.OperationId.Should().Be(new OperationId(dto.Id));
        recorded.WalletId.Should().Be(new WalletId(dto.WalletId));
        recorded.CurrencyId.Should().Be(new CurrencyId(dto.CurrencyId));
        recorded.Amount.Should().Be(40m);
        recorded.OperationDate.Should().Be(dto.OperationDate);
        recorded.AccountId.Should().Be(new AccountId(accountC));
        recorded.Parts.Should().Equal(new OperationPartFact(spillAccount, new CurrencyId(part.CurrencyId), -37.5m, 30m, 1.25m, true));
    }

    [Fact]
    public async Task RecordAsync_WithoutCurrencyAndParts_LeavesThemToTheUseCase()
    {
        CreateOperationCommand? sent = null;
        _sender.Send(Arg.Do<CreateOperationCommand>(c => sent = c), Arg.Any<CancellationToken>()).Returns(Dto(Guid.NewGuid(), []));

        var recorded = await new OperationRecorder(_sender).RecordAsync(
            new OperationRecordRequest(WalletId.New(), OperationTypeId.New(), CurrencyId: null, 40m, new DateOnly(2026, 11, 30), Parts: null),
            CancellationToken.None);

        sent!.CurrencyId.Should().BeNull("the currency of the wallet's single account (ADR-0013 §10)");
        sent.Parts.Should().BeNull("null — the server computes the spill; an empty list would forbid it");
        recorded.Parts.Should().BeEmpty();
    }
}
