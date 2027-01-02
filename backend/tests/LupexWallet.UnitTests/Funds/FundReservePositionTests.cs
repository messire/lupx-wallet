using FluentAssertions;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>
/// Reserve positions (ADR-0032 §2; issue #157): a stable id, an optional account (null — the whole wallet), the own currency; one
/// position per wallet, scope and currency; the account-level legacy paths act on the account's single position; the release of a
/// payment and its restore go through the position id.
/// </summary>
public sealed class FundReservePositionTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly WalletId Wallet = new(Guid.NewGuid());
    private static readonly WalletId OtherWallet = new(Guid.NewGuid());
    private static readonly AccountId UsdAccount = new(Guid.NewGuid());

    private static Fund CreateFund() => Fund.Create(FundId.New(), "Отпуск", 1000m, Usd, null, null, null);

    [Fact]
    public void Reserve_same_wallet_scope_and_currency_increases_one_position_with_a_stable_id()
    {
        var fund = CreateFund();

        var first = fund.Reserve(Wallet, UsdAccount, Usd, 10m);
        var again = fund.Reserve(Wallet, UsdAccount, Usd, 5m);

        again.Id.Should().Be(first.Id).And.NotBe(Guid.Empty);
        fund.Allocations.Should().ContainSingle().Which.Amount.Should().Be(15m);
        fund.DomainEvents.OfType<FundReserved>().Should().OnlyContain(e => e.AllocationId == first.Id && e.AccountId == UsdAccount);
    }

    [Fact]
    public void Different_currencies_and_scopes_of_one_fund_coexist_as_separate_positions()
    {
        var fund = CreateFund();

        var addressedUsd = fund.Reserve(Wallet, UsdAccount, Usd, 10m);
        var addressedEur = fund.Reserve(Wallet, UsdAccount, Eur, 3m);
        var generalEur = fund.Reserve(Wallet, null, Eur, 7m);
        var generalEurAgain = fund.Reserve(Wallet, null, Eur, 1m);

        new[] { addressedUsd.Id, addressedEur.Id, generalEur.Id }.Should().OnlyHaveUniqueItems();
        generalEurAgain.Id.Should().Be(generalEur.Id, "the uniqueness holds also without an account");
        generalEur.IsWalletWide.Should().BeTrue();
        generalEur.Amount.Should().Be(8m);
        fund.DomainEvents.OfType<FundReserved>().Last().AccountId.Should().BeNull();
    }

    [Fact]
    public void Reserve_on_an_account_already_holding_a_position_of_another_wallet_is_refused()
    {
        var fund = CreateFund();
        fund.Reserve(Wallet, UsdAccount, Usd, 10m);

        var act = () => fund.Reserve(OtherWallet, UsdAccount, Eur, 1m);

        act.Should().Throw<FundAccountNotInWalletException>();
        fund.Allocations.Should().ContainSingle();
    }

    [Fact]
    public void Release_by_position_id_decreases_exactly_that_position_in_its_currency()
    {
        var fund = CreateFund();
        var usd = fund.Reserve(Wallet, UsdAccount, Usd, 10m);
        var general = fund.Reserve(Wallet, null, Eur, 7m);

        fund.Release(general.Id, 7m);

        general.Amount.Should().Be(0m, "a zero position keeps the history");
        usd.Amount.Should().Be(10m);
        fund.DomainEvents.OfType<FundReleased>().Single().Should().Match<FundReleased>(e =>
            e.AllocationId == general.Id && e.AccountId == null && e.CurrencyId == Eur && e.Amount == 7m);
        var tooMuch = () => fund.Release(usd.Id, 11m);
        tooMuch.Should().Throw<FundReleaseExceedsAllocationException>();
    }

    [Fact]
    public void A_payment_release_is_remembered_per_position_and_restored_exactly_once()
    {
        var fund = CreateFund();
        var position = fund.Reserve(Wallet, UsdAccount, Usd, 30m);
        var operation = new OperationId(Guid.NewGuid());

        fund.ReleaseForPayment(operation, [FundTestExtensions.SameCurrencyLine(position.Id, UsdAccount, 20m)]);
        fund.LinkedReleases.Should().ContainSingle().Which.AllocationId.Should().Be(position.Id);

        fund.RestorePaymentRelease(operation).Should().Be(20m);
        fund.RestorePaymentRelease(operation).Should().Be(0m);
        position.Amount.Should().Be(30m);
        fund.DomainEvents.OfType<FundReserved>().Last().AllocationId.Should().Be(position.Id);
    }

    [Fact]
    public void A_general_position_is_released_by_a_payment_line_and_restored_to_the_same_position()
    {
        var fund = CreateFund();
        var general = fund.Reserve(Wallet, null, Eur, 30m);
        var operation = OperationId.New();

        fund.ReleaseForPayment(operation, [new PaymentReleaseLine(general.Id, UsdAccount, 22m, 20m, 0.909090m, ReleaseRateKind.Historical, new DateOnly(2026, 1, 1))]);

        general.Amount.Should().Be(10m);
        var line = fund.LinkedReleases.Should().ContainSingle().Subject;
        (line.AccountId, line.SourceAccountId, line.SourceAmount, line.Rate, line.RateKind).Should()
            .Be(((AccountId?)null, UsdAccount, 22m, (decimal?)0.909090m, ReleaseRateKind.Historical));
        fund.RestorePaymentRelease(operation).Should().Be(20m);
        general.Amount.Should().Be(30m);
    }

    [Fact]
    public void The_account_level_release_refuses_to_guess_between_several_positions_on_one_account()
    {
        var fund = CreateFund();
        fund.Reserve(Wallet, UsdAccount, Usd, 10m);
        fund.Reserve(Wallet, UsdAccount, Eur, 10m);

        var release = () => fund.Release(UsdAccount, 1m);

        release.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Close_releases_every_position_including_general_ones()
    {
        var fund = CreateFund();
        fund.Reserve(Wallet, UsdAccount, Usd, 10m);
        fund.Reserve(Wallet, null, Eur, 5m);

        fund.Close();

        fund.Allocations.Should().OnlyContain(a => a.Amount == 0m);
        fund.DomainEvents.OfType<FundReleased>().Should().HaveCount(2).And.OnlyContain(e => e.Reason == FundReleaseReason.FundClosed);
        var delete = () => fund.EnsureCanBeDeleted();
        delete.Should().Throw<FundDeletionNotAllowedException>();
    }
}
