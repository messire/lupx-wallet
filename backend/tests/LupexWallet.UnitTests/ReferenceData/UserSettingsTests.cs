using FluentAssertions;
using LupexWallet.ReferenceData.Domain;
using Xunit;

namespace LupexWallet.UnitTests.ReferenceData;

/// <summary>ADR-0020 §1: singleton user settings — UTC by default (marked as such), explicit IANA choice, audit event.</summary>
public sealed class UserSettingsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Default_IsUtcMarkedAsDefault_WithTheFixedKey()
    {
        var settings = UserSettings.CreateDefault(Now);

        settings.Id.Should().Be(UserSettings.SingletonId);
        settings.TimeZoneId.Should().Be("UTC");
        settings.IsTimeZoneDefault.Should().BeTrue();
        settings.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void ChangeTimeZone_StoresTheZone_ClearsTheDefaultFlag_RaisesUpdated()
    {
        var settings = UserSettings.CreateDefault(Now);

        settings.ChangeTimeZone("Europe/Belgrade", Now.AddMinutes(1));

        settings.TimeZoneId.Should().Be("Europe/Belgrade");
        settings.IsTimeZoneDefault.Should().BeFalse();
        settings.UpdatedAt.Should().Be(Now.AddMinutes(1));
        settings.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<UserSettingsUpdated>();
    }

    [Fact]
    public void ChoosingUtcExplicitly_IsAChoice()
    {
        var settings = UserSettings.CreateDefault(Now);

        settings.ChangeTimeZone("UTC", Now);

        settings.TimeZoneId.Should().Be("UTC");
        settings.IsTimeZoneDefault.Should().BeFalse();
        settings.DomainEvents.Should().ContainSingle();
    }

    [Fact]
    public void SameExplicitZoneAgain_ChangesNothing()
    {
        var settings = UserSettings.CreateDefault(Now);
        settings.ChangeTimeZone("Europe/Belgrade", Now);
        settings.ClearDomainEvents();

        settings.ChangeTimeZone("Europe/Belgrade", Now.AddHours(1));

        settings.UpdatedAt.Should().Be(Now);
        settings.DomainEvents.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Central Europe Standard Time")]
    [InlineData("Europe/Nowhere")]
    [InlineData("")]
    public void UnknownOrWindowsZone_IsRejected(string zone)
    {
        var settings = UserSettings.CreateDefault(Now);

        var act = () => settings.ChangeTimeZone(zone, Now);

        act.Should().Throw<InvalidTimeZoneIdException>();
        settings.TimeZoneId.Should().Be("UTC");
        settings.IsTimeZoneDefault.Should().BeTrue();
    }
}
