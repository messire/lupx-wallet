using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.Budgeting.Application;
using LupexWallet.Budgeting.Infrastructure;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Budgeting;

/// <summary>
/// Issue #141, ADR-0010 §5: a budget category covers whole branches of the operation type tree. The budget execution, the
/// analytics port (Reporting, Planning), the ReferenceData usage card and the stored selection resolve membership in one
/// place; old data with listed descendants is normalized by migration <c>NormalizeBranchMembership</c>.
/// </summary>
public sealed class BudgetBranchMembershipApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string TypesUrl = "/api/v1/operation-types";
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);
    private static readonly DateOnly MonthStart = new DateOnly(Today.Year, Today.Month, 1).AddMonths(-1);
    private static string MonthText => MonthStart.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private static decimal Dec(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);

    private async Task<Guid> TypeAsync(string name, Guid? parentId = null)
    {
        var response = await Client.PostAsJsonAsync(TypesUrl, new { Name = name, BehaviorKind = "Expense", ParentId = parentId });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private async Task<HttpResponseMessage> CreateCategoryRawAsync(string name, params Guid[] typeIds) =>
        await Client.PostAsJsonAsync("/api/v1/expense-categories", new { Name = name, OperationTypeIds = typeIds });

    private async Task<ExpenseCategoryDtoResponse> CreateCategoryAsync(string name, params Guid[] typeIds)
    {
        var response = await CreateCategoryRawAsync(name, typeIds);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ExpenseCategoryDtoResponse>())!;
    }

    private async Task<ExpenseCategoryDtoResponse> PatchTypesAsync(Guid categoryId, params Guid[] typeIds)
    {
        var response = await Client.PatchAsJsonAsync($"/api/v1/expense-categories/{categoryId}", new { OperationTypeIds = typeIds });
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ExpenseCategoryDtoResponse>())!;
    }

    private async Task<ExpenseCategoryDtoResponse> GetCategoryAsync(Guid id) =>
        (await Client.GetFromJsonAsync<ExpenseCategoryDtoResponse>($"/api/v1/expense-categories/{id}"))!;

    private async Task<Guid> BudgetAsync(Guid currencyId)
    {
        var response = await Client.PostAsJsonAsync("/api/v1/budgets", new { Month = MonthText, CurrencyId = currencyId });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<BudgetDtoResponse>())!.Id;
    }

    private async Task LimitAsync(Guid budgetId, Guid categoryId, string limit) =>
        (await Client.PutAsJsonAsync($"/api/v1/budgets/{budgetId}/limits/{categoryId}", new { Limit = limit })).EnsureSuccessStatusCode();

    private async Task<BudgetExecutionDtoResponse> ExecutionAsync(Guid budgetId) =>
        (await Client.GetFromJsonAsync<BudgetExecutionDtoResponse>($"/api/v1/budgets/{budgetId}/execution"))!;

    private static decimal ActualOf(BudgetExecutionDtoResponse execution, Guid categoryId) =>
        Dec(execution.Categories.Single(c => c.ExpenseCategoryId == categoryId).Actual);

    private async Task<IReadOnlyList<ExpenseCategoryMembership>> MembershipAsync()
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IBudgetAnalyticsSource>().ListCategoryMembershipAsync(CancellationToken.None);
    }

    private async Task<BudgetExecution.BudgetExecutionView> PortExecutionAsync(Guid budgetId)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        var executions = await scope.ServiceProvider.GetRequiredService<IBudgetAnalyticsSource>()
            .ListMonthExecutionsAsync(MonthStart, MonthStart, CancellationToken.None);
        var execution = executions.Single(e => e.BudgetId == new BudgetId(budgetId)).Execution;
        return new BudgetExecution.BudgetExecutionView(
            execution.Categories.ToDictionary(c => c.ExpenseCategoryId, c => c.Actual), execution.UnbudgetedActual);
    }

    [Fact]
    public async Task ParentSelection_CountsTheWholeBranchOnce_InEitherOrder_AndANewChildWithoutEditing()
    {
        await AuthenticateAsync();
        var eur = await Client.CreateCurrencyAsync("EUR");
        var wallet = await Client.CreateWalletAsync(1000m, MonthStart.AddDays(-40), "A", currencyId: eur.Id);
        var drinks = await TypeAsync("Еда и напитки");
        var meat = await TypeAsync("Мясо", drinks);
        var chicken = await TypeAsync("Курица", meat);

        // Children first, then the parent: the parent replaces them; the reverse order gives the same minimal set.
        var food = await CreateCategoryAsync("Еда", meat, chicken, drinks);
        food.OperationTypeIds.Should().Equal(drinks);
        (await PatchTypesAsync(food.Id, drinks, chicken)).OperationTypeIds.Should().Equal(drinks);
        (await GetCategoryAsync(food.Id)).OperationTypeIds.Should().Equal(drinks);

        var budget = await BudgetAsync(eur.Id);
        await LimitAsync(budget, food.Id, "100");
        await Client.CreateOperationReturningIdAsync(wallet.Id, drinks, 10m, MonthStart);
        await Client.CreateOperationReturningIdAsync(wallet.Id, meat, 20m, MonthStart.AddDays(1));
        await Client.CreateOperationReturningIdAsync(wallet.Id, chicken, 30m, MonthStart.AddDays(2));

        var execution = await ExecutionAsync(budget);
        ActualOf(execution, food.Id).Should().Be(60m);
        Dec(execution.Unbudgeted.Actual).Should().Be(0m);
        (await PortExecutionAsync(budget)).Should().Be(new BudgetExecution.BudgetExecutionView(
            new Dictionary<Guid, decimal> { [food.Id] = 60m }, 0m), "the analytics port uses the same resolution");

        // A new child counts without editing the category, in the execution and in the analytics membership.
        var fish = await TypeAsync("Рыба", drinks);
        await Client.CreateOperationReturningIdAsync(wallet.Id, fish, 5m, MonthStart.AddDays(3));
        ActualOf(await ExecutionAsync(budget), food.Id).Should().Be(65m);
        var row = (await MembershipAsync()).Single(m => m.ExpenseCategoryId.Value == food.Id);
        row.OperationTypeIds.Select(t => t.Value).Should().BeEquivalentTo([drinks, meat, chicken, fish]);
        row.SelectedOperationTypeIds.Select(t => t.Value).Should().Equal(drinks);

        // Archiving a node keeps its history in the category.
        (await Client.PostAsync($"{TypesUrl}/{meat}/archive", null)).EnsureSuccessStatusCode();
        ActualOf(await ExecutionAsync(budget), food.Id).Should().Be(65m);
    }

    [Fact]
    public async Task AnExceptionOfAnotherCategory_WinsForItsBranch_EvenWithoutALimit_AndRemovingItReturnsItToTheParent()
    {
        await AuthenticateAsync();
        var eur = await Client.CreateCurrencyAsync("EUR");
        var wallet = await Client.CreateWalletAsync(1000m, MonthStart.AddDays(-40), "A", currencyId: eur.Id);
        var drinks = await TypeAsync("Еда и напитки");
        var meat = await TypeAsync("Мясо", drinks);
        var alcohol = await TypeAsync("Алкоголь", drinks);
        var beer = await TypeAsync("Пиво", alcohol);
        var food = await CreateCategoryAsync("Еда", drinks);
        var booze = await CreateCategoryAsync("Алкоголь", alcohol);

        var conflict = await CreateCategoryRawAsync("Ещё", drinks);
        conflict.StatusCode.Should().Be(HttpStatusCode.Conflict, "one node cannot be assigned to two categories");

        var budget = await BudgetAsync(eur.Id);
        await LimitAsync(budget, food.Id, "100");
        await Client.CreateOperationReturningIdAsync(wallet.Id, meat, 20m, MonthStart);
        await Client.CreateOperationReturningIdAsync(wallet.Id, beer, 4m, MonthStart);
        await Client.CreateOperationReturningIdAsync(wallet.Id, alcohol, 5m, MonthStart);

        var noLimit = await ExecutionAsync(budget);
        ActualOf(noLimit, food.Id).Should().Be(20m);
        Dec(noLimit.Unbudgeted.Actual).Should().Be(9m, "the exception has no limit: «Без бюджета», not the parent");
        Dec(noLimit.Totals.Actual).Should().Be(29m);

        await LimitAsync(budget, booze.Id, "50");
        var withLimit = await ExecutionAsync(budget);
        (ActualOf(withLimit, food.Id), ActualOf(withLimit, booze.Id), Dec(withLimit.Unbudgeted.Actual)).Should().Be((20m, 9m, 0m));

        var usage = await Client.GetFromJsonAsync<JsonElement>($"{TypesUrl}/{beer}/usage");
        usage.GetProperty("budgetCategory").GetProperty("name").GetString().Should().Be("Алкоголь");
        usage = await Client.GetFromJsonAsync<JsonElement>($"{TypesUrl}/{meat}/usage");
        usage.GetProperty("budgetCategory").GetProperty("name").GetString().Should().Be("Еда");

        // Moving the exception out of the branch: the parent never had it; moving back — the exception still wins.
        (await Client.PostAsJsonAsync($"{TypesUrl}/{alcohol}/move", new { ParentId = (Guid?)null, Index = 0 })).EnsureSuccessStatusCode();
        ActualOf(await ExecutionAsync(budget), booze.Id).Should().Be(9m);

        // Removing the exception: the parent's category applies again (the node is back under it).
        (await Client.PostAsJsonAsync($"{TypesUrl}/{alcohol}/move", new { ParentId = drinks, Index = 0 })).EnsureSuccessStatusCode();
        await PatchTypesAsync(booze.Id);
        var removed = await ExecutionAsync(budget);
        (ActualOf(removed, food.Id), ActualOf(removed, booze.Id), Dec(removed.Totals.Actual)).Should().Be((29m, 0m, 29m));
    }

    [Fact]
    public async Task MovingABranchUnderAnotherCategory_ChangesTheInheritance()
    {
        await AuthenticateAsync();
        var eur = await Client.CreateCurrencyAsync("EUR");
        var wallet = await Client.CreateWalletAsync(1000m, MonthStart.AddDays(-40), "A", currencyId: eur.Id);
        var drinks = await TypeAsync("Еда и напитки");
        var home = await TypeAsync("Дом");
        var snacks = await TypeAsync("Снеки", drinks);
        var food = await CreateCategoryAsync("Еда", drinks);
        var house = await CreateCategoryAsync("Дом", home);
        var budget = await BudgetAsync(eur.Id);
        await LimitAsync(budget, food.Id, "100");
        await LimitAsync(budget, house.Id, "100");
        await Client.CreateOperationReturningIdAsync(wallet.Id, snacks, 8m, MonthStart);

        ActualOf(await ExecutionAsync(budget), food.Id).Should().Be(8m);
        (await Client.PostAsJsonAsync($"{TypesUrl}/{snacks}/move", new { ParentId = home, Index = 0 })).EnsureSuccessStatusCode();
        var moved = await ExecutionAsync(budget);
        (ActualOf(moved, food.Id), ActualOf(moved, house.Id), Dec(moved.Totals.Actual)).Should().Be((0m, 8m, 8m));
    }

    [Fact]
    public async Task ANodeMadeRedundantByAMove_IsHiddenInEveryResponse_AndAnotherCategoryCanTakeItAsAnException()
    {
        await AuthenticateAsync();
        var eur = await Client.CreateCurrencyAsync("EUR");
        var wallet = await Client.CreateWalletAsync(1000m, MonthStart.AddDays(-40), "A", currencyId: eur.Id);
        var drinks = await TypeAsync("Еда и напитки");
        var meat = await TypeAsync("Мясо");
        var food = await CreateCategoryAsync("Еда", drinks, meat);
        var budget = await BudgetAsync(eur.Id);
        await LimitAsync(budget, food.Id, "100");
        await Client.CreateOperationReturningIdAsync(wallet.Id, meat, 20m, MonthStart);

        (await Client.PostAsJsonAsync($"{TypesUrl}/{meat}/move", new { ParentId = drinks, Index = 0 })).EnsureSuccessStatusCode();
        (await GetCategoryAsync(food.Id)).OperationTypeIds.Should().Equal(drinks);

        // A rename answers with the same minimal set as GET.
        var renamed = await Client.PatchAsJsonAsync($"/api/v1/expense-categories/{food.Id}", new { Name = "Еда дома" });
        renamed.StatusCode.Should().Be(HttpStatusCode.OK, await renamed.Content.ReadAsStringAsync());
        (await renamed.Content.ReadFromJsonAsync<ExpenseCategoryDtoResponse>())!.OperationTypeIds.Should().Equal(drinks);

        // The hidden row is not an assignment: another category takes the node as an exception of the branch.
        var grill = await CreateCategoryAsync("Гриль", meat);
        grill.OperationTypeIds.Should().Equal(meat);
        (await GetCategoryAsync(food.Id)).OperationTypeIds.Should().Equal(drinks);
        await LimitAsync(budget, grill.Id, "50");
        var execution = await ExecutionAsync(budget);
        (ActualOf(execution, food.Id), ActualOf(execution, grill.Id), Dec(execution.Totals.Actual)).Should().Be((0m, 20m, 20m));

        // Removing the exception returns the branch to the parent — the dropped row is not needed for that.
        await PatchTypesAsync(grill.Id);
        ActualOf(await ExecutionAsync(budget), food.Id).Should().Be(20m);
    }

    /// <summary>
    /// Codex, PR #148: «Еда» holds stale rows of a node and of its child. Another category takes the node: both stale
    /// rows leave «Еда», so the child does not stay an exception of «Еда» inside the transferred branch.
    /// </summary>
    [Fact]
    public async Task TransferringAStaleNode_DropsEveryStaleRowOfTheOldCategory_SoTheWholeBranchMoves()
    {
        await AuthenticateAsync();
        var drinks = await TypeAsync("Еда и напитки");
        var meat = await TypeAsync("Мясо", drinks);
        var chicken = await TypeAsync("Курица", meat);
        var food = await CreateCategoryAsync("Еда", drinks);
        await using (var connection = await Fixture.OpenConnectionAsync())
        {
            foreach (var type in new[] { meat, chicken })
            {
                await using var insert = new NpgsqlCommand(
                    "INSERT INTO budgeting.expense_category_operation_types (expense_category_id, operation_type_id) VALUES (@c, @t)", connection);
                insert.Parameters.AddWithValue("c", food.Id);
                insert.Parameters.AddWithValue("t", type);
                await insert.ExecuteNonQueryAsync();
            }
        }

        var meatCategory = await CreateCategoryAsync("Мясное", meat);

        var rows = new List<(Guid Category, Guid Type)>();
        await using (var connection = await Fixture.OpenConnectionAsync())
        {
            await using var select = new NpgsqlCommand(
                "SELECT expense_category_id, operation_type_id FROM budgeting.expense_category_operation_types", connection);
            await using var reader = await select.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                rows.Add((reader.GetGuid(0), reader.GetGuid(1)));
            }
        }

        rows.Should().BeEquivalentTo([(food.Id, drinks), (meatCategory.Id, meat)]);
    }

    [Fact]
    public async Task Migration_RemovesRedundantDescendantsOfTheSameCategory_AndKeepsExceptionsAndTheExecution()
    {
        await AuthenticateAsync();
        var eur = await Client.CreateCurrencyAsync("EUR");
        var wallet = await Client.CreateWalletAsync(1000m, MonthStart.AddDays(-40), "A", currencyId: eur.Id);
        var drinks = await TypeAsync("Еда и напитки");
        var meat = await TypeAsync("Мясо", drinks);
        var chicken = await TypeAsync("Курица", meat);
        var alcohol = await TypeAsync("Алкоголь", drinks);
        var beer = await TypeAsync("Пиво", alcohol);
        var food = await CreateCategoryAsync("Еда", drinks);
        var booze = await CreateCategoryAsync("Алкоголь", alcohol);
        var budget = await BudgetAsync(eur.Id);
        await LimitAsync(budget, food.Id, "100");
        await LimitAsync(budget, booze.Id, "100");
        await Client.CreateOperationReturningIdAsync(wallet.Id, drinks, 10m, MonthStart);
        await Client.CreateOperationReturningIdAsync(wallet.Id, meat, 20m, MonthStart);
        await Client.CreateOperationReturningIdAsync(wallet.Id, chicken, 30m, MonthStart);
        await Client.CreateOperationReturningIdAsync(wallet.Id, beer, 4m, MonthStart);

        // Old data, as written before #141: descendants listed next to the parent; «Пиво» in «Еда» under the «Алкоголь» exception.
        await using (var connection = await Fixture.OpenConnectionAsync())
        {
            foreach (var (category, type) in new[] { (food.Id, meat), (food.Id, chicken), (food.Id, beer) })
            {
                await using var insert = new NpgsqlCommand(
                    "INSERT INTO budgeting.expense_category_operation_types (expense_category_id, operation_type_id) VALUES (@c, @t)", connection);
                insert.Parameters.AddWithValue("c", category);
                insert.Parameters.AddWithValue("t", type);
                await insert.ExecuteNonQueryAsync();
            }
        }

        var before = await ExecutionAsync(budget);
        (ActualOf(before, food.Id), ActualOf(before, booze.Id)).Should().Be((64m, 0m));
        (await GetCategoryAsync(food.Id)).OperationTypeIds.Should().BeEquivalentTo([drinks, beer], "the API shows the minimal set");

        using (var scope = Fixture.Factory.Services.CreateScope())
        {
            var migrator = scope.ServiceProvider.GetRequiredService<BudgetingDbContext>().Database.GetService<IMigrator>();
            await migrator.MigrateAsync("20261212214409_BudgetSelectionsAndNecessary");
            await migrator.MigrateAsync();
        }

        var rows = new List<(Guid Category, Guid Type)>();
        await using (var connection = await Fixture.OpenConnectionAsync())
        {
            await using var select = new NpgsqlCommand(
                "SELECT expense_category_id, operation_type_id FROM budgeting.expense_category_operation_types", connection);
            await using var reader = await select.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                rows.Add((reader.GetGuid(0), reader.GetGuid(1)));
            }
        }

        rows.Should().BeEquivalentTo([(food.Id, drinks), (food.Id, beer), (booze.Id, alcohol)]);
        var after = await ExecutionAsync(budget);
        (ActualOf(after, food.Id), ActualOf(after, booze.Id), Dec(after.Unbudgeted.Actual)).Should().Be((64m, 0m, 0m));
    }
}

/// <summary>A comparable view of the port's execution (actual by category and «Без бюджета»).</summary>
internal static class BudgetExecution
{
    internal sealed record BudgetExecutionView(IReadOnlyDictionary<Guid, decimal> Actual, decimal Unbudgeted)
    {
        public bool Equals(BudgetExecutionView? other) =>
            other is not null && Unbudgeted == other.Unbudgeted
            && Actual.Count == other.Actual.Count && Actual.All(x => other.Actual.TryGetValue(x.Key, out var v) && v == x.Value);

        public override int GetHashCode() => Unbudgeted.GetHashCode();
    }
}
