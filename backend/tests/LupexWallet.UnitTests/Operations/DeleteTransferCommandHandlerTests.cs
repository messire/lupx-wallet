using FluentAssertions;
using LupexWallet.Operations.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.Operations;

/// <summary>
/// DeleteTransferCommandHandler — атомарное удаление перевода (ADR-0014 §3): одна транзакция с обеими проводками,
/// реверс обеих проводок на своих счетах, одна дата удаления; транзакция другого вида — «не найдено».
/// </summary>
public sealed class DeleteTransferCommandHandlerTests
{
    private static readonly CurrencyId Currency = new(Guid.NewGuid());
    private static Money Money(decimal amount) => new(amount, Currency);
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private readonly IOperationRepository _repository = Substitute.For<IOperationRepository>();
    private readonly IOperationsUnitOfWork _unitOfWork = Substitute.For<IOperationsUnitOfWork>();
    private readonly IWalletBalanceGateway _walletBalanceGateway = Substitute.For<IWalletBalanceGateway>();
    private readonly IAccountCorrectionsReconciler _correctionsReconciler = Substitute.For<IAccountCorrectionsReconciler>();

    private DeleteTransferCommandHandler CreateHandler() =>
        new(_repository, _unitOfWork, _walletBalanceGateway, _correctionsReconciler);

    [Fact]
    public async Task Handle_UnknownTransfer_ThrowsKeyNotFoundException()
    {
        _repository.FindWalletIdsAsync(Arg.Any<OperationId>(), Arg.Any<CancellationToken>()).Returns((IReadOnlyList<WalletId>?)null);

        var act = () => CreateHandler().Handle(new DeleteTransferCommand(Guid.NewGuid()), CancellationToken.None);

        await act.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task Handle_TransactionOfAnotherKind_ThrowsKeyNotFoundExceptionAndDoesNotTouchAnyWallet()
    {
        var income = AccountTestSupport.CreateOperation(WalletId.New(), OperationKind.Income, Money(10m), Today);
        _repository.Found(income);

        var act = () => CreateHandler().Handle(new DeleteTransferCommand(income.Id.Value), CancellationToken.None);

        await act.Should().ThrowAsync<KeyNotFoundException>();
        income.IsDeleted.Should().BeFalse();
        await _walletBalanceGateway.DidNotReceive().ApplyAccountDeltaAsync(Arg.Any<AccountId>(), Arg.Any<Money>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_TransferDatedBeforeToday_SoftDeletesAndReversesBothPostings()
    {
        // ADR-0002, §3: прежнее правило «граница — сегодня» отменено, удаление допустимо с любой датой.
        var transfer = AccountTestSupport.CreateTransfer(WalletId.New(), WalletId.New(), Money(50m), Today.AddDays(-1));
        _repository.Found(transfer);

        await CreateHandler().Handle(new DeleteTransferCommand(transfer.Id.Value), CancellationToken.None);

        transfer.IsDeleted.Should().BeTrue();
        await _walletBalanceGateway.Received(2).ApplyAccountDeltaAsync(Arg.Any<AccountId>(), Arg.Any<Money>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_AlreadyDeleted_ThrowsTransferAlreadyDeletedExceptionAndDoesNotTouchAnyWallet()
    {
        var transfer = AccountTestSupport.CreateTransfer(WalletId.New(), WalletId.New(), Money(50m), Today);
        transfer.SoftDelete();
        _repository.Found(transfer);

        var act = () => CreateHandler().Handle(new DeleteTransferCommand(transfer.Id.Value), CancellationToken.None);

        await act.Should().ThrowAsync<TransferAlreadyDeletedException>();
        await _walletBalanceGateway.DidNotReceive().ApplyAccountDeltaAsync(Arg.Any<AccountId>(), Arg.Any<Money>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_Valid_LocksBothWalletsReversesBothPostingsAndSavesOnce()
    {
        var sourceWallet = WalletId.New();
        var targetWallet = WalletId.New();
        var transfer = AccountTestSupport.CreateTransfer(sourceWallet, targetWallet, Money(50m), Today);
        _repository.Found(transfer);

        await CreateHandler().Handle(new DeleteTransferCommand(transfer.Id.Value), CancellationToken.None);

        await _unitOfWork.Received(1).AcquireWalletLocksAsync(
            Arg.Is<IReadOnlyCollection<WalletId>>(w => w.Count == 2 && w.Contains(sourceWallet) && w.Contains(targetWallet)),
            Arg.Any<CancellationToken>());
        // TransferSource = -50 -> реверс +50; TransferTarget = +50 -> реверс -50.
        await _walletBalanceGateway.Received(1).ApplyAccountDeltaAsync(
            AccountTestSupport.AccountOf(sourceWallet), Arg.Is<Money>(m => m.Amount == 50m), Arg.Any<CancellationToken>());
        await _walletBalanceGateway.Received(1).ApplyAccountDeltaAsync(
            AccountTestSupport.AccountOf(targetWallet), Arg.Is<Money>(m => m.Amount == -50m), Arg.Any<CancellationToken>());
        transfer.IsDeleted.Should().BeTrue();
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }
}
