using FluentAssertions;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.SharedKernel;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LupexWallet.IntegrationTests.ExchangeRates;

/// <summary>
/// Issue #174 R1 over the real DI container and tables: the memo of rate reads lives in one scope (request), a write of a rate
/// in the same scope (manual rate) is seen by the next read — a missing rate kept in the memo included — and another scope
/// never sees the memo of the first one.
/// </summary>
public sealed class ExchangeRateRequestCacheTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private async Task<(CurrencyId Eur, CurrencyId Usd)> ArrangeAsync()
    {
        Fixture.Factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
        await AuthenticateAsync();
        var eur = (await Client.CreateCurrencyAsync("EUR", "Евро")).Id;
        await Client.CreateWalletAsync(currencyCode: "EUR");
        var usd = (await Client.CreateCurrencyAsync("USD")).Id;
        return (new CurrencyId(eur), new CurrencyId(usd));
    }

    [Fact]
    public async Task Write_then_read_in_one_scope_sees_the_new_rate_and_scopes_are_isolated()
    {
        var (eur, usd) = await ArrangeAsync();
        await using var reader = Fixture.Factory.Services.CreateAsyncScope();
        await using var writer = Fixture.Factory.Services.CreateAsyncScope();
        var readerLookup = reader.ServiceProvider.GetRequiredService<IExchangeRateLookup>();
        var writerLookup = writer.ServiceProvider.GetRequiredService<IExchangeRateLookup>();

        reader.ServiceProvider.GetRequiredService<ExchangeRateRequestCache>()
            .Should().NotBeSameAs(writer.ServiceProvider.GetRequiredService<ExchangeRateRequestCache>(), "scoped, not a singleton");
        (await readerLookup.GetRateAsync(usd, eur, CancellationToken.None)).Should().BeNull();
        (await writerLookup.GetRateAsync(usd, eur, CancellationToken.None)).Should().BeNull("a missing rate is memoised in the writer scope");

        var result = await writer.ServiceProvider.GetRequiredService<ISender>()
            .Send(new SetManualExchangeRateCommand(usd.Value, eur.Value, 0.8m, Date: null));
        result.Status.Should().Be(SetManualExchangeRateStatus.Saved);

        (await writerLookup.GetRateAsync(usd, eur, CancellationToken.None)).Should().Be(0.8m, "the write resets the memo of its scope");
        (await writerLookup.GetRateAsync(eur, usd, CancellationToken.None)).Should().Be(1m / 0.8m, "the inverse pair uses the new leg");
        (await readerLookup.GetRateAsync(usd, eur, CancellationToken.None))
            .Should().BeNull("another request keeps what it has read, as within one snapshot; the memo is not shared");

        await using var next = Fixture.Factory.Services.CreateAsyncScope();
        (await next.ServiceProvider.GetRequiredService<IExchangeRateLookup>().GetRateAsync(usd, eur, CancellationToken.None))
            .Should().Be(0.8m, "the next request reads the database again");
    }

    [Fact]
    public async Task Historical_write_in_the_same_scope_replaces_a_memoised_missing_rate_of_the_date()
    {
        var (eur, usd) = await ArrangeAsync();
        var date = new DateOnly(2026, 12, 1);
        await using var scope = Fixture.Factory.Services.CreateAsyncScope();
        var lookup = scope.ServiceProvider.GetRequiredService<IExchangeRateLookup>();
        (await lookup.GetHistoricalRateAsync(usd, eur, date, CancellationToken.None)).Should().BeNull();

        var result = await scope.ServiceProvider.GetRequiredService<ISender>()
            .Send(new SetManualExchangeRateCommand(usd.Value, eur.Value, 0.75m, date));
        result.Status.Should().Be(SetManualExchangeRateStatus.Saved);

        (await lookup.GetHistoricalRateAsync(usd, eur, date, CancellationToken.None)).Should().Be((0.75m, date));
        (await lookup.GetHistoricalRateAsync(usd, eur, date.AddDays(3), CancellationToken.None))
            .Should().Be((0.75m, date), "the closest earlier rate of another date");
    }
}
