using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.Api.E2E;
using LupexWallet.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LupexWallet.IntegrationTests.Host;

/// <summary>
/// Управляемые часы e2e-стенда (ADR-0020 §1, норма от 2026-12-16, #116; ревью S5, обязательное №5): без флага служебных
/// эндпоинтов нет (404) и часы не управляемые; Development + E2E:ControllableClock — PUT задаёт бизнес-дату всех модулей
/// (asOf главной); флаг вне Development — отказ запуска.
/// </summary>
public sealed class E2EClockApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string Endpoint = "/api/v1/e2e/clock";

    [Fact]
    public async Task Without_the_flag_the_clock_endpoints_do_not_exist_and_the_clock_is_not_controllable()
    {
        await AuthenticateAsync();

        (await Client.PutAsJsonAsync(Endpoint, new { utcNow = "2027-06-15T09:00:00Z" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Client.DeleteAsync(Endpoint)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        Fixture.Factory.Services.GetService<ControllableTimeProvider>().Should().BeNull();
        Fixture.Factory.Services.GetRequiredService<TimeProvider>().Should().NotBeOfType<ControllableTimeProvider>();
    }

    [Fact]
    public async Task Development_with_the_flag_sets_the_business_date_of_every_module_and_resets_it()
    {
        await using var host = Fixture.Factory.WithWebHostBuilder(b => b.UseSetting(E2EClock.FlagKey, "true"));
        using var client = Authenticated(host);
        host.Services.GetRequiredService<TimeProvider>().Should().BeOfType<ControllableTimeProvider>();
        var usd = (await client.CreateCurrencyAsync("USD")).Id;
        await client.CreateWalletAsync(1000m, new DateOnly(2025, 1, 1), "Основной", currencyId: usd);

        (await client.PutAsJsonAsync(Endpoint, new { utcNow = "2027-06-15T09:00:00Z" })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await AsOfAsync(client)).Should().Be("2027-06-15");

        (await client.DeleteAsync(Endpoint)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await AsOfAsync(client)).Should().NotBe("2027-06-15");
    }

    /// <summary>
    /// A token issued under a clock moved back (its <c>exp</c> is already in the past by the system time) keeps working:
    /// the e2e spec that fills the plan «in December 2026» logs in under such a clock and got 401 once the real date
    /// passed it (CI, 2026-12-20 21:09 UTC).
    /// </summary>
    [Fact]
    public async Task A_token_issued_under_a_clock_moved_back_is_accepted()
    {
        await using var host = Fixture.Factory.WithWebHostBuilder(b => b.UseSetting(E2EClock.FlagKey, "true"));
        using var client = Authenticated(host);
        (await client.PutAsJsonAsync(Endpoint, new { utcNow = "2020-01-01T09:00:00Z" })).StatusCode.Should().Be(HttpStatusCode.OK);
        try
        {
            using var anonymous = host.CreateClient();
            var login = await anonymous.PostAsJsonAsync("/api/v1/auth/login", new { password = "ChangeMe123!" });
            login.StatusCode.Should().Be(HttpStatusCode.OK, await login.Content.ReadAsStringAsync());
            var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();

            anonymous.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            (await anonymous.GetAsync("/api/v1/wallets")).StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            await client.DeleteAsync(Endpoint);
        }
    }

    [Fact]
    public async Task The_clock_endpoints_require_authorization()
    {
        await using var host = Fixture.Factory.WithWebHostBuilder(b => b.UseSetting(E2EClock.FlagKey, "true"));
        using var client = host.CreateClient();

        (await client.PutAsJsonAsync(Endpoint, new { utcNow = "2027-06-15T09:00:00Z" })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void The_flag_outside_development_stops_the_start(string environment)
    {
        using var host = Fixture.Factory.WithWebHostBuilder(b =>
        {
            b.UseEnvironment(environment);
            b.UseSetting(E2EClock.FlagKey, "true");
        });

        var start = () => host.Services;

        start.Should().Throw<InvalidOperationException>().WithMessage("*E2E:ControllableClock*");
    }

    private HttpClient Authenticated(WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Fixture.Token);
        return client;
    }

    private static async Task<string?> AsOfAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/v1/reporting/daily-finance");
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("asOf").GetString();
    }
}
