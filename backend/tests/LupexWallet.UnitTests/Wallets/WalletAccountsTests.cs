using FluentAssertions;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Domain;
using Xunit;

namespace LupexWallet.UnitTests.Wallets;

/// <summary>
/// Accounts inside the Wallet aggregate (ADR-0012 §1, М1, М5, М16; ADR-0013 §1, §9; К4, К8, К10 = Б):
/// one account per currency, the last account, history, reserve, archive and automatic unarchive.
/// </summary>
public sealed class WalletAccountsTests
{
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Gbp = new(Guid.NewGuid());
    private static readonly DateOnly WalletStart = new(2026, 1, 1);

    private static Wallet CreateWallet(decimal initial = 100m) =>
        Wallet.Create(
            WalletId.New(), "Кошелёк", new WalletTypeId(Guid.NewGuid()), new Money(initial, Eur), WalletStart,
            null, includeInTotal: true, displayOrder: 0, color: null, icon: null, isFirstWallet: false);

    private static (Wallet Wallet, Account Usd) WalletWithUsd()
    {
        var wallet = CreateWallet();
        var usd = wallet.AddAccount(AccountId.New(), new Money(50m, Usd), new DateOnly(2026, 2, 1));
        wallet.ClearDomainEvents();
        return (wallet, usd);
    }

    [Fact]
    public void Create_WalletGetsOneAccountWithTheWalletIdAndDisplayCurrency()
    {
        var wallet = CreateWallet(100m);

        var account = wallet.Accounts.Should().ContainSingle().Subject;
        account.Id.Should().Be(AccountId.OfMigratedWallet(wallet.Id), "ADR-0013 §2: the first account reuses the wallet id");
        account.CurrencyId.Should().Be(Eur);
        account.InitialBalance.Should().Be(new Money(100m, Eur));
        account.CurrentBalance.Should().Be(new Money(100m, Eur));
        account.AccountingStartDate.Should().Be(WalletStart);
        account.IsArchived.Should().BeFalse();
        wallet.DisplayCurrencyId.Should().Be(Eur);
        wallet.DomainEvents.OfType<AccountAdded>().Should().ContainSingle()
            .Which.IsAutomatic.Should().BeFalse();
    }

    [Fact]
    public void AddAccount_NewCurrency_AddsAccountWithOwnStartDateAndRaisesAccountAdded()
    {
        var wallet = CreateWallet();
        wallet.ClearDomainEvents();
        var start = new DateOnly(2026, 3, 10);

        var account = wallet.AddAccount(AccountId.New(), new Money(25m, Usd), start);

        wallet.Accounts.Should().HaveCount(2);
        account.AccountingStartDate.Should().Be(start, "К4: own start date of a manually added account");
        account.CurrentBalance.Should().Be(new Money(25m, Usd));
        var added = wallet.DomainEvents.OfType<AccountAdded>().Should().ContainSingle().Subject;
        added.AccountId.Should().Be(account.Id);
        added.IsAutomatic.Should().BeFalse();
    }

    [Fact]
    public void AddAccount_CurrencyAlreadyPresent_Throws()
    {
        var wallet = CreateWallet();

        var act = () => wallet.AddAccount(AccountId.New(), new Money(1m, Eur), WalletStart);

        act.Should().Throw<AccountCurrencyExistsException>();
    }

    [Fact]
    public void AddAccount_CurrencyOfAnArchivedAccount_Throws()
    {
        var (wallet, usd) = WalletWithUsd();
        wallet.ArchiveAccount(usd.Id, hasActiveReservations: false);

        var act = () => wallet.AddAccount(AccountId.New(), new Money(1m, Usd), WalletStart);

        act.Should().Throw<AccountCurrencyExistsException>("М1: an archived account occupies its currency");
    }

    [Fact]
    public void EnsureAccount_MissingCurrency_CreatesAutomaticAccountWithZeroBalanceAndWalletStartDate()
    {
        var wallet = CreateWallet();
        wallet.ClearDomainEvents();
        var newId = AccountId.New();

        var account = wallet.EnsureAccount(Gbp, newId);

        account.Id.Should().Be(newId);
        account.CurrentBalance.Should().Be(Money.Zero(Gbp));
        account.AccountingStartDate.Should().Be(WalletStart, "К4: an automatic account gets the wallet date");
        wallet.DomainEvents.OfType<AccountAdded>().Should().ContainSingle().Which.IsAutomatic.Should().BeTrue();
    }

