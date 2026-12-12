using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.Budgeting.Api;
using LupexWallet.IntegrationTests.Audit;
using LupexWallet.IntegrationTests.Debts;
using LupexWallet.IntegrationTests.Funds;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.Planning.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Planning;

/// <summary>
/// R1b (issue #83, ADR-0020 §2/§8) через реальный API: явные связи плана с кредитом и фондом, кошелёк по умолчанию и тип
/// расхода кредита, выбор бюджетов месяца и признак «обязательная» категории — жизненный цикл, 409/400, аудит, снятие
/// связей при удалении, add-only миграции на существующих данных.
/// </summary>
public sealed class PlanLinksApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private sealed record Setup(WalletResponse Wallet, Guid CurrencyId, Guid ExpenseTypeId, LoanResponse Loan);

    private async Task<Setup> ArrangeAsync()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(5000m, accountingStartDate: Today.AddYears(-1), name: "Основной");
        var expense = await Client.CreateOperationTypeIdAsync("Expense", "Ипотека");
        var creditor = await Client.CreateCreditorAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 12000m);
        return new Setup(wallet, wallet.CurrencyId, expense, loan);
    }

    private async Task<PlannedTransactionResponse> CreatePlanAsync(Guid typeId, Guid currencyId, Guid? walletId, DateOnly start)
    {
        var response = await Client.PostAsJsonAsync("/api/v1/planned-transactions", new
        {
            OperationTypeId = typeId,
            Amount = "1000",
            CurrencyId = currencyId,
            WalletId = walletId,
            StartDate = start,
            Recurrence = new { Frequency = "Monthly", Interval = 1 },
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<PlannedTransactionResponse>())!;
    }

    private Task<HttpResponseMessage> LinkLoanAsync(Guid planId, Guid? loanId, string? state) =>
        Client.PutAsJsonAsync($"/api/v1/planned-transactions/{planId}/loan-link", new { LoanId = loanId, State = state });

    private Task<HttpResponseMessage> LinkFundAsync(Guid planId, Guid? fundId) =>
        Client.PutAsJsonAsync($"/api/v1/planned-transactions/{planId}/fund-link", new { FundId = fundId });

    private async Task<PlannedTransactionResponse> GetPlanAsync(Guid planId) =>
        (await Client.GetFromJsonAsync<PlannedTransactionResponse>($"/api/v1/planned-transactions/{planId}"))!;

    private Task<HttpResponseMessage> ExecuteAsync(Guid planId, DateOnly date) =>
        Client.PostAsync($"/api/v1/planned-transactions/{planId}/occurrences/{date:yyyy-MM-dd}/execute", null);

    private async Task<IReadOnlyList<AuditEntryResponse>> AuditAsync(string entityType, Guid? entityId = null) =>
        (await Client.GetFromJsonAsync<AuditEntryPageResponse>(
            $"/api/v1/audit-entries?entityType={entityType}" + (entityId is { } id ? $"&entityId={id}" : string.Empty)))!.Data;

    // ---- Связь плана с кредитом ----

    [Fact]
    public async Task LoanLink_Lifecycle_PendingConfirmedRejectedRemoved_IsShownAndAudited()
    {
        var s = await ArrangeAsync();
        var plan = await CreatePlanAsync(s.ExpenseTypeId, s.CurrencyId, s.Wallet.Id, Today.AddDays(5));
        plan.LoanId.Should().BeNull();
        plan.LoanLinkState.Should().BeNull();

        var pending = await LinkLoanAsync(plan.Id, s.Loan.Id, "Pending");
        pending.StatusCode.Should().Be(HttpStatusCode.OK, await pending.Content.ReadAsStringAsync());
        var linked = (await pending.Content.ReadFromJsonAsync<PlannedTransactionResponse>())!;
        (linked.LoanId, linked.LoanLinkState).Should().Be(((Guid?)s.Loan.Id, "Pending"));

        (await LinkLoanAsync(plan.Id, s.Loan.Id, "Confirmed")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetPlanAsync(plan.Id)).LoanLinkState.Should().Be("Confirmed");
        var occurrences = (await Client.GetFromJsonAsync<PlannedOccurrenceListResponse>(
            $"/api/v1/planned-occurrences?from={Today:yyyy-MM-dd}&to={Today.AddMonths(1):yyyy-MM-dd}&plannedTransactionId={plan.Id}"))!;
        occurrences.Data.Should().NotBeEmpty().And.OnlyContain(o => o.LoanLinkState == "Confirmed");

        (await LinkLoanAsync(plan.Id, s.Loan.Id, "Rejected")).StatusCode.Should().Be(HttpStatusCode.OK);
        var removed = await Client.DeleteAsync($"/api/v1/planned-transactions/{plan.Id}/loan-link");
        removed.StatusCode.Should().Be(HttpStatusCode.OK);
        (await removed.Content.ReadFromJsonAsync<PlannedTransactionResponse>())!.LoanId.Should().BeNull();

        var audit = await AuditAsync("PlannedTransaction", plan.Id);
        audit.Where(e => e.Action == "LoanLinkChanged").Should().HaveCount(4);
        audit.First().Changes.Should().Contain(c => c.Field == "LoanLinkState" && c.OldValue == "Rejected" && c.NewValue == null);
    }

    [Fact]
    public async Task Confirmed_Plan_CannotBeExecutedOnItsOwn_409()
    {
        var s = await ArrangeAsync();
        var plan = await CreatePlanAsync(s.ExpenseTypeId, s.CurrencyId, s.Wallet.Id, Today);
        (await LinkLoanAsync(plan.Id, s.Loan.Id, "Confirmed")).StatusCode.Should().Be(HttpStatusCode.OK);

        var execute = await ExecuteAsync(plan.Id, Today);

        execute.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await execute.Content.ReadAsStringAsync()).Should().Contain("кредит");
        (await Client.GetFromJsonAsync<WalletResponse>($"/api/v1/wallets/{s.Wallet.Id}"))!.CurrentBalance.Amount.Should().Be("5000");
    }

    [Fact]
    public async Task Confirm_WithAnIncompatibleExecution_Is409_AndChangesNothing()
    {
        var s = await ArrangeAsync();
        var plan = await CreatePlanAsync(s.ExpenseTypeId, s.CurrencyId, s.Wallet.Id, Today);
        (await ExecuteAsync(plan.Id, Today)).IsSuccessStatusCode.Should().BeTrue();
        (await LinkLoanAsync(plan.Id, s.Loan.Id, "Pending")).StatusCode.Should().Be(HttpStatusCode.OK);

        var confirm = await LinkLoanAsync(plan.Id, s.Loan.Id, "Confirmed");

        confirm.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await confirm.Content.ReadAsStringAsync()).Should().Contain("1");
        var after = await GetPlanAsync(plan.Id);
        after.LoanLinkState.Should().Be("Pending", "история и связь не меняются");
        (await Client.GetFromJsonAsync<WalletResponse>($"/api/v1/wallets/{s.Wallet.Id}"))!.CurrentBalance.Amount.Should().Be("4000");
        (await AuditAsync("PlannedTransaction", plan.Id)).Count(e => e.Action == "LoanLinkChanged").Should().Be(1);
    }

    [Fact]
    public async Task LoanLink_Validation_Is400()
    {
        var s = await ArrangeAsync();
        var plan = await CreatePlanAsync(s.ExpenseTypeId, s.CurrencyId, s.Wallet.Id, Today.AddDays(3));

        (await LinkLoanAsync(plan.Id, null, "Pending")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await LinkLoanAsync(plan.Id, s.Loan.Id, "Maybe")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await LinkLoanAsync(plan.Id, Guid.NewGuid(), "Pending")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await LinkLoanAsync(Guid.NewGuid(), s.Loan.Id, "Pending")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Подтвердить можно только план в валюте кредита.
        var other = await Client.CreateCurrencyAsync("PLN", "Злотый");
        var otherPlan = await CreatePlanAsync(s.ExpenseTypeId, other.Id, null, Today.AddDays(3));
        (await LinkLoanAsync(otherPlan.Id, s.Loan.Id, "Confirmed")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await LinkLoanAsync(otherPlan.Id, s.Loan.Id, "Pending")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Доход связать нельзя.
        var incomeType = await Client.CreateOperationTypeIdAsync("Income", "Зарплата");
        var income = await CreatePlanAsync(incomeType, s.CurrencyId, s.Wallet.Id, Today.AddDays(3));
        (await LinkLoanAsync(income.Id, s.Loan.Id, "Pending")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Deleting_TheLoan_RemovesTheLink()
    {
        var s = await ArrangeAsync();
        var plan = await CreatePlanAsync(s.ExpenseTypeId, s.CurrencyId, s.Wallet.Id, Today.AddDays(3));
        (await LinkLoanAsync(plan.Id, s.Loan.Id, "Pending")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await Client.DeleteAsync($"/api/v1/loans/{s.Loan.Id}")).IsSuccessStatusCode.Should().BeTrue();

        var after = await GetPlanAsync(plan.Id);
        (after.LoanId, after.LoanLinkState).Should().Be(((Guid?)null, (string?)null));
    }

    // ---- Связь плана с фондом ----

    [Fact]
    public async Task FundLink_Lifecycle_ConflictsWithAnActiveLoanLink_IsAudited_AndIsRemovedWithTheFund()
    {
        var s = await ArrangeAsync();
        var plan = await CreatePlanAsync(s.ExpenseTypeId, s.CurrencyId, s.Wallet.Id, Today.AddDays(3));
        var fund = await Client.CreateFundAsync(s.CurrencyId, 1000m, name: "Отпуск");

        (await LinkFundAsync(plan.Id, null)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await LinkFundAsync(plan.Id, Guid.NewGuid())).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var linked = await LinkFundAsync(plan.Id, fund.Id);
        linked.StatusCode.Should().Be(HttpStatusCode.OK, await linked.Content.ReadAsStringAsync());
        (await linked.Content.ReadFromJsonAsync<PlannedTransactionResponse>())!.FundId.Should().Be(fund.Id);

        (await LinkLoanAsync(plan.Id, s.Loan.Id, "Pending")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await LinkLoanAsync(plan.Id, s.Loan.Id, "Independent")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await AuditAsync("PlannedTransaction", plan.Id)).Should().Contain(e => e.Action == "FundLinkChanged"
            && e.Changes.Any(c => c.Field == "FundId" && c.NewValue == fund.Id.ToString()));

        (await Client.DeleteAsync($"/api/v1/funds/{fund.Id}")).IsSuccessStatusCode.Should().BeTrue();
        (await GetPlanAsync(plan.Id)).FundId.Should().BeNull();
    }

    [Fact]
    public async Task Fund_LinkedToALoan_CannotBeAPlanGoal_400()
    {
        var s = await ArrangeAsync();
        var plan = await CreatePlanAsync(s.ExpenseTypeId, s.CurrencyId, s.Wallet.Id, Today.AddDays(3));
        var loanFund = await Client.CreateFundAsync(s.CurrencyId, 1000m, name: "На ипотеку", linkedLoanId: s.Loan.Id);

        (await LinkFundAsync(plan.Id, loanFund.Id)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ---- Кредит: кошелёк по умолчанию и тип расхода ----

    [Fact]
    public async Task Loan_DefaultWalletAndExpenseType_AreValidated_StoredCleared_AndUnlinkedWithTheWallet()
    {
        var s = await ArrangeAsync();
        var second = await Client.CreateWalletAsync(0m, accountingStartDate: Today.AddYears(-1), name: "Карта");
        var incomeType = await Client.CreateOperationTypeIdAsync("Income", "Зарплата");

        object Body(Guid? walletId, Guid? typeId) => new
        {
            CreditorId = s.Loan.CreditorId, Name = "Ипотека", AmountToRepay = 12000m, StartDate = Today.AddMonths(-3),
            DefaultWalletId = walletId, ExpenseOperationTypeId = typeId,
        };

        (await Client.PatchAsJsonAsync($"/api/v1/loans/{s.Loan.Id}", Body(Guid.NewGuid(), null))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Client.PatchAsJsonAsync($"/api/v1/loans/{s.Loan.Id}", Body(null, incomeType))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Client.PatchAsJsonAsync($"/api/v1/loans/{s.Loan.Id}", Body(null, Guid.NewGuid()))).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var updated = await (await Client.PatchAsJsonAsync($"/api/v1/loans/{s.Loan.Id}", Body(second.Id, s.ExpenseTypeId))).ReadAsync<LoanResponse>();
        (updated.DefaultWalletId, updated.ExpenseOperationTypeId).Should().Be(((Guid?)second.Id, (Guid?)s.ExpenseTypeId));

        // Тип расхода, указанный в кредите, занят — удалить его нельзя.
        (await Client.DeleteAsync($"/api/v1/operation-types/{s.ExpenseTypeId}")).StatusCode.Should().Be(HttpStatusCode.Conflict);

        (await Client.DeleteAsync($"/api/v1/wallets/{second.Id}")).IsSuccessStatusCode.Should().BeTrue();
        var afterWallet = await (await Client.GetAsync($"/api/v1/loans/{s.Loan.Id}")).ReadAsync<LoanResponse>();
        (afterWallet.DefaultWalletId, afterWallet.ExpenseOperationTypeId).Should().Be(((Guid?)null, (Guid?)s.ExpenseTypeId));

        var cleared = await (await Client.PatchAsJsonAsync($"/api/v1/loans/{s.Loan.Id}", Body(null, null))).ReadAsync<LoanResponse>();
        cleared.ExpenseOperationTypeId.Should().BeNull("PATCH кредита — полная замена");
    }

    // ---- Выбор бюджетов месяца и обязательная категория ----

    [Fact]
    public async Task BudgetSelection_AutomaticConflict_ExplicitChoice_Validation_AndAudit()
    {
        var s = await ArrangeAsync();
        var eur = await Client.CreateCurrencyAsync("EUR", "Евро");
        var category = await (await Client.PostAsJsonAsync("/api/v1/expense-categories", new { Name = "Продукты", OperationTypeIds = new[] { s.ExpenseTypeId } }))
            .ReadAsync<ExpenseCategoryResponse>();
        async Task<Guid> BudgetAsync(string month, Guid currency)
        {
            var created = await (await Client.PostAsJsonAsync("/api/v1/budgets", new { Month = month, CurrencyId = currency })).ReadAsync<BudgetResponse>();
            var limit = await Client.PutAsJsonAsync($"/api/v1/budgets/{created.Id}/limits/{category.Id}", new { Limit = "500" });
            limit.IsSuccessStatusCode.Should().BeTrue(await limit.Content.ReadAsStringAsync());
            return created.Id;
        }

        var usdBudget = await BudgetAsync("2027-03", s.CurrencyId);
        var eurBudget = await BudgetAsync("2027-03", eur.Id);
        var aprilBudget = await BudgetAsync("2027-04", s.CurrencyId);
        const string url = "/api/v1/budget-selections/2027-03";

        var automatic = await (await Client.GetAsync(url)).ReadAsync<BudgetMonthSelectionResponse>();
        (automatic.Mode, automatic.Status).Should().Be(("Automatic", "Conflict"));
        automatic.ConflictCategoryIds.Should().Equal(category.Id);

        (await Client.PutAsJsonAsync(url, new { BudgetIds = new[] { usdBudget, eurBudget } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Client.PutAsJsonAsync(url, new { BudgetIds = new[] { aprilBudget } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Client.PutAsJsonAsync(url, new { BudgetIds = new[] { Guid.NewGuid() } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Client.PutAsJsonAsync(url, new { })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Client.GetAsync("/api/v1/budget-selections/2027-13")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var chosen = await (await Client.PutAsJsonAsync(url, new { BudgetIds = new[] { usdBudget } })).ReadAsync<BudgetMonthSelectionResponse>();
        (chosen.Mode, chosen.Status).Should().Be(("Explicit", "Consistent"));
        chosen.EffectiveBudgetIds.Should().Equal(usdBudget);
        chosen.Budgets.Single(b => b.BudgetId == eurBudget).IsEffective.Should().BeFalse();
        (await (await Client.GetAsync(url)).ReadAsync<BudgetMonthSelectionResponse>()).SelectedBudgetIds.Should().Equal(usdBudget);

        var back = await (await Client.PutAsJsonAsync(url, new { BudgetIds = Array.Empty<Guid>() })).ReadAsync<BudgetMonthSelectionResponse>();
        back.Mode.Should().Be("Automatic");

        back.Id.Should().Be(chosen.Id, "id выбора месяца постоянен — история аудита месяца одна");
        var audit = await AuditAsync("BudgetMonthSelection", chosen.Id);
        audit.Select(e => e.Action).Should().Equal("Deleted", "Created");
        audit.Last().Changes.Should().Contain(c => c.Field == "Month" && c.NewValue == "2027-03")
            .And.Contain(c => c.Field == "BudgetIds" && c.NewValue == usdBudget.ToString());
    }

    [Fact]
    public async Task ExpenseCategory_Necessary_IsStoredAppliesToEveryMonth_PatchKeepsIt_AndIsAudited()
    {
        var s = await ArrangeAsync();
        var created = await (await Client.PostAsJsonAsync("/api/v1/expense-categories", new { Name = "Продукты", OperationTypeIds = new[] { s.ExpenseTypeId } }))
            .ReadAsync<ExpenseCategoryResponse>();
        created.IsNecessary.Should().BeFalse();

        var necessary = await (await Client.PatchAsJsonAsync($"/api/v1/expense-categories/{created.Id}", new { IsNecessary = true }))
            .ReadAsync<ExpenseCategoryResponse>();
        necessary.IsNecessary.Should().BeTrue();
        var renamed = await (await Client.PatchAsJsonAsync($"/api/v1/expense-categories/{created.Id}", new { Name = "Еда" }))
            .ReadAsync<ExpenseCategoryResponse>();
        renamed.IsNecessary.Should().BeTrue("частичный PATCH без поля признак не меняет");

        (await AuditAsync("ExpenseCategory", created.Id)).Should().Contain(e => e.Action == "Updated"
            && e.Changes.Any(c => c.Field == "IsNecessary" && c.OldValue == "False" && c.NewValue == "True"));
    }

    // ---- Миграции R1b на существующих данных ----

    [Fact]
    public async Task R1bMigrations_AreAddOnly_DownAndUpKeepExistingRows()
    {
        var database = "r1b_migrations_" + Guid.NewGuid().ToString("N");
        var admin = new NpgsqlConnectionStringBuilder(Fixture.ConnectionString) { Database = "postgres", Pooling = false };
        await ExecuteAsync(admin.ConnectionString, $"CREATE DATABASE \"{database}\"");
        var connectionString = new NpgsqlConnectionStringBuilder(Fixture.ConnectionString) { Database = database, Pooling = false }.ConnectionString;

        await using var host = Fixture.Factory.WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:LupexWallet", connectionString));
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Fixture.Token);
        (await client.GetAsync("/api/v1/wallets")).EnsureSuccessStatusCode();
        await ExecuteAsync(connectionString,
            "INSERT INTO reference_data.available_currencies (code, name, refreshed_at) VALUES ('MGT', 'Тестовая', now()) ON CONFLICT (code) DO NOTHING");
        var wallet = await client.CreateWalletAsync(100m, accountingStartDate: Today.AddYears(-1), currencyCode: "MGT");
        var type = await client.CreateOperationTypeIdAsync("Expense", "Аренда");
        var creditor = await client.CreateCreditorAsync();
        await client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 1000m);
        (await client.PostAsJsonAsync("/api/v1/planned-transactions", new
        {
            OperationTypeId = type, Amount = "50", CurrencyId = wallet.CurrencyId, WalletId = wallet.Id, StartDate = Today,
        })).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/api/v1/expense-categories", new { Name = "Жильё", OperationTypeIds = new[] { type } })).EnsureSuccessStatusCode();

        using (var scope = host.Services.CreateScope())
        {
            await MigrateToBeforeAsync<LupexWallet.Planning.Infrastructure.PlanningDbContext>(scope, "20261212214000_PlannedTransactionLinks");
            await MigrateToBeforeAsync<LupexWallet.Debts.Infrastructure.DebtsDbContext>(scope, "20261212213620_LoanDefaultWalletAndExpenseType");
            await MigrateToBeforeAsync<LupexWallet.Budgeting.Infrastructure.BudgetingDbContext>(scope, "20261212214409_BudgetSelectionsAndNecessary");
        }

        (await CountAsync(connectionString, "planning.planned_transactions")).Should().Be(1);
        (await CountAsync(connectionString, "debts.loans")).Should().Be(1);
        (await CountAsync(connectionString, "budgeting.expense_categories")).Should().Be(1);

        using (var scope = host.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<LupexWallet.Planning.Infrastructure.PlanningDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<LupexWallet.Debts.Infrastructure.DebtsDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<LupexWallet.Budgeting.Infrastructure.BudgetingDbContext>().Database.MigrateAsync();
        }

        (await CountAsync(connectionString, "planning.planned_transactions WHERE loan_id IS NULL AND loan_link_state IS NULL AND fund_id IS NULL")).Should().Be(1);
        (await CountAsync(connectionString, "debts.loans WHERE default_wallet_id IS NULL AND expense_operation_type_id IS NULL")).Should().Be(1);
        (await CountAsync(connectionString, "budgeting.expense_categories WHERE is_necessary = false")).Should().Be(1);
        (await CountAsync(connectionString, "budgeting.budget_month_selections")).Should().Be(0);
    }

    private static async Task MigrateToBeforeAsync<TContext>(IServiceScope scope, string migration)
        where TContext : DbContext
    {
        var context = scope.ServiceProvider.GetRequiredService<TContext>();
        var previous = context.Database.GetMigrations().TakeWhile(id => id != migration).Last();
        await context.GetService<IMigrator>().MigrateAsync(previous);
    }

    private static async Task<long> CountAsync(string connectionString, string from)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"SELECT count(*) FROM {from}", connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
