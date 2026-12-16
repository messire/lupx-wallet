using FluentAssertions;
using LupexWallet.Operations.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.Operations.Infrastructure;
using LupexWallet.SharedKernel;
using MediatR;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.Operations;

/// <summary>
/// OperationRecorder.RecordAsync(OperationRecordRequest) (ADR-0013 §3, ADR-0012 М17, К9, ADR-0014 §4): the request is
/// sent as the regular CreateOperationCommand (currency and explicit parts passed through, no adjustment mode) and the
/// created transaction comes back with its kind and all its postings.
/// </summary>
public sealed class OperationRecorderTests
{
    private readonly ISender _sender = Substitute.For<ISender>();

    private static OperationDto Dto(IReadOnlyList<PostingDto> postings) => new(
        Guid.NewGuid(), OperationKind.Expense, postings[0].WalletId, postings[0].AccountId, Guid.NewGuid(), 40m, postings[0].CurrencyId,
        new DateOnly(2026, 11, 30), AdjustmentMode: null, StatedBalanceAmount: null, postings, DateTimeOffset.UtcNow,
        DateTimeOffset.UtcNow, IsDeleted: false, DeletedAt: null, FeeMode: null, FeeValue: null, FeeAmount: null);

    private static PostingDto MainPosting(Guid walletId, Guid accountId, Guid currencyId, decimal amount) =>
        new(Guid.NewGuid(), PostingRole.Main, walletId, accountId, currencyId, amount, null, null, false);

    [Fact]
    public async Task RecordAsync_SendsCreateOperationCommandWithCurrencyAndParts_AndReturnsKindAndPostings()
    {
        var walletId = WalletId.New();
        var typeId = OperationTypeId.New();
        var currencyId = new CurrencyId(Guid.NewGuid());
        var spillAccount = AccountId.New();
        var spillCurrency = Guid.NewGuid();
        var explicitParts = new List<OperationPartInput> { new(spillAccount, 37.5m, 30m) };
        var date = new DateOnly(2026, 11, 30);
        var accountC = Guid.NewGuid();
        var spill = new PostingDto(
            Guid.NewGuid(), PostingRole.Spill, walletId.Value, spillAccount.Value, spillCurrency, -37.5m, 30m, 1.25m, IsManualRate: true);
        var dto = Dto([MainPosting(walletId.Value, accountC, currencyId.Value, -10m), spill]);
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
        recorded.Kind.Should().Be(OperationKind.Expense);
        recorded.CurrencyId.Should().Be(currencyId);
        recorded.Amount.Should().Be(40m);
        recorded.OperationDate.Should().Be(dto.OperationDate);
        recorded.PrimaryPosting.Should().Be(new PostingFact(new AccountId(accountC), walletId, currencyId, -10m, PostingRole.Main));
        recorded.Postings.Should().Equal(
            new PostingFact(new AccountId(accountC), walletId, currencyId, -10m, PostingRole.Main),
            new PostingFact(spillAccount, walletId, new CurrencyId(spillCurrency), -37.5m, PostingRole.Spill, 30m, 1.25m, true));
    }

    [Fact]
    public async Task RecordAsync_WithoutParts_LeavesTheSpillToTheUseCase()
    {
        CreateOperationCommand? sent = null;
        _sender.Send(Arg.Do<CreateOperationCommand>(c => sent = c), Arg.Any<CancellationToken>())
            .Returns(Dto([MainPosting(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), -40m)]));

        var recorded = await new OperationRecorder(_sender).RecordAsync(
            new OperationRecordRequest(WalletId.New(), OperationTypeId.New(), new CurrencyId(Guid.NewGuid()), 40m, new DateOnly(2026, 11, 30), Parts: null),
            CancellationToken.None);

        sent!.Parts.Should().BeNull("null — the server computes the spill; an empty list would forbid it");
        recorded.Postings.Should().ContainSingle().Which.Role.Should().Be(PostingRole.Main);
    }
}
