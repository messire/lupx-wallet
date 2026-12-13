using FluentAssertions;
using LupexWallet.Api.BusinessDate;
using LupexWallet.ReferenceData.Application;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.Host;

/// <summary>ADR-0020 §1: the Host business-date port reads the zone through the ReferenceData port and the instant from TimeProvider.</summary>
public sealed class BusinessDateProviderTests
{
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static BusinessDateProvider Provider(string zone, DateTimeOffset now)
    {
        var source = Substitute.For<IUserTimeZoneSource>();
        source.GetTimeZoneIdAsync(Arg.Any<CancellationToken>()).Returns(zone);
        return new BusinessDateProvider(source, new FixedClock(now), NullLogger<BusinessDateProvider>.Instance);
    }

    [Fact]
    public async Task Belgrade_AfterLocalMidnight_IsTheNextDay_WhileUtcIsStillTheSameDay()
    {
        var now = new DateTimeOffset(2026, 12, 12, 23, 30, 0, TimeSpan.Zero);

        var context = await Provider("Europe/Belgrade", now).GetAsync(CancellationToken.None);

        context.Today.Should().Be(new DateOnly(2026, 12, 13));
        context.UtcNow.Should().Be(now);
        context.TimeZoneId.Should().Be("Europe/Belgrade");
    }

    [Fact]
    public async Task Utc_IsThePreR0Behaviour()
    {
        var context = await Provider("UTC", new DateTimeOffset(2026, 12, 12, 23, 30, 0, TimeSpan.Zero)).GetAsync(CancellationToken.None);

        context.Today.Should().Be(new DateOnly(2026, 12, 12));
    }

    [Fact]
    public async Task StoredZoneUnknownOnThisPlatform_FallsBackToUtc()
    {
        var context = await Provider("Europe/Nowhere", new DateTimeOffset(2026, 12, 12, 23, 30, 0, TimeSpan.Zero)).GetAsync(CancellationToken.None);

        context.TimeZoneId.Should().Be("UTC");
        context.Today.Should().Be(new DateOnly(2026, 12, 12));
    }

    [Fact]
    public async Task OneScope_KeepsOneBusinessDate_AcrossMidnightOfTheZone()
    {
        var source = Substitute.For<IUserTimeZoneSource>();
        source.GetTimeZoneIdAsync(Arg.Any<CancellationToken>()).Returns("UTC");
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 31, 23, 59, 59, TimeSpan.Zero));
        var provider = new BusinessDateProvider(source, clock, NullLogger<BusinessDateProvider>.Instance);

        var first = await provider.GetAsync(CancellationToken.None);
        clock.Now = new DateTimeOffset(2027, 1, 1, 0, 0, 1, TimeSpan.Zero);
        var second = await provider.GetAsync(CancellationToken.None);

        second.Should().Be(first);
        second.Today.Should().Be(new DateOnly(2026, 12, 31));
        await source.Received(1).GetTimeZoneIdAsync(Arg.Any<CancellationToken>());
    }
}
