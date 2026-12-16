using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.Reporting;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Planning;

/// <summary>
/// R5 (issue #81, ADR-0020 §5–6; #115): the plan/fact matrix of a saved plan through the real API — a 12-month plan, carried
/// balances, 6 000 income / 4 600 assigned → 1 400 unallocated (not cash), one-off and goal payments only in their months,
/// plan vs fact vs forecast against the current version (no baseline, `revision` ignored) and errors, cash gap and FX, reconciliation of freeEnd with the main
/// page and the rest for life, archive and the return to the previous projection; every response against openapi.yaml.
/// </summary>
public sealed class FinancialPlanMatrixApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly AccountingStart = new(2025, 1, 1);

    private static decimal Amount(JsonElement value) => decimal.Parse(
        value.ValueKind == JsonValueKind.Object ? value.GetProperty("amount").GetString()! : value.GetString()!, CultureInfo.InvariantCulture);

    private static decimal? Nullable(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : Amount(value);

    private void Today(int year, int month, int day) =>
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(year, month, day, 10, 0, 0, TimeSpan.Zero));

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(expected, text);
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<JsonElement> PlanAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var body = await ReadAsync(response, expected);
        FinancialPlanContract.Create().ValidateSavedPlan(body);
        return body;
    }

    private static Guid Id(JsonElement plan) => plan.GetProperty("id").GetGuid();

    private static int Version(JsonElement plan) => plan.GetProperty("version").GetInt32();

    private async Task<JsonElement> MatrixAsync(Guid id, int? revision = null)
    {
        var body = await ReadAsync(
            await Client.GetAsync($"/api/v1/reporting/financial-plans/{id}/matrix" + (revision is { } r ? $"?revision={r}" : "")), HttpStatusCode.OK);
        FinancialPlanContract.Create().ValidateSavedPlanMatrix(body);
        return body;
    }

    private async Task<JsonElement> DailyAsync() =>
        await ReadAsync(await Client.GetAsync("/api/v1/reporting/daily-finance"), HttpStatusCode.OK);

    private async Task<Guid> PlannedAsync(Guid typeId, Guid currencyId, DateOnly start, decimal amount, bool monthly = true, Guid? walletId = null)
    {
        var response = await Client.PostAsJsonAsync("/api/v1/planned-transactions", new
        {
            OperationTypeId = typeId,
            Amount = amount.ToString(CultureInfo.InvariantCulture),
            CurrencyId = currencyId,
            WalletId = walletId,
            StartDate = start,
            Recurrence = monthly ? new { Frequency = "Monthly", Interval = 1 } : null,
        });
        return (await ReadAsync(response, HttpStatusCode.Created)).GetProperty("id").GetGuid();
    }

    private static object Link(string kind, Guid sourceId) => new { Kind = kind, SourceId = sourceId };

    private static object Everyday(decimal amount, string name, params Guid[] types) =>
        new { Kind = "Everyday", Name = name, Amount = amount.ToString(CultureInfo.InvariantCulture), OperationTypeIds = types };

    private static JsonElement Month(JsonElement matrix, string month) =>
        matrix.GetProperty("months").EnumerateArray().Single(m => m.GetProperty("month").GetString() == month);

    private static JsonElement Item(JsonElement month, Guid sourceId) =>
        month.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("sourceId").GetGuid() == sourceId);

    private sealed record Setup(Guid Usd, Guid WalletId, Guid Salary, Guid Rent, Guid Utilities, Guid Food, Guid SalaryType, Guid FoodType, Guid ClothesType);

    /// <summary>10 000 USD; salary 6 000 on the 5th (from 5 Dec, wallet set), rent 1 500 on the 10th and utilities 1 100 on the 20th from January.</summary>
    private async Task<Setup> ArrangeAsync()
    {
        Today(2026, 12, 12);
        await AuthenticateAsync();
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        var wallet = await Client.CreateWalletAsync(10000m, AccountingStart, "Основной", currencyId: usd);
        var salaryType = await Client.CreateOperationTypeIdAsync("Income", "Зарплата");
        var rentType = await Client.CreateOperationTypeIdAsync("Expense", "Аренда");
        var utilitiesType = await Client.CreateOperationTypeIdAsync("Expense", "Коммуналка");
        var foodType = await Client.CreateOperationTypeIdAsync("Expense", "Продукты");
        var clothesType = await Client.CreateOperationTypeIdAsync("Expense", "Одежда");
        var salary = await PlannedAsync(salaryType, usd, new DateOnly(2026, 12, 5), 6000m, walletId: wallet.Id);
        var rent = await PlannedAsync(rentType, usd, new DateOnly(2027, 1, 10), 1500m);
        var utilities = await PlannedAsync(utilitiesType, usd, new DateOnly(2027, 1, 20), 1100m);
        return new Setup(usd, wallet.Id, salary, rent, utilities, Guid.Empty, salaryType, foodType, clothesType);
    }

    private async Task<JsonElement> CreatePlanAsync(Setup setup, DateOnly from, DateOnly to)
    {
        var plan = await PlanAsync(await Client.PostAsJsonAsync("/api/v1/financial-plans", new
        {
            Name = "Годовой", From = from, To = to, CurrencyId = setup.Usd, Scope = "SpendableIncluded",
        }), HttpStatusCode.Created);
        return await PlanAsync(await Client.PutAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}/template", new
        {
            Version = Version(plan),
            Entries = new[]
            {
                Link("PlannedTransaction", setup.Salary), Link("PlannedTransaction", setup.Rent), Link("PlannedTransaction", setup.Utilities),
                Everyday(2000m, "Еда", setup.FoodType),
            },
        }));
    }

    [Fact]
    public async Task Twelve_months_carry_balances_show_1400_unallocated_and_the_current_month_matches_the_main_page()
    {
        var setup = await ArrangeAsync();
        var plan = await CreatePlanAsync(setup, new DateOnly(2026, 12, 1), new DateOnly(2027, 11, 30));
        // The salary of 5 December is executed: the fact of the month.
        (await Client.PostAsync($"/api/v1/planned-transactions/{setup.Salary}/occurrences/2026-12-05/execute", null)).EnsureSuccessStatusCode();

        var matrix = await MatrixAsync(Id(plan));

        var months = matrix.GetProperty("months").EnumerateArray().ToList();
        months.Should().HaveCount(12);
        months.Select(m => m.GetProperty("month").GetString()).Should().StartWith("2026-12").And.EndWith("2027-11");
        for (var i = 0; i + 1 < months.Count; i++)
        {
            foreach (var balance in new[] { "cash", "reserved", "free" })
            {
                Nullable(months[i + 1].GetProperty("opening").GetProperty(balance))
                    .Should().Be(Nullable(months[i].GetProperty("closing").GetProperty(balance)), $"{months[i + 1].GetProperty("month")} {balance}");
            }
        }

        var january = Month(matrix, "2027-01");
        Amount(january.GetProperty("income").GetProperty("planned")).Should().Be(6000m);
        Amount(january.GetProperty("effectiveAssigned")).Should().Be(4600m);
        Amount(january.GetProperty("expense").GetProperty("planned")).Should().Be(4600m);
        Amount(january.GetProperty("unallocated")).Should().Be(1400m);
        // Unallocated is not cash: cash grows by 6000 − 1500 − 1100 − 2000 = 1400 here only because nothing is reserved, and the
        // closing cash itself is far from 1 400.
        Amount(january.GetProperty("closing").GetProperty("cash")).Should().NotBe(1400m);
        Amount(january.GetProperty("closing").GetProperty("reserved")).Should().Be(0m);

        var december = Month(matrix, "2026-12");
        december.GetProperty("timeframe").GetString().Should().Be("Current");
        var salary = Item(december, setup.Salary);
        Amount(salary.GetProperty("amounts").GetProperty("actual")).Should().Be(6000m);
        salary.GetProperty("details").EnumerateArray().Should().Contain(d =>
            d.GetProperty("type").GetString() == "Execution" && d.GetProperty("operationId").ValueKind == JsonValueKind.String);
        Amount(december.GetProperty("factIncome")).Should().Be(6000m);
        matrix.TryGetProperty("baseline", out _).Should().BeFalse("#115: no baseline");

        var daily = await DailyAsync();
        var mainPage = matrix.GetProperty("mainPage");
        mainPage.GetProperty("status").GetString().Should().Be("Comparable");
        mainPage.GetProperty("matches").GetBoolean().Should().BeTrue();
        Amount(mainPage.GetProperty("matrixFreeEnd")).Should().Be(Amount(daily.GetProperty("freeEnd")))
            .And.Be(Amount(december.GetProperty("closing").GetProperty("free")));
        Amount(mainPage.GetProperty("availableToMonthEnd")).Should().Be(Amount(daily.GetProperty("availableToMonthEnd")));
    }

    [Fact]
    public async Task One_off_expense_in_a_month_override_and_a_goal_payment_change_only_their_months()
    {
        var setup = await ArrangeAsync();
        var plan = await CreatePlanAsync(setup, new DateOnly(2027, 1, 1), new DateOnly(2027, 4, 30));
        var before = await MatrixAsync(Id(plan));
        var coat = await PlannedAsync(setup.ClothesType, setup.Usd, new DateOnly(2027, 2, 20), 800m, monthly: false);
        var goal = await PlannedAsync(setup.ClothesType, setup.Usd, new DateOnly(2027, 3, 1), 500m, monthly: false);
        plan = await PlanAsync(await Client.PutAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}/months/2027-02", new
        {
            Version = Version(plan), Entries = new[] { Link("PlannedTransaction", coat) },
        }));
        plan = await PlanAsync(await Client.PutAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}/months/2027-03", new
        {
            Version = Version(plan), Entries = new[] { Link("PlannedTransaction", goal) },
        }));

        var after = await MatrixAsync(Id(plan));

        decimal Assigned(JsonElement matrix, string month) => Amount(Month(matrix, month).GetProperty("effectiveAssigned"));
        Assigned(after, "2027-01").Should().Be(Assigned(before, "2027-01")).And.Be(4600m);
        Assigned(after, "2027-02").Should().Be(Assigned(before, "2027-02") + 800m);
        Assigned(after, "2027-03").Should().Be(Assigned(before, "2027-03") + 500m);
        Assigned(after, "2027-04").Should().Be(Assigned(before, "2027-04"));
        Amount(Month(after, "2027-02").GetProperty("unallocated")).Should().Be(600m);
        Month(after, "2027-01").GetProperty("closing").GetRawText().Should().Be(Month(before, "2027-01").GetProperty("closing").GetRawText());
        Month(after, "2027-04").GetProperty("items").EnumerateArray().Should().NotContain(i => i.GetProperty("sourceId").GetGuid() == coat);
    }

    [Fact]
    public async Task Plan_fact_and_forecast_follow_the_current_version_the_revision_is_ignored_and_errors_are_explicit()
    {
        var setup = await ArrangeAsync();
        var plan = await CreatePlanAsync(setup, new DateOnly(2026, 12, 1), new DateOnly(2027, 2, 28));
        var before = await MatrixAsync(Id(plan));
        Amount(Item(Month(before, "2027-01"), setup.Rent).GetProperty("amounts").GetProperty("planned")).Should().Be(1500m);

        // Rent goes up to 1 700 (an explicit change of the source), and 300 is spent on food today.
        var patch = await Client.PatchAsJsonAsync($"/api/v1/planned-transactions/{setup.Rent}", new
        {
            OperationTypeId = (await Client.GetFromJsonAsync<JsonElement>($"/api/v1/planned-transactions/{setup.Rent}")).GetProperty("operationTypeId").GetGuid(),
            Amount = "1700", CurrencyId = setup.Usd, StartDate = new DateOnly(2027, 1, 10), Recurrence = new { Frequency = "Monthly", Interval = 1 },
        });
        patch.StatusCode.Should().Be(HttpStatusCode.OK, await patch.Content.ReadAsStringAsync());
        var spend = await Client.PostAsJsonAsync("/api/v1/operations", new
        {
            WalletId = setup.WalletId, CurrencyId = setup.Usd, OperationTypeId = setup.FoodType, Amount = 300m, OperationDate = new DateOnly(2026, 12, 12),
        });
        spend.StatusCode.Should().Be(HttpStatusCode.Created, await spend.Content.ReadAsStringAsync());

        var matrix = await MatrixAsync(Id(plan));
        matrix.TryGetProperty("baseline", out _).Should().BeFalse();
        var rent = Item(Month(matrix, "2027-01"), setup.Rent).GetProperty("amounts");
        (Amount(rent.GetProperty("planned")), Nullable(rent.GetProperty("actual")), Amount(rent.GetProperty("forecast")),
            Amount(rent.GetProperty("forecastDeviation"))).Should().Be((1700m, null, 1700m, 0m));
        rent.GetProperty("unavailable").GetProperty("actual").GetString().Should().Be("FutureMonth");
        Amount(Month(matrix, "2027-01").GetProperty("unallocated")).Should().Be(1200m);

        var food = Item(Month(matrix, "2026-12"), (await PlanAsync(await Client.GetAsync($"/api/v1/financial-plans/{Id(plan)}")))
            .GetProperty("template").EnumerateArray().Single(e => e.GetProperty("kind").GetString() == "Everyday").GetProperty("sourceId").GetGuid());
        (Amount(food.GetProperty("amounts").GetProperty("planned")), Amount(food.GetProperty("amounts").GetProperty("actual")),
            Amount(food.GetProperty("amounts").GetProperty("remaining")), Amount(food.GetProperty("amounts").GetProperty("deviation")),
            Amount(food.GetProperty("amounts").GetProperty("forecast")))
            .Should().Be((2000m, 300m, 1700m, -1700m, 2000m));

        // `revision` (#114) is accepted for one release and ignored: the same answer against the current version.
        (await MatrixAsync(Id(plan), 1)).GetProperty("months").GetRawText().Should().Be(matrix.GetProperty("months").GetRawText());
        (await Client.GetAsync($"/api/v1/reporting/financial-plans/{Id(plan)}/matrix?revision=x")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Client.GetAsync($"/api/v1/reporting/financial-plans/{Guid.NewGuid()}/matrix")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // The intents of the open months are captured (ADR-0024 §5), then December closes: its forecast is the fact, nothing of
        // it is rewritten.
        await FinancialPlanIntentCaptureApiTests.CaptureAsync(Fixture);
        Today(2027, 1, 12);
        var closedMatrix = await MatrixAsync(Id(plan));
        var closed = Month(closedMatrix, "2026-12");
        closed.GetProperty("closed").GetBoolean().Should().BeTrue();
        var closedFood = closed.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("kind").GetString() == "Everyday").GetProperty("amounts");
        (Amount(closedFood.GetProperty("actual")), Amount(closedFood.GetProperty("forecast"))).Should().Be((300m, 300m));
        closed.GetProperty("deficit").ValueKind.Should().Be(JsonValueKind.Null);
        Amount(Item(closed, setup.Salary).GetProperty("amounts").GetProperty("planned")).Should().Be(6000m, "the captured intent of the closed month");
        closedMatrix.GetProperty("totals").GetProperty("closedMonths").GetProperty("count").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task Fund_removed_from_the_plan_is_outside_it_and_a_contribution_outside_the_scope_is_not_a_fact()
    {
        // Ревью PR #91 / #115: «Отпуск» (взнос 100 сегодня с основного кошелька) убран из плана — его исполненный взнос только в
        // сверке месяца (reserveOutsidePlan), не строка плана и не «Вне плана»; «Машина» (взнос 50 с кошелька не «в общей сумме»)
        // — вне области плана, факт 0.
        var setup = await ArrangeAsync();
        var side = await Client.CreateWalletAsync(1000m, AccountingStart, "Копилка", currencyId: setup.Usd);
        (await Client.PatchAsJsonAsync($"/api/v1/wallets/{side.Id}", new
        {
            Name = side.Name, side.WalletTypeId, PurposeDescription = (string?)null, IncludeInTotal = false,
            DisplayOrder = 5, Color = (string?)null, Icon = (string?)null,
        })).EnsureSuccessStatusCode();

        async Task<Guid> FundAsync(string name, Guid walletId, decimal amount)
        {
            var response = await Client.PostAsJsonAsync("/api/v1/funds", new
            {
                Name = name, TargetAmount = "1000", CurrencyId = setup.Usd, Priority = 0, Strategy = "Fixed",
                Contribution = new { WalletId = walletId, CurrencyId = setup.Usd, Day = 12, Amount = amount.ToString(CultureInfo.InvariantCulture) },
            });
            return (await ReadAsync(response, HttpStatusCode.Created)).GetProperty("id").GetGuid();
        }

        var vacation = await FundAsync("Отпуск", setup.WalletId, 100m);
        var car = await FundAsync("Машина", side.Id, 50m);
        var due = (await ReadAsync(await Client.GetAsync("/api/v1/reporting/fund-contributions"), HttpStatusCode.OK))
            .GetProperty("items").EnumerateArray().Where(i => i.GetProperty("date").GetString() == "2026-12-12").ToList();
        foreach (var (fundId, amount) in new[] { (vacation, 100m), (car, 50m) })
        {
            var item = due.Single(i => i.GetProperty("fundId").GetGuid() == fundId);
            (await ReadAsync(await Client.PostAsJsonAsync($"/api/v1/funds/{fundId}/contributions/execute", new
            {
                ScheduleId = item.GetProperty("scheduleId").GetGuid(),
                Revision = item.GetProperty("revision").GetInt32(),
                OriginalDate = item.GetProperty("originalDate").GetString(),
                ExecutedAmount = amount.ToString(CultureInfo.InvariantCulture),
            }), HttpStatusCode.OK)).ValueKind.Should().Be(JsonValueKind.Object);
        }

        var plan = await PlanAsync(await Client.PostAsJsonAsync("/api/v1/financial-plans", new
        {
            Name = "Квартал", From = new DateOnly(2026, 12, 1), To = new DateOnly(2027, 2, 28), CurrencyId = setup.Usd, Scope = "SpendableIncluded",
        }), HttpStatusCode.Created);
        plan = await PlanAsync(await Client.PutAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}/template", new
        {
            Version = Version(plan), Entries = new[] { Link("PlannedTransaction", setup.Salary), Link("Fund", vacation), Link("Fund", car) },
        }));
        var withVacation = Month(await MatrixAsync(Id(plan)), "2026-12");
        Amount(Item(withVacation, vacation).GetProperty("amounts").GetProperty("actual")).Should().Be(100m);
        Amount(Item(withVacation, vacation).GetProperty("amounts").GetProperty("planned")).Should().Be(100m);
        plan = await PlanAsync(await Client.PutAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}/template", new
        {
            Version = Version(plan), Entries = new[] { Link("PlannedTransaction", setup.Salary), Link("Fund", car) },
        }));

        var december = Month(await MatrixAsync(Id(plan)), "2026-12");
        december.GetProperty("items").EnumerateArray().Should().NotContain(i => i.GetProperty("sourceId").GetGuid() == vacation);
        var outside = december.GetProperty("reconciliation").GetProperty("reserveOutsidePlan");
        Amount(outside.GetProperty("amount")).Should().Be(100m);
        Amount(december.GetProperty("reserve").GetProperty("actual")).Should().Be(0m, "a contribution outside the plan is not a reserve of the plan");
        Amount(december.GetProperty("offPlan").GetProperty("expense").GetProperty("amounts").GetProperty("actual")).Should().Be(0m);
        Amount(Item(december, car).GetProperty("amounts").GetProperty("actual")).Should().Be(0m);
    }

    [Fact]
    public async Task Surplus_contribution_on_the_main_page_keeps_money_for_payments_up_to_the_end_of_the_applicable_plan()
    {
        // Решение владельца 2026-12-13 (вариант A): сегодня 12.12, на счёте 10 000 и просроченная зарплата 6 000 (05.12, переносится
        // на сегодня) — свободно 16 000; взнос «из свободного остатка» 15-го; 05.01 зарплата 6 000, 10.01 аренда 1 500 и ремонт 9 000.
        // Применимый (открытый, #114) план декабрь–январь. Release blocker #95: взнос не нарушает обязательства ни в один день горизонта (до конца
        // плана, а не до следующего взноса 15.01): 10.01 свободно 16 000 + 6 000 − 10 500 = 11 500, 20.01 коммуналка 1 100 →
        // 10 400. Главная (период — декабрь) откладывает столько же, сколько матрица (период — весь план), а не 16 000 по окну
        // до 31.12 и не 11 500 (иначе 20.01 свободно ушло бы в −1 100).
        var setup = await ArrangeAsync();
        await PlannedAsync(setup.ClothesType, setup.Usd, new DateOnly(2027, 1, 10), 9000m, monthly: false);
        var fund = (await ReadAsync(await Client.PostAsJsonAsync("/api/v1/funds", new
        {
            Name = "Отпуск", TargetAmount = "100000", CurrencyId = setup.Usd, Priority = 0, Strategy = "Surplus",
            Contribution = new { WalletId = setup.WalletId, CurrencyId = setup.Usd, Day = 15 },
        }), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        var plan = await PlanAsync(await Client.PostAsJsonAsync("/api/v1/financial-plans", new
        {
            Name = "Зима", From = new DateOnly(2026, 12, 1), To = new DateOnly(2027, 1, 31), CurrencyId = setup.Usd, Scope = "SpendableIncluded",
        }), HttpStatusCode.Created);
        plan = await PlanAsync(await Client.PutAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}/template", new
        {
            Version = Version(plan), Entries = new[] { Link("PlannedTransaction", setup.Salary), Link("PlannedTransaction", setup.Rent), Link("Fund", fund) },
        }));

        async Task<decimal> DecemberSurplusAsync()
        {
            var month = await ReadAsync(await Client.GetAsync("/api/v1/reporting/financial-plan?scope=SpendableIncluded"), HttpStatusCode.OK);
            return Amount(month.GetProperty("reserves").GetProperty("plannedReserves").EnumerateArray()
                .Single(r => r.GetProperty("fundId").GetGuid() == fund && r.GetProperty("date").GetString() == "2026-12-15").GetProperty("reserved"));
        }

        // Открытый план действует сразу после создания (#114): горизонт — до конца плана.
        (await DecemberSurplusAsync()).Should().Be(10400m);
        var matrixFund = Item(Month(await MatrixAsync(Id(plan)), "2026-12"), fund).GetProperty("amounts");
        Amount(matrixFund.GetProperty("forecast")).Should().Be(10400m, "главная и матрица откладывают одно и то же");

        await PlanAsync(await Client.PostAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}/archive", new { Version = Version(plan) }));
        (await DecemberSurplusAsync()).Should().Be(16000m, "без применимого плана окно взноса — до конца периода (31.12)");
    }

    [Fact]
    public async Task Surplus_contribution_on_the_main_page_keeps_the_account_money_for_mandatory_contributions_up_to_the_end_of_the_plan()
    {
        // Вариант A и ограничение счёта: на втором кошельке 20 000 (общий свободный остаток большой), но взнос «из свободного
        // остатка» идёт со счёта основного кошелька, с которого 20-го каждого месяца уходит обязательный взнос 7 000. Январский
        // обязательный взнос — за пределами декабря, но в окне плана: главная должна оставить на счёте деньги и под него, как матрица.
        var setup = await ArrangeAsync();
        await Client.CreateWalletAsync(20000m, AccountingStart, "Второй", currencyId: setup.Usd);
        var fixedFund = (await ReadAsync(await Client.PostAsJsonAsync("/api/v1/funds", new
        {
            Name = "Машина", TargetAmount = "100000", CurrencyId = setup.Usd, Priority = 0, Strategy = "Fixed",
            Contribution = new { WalletId = setup.WalletId, CurrencyId = setup.Usd, Day = 20, Amount = "7000" },
        }), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        var fund = (await ReadAsync(await Client.PostAsJsonAsync("/api/v1/funds", new
        {
            Name = "Отпуск", TargetAmount = "100000", CurrencyId = setup.Usd, Priority = 1, Strategy = "Surplus",
            Contribution = new { WalletId = setup.WalletId, CurrencyId = setup.Usd, Day = 15 },
        }), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        var plan = await PlanAsync(await Client.PostAsJsonAsync("/api/v1/financial-plans", new
        {
            Name = "Зима", From = new DateOnly(2026, 12, 1), To = new DateOnly(2027, 1, 31), CurrencyId = setup.Usd, Scope = "SpendableIncluded",
        }), HttpStatusCode.Created);
        plan = await PlanAsync(await Client.PutAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}/template", new
        {
            Version = Version(plan),
            Entries = new[] { Link("PlannedTransaction", setup.Salary), Link("PlannedTransaction", setup.Rent), Link("Fund", fixedFund), Link("Fund", fund) },
        }));

        var month = await ReadAsync(await Client.GetAsync("/api/v1/reporting/financial-plan?scope=SpendableIncluded"), HttpStatusCode.OK);
        var december = month.GetProperty("reserves").GetProperty("plannedReserves").EnumerateArray()
            .Single(r => r.GetProperty("fundId").GetGuid() == fund && r.GetProperty("date").GetString() == "2026-12-15");
        var matrixFund = Item(Month(await MatrixAsync(Id(plan)), "2026-12"), fund).GetProperty("amounts");
        Amount(december.GetProperty("amount").GetProperty("convertedAmount")).Should().Be(Amount(matrixFund.GetProperty("forecast")), "главная и матрица планируют одно и то же");
        Amount(december.GetProperty("reserved")).Should().Be(8000m,
            "на счёте 16 000; 20.12 −7 000, 05.01 зарплата +6 000, 20.01 −7 000 — минимум 8 000; без январского взноса было бы 9 000");
    }

    // ---- #114 (ADR-0024 §3): the Surplus horizon (#95) with neighbouring plans and a legacy overlap ----

    /// <summary>The scenario of the Surplus test above without a plan: Surplus contribution on the 15th, free 16 000 on 12.12.</summary>
    private async Task<(Setup Setup, Guid Fund)> ArrangeSurplusAsync()
    {
        var setup = await ArrangeAsync();
        var fund = (await ReadAsync(await Client.PostAsJsonAsync("/api/v1/funds", new
        {
            Name = "Отпуск", TargetAmount = "100000", CurrencyId = setup.Usd, Priority = 0, Strategy = "Surplus",
            Contribution = new { WalletId = setup.WalletId, CurrencyId = setup.Usd, Day = 15 },
        }), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        return (setup, fund);
    }

    private async Task<JsonElement> CreateLinkedPlanAsync(Setup setup, string name, DateOnly from, DateOnly to, params object[] entries)
    {
        var plan = await PlanAsync(await Client.PostAsJsonAsync("/api/v1/financial-plans", new
        {
            Name = name, From = from, To = to, CurrencyId = setup.Usd, Scope = "SpendableIncluded",
        }), HttpStatusCode.Created);
        return await PlanAsync(await Client.PutAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}/template", new { Version = Version(plan), Entries = entries }));
    }

    private async Task<decimal> SurplusReservedAsync(Guid fund, string date, string query = "")
    {
        var projection = await ReadAsync(
            await Client.GetAsync("/api/v1/reporting/financial-plan?scope=SpendableIncluded" + query), HttpStatusCode.OK);
        return Amount(projection.GetProperty("reserves").GetProperty("plannedReserves").EnumerateArray()
            .Single(r => r.GetProperty("fundId").GetGuid() == fund && r.GetProperty("date").GetString() == date).GetProperty("reserved"));
    }

    [Fact]
    public async Task Surplus_window_of_a_december_plan_is_not_extended_by_the_neighbouring_plan_and_the_main_page_matches_its_matrix()
    {
        // 9 000 on 10.01 would cut the contribution to 10 400 if the window reached into January (see the test above); the
        // December plan ends on 31.12, the neighbouring January–March plan does not extend it: 16 000, as without a plan.
        var (setup, fund) = await ArrangeSurplusAsync();
        await PlannedAsync(setup.ClothesType, setup.Usd, new DateOnly(2027, 1, 10), 9000m, monthly: false);
        var december = await CreateLinkedPlanAsync(setup, "Декабрь", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31),
            Link("PlannedTransaction", setup.Salary), Link("Fund", fund));
        await CreateLinkedPlanAsync(setup, "Январь–март", new DateOnly(2027, 1, 1), new DateOnly(2027, 3, 31),
            Link("PlannedTransaction", setup.Salary), Link("PlannedTransaction", setup.Rent), Link("Fund", fund));

        (await SurplusReservedAsync(fund, "2026-12-15")).Should().Be(16000m, "окно взноса — до конца декабрьского плана (31.12), соседний план его не продлевает");
        var daily = await DailyAsync();
        daily.GetProperty("assignedBudget").GetProperty("status").GetString().Should().Be("NoAssignments", "план декабря применён, повседневных назначений в нём нет");
        daily.GetProperty("assignedBudget").GetProperty("planId").GetGuid().Should().Be(Id(december));
        var mainPage = (await MatrixAsync(Id(december))).GetProperty("mainPage");
        mainPage.GetProperty("status").GetString().Should().Be("Comparable");
        mainPage.GetProperty("matches").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Surplus_window_ends_with_the_month_when_the_current_month_is_a_legacy_overlap()
    {
        // A legacy overlap of December (allowed before #114): «Зима» (December–January) and «Декабрь» inserted past the guard. The
        // current month is a Conflict — no plan decides the horizon, the window ends on 31.12 (16 000), not on 31.01 (10 400).
        var (setup, fund) = await ArrangeSurplusAsync();
        await PlannedAsync(setup.ClothesType, setup.Usd, new DateOnly(2027, 1, 10), 9000m, monthly: false);
        var winter = await CreateLinkedPlanAsync(setup, "Зима", new DateOnly(2026, 12, 1), new DateOnly(2027, 1, 31),
            Link("PlannedTransaction", setup.Salary), Link("PlannedTransaction", setup.Rent), Link("Fund", fund));
        (await SurplusReservedAsync(fund, "2026-12-15")).Should().Be(10400m, "до пересечения план «Зима» продлевает окно до 31.01");

        await using (var connection = new NpgsqlConnection(Fixture.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"""
                SET session_replication_role = replica;
                INSERT INTO planning.financial_plans
                    (id, name, period_from, period_to, currency_id, scope, status, version, latest_revision, created_at, updated_at, template, overrides)
                VALUES ('{Guid.NewGuid()}', 'Декабрь', DATE '2026-12-01', DATE '2026-12-31', '{setup.Usd}', 'SpendableIncluded', 'Open', 1, 0,
                        now(), now(), '[]', '[]');
                SET session_replication_role = origin;
                """, connection);
            await command.ExecuteNonQueryAsync();
        }

        (await SurplusReservedAsync(fund, "2026-12-15")).Should().Be(16000m, "месяц Conflict заканчивает окно на To (31.12)");
        var daily = await DailyAsync();
        daily.GetProperty("assignedBudget").GetProperty("status").GetString().Should().Be("Conflict");
        daily.GetProperty("dailyLimit").GetProperty("amount").ValueKind.Should().Be(JsonValueKind.Null);
        (await MatrixAsync(Id(winter))).GetProperty("mainPage").GetProperty("status").GetString().Should().Be("Conflict");
    }

    [Fact]
    public async Task Surplus_window_of_a_multi_month_request_follows_the_plan_of_its_last_month()
    {
        // Request December–January: January belongs to «Январь–март», so the window reaches 31.03 and the February expense of
        // 9 000 limits the contributions — as in the projection up to 31.03 and in the matrix of «Январь–март».
        var (setup, fund) = await ArrangeSurplusAsync();
        await PlannedAsync(setup.ClothesType, setup.Usd, new DateOnly(2027, 2, 10), 9000m, monthly: false);
        await CreateLinkedPlanAsync(setup, "Декабрь", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31),
            Link("PlannedTransaction", setup.Salary), Link("Fund", fund));
        var spring = await CreateLinkedPlanAsync(setup, "Январь–март", new DateOnly(2027, 1, 1), new DateOnly(2027, 3, 31),
            Link("PlannedTransaction", setup.Salary), Link("PlannedTransaction", setup.Rent), Link("PlannedTransaction", setup.Utilities),
            Link("Fund", fund));

        const string twoMonths = "&from=2026-12-01&to=2027-01-31";
        const string untilMarch = "&from=2026-12-01&to=2027-03-31";
        var december = await SurplusReservedAsync(fund, "2026-12-15", twoMonths);
        december.Should().Be(await SurplusReservedAsync(fund, "2026-12-15", untilMarch), "окно — до конца плана последнего месяца запроса (31.03)");
        december.Should().BeLessThan(16000m, "расход 10.02 входит в окно");
        (await SurplusReservedAsync(fund, "2026-12-15")).Should().Be(16000m, "главная (декабрь) берёт окно декабрьского плана");

        var january = await SurplusReservedAsync(fund, "2027-01-15", twoMonths);
        var matrixJanuary = Item(Month(await MatrixAsync(Id(spring)), "2027-01"), fund).GetProperty("amounts");
        january.Should().Be(Amount(matrixJanuary.GetProperty("forecast")), "запрос и матрица «Январь–март» откладывают одно и то же");
    }

    [Fact]
    public async Task Cash_gap_and_an_income_without_a_rate_are_shown_explicitly()
    {
        var setup = await ArrangeAsync();
        var eur = (await Client.CreateCurrencyAsync("EUR", "Евро")).Id;
        var bonus = await PlannedAsync(setup.SalaryType, eur, new DateOnly(2027, 1, 15), 1000m, monthly: false);
        var repair = await PlannedAsync(setup.ClothesType, setup.Usd, new DateOnly(2027, 2, 25), 40000m, monthly: false);
        var plan = await CreatePlanAsync(setup, new DateOnly(2027, 1, 1), new DateOnly(2027, 3, 31));
        plan = await PlanAsync(await Client.PutAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}/months/2027-01", new
        {
            Version = Version(plan), Entries = new[] { Link("PlannedTransaction", bonus) },
        }));
        plan = await PlanAsync(await Client.PutAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}/months/2027-02", new
        {
            Version = Version(plan), Entries = new[] { Link("PlannedTransaction", repair) },
        }));

        var matrix = await MatrixAsync(Id(plan));

        var january = Month(matrix, "2027-01");
        Item(january, bonus).GetProperty("status").GetString().Should().Be("RateMissing");
        january.GetProperty("income").GetProperty("planned").ValueKind.Should().Be(JsonValueKind.Null);
        january.GetProperty("coverage").GetProperty("status").GetString().Should().Be("Partial");
        matrix.GetProperty("coverage").GetProperty("status").GetString().Should().Be("Partial");

        var february = Month(matrix, "2027-02");
        february.GetProperty("firstNegativeCashDate").GetString().Should().Be("2027-02-25");
        Amount(february.GetProperty("deficit")).Should().BeGreaterThan(0m);
        Amount(february.GetProperty("minFree").GetProperty("amount")).Should().BeNegative();
        matrix.GetProperty("totals").GetProperty("firstNegativeCashDate").GetString().Should().Be("2027-02-25");
        matrix.GetProperty("mainPage").GetProperty("status").GetString().Should().Be("MonthNotCovered");
    }

    [Fact]
    public async Task Archive_returns_the_main_page_and_the_projection_to_the_previous_numbers()
    {
        var setup = await ArrangeAsync();
        var withoutPlan = await DailyAsync();
        var projectionBefore = await ReadAsync(await Client.GetAsync("/api/v1/reporting/financial-plan?scope=SpendableIncluded"), HttpStatusCode.OK);

        var plan = await CreatePlanAsync(setup, new DateOnly(2026, 12, 1), new DateOnly(2027, 2, 28));
        var active = await DailyAsync();
        Amount(active.GetProperty("freeEnd")).Should().Be(Amount(withoutPlan.GetProperty("freeEnd")) - 2000m, "назначение «Еда» 2 000 — в прогнозе");

        plan = await PlanAsync(await Client.PostAsJsonAsync($"/api/v1/financial-plans/{Id(plan)}/archive", new { Version = Version(plan) }));
        var archived = await DailyAsync();
        Amount(archived.GetProperty("freeEnd")).Should().Be(Amount(withoutPlan.GetProperty("freeEnd")));
        archived.GetProperty("assignedBudget").GetProperty("status").GetString().Should().Be("NoPlan");
        var projectionAfter = await ReadAsync(await Client.GetAsync("/api/v1/reporting/financial-plan?scope=SpendableIncluded"), HttpStatusCode.OK);
        projectionAfter.GetProperty("totals").GetProperty("balances").GetRawText()
            .Should().Be(projectionBefore.GetProperty("totals").GetProperty("balances").GetRawText());

        // The archived plan keeps its own matrix; the main page is no longer comparable with it.
        var matrix = await MatrixAsync(Id(plan));
        matrix.GetProperty("status").GetString().Should().Be("Archived");
        matrix.GetProperty("mainPage").GetProperty("status").GetString().Should().Be("Archived");
        matrix.GetProperty("mainPage").GetProperty("matches").ValueKind.Should().Be(JsonValueKind.Null);
    }
}
