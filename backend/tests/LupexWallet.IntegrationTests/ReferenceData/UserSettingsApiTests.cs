using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.BalanceHistory.Infrastructure;
using LupexWallet.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.ReferenceData;

/// <summary>
/// ADR-0020 §1 (R0, #84): GET/PATCH /settings — the IANA time zone of the business date, UTC by default (marked as such),
/// audit of the change; the business date drives operation validation and the snapshot pass; a zone change does not
/// rewrite stored dates and does not duplicate snapshots.
/// </summary>
public sealed class UserSettingsApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    // 23:30 UTC on Saturday 12 Dec 2026 = 00:30 on Sunday 13 Dec in Belgrade (UTC+1).
    private static readonly DateTimeOffset LateEvening = new(2026, 12, 12, 23, 30, 0, TimeSpan.Zero);

    private sealed record SettingsResponse(string TimeZoneId, bool TimeZoneIsDefault, DateOnly BusinessDate, DateTimeOffset UpdatedAt);

    private sealed record OperationDateResponse(Guid Id, DateOnly OperationDate);

    private async Task<SettingsResponse> GetSettingsAsync()
    {
        var response = await Client.GetAsync("/api/v1/settings");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<SettingsResponse>())!;
    }

    private async Task<HttpResponseMessage> PatchZoneAsync(string? zone) =>
        await Client.PatchAsJsonAsync("/api/v1/settings", new { TimeZoneId = zone });

    private async Task<HttpResponseMessage> CreateExpenseAsync(Guid walletId, Guid typeId, DateOnly date) =>
        await Client.PostAsJsonAsync("/api/v1/operations", new
        {
            WalletId = walletId,
            CurrencyId = await Client.GetWalletCurrencyIdAsync(walletId),
            OperationTypeId = typeId,
            Amount = 10m,
            OperationDate = date,
            AdjustmentMode = (string?)null,
        });

    [Fact]
    public async Task Get_WithoutAChoice_IsUtcMarkedAsDefault()
    {
        await AuthenticateAsync();
        Fixture.Factory.Clock.SetUtcNow(LateEvening);

        var settings = await GetSettingsAsync();

        settings.TimeZoneId.Should().Be("UTC");
        settings.TimeZoneIsDefault.Should().BeTrue();
        settings.BusinessDate.Should().Be(new DateOnly(2026, 12, 12));
    }

    [Fact]
    public async Task Patch_StoresTheZone_ReturnsTheBusinessDate_AndIsAudited()
    {
        await AuthenticateAsync();
        Fixture.Factory.Clock.SetUtcNow(LateEvening);

        var response = await PatchZoneAsync("Europe/Belgrade");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = (await response.Content.ReadFromJsonAsync<SettingsResponse>())!;
        body.TimeZoneId.Should().Be("Europe/Belgrade");
        body.TimeZoneIsDefault.Should().BeFalse();
        body.BusinessDate.Should().Be(new DateOnly(2026, 12, 13));
        (await GetSettingsAsync()).Should().BeEquivalentTo(body);

        var audit = await Client.GetAsync("/api/v1/audit-entries?entityType=UserSettings&entityId=00000000-0000-0000-0000-000000000001&limit=20");
        audit.StatusCode.Should().Be(HttpStatusCode.OK);
        var text = await audit.Content.ReadAsStringAsync();
        text.Should().Contain("Europe/Belgrade");
    }

    [Theory]
    [InlineData("Mars/Olympus")]
    [InlineData("Central Europe Standard Time")]
    [InlineData("")]
    public async Task Patch_UnknownZone_Is400_AndChangesNothing(string zone)
    {
        await AuthenticateAsync();

        var response = await PatchZoneAsync(zone);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var settings = await GetSettingsAsync();
        settings.TimeZoneId.Should().Be("UTC");
        settings.TimeZoneIsDefault.Should().BeTrue();
    }

    [Fact]
    public async Task OperationOnTheLocalNewDay_IsRejectedInUtc_AndAcceptedInBelgrade()
    {
        await AuthenticateAsync();
        Fixture.Factory.Clock.SetUtcNow(LateEvening);
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 100m, accountingStartDate: new DateOnly(2026, 12, 1));
        var expenseTypeId = await Client.CreateOperationTypeIdAsync("Expense");
        var localToday = new DateOnly(2026, 12, 13);

        (await CreateExpenseAsync(wallet.Id, expenseTypeId, localToday)).StatusCode.Should().Be(HttpStatusCode.BadRequest,
            "in UTC it is still 12 December");

        (await PatchZoneAsync("Europe/Belgrade")).StatusCode.Should().Be(HttpStatusCode.OK);
        var created = await CreateExpenseAsync(wallet.Id, expenseTypeId, localToday);
        created.IsSuccessStatusCode.Should().BeTrue(await created.Content.ReadAsStringAsync());

        (await CreateExpenseAsync(wallet.Id, expenseTypeId, localToday.AddDays(1))).StatusCode.Should().Be(HttpStatusCode.BadRequest,
            "the day after the business date is still the future");
    }

    [Fact]
    public async Task ZoneChange_KeepsStoredDates_AndDoesNotDuplicateSnapshots()
    {
        await AuthenticateAsync();
        Fixture.Factory.Clock.SetUtcNow(LateEvening);
        (await PatchZoneAsync("Europe/Belgrade")).StatusCode.Should().Be(HttpStatusCode.OK);
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 100m, accountingStartDate: new DateOnly(2026, 12, 10));
        var expenseTypeId = await Client.CreateOperationTypeIdAsync("Expense");
        var created = await CreateExpenseAsync(wallet.Id, expenseTypeId, new DateOnly(2026, 12, 13));
        created.IsSuccessStatusCode.Should().BeTrue(await created.Content.ReadAsStringAsync());
        var operation = (await created.Content.ReadFromJsonAsync<OperationDateResponse>())!;

        await CreateScheduler().RunPassAsync(CancellationToken.None);
        var belgradeDates = await ReadSnapshotDatesAsync(wallet.Id);
        belgradeDates.Should().Equal(
            [new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 11), new DateOnly(2026, 12, 12), new DateOnly(2026, 12, 13)],
            "snapshots up to the business date in Belgrade");

        (await PatchZoneAsync("America/New_York")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetSettingsAsync()).BusinessDate.Should().Be(new DateOnly(2026, 12, 12));
        await CreateScheduler().RunPassAsync(CancellationToken.None);

        (await ReadSnapshotDatesAsync(wallet.Id)).Should().Equal(belgradeDates,
            "a zone change neither moves, removes nor duplicates snapshots (AccountId + DateOnly)");
        var stored = await Client.GetFromJsonAsync<OperationDateResponse>($"/api/v1/operations/{operation.Id}");
        stored!.OperationDate.Should().Be(new DateOnly(2026, 12, 13), "stored DateOnly values do not depend on the zone");
    }

    private BalanceSnapshotSchedulerHostedService CreateScheduler() => new(
        Fixture.Factory.Services.GetRequiredService<IServiceScopeFactory>(),
        NullLogger<BalanceSnapshotSchedulerHostedService>.Instance);

    private async Task<List<DateOnly>> ReadSnapshotDatesAsync(Guid walletId)
    {
        await using var connection = new NpgsqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT snapshot_date FROM balance_history.balance_snapshots WHERE wallet_id = @walletId ORDER BY snapshot_date";
        command.Parameters.AddWithValue("walletId", walletId);
        var dates = new List<DateOnly>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            dates.Add(DateOnly.FromDateTime(reader.GetDateTime(0)));
        }

        return dates;
    }
}
