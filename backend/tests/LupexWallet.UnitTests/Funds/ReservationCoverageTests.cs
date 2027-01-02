using FluentAssertions;
using LupexWallet.Funds.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>Free funds and the reserve coverage deficit (ADR-0010 §4, B7; §7).</summary>
public sealed class ReservationCoverageTests
{
    [Theory]
    [InlineData(500, 200, 300)]
    [InlineData(100, 150, -50)]
    [InlineData(0, 0, 0)]
    public void Free_IsBalanceMinusReserved(decimal balance, decimal reserved, decimal expected) =>
        ReservationCoverage.Free(balance, reserved).Should().Be(expected);

    [Theory]
    [InlineData(500, 200, 0)]
    [InlineData(200, 200, 0)]
    [InlineData(150, 200, 50)]
    [InlineData(0, 200, 200)]
    [InlineData(-30, 200, 200)]
    [InlineData(-30, 0, 0)]
    public void WalletDeficit_IsTheUncoveredPartOfTheReserves(decimal balance, decimal reserved, decimal expected) =>
        ReservationCoverage.WalletDeficit(balance, reserved).Should().Be(expected);

    [Theory]
    [InlineData(100, 30, 30)]
    [InlineData(20, 30, 20)]
    [InlineData(20, 0, 0)]
    public void AllocationDeficit_IsCappedAtTheAllocation(decimal allocation, decimal walletDeficit, decimal expected) =>
        ReservationCoverage.AllocationDeficit(allocation, walletDeficit).Should().Be(expected);

    [Theory]
    [InlineData(500, 200, 300, 0)]
    [InlineData(150, 200, -50, 50)]
    [InlineData(-30, 200, -230, 200)]
    [InlineData(0, 0, 0, 0)]
    public void ForAccount_GivesFreeAndDeficitOfOneAccount(decimal balance, decimal reserved, decimal free, decimal deficit)
    {
        var coverage = ReservationCoverage.ForAccount(balance, reserved);

        coverage.Balance.Should().Be(balance);
        coverage.Reserved.Should().Be(reserved);
        coverage.Free.Should().Be(free);
        coverage.Deficit.Should().Be(deficit);
    }

    [Fact]
    public void FreeByAccount_SubtractsEachAccountReserveAndTreatsMissingReserveAsZero()
    {
        var a = new AccountId(Guid.NewGuid());
        var b = new AccountId(Guid.NewGuid());
        var c = new AccountId(Guid.NewGuid());
        var other = new AccountId(Guid.NewGuid());

        var free = ReservationCoverage.FreeByAccount(
            new Dictionary<AccountId, decimal> { [a] = 500m, [b] = 100m, [c] = 0m },
            new Dictionary<AccountId, decimal> { [a] = 200m, [b] = 150m, [other] = 999m });

        free.Should().BeEquivalentTo(new Dictionary<AccountId, decimal> { [a] = 300m, [b] = -50m, [c] = 0m });
    }

    [Fact]
    public void FreeByAccount_OfNoAccounts_IsEmpty() =>
        ReservationCoverage.FreeByAccount(new Dictionary<AccountId, decimal>(), new Dictionary<AccountId, decimal>())
            .Should().BeEmpty();

    [Fact]
    public void Summary_OfNoAccounts_IsZero()
    {
        var summary = default(CoverageSummary);

        summary.Balance.Should().Be(0m);
        summary.Reserved.Should().Be(0m);
        summary.Free.Should().Be(0m);
        summary.Deficit.Should().Be(0m);
    }

    [Fact]
    public void Summary_OfSeveralAccounts_SumsDeficitsPerAccount_ASurplusDoesNotCoverAnotherReserve()
    {
        // Account 1: 500 with 200 reserved (surplus 300). Account 2: 50 with 200 reserved (deficit 150).
        // Account 3: −30 with 100 reserved (deficit capped at the reserve: 100).
        var accounts = new[]
        {
            ReservationCoverage.ForAccount(500m, 200m),
            ReservationCoverage.ForAccount(50m, 200m),
            ReservationCoverage.ForAccount(-30m, 100m),
        };

        var summary = accounts.Aggregate(default(CoverageSummary), (s, a) => s.Add(a.Balance, a.Reserved, a.Deficit));

        summary.Balance.Should().Be(520m);
        summary.Reserved.Should().Be(500m);
        summary.Free.Should().Be(20m);
        summary.Deficit.Should().Be(250m);
    }

    [Fact]
    public void Summary_WhenBalanceBelowReserves_HasNegativeFree()
    {
        var summary = default(CoverageSummary).Add(100m, 150m, 50m);

        summary.Free.Should().Be(-50m);
        summary.Deficit.Should().Be(50m);
    }
}
