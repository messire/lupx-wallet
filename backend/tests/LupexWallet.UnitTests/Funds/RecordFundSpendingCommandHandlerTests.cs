using FluentAssertions;
using LupexWallet.Debts.Application;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using LupexWallet.UnitTests.Debts;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>
/// POST /funds/{id}/spendings (ADR-0010 §4, B9, B13; the former debt repayment command): validation before the expense
/// is created, counting of linked operations from facts (a soft-deleted one does not count), atomic linking and the
/// release of the fund's reserve on the paying wallet.
/// </summary>
public sealed class RecordFundSpendingCommandHandlerTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private readonly IFundRepository _funds = Substitute.For<IFundRepository>();
    private readonly IFundsUnitOfWork _unitOfWork = Substitute.For<IFundsUnitOfWork>();
    private readonly IOperationFactsLookup _facts = Substitute.For<IOperationFactsLookup>();
    private readonly IOperationTypeLookup _types = Substitute.For<IOperationTypeLookup>();
    private readonly IWalletBalanceGateway _wallets = Substitute.For<IWalletBalanceGateway>();
    private readonly IWalletTotalsSource _walletTotals = Substitute.For<IWalletTotalsSource>();
    private readonly IOperationRecorder _recorder = Substitute.For<IOperationRecorder>();
    private readonly ICurrencyLookup _currencies = Substitute.For<ICurrencyLookup>();
    private IExchangeRateLookup _rates = FundsTestDoubles.NoRates();
    private readonly List<AccountBalanceInfo> _accounts = [];

    /// <summary>Spill parts the recorder reports for the next operation.</summary>
    private IReadOnlyList<PostingFact> _nextSpills = [];

    private readonly WalletId _walletId = WalletId.New();
    private readonly OperationTypeId _expenseType = OperationTypeId.New();
    private readonly Fund _fund = Fund.Create(FundId.New(), "Долг", 100m, Usd, "Иван", null, null);
    private readonly Dictionary<OperationId, OperationFact> _knownFacts = [];

    public RecordFundSpendingCommandHandlerTests()
    {
        _funds.GetByIdAsync(_fund.Id, Arg.Any<CancellationToken>()).Returns(_fund);
        _funds.ReturnsReserved();
        _walletTotals.GetAllWithAccountsAsync(Arg.Any<CancellationToken>()).Returns([]);
        _types.GetAsync(_expenseType, Arg.Any<CancellationToken>())
            .Returns(new OperationTypeLookupResult(_expenseType, "Погашение", OperationKind.Expense, true));
        GivenAccount(_walletId.Account(), Usd);
        _wallets.GetAccountsAsync(_walletId, Arg.Any<CancellationToken>()).Returns(_ => (IReadOnlyList<AccountBalanceInfo>)_accounts.ToList());
        _facts.GetByIdsAsync(Arg.Any<IReadOnlyCollection<OperationId>>(), Arg.Any<CancellationToken>()).Returns(ci =>
            ci.Arg<IReadOnlyCollection<OperationId>>().Select(id => _knownFacts.GetValueOrDefault(id)).OfType<OperationFact>().ToList());
        _recorder.RecordAsync(Arg.Any<OperationRecordRequest>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                var request = ci.Arg<OperationRecordRequest>();
                var currency = request.CurrencyId;
                var account = _accounts.FirstOrDefault(a => a.CurrencyId == currency)?.Id ?? AccountId.New();
                var id = OperationId.New();
                var spills = _nextSpills.ToArray();
                _knownFacts[id] = TransactionFacts.Expense(id, _walletId, account, currency, request.Amount, request.OperationDate, false, spills);
                return TransactionFacts.Recorded(id, _walletId, account, currency, request.Amount, request.OperationDate, spills);
            });
    }

    private void GivenAccount(AccountId id, CurrencyId currency) =>
        _accounts.Add(FundsTestDoubles.AccountInfo(id, _walletId, currency, 1000m) with { AccountingStartDate = Today.AddYears(-1) });

    private OperationFact Fact(OperationId id, decimal amount, bool deleted) =>
        TransactionFacts.Expense(id, _walletId, AccountId.OfMigratedWallet(_walletId), Usd, amount, Today, deleted);

    private RecordFundSpendingCommandHandler Handler()
    {
        var reader = new PaymentFactsReader(_facts, TestBusinessDate.Utc);
        return new RecordFundSpendingCommandHandler(
            new FundSpendingWorkflow(
                _funds,
                _unitOfWork,
                reader,
                new FundSpendingRecorder(_types, _currencies, _wallets, _recorder, TestBusinessDate.Utc),
                new CurrentRateConverter(_rates, TestBusinessDate.Utc),
                FundsTestDoubles.ReleaseService(_funds, _unitOfWork, _rates, _currencies, _wallets)),
            new FundViewBuilder(FundsTestDoubles.Coverage(_funds, _walletTotals, _rates), _walletTotals, reader, _rates, TestBusinessDate.Utc));
    }

    private RecordFundSpendingCommand Command(decimal amount, DateOnly? date = null, OperationTypeId? type = null) =>
        new(_fund.Id.Value, _walletId.Value, (type ?? _expenseType).Value, amount, date ?? Today);

    [Fact]
    public async Task Partial_RecordsExpenseLinksAndSaves()
    {
        var dto = await Handler().Handle(Command(40m), CancellationToken.None);

        await _recorder.Received(1).RecordAsync(
            new OperationRecordRequest(_walletId, _expenseType, Usd, 40m, Today, null), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).AcquireWalletLockAsync(_walletId, Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        dto.SpentAmount.Should().Be(40m);
        dto.RemainingAmount.Should().Be(60m);
        dto.IsReached.Should().BeFalse();
        dto.HasSpendings.Should().BeTrue();
        dto.Spendings.Should().ContainSingle(s => s.IsCounted && s.Amount == 40m && s.WalletId == _walletId.Value);
    }

    [Fact]
    public async Task WalletWithReserve_ReleasesTheReserveUpToTheAllocation_AndRemembersIt()
    {
        _fund.Reserve(_walletId, Usd, 30m);

        var dto = await Handler().Handle(Command(50m), CancellationToken.None);

        var operationId = new OperationId(dto.Spendings.Single().OperationId);
        _fund.AllocatedOn(_walletId).Should().Be(0m);
        _fund.ReleasedBy(operationId, _walletId).Should().Be(30m, "soft delete of the expense gives back what it released");
        dto.ReservedAmount.Should().Be(0m);
        dto.Progress.Should().Be(0.5m, "(spent 50 + reserved 0) / 100");
        dto.ToReserveAmount.Should().Be(50m);
    }

    [Fact]
    public async Task WalletWithoutReserve_IsAllowed_AndReleasesNothing()
    {
        var dto = await Handler().Handle(Command(10m), CancellationToken.None);

        _fund.LinkedReleases.Should().BeEmpty();
        dto.SpentAmount.Should().Be(10m);
    }

    [Fact]
    public async Task FullSpending_MakesFundReached_ButKeepsItActive()
    {
        var dto = await Handler().Handle(Command(100m), CancellationToken.None);

        dto.IsReached.Should().BeTrue();
        dto.RemainingAmount.Should().Be(0m);
        dto.Progress.Should().Be(1m);
        dto.Status.Should().Be(FundStatus.Active, "open question 2, variant A: the owner closes a reached fund manually");
    }

    [Fact]
    public async Task SoftDeletedEarlierSpending_DoesNotCount()
    {
        var deletedOperation = OperationId.New();
        _fund.RecordSpending(deletedOperation, _walletId, new Money(100m, Usd), Today, countedSpent: 0m);
        _knownFacts[deletedOperation] = Fact(deletedOperation, 100m, deleted: true);

        var dto = await Handler().Handle(Command(100m), CancellationToken.None);

        dto.IsReached.Should().BeTrue();
        dto.Spendings.Should().HaveCount(2);
        dto.Spendings.Single(s => s.OperationId == deletedOperation.Value).IsCounted.Should().BeFalse();
    }

    [Fact]
    public async Task AmountAboveRemaining_ThrowsBeforeRecordingTheExpense()
    {
        var act = () => Handler().Handle(Command(100.01m), CancellationToken.None);

        await act.Should().ThrowAsync<FundSpendingExceedsRemainingException>();
        await _recorder.DidNotReceiveWithAnyArgs().RecordAsync(default!, default);
    }

    [Fact]
    public async Task ClosedFund_ThrowsBeforeRecordingTheExpense()
    {
        _fund.Close();
        var act = () => Handler().Handle(Command(10m), CancellationToken.None);

        await act.Should().ThrowAsync<FundClosedException>();
        await _recorder.DidNotReceiveWithAnyArgs().RecordAsync(default!, default);
    }

    // ---- Stage 2: another currency, manual rate, parts (ADR-0012 М8, М7; К1) ----

    private RecordFundSpendingCommand EurCommand(decimal amount, decimal? manualRate = null) =>
        Command(amount) with { CurrencyId = Eur.Value, ManualRate = manualRate };

    [Fact]
    public async Task OtherCurrency_ConvertedAtTheCurrentRate_CountsTowardsTheFund()
    {
        var eurAccount = AccountId.New();
        GivenAccount(eurAccount, Eur);
        _rates = FundsTestDoubles.Rates((Eur, Usd, 1.1m));

        var dto = await Handler().Handle(EurCommand(50m), CancellationToken.None);

        await _recorder.Received(1).RecordAsync(
            new OperationRecordRequest(_walletId, _expenseType, Eur, 50m, Today, null), Arg.Any<CancellationToken>());
        dto.SpentAmount.Should().Be(55m);
        var spending = dto.Spendings.Single();
        spending.CurrencyId.Should().Be(Eur.Value);
        spending.Amount.Should().Be(50m);
        spending.AccountId.Should().Be(eurAccount.Value);
        spending.ConvertedAmount.Should().Be(55m);
        spending.ManualRate.Should().BeNull();
        dto.RatesAsOfDate.Should().Be(FundsTestDoubles.RatesDate);
    }

    [Fact]
    public async Task OtherCurrency_ManualRate_IsKeptAndUsed_InsteadOfTheCurrentRate()
    {
        GivenAccount(AccountId.New(), Eur);
        _rates = FundsTestDoubles.Rates((Eur, Usd, 1.1m));

        var dto = await Handler().Handle(EurCommand(50m, manualRate: 1.2m), CancellationToken.None);

        dto.SpentAmount.Should().Be(60m);
        dto.Spendings.Single().ManualRate.Should().Be(1.2m);
        _fund.Spendings.Single().ManualRate.Should().Be(1.2m);
        _fund.Spendings.Single().ManualRateCurrencyId.Should().Be(Eur, "the rate is kept with the currency it is given for");
    }

    [Fact]
    public async Task ManualRate_StopsApplying_OnceTheOperationIsEditedIntoAnotherCurrency()
    {
        // ADR-0012 М8 (issue #46, Р5): the manual rate belongs to the currency it was given for; after the operation moved
        // to another currency the current rate applies (here the fund currency: as is).
        GivenAccount(AccountId.New(), Eur);
        var dto = await Handler().Handle(EurCommand(50m, manualRate: 1.2m), CancellationToken.None);
        var operationId = new OperationId(dto.Spendings.Single().OperationId);
        var fact = _knownFacts[operationId];
        _knownFacts[operationId] = fact with { Amount = 40m, CurrencyId = Usd };

        var view = await new FundViewBuilder(FundsTestDoubles.Coverage(_funds, _walletTotals, _rates), _walletTotals, new PaymentFactsReader(_facts, TestBusinessDate.Utc), _rates, TestBusinessDate.Utc).BuildAsync(_fund, CancellationToken.None);

        view.SpentAmount.Should().Be(40m);
        view.Spendings.Single().Amount.Should().Be(40m, "the amount is read from the transaction, not copied at linking");
        view.Spendings.Single().CurrencyId.Should().Be(Usd.Value);
    }

    [Fact]
    public async Task SpendingWhoseOperationBecameADeltaAdjustment_DoesNotCount()
    {
        // ADR-0014 §4 (issue #46, §1): the kind decides — a negative delta adjustment is not an expense.
        var dto = await Handler().Handle(Command(30m), CancellationToken.None);
        var operationId = new OperationId(dto.Spendings.Single().OperationId);
        _knownFacts[operationId] = _knownFacts[operationId] with { Kind = OperationKind.DeltaAdjustment, Amount = -30m };

        var view = await new FundViewBuilder(FundsTestDoubles.Coverage(_funds, _walletTotals, _rates), _walletTotals, new PaymentFactsReader(_facts, TestBusinessDate.Utc), _rates, TestBusinessDate.Utc).BuildAsync(_fund, CancellationToken.None);

        view.SpentAmount.Should().Be(0m);
        view.Spendings.Single().IsCounted.Should().BeFalse();
    }

    [Fact]
    public async Task OtherCurrency_WithoutAnAccountOfThatCurrency_RequiresAnActiveCurrency()
    {
        // К1: the account is created by Operations; only in an active currency.
        var act = () => Handler().Handle(EurCommand(10m, manualRate: 1m), CancellationToken.None);
        await act.Should().ThrowAsync<FundCurrencyNotFoundException>();

        _currencies.GetAsync(Eur, Arg.Any<CancellationToken>()).Returns(new CurrencyLookupResult(Eur, "EUR"));
        var dto = await Handler().Handle(EurCommand(10m, manualRate: 1m), CancellationToken.None);
        dto.SpentAmount.Should().Be(10m);
    }

    [Fact]
    public async Task OtherCurrency_NoRateAndNoManualRate_ThrowsRateRequired()
    {
        GivenAccount(AccountId.New(), Eur);

        var act = () => Handler().Handle(EurCommand(10m), CancellationToken.None);

        await act.Should().ThrowAsync<FundRateRequiredException>();
        await _recorder.DidNotReceiveWithAnyArgs().RecordAsync(default!, default);
    }

    [Fact]
    public async Task OtherCurrency_RemainingCheckIsOnTheConvertedAmount()
    {
        GivenAccount(AccountId.New(), Eur);
        _rates = FundsTestDoubles.Rates((Eur, Usd, 2m));

        var act = () => Handler().Handle(EurCommand(50.01m), CancellationToken.None);

        await act.Should().ThrowAsync<FundSpendingExceedsRemainingException>();
        (await Handler().Handle(EurCommand(50m), CancellationToken.None)).IsReached.Should().BeTrue();
    }

    [Fact]
    public async Task NonPositiveManualRate_Throws()
    {
        var act = () => Handler().Handle(EurCommand(10m, manualRate: 0m), CancellationToken.None);
        await act.Should().ThrowAsync<FundManualRateMustBePositiveException>();
    }

    [Fact]
    public async Task SpendingWithSpill_ReleasesTheReserveOnEveryAccountItTouched()
    {
        // B9: 100 USD — 60 from account C (USD) + 40 covered by the EUR account (36 EUR).
        var eurAccount = AccountId.New();
        GivenAccount(eurAccount, Eur);
        _fund.Reserve(_walletId, Usd, 50m);
        _fund.Reserve(_walletId, eurAccount, Eur, 30m);
        _nextSpills = [TransactionFacts.Spill(eurAccount, _walletId, Eur, 36m, 40m)];
        IReadOnlyList<OperationPartInput> explicitParts = [new OperationPartInput(eurAccount, 36m, 40m)];
        _rates = FundsTestDoubles.Rates((Eur, Usd, 1.1m));

        var dto = await Handler().Handle(Command(100m) with { Parts = explicitParts }, CancellationToken.None);

        await _recorder.Received(1).RecordAsync(
            Arg.Is<OperationRecordRequest>(r => r.Parts == explicitParts), Arg.Any<CancellationToken>());
        var operationId = new OperationId(dto.Spendings.Single().OperationId);
        _fund.AllocatedOn(_walletId).Should().Be(0m, "60 taken from account C, the reserve was 50");
        _fund.AllocatedOn(eurAccount).Should().Be(0m, "36 EUR taken from the EUR account, the reserve was 30");
        _fund.ReleasedBy(operationId, _walletId).Should().Be(50m);
        _fund.LinkedReleases.Where(r => r.OperationId == operationId && r.AccountId == eurAccount).Sum(r => r.Amount).Should().Be(30m);
        dto.SpentAmount.Should().Be(100m);
    }

    [Fact]
    public async Task ManualRate_ReleasesAGeneralPositionInTheFundCurrency_I6()
    {
        // Contract I6 (unit level): a spending of 40 EUR with the manual rate EUR→USD 1.25 releases 50 USD of a general position
        // by the manual rate (kind Manual), not by a looked-up one.
        var eurAccount = AccountId.New();
        GivenAccount(eurAccount, Eur);
        var general = _fund.Reserve(_walletId, null, Usd, 80m);
        _rates = FundsTestDoubles.Rates((Eur, Usd, 1.1m));

        var dto = await Handler().Handle(EurCommand(40m, manualRate: 1.25m), CancellationToken.None);

        var line = _fund.LinkedReleases.Should().ContainSingle().Subject;
        (line.AllocationId, line.SourceAccountId, line.SourceAmount, line.Amount, line.Rate, line.RateKind).Should()
            .Be((general.Id, eurAccount, 40m, 50m, (decimal?)1.25m, ReleaseRateKind.Manual));
        general.Amount.Should().Be(30m);
        dto.Spendings.Should().ContainSingle();
    }

    [Fact]
    public async Task MissingRate_RefusesTheWholeSpendingBeforeSaving_I5()
    {
        // Contract I5 (unit level): a general GBP position, no rate USD→GBP on the date — 409 with the pair and the amount; the
        // caller's transaction rolls back the recorded operation (nothing is saved here).
        var gbp = new CurrencyId(Guid.NewGuid());
        _fund.Reserve(_walletId, null, gbp, 50m);
        _currencies.GetAllAsync(Arg.Any<CancellationToken>()).Returns([new CurrencyLookupResult(Usd, "USD"), new CurrencyLookupResult(gbp, "GBP")]);

        var act = () => Handler().Handle(Command(10m), CancellationToken.None);

        (await act.Should().ThrowAsync<FundReleaseRateMissingException>()).Which.Pairs.Should().Equal(("USD", "GBP", 10m));
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task NonExpenseOperationType_Throws()
    {
        var incomeType = OperationTypeId.New();
        _types.GetAsync(incomeType, Arg.Any<CancellationToken>())
            .Returns(new OperationTypeLookupResult(incomeType, "Зарплата", OperationKind.Income, true));

        var act = () => Handler().Handle(Command(10m, type: incomeType), CancellationToken.None);
        await act.Should().ThrowAsync<FundSpendingOperationTypeNotExpenseException>();
    }

    [Fact]
    public async Task InactiveOrUnknownOperationType_Throws()
    {
        var inactive = OperationTypeId.New();
        _types.GetAsync(inactive, Arg.Any<CancellationToken>())
            .Returns(new OperationTypeLookupResult(inactive, "Старый", OperationKind.Expense, false));

        await Handler().Invoking(h => h.Handle(Command(10m, type: inactive), CancellationToken.None))
            .Should().ThrowAsync<FundSpendingOperationTypeInactiveException>();
        await Handler().Invoking(h => h.Handle(Command(10m, type: OperationTypeId.New()), CancellationToken.None))
            .Should().ThrowAsync<FundSpendingOperationTypeNotFoundException>();
    }

    [Fact]
    public async Task FutureDate_Throws()
    {
        var act = () => Handler().Handle(Command(10m, date: Today.AddDays(1)), CancellationToken.None);
        await act.Should().ThrowAsync<FundSpendingDateOutOfRangeException>();
    }

    [Fact]
    public async Task UnknownFund_ThrowsNotFound()
    {
        var act = () => Handler().Handle(Command(10m) with { FundId = Guid.NewGuid() }, CancellationToken.None);
        await act.Should().ThrowAsync<FundNotFoundException>();
    }
}
