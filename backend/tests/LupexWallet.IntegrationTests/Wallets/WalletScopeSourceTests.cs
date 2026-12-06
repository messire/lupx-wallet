using System.Globalization;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LupexWallet.IntegrationTests.Wallets;

/// <summary>
/// Порт IWalletScopeSource на реальной БД (ADR-0017 §3, §8): все кошельки (архивные тоже) со счетами — признак «в общей
/// сумме», архивность, основной кошелёк и его валюта отображения, у счёта — валюта, InitialBalance, текущий остаток и
/// AccountingStartDate.
/// </summary>
public sealed class WalletScopeSourceTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task ListsAllWalletsWithAccounts_FlagsPrimaryAndItsDisplayCurrency_InitialBalanceAndAccountingStart()
    {
        await AuthenticateAsync();
        var start = new DateOnly(2026, 1, 15);
        var secondStart = new DateOnly(2026, 3, 1);
        var primary = await Client.CreateWalletAsync(initialBalanceAmount: 150m, accountingStartDate: start, name: "Основной");
        var eur = await Client.CreateCurrencyAsync("T" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), "Евро");
        (await Client.PostAsJsonAsync($"/api/v1/wallets/{primary.Id}/accounts", new
        {
            CurrencyCode = eur.Code,
            InitialBalanceAmount = 40m.ToString(CultureInfo.InvariantCulture),
            AccountingStartDate = secondStart,
        })).EnsureSuccessStatusCode();

        var excluded = await Client.CreateWalletAsync(initialBalanceAmount: 10m, name: "Вне общей суммы");
        (await Client.PatchAsJsonAsync($"/api/v1/wallets/{excluded.Id}", new
        {
            Name = excluded.Name, excluded.WalletTypeId, PurposeDescription = (string?)null, IncludeInTotal = false,
            DisplayOrder = 5, Color = (string?)null, Icon = (string?)null,
        })).EnsureSuccessStatusCode();
        (await Client.PostAsync($"/api/v1/wallets/{excluded.Id}/archive", content: null)).EnsureSuccessStatusCode();

        using var scope = Fixture.Factory.Services.CreateScope();
        var wallets = await scope.ServiceProvider.GetRequiredService<IWalletScopeSource>().GetWalletsWithAccountsAsync(CancellationToken.None);

        wallets.Select(w => w.WalletId.Value).Should().Equal(primary.Id, excluded.Id);
        var main = wallets.Primary()!;
        main.WalletId.Value.Should().Be(primary.Id);
        main.Name.Should().Be("Основной");
        main.DisplayCurrencyId.Value.Should().Be(primary.DisplayCurrencyId);
        main.IncludeInTotal.Should().BeTrue();
        main.IsArchived.Should().BeFalse();
        main.Accounts.Should().Equal(
            new AccountScopeView(new AccountId(primary.Accounts[0].Id), new CurrencyId(primary.CurrencyId), 150m, 150m, start, false),
            new AccountScopeView(main.Accounts[1].AccountId, new CurrencyId(eur.Id), 40m, 40m, secondStart, false));

        var other = wallets[1];
        other.IsPrimary.Should().BeFalse();
        other.IncludeInTotal.Should().BeFalse();
        other.IsArchived.Should().BeTrue("архивные кошельки возвращаются, решает потребитель");
        other.Accounts.Should().ContainSingle().Which.InitialBalance.Should().Be(10m);
    }

    [Fact]
    public async Task NoWallets_IsEmpty_AndHasNoPrimary()
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        var wallets = await scope.ServiceProvider.GetRequiredService<IWalletScopeSource>().GetWalletsWithAccountsAsync(CancellationToken.None);

        wallets.Should().BeEmpty();
        wallets.Primary().Should().BeNull();
    }
}
