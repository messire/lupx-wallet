using FluentAssertions;
using LupexWallet.Operations.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using NSubstitute;
using Xunit;
using static LupexWallet.UnitTests.Operations.AccountTestSupport;

namespace LupexWallet.UnitTests.Operations;

/// <summary>
/// AccountCorrectionsReconciler (ADR-0003, §6; ADR-0013 §5 — per account): merges the persisted journal with the unsaved
/// operations of the running command. The journal fake is a real in-memory store that honours the
/// excluded ids, so double counting of an edited operation makes these tests fail.
/// All scenarios use the example of the ADR: +500 on the 1st, -200 and a stated balance of 350 on the 10th.
/// </summary>
public sealed class AccountCorrectionsReconcilerTests
{
    private static readonly DateOnly Sep1 = new(2026, 9, 1);
    private static readonly DateOnly Sep10 = new(2026, 9, 10);
    private static readonly DateOnly Sep20 = new(2026, 9, 20);

    private readonly OperationJournalFake _journal = new();
    private readonly WalletId _walletId = WalletId.New();

    private AccountCorrectionsReconciler CreateReconciler() => new(_journal.Repository, _journal.Gateway);

    private static Money Money(decimal amount) => new(amount, OperationJournalFake.Currency);

    private Operation NewIncome(decimal amount, DateOnly date, WalletId? walletId = null) =>
        CreateOperation(walletId ?? _walletId, OperationEffectKind.Income, Money(amount), date, Money(amount));

    private static void Edit(Operation operation, decimal newAmount, DateOnly date) => operation.Update(
        operation.WalletId, operation.AccountId, operation.OperationTypeId!.Value, OperationEffectKind.Income, Money(newAmount), date,
        adjustmentMode: null, appliedDelta: Money(newAmount), spillParts: null);

    /// <summary>Persisted +500 (1st) and -200 (10th), and a persisted correction of the 10th with the given stale amount.</summary>
    private (Operation Income, Operation Expense, Operation Correction) ArrangeAdrJournal(decimal staleCorrectionAmount)
    {
        _journal.ArrangeWallet(_walletId);
        var income = _journal.PersistedOperation(_walletId, Sep1, 500m);
        var expense = _journal.PersistedOperation(_walletId, Sep10, -200m);
        var correction = _journal.PersistedCorrection(_walletId, Sep10, 350m, staleCorrectionAmount);
        return (income, expense, correction);
    }

    // ---- Fast path ----

