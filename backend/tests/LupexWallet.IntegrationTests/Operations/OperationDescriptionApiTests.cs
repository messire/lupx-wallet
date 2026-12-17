using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.MultiCurrency;
using LupexWallet.Operations.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;
using static LupexWallet.IntegrationTests.MultiCurrency.MultiCurrencyWorld;

namespace LupexWallet.IntegrationTests.Operations;

/// <summary>
/// Issue #130: the optional description of an income and an expense — create/edit/clear with and without the field,
/// normalization (trim, blank → null), the 255/256 boundary in characters (code points), PATCH semantics (absent —
/// unchanged, null/"" — cleared), no description for a delta adjustment and a transfer (400), search by a
/// case-insensitive substring before pagination together with the other filters, suggestions scoped to the operation
/// type, the audit of a change, unchanged totals and the additive migration on existing data.
/// </summary>
public sealed class OperationDescriptionApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string DescriptionInvalidType = "https://lupexwallet/errors/operation-description-invalid";
    private const string PreviousMigration = "20261216165019_AddTransferFee";

    private sealed record Page(List<JsonElement> Data, PageMeta Pagination);

    private sealed record PageMeta(string? NextCursor, bool HasMore);

    private sealed record Suggestions(List<string> Data);

    private static JsonObject OperationBody(Guid walletId, Guid typeId, Guid currencyId, decimal amount, DateOnly? date = null) => new()
    {
        ["walletId"] = walletId,
        ["operationTypeId"] = typeId,
        ["currencyId"] = currencyId,
        ["amount"] = amount.ToString(CultureInfo.InvariantCulture),
        ["operationDate"] = (date ?? Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
    };

    private static StringContent Json(JsonNode body) => new(body.ToJsonString(), Encoding.UTF8, "application/json");

    private Task<HttpResponseMessage> PostAsync(JsonObject body) => Client.PostAsync("/api/v1/operations", Json(body));

    private Task<HttpResponseMessage> PatchAsync(Guid id, JsonObject body) => Client.PatchAsync($"/api/v1/operations/{id}", Json(body));

    private async Task<JsonElement> CreateAsync(JsonObject body) => await ReadAsync<JsonElement>(await PostAsync(body), HttpStatusCode.Created);

    private async Task<JsonElement> GetAsync(Guid id) => await ReadAsync<JsonElement>(await Client.GetAsync($"/api/v1/operations/{id}"), HttpStatusCode.OK);

    private static string? DescriptionOf(JsonElement operation) =>
        operation.GetProperty("description").ValueKind == JsonValueKind.Null ? null : operation.GetProperty("description").GetString();

    private static Guid IdOf(JsonElement operation) => operation.GetProperty("id").GetGuid();

    private static JsonObject With(JsonObject body, string? description)
    {
        var copy = (JsonObject)body.DeepClone();
        copy["description"] = description;
        return copy;
    }

    private async Task<long> CountTransactionsAsync()
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        return await connection.CountAsync("SELECT count(*) FROM operations.transactions");
    }

    private async Task<(MultiCurrencyWorld World, McWallet Wallet)> ArrangeAsync()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture);
        var wallet = await world.CreateWalletAsync("Наличные", (world.Eur, 1000m));
        return (world, wallet);
    }

    [Fact]
    public async Task Create_ExpenseAndIncome_WithAndWithoutDescription_NormalizedAndReadBack()
    {
        var (world, wallet) = await ArrangeAsync();
        var expenseBody = OperationBody(wallet.Id, world.ExpenseTypeId, world.Eur, 5m);
        var incomeBody = OperationBody(wallet.Id, world.IncomeTypeId, world.Eur, 50m);

        var withText = await CreateAsync(With(expenseBody, "  Guinness Draught \t"));
        var income = await CreateAsync(With(incomeBody, "Аванс"));
        var absent = await CreateAsync(expenseBody);
        var explicitNull = await CreateAsync(With(expenseBody, null));
        var blank = await CreateAsync(With(expenseBody, "   "));
        var empty = await CreateAsync(With(incomeBody, ""));

        DescriptionOf(withText).Should().Be("Guinness Draught", "whitespace is trimmed at both ends");
        DescriptionOf(income).Should().Be("Аванс");
        foreach (var operation in new[] { absent, explicitNull, blank, empty })
        {
            DescriptionOf(operation).Should().BeNull("absent, null, blank and empty text all mean no description");
        }

        DescriptionOf(await GetAsync(IdOf(withText))).Should().Be("Guinness Draught");
        DescriptionOf(await GetAsync(IdOf(income))).Should().Be("Аванс");
        DescriptionOf(await GetAsync(IdOf(blank))).Should().BeNull();

        await using var connection = await Fixture.OpenConnectionAsync();
        (await connection.CountAsync("SELECT count(*) FROM operations.transactions WHERE description = ''")).Should().Be(0);
        (await connection.CountAsync("SELECT count(*) FROM operations.transactions WHERE description IS NOT NULL")).Should().Be(2);
    }

    [Fact]
    public async Task Create_Length_255CharactersAccepted_256Refused_CountedInCodePoints()
    {
        var (world, wallet) = await ArrangeAsync();
        var body = OperationBody(wallet.Id, world.ExpenseTypeId, world.Eur, 1m);

        var ascii255 = new string('a', 255);
        DescriptionOf(await CreateAsync(With(body, ascii255))).Should().Be(ascii255);
        DescriptionOf(await CreateAsync(With(body, "  " + ascii255 + "  "))).Should().Be(ascii255, "the length is checked after trimming");

        // 255 emoji are 510 UTF-16 code units but 255 characters: accepted (code points, like varchar and the client).
        var emoji255 = string.Concat(Enumerable.Repeat("🍺", 255));
        DescriptionOf(await CreateAsync(With(body, emoji255))).Should().Be(emoji255);

        var before = await CountTransactionsAsync();
        foreach (var tooLong in new[] { new string('a', 256), string.Concat(Enumerable.Repeat("🍺", 256)), new string('я', 300) })
        {
            var problem = await ProblemAsync(await PostAsync(With(body, tooLong)), HttpStatusCode.BadRequest);
            problem.Type.Should().Be(DescriptionInvalidType);
            problem.Detail.Should().Contain("255");
        }

        var notString = (JsonObject)body.DeepClone();
        notString["description"] = 42;
        (await ProblemAsync(await PostAsync(notString), HttpStatusCode.BadRequest)).Type.Should().Be(DescriptionInvalidType);

        (await CountTransactionsAsync()).Should().Be(before, "nothing is written, the text is never cut silently");
        (await world.GetWalletAsync(wallet.Id)).Balance(world.Eur).Should().Be(997m);
    }

    [Fact]
    public async Task Patch_AbsentKeeps_NullAndBlankClear_ValueReplaces_TooLongRefused()
    {
        var (world, wallet) = await ArrangeAsync();
        var body = OperationBody(wallet.Id, world.ExpenseTypeId, world.Eur, 5m);
        var id = IdOf(await CreateAsync(With(body, "Guinness Draught")));

        // An old client sends no field: the description stays, other fields change.
        var amountOnly = (JsonObject)body.DeepClone();
        amountOnly["amount"] = "6";
        var kept = await ReadAsync<JsonElement>(await PatchAsync(id, amountOnly), HttpStatusCode.OK);
        DescriptionOf(kept).Should().Be("Guinness Draught");
        kept.GetProperty("amount").GetProperty("amount").GetString().Should().Be("6");

        DescriptionOf(await ReadAsync<JsonElement>(await PatchAsync(id, With(amountOnly, " Budweiser ")), HttpStatusCode.OK))
            .Should().Be("Budweiser");

        (await ProblemAsync(await PatchAsync(id, With(amountOnly, new string('b', 256))), HttpStatusCode.BadRequest))
            .Type.Should().Be(DescriptionInvalidType);
        DescriptionOf(await GetAsync(id)).Should().Be("Budweiser", "a refused edit changes nothing");

        DescriptionOf(await ReadAsync<JsonElement>(await PatchAsync(id, With(amountOnly, null)), HttpStatusCode.OK)).Should().BeNull();
        DescriptionOf(await GetAsync(id)).Should().BeNull("explicit null clears");

        await PatchAsync(id, With(amountOnly, "x"));
        DescriptionOf(await ReadAsync<JsonElement>(await PatchAsync(id, With(amountOnly, "")), HttpStatusCode.OK)).Should().BeNull();
        await PatchAsync(id, With(amountOnly, "x"));
        DescriptionOf(await ReadAsync<JsonElement>(await PatchAsync(id, With(amountOnly, "  ")), HttpStatusCode.OK)).Should().BeNull();

        // Adding a description to an operation that had none.
        var plain = IdOf(await CreateAsync(body));
        DescriptionOf(await ReadAsync<JsonElement>(await PatchAsync(plain, With(body, "Чайник Bosch")), HttpStatusCode.OK))
            .Should().Be("Чайник Bosch");
        (await world.GetWalletAsync(wallet.Id)).Balance(world.Eur).Should().Be(989m, "the description never touches the balance");
    }

    [Fact]
    public async Task Audit_RecordsTheDescriptionChange()
    {
        var (world, wallet) = await ArrangeAsync();
        var body = OperationBody(wallet.Id, world.ExpenseTypeId, world.Eur, 5m);
        var id = IdOf(await CreateAsync(With(body, "Guinness Draught")));
        await PatchAsync(id, With(body, "Budweiser"));
        await PatchAsync(id, With(body, null));

        var entries = await Client.GetAuditEntriesAsync("Operation", id);
        entries.Single(e => e.Action == "Created").Changes.Should()
            .Contain(c => c.Field == "Description" && c.NewValue == "Guinness Draught");
        var updates = entries.Where(e => e.Action == "Updated").SelectMany(e => e.Changes).Where(c => c.Field == "Description").ToList();
        updates.Should().Contain(c => c.OldValue == "Guinness Draught" && c.NewValue == "Budweiser");
        updates.Should().Contain(c => c.OldValue == "Budweiser" && c.NewValue == null);
    }

    [Fact]
    public async Task DeltaAdjustmentAndTransfer_HaveNoDescription()
    {
        var (world, wallet) = await ArrangeAsync();
        var adjustmentTypeId = await Client.CreateOperationTypeIdAsync("Adjustment", "Поправка");
        var box = await world.CreateWalletAsync("Копилка", (world.Eur, 0m));
        var before = await CountTransactionsAsync();

        var adjustment = OperationBody(wallet.Id, adjustmentTypeId, world.Eur, -5m);
        adjustment["adjustmentMode"] = "Delta";
        (await ProblemAsync(await PostAsync(With(adjustment, "Guinness")), HttpStatusCode.BadRequest)).Type.Should().Be(DescriptionInvalidType);
        DescriptionOf(await CreateAsync(With(adjustment, "  "))).Should().BeNull("a blank description is simply none");

        // An expense with a description cannot become an adjustment while keeping it; clearing it explicitly works.
        var expense = OperationBody(wallet.Id, world.ExpenseTypeId, world.Eur, 5m);
        var id = IdOf(await CreateAsync(With(expense, "Guinness")));
        (await ProblemAsync(await PatchAsync(id, adjustment), HttpStatusCode.BadRequest)).Type.Should().Be(DescriptionInvalidType);
        DescriptionOf(await GetAsync(id)).Should().Be("Guinness");
        var moved = await ReadAsync<JsonElement>(await PatchAsync(id, With(adjustment, null)), HttpStatusCode.OK);
        moved.GetProperty("kind").GetString().Should().Be("DeltaAdjustment");
        DescriptionOf(moved).Should().BeNull();

        // A transfer: a non-blank description is refused (never dropped silently); absent, null or blank — accepted.
        var transfersBefore = await CountTransactionsAsync();
        var transfer = new JsonObject
        {
            ["sourceAccountId"] = wallet.Account(world.Eur).Id,
            ["targetAccountId"] = box.Account(world.Eur).Id,
            ["amount"] = "10",
            ["transferDate"] = Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        };
        var refused = await ProblemAsync(
            await Client.PostAsync("/api/v1/transfers", Json(With(transfer, "Guinness"))), HttpStatusCode.BadRequest);
        refused.Type.Should().Be(DescriptionInvalidType);
        (await CountTransactionsAsync()).Should().Be(transfersBefore);

        foreach (var description in new[] { null, "", "  " })
        {
            var created = await ReadAsync<JsonElement>(
                await Client.PostAsync("/api/v1/transfers", Json(With(transfer, description))), HttpStatusCode.Created);
            DescriptionOf(await GetAsync(created.GetProperty("id").GetGuid())).Should().BeNull();
        }

        (await ReadAsync<JsonElement>(await Client.PostAsync("/api/v1/transfers", Json(transfer)), HttpStatusCode.Created))
            .GetProperty("id").GetGuid().Should().NotBeEmpty();
        _ = before;
    }

    [Fact]
    public async Task Search_FindsCaseInsensitiveSubstring_BeyondTheFirstPage_WithOtherFilters()
    {
        var (world, wallet) = await ArrangeAsync();
        var other = await world.CreateWalletAsync("Карта", (world.Eur, 1000m));
        var beerTypeId = await Client.CreateOperationTypeIdAsync("Expense", "Пиво");

        // The Guinness is the oldest operation: far beyond the first page of the unfiltered list.
        var guinness = IdOf(await CreateAsync(With(OperationBody(wallet.Id, beerTypeId, world.Eur, 4m, Today.AddDays(-6)), "Guinness Draught")));
        var otherGuinness = IdOf(await CreateAsync(With(OperationBody(other.Id, beerTypeId, world.Eur, 4m, Today.AddDays(-5)), "guinness extra stout")));
        var budweiser = IdOf(await CreateAsync(With(OperationBody(wallet.Id, beerTypeId, world.Eur, 3m, Today.AddDays(-5)), "Budweiser")));
        var percent = IdOf(await CreateAsync(With(OperationBody(wallet.Id, world.ExpenseTypeId, world.Eur, 1m, Today.AddDays(-4)), "Скидка 100%_акция")));
        for (var i = 0; i < 12; i++)
        {
            await CreateAsync(OperationBody(wallet.Id, world.ExpenseTypeId, world.Eur, 1m));
        }

        async Task<List<Guid>> SearchAsync(string query, int limit = 5)
        {
            var ids = new List<Guid>();
            string? cursor = null;
            do
            {
                var url = $"/api/v1/operations?limit={limit}&{query}" + (cursor is null ? "" : $"&cursor={Uri.EscapeDataString(cursor)}");
                var page = await ReadAsync<Page>(await Client.GetAsync(url), HttpStatusCode.OK);
                ids.AddRange(page.Data.Select(IdOf));
                cursor = page.Pagination.HasMore ? page.Pagination.NextCursor : null;
            }
            while (cursor is not null);

            return ids;
        }

        var firstPage = await ReadAsync<Page>(await Client.GetAsync("/api/v1/operations?limit=5"), HttpStatusCode.OK);
        firstPage.Data.Select(IdOf).Should().NotContain(guinness, "the Guinness is not on the first page without search");

        var single = await ReadAsync<Page>(await Client.GetAsync("/api/v1/operations?limit=5&search=guinness"), HttpStatusCode.OK);
        single.Data.Select(IdOf).Should().Equal(otherGuinness, guinness);
        single.Pagination.HasMore.Should().BeFalse("the search is applied before the page is cut");

        (await SearchAsync("search=GUINNESS")).Should().Equal(otherGuinness, guinness);
        (await SearchAsync("search=%20Draught%20")).Should().Equal(guinness);
        (await SearchAsync($"search=guinness&walletId={wallet.Id}")).Should().Equal(guinness);
        (await SearchAsync($"search=guinness&walletId={other.Id}")).Should().Equal(otherGuinness);
        (await SearchAsync($"search=guinness&dateFrom={Today.AddDays(-5):yyyy-MM-dd}")).Should().Equal(otherGuinness);
        (await SearchAsync($"search=guinness&operationTypeId={world.ExpenseTypeId}")).Should().BeEmpty();
        (await SearchAsync($"search=e&operationTypeId={beerTypeId}", limit: 1)).Should().BeEquivalentTo(new[] { guinness, otherGuinness, budweiser });
        (await SearchAsync("search=%25")).Should().Equal(new[] { percent }, "the LIKE wildcards are matched literally");
        (await SearchAsync("search=0%25_")).Should().Equal(percent);
        (await SearchAsync("search=_")).Should().Equal(percent);
        (await SearchAsync("search=скидка")).Should().Equal(new[] { percent }, "Cyrillic is case-insensitive too");
        (await SearchAsync("search=%20%20")).Should().Equal(await SearchAsync("kind=Expense"), "a blank search is no filter");
    }

    [Fact]
    public async Task Suggestions_ScopedToTheType_Distinct_FilteredAndOrdered()
    {
        var (world, wallet) = await ArrangeAsync();
        var beerTypeId = await Client.CreateOperationTypeIdAsync("Expense", "Пиво");
        var kitchenTypeId = await Client.CreateOperationTypeIdAsync("Expense", "Кухонная утварь");

        await CreateAsync(With(OperationBody(wallet.Id, beerTypeId, world.Eur, 4m, Today.AddDays(-4)), "Guinness Draught"));
        await CreateAsync(With(OperationBody(wallet.Id, beerTypeId, world.Eur, 3m, Today.AddDays(-3)), "Budweiser"));
        await CreateAsync(With(OperationBody(wallet.Id, beerTypeId, world.Eur, 4m, Today.AddDays(-2)), "GUINNESS DRAUGHT"));
        await CreateAsync(With(OperationBody(wallet.Id, beerTypeId, world.Eur, 3m, Today.AddDays(-1)), "Old Budweiser"));
        var deleted = IdOf(await CreateAsync(With(OperationBody(wallet.Id, beerTypeId, world.Eur, 3m), "Gulden Draak")));
        (await Client.DeleteAsync($"/api/v1/operations/{deleted}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await CreateAsync(OperationBody(wallet.Id, beerTypeId, world.Eur, 3m));
        await CreateAsync(With(OperationBody(wallet.Id, kitchenTypeId, world.Eur, 40m), "Чайник Bosch"));

        async Task<List<string>> SuggestAsync(Guid typeId, string? query = null, int? limit = null)
        {
            var url = $"/api/v1/operations/description-suggestions?operationTypeId={typeId}"
                + (query is null ? "" : $"&query={Uri.EscapeDataString(query)}") + (limit is null ? "" : $"&limit={limit}");
            return (await ReadAsync<Suggestions>(await Client.GetAsync(url), HttpStatusCode.OK)).Data;
        }

        (await SuggestAsync(beerTypeId, "Gu")).Should().Equal("GUINNESS DRAUGHT");
        (await SuggestAsync(beerTypeId, "gu")).Should().Equal(new[] { "GUINNESS DRAUGHT" }, "one spelling per value — the latest used");
        (await SuggestAsync(kitchenTypeId, "Gu")).Should().BeEmpty("a description of another category is not offered");
        (await SuggestAsync(kitchenTypeId, "чай")).Should().Equal("Чайник Bosch");
        (await SuggestAsync(beerTypeId)).Should().Equal("Old Budweiser", "GUINNESS DRAUGHT", "Budweiser");
        (await SuggestAsync(beerTypeId, "bud")).Should().Equal("Budweiser", "Old Budweiser");
        (await SuggestAsync(beerTypeId, "draa")).Should().BeEmpty("a deleted operation is not a source");
        (await SuggestAsync(beerTypeId, limit: 1)).Should().Equal("Old Budweiser");
        (await SuggestAsync(beerTypeId, "%")).Should().BeEmpty();

        var missingType = await Client.GetAsync("/api/v1/operations/description-suggestions?query=Gu");
        missingType.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    /// <summary>
    /// Critic N8: «Расход в счёт фонда» records an expense with a category — it takes the optional description like POST /operations
    /// (trimmed, kept on the operation, suggested later in the category); a too long one is a 400 and nothing is recorded.
    /// </summary>
    [Fact]
    public async Task FundSpending_TakesTheOptionalDescriptionOfItsExpense()
    {
        var (world, wallet) = await ArrangeAsync();
        var fund = await LupexWallet.IntegrationTests.Funds.FundsTestHelpers.CreateFundAsync(Client, world.Eur, 500m, name: "Отпуск");
        async Task<HttpResponseMessage> SpendAsync(string? description) => await Client.PostAsync($"/api/v1/funds/{fund.Id}/spendings", Json(new JsonObject
        {
            ["walletId"] = wallet.Id,
            ["operationTypeId"] = world.ExpenseTypeId,
            ["amount"] = "20",
            ["spendingDate"] = Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["description"] = description,
        }));

        (await SpendAsync("  Билеты в Белград ")).StatusCode.Should().Be(HttpStatusCode.Created);
        (await SpendAsync(new string('ж', 256))).StatusCode.Should().Be(HttpStatusCode.BadRequest, "too long — never cut silently");

        var spendings = (await LupexWallet.IntegrationTests.Funds.FundsTestHelpers.GetFundAsync(Client, fund.Id)).Spendings;
        spendings.Should().ContainSingle("the rejected spending recorded nothing");
        DescriptionOf(await GetAsync(spendings[0].OperationId)).Should().Be("Билеты в Белград");
        var suggestions = await ReadAsync<Suggestions>(
            await Client.GetAsync($"/api/v1/operations/description-suggestions?operationTypeId={world.ExpenseTypeId}&query=Бел"), HttpStatusCode.OK);
        suggestions.Data.Should().Equal("Билеты в Белград");
    }

    /// <summary>
    /// Critic M5: a stored description with the LIKE wildcards or the escape character is suggested by its literal text — «Скидка 50%»
    /// for «50%», «a_b» for «a_b» (never «axb»), «C:\temp» for «\»; the wildcards never match other characters.
    /// </summary>
    [Fact]
    public async Task Suggestions_MatchPercentUnderscoreAndBackslashLiterally()
    {
        var (world, wallet) = await ArrangeAsync();
        var typeId = await Client.CreateOperationTypeIdAsync("Expense", "Покупки");
        await CreateAsync(With(OperationBody(wallet.Id, typeId, world.Eur, 4m, Today.AddDays(-3)), "Скидка 50%"));
        await CreateAsync(With(OperationBody(wallet.Id, typeId, world.Eur, 4m, Today.AddDays(-2)), "a_b"));
        await CreateAsync(With(OperationBody(wallet.Id, typeId, world.Eur, 4m, Today.AddDays(-1)), "axb"));
        await CreateAsync(With(OperationBody(wallet.Id, typeId, world.Eur, 4m), "C:\\temp"));

        async Task<List<string>> SuggestAsync(string query) =>
            (await ReadAsync<Suggestions>(await Client.GetAsync(
                $"/api/v1/operations/description-suggestions?operationTypeId={typeId}&query={Uri.EscapeDataString(query)}"), HttpStatusCode.OK)).Data;

        (await SuggestAsync("50%")).Should().Equal("Скидка 50%");
        (await SuggestAsync("%")).Should().Equal("Скидка 50%");
        (await SuggestAsync("a_b")).Should().Equal(new[] { "a_b" }, "_ is not a wildcard");
        (await SuggestAsync("_")).Should().Equal("a_b");
        (await SuggestAsync("\\")).Should().Equal("C:\\temp");
    }

    [Fact]
    public async Task Descriptions_DoNotChangeCategoryTotalsOrReports()
    {
        var (world, wallet) = await ArrangeAsync();
        var beerTypeId = await Client.CreateOperationTypeIdAsync("Expense", "Пиво");
        var guinness = IdOf(await CreateAsync(OperationBody(wallet.Id, beerTypeId, world.Eur, 4.5m)));
        var budweiser = IdOf(await CreateAsync(OperationBody(wallet.Id, beerTypeId, world.Eur, 3.2m)));

        async Task<string> ReportsAsync()
        {
            var parts = new List<string>();
            foreach (var url in new[]
                     {
                         "/api/v1/reporting/total-amount", "/api/v1/reporting/daily-finance", "/api/v1/reporting/financial-plan",
                         $"/api/v1/wallets/{wallet.Id}",
                     })
            {
                var response = await Client.GetAsync(url);
                parts.Add($"{url} {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
            }

            return string.Join('\n', parts);
        }

        var before = await ReportsAsync();
        var beerBody = OperationBody(wallet.Id, beerTypeId, world.Eur, 4.5m);
        await ReadAsync<JsonElement>(await PatchAsync(guinness, With(beerBody, "Guinness Draught")), HttpStatusCode.OK);
        var budBody = OperationBody(wallet.Id, beerTypeId, world.Eur, 3.2m);
        await ReadAsync<JsonElement>(await PatchAsync(budweiser, With(budBody, "Budweiser")), HttpStatusCode.OK);

        (await ReportsAsync()).Should().Be(before, "a description changes no total, report or balance");

        var category = await ReadAsync<Page>(
            await Client.GetAsync($"/api/v1/operations?operationTypeId={beerTypeId}&limit=100"), HttpStatusCode.OK);
        category.Data.Should().HaveCount(2, "both beers stay in one category");
        category.Data.Select(o => o.GetProperty("operationTypeId").GetGuid()).Should().AllBeEquivalentTo(beerTypeId);
        category.Data.Sum(o => decimal.Parse(o.GetProperty("amount").GetProperty("amount").GetString()!, CultureInfo.InvariantCulture))
            .Should().Be(7.7m);
        category.Data.Select(DescriptionOf).Should().BeEquivalentTo("Guinness Draught", "Budweiser");
    }

    [Fact]
    public async Task Migration_IsAdditive_OldRowsGetNull_DownRefusedWhileDescriptionsExist()
    {
        var (world, wallet) = await ArrangeAsync();
        var oldExpense = await world.ExpenseAsync(wallet.Id, world.Eur, 7m);
        var oldIncome = await world.IncomeAsync(wallet.Id, world.Eur, 70m);

        async Task<string> SnapshotAsync()
        {
            await using var connection = await Fixture.OpenConnectionAsync();
            await using var command = new NpgsqlCommand(
                "SELECT string_agg(format('%s %s %s %s %s %s %s', id, kind, amount, operation_type_id, operation_date, updated_at, deleted_at), E'\\n' ORDER BY id) " +
                "FROM operations.transactions", connection);
            return (string)(await command.ExecuteScalarAsync())!;
        }

        async Task MigrateAsync(string? target = null)
        {
            using var scope = Fixture.Factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<OperationsDbContext>().Database.GetService<IMigrator>().MigrateAsync(target);
        }

        async Task<bool> ColumnExistsAsync()
        {
            await using var connection = await Fixture.OpenConnectionAsync();
            return await connection.CountAsync(
                "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'operations' AND table_name = 'transactions' " +
                "AND column_name = 'description'") == 1;
        }

        var before = await SnapshotAsync();
        try
        {
            await MigrateAsync(PreviousMigration);
            (await ColumnExistsAsync()).Should().BeFalse("Down drops the column when no description exists");
            (await SnapshotAsync()).Should().Be(before);
        }
        finally
        {
            await MigrateAsync();
        }

        (await ColumnExistsAsync()).Should().BeTrue();
        (await SnapshotAsync()).Should().Be(before, "Up adds a nullable column only, no row is updated");
        DescriptionOf(await GetAsync(oldExpense.Id)).Should().BeNull();
        DescriptionOf(await GetAsync(oldIncome.Id)).Should().BeNull();

        // An old record edited by a client without the field stays without a description; with one it gets it.
        var body = OperationBody(wallet.Id, world.ExpenseTypeId, world.Eur, 8m);
        DescriptionOf(await ReadAsync<JsonElement>(await PatchAsync(oldExpense.Id, body), HttpStatusCode.OK)).Should().BeNull();
        DescriptionOf(await ReadAsync<JsonElement>(await PatchAsync(oldExpense.Id, With(body, "Guinness")), HttpStatusCode.OK))
            .Should().Be("Guinness");

        // Down never drops user text: it fails and changes nothing.
        var refused = () => MigrateAsync(PreviousMigration);
        (await refused.Should().ThrowAsync<PostgresException>()).Which.MessageText.Should().Contain("AddOperationDescription");
        (await ColumnExistsAsync()).Should().BeTrue();
        DescriptionOf(await GetAsync(oldExpense.Id)).Should().Be("Guinness");

        // The CHECKs: only an income/expense, never blank.
        await using var db = await Fixture.OpenConnectionAsync();
        async Task<string> RefusedAsync(string sql)
        {
            await using var command = new NpgsqlCommand(sql, db);
            var act = () => command.ExecuteNonQueryAsync();
            return (await act.Should().ThrowAsync<PostgresException>()).Which.ConstraintName!;
        }

        (await RefusedAsync($"UPDATE operations.transactions SET description = '  ' WHERE id = '{oldIncome.Id}'"))
            .Should().Be("ck_transactions_description_not_blank");
        var transfer = await ReadAsync<McTransfer>(
            await world.PostTransferAsync(wallet.Account(world.Eur).Id, 1m, targetWalletId: (await world.CreateWalletAsync("Б", (world.Eur, 0m))).Id,
                targetCurrencyId: world.Eur), HttpStatusCode.Created);
        (await RefusedAsync($"UPDATE operations.transactions SET description = 'x' WHERE id = '{transfer.Id}'"))
            .Should().Be("ck_transactions_description_kind");
    }
}
