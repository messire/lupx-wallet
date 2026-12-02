using FluentAssertions;
using LupexWallet.Operations.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.Operations;

/// <summary>
/// DeleteOperationCommandHandler — реверс применённой дельты (обратный знак AppliedDelta)
/// и защита операций — частей перевода (ddd-model.md, §5: "операцию с TransferId нельзя
/// удалить в обход агрегата Transfer").
/// </summary>
public sealed class DeleteOperationCommandHandlerTests
{
    private static readonly CurrencyId Currency = new(Guid.NewGuid());
    private static Money Money(decimal amount) => new(amount, Currency);

    private readonly IOperationRepository _operationRepository = Substitute.For<IOperationRepository>();
    private readonly IOperationsUnitOfWork _unitOfWork = Substitute.For<IOperationsUnitOfWork>();
    private readonly IWalletBalanceGateway _walletBalanceGateway = Substitute.For<IWalletBalanceGateway>();
    private readonly IAccountCorrectionsReconciler _correctionsReconciler = Substitute.For<IAccountCorrectionsReconciler>();

    private DeleteOperationCommandHandler CreateHandler() => new(_operationRepository, _unitOfWork, _walletBalanceGateway, _correctionsReconciler);

    private static Operation Income(decimal amount) => AccountTestSupport.CreateOperation(WalletId.New(), OperationEffectKind.Income, Money(amount), DateOnly.FromDateTime(DateTime.UtcNow), Money(amount));

    [Fact]
    public async Task Handle_UnknownOperation_ThrowsKeyNotFoundException()
    {
        _operationRepository.GetByIdAsync(Arg.Any<OperationId>(), Arg.Any<CancellationToken>()).Returns((Operation?)null);
        var command = new DeleteOperationCommand(Guid.NewGuid());

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task Handle_OperationPartOfTransfer_ThrowsOperationPartOfTransferExceptionAndDoesNotTouchBalance()
    {
        var (_, sourceOperation, _) = AccountTestSupport.CreateTransfer(WalletId.New(), WalletId.New(), Money(10m), DateOnly.FromDateTime(DateTime.UtcNow));
        _operationRepository.Found(sourceOperation);
        var command = new DeleteOperationCommand(sourceOperation.Id.Value);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<OperationPartOfTransferException>();
        await _walletBalanceGateway.DidNotReceive().ApplyAccountDeltaAsync(Arg.Any<AccountId>(), Arg.Any<Money>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_OperationDatedBeforeToday_SoftDeletesAndReversesDelta()
    {
        // ADR-0002, §3: прежнее правило «граница — сегодня» отменено, удаление допустимо с любой датой.
        var yesterday = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1);
        var operation = AccountTestSupport.CreateOperation(WalletId.New(), OperationEffectKind.Income, Money(70m), yesterday, Money(70m));
        _operationRepository.Found(operation);
        var command = new DeleteOperationCommand(operation.Id.Value);

        await CreateHandler().Handle(command, CancellationToken.None);

        operation.IsDeleted.Should().BeTrue();
        await _walletBalanceGateway.Received(1).ApplyAccountDeltaAsync(operation.AccountId, Arg.Is<Money>(m => m.Amount == -70m), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_AlreadyDeleted_ThrowsOperationAlreadyDeletedExceptionAndDoesNotTouchBalance()
    {
        var operation = Income(70m);
        operation.SoftDelete();
        _operationRepository.Found(operation);

        var act = () => CreateHandler().Handle(new DeleteOperationCommand(operation.Id.Value), CancellationToken.None);

        await act.Should().ThrowAsync<OperationAlreadyDeletedException>();
        await _walletBalanceGateway.DidNotReceive().ApplyAccountDeltaAsync(Arg.Any<AccountId>(), Arg.Any<Money>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_NegativeAppliedDelta_ReversesWithPositiveSign()
    {
        // Expense: AppliedDelta = -40, the reversal returns +40 to the wallet.
        var operation = AccountTestSupport.CreateOperation(WalletId.New(), OperationEffectKind.Expense, Money(40m), DateOnly.FromDateTime(DateTime.UtcNow), Money(-40m));
        _operationRepository.Found(operation);

        await CreateHandler().Handle(new DeleteOperationCommand(operation.Id.Value), CancellationToken.None);

        await _walletBalanceGateway.Received(1).ApplyAccountDeltaAsync(operation.AccountId, Arg.Is<Money>(m => m.Amount == 40m), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_StandaloneOperation_ReversesAppliedDeltaAndSoftDeletesOperation()
    {
        var operation = Income(70m);
        _operationRepository.Found(operation);
        var command = new DeleteOperationCommand(operation.Id.Value);

        await CreateHandler().Handle(command, CancellationToken.None);

        await _walletBalanceGateway.Received(1).ApplyAccountDeltaAsync(operation.AccountId, Arg.Is<Money>(m => m.Amount == -70m), Arg.Any<CancellationToken>());
        operation.IsDeleted.Should().BeTrue();
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ExpenseWithSpillParts_ReversesTheOwnDeltaAndEveryPart()
    {
        var usd = new CurrencyId(Guid.NewGuid());
        var usdAccount = AccountId.New();
        var walletId = WalletId.New();
        var operation = Operation.Create(
            OperationId.New(), walletId, AccountTestSupport.AccountOf(walletId), OperationTypeId.New(), OperationEffectKind.Expense,
            Money(150m), DateOnly.FromDateTime(DateTime.UtcNow), null, Money(-100m),
            [new SpillPartSpec(usdAccount, usd, 55m, 50m, 1.1m, false)]);
        _operationRepository.Found(operation);

        await CreateHandler().Handle(new DeleteOperationCommand(operation.Id.Value), CancellationToken.None);

        operation.IsDeleted.Should().BeTrue();
        operation.SpillParts.Should().ContainSingle("the parts stay with the deleted operation for its restore");
        await _walletBalanceGateway.Received(1).ApplyAccountDeltaAsync(operation.AccountId, Money(100m), Arg.Any<CancellationToken>());
        await _walletBalanceGateway.Received(1).ApplyAccountDeltaAsync(usdAccount, new Money(55m, usd), Arg.Any<CancellationToken>());
    }
}
