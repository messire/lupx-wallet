using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Debts;
using LupexWallet.IntegrationTests.Funds;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.MultiCurrency;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using LupexWallet.Wallets.Domain;
using LupexWallet.Wallets.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using static LupexWallet.IntegrationTests.MultiCurrency.MultiCurrencyWorld;

namespace LupexWallet.IntegrationTests.Wallets;

/// <summary>
/// W1.5 (docs/api/api-design.md, «Ошибки вложенных команд»; Host ModuleExceptionMapping → WalletsProblemDetails): since
/// stage 2 Operations, Funds, Debts and Planning write through IWalletBalanceGateway (EnsureAccountAsync,
/// ApplyAccountDeltaAsync, ADR-0013 §3), so a Wallets domain error raised inside their command is answered with the
/// Wallets ProblemDetails — 400 wallet-validation-error, 409 wallet-conflict / account-currency-exists /
/// wallet-has-reservations — and the whole transaction (the account created or the delta applied before the error
/// included) is rolled back. These errors have no natural trigger through the API (Operations checks the currency and
/// takes the wallet lock first), so a decorator of the real gateway performs the call and then throws the error the
/// aggregate would throw — e.g. a concurrent creation of the same account (AccountCurrencyExistsException).
/// </summary>
public sealed class WalletsNestedCommandErrorsTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string ErrorsPrefix = "https://lupexwallet/errors/";

    /// <summary>The real gateway; after the real call, throws the configured error once the predicate matches.</summary>
    private sealed class FailingWalletBalanceGateway(WalletBalanceGateway inner, Failure failure) : IWalletBalanceGateway
    {
        public Task<AccountBalanceInfo?> GetAccountAsync(AccountId id, CancellationToken cancellationToken) =>
            inner.GetAccountAsync(id, cancellationToken);

        public Task<IReadOnlyList<AccountBalanceInfo>> GetAccountsAsync(WalletId walletId, CancellationToken cancellationToken) =>
            inner.GetAccountsAsync(walletId, cancellationToken);

        public async Task<AccountBalanceInfo> EnsureAccountAsync(WalletId walletId, CurrencyId currencyId, CancellationToken cancellationToken)
        {
            var account = await inner.EnsureAccountAsync(walletId, currencyId, cancellationToken);
            if (failure.OnEnsure is { } error && failure.CurrencyId == currencyId.Value)
            {
                throw error();
            }

            return account;
        }

        public async Task ApplyAccountDeltaAsync(AccountId id, Money delta, CancellationToken cancellationToken)
        {
            await inner.ApplyAccountDeltaAsync(id, delta, cancellationToken);
            if (failure.OnApply is { } error && failure.CurrencyId == delta.CurrencyId.Value)
            {
                throw error();
            }
        }
    }

    private sealed record Failure(Guid CurrencyId, Func<Exception>? OnEnsure = null, Func<Exception>? OnApply = null);

    private sealed record Problem(string Type, int Status, string? Detail);

    private (WebApplicationFactory<Program> Factory, HttpClient Client) FaultyHost(Failure failure)
    {
        var factory = Fixture.Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IWalletBalanceGateway>();
            services.AddScoped<WalletBalanceGateway>();
            services.AddScoped<IWalletBalanceGateway>(sp => new FailingWalletBalanceGateway(sp.GetRequiredService<WalletBalanceGateway>(), failure));
        }));
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Fixture.Token);
        return (factory, client);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string type)
    {
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(status, text);
        var problem = System.Text.Json.JsonSerializer.Deserialize<Problem>(text, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
        problem.Type.Should().Be(ErrorsPrefix + type);
        problem.Status.Should().Be((int)status);
    }

    private async Task<int> AccountAddedEntriesAsync(Guid walletId) =>
        (await Client.GetAuditEntriesAsync("Wallet", walletId)).Count(e => e.Action == "AccountAdded");

    private async Task<MultiCurrencyWorld> WorldAsync()
    {
        await AuthenticateAsync();
        return await MultiCurrencyWorld.CreateAsync(Client, Fixture);
    }

    [Fact]
    public async Task CreateOperation_AccountCreatedConcurrently_Is409AccountCurrencyExists_AndNothingIsWritten()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m));
        var accountsAddedBefore = await AccountAddedEntriesAsync(wallet.Id);
        var (factory, client) = FaultyHost(new Failure(world.Gbp, OnEnsure: () => new AccountCurrencyExistsException()));
        await using var _ = factory;
        using var __ = client;

        var response = await client.PostAsJsonAsync("/api/v1/operations", new
        {
            WalletId = wallet.Id, OperationTypeId = world.ExpenseTypeId, Amount = "40", OperationDate = Today, CurrencyId = world.Gbp,
        });

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "account-currency-exists");
        var after = await world.GetWalletAsync(wallet.Id);
        after.Accounts.Should().ContainSingle("the GBP account created before the error is rolled back");
        after.Balance(world.Eur).Should().Be(100m);
        (await Client.ListOperationsAsync(wallet.Id)).Should().BeEmpty();
        (await AccountAddedEntriesAsync(wallet.Id)).Should().Be(accountsAddedBefore, "the audit entry of the account is rolled back with it");
    }

    [Fact]
    public async Task CreateTransfer_TargetAccountCurrencyRejectedByWallets_Is400WalletValidationError_AndBothSidesStay()
    {
        var world = await WorldAsync();
        var source = await world.CreateWalletAsync("Евро", (world.Eur, 300m));
        var target = await world.CreateWalletAsync("Доллары", (world.Usd, 0m));
        var (factory, client) = FaultyHost(new Failure(world.Eur, OnEnsure: () => new CurrencyReferenceNotFoundException()));
        await using var _ = factory;
        using var __ = client;

        var response = await client.PostAsJsonAsync("/api/v1/transfers", new
        {
            SourceAccountId = source.Id, TargetWalletId = target.Id, Amount = "100", TransferDate = Today,
        });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "wallet-validation-error");
        (await world.GetWalletAsync(source.Id)).Balance(world.Eur).Should().Be(300m);
        (await world.GetWalletAsync(target.Id)).Accounts.Should().ContainSingle();
        (await Client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/transfers")).GetProperty("data").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task CreateOperation_DeltaRejectedByWallets_Is400WalletValidationError_AndTheAppliedDeltaIsRolledBack()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m), (world.Usd, 100m));
        var (factory, client) = FaultyHost(new Failure(world.Usd, OnApply: () => new AccountCurrencyMismatchException()));
        await using var _ = factory;
        using var __ = client;

        // A spilled expense: the EUR delta is applied, then the USD part fails.
        var response = await client.PostAsJsonAsync("/api/v1/operations", new
        {
            WalletId = wallet.Id, OperationTypeId = world.ExpenseTypeId, Amount = "150", OperationDate = Today, CurrencyId = world.Eur,
        });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "wallet-validation-error");
        var after = await world.GetWalletAsync(wallet.Id);
        after.Balance(world.Eur).Should().Be(100m);
        after.Balance(world.Usd).Should().Be(100m);
        (await Client.ListOperationsAsync(wallet.Id)).Should().BeEmpty();
        await Fixture.AssertWalletInvariantAsync(wallet.Id);
    }

    [Fact]
    public async Task LoanPayment_WalletsConflictInsideTheRecordedOperation_Is409WalletConflict_AndThePaymentIsRolledBack()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m));
        var creditor = await Client.CreateCreditorAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, world.Gbp, 1000m);
        // The spilled EUR part is applied after the GBP account is created (the GBP delta itself is 0 and is not applied).
        var (factory, client) = FaultyHost(new Failure(world.Eur, OnApply: () => AccountIsLastException.ForLastActive()));
        await using var _ = factory;
        using var __ = client;

        var response = await client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, world.ExpenseTypeId, 40m);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "wallet-conflict");
        var after = await Client.GetFromJsonAsync<LoanResponse>($"/api/v1/loans/{loan.Id}");
        after!.Payments.Should().BeEmpty();
        after.PaidAmount.Value().Should().Be(0m);
        var walletAfter = await world.GetWalletAsync(wallet.Id);
        walletAfter.Accounts.Should().ContainSingle("the GBP account created for the payment (М17) is rolled back too");
        walletAfter.Balance(world.Eur).Should().Be(100m);
    }

    [Fact]
    public async Task FundSpending_WalletsReservationsErrorInsideTheOperation_Is409WalletHasReservations_AndRollsBack()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 500m));
        var fund = await Client.CreateFundAsync(world.Eur, 300m);
        await Client.ReserveFundAsync(fund.Id, wallet.Id, 200m);
        var (factory, client) = FaultyHost(new Failure(world.Eur, OnApply: () => new WalletHasActiveReservationsException()));
        await using var _ = factory;
        using var __ = client;

        var response = await client.SpendAsync(fund.Id, wallet.Id, world.ExpenseTypeId, 100m);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "wallet-has-reservations");
        var after = await Client.GetFundAsync(fund.Id);
        after.Spendings.Should().BeEmpty();
        after.Reserved.Value().Should().Be(200m, "the reserve release is part of the rolled-back transaction");
        (await world.GetWalletAsync(wallet.Id)).Balance(world.Eur).Should().Be(500m);
    }

    [Fact]
    public async Task PlanExecution_AccountCreatedConcurrently_Is409AccountCurrencyExists_AndTheOccurrenceStaysPlanned()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m));
        var plan = await ReadAsync<System.Text.Json.JsonElement>(
            await Client.PostAsJsonAsync("/api/v1/planned-transactions", new
            {
                OperationTypeId = world.ExpenseTypeId, Amount = "10", CurrencyId = world.Usd, WalletId = wallet.Id, StartDate = Today,
            }),
            HttpStatusCode.Created);
        var planId = plan.GetProperty("id").GetGuid();
        var (factory, client) = FaultyHost(new Failure(world.Usd, OnEnsure: () => new AccountCurrencyExistsException()));
        await using var _ = factory;
        using var __ = client;

        var response = await client.PostAsync($"/api/v1/planned-transactions/{planId}/occurrences/{Today:yyyy-MM-dd}/execute", null);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "account-currency-exists");
        var occurrences = await Client.GetFromJsonAsync<System.Text.Json.JsonElement>(
            $"/api/v1/planned-occurrences?from={Today:yyyy-MM-dd}&to={Today:yyyy-MM-dd}&plannedTransactionId={planId}");
        occurrences.GetProperty("data")[0].GetProperty("executions").GetArrayLength().Should().Be(0);
        (await world.GetWalletAsync(wallet.Id)).Accounts.Should().ContainSingle();
    }

    [Fact]
    public async Task NestedWalletNotFound_IsNotMapped_500_AndRollsBack()
    {
        // "Not found" errors of Wallets are deliberately not mapped (the calling module checks its references itself).
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m));
        var (factory, client) = FaultyHost(new Failure(world.Eur, OnApply: () => new AccountNotFoundException()));
        await using var _ = factory;
        using var __ = client;

        var response = await client.PostAsJsonAsync("/api/v1/operations", new
        {
            WalletId = wallet.Id, CurrencyId = world.Eur, OperationTypeId = world.IncomeTypeId, Amount = "5", OperationDate = Today,
        });

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (await world.GetWalletAsync(wallet.Id)).Balance(world.Eur).Should().Be(100m);
        (await Client.ListOperationsAsync(wallet.Id)).Should().BeEmpty();
    }
}
