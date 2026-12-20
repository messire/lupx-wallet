using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Debts;
using LupexWallet.IntegrationTests.Funds;
using LupexWallet.IntegrationTests.Infrastructure;
using Xunit;

namespace LupexWallet.IntegrationTests.Reporting;

/// <summary>
/// Release blocker #95 (ADR-0020 §2–§4, ADR-0022) through the real API with a fixed business date (UTC 2027-01-15): one
/// plan ↔ loan attribution in every forecast and list (financial plan, daily finance, legacy cash-flow forecast and upcoming
/// payments) and the chronological release of a future reserve by a later linked payment, the same in the financial plan and
/// on the main page.
/// </summary>
public sealed class ForecastConsistencyApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly AccountingStart = new(2026, 1, 1);
    private static readonly DateOnly Today = new(2027, 1, 15);

    private static decimal Amount(JsonElement money) => decimal.Parse(money.GetProperty("amount").GetString()!, CultureInfo.InvariantCulture);

    private async Task<WalletResponse> ArrangeAsync(decimal balance)
    {
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(Today.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));
        await AuthenticateAsync();
        return await Client.CreateWalletAsync(balance, AccountingStart, "Основной");
    }

    private async Task<JsonElement> GetAsync(string url)
    {
        var response = await Client.GetAsync(url);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<Guid> CreatePlanAsync(Guid currencyId, Guid walletId, DateOnly date, decimal amount)
    {
        var typeId = await Client.CreateOperationTypeIdAsync("Expense", $"План-{Guid.NewGuid():N}");
        var response = await Client.PostAsJsonAsync("/api/v1/planned-transactions", new
        {
            OperationTypeId = typeId,
            Amount = amount.ToString(CultureInfo.InvariantCulture),
            CurrencyId = currencyId,
            WalletId = walletId,
            StartDate = date,
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private async Task LinkLoanAsync(Guid planId, Guid loanId, string state)
    {
        var response = await Client.PutAsJsonAsync($"/api/v1/planned-transactions/{planId}/loan-link", new { LoanId = loanId, State = state });
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    private static decimal ForecastExpense(JsonElement plan) =>
        Amount(plan.GetProperty("totals").GetProperty("forecast").GetProperty("expense"));

    [Fact]
    public async Task Loan_1000_and_its_confirmed_duplicate_1000_are_one_payment_in_every_forecast_and_pending_is_partial()
    {
        var wallet = await ArrangeAsync(5000m);
        var creditor = await Client.CreateCreditorAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 1000m);
        (await Client.PutScheduleAsync(loan.Id, new { Items = new[] { new { DueDate = Today.AddDays(5), Amount = 1000m } } }))
            .EnsureSuccessStatusCode();
        var planId = await CreatePlanAsync(wallet.CurrencyId, wallet.Id, Today.AddDays(5), 1000m);
        await LinkLoanAsync(planId, loan.Id, "Confirmed");

        var plan = await GetAsync("/api/v1/reporting/financial-plan?scope=SpendableIncluded");
        var daily = await GetAsync("/api/v1/reporting/daily-finance");
        var forecast = await GetAsync("/api/v1/reporting/cash-flow-forecast?months=1");
        var upcoming = await GetAsync("/api/v1/reporting/upcoming-payments");

        ForecastExpense(plan).Should().Be(1000m);
        Amount(daily.GetProperty("freeEnd")).Should().Be(4000m);
        Amount(forecast.GetProperty("endBalance")).Should().Be(4000m);
        forecast.GetProperty("coverage").GetProperty("status").GetString().Should().Be("Complete");
        forecast.GetProperty("days").EnumerateArray().SelectMany(d => d.GetProperty("movements").EnumerateArray())
            .Should().ContainSingle().Which.GetProperty("kind").GetString().Should().Be("LoanPayment");
        upcoming.GetProperty("items").EnumerateArray().Should().ContainSingle()
            .Which.GetProperty("kind").GetString().Should().Be("LoanPayment");
        Amount(upcoming.GetProperty("totalAmount")).Should().Be(1000m);
        upcoming.GetProperty("coverage").GetProperty("status").GetString().Should().Be("Complete");

        await LinkLoanAsync(planId, loan.Id, "Pending");

        var pendingForecast = await GetAsync("/api/v1/reporting/cash-flow-forecast?months=1");
        var pendingUpcoming = await GetAsync("/api/v1/reporting/upcoming-payments");
        var pendingDaily = await GetAsync("/api/v1/reporting/daily-finance");
        Amount(pendingForecast.GetProperty("endBalance")).Should().Be(3000m, "Pending keeps both flows");
        pendingForecast.GetProperty("coverage").GetProperty("status").GetString().Should().Be("Partial");
        pendingForecast.GetProperty("coverage").GetProperty("reasons").EnumerateArray().Select(r => r.GetString())
            .Should().Equal("Возможный дубль кредита «Кредит»");
        Amount(pendingUpcoming.GetProperty("totalAmount")).Should().Be(2000m);
        pendingUpcoming.GetProperty("coverage").GetProperty("status").GetString().Should().Be("Partial");
        pendingDaily.GetProperty("dailyLimit").GetProperty("amount").ValueKind.Should().Be(JsonValueKind.Null);

        await LinkLoanAsync(planId, loan.Id, "Rejected");

        var rejected = await GetAsync("/api/v1/reporting/cash-flow-forecast?months=1");
        Amount(rejected.GetProperty("endBalance")).Should().Be(3000m);
        rejected.GetProperty("coverage").GetProperty("status").GetString().Should().Be("Complete");
        ForecastExpense(await GetAsync("/api/v1/reporting/financial-plan?scope=SpendableIncluded")).Should().Be(2000m);
    }

    /// <summary>
    /// ADR-0026 (issue #121): after «change the payment amount» (3 × 1000 → this and following 600) every read side shows the
    /// same 600 once — the loan card, the list, upcoming payments, the legacy cash-flow forecast, the financial plan and the main
    /// page; the confirmed plan duplicate is still not a second flow (ADR-0022), and an independent early repayment of 1000 is an
    /// ordinary expense of its own type, counted once.
    /// </summary>
    [Fact]
    public async Task Changed_loan_amounts_are_the_same_once_in_card_list_upcoming_and_every_forecast()
    {
        var wallet = await ArrangeAsync(10_000m);
        var creditor = await Client.CreateCreditorAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 1000m, Today.AddDays(5), numberOfPayments: 3);
        var planId = await CreatePlanAsync(wallet.CurrencyId, wallet.Id, Today.AddDays(5), 1000m);
        await LinkLoanAsync(planId, loan.Id, "Confirmed");
        var earlyRepayment = await Client.CreateOperationTypeIdAsync("Expense", "Досрочное погашение");
        await Client.CreateOperationReturningIdAsync(wallet.Id, earlyRepayment, 1000m, Today);

        var changed = await (await Client.ChangeAmountAsync(loan.Id, 0, 600m, "ThisAndFollowing")).ReadAsync<LoanResponse>();

        (changed.AmountToRepay.Value(), changed.RemainingAmount.Value(), changed.NextPayment!.Amount.Value()).Should().Be((1800m, 1800m, 600m));
        var listed = (await (await Client.GetAsync("/api/v1/loans")).ReadAsync<LoanPage>()).Data.Single();
        (listed.AmountToRepay.Value(), listed.RemainingAmount.Value(), listed.NextPayment!.Amount.Value()).Should().Be((1800m, 1800m, 600m));

        var upcoming = await GetAsync("/api/v1/reporting/upcoming-payments");
        var loanItems = upcoming.GetProperty("items").EnumerateArray().Where(i => i.GetProperty("kind").GetString() == "LoanPayment").ToList();
        loanItems.Should().NotBeEmpty().And.OnlyContain(i => Amount(i.GetProperty("amount")) == 600m);
        upcoming.GetProperty("items").EnumerateArray().Should().OnlyContain(i => i.GetProperty("kind").GetString() == "LoanPayment",
            "the confirmed plan duplicate is not a second flow");

        var forecast = await GetAsync("/api/v1/reporting/cash-flow-forecast?months=1");
        forecast.GetProperty("days").EnumerateArray().SelectMany(d => d.GetProperty("movements").EnumerateArray())
            .Should().ContainSingle().Which.GetProperty("kind").GetString().Should().Be("LoanPayment");
        Amount(forecast.GetProperty("endBalance")).Should().Be(10_000m - 1000m - 600m, "the 1000 is a fact once, the loan item 600 once");

        var plan = await GetAsync("/api/v1/reporting/financial-plan?scope=SpendableIncluded");
        ForecastExpense(plan).Should().Be(600m);
        Amount((await GetAsync("/api/v1/reporting/daily-finance")).GetProperty("freeEnd")).Should().Be(10_000m - 1000m - 600m);
    }

    /// <summary>
    /// ADR-0026 §10 (owner, 2026-12-16): a loan created with its first payment 3 months before the business date, 12 × 500 →
    /// 3 executed items (no operations), remaining 4500; they are neither overdue nor expected in upcoming payments, the legacy
    /// cash-flow forecast, the financial plan (items and forecast) or the main page.
    /// </summary>
    [Fact]
    public async Task Executed_past_items_of_a_new_loan_are_excluded_from_upcoming_and_every_forecast()
    {
        var wallet = await ArrangeAsync(10_000m);
        var creditor = await Client.CreateCreditorAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 500m, Today.AddMonths(-3), numberOfPayments: 12);

        loan.Schedule.Take(3).Should().OnlyContain(x => x.IsExecuted && x.Status == "Paid");
        (loan.AmountToRepay.Value(), loan.PaidAmount.Value(), loan.ExecutedAmount!.Value(), loan.RemainingAmount.Value())
            .Should().Be((6000m, 0m, 1500m, 4500m));
        loan.NextPayment!.DueDate.Should().Be(Today);

        var upcoming = await GetAsync("/api/v1/reporting/upcoming-payments");
        var loanItems = upcoming.GetProperty("items").EnumerateArray().Where(i => i.GetProperty("kind").GetString() == "LoanPayment").ToList();
        loanItems.Should().NotBeEmpty().And.OnlyContain(i => !i.GetProperty("isOverdue").GetBoolean()
            && DateOnly.Parse(i.GetProperty("date").GetString()!, CultureInfo.InvariantCulture) >= Today);
        Amount(upcoming.GetProperty("overdueAmount")).Should().Be(0m);

        var forecast = await GetAsync("/api/v1/reporting/cash-flow-forecast?months=1");
        forecast.GetProperty("days").EnumerateArray().Where(d => d.GetProperty("movements").GetArrayLength() > 0)
            .Should().OnlyContain(d => DateOnly.Parse(d.GetProperty("date").GetString()!, CultureInfo.InvariantCulture) >= Today);

        var plan = await GetAsync("/api/v1/reporting/financial-plan?scope=SpendableIncluded&from=2026-10-01&to=2027-01-31");
        var planItems = plan.GetProperty("scheduled").GetProperty("items").EnumerateArray()
            .Where(i => i.GetProperty("loanId").ValueKind == JsonValueKind.String && i.GetProperty("loanId").GetGuid() == loan.Id).ToList();
        planItems.Select(i => i.GetProperty("position").GetInt32()).Should().Equal(3);
        Amount(plan.GetProperty("totals").GetProperty("schedule").GetProperty("overdueExpense")).Should().Be(0m);
        ForecastExpense(plan).Should().Be(500m, "only the payment due today is expected in the period");
        Amount((await GetAsync("/api/v1/reporting/daily-finance")).GetProperty("freeEnd")).Should().BeGreaterThan(0m);
    }

    [Fact]
    public async Task Contribution_fields_of_an_old_client_are_ignored_and_nothing_is_reserved_in_the_forecast()
    {
        // #139: cash 1000; an old client still sends Fixed 400 on the 16th — ignored: no planned reserve on the 16th, the payment
        // of the goal 400 on the 20th is an ordinary expense → cash 600, reserved 0, free 600 (plan and main page alike).
        var wallet = await ArrangeAsync(1000m);
        var fundResponse = await Client.PostAsJsonAsync("/api/v1/funds", new
        {
            Name = "Отпуск",
            TargetAmount = "400",
            CurrencyId = wallet.CurrencyId,
            Priority = 0,
            Strategy = "Fixed",
            Contribution = new { WalletId = wallet.Id, CurrencyId = wallet.CurrencyId, Day = 16, Amount = "400" },
        });
        fundResponse.StatusCode.Should().Be(HttpStatusCode.Created, await fundResponse.Content.ReadAsStringAsync());
        var fund = await fundResponse.Content.ReadFromJsonAsync<JsonElement>();
        fund.TryGetProperty("strategy", out _).Should().BeFalse();
        fund.TryGetProperty("nextContribution", out _).Should().BeFalse();
        var fundId = fund.GetProperty("id").GetGuid();
        var planId = await CreatePlanAsync(wallet.CurrencyId, wallet.Id, Today.AddDays(5), 400m);
        (await Client.PutAsJsonAsync($"/api/v1/planned-transactions/{planId}/fund-link", new { FundId = fundId })).EnsureSuccessStatusCode();

        var plan = await GetAsync("/api/v1/reporting/financial-plan?scope=SpendableIncluded");
        var daily = await GetAsync("/api/v1/reporting/daily-finance");

        var balances = plan.GetProperty("totals").GetProperty("balances");
        (Amount(balances.GetProperty("cashEnd")), Amount(balances.GetProperty("reservedEnd")), Amount(balances.GetProperty("freeEnd")))
            .Should().Be((600m, 0m, 600m));
        plan.GetProperty("forecast").GetProperty("days").EnumerateArray().Select(d => Amount(d.GetProperty("reservedClose")))
            .Should().OnlyContain(r => r == 0m, "a fund has no contribution schedule");
        plan.GetProperty("reserves").GetProperty("plannedReserves").GetArrayLength().Should().Be(0);
        Amount(daily.GetProperty("freeEnd")).Should().Be(600m);
        Amount(daily.GetProperty("balances").GetProperty("reserved")).Should().Be(0m, "the real allocations are not changed");
        Amount((await GetAsync($"/api/v1/funds/{fundId}")).GetProperty("reserved")).Should().Be(0m);
    }
}
