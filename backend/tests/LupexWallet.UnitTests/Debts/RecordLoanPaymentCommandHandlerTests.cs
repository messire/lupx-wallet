using FluentAssertions;
using LupexWallet.Debts.Application;
using LupexWallet.Debts.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.Debts;

/// <summary>
/// POST /loans/{id}/payments, stage 2 (ADR-0012 М17, К9 = A, К1): the expense is recorded in the loan currency on the
/// wallet's account of that currency (created by Operations when missing), with the explicit spill parts; the event
/// carries what the payment took from each account (the fund reserves are released per account, B9).
/// </summary>
public sealed class RecordLoanPaymentCommandHandlerTests
{
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private readonly ILoanRepository _loans = Substitute.For<ILoanRepository>();
    private readonly IOperationFactsLookup _facts = Substitute.For<IOperationFactsLookup>();
    private readonly IOperationTypeLookup _types = Substitute.For<IOperationTypeLookup>();
    private readonly IWalletBalanceGateway _wallets = Substitute.For<IWalletBalanceGateway>();
    private readonly IOperationRecorder _recorder = Substitute.For<IOperationRecorder>();
    private readonly WalletId _walletId = WalletId.New();
    private readonly OperationTypeId _expenseType = OperationTypeId.New();
    private readonly Loan _loan = LoanFixtures.New(Eur, 1000m, new DateOnly(2026, 1, 1), 1, "Автокредит");

    public RecordLoanPaymentCommandHandlerTests()
    {
        _loans.GetForUpdateAsync(_loan.Id, Arg.Any<CancellationToken>()).Returns(_loan);
        _types.GetAsync(_expenseType, Arg.Any<CancellationToken>())
            .Returns(new OperationTypeLookupResult(_expenseType, "Кредит", OperationKind.Expense, true));
        _facts.GetByIdsAsync(Arg.Any<IReadOnlyCollection<OperationId>>(), Arg.Any<CancellationToken>()).Returns([]);
    }

    private void GivenUsdOnlyWallet() =>
        _wallets.GetAccountsAsync(_walletId, Arg.Any<CancellationToken>()).Returns(
        [
            new AccountBalanceInfo(
                AccountId.OfMigratedWallet(_walletId), _walletId, Usd, new Money(0m, Usd), new Money(500m, Usd), Today.AddYears(-1), false, false),
        ]);

    private RecordLoanPaymentCommandHandler Handler()
    {
        var reader = new PaymentFactsReader(_facts, TestBusinessDate.Utc);
        return new RecordLoanPaymentCommandHandler(
            _loans, Substitute.For<IDebtsUnitOfWork>(), reader, new ExpensePaymentRecorder(_types, _wallets, _recorder, TestBusinessDate.Utc));
    }

    [Fact]
    public async Task WalletWithoutAnAccountOfTheLoanCurrency_RecordsInTheLoanCurrency_WithParts_AndReportsTheShares()
    {
        GivenUsdOnlyWallet();
        var usdAccount = AccountId.OfMigratedWallet(_walletId);
        var eurAccount = AccountId.New();
        IReadOnlyList<OperationPartInput> parts = [new OperationPartInput(usdAccount, 110m, 100m)];
        var operationId = OperationId.New();
        _recorder.RecordAsync(Arg.Any<OperationRecordRequest>(), Arg.Any<CancellationToken>()).Returns(TransactionFacts.Recorded(
            operationId, _walletId, eurAccount, Eur, 100m, Today, TransactionFacts.Spill(usdAccount, _walletId, Usd, 110m, 100m)));

        await Handler().Handle(
            new RecordLoanPaymentCommand(_loan.Id.Value, _walletId.Value, _expenseType.Value, 100m, Today) { Parts = parts },
            CancellationToken.None);

        await _recorder.Received(1).RecordAsync(
            new OperationRecordRequest(_walletId, _expenseType, Eur, 100m, Today, parts), Arg.Any<CancellationToken>());
        var recorded = _loan.DomainEvents.OfType<LoanPaymentRecorded>().Single();
        recorded.Amount.Should().Be(new Money(100m, Eur));
        recorded.AccountShares.Should().ContainSingle().Which.Should().Be(new LoanPaymentAccountShare(usdAccount, 110m),
            "the EUR account was created empty, the whole payment came from the USD account");
        _loan.Payments.Should().ContainSingle().Which.OperationId.Should().Be(operationId, "the payment keeps only the operation (issue #46, Р5)");
    }

    [Fact]
    public async Task UnknownWallet_Throws_WithoutRecording()
    {
        _wallets.GetAccountsAsync(_walletId, Arg.Any<CancellationToken>()).Returns([]);

        var act = () => Handler().Handle(
            new RecordLoanPaymentCommand(_loan.Id.Value, _walletId.Value, _expenseType.Value, 10m, Today), CancellationToken.None);

        await act.Should().ThrowAsync<PaymentWalletNotFoundException>();
        await _recorder.DidNotReceiveWithAnyArgs().RecordAsync(default!, default);
    }

    /// <summary>
    /// ADR-0026: the remaining amount follows the edited schedule — after «change the payment amount» (1000 → 500 + 200) a
    /// payment above the new remaining 700 is rejected without recording an operation.
    /// </summary>
    [Fact]
    public async Task AfterAmountChange_PaymentIsLimitedByTheNewScheduleTotal()
    {
        GivenUsdOnlyWallet();
        var loan = LoanFixtures.New(Eur, 500m, Today.AddMonths(1), 2);
        loan.ChangeScheduleAmount(1, 200m, LoanScheduleAmountScope.Single, 0m, Today, acceptLegacyReconciliation: false);
        _loans.GetForUpdateAsync(loan.Id, Arg.Any<CancellationToken>()).Returns(loan);

        var act = () => Handler().Handle(
            new RecordLoanPaymentCommand(loan.Id.Value, _walletId.Value, _expenseType.Value, 701m, Today), CancellationToken.None);

        await act.Should().ThrowAsync<PaymentExceedsRemainingException>();
        await _recorder.DidNotReceiveWithAnyArgs().RecordAsync(default!, default);
        loan.AmountToRepay.Amount.Should().Be(700m);
    }
}
