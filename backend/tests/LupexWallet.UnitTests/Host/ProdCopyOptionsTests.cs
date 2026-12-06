using FluentAssertions;
using LupexWallet.Api.Maintenance;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace LupexWallet.UnitTests.Host;

/// <summary>ADR-0016: копирование с прода доступно только при явном включении, со строкой источника и не в Railway production.</summary>
public sealed class ProdCopyOptionsTests
{
    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    [Fact]
    public void NotConfigured_IsUnavailable() =>
        ProdCopyOptions.IsAvailable(Config()).Should().BeFalse();

    [Fact]
    public void EnabledWithSource_OnStaging_IsAvailable() =>
        ProdCopyOptions.IsAvailable(Config(
            ("ProdCopy:Enabled", "true"),
            ("ProdCopy:SourceConnectionString", "Host=prod;Username=reader"),
            ("RAILWAY_ENVIRONMENT_NAME", "staging"))).Should().BeTrue();

    [Fact]
    public void EnabledWithoutSource_IsUnavailable() =>
        ProdCopyOptions.IsAvailable(Config(("ProdCopy:Enabled", "true"))).Should().BeFalse();

    [Fact]
    public void SourceWithoutEnabled_IsUnavailable() =>
        ProdCopyOptions.IsAvailable(Config(("ProdCopy:SourceConnectionString", "Host=prod"))).Should().BeFalse();

    [Theory]
    [InlineData("production")]
    [InlineData("Production")]
    public void OnRailwayProduction_IsUnavailableEvenWhenConfigured(string environment) =>
        ProdCopyOptions.IsAvailable(Config(
            ("ProdCopy:Enabled", "true"),
            ("ProdCopy:SourceConnectionString", "Host=prod;Username=reader"),
            ("RAILWAY_ENVIRONMENT_NAME", environment))).Should().BeFalse();
}
