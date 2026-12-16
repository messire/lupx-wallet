using FluentAssertions;
using LupexWallet.Api.E2E;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace LupexWallet.UnitTests.Host;

/// <summary>Управляемые часы e2e-стенда (ADR-0020 §1, #116): только Development + флаг; иначе — системные часы или отказ запуска.</summary>
public sealed class E2EClockTests
{
    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "LupexWallet.Api";
        public string ContentRootPath { get; set; } = "/";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static IConfiguration Config(string? flag) => new ConfigurationBuilder()
        .AddInMemoryCollection(flag is null ? [] : [new KeyValuePair<string, string?>(E2EClock.FlagKey, flag)])
        .Build();

    [Theory]
    [InlineData("Development", null)]
    [InlineData("Development", "false")]
    [InlineData("Production", null)]
    [InlineData("Production", "false")]
    public void Without_the_flag_the_application_clock_is_the_system_clock(string environment, string? flag)
    {
        var services = new ServiceCollection();

        services.AddApplicationClock(Config(flag), new Env(environment)).Should().BeFalse();

        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<TimeProvider>().Should().BeSameAs(TimeProvider.System);
        provider.GetService<ControllableTimeProvider>().Should().BeNull();
    }

    [Fact]
    public void Development_with_the_flag_registers_one_controllable_clock()
    {
        var services = new ServiceCollection();

        services.AddApplicationClock(Config("true"), new Env("Development")).Should().BeTrue();

        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<TimeProvider>().Should().BeSameAs(provider.GetRequiredService<ControllableTimeProvider>());
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void The_flag_outside_development_fails_fast(string environment)
    {
        var act = () => new ServiceCollection().AddApplicationClock(Config("true"), new Env(environment));

        act.Should().Throw<InvalidOperationException>().WithMessage("*E2E:ControllableClock*");
    }

    [Fact]
    public void The_controllable_clock_flows_from_the_set_instant_and_resets_to_the_system_time()
    {
        var clock = new ControllableTimeProvider();
        var target = new DateTimeOffset(2027, 6, 15, 9, 0, 0, TimeSpan.Zero);

        clock.SetUtcNow(target);

        clock.GetUtcNow().Should().BeCloseTo(target, TimeSpan.FromSeconds(5));
        clock.Reset();
        clock.GetUtcNow().Should().BeCloseTo(TimeProvider.System.GetUtcNow(), TimeSpan.FromSeconds(5));
    }
}