    [Fact]
    public void EnsureAccount_ExistingActiveAccount_ReturnsItWithoutEvents()
    {
        var (wallet, usd) = WalletWithUsd();

        var account = wallet.EnsureAccount(Usd, AccountId.New());

        account.Should().BeSameAs(usd);
        wallet.Accounts.Should().HaveCount(2);
        wallet.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void EnsureAccount_ArchivedAccountOfTheCurrency_UnarchivesItAndRaisesAccountUnarchived()
    {
        var (wallet, usd) = WalletWithUsd();
        wallet.ArchiveAccount(usd.Id, hasActiveReservations: false);
        wallet.ClearDomainEvents();

        var account = wallet.EnsureAccount(Usd, AccountId.New());

        account.Should().BeSameAs(usd, "М1: no second account of the same currency");
        account.IsArchived.Should().BeFalse("К10 = Б: a new operation in its currency returns the account from the archive");
        wallet.DomainEvents.OfType<AccountUnarchived>().Should().ContainSingle()
            .Which.AccountId.Should().Be(usd.Id);
        wallet.DomainEvents.OfType<AccountAdded>().Should().BeEmpty();
    }

    [Fact]
    public void ApplyAccountDelta_MatchingCurrency_ChangesOnlyThatAccountAndRaisesBalanceChangedWithAccount()
    {
        var (wallet, usd) = WalletWithUsd();

        wallet.ApplyAccountDelta(usd.Id, new Money(-20m, Usd));

        usd.CurrentBalance.Amount.Should().Be(30m);
        usd.InitialBalance.Amount.Should().Be(50m);
        wallet.DefaultAccount.CurrentBalance.Amount.Should().Be(100m);
        var changed = wallet.DomainEvents.OfType<WalletBalanceChanged>().Should().ContainSingle().Subject;
        changed.AccountId.Should().Be(usd.Id);
        changed.Delta.Should().Be(new Money(-20m, Usd));
    }

    [Fact]
    public void ApplyAccountDelta_OtherCurrency_Throws()
    {
        var (wallet, usd) = WalletWithUsd();

        var act = () => wallet.ApplyAccountDelta(usd.Id, new Money(1m, Eur));

        act.Should().Throw<AccountCurrencyMismatchException>();
    }

    [Fact]
    public void ApplyAccountDelta_ArchivedAccount_IsAppliedAndKeepsTheArchive()
    {
        var (wallet, usd) = WalletWithUsd();
        wallet.ArchiveAccount(usd.Id, hasActiveReservations: false);

        wallet.ApplyAccountDelta(usd.Id, new Money(5m, Usd));

        usd.CurrentBalance.Amount.Should().Be(55m);
        usd.IsArchived.Should().BeTrue("effects of existing operations (delete/restore) do not unarchive");
    }

    [Fact]
    public void ApplyAccountDelta_UnknownAccount_Throws()
    {
        var wallet = CreateWallet();

        var act = () => wallet.ApplyAccountDelta(AccountId.New(), new Money(1m, Eur));

        act.Should().Throw<AccountNotFoundException>();
    }

    [Fact]
    public void ApplyBalanceDelta_LegacyWalletLevelDelta_GoesToTheAccountOfTheDeltaCurrency()
    {
        var (wallet, usd) = WalletWithUsd();

        wallet.ApplyBalanceDelta(new Money(10m, Usd));

        usd.CurrentBalance.Amount.Should().Be(60m);
        wallet.DomainEvents.OfType<WalletBalanceChanged>().Single().AccountId.Should().Be(usd.Id);
    }

    [Fact]
    public void RemoveAccount_WithoutHistory_RemovesItAndRaisesAccountRemoved()
    {
        var (wallet, usd) = WalletWithUsd();

        wallet.RemoveAccount(usd.Id, hasHistory: false, hasActiveReservations: false);

        wallet.Accounts.Should().ContainSingle().Which.CurrencyId.Should().Be(Eur);
        var removed = wallet.DomainEvents.OfType<AccountRemoved>().Should().ContainSingle().Subject;
        removed.AccountId.Should().Be(usd.Id);
        removed.CurrencyId.Should().Be(Usd);
    }

    [Fact]
    public void RemoveAccount_DisplayCurrencyAccount_KeepsTheDisplayCurrency()
    {
        var (wallet, _) = WalletWithUsd();
        var eurAccount = wallet.FindAccountByCurrency(Eur)!;

        wallet.RemoveAccount(eurAccount.Id, hasHistory: false, hasActiveReservations: false);

        wallet.DisplayCurrencyId.Should().Be(Eur, "М14: the display currency does not need an account");
        wallet.DefaultAccount.CurrencyId.Should().Be(Usd);
    }

    [Fact]
    public void RemoveAccount_WithHistory_ThrowsAccountHasHistory()
    {
        var (wallet, usd) = WalletWithUsd();

        var act = () => wallet.RemoveAccount(usd.Id, hasHistory: true, hasActiveReservations: false);

        act.Should().Throw<AccountHasHistoryException>();
        wallet.Accounts.Should().HaveCount(2);
    }

    [Fact]
    public void RemoveAccount_WithReservation_ThrowsAccountHasReservations()
    {
        var (wallet, usd) = WalletWithUsd();

        var act = () => wallet.RemoveAccount(usd.Id, hasHistory: false, hasActiveReservations: true);

        act.Should().Throw<AccountHasReservationsException>();
    }

    [Fact]
    public void RemoveAccount_LastAccount_ThrowsAccountIsLast()
    {
        var wallet = CreateWallet();

        var act = () => wallet.RemoveAccount(wallet.DefaultAccount.Id, hasHistory: false, hasActiveReservations: false);

        act.Should().Throw<AccountIsLastException>();
    }

    [Fact]
    public void RemoveAccount_LastNotArchivedAccount_ThrowsAccountIsLast()
    {
        var (wallet, usd) = WalletWithUsd();
        wallet.ArchiveAccount(usd.Id, hasActiveReservations: false);

        var act = () => wallet.RemoveAccount(wallet.FindAccountByCurrency(Eur)!.Id, hasHistory: false, hasActiveReservations: false);

        act.Should().Throw<AccountIsLastException>("К10: a wallet keeps at least one not archived account");
    }

    [Fact]
    public void RemoveAccount_ArchivedAccountWithoutHistory_IsRemoved()
    {
        var (wallet, usd) = WalletWithUsd();
        wallet.ArchiveAccount(usd.Id, hasActiveReservations: false);

        wallet.RemoveAccount(usd.Id, hasHistory: false, hasActiveReservations: false);

        wallet.Accounts.Should().ContainSingle();
    }

    [Fact]
    public void ArchiveAccount_SetsArchivedAndRaisesAccountArchived()
    {
        var (wallet, usd) = WalletWithUsd();

        wallet.ArchiveAccount(usd.Id, hasActiveReservations: false).Should().BeTrue();

        usd.IsArchived.Should().BeTrue();
        wallet.DomainEvents.OfType<AccountArchived>().Should().ContainSingle().Which.AccountId.Should().Be(usd.Id);
    }

    [Fact]
    public void ArchiveAccount_Twice_IsANoOpWithoutEvent()
    {
        var (wallet, usd) = WalletWithUsd();
        wallet.ArchiveAccount(usd.Id, hasActiveReservations: false);
        wallet.ClearDomainEvents();

        wallet.ArchiveAccount(usd.Id, hasActiveReservations: true).Should().BeFalse();

        wallet.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void ArchiveAccount_WithReservation_Throws()
    {
        var (wallet, usd) = WalletWithUsd();

        var act = () => wallet.ArchiveAccount(usd.Id, hasActiveReservations: true);

        act.Should().Throw<AccountHasReservationsException>();
        usd.IsArchived.Should().BeFalse();
    }

    [Fact]
    public void ArchiveAccount_LastNotArchivedAccount_Throws()
    {
        var wallet = CreateWallet();

        var act = () => wallet.ArchiveAccount(wallet.DefaultAccount.Id, hasActiveReservations: false);

        act.Should().Throw<AccountIsLastException>();
    }

    [Fact]
    public void ChangeDisplayCurrency_AnyCurrency_RaisesEventAndLeavesBalances()
    {
        var wallet = CreateWallet(100m);
        wallet.ClearDomainEvents();

        wallet.ChangeDisplayCurrency(Gbp);

        wallet.DisplayCurrencyId.Should().Be(Gbp);
        wallet.DefaultAccount.CurrentBalance.Should().Be(new Money(100m, Eur), "the first account stays when there is none in the display currency");
        var changed = wallet.DomainEvents.OfType<WalletDisplayCurrencyChanged>().Should().ContainSingle().Subject;
        changed.OldCurrencyId.Should().Be(Eur);
        changed.NewCurrencyId.Should().Be(Gbp);
    }

    [Fact]
    public void ChangeDisplayCurrency_Same_IsANoOp()
    {
        var wallet = CreateWallet();
        wallet.ClearDomainEvents();

        wallet.ChangeDisplayCurrency(Eur);

        wallet.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void ChangeCurrency_Deprecated_WalletWithSeveralAccounts_Throws()
    {
        var (wallet, _) = WalletWithUsd();

        var act = () => wallet.ChangeCurrency(Gbp, hasHistory: false);

        act.Should().Throw<WalletHasSeveralAccountsException>();
    }

    [Fact]
    public void ChangeCurrency_Deprecated_SingleAccount_ChangesAccountAndDisplayCurrencyKeepingTheAccountId()
    {
        var wallet = CreateWallet();
        var accountId = wallet.DefaultAccount.Id;

        wallet.ChangeCurrency(Gbp, hasHistory: false);

        wallet.DefaultAccount.Id.Should().Be(accountId);
        wallet.DefaultAccount.CurrencyId.Should().Be(Gbp);
        wallet.DisplayCurrencyId.Should().Be(Gbp);
    }
}
