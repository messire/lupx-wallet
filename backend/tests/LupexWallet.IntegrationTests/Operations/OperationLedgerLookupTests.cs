using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.Operations.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.Operations.Infrastructure;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LupexWallet.IntegrationTests.Operations;

/// <summary>
/// Порт IOperationLedgerLookup на реальной БД (ADR-0017 §8): все виды транзакций за диапазон дат включительно —
/// доход, расход с переливом (split-проводки), перевод, корректировки (дельта и заявленный остаток), одна запись на
/// транзакцию со всеми проводками; удалённая не видна, восстановленная видна; IOperationFactsLookup не меняется.
/// </summary>
public sealed class OperationLedgerLookupTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly Nov30 = new(2026, 11, 30);
    private static readonly DateOnly Dec1 = new(2026, 12, 1);
    private static readonly DateOnly Dec5 = new(2026, 12, 5);
    private static readonly DateOnly Dec31 = new(2026, 12, 31);
    private static readonly DateOnly Jan1 = new(2027, 1, 1);

    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());

    private OperationsDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<OperationsDbContext>().UseNpgsql(Fixture.ConnectionString).Options);

    private sealed record Arranged(
        WalletId Wallet, AccountId UsdAccount, AccountId EurAccount, WalletId OtherWallet, AccountId OtherAccount,
        Operation Income, Operation Spilled, Operation Transfer, Operation Correction, Operation Delta,
        Operation Deleted, Operation Restored, Operation Before, Operation After);

    private async Task<Arranged> ArrangeAsync()
    {
        var wallet = WalletId.New();
        var usdAccount = new AccountId(wallet.Value);
        var eurAccount = AccountId.New();
        var otherWallet = WalletId.New();
        var otherAccount = new AccountId(otherWallet.Value);

        var income = Operation.CreateIncome(OperationId.New(), wallet, usdAccount, OperationTypeId.New(), new Money(500m, Usd), Dec1);
        // 100 EUR: 60 со своего EUR-счёта и 40 EUR, покрытых 44 USD с USD-счёта.
        var spilled = Operation.CreateExpense(
            OperationId.New(), wallet, eurAccount, OperationTypeId.New(), new Money(100m, Eur), Dec5,
            [new SpillPartSpec(usdAccount, Usd, 44m, 40m, 1.1m, IsManualRate: false)]);
        var transfer = Operation.CreateTransfer(
            OperationId.New(), wallet, usdAccount, otherWallet, otherAccount, new Money(70m, Usd), new Money(70m, Usd), Dec5,
            isManualRate: false);
        var correction = Operation.CreateStatedBalanceCorrection(OperationId.New(), wallet, usdAccount, Usd, Dec31, statedBalance: 300m);
        correction.ApplyRecalculatedDelta(-86m);
        var delta = Operation.CreateDeltaAdjustment(OperationId.New(), wallet, usdAccount, OperationTypeId.New(), new Money(-5m, Usd), Dec5);
        var deleted = Operation.CreateIncome(OperationId.New(), wallet, usdAccount, OperationTypeId.New(), new Money(1_000m, Usd), Dec5);
        deleted.SoftDelete();
        var restored = Operation.CreateIncome(OperationId.New(), wallet, usdAccount, OperationTypeId.New(), new Money(30m, Usd), Dec31);
        restored.SoftDelete();
        var before = Operation.CreateIncome(OperationId.New(), wallet, usdAccount, OperationTypeId.New(), new Money(1m, Usd), Nov30);
        var after = Operation.CreateIncome(OperationId.New(), wallet, usdAccount, OperationTypeId.New(), new Money(2m, Usd), Jan1);

        await using (var context = CreateContext())
        {
            context.Operations.AddRange(income, spilled, transfer, correction, delta, deleted, restored, before, after);
            await context.SaveChangesAsync();
        }

        await using (var context = CreateContext())
        {
            (await context.Operations.SingleAsync(x => x.Id == restored.Id)).Restore();
            await context.SaveChangesAsync();
        }

        return new Arranged(
            wallet, usdAccount, eurAccount, otherWallet, otherAccount,
            income, spilled, transfer, correction, delta, deleted, restored, before, after);
    }

    private async Task<IReadOnlyList<OperationFact>> LedgerAsync(DateOnly from, DateOnly to)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IOperationLedgerLookup>().ListLedgerAsync(from, to, CancellationToken.None);
    }

    [Fact]
    public async Task Ledger_HasEveryKindInTheRangeInclusive_OneRecordPerTransaction_DeletedHidden_RestoredVisible()
    {
        var a = await ArrangeAsync();

        var ledger = await LedgerAsync(Dec1, Dec31);

        ledger.Select(f => f.OperationId).Should().BeEquivalentTo(
            new[] { a.Income.Id, a.Spilled.Id, a.Transfer.Id, a.Correction.Id, a.Delta.Id, a.Restored.Id },
            "удалённая не видна, восстановленная видна, границы диапазона включительно, соседние дни — нет");
        ledger.Select(f => f.OperationDate).Should().BeInAscendingOrder();
        ledger.Should().OnlyContain(f => !f.IsDeleted);
        ledger.Select(f => f.Kind).Should().Contain(
            [OperationKind.Income, OperationKind.Expense, OperationKind.Transfer, OperationKind.StatedBalanceCorrection, OperationKind.DeltaAdjustment]);
    }

    [Fact]
    public async Task Ledger_CarriesAllPostings_OfSpilledExpenseTransferAndCorrection()
    {
        var a = await ArrangeAsync();

        var ledger = (await LedgerAsync(Dec1, Dec31)).ToDictionary(f => f.OperationId);

        var spilled = ledger[a.Spilled.Id];
        spilled.Kind.Should().Be(OperationKind.Expense);
        spilled.Amount.Should().Be(100m);
        spilled.CurrencyId.Should().Be(Eur);
        spilled.Postings.Should().HaveCount(2);
        spilled.PrimaryPosting.Should().Match<PostingFact>(p => p.AccountId == a.EurAccount && p.Amount == -60m && p.Role == PostingRole.Main);
        spilled.Postings.Should().ContainSingle(p => p.Role == PostingRole.Spill).Which.Should().Match<PostingFact>(
            p => p.AccountId == a.UsdAccount && p.CurrencyId == Usd && p.Amount == -44m && p.CoveredAmount == 40m && p.Rate == 1.1m);

        var transfer = ledger[a.Transfer.Id];
        transfer.Kind.Should().Be(OperationKind.Transfer);
        transfer.OperationTypeId.Should().BeNull();
        transfer.Postings.Should().HaveCount(2);
        transfer.Postings.Should().ContainSingle(p => p.Role == PostingRole.TransferSource && p.AccountId == a.UsdAccount && p.Amount == -70m);
        transfer.Postings.Should().ContainSingle(
            p => p.Role == PostingRole.TransferTarget && p.AccountId == a.OtherAccount && p.WalletId == a.OtherWallet && p.Amount == 70m);

        var correction = ledger[a.Correction.Id];
        correction.Kind.Should().Be(OperationKind.StatedBalanceCorrection);
        correction.Postings.Should().ContainSingle().Which.Amount.Should().Be(-86m);

        ledger[a.Delta.Id].Postings.Should().ContainSingle().Which.Amount.Should().Be(-5m);
    }

    [Fact]
    public async Task Ledger_EmptyOrInvertedRange_IsEmpty_AndFactsLookupKeepsItsKindFilter()
    {
        var a = await ArrangeAsync();

        (await LedgerAsync(Dec31, Dec1)).Should().BeEmpty();
        (await LedgerAsync(new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 4))).Should().BeEmpty();

        using var scope = Fixture.Factory.Services.CreateScope();
        var facts = await scope.ServiceProvider.GetRequiredService<IOperationFactsLookup>().ListInRangeAsync(Dec1, Dec31, CancellationToken.None);
        facts.Select(f => f.OperationId).Should().BeEquivalentTo(
            new[] { a.Income.Id, a.Spilled.Id, a.Delta.Id, a.Restored.Id }, "IOperationFactsLookup без переводов и корректировок — без изменений");
    }
}
