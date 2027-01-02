using FluentAssertions;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using LupexWallet.Wallets.Domain;
using LupexWallet.Wallets.Infrastructure;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.Wallets;

/// <summary>
/// Account use cases (POST/DELETE /wallets/{id}/accounts, …/archive, PATCH displayCurrencyId), the wallet
/// read model in the display currency (WalletViewBuilder over IAccountBalanceConverter) and the account members
/// of IWalletBalanceGateway — with fakes of the other modules' ports (Operations, Funds, ExchangeRates).
/// </summary>
public sealed class AccountCommandHandlersTests
{
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Usd = new(Guid.NewGuid());

    private readonly IWalletsUnitOfWork _unitOfWork = Substitute.For<IWalletsUnitOfWork>();

    private static Wallet CreateWallet() =>
        Wallet.Create(
            WalletId.New(), "Кошелёк", new WalletTypeId(Guid.NewGuid()), new Money(100m, Eur), new DateOnly(2026, 1, 1),
            null, includeInTotal: true, displayOrder: 0, color: null, icon: null, isFirstWallet: false);

    private static IWalletRepository RepositoryReturning(Wallet? wallet)
    {
        var repository = Substitute.For<IWalletRepository>();
        repository.GetByIdAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>()).Returns(wallet);
        repository.GetByAccountIdAsync(Arg.Any<AccountId>(), Arg.Any<CancellationToken>()).Returns(wallet);
        repository.GetSnapshotByIdAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>()).Returns(wallet);
        repository.GetSnapshotByAccountIdAsync(Arg.Any<AccountId>(), Arg.Any<CancellationToken>()).Returns(wallet);
        repository.GetCurrentByIdAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>()).Returns(wallet);
        repository.GetCurrentByAccountIdAsync(Arg.Any<AccountId>(), Arg.Any<CancellationToken>()).Returns(wallet);
        return repository;
    }

    private static IAccountHistorySource[] History(bool hasHistory)
    {
        var source = Substitute.For<IAccountHistorySource>();
        source.HasHistoryAsync(Arg.Any<AccountId>(), Arg.Any<CancellationToken>()).Returns(hasHistory);
        source.GetAccountsWithHistoryAsync(Arg.Any<IReadOnlyCollection<AccountId>>(), Arg.Any<CancellationToken>())
            .Returns(call => (IReadOnlySet<AccountId>)(hasHistory ? call.Arg<IReadOnlyCollection<AccountId>>().ToHashSet() : new HashSet<AccountId>()));
        return [source];
    }

    private static IAccountReservationProbe[] Reservations(bool hasReservations)
    {
        var probe = Substitute.For<IAccountReservationProbe>();
        probe.HasActiveReservationsAsync(Arg.Any<AccountId>(), Arg.Any<CancellationToken>()).Returns(hasReservations);
        return [probe];
    }

    private static ICurrencyActivation ActivationReturning(CurrencyId? currencyId)
    {
        var activation = Substitute.For<ICurrencyActivation>();
        activation.EnsureActiveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(currencyId is { } id ? new CurrencyLookupResult(id, "USD") : null);
        return activation;
    }

    private static ICurrencyLookup LookupReturning(bool exists)
    {
        var lookup = Substitute.For<ICurrencyLookup>();
        lookup.GetAsync(Arg.Any<CurrencyId>(), Arg.Any<CancellationToken>())
            .Returns(call => exists ? new CurrencyLookupResult(call.Arg<CurrencyId>(), "XXX") : null);
        return lookup;
    }

    // ---- AddAccountCommand ----

    [Fact]
    public async Task AddAccount_NewCurrency_LocksWalletAddsAccountAndSaves()
    {
        var wallet = CreateWallet();
        var handler = new AddAccountCommandHandler(RepositoryReturning(wallet), _unitOfWork, ActivationReturning(Usd), TestBusinessDate.Utc);

        var dto = await handler.Handle(new AddAccountCommand(wallet.Id.Value, "USD", 30m, new DateOnly(2026, 5, 1)), CancellationToken.None);

        dto.CurrencyId.Should().Be(Usd.Value);
        dto.WalletId.Should().Be(wallet.Id.Value);
        dto.InitialBalanceAmount.Should().Be(30m);
        dto.CurrentBalanceAmount.Should().Be(30m);
        dto.AccountingStartDate.Should().Be(new DateOnly(2026, 5, 1));
        dto.HasHistory.Should().BeFalse();
        wallet.Accounts.Should().HaveCount(2);
        Received.InOrder(() =>
        {
            _unitOfWork.AcquireWalletLockAsync(wallet.Id, Arg.Any<CancellationToken>());
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task AddAccount_NoStartDate_DefaultsToToday()
    {
        var wallet = CreateWallet();
        var handler = new AddAccountCommandHandler(RepositoryReturning(wallet), _unitOfWork, ActivationReturning(Usd), TestBusinessDate.Utc);

        var dto = await handler.Handle(new AddAccountCommand(wallet.Id.Value, "USD", 0m, null), CancellationToken.None);

        dto.AccountingStartDate.Should().Be(DateOnly.FromDateTime(DateTime.UtcNow), "К4: by default — today");
    }

    [Fact]
    public async Task AddAccount_UnknownCurrency_ThrowsCurrencyReferenceNotFound()
    {
        var wallet = CreateWallet();
        var handler = new AddAccountCommandHandler(RepositoryReturning(wallet), _unitOfWork, ActivationReturning(null), TestBusinessDate.Utc);

        var act = () => handler.Handle(new AddAccountCommand(wallet.Id.Value, "ZZZ", 0m, null), CancellationToken.None);

        await act.Should().ThrowAsync<CurrencyReferenceNotFoundException>();
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddAccount_ExistingCurrency_ThrowsAccountCurrencyExists()
    {
        var wallet = CreateWallet();
        var handler = new AddAccountCommandHandler(RepositoryReturning(wallet), _unitOfWork, ActivationReturning(Eur), TestBusinessDate.Utc);

        var act = () => handler.Handle(new AddAccountCommand(wallet.Id.Value, "EUR", 0m, null), CancellationToken.None);

        await act.Should().ThrowAsync<AccountCurrencyExistsException>();
    }

    [Fact]
    public async Task AddAccount_UnknownWallet_ThrowsWalletNotFound()
    {
        var handler = new AddAccountCommandHandler(RepositoryReturning(null), _unitOfWork, ActivationReturning(Usd), TestBusinessDate.Utc);

        var act = () => handler.Handle(new AddAccountCommand(Guid.NewGuid(), "USD", 0m, null), CancellationToken.None);

        await act.Should().ThrowAsync<WalletNotFoundException>();
    }

    // ---- DeleteAccountCommand ----

    [Fact]
    public async Task DeleteAccount_WithoutHistoryAndReserve_RemovesAndSaves()
    {
        var wallet = CreateWallet();
        var usd = wallet.AddAccount(AccountId.New(), Money.Zero(Usd), new DateOnly(2026, 1, 1));
        var handler = new DeleteAccountCommandHandler(RepositoryReturning(wallet), _unitOfWork, History(false), Reservations(false));

        await handler.Handle(new DeleteAccountCommand(wallet.Id.Value, usd.Id.Value), CancellationToken.None);

        wallet.Accounts.Should().ContainSingle();
        await _unitOfWork.Received(1).AcquireWalletLockAsync(wallet.Id, Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteAccount_WithHistory_ThrowsAccountHasHistory()
    {
        var wallet = CreateWallet();
        var usd = wallet.AddAccount(AccountId.New(), Money.Zero(Usd), new DateOnly(2026, 1, 1));
        var handler = new DeleteAccountCommandHandler(RepositoryReturning(wallet), _unitOfWork, History(true), Reservations(false));

        var act = () => handler.Handle(new DeleteAccountCommand(wallet.Id.Value, usd.Id.Value), CancellationToken.None);

        await act.Should().ThrowAsync<AccountHasHistoryException>();
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteAccount_WithReserve_ThrowsAccountHasReservations()
    {
        var wallet = CreateWallet();
        var usd = wallet.AddAccount(AccountId.New(), Money.Zero(Usd), new DateOnly(2026, 1, 1));
        var handler = new DeleteAccountCommandHandler(RepositoryReturning(wallet), _unitOfWork, History(false), Reservations(true));

        var act = () => handler.Handle(new DeleteAccountCommand(wallet.Id.Value, usd.Id.Value), CancellationToken.None);

        await act.Should().ThrowAsync<AccountHasReservationsException>();
    }

    [Fact]
    public async Task DeleteAccount_AccountOfAnotherWallet_ThrowsAccountNotFound()
    {
        var wallet = CreateWallet();
        var handler = new DeleteAccountCommandHandler(RepositoryReturning(wallet), _unitOfWork, History(false), Reservations(false));

        var act = () => handler.Handle(new DeleteAccountCommand(wallet.Id.Value, Guid.NewGuid()), CancellationToken.None);

        await act.Should().ThrowAsync<AccountNotFoundException>();
    }

    [Fact]
    public async Task DeleteAccount_NoHistorySourceRegistered_IsAConfigurationError()
    {
        var wallet = CreateWallet();
        var usd = wallet.AddAccount(AccountId.New(), Money.Zero(Usd), new DateOnly(2026, 1, 1));
        var handler = new DeleteAccountCommandHandler(RepositoryReturning(wallet), _unitOfWork, [], Reservations(false));

        var act = () => handler.Handle(new DeleteAccountCommand(wallet.Id.Value, usd.Id.Value), CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    // ---- ArchiveAccountCommand ----

    [Fact]
    public async Task ArchiveAccount_ReturnsArchivedAccountWithHistoryFlag()
    {
        var wallet = CreateWallet();
        var usd = wallet.AddAccount(AccountId.New(), Money.Zero(Usd), new DateOnly(2026, 1, 1));
        var builder = new WalletViewBuilder(Substitute.For<IAccountBalanceConverter>(), History(true));
        var handler = new ArchiveAccountCommandHandler(RepositoryReturning(wallet), _unitOfWork, Reservations(false), builder);

        var dto = await handler.Handle(new ArchiveAccountCommand(wallet.Id.Value, usd.Id.Value), CancellationToken.None);

        dto.IsArchived.Should().BeTrue();
        dto.HasHistory.Should().BeTrue();
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ArchiveAccount_AlreadyArchived_ReturnsItWithoutAskingProbesOrSaving()
    {
        var wallet = CreateWallet();
        var usd = wallet.AddAccount(AccountId.New(), Money.Zero(Usd), new DateOnly(2026, 1, 1));
        wallet.ArchiveAccount(usd.Id, hasActiveReservations: false);
        var probes = Reservations(true);
        var handler = new ArchiveAccountCommandHandler(
            RepositoryReturning(wallet), _unitOfWork, probes, WalletCommandHandlersTests.ViewBuilder());

        var dto = await handler.Handle(new ArchiveAccountCommand(wallet.Id.Value, usd.Id.Value), CancellationToken.None);

        dto.IsArchived.Should().BeTrue();
        await probes[0].DidNotReceiveWithAnyArgs().HasActiveReservationsAsync(default, default);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ArchiveAccount_WithReserve_Throws()
    {
        var wallet = CreateWallet();
        var usd = wallet.AddAccount(AccountId.New(), Money.Zero(Usd), new DateOnly(2026, 1, 1));
        var handler = new ArchiveAccountCommandHandler(
            RepositoryReturning(wallet), _unitOfWork, Reservations(true), WalletCommandHandlersTests.ViewBuilder());

        var act = () => handler.Handle(new ArchiveAccountCommand(wallet.Id.Value, usd.Id.Value), CancellationToken.None);

        await act.Should().ThrowAsync<AccountHasReservationsException>();
    }

    // ---- UpdateWalletCommand: primary account (ADR-0032 §1) ----

    private UpdateWalletCommandHandler UpdateHandler(Wallet wallet)
    {
        var walletTypes = Substitute.For<IWalletTypeLookup>();
        walletTypes.GetAsync(Arg.Any<WalletTypeId>(), Arg.Any<CancellationToken>())
            .Returns(new WalletTypeLookupResult(wallet.WalletTypeId, "Тип", true));
        return new UpdateWalletCommandHandler(
            RepositoryReturning(wallet), _unitOfWork, walletTypes, WalletCommandHandlersTests.ViewBuilder());
    }

    [Fact]
    public async Task UpdateWallet_PrimaryAccount_ChangesWalletCurrencyUnderTheWalletLock()
    {
        var wallet = CreateWallet();
        var usd = wallet.AddAccount(AccountId.New(), new Money(10m, Usd), new DateOnly(2026, 1, 1));

        var dto = await UpdateHandler(wallet).Handle(
            new UpdateWalletCommand(wallet.Id.Value, "Кошелёк", wallet.WalletTypeId.Value, null, true, 0, null, null, PrimaryAccountId: usd.Id.Value),
            CancellationToken.None);

        wallet.PrimaryAccountId.Should().Be(usd.Id);
        dto.PrimaryAccountId.Should().Be(usd.Id.Value);
        dto.DisplayCurrencyId.Should().Be(Usd.Value, "the wallet currency follows the primary account");
        Received.InOrder(() =>
        {
            _unitOfWork.AcquireWalletLockAsync(wallet.Id, Arg.Any<CancellationToken>());
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task UpdateWallet_DeprecatedDisplayCurrency_SelectsTheActiveAccountOfThatCurrency()
    {
        var wallet = CreateWallet();
        var usd = wallet.AddAccount(AccountId.New(), Money.Zero(Usd), new DateOnly(2026, 1, 1));

        var dto = await UpdateHandler(wallet).Handle(
            new UpdateWalletCommand(wallet.Id.Value, "Кошелёк", wallet.WalletTypeId.Value, null, true, 0, null, null, Usd.Value),
            CancellationToken.None);

        wallet.PrimaryAccountId.Should().Be(usd.Id);
        dto.DisplayCurrencyId.Should().Be(Usd.Value);
        dto.Accounts.Select(a => a.CurrencyId).Should().Equal([Eur.Value, Usd.Value], "the account currency is immutable (ADR-0014 §7)");
    }

    [Fact]
    public async Task UpdateWallet_DisplayCurrencyWithoutActiveAccount_Throws()
    {
        var wallet = CreateWallet();

        var act = () => UpdateHandler(wallet).Handle(
            new UpdateWalletCommand(wallet.Id.Value, "Кошелёк", wallet.WalletTypeId.Value, null, true, 0, null, null, Usd.Value),
            CancellationToken.None);

        await act.Should().ThrowAsync<DisplayCurrencyWithoutAccountException>();
        wallet.DisplayCurrencyId.Should().Be(Eur);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateWallet_ForeignPrimaryAccount_Throws()
    {
        var wallet = CreateWallet();

        var act = () => UpdateHandler(wallet).Handle(
            new UpdateWalletCommand(wallet.Id.Value, "Кошелёк", wallet.WalletTypeId.Value, null, true, 0, null, null, PrimaryAccountId: Guid.NewGuid()),
            CancellationToken.None);

        await act.Should().ThrowAsync<PrimaryAccountNotInWalletException>();
    }

    [Fact]
    public async Task ArchiveAccount_Primary_WithReplacement_SwitchesPrimaryAndArchives()
    {
        var wallet = CreateWallet();
        var primary = wallet.PrimaryAccountId;
        var usd = wallet.AddAccount(AccountId.New(), Money.Zero(Usd), new DateOnly(2026, 1, 1));
        var handler = new ArchiveAccountCommandHandler(
            RepositoryReturning(wallet), _unitOfWork, Reservations(false), WalletCommandHandlersTests.ViewBuilder());

        var dto = await handler.Handle(new ArchiveAccountCommand(wallet.Id.Value, primary.Value, usd.Id.Value), CancellationToken.None);

        dto.IsArchived.Should().BeTrue();
        wallet.PrimaryAccountId.Should().Be(usd.Id);
        wallet.DisplayCurrencyId.Should().Be(Usd);
    }

    [Fact]
    public async Task ArchiveAccount_Primary_WithoutReplacement_Throws()
    {
        var wallet = CreateWallet();
        wallet.AddAccount(AccountId.New(), Money.Zero(Usd), new DateOnly(2026, 1, 1));
        var handler = new ArchiveAccountCommandHandler(
            RepositoryReturning(wallet), _unitOfWork, Reservations(false), WalletCommandHandlersTests.ViewBuilder());

        var act = () => handler.Handle(new ArchiveAccountCommand(wallet.Id.Value, wallet.PrimaryAccountId.Value), CancellationToken.None);

        await act.Should().ThrowAsync<PrimaryAccountReplacementRequiredException>();
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    // ---- WalletViewBuilder: balance in the display currency ----

    [Fact]
    public async Task ViewBuilder_ConvertsAllAccountsIntoTheDisplayCurrency_ArchivedIncluded()
    {
        var wallet = CreateWallet();
        var usd = wallet.AddAccount(AccountId.New(), new Money(10m, Usd), new DateOnly(2026, 1, 1));
        wallet.ArchiveAccount(usd.Id, hasActiveReservations: false);
        var converter = Substitute.For<IAccountBalanceConverter>();
        IReadOnlyList<AccountAmount>? passed = null;
        converter.ConvertLatestAsync(Arg.Do<IReadOnlyList<AccountAmount>>(a => passed = a), Eur, Arg.Any<CancellationToken>())
            .Returns(new ConvertedAccountsTotal(109.2m, new DateOnly(2026, 6, 1), []));
        var builder = new WalletViewBuilder(converter, History(false));

        var dto = await builder.BuildAsync(wallet, CancellationToken.None);

        passed.Should().HaveCount(2, "К8: archived accounts count");
        dto.CurrentBalanceAmount.Should().Be(109.2m);
        dto.BalanceRatesAsOfDate.Should().Be(new DateOnly(2026, 6, 1));
        dto.Accounts.Select(a => a.CurrencyId).Should().Equal(Eur.Value, Usd.Value);
        dto.Accounts[1].IsArchived.Should().BeTrue();
    }

    [Fact]
    public async Task ViewBuilder_AccountWithoutRate_IsListedAsExcluded()
    {
        var wallet = CreateWallet();
        var usd = wallet.AddAccount(AccountId.New(), new Money(10m, Usd), new DateOnly(2026, 1, 1));
        var converter = Substitute.For<IAccountBalanceConverter>();
        converter.ConvertLatestAsync(Arg.Any<IReadOnlyList<AccountAmount>>(), Arg.Any<CurrencyId>(), Arg.Any<CancellationToken>())
            .Returns(new ConvertedAccountsTotal(5m, new DateOnly(2026, 6, 1), [usd.Id]));
        var builder = new WalletViewBuilder(converter, History(false));

        var dto = await builder.BuildAsync(wallet, CancellationToken.None);

        dto.ExcludedAccountIds.Should().Equal(usd.Id.Value);
    }

    [Fact]
    public async Task ViewBuilder_ManyWallets_ReadsHistoryOfAllAccountsInOneBatch()
    {
        var first = CreateWallet();
        var usd = first.AddAccount(AccountId.New(), new Money(10m, Usd), new DateOnly(2026, 1, 1));
        var second = CreateWallet();
        var converter = Substitute.For<IAccountBalanceConverter>();
        converter.ConvertLatestAsync(Arg.Any<IReadOnlyList<AccountAmount>>(), Arg.Any<CurrencyId>(), Arg.Any<CancellationToken>())
            .Returns(new ConvertedAccountsTotal(0m, null, []));
        var source = Substitute.For<IAccountHistorySource>();
        source.GetAccountsWithHistoryAsync(Arg.Any<IReadOnlyCollection<AccountId>>(), Arg.Any<CancellationToken>())
            .Returns(new HashSet<AccountId> { usd.Id });
        var builder = new WalletViewBuilder(converter, [source]);

        var dtos = await builder.BuildManyAsync([first, second], CancellationToken.None);

        dtos.SelectMany(d => d.Accounts).Select(a => a.HasHistory).Should().Equal(false, true, false);
        await source.Received(1).GetAccountsWithHistoryAsync(
            Arg.Is<IReadOnlyCollection<AccountId>>(ids => ids.Count == 3), Arg.Any<CancellationToken>());
        await source.DidNotReceiveWithAnyArgs().HasHistoryAsync(default, default);
    }

    // ---- WalletBalanceGateway: account members ----

    [Fact]
    public async Task Gateway_EnsureAccount_MissingCurrency_CreatesAccountAndSaves()
    {
        var wallet = CreateWallet();
        var gateway = new WalletBalanceGateway(RepositoryReturning(wallet), _unitOfWork, LookupReturning(true));

        var info = await gateway.EnsureAccountAsync(wallet.Id, Usd, CancellationToken.None);

        info.CurrencyId.Should().Be(Usd);
        info.CurrentBalance.Should().Be(Money.Zero(Usd));
        info.WalletId.Should().Be(wallet.Id);
        wallet.Accounts.Should().HaveCount(2);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Gateway_EnsureAccount_InactiveCurrency_Throws()
    {
        var wallet = CreateWallet();
        var gateway = new WalletBalanceGateway(RepositoryReturning(wallet), _unitOfWork, LookupReturning(false));

        var act = () => gateway.EnsureAccountAsync(wallet.Id, Usd, CancellationToken.None);

        await act.Should().ThrowAsync<CurrencyReferenceNotFoundException>();
    }

    [Fact]
    public async Task Gateway_EnsureAccount_ExistingActiveAccount_ReturnsItWithoutSaving()
    {
        var wallet = CreateWallet();
        var gateway = new WalletBalanceGateway(RepositoryReturning(wallet), _unitOfWork, LookupReturning(true));

        var info = await gateway.EnsureAccountAsync(wallet.Id, Eur, CancellationToken.None);

        info.Id.Should().Be(AccountId.OfMigratedWallet(wallet.Id));
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Gateway_EnsureAccount_ArchivedAccount_UnarchivesAndSaves()
    {
        var wallet = CreateWallet();
        var usd = wallet.AddAccount(AccountId.New(), Money.Zero(Usd), new DateOnly(2026, 1, 1));
        wallet.ArchiveAccount(usd.Id, hasActiveReservations: false);
        wallet.ClearDomainEvents();
        var gateway = new WalletBalanceGateway(RepositoryReturning(wallet), _unitOfWork, LookupReturning(true));

        var info = await gateway.EnsureAccountAsync(wallet.Id, Usd, CancellationToken.None);

        info.Id.Should().Be(usd.Id);
        info.IsArchived.Should().BeFalse("К10 = Б");
        wallet.DomainEvents.OfType<AccountUnarchived>().Should().ContainSingle();
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Gateway_ApplyAccountDelta_ChangesTheAccountAndSaves()
    {
        var wallet = CreateWallet();
        var usd = wallet.AddAccount(AccountId.New(), new Money(40m, Usd), new DateOnly(2026, 1, 1));
        var gateway = new WalletBalanceGateway(RepositoryReturning(wallet), _unitOfWork, LookupReturning(true));

        await gateway.ApplyAccountDeltaAsync(usd.Id, new Money(-15m, Usd), CancellationToken.None);

        usd.CurrentBalance.Amount.Should().Be(25m);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Gateway_GetAccounts_ReturnsAllInCreationOrderWithArchiveFlags()
    {
        var wallet = CreateWallet();
        var usd = wallet.AddAccount(AccountId.New(), new Money(40m, Usd), new DateOnly(2026, 1, 1));
        wallet.ArchiveAccount(usd.Id, hasActiveReservations: false);
        wallet.Archive();
        var gateway = new WalletBalanceGateway(RepositoryReturning(wallet), _unitOfWork, LookupReturning(true));

        var accounts = await gateway.GetAccountsAsync(wallet.Id, CancellationToken.None);

        accounts.Select(a => a.CurrencyId).Should().Equal(Eur, Usd);
        accounts[1].IsArchived.Should().BeTrue();
        accounts.Should().OnlyContain(a => a.IsWalletArchived);
    }
}
