using FluentAssertions;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Infrastructure;
using LupexWallet.SharedKernel;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>
/// #174 R3: the single reserve coverage read port returns exactly what the replaced forwarding ports returned —
/// the repository reserves as they are (one repository call per method, no query of its own) and free funds by
/// <see cref="ReservationCoverage.FreeByAccount"/>.
/// </summary>
public sealed class FundReserveCoverageSourceTests
{
    private static readonly AccountId A = new(Guid.NewGuid());
    private static readonly AccountId B = new(Guid.NewGuid());
    private static readonly AccountId C = new(Guid.NewGuid());

    private readonly IFundRepository _repository = Substitute.For<IFundRepository>();

    [Fact]
    public async Task GetReservedByAccount_ReturnsTheRepositoryReservesUnchanged()
    {
        IReadOnlyList<AccountReservation> rows =
        [
            new(new WalletId(Guid.NewGuid()), A, new CurrencyId(Guid.NewGuid()), 70m),
            new(new WalletId(Guid.NewGuid()), B, new CurrencyId(Guid.NewGuid()), 30.5m),
        ];
        _repository.GetReservedByAccountAsync(Arg.Any<CancellationToken>()).Returns(rows);

        var result = await new FundReserveCoverageSource(_repository).GetReservedByAccountAsync(CancellationToken.None);

        result.Should().BeSameAs(rows);
        await _repository.Received(1).GetReservedByAccountAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetReserved_ReturnsTheRepositoryReservesForTheRequestedAccounts()
    {
        IReadOnlyDictionary<AccountId, decimal> reserved = new Dictionary<AccountId, decimal> { [A] = 200m };
        _repository.GetReservedOnAccountsAsync(Arg.Any<IReadOnlyCollection<AccountId>>(), Arg.Any<CancellationToken>())
            .Returns(reserved);

        var result = await new FundReserveCoverageSource(_repository).GetReservedAsync([A, B], CancellationToken.None);

        result.Should().BeSameAs(reserved);
        await _repository.Received(1).GetReservedOnAccountsAsync(
            Arg.Is<IReadOnlyCollection<AccountId>>(ids => ids.SequenceEqual(new[] { A, B })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetFree_IsTheSingleCalculatorOverTheRepositoryReserves_InOneRepositoryCall()
    {
        var balances = new Dictionary<AccountId, decimal> { [A] = 500m, [B] = 100m, [C] = 0m };
        IReadOnlyDictionary<AccountId, decimal> reserved = new Dictionary<AccountId, decimal> { [A] = 200m, [B] = 150m };
        _repository.GetReservedOnAccountsAsync(Arg.Any<IReadOnlyCollection<AccountId>>(), Arg.Any<CancellationToken>())
            .Returns(reserved);

        var free = await new FundReserveCoverageSource(_repository).GetFreeAsync(balances, CancellationToken.None);

        free.Should().BeEquivalentTo(ReservationCoverage.FreeByAccount(balances, reserved));
        free.Should().BeEquivalentTo(new Dictionary<AccountId, decimal> { [A] = 300m, [B] = -50m, [C] = 0m });
        await _repository.Received(1).GetReservedOnAccountsAsync(
            Arg.Is<IReadOnlyCollection<AccountId>>(ids => ids.ToHashSet().SetEquals(balances.Keys)), Arg.Any<CancellationToken>());
    }
}
