using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.Operations.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.Operations.Infrastructure;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LupexWallet.IntegrationTests.Operations;

/// <summary>
/// IOperationRepository account journal against the real database (ADR-0003 §6, ADR-0013 §5): the date bound,
/// soft-deleted rows, corrections and the excluded ids are all applied in SQL; the spill parts taken from the account
/// by other operations are part of its journal (ADR-0012 §2), the operation's own delta stays on its account.
/// </summary>
public sealed class OperationRepositoryLedgerTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly Sep1 = new(2026, 9, 1);
    private static readonly DateOnly Sep10 = new(2026, 9, 10);
    private static readonly DateOnly Sep20 = new(2026, 9, 20);

    private static readonly CurrencyId Currency = new(Guid.NewGuid());
    private static readonly CurrencyId Other = new(Guid.NewGuid());

    private static AccountId AccountOf(WalletId walletId) => new(walletId.Value);

    private static Operation Income(WalletId walletId, decimal amount, DateOnly date) => Operation.Create(
        OperationId.New(), walletId, AccountOf(walletId), OperationTypeId.New(), OperationEffectKind.Income,
        new Money(amount, Currency), date, adjustmentMode: null, appliedDelta: new Money(amount, Currency));

    private OperationsDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<OperationsDbContext>().UseNpgsql(Fixture.ConnectionString).Options);

    private async Task<(WalletId WalletId, Operation First, Operation Second, Operation Third)> ArrangeAsync()
    {
        var walletId = WalletId.New();
        var first = Income(walletId, 500m, Sep1);
        var second = Income(walletId, 200m, Sep10);
        var third = Income(walletId, 400m, Sep20);
        var deleted = Income(walletId, 1_000m, Sep1);
        deleted.SoftDelete();
        var correction = Operation.CreateCorrection(OperationId.New(), walletId, AccountOf(walletId), Currency, Sep10, 800m);
        var foreign = Income(WalletId.New(), 7_000m, Sep1);

        await using var context = CreateContext();
        context.Operations.AddRange(first, second, third, deleted, correction, foreign);
        await context.SaveChangesAsync();
        return (walletId, first, second, third);
    }

    [Fact]
    public async Task WithoutBound_ReturnsEveryActiveRegularOperationOfTheAccount()
    {
        var (walletId, _, _, _) = await ArrangeAsync();
        await using var context = CreateContext();

        var ledger = await new OperationRepository(context).GetAccountLedgerAsync(AccountOf(walletId), [], null, CancellationToken.None);

        ledger.Select(x => x.AppliedDelta).Should().BeEquivalentTo(new[] { 500m, 200m, 400m }, "no deleted, correction or foreign rows");
    }

    [Fact]
    public async Task WithBound_SkipsOperationsDatedAfterIt_AndIncludesTheBoundDay()
    {
        var (walletId, _, _, _) = await ArrangeAsync();
        await using var context = CreateContext();

        var ledger = await new OperationRepository(context).GetAccountLedgerAsync(AccountOf(walletId), [], Sep10, CancellationToken.None);

        ledger.Select(x => x.OperationDate).Should().BeEquivalentTo(new[] { Sep1, Sep10 });
        ledger.Sum(x => x.AppliedDelta).Should().Be(700m);
    }

    [Fact]
    public async Task WithBoundAndExcludedIds_AppliesBothFilters()
    {
        var (walletId, first, _, third) = await ArrangeAsync();
        await using var context = CreateContext();

        var ledger = await new OperationRepository(context).GetAccountLedgerAsync(
            AccountOf(walletId), [first.Id, third.Id], Sep10, CancellationToken.None);

        ledger.Should().ContainSingle().Which.AppliedDelta.Should().Be(200m);
    }

    [Fact]
    public async Task SpillParts_AreInTheJournalOfTheAccountTheyAreTakenFrom_DeletedOnesAndExcludedOnesAreNot()
    {
        var walletId = WalletId.New();
        var accountC = AccountOf(walletId);
        var donor = AccountId.New();
        Operation Expense(decimal taken, DateOnly date) => Operation.Create(
            OperationId.New(), walletId, accountC, OperationTypeId.New(), OperationEffectKind.Expense, new Money(100m, Currency), date,
            null, new Money(-60m, Currency), [new SpillPartSpec(donor, Other, taken, 40m, taken / 40m, false)]);
        var active = Expense(44m, Sep1);
        var deleted = Expense(50m, Sep1);
        deleted.SoftDelete();
        var excluded = Expense(48m, Sep10);
        var late = Expense(46m, Sep20);
        await using (var arrange = CreateContext())
        {
            arrange.Operations.AddRange(active, deleted, excluded, late);
            await arrange.SaveChangesAsync();
        }

        await using var context = CreateContext();
        var repository = new OperationRepository(context);
        var donorLedger = await repository.GetAccountLedgerAsync(donor, [excluded.Id], Sep10, CancellationToken.None);
        var ownLedger = await repository.GetAccountLedgerAsync(accountC, [], null, CancellationToken.None);

        donorLedger.Should().ContainSingle().Which.Should().Be(new WalletLedgerEntry(Sep1, -44m));
        ownLedger.Select(x => x.AppliedDelta).Should().BeEquivalentTo(new[] { -60m, -60m, -60m }, "the own delta of each non-deleted expense");
    }

    [Fact]
    public async Task SpillParts_AreSavedAndLoadedInTheirOrder()
    {
        var walletId = WalletId.New();
        var first = AccountId.New();
        var second = AccountId.New();
        var expense = Operation.Create(
            OperationId.New(), walletId, AccountOf(walletId), OperationTypeId.New(), OperationEffectKind.Expense, new Money(100m, Currency), Sep1,
            null, new Money(-10m, Currency),
            [new SpillPartSpec(first, Other, 80.5m, 70m, 1.15m, false), new SpillPartSpec(second, Other, 40m, 20m, 2m, true)]);
        await using (var arrange = CreateContext())
        {
            arrange.Operations.Add(expense);
            await arrange.SaveChangesAsync();
        }

        await using var context = CreateContext();
        var loaded = await new OperationRepository(context).GetByIdAsync(expense.Id, CancellationToken.None);

        loaded!.SpillParts.Select(p => (p.AccountId, p.Amount, p.CoveredAmount, p.Rate, p.IsManualRate)).Should().Equal(
            (first, -80.5m, 70m, 1.15m, false), (second, -40m, 20m, 2m, true));
        loaded.AccountId.Should().Be(AccountOf(walletId));
    }
}