    [Fact]
    public async Task AccountWithoutCorrections_ReturnsZeroWithoutReadingTheJournalOrTheAccount()
    {
        _journal.ArrangeWallet(_walletId);
        _journal.PersistedOperation(_walletId, Sep1, 500m);
        var pending = NewIncome(10m, Sep10);

        var change = await CreateReconciler().ReconcileAsync(AccountOf(_walletId), [pending], CancellationToken.None);

        change.Should().Be(0m);
        _journal.LedgerReads.Should().BeEmpty("without corrections the ledger is not read");
        await _journal.Repository.DidNotReceive().GetCorrectionsAsync(Arg.Any<AccountId>(), Arg.Any<CancellationToken>());
        await _journal.Gateway.DidNotReceive().GetAccountAsync(Arg.Any<AccountId>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UnknownAccountWithCorrections_ThrowsAccountReferenceNotFoundException()
    {
        _journal.PersistedCorrection(_walletId, Sep10, 350m, 0m);
        _journal.Gateway.GetAccountAsync(AccountOf(_walletId), Arg.Any<CancellationToken>())
            .Returns((LupexWallet.Wallets.Application.AccountBalanceInfo?)null);

        var act = () => CreateReconciler().ReconcileAsync(AccountOf(_walletId), [], CancellationToken.None);

        await act.Should().ThrowAsync<AccountReferenceNotFoundException>();
    }

    // ---- Merge of unsaved operations: no double counting ----

    [Fact]
    public async Task AddedOperation_IsTakenFromMemory()
    {
        var (_, _, correction) = ArrangeAdrJournal(staleCorrectionAmount: 50m);
        var added = NewIncome(100m, Sep1); // new, not saved: the journal does not know it

        var change = await CreateReconciler().ReconcileAsync(AccountOf(_walletId), [added], CancellationToken.None);

        // 500 + 100 - 200 = 400 by the operations; 350 stated.
        correction.Amount.Amount.Should().Be(-50m);
        change.Should().Be(-100m, "the correction moved from +50 to -50");
        _journal.LedgerReads.Single().Should().Contain(added.Id);
    }

    [Fact]
    public async Task EditedOperation_IsCountedOnceWithItsNewValue()
    {
        var (income, _, correction) = ArrangeAdrJournal(staleCorrectionAmount: 50m);
        Edit(income, 600m, Sep1); // in memory 600, the "database" still holds 500

        var change = await CreateReconciler().ReconcileAsync(AccountOf(_walletId), [income], CancellationToken.None);

        // 600 - 200 = 400 by the operations (not 500 + 600 - 200); 350 stated.
        correction.Amount.Amount.Should().Be(-50m);
        change.Should().Be(-100m);
    }

    [Fact]
    public async Task EditedOperationMovedBehindTheStatedDate_NoLongerAffectsIt()
    {
        var (income, _, correction) = ArrangeAdrJournal(staleCorrectionAmount: 50m);
        Edit(income, 500m, Sep20); // after the 10th now

        await CreateReconciler().ReconcileAsync(AccountOf(_walletId), [income], CancellationToken.None);

        // Only -200 up to the 10th: 350 - (-200) = 550.
        correction.Amount.Amount.Should().Be(550m);
    }

    [Fact]
    public async Task DeletedOperation_IsRemovedFromTheLedger()
    {
        var (income, _, correction) = ArrangeAdrJournal(staleCorrectionAmount: 50m);
        income.SoftDelete(); // in memory deleted, the "database" row is still active

        var change = await CreateReconciler().ReconcileAsync(AccountOf(_walletId), [income], CancellationToken.None);

        // Only -200 remains: 350 - (-200) = 550.
        correction.Amount.Amount.Should().Be(550m);
        change.Should().Be(500m);
    }

    [Fact]
    public async Task RestoredOperation_ReturnsToTheLedger()
    {
        _journal.ArrangeWallet(_walletId);
        var income = _journal.PersistedOperation(_walletId, Sep1, 500m);
        income.SoftDelete();
        _journal.Persist(income); // the persisted state is "deleted": the ledger read skips it
        var expense = _journal.PersistedOperation(_walletId, Sep10, -200m);
        var correction = _journal.PersistedCorrection(_walletId, Sep10, 350m, 550m);
        income.Restore();

        var change = await CreateReconciler().ReconcileAsync(AccountOf(_walletId), [income], CancellationToken.None);

        correction.Amount.Amount.Should().Be(50m);
        change.Should().Be(-500m);
        _ = expense;
    }

    [Fact]
    public async Task OperationMovedToAnotherAccount_LeavesItsLedgerAndEntersTheOther()
    {
        var otherWalletId = WalletId.New();
        var (income, _, correction) = ArrangeAdrJournal(staleCorrectionAmount: 50m);
        _journal.ArrangeWallet(otherWalletId);
        var otherCorrection = _journal.PersistedCorrection(otherWalletId, Sep10, 100m, 100m);
        income.Update(
            otherWalletId, AccountOf(otherWalletId), income.OperationTypeId!.Value, OperationEffectKind.Income, Money(500m), Sep1, null,
            Money(500m), null);

        var oldChange = await CreateReconciler().ReconcileAsync(AccountOf(_walletId), [income], CancellationToken.None);
        var newChange = await CreateReconciler().ReconcileAsync(AccountOf(otherWalletId), [income], CancellationToken.None);

        // Old wallet: only -200 is left, 350 - (-200) = 550.
        correction.Amount.Amount.Should().Be(550m);
        oldChange.Should().Be(500m);
        // New wallet: +500 up to the 10th, 100 stated -> -400.
        otherCorrection.Amount.Amount.Should().Be(-400m);
        newChange.Should().Be(-500m);
    }

    [Fact]
    public async Task OperationOfAnotherAccount_IsNotAddedToTheLedgerOfThisAccount()
    {
        var (_, _, correction) = ArrangeAdrJournal(staleCorrectionAmount: 50m);
        var foreign = NewIncome(1_000m, Sep1, walletId: WalletId.New());

        var change = await CreateReconciler().ReconcileAsync(AccountOf(_walletId), [foreign], CancellationToken.None);

        correction.Amount.Amount.Should().Be(50m);
        change.Should().Be(0m);
    }

    // ---- The ledger is read only up to the last stated date ----

    [Fact]
    public async Task LedgerRead_IsBoundedByTheLastStatedBalanceDate()
    {
        var (_, _, correction) = ArrangeAdrJournal(staleCorrectionAmount: 50m);
        _journal.PersistedOperation(_walletId, Sep20, 9_999m); // after the only stated date: cannot affect it

        await CreateReconciler().ReconcileAsync(AccountOf(_walletId), [], CancellationToken.None);

        _journal.LedgerBounds.Should().Equal(Sep10);
        correction.Amount.Amount.Should().Be(50m, "operations after the stated date do not change the correction");
    }

    [Fact]
    public async Task LedgerRead_BoundIsTheLatestOfSeveralStatedDatesIncludingAPendingOne()
    {
        _journal.ArrangeWallet(_walletId);
        _journal.PersistedOperation(_walletId, Sep1, 500m);
        _journal.PersistedOperation(_walletId, Sep20, 400m);
        _journal.PersistedCorrection(_walletId, Sep10, 350m, 0m);
        var pending = CreateCorrection(_walletId, OperationJournalFake.Currency, Sep20, 800m);

        await CreateReconciler().ReconcileAsync(AccountOf(_walletId), [pending], CancellationToken.None);

        _journal.LedgerBounds.Should().Equal(Sep20);
        pending.Amount.Amount.Should().Be(50m, "800 - (500 + 400 - 150 of the correction of the 10th)");
    }

    // ---- Corrections from memory ----

    [Fact]
    public async Task NewCorrectionFromMemory_IsRecalculatedEvenThoughTheAccountHadNone()
    {
        _journal.ArrangeWallet(_walletId);
        _journal.PersistedOperation(_walletId, Sep1, 500m);
        _journal.PersistedOperation(_walletId, Sep10, -200m);
        var created = CreateCorrection(_walletId, OperationJournalFake.Currency, Sep10, 350m);

        var change = await CreateReconciler().ReconcileAsync(AccountOf(_walletId), [created], CancellationToken.None);

        created.Amount.Amount.Should().Be(50m);
        change.Should().Be(50m, "the new correction starts at zero");
    }

    [Fact]
    public async Task CorrectionPassedAsPendingAndKnownToTheRepository_IsNotDuplicated()
    {
        var (_, _, correction) = ArrangeAdrJournal(staleCorrectionAmount: 0m);

        var change = await CreateReconciler().ReconcileAsync(AccountOf(_walletId), [correction], CancellationToken.None);

        correction.Amount.Amount.Should().Be(50m);
        change.Should().Be(50m, "counted once, not twice");
    }

    [Fact]
    public async Task ReplacedStatedBalance_IsRecalculatedWithTheNewValue()
    {
        var (_, _, correction) = ArrangeAdrJournal(staleCorrectionAmount: 50m);
        correction.ReplaceStatedBalance(Money(400m));

        var change = await CreateReconciler().ReconcileAsync(AccountOf(_walletId), [correction], CancellationToken.None);

        correction.Amount.Amount.Should().Be(100m);
        change.Should().Be(50m);
    }

    // ---- Total ----

    [Fact]
    public async Task SeveralCorrections_ReturnTheSumOfTheirChangesAndEachIsRecalculatedAfterThePrevious()
    {
        // ADR example, after "+400 on the 20th" and the second statement (600): stale amounts on both dates.
        _journal.ArrangeWallet(_walletId);
        _journal.PersistedOperation(_walletId, Sep1, 500m);
        _journal.PersistedOperation(_walletId, Sep10, -200m);
        _journal.PersistedOperation(_walletId, Sep20, 400m);
        var tenth = _journal.PersistedCorrection(_walletId, Sep10, 350m, 0m);
        var twentieth = _journal.PersistedCorrection(_walletId, Sep20, 600m, 0m);

        var change = await CreateReconciler().ReconcileAsync(AccountOf(_walletId), [], CancellationToken.None);

        tenth.Amount.Amount.Should().Be(50m);
        twentieth.Amount.Amount.Should().Be(-150m);
        change.Should().Be(-100m, "+50 and -150");
    }

    [Fact]
    public async Task UnchangedCorrections_ReturnZeroAndRaiseNoEvents()
    {
        var (_, _, correction) = ArrangeAdrJournal(staleCorrectionAmount: 50m);

        var change = await CreateReconciler().ReconcileAsync(AccountOf(_walletId), [], CancellationToken.None);

        change.Should().Be(0m);
        correction.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public async Task ChangedAmount_RaisesCorrectionRecalculatedForTheLoadedCorrection()
    {
        var (_, _, correction) = ArrangeAdrJournal(staleCorrectionAmount: 0m);

        await CreateReconciler().ReconcileAsync(AccountOf(_walletId), [], CancellationToken.None);

        correction.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<CorrectionRecalculated>();
    }
    // ---- Spill parts (ADR-0012 §2): a part is in the ledger of the account it is taken from ----

    [Fact]
    public async Task PendingSpillPartFromThisAccount_IsInItsLedger_AndTheOwnDeltaOfAnotherAccountIsNot()
    {
        // This account (the wallet's own id) has +500 on the 1st and a stated balance of 350 on the 10th.
        _journal.ArrangeWallet(_walletId);
        _journal.PersistedOperation(_walletId, Sep1, 500m);
        var correction = _journal.PersistedCorrection(_walletId, Sep10, 350m, 0m);
        // An EUR expense of another account C of the same wallet takes 100 units from this account.
        var eur = new CurrencyId(Guid.NewGuid());
        var expense = Operation.Create(
            OperationId.New(), _walletId, AccountId.New(), OperationTypeId.New(), OperationEffectKind.Expense, new Money(150m, eur), Sep10,
            null, new Money(-60m, eur),
            [new SpillPartSpec(AccountOf(_walletId), OperationJournalFake.Currency, 100m, 90m, 100m / 90m, false)]);

        var change = await CreateReconciler().ReconcileAsync(AccountOf(_walletId), [expense], CancellationToken.None);

        // 500 - 100 (the part) = 400 by the operations; 350 stated -> -50.
        correction.Amount.Amount.Should().Be(-50m);
        change.Should().Be(-50m);
    }

    [Fact]
    public async Task PersistedSpillPart_IsReadFromTheJournalOfItsAccount()
    {
        _journal.ArrangeWallet(_walletId);
        _journal.PersistedOperation(_walletId, Sep1, 500m);
        var eur = new CurrencyId(Guid.NewGuid());
        var expense = Operation.Create(
            OperationId.New(), _walletId, AccountId.New(), OperationTypeId.New(), OperationEffectKind.Expense, new Money(150m, eur), Sep1,
            null, new Money(-60m, eur),
            [new SpillPartSpec(AccountOf(_walletId), OperationJournalFake.Currency, 100m, 90m, 100m / 90m, false)]);
        _journal.Persist(expense);
        var correction = _journal.PersistedCorrection(_walletId, Sep10, 350m, 0m);

        await CreateReconciler().ReconcileAsync(AccountOf(_walletId), [], CancellationToken.None);

        correction.Amount.Amount.Should().Be(-50m, "500 - 100 = 400 by the operations, 350 stated");
    }
}
