using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.ReferenceData;

/// <summary>
/// ADR-0018 (issue #65) на реальной БД через API: дерево типов операций (глубина, &gt;100 узлов, изоляция направлений),
/// перемещение и отказы (цикл, направление, отсутствующий родитель, конкурентные встречные перемещения), архив ветки и
/// восстановление, слияние (операции включая удалённые, планы, дети, бюджетный конфликт с откатом), удаление узла с
/// детьми, фильтр операций по ветке, итоги финансового плана по веткам (пример 200/100).
/// </summary>
public sealed class OperationTypeHierarchyApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string Url = "/api/v1/operation-types";

    private sealed record TypeResponse(
        Guid Id, string Name, string BehaviorKind, bool IsActive, Guid? ParentId, int SortOrder, string? Icon, string? Color);

    private sealed record TreeResponse(List<TypeResponse> Data);

    private DateOnly Today => DateOnly.FromDateTime(Fixture.Factory.Clock.GetUtcNow().UtcDateTime);

    private async Task<HttpResponseMessage> PostTypeAsync(string name, string behavior = "Expense", Guid? parentId = null, string? icon = null, string? color = null) =>
        await Client.PostAsJsonAsync(Url, new { Name = name, BehaviorKind = behavior, ParentId = parentId, Icon = icon, Color = color });

    private async Task<TypeResponse> CreateAsync(string name, Guid? parentId = null, string behavior = "Expense")
    {
        var response = await PostTypeAsync(name, behavior, parentId);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<TypeResponse>())!;
    }

    private async Task<List<TypeResponse>> TreeAsync(string? behavior = null, bool includeInactive = true)
    {
        var url = $"{Url}/tree?includeInactive={includeInactive.ToString().ToLowerInvariant()}" + (behavior is null ? string.Empty : $"&behaviorKind={behavior}");
        return (await Client.GetFromJsonAsync<TreeResponse>(url))!.Data;
    }

    private async Task<TypeResponse> GetAsync(Guid id) => (await TreeAsync()).Single(t => t.Id == id);

    private Task<HttpResponseMessage> MoveAsync(Guid id, Guid? parentId, int index = 0) =>
        Client.PostAsJsonAsync($"{Url}/{id}/move", new { ParentId = parentId, Index = index });

    private async Task<Guid> CreateOperationAsync(Guid walletId, Guid typeId, decimal amount)
    {
        var response = await Client.PostAsJsonAsync("/api/v1/operations", new
        {
            WalletId = walletId,
            CurrencyId = await Client.GetWalletCurrencyIdAsync(walletId),
            OperationTypeId = typeId,
            Amount = amount,
            OperationDate = Today,
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private async Task<JsonElement> GetOperationAsync(Guid id) =>
        await Client.GetFromJsonAsync<JsonElement>($"/api/v1/operations/{id}");

    private async Task<Guid> CreatePlanAsync(Guid typeId, Guid currencyId, string description)
    {
        var response = await Client.PostAsJsonAsync("/api/v1/planned-transactions", new
        {
            OperationTypeId = typeId,
            Amount = "100",
            CurrencyId = currencyId,
            Description = description,
            StartDate = Today.AddDays(10),
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private async Task<long> ScalarAsync(string sql)
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }

    private static async Task<string> ProblemTypeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("type").GetString()!;

    // ---- Дерево ----

    [Fact]
    public async Task Tree_FourLevels_MoreThan100Types_IncomeExpenseIsolated()
    {
        await AuthenticateAsync();
        var food = await CreateAsync("Еда");
        var sweets = await CreateAsync("Сладкое", food.Id);
        var tea = await CreateAsync("К чаю", sweets.Id);
        var cookies = await CreateAsync("Печенье", tea.Id);
        for (var i = 0; i < 105; i++)
        {
            await CreateAsync($"Тип {i:D3}", i % 2 == 0 ? null : food.Id);
        }

        var salary = await CreateAsync("Зарплата", behavior: "Income");

        var expense = await TreeAsync("Expense");
        expense.Should().HaveCount(109, "дерево отдаётся целиком, без лимита 100");
        expense.Single(t => t.Id == cookies.Id).ParentId.Should().Be(tea.Id);
        expense.Should().NotContain(t => t.Id == salary.Id);
        (await TreeAsync("Income")).Select(t => t.Id).Should().Equal(salary.Id);

        // Корни идут первыми, внутри родителя — ручной порядок.
        var firstChild = expense.FindIndex(t => t.ParentId is not null);
        expense.Skip(firstChild).Should().OnlyContain(t => t.ParentId != null);
        var foodChildren = expense.Where(t => t.ParentId == food.Id).Select(t => t.SortOrder).ToList();
        foodChildren.Should().BeInAscendingOrder();

        // Подкатегория дохода под расходом — запрет направления.
        var wrong = await PostTypeAsync("Премия", "Income", food.Id);
        wrong.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Create_NameRules_SiblingsOnly_AppearanceValidated()
    {
        await AuthenticateAsync();
        var food = await CreateAsync("Еда");
        var cafe = await CreateAsync("Кафе");
        await CreateAsync("Десерты", food.Id);

        (await PostTypeAsync("Десерты", parentId: cafe.Id)).StatusCode.Should().Be(HttpStatusCode.Created, "одинаковые имена в разных ветках допустимы");
        var duplicate = await PostTypeAsync(" десерты ", parentId: food.Id);
        duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ProblemTypeAsync(duplicate)).Should().EndWith("reference-data-conflict");
        (await PostTypeAsync("Еда", "Income")).StatusCode.Should().Be(HttpStatusCode.Created, "деревья доходов и расходов независимы");

        (await PostTypeAsync("Иконка", icon: "Bad Icon")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostTypeAsync("Цвет", color: "red")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostTypeAsync("Корректировка-дитя", "DeltaAdjustment", food.Id)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostTypeAsync("Сирота", parentId: Guid.NewGuid())).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var styled = await PostTypeAsync("Транспорт", icon: "bus", color: "#12ab34");
        var body = (await styled.Content.ReadFromJsonAsync<TypeResponse>())!;
        body.Icon.Should().Be("bus");
        body.Color.Should().Be("#12AB34");
    }

    [Fact]
    public async Task Patch_RenamesAndChangesAppearance_ExplicitNullClears()
    {
        await AuthenticateAsync();
        var food = await CreateAsync("Еда");
        await CreateAsync("Кафе");

        var patched = await Client.PatchAsJsonAsync($"{Url}/{food.Id}", new { name = "Продукты", icon = "cart", color = "#FF0000" });
        patched.StatusCode.Should().Be(HttpStatusCode.OK, await patched.Content.ReadAsStringAsync());

        var keep = await Client.PatchAsync($"{Url}/{food.Id}", JsonContent.Create(new { color = (string?)null }));
        var body = (await keep.Content.ReadFromJsonAsync<TypeResponse>())!;
        body.Should().BeEquivalentTo(new { Name = "Продукты", Icon = "cart", Color = (string?)null });

        (await Client.PatchAsJsonAsync($"{Url}/{food.Id}", new { name = "кафе" })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Client.PatchAsJsonAsync($"{Url}/{Guid.NewGuid()}", new { name = "X" })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var audit = await Client.GetFromJsonAsync<JsonElement>($"/api/v1/audit-entries?entityType=OperationType&entityId={food.Id}&limit=50");
        audit.GetProperty("data").EnumerateArray().Select(e => e.GetProperty("action").GetString()).Should().Contain("Updated");
    }

    [Fact]
    public async Task Patch_WithParentId_RenamesAndMovesInOneTransaction_NameCheckedForFinalState()
    {
        await AuthenticateAsync();
        var food = await CreateAsync("Еда");
        var veg = await CreateAsync("Овощи", food.Id);
        var greens = await CreateAsync("Зелень", food.Id);
        var market = await CreateAsync("Рынок");
        var marketVeg = await CreateAsync("Овощи", market.Id);
        await CreateAsync("Фрукты", market.Id);

        // Old name taken at the new parent, new name taken at the old one — only the final state counts.
        var both = await Client.PatchAsJsonAsync($"{Url}/{veg.Id}", new { name = "Зелень", parentId = market.Id, color = "#00ff00" });
        both.StatusCode.Should().Be(HttpStatusCode.OK, await both.Content.ReadAsStringAsync());
        var moved = await GetAsync(veg.Id);
        moved.Should().BeEquivalentTo(new { Name = "Зелень", ParentId = (Guid?)market.Id, Color = "#00FF00" });
        (await TreeAsync("Expense")).Where(t => t.ParentId == market.Id).Select(t => t.Name).Should().Equal("Овощи", "Фрукты", "Зелень");

        // The final name is taken at the new parent: 409, neither the name nor the parent nor the color changed.
        var conflict = await Client.PatchAsJsonAsync($"{Url}/{greens.Id}", new { name = "Фрукты", parentId = market.Id, color = "#0000FF" });
        conflict.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await GetAsync(greens.Id)).Should().BeEquivalentTo(new { Name = "Зелень", ParentId = (Guid?)food.Id, Color = (string?)null });

        // null — to the root; same parent — only the rename; bad/missing/foreign parents are refused.
        var toRoot = await Client.PatchAsJsonAsync($"{Url}/{marketVeg.Id}", new { parentId = (Guid?)null });
        toRoot.StatusCode.Should().Be(HttpStatusCode.OK, await toRoot.Content.ReadAsStringAsync());
        (await GetAsync(marketVeg.Id)).ParentId.Should().BeNull();
        (await Client.PatchAsJsonAsync($"{Url}/{greens.Id}", new { name = "Травы", parentId = food.Id })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetAsync(greens.Id)).Should().BeEquivalentTo(new { Name = "Травы", ParentId = (Guid?)food.Id });
        (await Client.PatchAsJsonAsync($"{Url}/{greens.Id}", new { parentId = "not-a-guid" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Client.PatchAsJsonAsync($"{Url}/{greens.Id}", new { parentId = Guid.NewGuid() })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "родителя нет");
        var income = await CreateAsync("Зарплата", behavior: "Income");
        (await Client.PatchAsJsonAsync($"{Url}/{greens.Id}", new { parentId = income.Id })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Client.PatchAsJsonAsync($"{Url}/{food.Id}", new { parentId = greens.Id })).StatusCode.Should().Be(HttpStatusCode.Conflict, "цикл");

        var audit = await Client.GetFromJsonAsync<JsonElement>($"/api/v1/audit-entries?entityType=OperationType&entityId={veg.Id}&limit=50");
        audit.GetProperty("data").EnumerateArray().Select(e => e.GetProperty("action").GetString()).Should().Contain(["Updated", "Moved"]);
    }

    // ---- Перемещение ----

    [Fact]
    public async Task Move_Branch_KeepsIdsAndFacts_RejectsCycleDirectionAndMissingParent()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 1000m);
        var food = await CreateAsync("Еда");
        var sweets = await CreateAsync("Сладкое", food.Id);
        var tea = await CreateAsync("К чаю", sweets.Id);
        var cafe = await CreateAsync("Кафе");
        var salary = await CreateAsync("Зарплата", behavior: "Income");
        var operationId = await CreateOperationAsync(wallet.Id, tea.Id, 20m);
        var before = await GetOperationAsync(operationId);

        var moved = await MoveAsync(sweets.Id, cafe.Id);
        moved.StatusCode.Should().Be(HttpStatusCode.OK, await moved.Content.ReadAsStringAsync());

        (await GetAsync(sweets.Id)).ParentId.Should().Be(cafe.Id);
        (await GetAsync(tea.Id)).ParentId.Should().Be(sweets.Id, "ветка переезжает целиком");
        var after = await GetOperationAsync(operationId);
        after.GetRawText().Should().Be(before.GetRawText(), "перенос не меняет факты и ссылки операций");

        (await MoveAsync(cafe.Id, tea.Id)).StatusCode.Should().Be(HttpStatusCode.Conflict, "цикл: родитель — потомок");
        (await MoveAsync(cafe.Id, cafe.Id)).StatusCode.Should().Be(HttpStatusCode.Conflict, "ссылка на себя");
        (await MoveAsync(cafe.Id, salary.Id)).StatusCode.Should().Be(HttpStatusCode.BadRequest, "другое направление");
        (await MoveAsync(cafe.Id, Guid.NewGuid())).StatusCode.Should().Be(HttpStatusCode.BadRequest, "родителя нет");
        (await MoveAsync(Guid.NewGuid(), null)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var toRoot = await MoveAsync(sweets.Id, null, 0);
        toRoot.StatusCode.Should().Be(HttpStatusCode.OK);
        var roots = (await TreeAsync("Expense")).Where(t => t.ParentId is null).Select(t => t.Id).ToList();
        roots.First().Should().Be(sweets.Id);

        var audit = await Client.GetFromJsonAsync<JsonElement>($"/api/v1/audit-entries?entityType=OperationType&entityId={sweets.Id}&limit=50");
        audit.GetProperty("data").EnumerateArray().Count(e => e.GetProperty("action").GetString() == "Moved").Should().Be(2);
    }

    [Fact]
    public async Task Move_ConcurrentOppositeMoves_NeverCreateCycle()
    {
        await AuthenticateAsync();
        for (var round = 0; round < 5; round++)
        {
            var a = await CreateAsync($"A{round}");
            var b = await CreateAsync($"B{round}");

            using var clientA = Fixture.Factory.CreateClient();
            using var clientB = Fixture.Factory.CreateClient();
            clientA.DefaultRequestHeaders.Authorization = Client.DefaultRequestHeaders.Authorization;
            clientB.DefaultRequestHeaders.Authorization = Client.DefaultRequestHeaders.Authorization;

            var results = await Task.WhenAll(
                clientA.PostAsJsonAsync($"{Url}/{a.Id}/move", new { ParentId = b.Id, Index = 0 }),
                clientB.PostAsJsonAsync($"{Url}/{b.Id}/move", new { ParentId = a.Id, Index = 0 }));

            results.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1, "ровно одно перемещение побеждает");
            results.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(1, "второе видит зафиксированное состояние и отклоняется");

            var aNow = await GetAsync(a.Id);
            var bNow = await GetAsync(b.Id);
            (aNow.ParentId == b.Id && bNow.ParentId == a.Id).Should().BeFalse("цикла нет");
            (aNow.ParentId is null || bNow.ParentId is null).Should().BeTrue();
        }

        (await ScalarAsync("""
            WITH RECURSIVE up(start_id, id, depth) AS (
              SELECT id, parent_id, 1 FROM reference_data.operation_types WHERE parent_id IS NOT NULL
              UNION ALL
              SELECT up.start_id, t.parent_id, up.depth + 1 FROM up JOIN reference_data.operation_types t ON t.id = up.id
              WHERE t.parent_id IS NOT NULL AND up.depth < 50)
            SELECT count(*) FROM up WHERE id = start_id
            """)).Should().Be(0);
    }

    // ---- Архив и восстановление ----

    [Fact]
    public async Task Archive_Branch_WithPreview_ThenRestoreAncestorsAndOptionallyDescendants()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync();
        var food = await CreateAsync("Еда");
        var sweets = await CreateAsync("Сладкое", food.Id);
        var tea = await CreateAsync("К чаю", sweets.Id);
        var old = await CreateAsync("Старое", food.Id);
        (await Client.PostAsync($"{Url}/{old.Id}/archive", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        var planId = await CreatePlanAsync(tea.Id, wallet.CurrencyId, "Чай на месяц");

        var preview = await Client.GetFromJsonAsync<JsonElement>($"{Url}/{food.Id}/archive-preview");
        preview.GetProperty("nodes").EnumerateArray().Select(n => n.GetProperty("path").GetString())
            .Should().BeEquivalentTo(["Еда", "Еда / Сладкое", "Еда / Сладкое / К чаю"]);
        preview.GetProperty("activePlanCount").GetInt32().Should().Be(1);
        preview.GetProperty("plans")[0].GetProperty("id").GetGuid().Should().Be(planId);
        preview.GetProperty("plans")[0].GetProperty("name").GetString().Should().Be("Чай на месяц");

        var archive = await Client.PostAsync($"{Url}/{food.Id}/archive", null);
        archive.StatusCode.Should().Be(HttpStatusCode.OK);
        (await archive.Content.ReadFromJsonAsync<List<TypeResponse>>())!.Select(t => t.Id)
            .Should().BeEquivalentTo([food.Id, sweets.Id, tea.Id], "ранее архивный узел не входит");
        (await TreeAsync("Expense", includeInactive: false)).Should().BeEmpty();

        var plan = await Client.GetFromJsonAsync<JsonElement>($"/api/v1/planned-transactions/{planId}");
        plan.GetProperty("status").GetString().Should().Be("Active", "план не меняется молча");

        var restored = await Client.PostAsJsonAsync($"{Url}/{sweets.Id}/restore", new { IncludeDescendants = false });
        restored.StatusCode.Should().Be(HttpStatusCode.OK);
        (await restored.Content.ReadFromJsonAsync<List<TypeResponse>>())!.Select(t => t.Id).Should().Equal(food.Id, sweets.Id);
        (await GetAsync(tea.Id)).IsActive.Should().BeFalse();
        (await GetAsync(old.Id)).IsActive.Should().BeFalse("несвязанный архивный тип не восстанавливается");

        (await Client.PostAsJsonAsync($"{Url}/{sweets.Id}/restore", new { IncludeDescendants = true })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetAsync(tea.Id)).IsActive.Should().BeTrue();

        // Конфликт имени при восстановлении.
        await CreateAsync("старое", food.Id);
        (await Client.PostAsJsonAsync($"{Url}/{old.Id}/restore", new { IncludeDescendants = false })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Архивный родитель не принимает новых детей.
        (await Client.PostAsync($"{Url}/{tea.Id}/deactivate", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await PostTypeAsync("Новый", parentId: tea.Id)).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Delete_WithChildren_Conflict_LeafWithoutReferences_Deleted()
    {
        await AuthenticateAsync();
        var food = await CreateAsync("Еда");
        var sweets = await CreateAsync("Сладкое", food.Id);

        var response = await Client.DeleteAsync($"{Url}/{food.Id}");
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);

        (await Client.DeleteAsync($"{Url}/{sweets.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Client.DeleteAsync($"{Url}/{food.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Usage_CountsOperationsPlansChildrenAndBudget()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 1000m);
        var food = await CreateAsync("Еда");
        await CreateAsync("Сладкое", food.Id);
        var archivedChild = await CreateAsync("Старое", food.Id);
        await Client.PostAsync($"{Url}/{archivedChild.Id}/archive", null);
        await CreateOperationAsync(wallet.Id, food.Id, 10m);
        var deleted = await CreateOperationAsync(wallet.Id, food.Id, 5m);
        (await Client.DeleteAsync($"/api/v1/operations/{deleted}")).EnsureSuccessStatusCode();
        await CreatePlanAsync(food.Id, wallet.CurrencyId, "План");
        var category = await Client.PostAsJsonAsync("/api/v1/expense-categories", new { Name = "Жизнь", OperationTypeIds = new[] { food.Id } });
        category.EnsureSuccessStatusCode();

        var usage = await Client.GetFromJsonAsync<JsonElement>($"{Url}/{food.Id}/usage");

        usage.GetProperty("operationCount").GetInt32().Should().Be(1);
        usage.GetProperty("deletedOperationCount").GetInt32().Should().Be(1);
        usage.GetProperty("planCount").GetInt32().Should().Be(1);
        usage.GetProperty("activePlanCount").GetInt32().Should().Be(1);
        usage.GetProperty("childCount").GetInt32().Should().Be(2);
        usage.GetProperty("activeChildCount").GetInt32().Should().Be(1);
        usage.GetProperty("budgetCategory").GetProperty("name").GetString().Should().Be("Жизнь");
    }

    // ---- Слияние ----

    [Fact]
    public async Task Merge_RepointsOperationsIncludingDeleted_AndPlans_MovesChildren_ArchivesSource_Audits()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 1000m);
        var source = await CreateAsync("Продукты");
        var milk = await CreateAsync("Молоко", source.Id);
        var target = await CreateAsync("Еда");
        var bread = await CreateAsync("Хлеб", target.Id);
        var op1 = await CreateOperationAsync(wallet.Id, source.Id, 30m);
        var op2 = await CreateOperationAsync(wallet.Id, source.Id, 20m);
        (await Client.DeleteAsync($"/api/v1/operations/{op2}")).EnsureSuccessStatusCode();
        var milkOp = await CreateOperationAsync(wallet.Id, milk.Id, 7m);
        var planId = await CreatePlanAsync(source.Id, wallet.CurrencyId, "Закупка");
        var balanceBefore = await ScalarAsync($"SELECT (current_balance_amount * 100)::bigint FROM wallets.accounts WHERE id = '{wallet.Id}'");

        var preview = await Client.GetFromJsonAsync<JsonElement>($"{Url}/{source.Id}/merge-preview?targetId={target.Id}");
        preview.GetProperty("canMerge").GetBoolean().Should().BeTrue(preview.GetRawText());
        preview.GetProperty("operationCount").GetInt32().Should().Be(1);
        preview.GetProperty("deletedOperationCount").GetInt32().Should().Be(1);
        preview.GetProperty("planCount").GetInt32().Should().Be(1);
        preview.GetProperty("movedChildren").EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).Should().Equal(milk.Id);
        preview.GetProperty("budget").GetProperty("conflict").GetBoolean().Should().BeFalse();

        var merge = await Client.PostAsJsonAsync($"{Url}/{source.Id}/merge", new { TargetId = target.Id });
        merge.StatusCode.Should().Be(HttpStatusCode.OK, await merge.Content.ReadAsStringAsync());
        var result = await merge.Content.ReadFromJsonAsync<JsonElement>();
        result.GetProperty("movedOperations").GetInt32().Should().Be(2, "включая мягко удалённую");
        result.GetProperty("movedPlans").GetInt32().Should().Be(1);
        result.GetProperty("movedChildren").GetInt32().Should().Be(1);
        result.GetProperty("archivedSource").GetProperty("isActive").GetBoolean().Should().BeFalse();

        (await GetOperationAsync(op1)).GetProperty("operationTypeId").GetGuid().Should().Be(target.Id);
        (await ScalarAsync($"SELECT count(*) FROM operations.transactions WHERE operation_type_id = '{source.Id}'")).Should().Be(0);
        (await ScalarAsync($"SELECT count(*) FROM operations.transactions WHERE id = '{op2}' AND operation_type_id = '{target.Id}' AND deleted_at IS NOT NULL")).Should().Be(1);
        (await GetOperationAsync(milkOp)).GetProperty("operationTypeId").GetGuid().Should().Be(milk.Id, "операции детей не переносятся");
        (await Client.GetFromJsonAsync<JsonElement>($"/api/v1/planned-transactions/{planId}")).GetProperty("operationTypeId").GetGuid().Should().Be(target.Id);
        (await ScalarAsync($"SELECT (current_balance_amount * 100)::bigint FROM wallets.accounts WHERE id = '{wallet.Id}'")).Should().Be(balanceBefore);

        var tree = await TreeAsync("Expense");
        tree.Where(t => t.ParentId == target.Id).Select(t => t.Id).Should().Equal(bread.Id, milk.Id);
        tree.Single(t => t.Id == source.Id).IsActive.Should().BeFalse("источник архивируется, не удаляется");

        var audit = await Client.GetFromJsonAsync<JsonElement>($"/api/v1/audit-entries?entityType=OperationType&entityId={source.Id}&limit=50");
        var merged = audit.GetProperty("data").EnumerateArray().Single(e => e.GetProperty("action").GetString() == "Merged");
        var fields = merged.GetProperty("changes").EnumerateArray()
            .ToDictionary(c => c.GetProperty("field").GetString()!, c => c.GetProperty("newValue").GetString());
        fields["MergedIntoId"].Should().Be(target.Id.ToString());
        fields["MovedOperations"].Should().Be("2");
        fields["MovedPlans"].Should().Be("1");
        fields["MovedChildren"].Should().Be("1");
    }

    [Fact]
    public async Task Merge_IntoDirectParent_ChildNamedLikeSource_Succeeds()
    {
        // Food / Food: the source's child has the source's name; after the merge it is the parent's child and the
        // archived source must not collide with it under the active-siblings unique index.
        await AuthenticateAsync();
        var parent = await CreateAsync("Расходы");
        var source = await CreateAsync("Еда", parent.Id);
        var sameNamedChild = await CreateAsync("Еда", source.Id);

        var preview = await Client.GetFromJsonAsync<JsonElement>($"{Url}/{source.Id}/merge-preview?targetId={parent.Id}");
        preview.GetProperty("canMerge").GetBoolean().Should().BeTrue(preview.GetRawText());

        var merge = await Client.PostAsJsonAsync($"{Url}/{source.Id}/merge", new { TargetId = parent.Id });
        merge.StatusCode.Should().Be(HttpStatusCode.OK, await merge.Content.ReadAsStringAsync());

        var tree = await TreeAsync("Expense");
        tree.Single(t => t.Id == sameNamedChild.Id).ParentId.Should().Be(parent.Id);
        tree.Single(t => t.Id == sameNamedChild.Id).IsActive.Should().BeTrue();
        tree.Single(t => t.Id == source.Id).IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task Merge_Rejections_SelfDescendantInactiveTargetOtherDirection()
    {
        await AuthenticateAsync();
        var a = await CreateAsync("A");
        var child = await CreateAsync("A1", a.Id);
        var archived = await CreateAsync("Архив");
        await Client.PostAsync($"{Url}/{archived.Id}/archive", null);
        var income = await CreateAsync("Доход", behavior: "Income");

        (await Client.PostAsJsonAsync($"{Url}/{a.Id}/merge", new { TargetId = a.Id })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Client.PostAsJsonAsync($"{Url}/{a.Id}/merge", new { TargetId = child.Id })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Client.PostAsJsonAsync($"{Url}/{a.Id}/merge", new { TargetId = archived.Id })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Client.PostAsJsonAsync($"{Url}/{a.Id}/merge", new { TargetId = income.Id })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Client.PostAsJsonAsync($"{Url}/{a.Id}/merge", new { TargetId = Guid.NewGuid() })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var preview = await Client.GetFromJsonAsync<JsonElement>($"{Url}/{a.Id}/merge-preview?targetId={child.Id}");
        preview.GetProperty("canMerge").GetBoolean().Should().BeFalse();
        preview.GetProperty("blockingReasons").GetArrayLength().Should().BeGreaterThan(0);
        (await GetAsync(a.Id)).IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task Merge_BudgetConflictOrChildNameConflict_RejectedWithoutAnyChange()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 1000m);
        var source = await CreateAsync("Продукты");
        var sourceChild = await CreateAsync("Общее", source.Id);
        var target = await CreateAsync("Еда");
        var op = await CreateOperationAsync(wallet.Id, source.Id, 30m);
        var planId = await CreatePlanAsync(source.Id, wallet.CurrencyId, "План");
        (await Client.PostAsJsonAsync("/api/v1/expense-categories", new { Name = "Бюджет", OperationTypeIds = new[] { source.Id } }))
            .EnsureSuccessStatusCode();

        var preview = await Client.GetFromJsonAsync<JsonElement>($"{Url}/{source.Id}/merge-preview?targetId={target.Id}");
        preview.GetProperty("budget").GetProperty("conflict").GetBoolean().Should().BeTrue();
        preview.GetProperty("canMerge").GetBoolean().Should().BeFalse();

        var rejected = await Client.PostAsJsonAsync($"{Url}/{source.Id}/merge", new { TargetId = target.Id });
        rejected.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await rejected.Content.ReadAsStringAsync()).Should().Contain("Бюджет");

        (await GetOperationAsync(op)).GetProperty("operationTypeId").GetGuid().Should().Be(source.Id);
        (await Client.GetFromJsonAsync<JsonElement>($"/api/v1/planned-transactions/{planId}")).GetProperty("operationTypeId").GetGuid().Should().Be(source.Id);
        (await GetAsync(source.Id)).IsActive.Should().BeTrue();
        (await GetAsync(sourceChild.Id)).ParentId.Should().Be(source.Id);

        // Цель в той же категории — бюджетного конфликта нет, но конфликт имён детей — тоже отказ без изменений.
        var other = await CreateAsync("Еда-2");
        await CreateAsync("общее", other.Id);
        var categories = await Client.GetFromJsonAsync<JsonElement>("/api/v1/expense-categories");
        var categoryId = categories.GetProperty("data")[0].GetProperty("id").GetGuid();
        (await Client.PatchAsJsonAsync($"/api/v1/expense-categories/{categoryId}", new { OperationTypeIds = new[] { source.Id, other.Id } }))
            .EnsureSuccessStatusCode();

        var nameConflict = await Client.PostAsJsonAsync($"{Url}/{source.Id}/merge", new { TargetId = other.Id });
        nameConflict.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await GetOperationAsync(op)).GetProperty("operationTypeId").GetGuid().Should().Be(source.Id);
        (await ScalarAsync("SELECT count(*) FROM audit.audit_entries WHERE action = 'Merged'")).Should().Be(0);
    }

    // ---- Потребители: фильтр операций и финансовый план ----

    [Fact]
    public async Task Operations_FilterByBranch_AndFinancialPlanTypeBranches_200_100()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 5000m);
        var food = await CreateAsync("Еда");
        var sweets = await CreateAsync("Сладкое", food.Id);
        var tea = await CreateAsync("К чаю", sweets.Id);
        var iceCream = await CreateAsync("Мороженое", sweets.Id);
        var other = await CreateAsync("Транспорт");
        await CreateOperationAsync(wallet.Id, food.Id, 100m);
        await CreateOperationAsync(wallet.Id, sweets.Id, 50m);
        await CreateOperationAsync(wallet.Id, tea.Id, 20m);
        await CreateOperationAsync(wallet.Id, iceCream.Id, 30m);
        await CreateOperationAsync(wallet.Id, other.Id, 1m);
        await Client.PostAsync($"{Url}/{iceCream.Id}/archive", null);

        async Task<int> CountAsync(string query) =>
            (await Client.GetFromJsonAsync<JsonElement>($"/api/v1/operations?limit=100&{query}")).GetProperty("data").GetArrayLength();

        (await CountAsync($"operationTypeId={sweets.Id}")).Should().Be(1, "собственные операции узла");
        (await CountAsync($"operationTypeId={sweets.Id}&includeTypeDescendants=true")).Should().Be(3, "вся ветка, включая архивный тип");
        (await CountAsync($"operationTypeId={food.Id}&includeTypeDescendants=true")).Should().Be(4);

        var plan = await Client.GetFromJsonAsync<JsonElement>("/api/v1/reporting/financial-plan");
        var branches = plan.GetProperty("typeBranches").EnumerateArray()
            .ToDictionary(b => b.GetProperty("operationTypeId").GetGuid());
        static decimal Amount(JsonElement e) => decimal.Parse(e.GetProperty("amount").GetString()!, CultureInfo.InvariantCulture);
        Amount(branches[food.Id].GetProperty("own")).Should().Be(100m);
        Amount(branches[food.Id].GetProperty("branch")).Should().Be(200m);
        Amount(branches[sweets.Id].GetProperty("own")).Should().Be(50m);
        Amount(branches[sweets.Id].GetProperty("branch")).Should().Be(100m);
        branches[sweets.Id].GetProperty("parentId").GetGuid().Should().Be(food.Id);
        Amount(branches[iceCream.Id].GetProperty("branch")).Should().Be(30m);
        branches.Values.Where(b => b.GetProperty("parentId").ValueKind == JsonValueKind.Null).Sum(b => Amount(b.GetProperty("branch")))
            .Should().Be(201m, "общий расход 200 + 1, не 350");
        branches[food.Id].GetProperty("direction").GetString().Should().Be("Expense");

        // Перемещение меняет группировку, но не факты.
        (await MoveAsync(sweets.Id, other.Id)).StatusCode.Should().Be(HttpStatusCode.OK);
        var after = (await Client.GetFromJsonAsync<JsonElement>("/api/v1/reporting/financial-plan")).GetProperty("typeBranches").EnumerateArray()
            .ToDictionary(b => b.GetProperty("operationTypeId").GetGuid());
        Amount(after[food.Id].GetProperty("branch")).Should().Be(100m);
        Amount(after[other.Id].GetProperty("branch")).Should().Be(101m);
        Amount(plan.GetProperty("totals").GetProperty("actual").GetProperty("expense"))
            .Should().Be(Amount((await Client.GetFromJsonAsync<JsonElement>("/api/v1/reporting/financial-plan")).GetProperty("totals").GetProperty("actual").GetProperty("expense")));
    }
}
