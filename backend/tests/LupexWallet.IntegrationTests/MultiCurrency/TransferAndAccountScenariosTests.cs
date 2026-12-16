using System.Net;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using Xunit;
using static LupexWallet.IntegrationTests.MultiCurrency.MultiCurrencyWorld;

namespace LupexWallet.IntegrationTests.MultiCurrency;

/// <summary>
/// Stage 2 end to end through the API: transfers between accounts of different currencies (ADR-0012 §3, М2, М15;
/// ADR-0013 §7) and the life cycle of an account with history (М16, К8, К10). Rates: USD→EUR 0.8, GBP→EUR 1.25.
/// </summary>
public sealed class TransferAndAccountScenariosTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private async Task<MultiCurrencyWorld> WorldAsync()
    {
        await AuthenticateAsync();
        return await MultiCurrencyWorld.CreateAsync(Client, Fixture);
    }

    [Fact]
    public async Task TransferBetweenCurrencies_CreditsAtTheCurrentRate_DeleteAndRestoreMoveBothSides()
    {
        var world = await WorldAsync();
        var source = await world.CreateWalletAsync("Евро", (world.Eur, 200m));
        var target = await world.CreateWalletAsync("Доллары", (world.Usd, 0m));

        var transfer = await ReadAsync<McTransfer>(
            await world.PostTransferAsync(source.Id, 100m, targetAccountId: target.Id), HttpStatusCode.Created);

        transfer.TargetAmount.Value.Should().Be(125m, "М2: by default the current rate EUR→USD 1.25");
        transfer.TargetAmount.CurrencyId.Should().Be(world.Usd);
        transfer.RateValue.Should().Be(1.25m);
        (await world.GetWalletAsync(source.Id)).Balance(world.Eur).Should().Be(100m);
        (await world.GetWalletAsync(target.Id)).Balance(world.Usd).Should().Be(125m);

        (await Client.DeleteAsync($"/api/v1/transfers/{transfer.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await world.GetWalletAsync(source.Id)).Balance(world.Eur).Should().Be(200m);
        (await world.GetWalletAsync(target.Id)).Balance(world.Usd).Should().Be(0m);

        (await Client.PostAsync($"/api/v1/transfers/{transfer.Id}/restore", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await world.GetWalletAsync(source.Id)).Balance(world.Eur).Should().Be(100m);
        (await world.GetWalletAsync(target.Id)).Balance(world.Usd).Should().Be(125m, "the stored target amount, not a new rate");
        await Fixture.AssertWalletInvariantAsync(source.Id);
        await Fixture.AssertWalletInvariantAsync(target.Id);
    }

    [Fact]
    public async Task TransferBetweenCurrencies_EditedTargetAmount_IsCreditedAndGivesTheRate()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 200m), (world.Usd, 0m));

        var transfer = await ReadAsync<McTransfer>(
            await world.PostTransferAsync(wallet.Account(world.Eur).Id, 100m, targetAccountId: wallet.Account(world.Usd).Id, targetAmount: 120m),
            HttpStatusCode.Created);

        transfer.SourceWalletId.Should().Be(wallet.Id);
        transfer.TargetWalletId.Should().Be(wallet.Id, "ADR-0012 §3: a transfer between the accounts of one wallet is allowed");
        transfer.TargetAmount.Value.Should().Be(120m);
        transfer.RateValue.Should().Be(1.2m, "rate = target amount / amount");
        var after = await world.GetWalletAsync(wallet.Id);
        after.Balance(world.Eur).Should().Be(100m);
        after.Balance(world.Usd).Should().Be(120m);
        await Fixture.AssertWalletInvariantAsync(wallet.Id);
    }

    [Fact]
    public async Task TransferToAWalletWithoutTheCurrency_CreatesTheAccountOfTheTarget()
    {
        var world = await WorldAsync();
        var source = await world.CreateWalletAsync("Евро", (world.Eur, 300m));
        var target = await world.CreateWalletAsync("Доллары", (world.Usd, 0m));

        // Without targetCurrencyId — the source currency (ADR-0013 §7); with it — the given one, converted.
        var sameCurrency = await ReadAsync<McTransfer>(
            await world.PostTransferAsync(source.Id, 100m, targetWalletId: target.Id), HttpStatusCode.Created);
        var converted = await ReadAsync<McTransfer>(
            await world.PostTransferAsync(source.Id, 100m, targetWalletId: target.Id, targetCurrencyId: world.Gbp), HttpStatusCode.Created);

        var after = await world.GetWalletAsync(target.Id);
        after.Accounts.Should().HaveCount(3, "М15, К7: EUR and GBP accounts are created at the target during the transfers");
        sameCurrency.TargetAccountId.Should().Be(after.Account(world.Eur).Id);
        sameCurrency.TargetAmount.Value.Should().Be(100m, "Q10: same currency — the same amount");
        converted.TargetAccountId.Should().Be(after.Account(world.Gbp).Id);
        converted.TargetAmount.Value.Should().Be(80m, "EUR→GBP 0.8 (cross rate through the primary currency)");
        after.Balance(world.Eur).Should().Be(100m);
        after.Balance(world.Gbp).Should().Be(80m);
        (await world.GetWalletAsync(source.Id)).Balance(world.Eur).Should().Be(100m);

        (await Client.DeleteAsync($"/api/v1/transfers/{converted.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var afterDelete = await world.GetWalletAsync(target.Id);
        afterDelete.Account(world.Gbp).Should().Match<McAccount>(
            a => a.CurrentBalance.Value == 0m && a.HasHistory, "ADR-0013 §7: deleting the transfer keeps the created account (the leg is its history)");
        await Fixture.AssertWalletInvariantAsync(target.Id);
    }

    [Fact]
    public async Task AccountLifeCycle_EmptyIsDeleted_WithOperationsIsArchived_LastActiveStays()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m), (world.Usd, 0m), (world.Gbp, 0m));
        var usd = wallet.Account(world.Usd).Id;
        var gbp = wallet.Account(world.Gbp).Id;
        await world.IncomeAsync(wallet.Id, world.Usd, 30m);

        (await world.DeleteAccountAsync(wallet.Id, gbp)).StatusCode.Should().Be(HttpStatusCode.NoContent, "М16: an account without operations is deleted");
        var hasHistory = await world.DeleteAccountAsync(wallet.Id, usd);
        (await ProblemAsync(hasHistory, HttpStatusCode.Conflict)).Type.Should().EndWith("/account-has-history");

        var archived = await ReadAsync<McAccount>(await world.ArchiveAccountAsync(wallet.Id, usd), HttpStatusCode.OK);
        archived.IsArchived.Should().BeTrue("М16: an account with operations is archived");
        var lastActive = await world.ArchiveAccountAsync(wallet.Id, wallet.Account(world.Eur).Id);
        (await ProblemAsync(lastActive, HttpStatusCode.Conflict)).Type.Should().EndWith("/account-is-last");

        var after = await world.GetWalletAsync(wallet.Id);
        after.Accounts.Select(a => a.CurrencyId).Should().BeEquivalentTo(new[] { world.Eur, world.Usd });
        after.CurrentBalance.Value.Should().Be(124m, "К8: the archived account stays in the wallet balance: 100 EUR + 30 USD × 0.8");

        // A soft-deleted operation is history too: the account still cannot be deleted.
        var operations = await Client.ListOperationsAsync(wallet.Id);
        (await Client.DeleteAsync($"/api/v1/operations/{operations.Single().Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await world.DeleteAccountAsync(wallet.Id, usd)).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task ConcurrentFirstEntriesInANewCurrency_CreateExactlyOneAccount()
    {
        var world = await WorldAsync();
        var source = await world.CreateWalletAsync("Евро", (world.Eur, 500m));
        var target = await world.CreateWalletAsync("Доллары", (world.Usd, 0m));

        var responses = await Task.WhenAll(
            world.PostTransferAsync(source.Id, 50m, targetWalletId: target.Id, targetCurrencyId: world.Gbp),
            world.PostOperationAsync(target.Id, world.IncomeTypeId, world.Gbp, 10m),
            world.PostTransferAsync(source.Id, 25m, targetWalletId: target.Id, targetCurrencyId: world.Gbp),
            world.PostOperationAsync(target.Id, world.IncomeTypeId, world.Gbp, 5m));

        foreach (var response in responses)
        {
            response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        }

        var after = await world.GetWalletAsync(target.Id);
        after.Accounts.Where(a => a.CurrencyId == world.Gbp).Should().ContainSingle("М1: one account per currency, the wallet lock serializes the creation");
        after.Balance(world.Gbp).Should().Be(40m + 10m + 20m + 5m);
        await Fixture.AssertWalletInvariantAsync(target.Id);
    }

    // ---- Issue #120: a fee on a conversion; one rule of isManualRate ----

    private async Task<(MultiCurrencyWorld World, McWallet Source, McWallet Target)> EurUsdAsync(decimal? rate)
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture, seedRates: false);
        // The USD wallet comes first: USD is the primary currency, so the quote EUR→USD is the rate of the pair itself.
        var target = await world.CreateWalletAsync("Доллары", (world.Usd, 0m));
        var source = await world.CreateWalletAsync("Евро", (world.Eur, 500m));
        if (rate is { } r)
        {
            await world.SetLatestRateAsync(world.Eur, world.Usd, r);
        }

        return (world, source, target);
    }

    private static decimal D(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public async Task ConversionWithFee2_Rate11_CreditsTransferAmountAtTheRate_110_Debits102()
    {
        var (world, source, target) = await EurUsdAsync(1.1m);

        var transfer = await ReadAsync<McTransfer>(
            await world.PostTransferAsync(source.Id, 100m, targetAccountId: target.Id, fee: new { Mode = "Fixed", Value = "2" }),
            HttpStatusCode.Created);

        transfer.Amount.Value.Should().Be(102m, "amount is the debit G = N + F");
        transfer.TargetAmount.Value.Should().Be(110m);
        transfer.ConversionRateValue.Should().Be(1.1m);
        transfer.RateValue.Should().Be(110m / 102m, "the effective rate T / G, the fee included");
        transfer.IsManualRate.Should().BeFalse();
        transfer.TransferAmount!.Value.Should().Be(100m);
        transfer.Fee!.Amount.Value.Should().Be(2m);
        transfer.Fee.Amount.CurrencyId.Should().Be(world.Eur);
        (await world.GetWalletAsync(source.Id)).Balance(world.Eur).Should().Be(398m);
        (await world.GetWalletAsync(target.Id)).Balance(world.Usd).Should().Be(110m);
    }

    [Fact]
    public async Task ConversionWithFee2_ManualTarget105_IsManual_WithBothRates()
    {
        var (world, source, target) = await EurUsdAsync(1.1m);

        var transfer = await ReadAsync<McTransfer>(
            await world.PostTransferAsync(source.Id, 100m, targetAccountId: target.Id, targetAmount: 105m, fee: new { Mode = "Percent", Value = "2" }),
            HttpStatusCode.Created);

        transfer.TargetAmount.Value.Should().Be(105m);
        transfer.ConversionRateValue.Should().Be(1.05m);
        transfer.RateValue.Should().Be(105m / 102m);
        transfer.IsManualRate.Should().BeTrue();
    }

    [Fact]
    public async Task ConversionWithFee_NoRate_ManualTargetWorks()
    {
        var (world, source, target) = await EurUsdAsync(rate: null);

        var transfer = await ReadAsync<McTransfer>(
            await world.PostTransferAsync(source.Id, 100m, targetAccountId: target.Id, targetAmount: 105m, fee: new { Mode = "Fixed", Value = "2" }),
            HttpStatusCode.Created);

        transfer.TargetAmount.Value.Should().Be(105m);
        transfer.IsManualRate.Should().BeTrue();
        transfer.Fee!.Amount.Value.Should().Be(2m);

        var withoutTarget = await world.PostTransferAsync(source.Id, 100m, targetAccountId: target.Id, fee: new { Mode = "Fixed", Value = "2" });
        (await ProblemAsync(withoutTarget, HttpStatusCode.BadRequest)).Type.Should().EndWith("/rate-required");
    }

    [Theory]
    [InlineData("109.99", false)]
    [InlineData(null, false)]
    [InlineData("109.989", false)]
    [InlineData("110.00", true)]
    public async Task ConversionPercent25Of9999_Rate11_FormPrefillIsNotManual(string? targetAmount, bool expectedManual)
    {
        var (world, source, target) = await EurUsdAsync(1.1m);

        var transfer = await ReadAsync<McTransfer>(
            await world.PostTransferAsync(
                source.Id, 99.99m, targetAccountId: target.Id, targetAmount: targetAmount is null ? null : D(targetAmount),
                fee: new { Mode = "Percent", Value = "2.5" }),
            HttpStatusCode.Created);

        transfer.Fee!.Amount.Amount.Should().Be("2.49975");
        transfer.Amount.Amount.Should().Be("102.48975");
        transfer.TransferAmount!.Amount.Should().Be("99.99");
        transfer.TargetAmount.Value.Should().Be(targetAmount is null ? 109.989m : D(targetAmount), "T is stored as sent");
        transfer.IsManualRate.Should().Be(expectedManual);
    }

    [Theory]
    [InlineData("108.32", false)]
    [InlineData("108.32123", false)]
    [InlineData("108.33", true)]
    public async Task ConversionWithoutFee_RoundedPrefill_IsNoLongerAManualRate(string targetAmount, bool expectedManual)
    {
        var (world, source, target) = await EurUsdAsync(1.0832123m);

        var transfer = await ReadAsync<McTransfer>(
            await world.PostTransferAsync(source.Id, 100m, targetAccountId: target.Id, targetAmount: D(targetAmount)),
            HttpStatusCode.Created);

        transfer.TargetAmount.Value.Should().Be(D(targetAmount));
        transfer.Fee.Should().BeNull();
        transfer.IsManualRate.Should().Be(expectedManual);
    }

    [Fact]
    public async Task ConversionWithFee_AmountTimesRateOverflow_Returns400_AndLeavesNoNewAccount()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture, seedRates: false);
        await world.SetLatestRateAsync(world.Usd, world.Eur, 0.001m); // EUR (primary) → USD = 1000
        var source = await world.CreateWalletAsync("Евро", (world.Eur, 0m));
        var target = await world.CreateWalletAsync("Фунты", (world.Gbp, 0m));

        // The USD account of the target is created inside the command, then N × R overflows: everything is rolled back.
        var response = await world.PostTransferAsync(
            source.Id, 100000000000000000000000000m, targetWalletId: target.Id, targetCurrencyId: world.Usd,
            fee: new { Mode = "Fixed", Value = "1" });

        (await ProblemAsync(response, HttpStatusCode.BadRequest)).Detail.Should().Contain("диапазона");
        (await world.GetWalletAsync(target.Id)).Accounts.Should().ContainSingle();
        (await world.GetWalletAsync(source.Id)).Balance(world.Eur).Should().Be(0m);
    }

    [Fact]
    public async Task TransferWithInvalidFee_ToAnArchivedAccount_LeavesItArchived()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture);
        var source = await world.CreateWalletAsync("Евро", (world.Eur, 500m));
        var target = await world.CreateWalletAsync("Банк", (world.Usd, 0m), (world.Eur, 0m));
        (await world.ArchiveAccountAsync(target.Id, target.Account(world.Eur).Id)).EnsureSuccessStatusCode();

        var response = await world.PostTransferAsync(
            source.Id, 100m, targetAccountId: target.Account(world.Eur).Id, fee: new { Mode = "Percent", Value = "100" });

        (await ProblemAsync(response, HttpStatusCode.BadRequest)).Type.Should().EndWith("/transfer-fee-invalid");
        (await world.GetWalletAsync(target.Id)).Account(world.Eur).IsArchived.Should().BeTrue("К10 is not applied on a refused transfer");
        (await world.GetWalletAsync(source.Id)).Balance(world.Eur).Should().Be(500m);
    }

    // ---- Review #120 R1: a rate outside the decimal range, or one that rounds to zero, is a 400, not a 500 ----

    [Theory]
    [InlineData(null)]
    [InlineData("0.0001")]
    public async Task Conversion_RateOverflowsDecimal_Returns400_AndChangesNothing(string? feeValue)
    {
        var (world, source, target) = await EurUsdAsync(1.25m);

        var response = await world.PostTransferAsync(
            source.Id, 0.0001m, targetAccountId: target.Id, targetAmount: 79228162514264337593543950335m,
            fee: feeValue is null ? null : new { Mode = "Fixed", Value = feeValue });

        (await ProblemAsync(response, HttpStatusCode.BadRequest)).Detail.Should().Contain("диапазона");
        (await world.GetWalletAsync(source.Id)).Balance(world.Eur).Should().Be(500m);
        (await world.GetWalletAsync(target.Id)).Balance(world.Usd).Should().Be(0m);
    }

    [Fact]
    public async Task Conversion_RateRoundsToZero_Returns400_AndChangesNothing()
    {
        var (world, source, target) = await EurUsdAsync(1.25m);

        var response = await world.PostTransferAsync(
            source.Id, 100m, targetAccountId: target.Id, targetAmount: 0.0000000000000000000000000001m,
            fee: new { Mode = "Fixed", Value = "1" });

        (await ProblemAsync(response, HttpStatusCode.BadRequest)).Detail.Should().Contain("диапазона");
        (await world.GetWalletAsync(source.Id)).Balance(world.Eur).Should().Be(500m);
    }
}
