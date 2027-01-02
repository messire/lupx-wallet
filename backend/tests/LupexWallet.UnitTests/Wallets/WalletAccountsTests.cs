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
        wallet.FindAccountByCurrency(Eur)!.CurrentBalance.Amount.Should().Be(100m);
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
    public void RemoveAccount_PrimaryAccount_WithoutReplacement_Throws()
    {
        var (wallet, _) = WalletWithUsd();
        var eurAccount = wallet.FindAccountByCurrency(Eur)!;

        var act = () => wallet.RemoveAccount(eurAccount.Id, hasHistory: false, hasActiveReservations: false);

        act.Should().Throw<PrimaryAccountReplacementRequiredException>();
        wallet.Accounts.Should().HaveCount(2);
        wallet.PrimaryAccountId.Should().Be(eurAccount.Id);
    }

    [Fact]
    public void RemoveAccount_PrimaryAccount_WithReplacement_SwitchesPrimaryAndRemoves()
    {
        var (wallet, usd) = WalletWithUsd();
        var eurAccount = wallet.FindAccountByCurrency(Eur)!;

        wallet.RemoveAccount(eurAccount.Id, hasHistory: false, hasActiveReservations: false, usd.Id);

        wallet.PrimaryAccountId.Should().Be(usd.Id);
        wallet.DisplayCurrencyId.Should().Be(Usd, "ADR-0032 §1: the wallet currency is the primary account currency");
        wallet.Accounts.Should().ContainSingle().Which.CurrencyId.Should().Be(Usd);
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

        var act = () => wallet.RemoveAccount(wallet.Accounts[0].Id, hasHistory: false, hasActiveReservations: false);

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

        var act = () => wallet.ArchiveAccount(wallet.Accounts[0].Id, hasActiveReservations: false);

        act.Should().Throw<AccountIsLastException>();
    }

    // ---- ADR-0032 §1: the primary account ----

    [Fact]
    public void Create_FirstAccountIsThePrimaryOne()
    {
        var wallet = CreateWallet();

        wallet.PrimaryAccountId.Should().Be(wallet.Accounts[0].Id);
        wallet.PrimaryAccount.CurrencyId.Should().Be(wallet.DisplayCurrencyId);
    }

    [Fact]
    public void AddAccount_DoesNotChangeThePrimaryAccount()
    {
        var wallet = CreateWallet();
        var primary = wallet.PrimaryAccountId;

        wallet.AddAccount(AccountId.New(), Money.Zero(Usd), WalletStart);
        wallet.EnsureAccount(Gbp, AccountId.New());

        wallet.PrimaryAccountId.Should().Be(primary);
        wallet.DisplayCurrencyId.Should().Be(Eur);
    }

    [Fact]
    public void ChangePrimaryAccount_SwitchesCurrencyAndLeavesBalances()
    {
        var (wallet, usd) = WalletWithUsd();
        var eurAccount = wallet.PrimaryAccountId;

        wallet.ChangePrimaryAccount(usd.Id);

        wallet.PrimaryAccountId.Should().Be(usd.Id);
        wallet.DisplayCurrencyId.Should().Be(Usd);
        wallet.Accounts.Select(a => a.CurrentBalance).Should().Equal(new Money(100m, Eur), new Money(50m, Usd));
        wallet.Accounts.Count(a => a.Id == wallet.PrimaryAccountId).Should().Be(1);
        var changed = wallet.DomainEvents.OfType<WalletPrimaryAccountChanged>().Should().ContainSingle().Subject;
        changed.PreviousAccountId.Should().Be(eurAccount);
        changed.NewAccountId.Should().Be(usd.Id);
        var currency = wallet.DomainEvents.OfType<WalletDisplayCurrencyChanged>().Should().ContainSingle().Subject;
        currency.OldCurrencyId.Should().Be(Eur);
        currency.NewCurrencyId.Should().Be(Usd);
    }

    [Fact]
    public void ChangePrimaryAccount_Same_IsANoOp()
    {
        var wallet = CreateWallet();
        wallet.ClearDomainEvents();

        wallet.ChangePrimaryAccount(wallet.PrimaryAccountId);

        wallet.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void ChangePrimaryAccount_ForeignAccount_Throws()
    {
        var wallet = CreateWallet();
        var other = CreateWallet();

        var act = () => wallet.ChangePrimaryAccount(other.Accounts[0].Id);

        act.Should().Throw<PrimaryAccountNotInWalletException>();
        wallet.PrimaryAccountId.Should().Be(wallet.Accounts[0].Id);
    }

    [Fact]
    public void ChangePrimaryAccount_ArchivedAccount_Throws()
    {
        var (wallet, usd) = WalletWithUsd();
        wallet.ArchiveAccount(usd.Id, hasActiveReservations: false);

        var act = () => wallet.ChangePrimaryAccount(usd.Id);

        act.Should().Throw<PrimaryAccountArchivedException>();
        wallet.DisplayCurrencyId.Should().Be(Eur);
    }

    [Fact]
    public void ChangePrimaryAccount_Sequential_KeepsExactlyOnePrimary()
    {
        var (wallet, usd) = WalletWithUsd();
        var gbp = wallet.AddAccount(AccountId.New(), Money.Zero(Gbp), WalletStart);

        wallet.ChangePrimaryAccount(usd.Id);
        wallet.ChangePrimaryAccount(gbp.Id);

        wallet.PrimaryAccountId.Should().Be(gbp.Id);
        wallet.DisplayCurrencyId.Should().Be(Gbp);
    }

    [Fact]
    public void ArchiveAccount_Primary_WithoutReplacement_Throws()
    {
        var (wallet, _) = WalletWithUsd();

        var act = () => wallet.ArchiveAccount(wallet.PrimaryAccountId, hasActiveReservations: false);

        act.Should().Throw<PrimaryAccountReplacementRequiredException>();
        wallet.PrimaryAccount.IsArchived.Should().BeFalse();
    }

    [Fact]
    public void ArchiveAccount_Primary_ReplacementIsItself_Throws()
    {
        var (wallet, _) = WalletWithUsd();
        var primary = wallet.PrimaryAccountId;

        var act = () => wallet.ArchiveAccount(primary, hasActiveReservations: false, primary);

        act.Should().Throw<PrimaryAccountReplacementRequiredException>();
    }

    [Fact]
    public void ArchiveAccount_Primary_ArchivedReplacement_ThrowsAndChangesNothing()
    {
        var (wallet, usd) = WalletWithUsd();
        var gbp = wallet.AddAccount(AccountId.New(), Money.Zero(Gbp), WalletStart);
        wallet.ArchiveAccount(gbp.Id, hasActiveReservations: false);
        var primary = wallet.PrimaryAccountId;

        var act = () => wallet.ArchiveAccount(primary, hasActiveReservations: false, gbp.Id);

        act.Should().Throw<PrimaryAccountArchivedException>();
        wallet.PrimaryAccountId.Should().Be(primary);
        wallet.PrimaryAccount.IsArchived.Should().BeFalse();
        usd.IsArchived.Should().BeFalse();
    }

    [Fact]
    public void ArchiveAccount_Primary_WithReplacement_SwitchesThenArchives()
    {
        var (wallet, usd) = WalletWithUsd();
        var eurAccount = wallet.PrimaryAccountId;

        wallet.ArchiveAccount(eurAccount, hasActiveReservations: false, usd.Id).Should().BeTrue();

        wallet.PrimaryAccountId.Should().Be(usd.Id);
        wallet.GetAccount(eurAccount).IsArchived.Should().BeTrue();
        wallet.DisplayCurrencyId.Should().Be(Usd);
    }

    [Fact]
    public void ArchiveAccount_NotPrimary_IgnoresReplacement()
    {
        var (wallet, usd) = WalletWithUsd();
        var primary = wallet.PrimaryAccountId;

        wallet.ArchiveAccount(usd.Id, hasActiveReservations: false, AccountId.New());

        wallet.PrimaryAccountId.Should().Be(primary);
    }
}
