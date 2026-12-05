using FluentAssertions;
using LupexWallet.Operations.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.Operations;

/// <summary>
/// RestoreTransferCommandHandler (ADR-0002, §3; ADR-0014 §3) — восстанавливает перевод целиком (одна транзакция) и
/// повторно применяет обе сохранённые проводки на своих счетах (источник — списание, получатель — зачисление).
/// </summary>
public sealed class RestoreTransferCommandHandlerTests
{
    private static readonly CurrencyId Currency = new(Guid.NewGuid());
    private static Money Money(decimal amount) => new(amount, Currency);

    private readonly IOperationRepository _repository = Substitute.For<IOperationRepository>();
    private readonly IOperationsUnitOfWork _unitOfWork = Substitute.For<IOperationsUnitOfWork>();
    private readonly IWalletBalanceGateway _walletBalanceGateway = Substitute.For<IWalletBalanceGateway>();
    private readonly IAccountCorrectionsReconciler _correctionsReconciler = Substitute.For<IAccountCorrectionsReconciler>();

    private RestoreTransferCommandHandler CreateHandler() =>
        new(_repository, _unitOfWork, _walletBalanceGateway, _correctionsReconciler);

    private Operation ArrangeTransfer(bool deleted, WalletId? sourceWallet = null, WalletId? targetWallet = null)
    {
        var transfer = AccountTestSupport.CreateTransfer(sourceWallet ?? WalletId.New(), targetWallet ?? WalletId.New(), Money(50m),
            DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-3));
        if (deleted)
        {
            transfer.SoftDelete();
        }

        _repository.Found(transfer);
        return transfer;
    }

    [Fact]
    public void Command_IsMarkedAsCommand_SoThatTransactionBehaviorApplies()
    {
        new RestoreTransferCommand(Guid.NewGuid()).Should().BeAssignableTo<ICommand<TransferDto>>();
    }

    [Fact]
    public async Task Handle_UnknownTransfer_ThrowsKeyNotFoundException()
    {
        _repository.FindWalletIdsAsync(Arg.Any<OperationId>(), Arg.Any<CancellationToken>()).Returns((IReadOnlyList<WalletId>?)null);

        var act = () => CreateHandler().Handle(new RestoreTransferCommand(Guid.NewGuid()), CancellationToken.None);

        await act.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task Handle_DeletedTransfer_ReappliesBothPostingsOnTheirOwnAccountsAndSavesOnce()
    {
        var sourceWallet = WalletId.New();
        var targetWallet = WalletId.New();
        var transfer = ArrangeTransfer(deleted: true, sourceWallet, targetWallet);

        var result = await CreateHandler().Handle(new RestoreTransferCommand(transfer.Id.Value), CancellationToken.None);

        await _walletBalanceGateway.Received(1).ApplyAccountDeltaAsync(
            AccountTestSupport.AccountOf(sourceWallet), Arg.Is<Money>(m => m.Amount == -50m), Arg.Any<CancellationToken>());
        await _walletBalanceGateway.Received(1).ApplyAccountDeltaAsync(
            AccountTestSupport.AccountOf(targetWallet), Arg.Is<Money>(m => m.Amount == 50m), Arg.Any<CancellationToken>());
        await _walletBalanceGateway.Received(2).ApplyAccountDeltaAsync(Arg.Any<AccountId>(), Arg.Any<Money>(), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());

        transfer.IsDeleted.Should().BeFalse();
        result.Id.Should().Be(transfer.Id.Value);
        result.SourceAccountId.Should().Be(sourceWallet.Value);
        result.TargetAccountId.Should().Be(targetWallet.Value);
        result.IsDeleted.Should().BeFalse();
        result.DeletedAt.Should().BeNull();
    }

    [Fact]
    public async Task Handle_NotDeletedTransfer_ThrowsTransferNotDeletedExceptionAndDoesNotTouchAnyWallet()
    {
        var transfer = ArrangeTransfer(deleted: false);

        var act = () => CreateHandler().Handle(new RestoreTransferCommand(transfer.Id.Value), CancellationToken.None);

        await act.Should().ThrowAsync<TransferNotDeletedException>();
        await _walletBalanceGateway.DidNotReceive().ApplyAccountDeltaAsync(Arg.Any<AccountId>(), Arg.Any<Money>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_PostingMovedToAnUnlockedWallet_ThrowsRecordModifiedConcurrently()
    {
        var transfer = ArrangeTransfer(deleted: true);
        _repository.FindWalletIdsAsync(transfer.Id, Arg.Any<CancellationToken>()).Returns([transfer.WalletId]);

        var act = () => CreateHandler().Handle(new RestoreTransferCommand(transfer.Id.Value), CancellationToken.None);

        await act.Should().ThrowAsync<RecordModifiedConcurrentlyException>();
        await _walletBalanceGateway.DidNotReceive().ApplyAccountDeltaAsync(Arg.Any<AccountId>(), Arg.Any<Money>(), Arg.Any<CancellationToken>());
    }
}
