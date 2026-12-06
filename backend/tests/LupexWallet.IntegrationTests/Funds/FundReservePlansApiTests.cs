using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.Funds.Application;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LupexWallet.IntegrationTests.Funds;

/// <summary>
/// Планы резервирования фонда на реальной БД (ADR-0017 §14; openapi.yaml, /funds/{fundId}/reserve-plans): CRUD, коды
/// ошибок как у резерва (400 fund-validation-error, 404, 409 fund-conflict), аудит фонда, удаление вместе с фондом
/// (миграция AddFundReservePlans) и порт IFundReservePlansSource.
/// </summary>
public sealed class FundReservePlansApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private sealed record Money(string Amount, Guid CurrencyId);
    private sealed record Plan(
        Guid Id, Guid FundId, Guid AccountId, Guid? WalletId, Money Amount, string Frequency, DateOnly StartDate, DateOnly? EndDate,
        DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
    private sealed record Problem(string Type, int Status, string? Detail);
    private sealed record AuditChange(string Field, string? OldValue, string? NewValue);
    private sealed record AuditEntry(string Action, List<AuditChange> Changes);
    private sealed record AuditPage(List<AuditEntry> Data);

    private const string ValidationType = "https://lupexwallet/errors/fund-validation-error";
    private const string ConflictType = "https://lupexwallet/errors/fund-conflict";

    private static readonly DateOnly Start = new(2027, 1, 31);

    private static string Url(Guid fundId) => $"/api/v1/funds/{fundId}/reserve-plans";

    private static object Body(
        Guid accountId, string amount = "100", string frequency = "Monthly", DateOnly? start = null, DateOnly? end = null) =>
        new { AccountId = accountId, Amount = amount, Frequency = frequency, StartDate = start ?? Start, EndDate = end };

    private async Task<Plan> CreatePlanAsync(Guid fundId, object body)
    {
        var response = await Client.PostAsJsonAsync(Url(fundId), body);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var plan = (await response.Content.ReadFromJsonAsync<Plan>())!;
        response.Headers.Location!.ToString().Should().Be($"{Url(fundId)}/{plan.Id}");
        return plan;
    }

    private static async Task<Problem> ProblemOf(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<Problem>())!;

    private async Task<(Guid AccountId, Guid CurrencyId)> AddAccountAsync(Guid walletId)
    {
        var code = "R" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var currency = await Client.CreateCurrencyAsync(code, "Тест планов");
        var response = await Client.PostAsJsonAsync(
            $"/api/v1/wallets/{walletId}/accounts", new { CurrencyCode = code, InitialBalanceAmount = "0" });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return ((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid(), currency.Id);
    }

    [Fact]
    public async Task Crud_CreatesListsGetsReplacesAndDeletesPlans_AmountInTheAccountCurrency()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(1000m);
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 1000m, name: "Отпуск");
        var (otherAccountId, otherCurrencyId) = await AddAccountAsync(wallet.Id);

        var monthly = await CreatePlanAsync(fund.Id, Body(wallet.Id, "100.50", end: new DateOnly(2027, 6, 30)));
        monthly.FundId.Should().Be(fund.Id);
        monthly.AccountId.Should().Be(wallet.Id);
        monthly.WalletId.Should().Be(wallet.Id);
        monthly.Amount.Should().Be(new Money("100.50", wallet.CurrencyId));
        monthly.Frequency.Should().Be("Monthly");
        monthly.StartDate.Should().Be(Start);
        monthly.EndDate.Should().Be(new DateOnly(2027, 6, 30));

        var once = await CreatePlanAsync(fund.Id, Body(otherAccountId, "7", "once"));
        once.Frequency.Should().Be("Once");
        once.Amount.Should().Be(new Money("7", otherCurrencyId), "сумма — в валюте счёта (ADR-0012 М3)");
        once.EndDate.Should().BeNull();

        var list = (await Client.GetFromJsonAsync<List<Plan>>(Url(fund.Id)))!;
        list.Select(p => p.Id).Should().Equal(monthly.Id, once.Id);
        (await Client.GetFromJsonAsync<Plan>($"{Url(fund.Id)}/{once.Id}"))!.Should().BeEquivalentTo(
            once, o => o.Excluding(p => p.CreatedAt).Excluding(p => p.UpdatedAt), "timestamptz хранит микросекунды");

        var patch = await Client.PatchAsJsonAsync($"{Url(fund.Id)}/{monthly.Id}", Body(otherAccountId, "40", start: new DateOnly(2027, 2, 1)));
        patch.StatusCode.Should().Be(HttpStatusCode.OK, await patch.Content.ReadAsStringAsync());
        var replaced = (await patch.Content.ReadFromJsonAsync<Plan>())!;
        replaced.Amount.Should().Be(new Money("40", otherCurrencyId));
        replaced.StartDate.Should().Be(new DateOnly(2027, 2, 1));
        replaced.EndDate.Should().BeNull("PATCH — все поля целиком: пропущенный endDate снимается");
        replaced.CreatedAt.Should().BeCloseTo(monthly.CreatedAt, TimeSpan.FromMilliseconds(1), "timestamptz хранит микросекунды");
        replaced.UpdatedAt.Should().BeAfter(monthly.UpdatedAt);

        (await Client.DeleteAsync($"{Url(fund.Id)}/{monthly.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Client.GetAsync($"{Url(fund.Id)}/{monthly.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Client.GetFromJsonAsync<List<Plan>>(Url(fund.Id)))!.Select(p => p.Id).Should().Equal(once.Id);

        var fundView = await Client.GetFundAsync(fund.Id);
        fundView.Reserved.Amount.Should().Be("0", "план резерв не создаёт и аллокации не меняет");
        fundView.HasAllocationHistory.Should().BeFalse();
    }

    [Fact]
    public async Task UnknownFundOrPlan_Returns404()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(1000m);
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 1000m);
        var unknown = Guid.NewGuid();

        (await Client.GetAsync(Url(unknown))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Client.PostAsJsonAsync(Url(unknown), Body(wallet.Id))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Client.GetAsync($"{Url(fund.Id)}/{unknown}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Client.PatchAsJsonAsync($"{Url(fund.Id)}/{unknown}", Body(wallet.Id))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Client.DeleteAsync($"{Url(fund.Id)}/{unknown}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var other = await Client.CreateFundAsync(wallet.CurrencyId, 1000m, name: "Другой");
        var plan = await CreatePlanAsync(other.Id, Body(wallet.Id));
        (await Client.GetAsync($"{Url(fund.Id)}/{plan.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound, "план другого фонда");
    }

    public static TheoryData<string, string?> InvalidBodies => new()
    {
        { """{"amount":"1","frequency":"Monthly","startDate":"2027-01-31"}""", "Обязательные поля" },
        { """{"accountId":"$A","frequency":"Monthly","startDate":"2027-01-31"}""", "Обязательные поля" },
        { """{"accountId":"$A","amount":"1","startDate":"2027-01-31"}""", "Обязательные поля" },
        { """{"accountId":"$A","amount":"1","frequency":"Monthly"}""", "Обязательные поля" },
        { """{"accountId":"$A","amount":"1","frequency":"Weekly","startDate":"2027-01-31"}""", "frequency" },
        { """{"accountId":"$A","amount":"1","frequency":"1","startDate":"2027-01-31"}""", "frequency" },
        { """{"accountId":"$A","amount":"0","frequency":"Monthly","startDate":"2027-01-31"}""", null },
        { """{"accountId":"$A","amount":"-3","frequency":"Monthly","startDate":"2027-01-31"}""", null },
        { """{"accountId":"$A","amount":"1","frequency":"Once","startDate":"2027-01-31","endDate":"2027-02-28"}""", null },
        { """{"accountId":"$A","amount":"1","frequency":"Monthly","startDate":"2027-01-31","endDate":"2027-01-30"}""", null },
        { """{"accountId":"$U","amount":"1","frequency":"Monthly","startDate":"2027-01-31"}""", "Счёт не найден" },
    };

    [Theory]
    [MemberData(nameof(InvalidBodies))]
    public async Task InvalidRequest_Returns400FundValidationError_OnCreateAndUpdate(string json, string? detailPart)
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(1000m);
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 1000m);
        var plan = await CreatePlanAsync(fund.Id, Body(wallet.Id));
        var body = json.Replace("$A", wallet.Id.ToString()).Replace("$U", Guid.NewGuid().ToString());

        foreach (var response in new[]
                 {
                     await Client.PostAsync(Url(fund.Id), JsonContent(body)),
                     await Client.PatchAsync($"{Url(fund.Id)}/{plan.Id}", JsonContent(body)),
                 })
        {
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync());
            var problem = await ProblemOf(response);
            problem.Type.Should().Be(ValidationType);
            if (detailPart is not null)
            {
                problem.Detail.Should().Contain(detailPart);
            }
        }

        (await Client.GetFromJsonAsync<List<Plan>>(Url(fund.Id)))!.Should().ContainSingle().Which.Amount.Amount.Should().Be("100");
    }

    private static StringContent JsonContent(string json) => new(json, System.Text.Encoding.UTF8, "application/json");

    [Fact]
    public async Task ClosedFund_CreateAndUpdate_Return409_DeleteIsAllowed_AndPlansStay()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(1000m);
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 1000m);
        var plan = await CreatePlanAsync(fund.Id, Body(wallet.Id));
        (await Client.PostAsync($"/api/v1/funds/{fund.Id}/close", null)).EnsureSuccessStatusCode();

        (await Client.GetFromJsonAsync<List<Plan>>(Url(fund.Id)))!.Should().ContainSingle("закрытие фонда планы не удаляет");

        var create = await Client.PostAsJsonAsync(Url(fund.Id), Body(wallet.Id));
        create.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ProblemOf(create)).Type.Should().Be(ConflictType);
        var update = await Client.PatchAsJsonAsync($"{Url(fund.Id)}/{plan.Id}", Body(wallet.Id, "5"));
        update.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ProblemOf(update)).Type.Should().Be(ConflictType);

        (await Client.DeleteAsync($"{Url(fund.Id)}/{plan.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task ArchivedAccountOrWallet_Returns409()
    {
        await AuthenticateAsync();
        var primary = await Client.CreateWalletAsync(1000m, name: "Основной");
        var wallet = await Client.CreateWalletAsync(1000m);
        var (accountId, _) = await AddAccountAsync(primary.Id);
        var fund = await Client.CreateFundAsync(primary.CurrencyId, 1000m);
        var plan = await CreatePlanAsync(fund.Id, Body(primary.Id));

        (await Client.PostAsync($"/api/v1/wallets/{primary.Id}/accounts/{accountId}/archive", null)).EnsureSuccessStatusCode();
        (await Client.PostAsync($"/api/v1/wallets/{wallet.Id}/archive", null)).EnsureSuccessStatusCode();

        foreach (var response in new[]
                 {
                     await Client.PostAsJsonAsync(Url(fund.Id), Body(accountId)),
                     await Client.PostAsJsonAsync(Url(fund.Id), Body(wallet.Id)),
                     await Client.PatchAsJsonAsync($"{Url(fund.Id)}/{plan.Id}", Body(accountId)),
                 })
        {
            response.StatusCode.Should().Be(HttpStatusCode.Conflict, await response.Content.ReadAsStringAsync());
            (await ProblemOf(response)).Type.Should().Be(ConflictType);
        }
    }

    [Fact]
    public async Task Changes_AreAuditedOnTheFund_WithReservePlanFields()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(1000m);
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 1000m);
        var plan = await CreatePlanAsync(fund.Id, Body(wallet.Id, "100"));
        (await Client.PatchAsJsonAsync($"{Url(fund.Id)}/{plan.Id}", Body(wallet.Id, "150", end: new DateOnly(2027, 12, 31))))
            .EnsureSuccessStatusCode();
        (await Client.DeleteAsync($"{Url(fund.Id)}/{plan.Id}")).EnsureSuccessStatusCode();

        var page = (await Client.GetFromJsonAsync<AuditPage>($"/api/v1/audit-entries?entityType=Fund&entityId={fund.Id}&limit=100"))!;
        var prefix = $"ReservePlan[{plan.Id}].";

        var created = page.Data.Single(e => e.Action == "ReservePlanCreated");
        created.Changes.Should().Contain(new AuditChange(prefix + "Amount", null, "100"));
        created.Changes.Should().Contain(new AuditChange(prefix + "AccountId", null, wallet.Id.ToString()));
        created.Changes.Should().Contain(new AuditChange(prefix + "Frequency", null, "Monthly"));
        created.Changes.Should().Contain(new AuditChange(prefix + "StartDate", null, "2027-01-31"));
        created.Changes.Should().NotContain(c => c.Field == prefix + "EndDate", "пустое поле — не изменение");

        page.Data.Single(e => e.Action == "ReservePlanUpdated").Changes.Should().BeEquivalentTo(
        [
            new AuditChange(prefix + "Amount", "100", "150"),
            new AuditChange(prefix + "EndDate", null, "2027-12-31"),
        ]);

        page.Data.Single(e => e.Action == "ReservePlanDeleted").Changes.Should()
            .Contain(new AuditChange(prefix + "Amount", "150", null))
            .And.OnlyContain(c => c.Field.StartsWith(prefix) && c.NewValue == null);
    }

    [Fact]
    public async Task DeletingTheFund_DeletesItsPlans()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(1000m);
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 1000m);
        await CreatePlanAsync(fund.Id, Body(wallet.Id));

        (await Client.DeleteAsync($"/api/v1/funds/{fund.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Client.GetAsync(Url(fund.Id))).StatusCode.Should().Be(HttpStatusCode.NotFound);

        using var scope = Fixture.Factory.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<IFundReservePlansSource>()
                .ListReserveOccurrencesAsync(new DateOnly(2027, 1, 1), new DateOnly(2027, 12, 31), CancellationToken.None))
            .Should().BeEmpty();
    }

    [Fact]
    public async Task Port_ListsOccurrencesOfActiveFunds_InTheWindow_ByDateThenPlanCreation()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(1000m);
        var (accountId, accountCurrencyId) = await AddAccountAsync(wallet.Id);
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 1000m, name: "Активный");
        var monthly = await CreatePlanAsync(fund.Id, Body(wallet.Id, "100", start: new DateOnly(2027, 1, 31), end: new DateOnly(2027, 4, 30)));
        var once = await CreatePlanAsync(fund.Id, Body(accountId, "5", "Once", start: new DateOnly(2027, 2, 28)));
        await CreatePlanAsync(fund.Id, Body(wallet.Id, "9", "Once", start: new DateOnly(2027, 6, 1)));

        var closed = await Client.CreateFundAsync(wallet.CurrencyId, 1000m, name: "Закрытый");
        await CreatePlanAsync(closed.Id, Body(wallet.Id, "70", start: new DateOnly(2027, 2, 1)));
        (await Client.PostAsync($"/api/v1/funds/{closed.Id}/close", null)).EnsureSuccessStatusCode();

        using var scope = Fixture.Factory.Services.CreateScope();
        var source = scope.ServiceProvider.GetRequiredService<IFundReservePlansSource>();
        var items = await source.ListReserveOccurrencesAsync(new DateOnly(2027, 2, 1), new DateOnly(2027, 5, 31), CancellationToken.None);

        items.Select(i => (i.Date, i.ReservePlanId)).Should().Equal(
            (new DateOnly(2027, 2, 28), monthly.Id),
            (new DateOnly(2027, 2, 28), once.Id),
            (new DateOnly(2027, 3, 31), monthly.Id),
            (new DateOnly(2027, 4, 30), monthly.Id));

        var first = items[0];
        first.FundId.Should().Be(new FundId(fund.Id));
        first.FundCurrencyId.Should().Be(new CurrencyId(wallet.CurrencyId));
        first.AccountId.Should().Be(new AccountId(wallet.Id));
        first.WalletId.Should().Be(new WalletId(wallet.Id));
        first.AccountCurrencyId.Should().Be(new CurrencyId(wallet.CurrencyId));
        first.Amount.Should().Be(100m);
        first.PlanCreatedAt.Should().BeCloseTo(monthly.CreatedAt, TimeSpan.FromMilliseconds(1));

        items[1].AccountCurrencyId.Should().Be(new CurrencyId(accountCurrencyId), "сумма — в валюте счёта плана");
        items[1].Amount.Should().Be(5m);

        (await source.ListReserveOccurrencesAsync(new DateOnly(2027, 5, 31), new DateOnly(2027, 2, 1), CancellationToken.None))
            .Should().BeEmpty();
    }

    [Fact]
    public async Task DeletedAccount_PlanKeepsItsCurrency_WalletIsNull()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(1000m);
        var (accountId, accountCurrencyId) = await AddAccountAsync(wallet.Id);
        var fund = await Client.CreateFundAsync(wallet.CurrencyId, 1000m);
        var plan = await CreatePlanAsync(fund.Id, Body(accountId, "5", "Once"));

        (await Client.DeleteAsync($"/api/v1/wallets/{wallet.Id}/accounts/{accountId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var read = (await Client.GetFromJsonAsync<Plan>($"{Url(fund.Id)}/{plan.Id}"))!;
        read.WalletId.Should().BeNull();
        read.Amount.Should().Be(new Money("5", accountCurrencyId));

        using var scope = Fixture.Factory.Services.CreateScope();
        var item = (await scope.ServiceProvider.GetRequiredService<IFundReservePlansSource>()
                .ListReserveOccurrencesAsync(Start, Start, CancellationToken.None))
            .Should().ContainSingle().Subject;
        item.WalletId.Should().BeNull();
        item.AccountCurrencyId.Should().Be(new CurrencyId(accountCurrencyId));
    }
}
