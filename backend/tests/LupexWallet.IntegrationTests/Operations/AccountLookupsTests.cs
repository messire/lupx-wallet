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
/// The account-level read ports Operations implements, against the real database (ADR-0013 §3, §5, §8; К8):
/// <see cref="WalletOperationsLookup.GetDailyAccountDeltasUpToAsync"/> — daily sums of the postings on one account of the
/// non-deleted transactions (corrections and transfers included, the spill postings other expenses took from it too),
/// up to the date inclusive; <see cref="OperationsAccountHistorySource.HasHistoryAsync"/> — whether the account has
/// postings (soft-deleted transactions and transfers included), corrections not counted (ADR-0014 §1).
/// </summary>
public sealed class AccountLookupsTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly Sep1 = new(2026, 9, 1);
    private static readonly DateOnly Sep10 = new(2026, 9, 10);
    private static readonly DateOnly Sep15 = new(2026, 9, 15);
    private static readonly DateOnly Sep20 = new(2026, 9, 20);

    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Usd = new(Guid.NewGuid());

    private OperationsDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<OperationsDbContext>().UseNpgsql(Fixture.ConnectionString).Options);

    private static Operation Income(WalletId walletId, AccountId accountId, CurrencyId currency, decimal amount, DateOnly date) =>
        Operation.CreateIncome(OperationId.New(), walletId, accountId, OperationTypeId.New(), new Money(amount, currency), date);

    /// <summary>An EUR expense on <paramref name="ownAccount"/> covering <paramref name="covered"/> EUR with <paramref name="taken"/> USD of <paramref name="spillAccount"/>.</summary>
    private static Operation SpilledExpense(
        WalletId walletId, AccountId ownAccount, AccountId spillAccount, decimal amount, decimal covered, decimal taken, DateOnly date) =>
        Operation.CreateExpense(
            OperationId.New(), walletId, ownAccount, OperationTypeId.New(), new Money(amount, Eur), date,
            [new SpillPartSpec(spillAccount, Usd, taken, covered, taken / covered, IsManualRate: false)]);

    private sealed record Arranged(WalletId WalletId, AccountId Usd, AccountId Eur);

    /// <summary>
    /// USD account of a wallet: Sep1 income 500 and 50 USD spilled to an EUR expense (→ 450); Sep10 a correction −30
    /// and a transfer of 70 out (→ −100); Sep15 only deleted rows (an income and a spilled expense); Sep20 income 400
    /// and 20 USD spilled (→ 380). Plus a foreign account's income on Sep1.
    /// </summary>
    private async Task<Arranged> ArrangeAsync()
    {
        var walletId = WalletId.New();
        var usd = new AccountId(walletId.Value);
        var eur = AccountId.New();
        var other = WalletId.New();

        var correction = Operation.CreateStatedBalanceCorrection(OperationId.New(), walletId, usd, Usd, Sep10, statedBalance: 420m);
        correction.ApplyRecalculatedDelta(-30m);
        var transfer = Operation.CreateTransfer(
            OperationId.New(), walletId, usd, other, new AccountId(other.Value), new Money(70m, Usd), new Money(70m, Usd), Sep10,
            isManualRate: false);
        var deletedIncome = Income(walletId, usd, Usd, 1_000m, Sep15);
        deletedIncome.SoftDelete();
        var deletedSpill = SpilledExpense(walletId, eur, usd, 100m, 40m, 50m, Sep15);
        deletedSpill.SoftDelete();

        await using var context = CreateContext();
        context.Operations.AddRange(
            Income(walletId, usd, Usd, 500m, Sep1),
            SpilledExpense(walletId, eur, usd, 100m, 40m, 50m, Sep1),
            correction,
            transfer,
            deletedIncome,
            deletedSpill,
            Income(walletId, usd, Usd, 400m, Sep20),
            SpilledExpense(walletId, eur, usd, 30m, 16m, 20m, Sep20),
            Income(WalletId.New(), AccountId.New(), Usd, 7_000m, Sep1));
        await context.SaveChangesAsync();
        return new Arranged(walletId, usd, eur);
    }

    [Fact]
    public async Task DailyAccountDeltas_SumOwnRowsAndSpillPartsPerDay_SkipDeletedAndForeignRows_UpToTheDateInclusive()
    {
        var arranged = await ArrangeAsync();
        await using var context = CreateContext();
        var lookup = new WalletOperationsLookup(context);

        var throughSep15 = await lookup.GetDailyAccountDeltasUpToAsync(arranged.Usd, Sep15, CancellationToken.None);
        var throughSep20 = await lookup.GetDailyAccountDeltasUpToAsync(arranged.Usd, Sep20, CancellationToken.None);
        var throughSep10 = await lookup.GetDailyAccountDeltasUpToAsync(arranged.Usd, Sep10, CancellationToken.None);

        throughSep15.Should().Equal(new DailyOperationsDelta(Sep1, 450m), new DailyOperationsDelta(Sep10, -100m));
        throughSep20.Should().Equal(
            new DailyOperationsDelta(Sep1, 450m), new DailyOperationsDelta(Sep10, -100m), new DailyOperationsDelta(Sep20, 380m));
        throughSep10.Should().HaveCount(2, "the bound date is included");
    }

    [Fact]
    public async Task DailyAccountDeltas_OfTheExpensesOwnAccount_HaveOnlyItsMainPosting_NotTheSpill()
    {
        var arranged = await ArrangeAsync();
        await using var context = CreateContext();

        var eur = await new WalletOperationsLookup(context).GetDailyAccountDeltasUpToAsync(arranged.Eur, Sep20, CancellationToken.None);

        eur.Should().Equal(new DailyOperationsDelta(Sep1, -60m), new DailyOperationsDelta(Sep20, -14m));
    }

    [Fact]
    public async Task DailyAccountDeltas_AccountWithoutRows_IsEmpty()
    {
        await ArrangeAsync();
        await using var context = CreateContext();

        (await new WalletOperationsLookup(context).GetDailyAccountDeltasUpToAsync(AccountId.New(), Sep20, CancellationToken.None))
            .Should().BeEmpty();
    }

    [Fact]
    public async Task HasHistory_CountsOperationsLegsDeletedRowsAndSpillParts_NotCorrections()
    {
        var walletId = WalletId.New();
        var withIncome = AccountId.New();
        var withDeletedOnly = AccountId.New();
        var withCorrectionOnly = AccountId.New();
        var withSpillPartOnly = AccountId.New();
        var withDeletedSpillPartOnly = AccountId.New();
        var withTransferLegOnly = AccountId.New();
        var expenseAccount = AccountId.New();
        var deleted = Income(walletId, withDeletedOnly, Usd, 5m, Sep1);
        deleted.SoftDelete();
        var deletedSpill = SpilledExpense(walletId, expenseAccount, withDeletedSpillPartOnly, 10m, 4m, 5m, Sep1);
        deletedSpill.SoftDelete();
        var transfer = Operation.CreateTransfer(
            OperationId.New(), walletId, expenseAccount, WalletId.New(), withTransferLegOnly, new Money(1m, Eur), new Money(1m, Eur), Sep1,
            isManualRate: false);

        await using (var context = CreateContext())
        {
            context.Operations.AddRange(
                Income(walletId, withIncome, Usd, 5m, Sep1),
                deleted,
                Operation.CreateStatedBalanceCorrection(OperationId.New(), walletId, withCorrectionOnly, Usd, Sep1, statedBalance: 3m),
                SpilledExpense(walletId, expenseAccount, withSpillPartOnly, 10m, 4m, 5m, Sep1),
                deletedSpill,
                transfer);
            await context.SaveChangesAsync();
        }

        await using var readContext = CreateContext();
        var source = new OperationsAccountHistorySource(readContext);
        async Task<bool> Has(AccountId id) => await source.HasHistoryAsync(id, CancellationToken.None);

        (await Has(withIncome)).Should().BeTrue();
        (await Has(withDeletedOnly)).Should().BeTrue("a soft-deleted operation can be restored — it is history (ADR-0002)");
        (await Has(withSpillPartOnly)).Should().BeTrue("money was taken from the account by another operation (ADR-0013 §5)");
        (await Has(withDeletedSpillPartOnly)).Should().BeTrue("the deleted operation can be restored together with its part");
        (await Has(withTransferLegOnly)).Should().BeTrue("a transfer posting is history of the account");
        (await Has(withCorrectionOnly)).Should().BeFalse("a balance correction is a system row, removed with the account (К8)");
        (await Has(AccountId.New())).Should().BeFalse();
    }
}
