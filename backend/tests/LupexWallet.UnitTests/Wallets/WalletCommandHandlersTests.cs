using FluentAssertions;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using LupexWallet.Wallets.Domain;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.Wallets;

/// <summary>
/// Обработчики команд UC-02…UC-06: UpdateWallet/ArchiveWallet/SetPrimaryWallet/
/// DeleteWallet/ChangeWalletCurrency. Доменные инварианты уже покрыты WalletTests —
/// здесь проверяется маршрутизация (NotFound, делегирование в Wallet/PrimaryWalletPolicy,
/// вызов SaveChangesAsync, агрегация IWalletHistorySource).
/// </summary>
public sealed class WalletCommandHandlersTests
{
    private static Money Usd(decimal amount) => new(amount, new CurrencyId(Guid.NewGuid()));

    private static Wallet CreateWallet(bool isFirstWallet = false) =>
        Wallet.Create(
            id: new WalletId(Guid.NewGuid()),
            name: "Кошелек",
            walletTypeId: new WalletTypeId(Guid.NewGuid()),
            initialBalance: Usd(100m),
            accountingStartDate: DateOnly.FromDateTime(DateTime.UtcNow),
            purposeDescription: null,
            includeInTotal: false,
            displayOrder: 0,
            color: null,
            icon: null,
            isFirstWallet: isFirstWallet);

    private static IWalletRepository RepositoryReturning(Wallet? wallet)
    {
        var repository = Substitute.For<IWalletRepository>();
        repository.GetByIdAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>()).Returns(wallet);
        return repository;
    }

    private static IEnumerable<IWalletHistorySource> HistorySources(params bool[] results)
    {
        return results.Select(result =>
        {
            var source = Substitute.For<IWalletHistorySource>();
            source.HasHistoryAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>()).Returns(result);
            return source;
        }).ToArray();
    }

    private static IEnumerable<IWalletReservationProbe> NoReservations() => Reservations(false);

    private static IEnumerable<IWalletReservationProbe> Reservations(params bool[] results) =>
        results.Select(result =>
        {
            var probe = Substitute.For<IWalletReservationProbe>();
            probe.HasActiveReservationsAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>()).Returns(result);
            return probe;
        }).ToArray();

    // walletTypeId is checked for existence and activity; the currency code is resolved/activated through ICurrencyActivation.
    private static IWalletTypeLookup WalletTypeLookupReturning(bool? isActive)
    {
        var lookup = Substitute.For<IWalletTypeLookup>();
        lookup.GetAsync(Arg.Any<WalletTypeId>(), Arg.Any<CancellationToken>())
            .Returns(isActive is null ? null : new WalletTypeLookupResult(new WalletTypeId(Guid.NewGuid()), "Тип", isActive.Value));
        return lookup;
    }

    private static ICurrencyLookup CurrencyLookupReturning(bool exists)
    {
        var lookup = Substitute.For<ICurrencyLookup>();
        lookup.GetAsync(Arg.Any<CurrencyId>(), Arg.Any<CancellationToken>())
            .Returns(exists ? new CurrencyLookupResult(new CurrencyId(Guid.NewGuid()), "USD") : null);
        return lookup;
    }

    private static ICurrencyActivation CurrencyActivationReturning(bool resolves)
    {
        var activation = Substitute.For<ICurrencyActivation>();
        activation.EnsureActiveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(resolves ? new CurrencyLookupResult(new CurrencyId(Guid.NewGuid()), "USD") : null);
        return activation;
    }

    /// <summary>Fake converter: same-currency amounts only (a rate is not needed here); no account has history.</summary>
    internal static WalletViewBuilder ViewBuilder()
    {
        var converter = Substitute.For<IAccountBalanceConverter>();
        converter.ConvertLatestAsync(Arg.Any<IReadOnlyList<AccountAmount>>(), Arg.Any<CurrencyId>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var amounts = call.Arg<IReadOnlyList<AccountAmount>>();
                var target = call.Arg<CurrencyId>();
                return new ConvertedAccountsTotal(
                    amounts.Where(a => a.CurrencyId == target).Sum(a => a.Amount),
                    null,
                    amounts.Where(a => a.CurrencyId != target).Select(a => a.AccountId).ToList());
            });
        var history = Substitute.For<IAccountHistorySource>();
        history.HasHistoryAsync(Arg.Any<AccountId>(), Arg.Any<CancellationToken>()).Returns(false);
        history.GetAccountsWithHistoryAsync(Arg.Any<IReadOnlyCollection<AccountId>>(), Arg.Any<CancellationToken>())
            .Returns(new HashSet<AccountId>());
        return new WalletViewBuilder(converter, [history]);
    }

    // ---- CreateWalletCommand ----

    [Fact]
    public async Task CreateWallet_UnknownWalletType_ThrowsWalletTypeReferenceNotFoundException()
    {
        var repository = Substitute.For<IWalletRepository>();
        var policy = new PrimaryWalletPolicy(repository, Substitute.For<IWalletsUnitOfWork>());
        var handler = new CreateWalletCommandHandler(
            repository, Substitute.For<IWalletsUnitOfWork>(), policy,
            WalletTypeLookupReturning(null), CurrencyActivationReturning(true), ViewBuilder());

        var act = () => handler.Handle(
            new CreateWalletCommand("Кошелек", Guid.NewGuid(), "USD", 0m, DateOnly.FromDateTime(DateTime.UtcNow), null, true, 0, null, null),
            CancellationToken.None);

        await act.Should().ThrowAsync<WalletTypeReferenceNotFoundException>();
    }

    [Fact]
    public async Task CreateWallet_InactiveWalletType_ThrowsWalletTypeReferenceInactiveException()
    {
        var repository = Substitute.For<IWalletRepository>();
        var policy = new PrimaryWalletPolicy(repository, Substitute.For<IWalletsUnitOfWork>());
        var handler = new CreateWalletCommandHandler(
            repository, Substitute.For<IWalletsUnitOfWork>(), policy,
            WalletTypeLookupReturning(false), CurrencyActivationReturning(true), ViewBuilder());

        var act = () => handler.Handle(
            new CreateWalletCommand("Кошелек", Guid.NewGuid(), "USD", 0m, DateOnly.FromDateTime(DateTime.UtcNow), null, true, 0, null, null),
            CancellationToken.None);

        await act.Should().ThrowAsync<WalletTypeReferenceInactiveException>();
    }

    [Fact]
    public async Task CreateWallet_UnknownCurrency_ThrowsCurrencyReferenceNotFoundException()
    {
        var repository = Substitute.For<IWalletRepository>();
        var policy = new PrimaryWalletPolicy(repository, Substitute.For<IWalletsUnitOfWork>());
        var handler = new CreateWalletCommandHandler(
            repository, Substitute.For<IWalletsUnitOfWork>(), policy,
            WalletTypeLookupReturning(true), CurrencyActivationReturning(false), ViewBuilder());

        var act = () => handler.Handle(
            new CreateWalletCommand("Кошелек", Guid.NewGuid(), "USD", 0m, DateOnly.FromDateTime(DateTime.UtcNow), null, true, 0, null, null),
            CancellationToken.None);

        await act.Should().ThrowAsync<CurrencyReferenceNotFoundException>();
    }

    [Fact]
    public async Task CreateWallet_ValidReferences_CreatesAndSaves()
    {
        var repository = Substitute.For<IWalletRepository>();
        var unitOfWork = Substitute.For<IWalletsUnitOfWork>();
        var policy = new PrimaryWalletPolicy(repository, unitOfWork);
        var handler = new CreateWalletCommandHandler(
            repository, unitOfWork, policy, WalletTypeLookupReturning(true), CurrencyActivationReturning(true), ViewBuilder());

        var dto = await handler.Handle(
            new CreateWalletCommand("Кошелек", Guid.NewGuid(), "USD", 100m, DateOnly.FromDateTime(DateTime.UtcNow), null, true, 0, null, null),
            CancellationToken.None);

        dto.Name.Should().Be("Кошелек");
        repository.Received(1).Add(Arg.Any<Wallet>());
        await unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CreateWallet_PassesTheRequestedCodeToActivationAndUsesTheResolvedCurrencyId()
    {
        var repository = Substitute.For<IWalletRepository>();
        var unitOfWork = Substitute.For<IWalletsUnitOfWork>();
        var policy = new PrimaryWalletPolicy(repository, unitOfWork);
        var resolvedId = new CurrencyId(Guid.NewGuid());
        var activation = Substitute.For<ICurrencyActivation>();
        activation.EnsureActiveAsync("GBP", Arg.Any<CancellationToken>()).Returns(new CurrencyLookupResult(resolvedId, "GBP"));
        var handler = new CreateWalletCommandHandler(
            repository, unitOfWork, policy, WalletTypeLookupReturning(true), activation, ViewBuilder());

        var dto = await handler.Handle(
            new CreateWalletCommand("Кошелек", Guid.NewGuid(), "GBP", 5m, DateOnly.FromDateTime(DateTime.UtcNow), null, true, 0, null, null),
            CancellationToken.None);

        await activation.Received(1).EnsureActiveAsync("GBP", Arg.Any<CancellationToken>());
        dto.CurrencyId.Should().Be(resolvedId.Value);
    }

    [Fact]
    public async Task CreateWallet_UnknownCurrencyCode_DoesNotCreateOrSaveAnything()
    {
        var repository = Substitute.For<IWalletRepository>();
        var unitOfWork = Substitute.For<IWalletsUnitOfWork>();
        var policy = new PrimaryWalletPolicy(repository, unitOfWork);
        var handler = new CreateWalletCommandHandler(
            repository, unitOfWork, policy, WalletTypeLookupReturning(true), CurrencyActivationReturning(false), ViewBuilder());

        var act = () => handler.Handle(
            new CreateWalletCommand("Кошелек", Guid.NewGuid(), "ZZ9", 0m, DateOnly.FromDateTime(DateTime.UtcNow), null, true, 0, null, null),
            CancellationToken.None);

        await act.Should().ThrowAsync<CurrencyReferenceNotFoundException>();
        repository.DidNotReceive().Add(Arg.Any<Wallet>());
        await unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CreateWallet_InvalidWalletType_DoesNotActivateTheCurrency()
    {
        var repository = Substitute.For<IWalletRepository>();
        var policy = new PrimaryWalletPolicy(repository, Substitute.For<IWalletsUnitOfWork>());
        var activation = CurrencyActivationReturning(true);
        var handler = new CreateWalletCommandHandler(
            repository, Substitute.For<IWalletsUnitOfWork>(), policy, WalletTypeLookupReturning(null), activation, ViewBuilder());

        var act = () => handler.Handle(
            new CreateWalletCommand("Кошелек", Guid.NewGuid(), "USD", 0m, DateOnly.FromDateTime(DateTime.UtcNow), null, true, 0, null, null),
            CancellationToken.None);

        await act.Should().ThrowAsync<WalletTypeReferenceNotFoundException>();
        await activation.DidNotReceiveWithAnyArgs().EnsureActiveAsync(default!, default);
    }

    // ---- UpdateWalletCommand ----

    [Fact]
    public async Task UpdateWallet_UnknownWallet_ThrowsWalletNotFoundException()
    {
        var repository = RepositoryReturning(null);
        var handler = new UpdateWalletCommandHandler(repository, Substitute.For<IWalletsUnitOfWork>(), WalletTypeLookupReturning(true), CurrencyLookupReturning(true), ViewBuilder());

        var act = () => handler.Handle(
            new UpdateWalletCommand(Guid.NewGuid(), "Имя", Guid.NewGuid(), null, true, 0, null, null),
            CancellationToken.None);

        await act.Should().ThrowAsync<WalletNotFoundException>();
    }

    [Fact]
    public async Task UpdateWallet_UnknownWalletType_ThrowsWalletTypeReferenceNotFoundException()
    {
        var wallet = CreateWallet();
        var repository = RepositoryReturning(wallet);
        var handler = new UpdateWalletCommandHandler(repository, Substitute.For<IWalletsUnitOfWork>(), WalletTypeLookupReturning(null), CurrencyLookupReturning(true), ViewBuilder());

        var act = () => handler.Handle(
            new UpdateWalletCommand(wallet.Id.Value, "Имя", Guid.NewGuid(), null, true, 0, null, null),
            CancellationToken.None);

        await act.Should().ThrowAsync<WalletTypeReferenceNotFoundException>();
    }

    [Fact]
    public async Task UpdateWallet_InactiveWalletType_ThrowsWalletTypeReferenceInactiveException()
    {
        var wallet = CreateWallet();
        var repository = RepositoryReturning(wallet);
        var handler = new UpdateWalletCommandHandler(repository, Substitute.For<IWalletsUnitOfWork>(), WalletTypeLookupReturning(false), CurrencyLookupReturning(true), ViewBuilder());

        var act = () => handler.Handle(
            new UpdateWalletCommand(wallet.Id.Value, "Имя", Guid.NewGuid(), null, true, 0, null, null),
            CancellationToken.None);

        await act.Should().ThrowAsync<WalletTypeReferenceInactiveException>();
    }

    [Fact]
    public async Task UpdateWallet_ExistingWallet_UpdatesDetailsAndSaves()
    {
        var wallet = CreateWallet();
        var repository = RepositoryReturning(wallet);
        var unitOfWork = Substitute.For<IWalletsUnitOfWork>();
        var handler = new UpdateWalletCommandHandler(repository, unitOfWork, WalletTypeLookupReturning(true), CurrencyLookupReturning(true), ViewBuilder());
        var newWalletTypeId = Guid.NewGuid();

        var dto = await handler.Handle(
            new UpdateWalletCommand(wallet.Id.Value, "Новое имя", newWalletTypeId, "Описание", true, 5, "#fff", "icon"),
            CancellationToken.None);

        dto.Name.Should().Be("Новое имя");
        dto.WalletTypeId.Should().Be(newWalletTypeId);
        dto.DisplayOrder.Should().Be(5);
        await unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    // ---- ArchiveWalletCommand ----

    [Fact]
    public async Task ArchiveWallet_UnknownWallet_ThrowsWalletNotFoundException()
    {
        var repository = RepositoryReturning(null);
        var handler = new ArchiveWalletCommandHandler(repository, Substitute.For<IWalletsUnitOfWork>(), NoReservations(), ViewBuilder());

        var act = () => handler.Handle(new ArchiveWalletCommand(Guid.NewGuid()), CancellationToken.None);

        await act.Should().ThrowAsync<WalletNotFoundException>();
    }

    [Fact]
    public async Task ArchiveWallet_PrimaryWallet_ThrowsCannotArchivePrimaryWalletException()
    {
        var wallet = CreateWallet(isFirstWallet: true);
        var repository = RepositoryReturning(wallet);
        var handler = new ArchiveWalletCommandHandler(repository, Substitute.For<IWalletsUnitOfWork>(), NoReservations(), ViewBuilder());

        var act = () => handler.Handle(new ArchiveWalletCommand(wallet.Id.Value), CancellationToken.None);

        await act.Should().ThrowAsync<CannotArchivePrimaryWalletException>();
    }

    [Fact]
    public async Task ArchiveWallet_NonPrimaryWallet_ArchivesAndSaves()
    {
        var wallet = CreateWallet(isFirstWallet: false);
        var repository = RepositoryReturning(wallet);
        var unitOfWork = Substitute.For<IWalletsUnitOfWork>();
        var handler = new ArchiveWalletCommandHandler(repository, unitOfWork, NoReservations(), ViewBuilder());

        var dto = await handler.Handle(new ArchiveWalletCommand(wallet.Id.Value), CancellationToken.None);

        dto.IsArchived.Should().BeTrue();
        await unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    // ---- SetPrimaryWalletCommand ----

    [Fact]
    public async Task SetPrimaryWallet_UnknownWallet_ThrowsWalletNotFoundException()
    {
        var repository = RepositoryReturning(null);
        var policy = new PrimaryWalletPolicy(repository, Substitute.For<IWalletsUnitOfWork>());
        var handler = new SetPrimaryWalletCommandHandler(repository, Substitute.For<IWalletsUnitOfWork>(), policy, ViewBuilder());

        var act = () => handler.Handle(new SetPrimaryWalletCommand(Guid.NewGuid()), CancellationToken.None);

        await act.Should().ThrowAsync<WalletNotFoundException>();
    }

    [Fact]
    public async Task SetPrimaryWallet_ArchivedWallet_ThrowsCannotSetArchivedWalletAsPrimaryException()
    {
        var wallet = CreateWallet(isFirstWallet: false);
        wallet.Archive();
        var repository = RepositoryReturning(wallet);
        repository.GetCurrentPrimaryAsync(Arg.Any<CancellationToken>()).Returns((Wallet?)null);
        var policy = new PrimaryWalletPolicy(repository, Substitute.For<IWalletsUnitOfWork>());
        var handler = new SetPrimaryWalletCommandHandler(repository, Substitute.For<IWalletsUnitOfWork>(), policy, ViewBuilder());

        var act = () => handler.Handle(new SetPrimaryWalletCommand(wallet.Id.Value), CancellationToken.None);

        await act.Should().ThrowAsync<CannotSetArchivedWalletAsPrimaryException>();
    }

    [Fact]
    public async Task SetPrimaryWallet_ActiveWallet_TransfersPrimaryFlagAndForcesIncludeInTotal()
    {
        var previousPrimary = CreateWallet(isFirstWallet: true);
        var target = CreateWallet(isFirstWallet: false);
        var repository = RepositoryReturning(target);
        repository.GetCurrentPrimaryAsync(Arg.Any<CancellationToken>()).Returns(previousPrimary);
        var unitOfWork = Substitute.For<IWalletsUnitOfWork>();
        var policy = new PrimaryWalletPolicy(repository, unitOfWork);
        var handler = new SetPrimaryWalletCommandHandler(repository, unitOfWork, policy, ViewBuilder());

        var dto = await handler.Handle(new SetPrimaryWalletCommand(target.Id.Value), CancellationToken.None);

        dto.IsPrimary.Should().BeTrue();
        dto.IncludeInTotal.Should().BeTrue("Q8: у основного кошелька IncludeInTotal нельзя выключить");
        previousPrimary.IsPrimary.Should().BeFalse("прежний основной теряет флаг при передаче другому кошельку");
        // Два отдельных SaveChangesAsync: снятие флага со старого основного (в
        // PrimaryWalletPolicy — обязательно ДО назначения нового из-за
        // ux_wallets_single_primary, частичного уникального индекса, не deferrable) и
        // назначение нового (в самом обработчике).
        await unitOfWork.Received(2).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    // ---- DeleteWalletCommand ----

    [Fact]
    public async Task DeleteWallet_UnknownWallet_ThrowsWalletNotFoundException()
    {
        var repository = RepositoryReturning(null);
        var handler = new DeleteWalletCommandHandler(repository, Substitute.For<IWalletsUnitOfWork>(), HistorySources(false), NoReservations());

        var act = () => handler.Handle(new DeleteWalletCommand(Guid.NewGuid()), CancellationToken.None);

        await act.Should().ThrowAsync<WalletNotFoundException>();
    }

    [Fact]
    public async Task DeleteWallet_NoRegisteredHistorySources_ThrowsInvalidOperationException()
    {
        var wallet = CreateWallet();
        var repository = RepositoryReturning(wallet);
        var handler = new DeleteWalletCommandHandler(repository, Substitute.For<IWalletsUnitOfWork>(), Array.Empty<IWalletHistorySource>(), NoReservations());

        var act = () => handler.Handle(new DeleteWalletCommand(wallet.Id.Value), CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task DeleteWallet_HasHistory_ThrowsWalletDeletionNotAllowedException()
    {
        var wallet = CreateWallet(isFirstWallet: false);
        var repository = RepositoryReturning(wallet);
        var handler = new DeleteWalletCommandHandler(repository, Substitute.For<IWalletsUnitOfWork>(), HistorySources(false, true), NoReservations());

        var act = () => handler.Handle(new DeleteWalletCommand(wallet.Id.Value), CancellationToken.None);

        await act.Should().ThrowAsync<WalletDeletionNotAllowedException>();
    }

    [Fact]
    public async Task DeleteWallet_PrimaryWalletWithoutHistory_ThrowsCannotDeletePrimaryWalletException()
    {
        var wallet = CreateWallet(isFirstWallet: true);
        var repository = RepositoryReturning(wallet);
        var handler = new DeleteWalletCommandHandler(repository, Substitute.For<IWalletsUnitOfWork>(), HistorySources(false, false), NoReservations());

        var act = () => handler.Handle(new DeleteWalletCommand(wallet.Id.Value), CancellationToken.None);

        await act.Should().ThrowAsync<CannotDeletePrimaryWalletException>();
    }

    [Fact]
    public async Task DeleteWallet_NonPrimaryWithoutHistory_RemovesAndSaves()
    {
        var wallet = CreateWallet(isFirstWallet: false);
        var repository = RepositoryReturning(wallet);
        var unitOfWork = Substitute.For<IWalletsUnitOfWork>();
        var handler = new DeleteWalletCommandHandler(repository, unitOfWork, HistorySources(false, false), NoReservations());

        await handler.Handle(new DeleteWalletCommand(wallet.Id.Value), CancellationToken.None);

        repository.Received(1).Remove(wallet);
        await unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    // ---- ChangeWalletCurrencyCommand ----

    [Fact]
    public async Task ChangeWalletCurrency_UnknownWallet_ThrowsWalletNotFoundException()
    {
        var repository = RepositoryReturning(null);
        var handler = new ChangeWalletCurrencyCommandHandler(repository, Substitute.For<IWalletsUnitOfWork>(), HistorySources(false), CurrencyLookupReturning(true), NoReservations(), ViewBuilder());

        var act = () => handler.Handle(new ChangeWalletCurrencyCommand(Guid.NewGuid(), Guid.NewGuid()), CancellationToken.None);

        await act.Should().ThrowAsync<WalletNotFoundException>();
    }

    [Fact]
    public async Task ChangeWalletCurrency_UnknownCurrency_ThrowsCurrencyReferenceNotFoundException()
    {
        var wallet = CreateWallet();
        var repository = RepositoryReturning(wallet);
        var handler = new ChangeWalletCurrencyCommandHandler(
            repository, Substitute.For<IWalletsUnitOfWork>(), HistorySources(false), CurrencyLookupReturning(false), NoReservations(), ViewBuilder());

        var act = () => handler.Handle(new ChangeWalletCurrencyCommand(wallet.Id.Value, Guid.NewGuid()), CancellationToken.None);

        await act.Should().ThrowAsync<CurrencyReferenceNotFoundException>();
    }

    [Fact]
    public async Task ChangeWalletCurrency_HasHistory_ThrowsWalletCurrencyChangeNotAllowedException()
    {
        var wallet = CreateWallet();
        var repository = RepositoryReturning(wallet);
        var handler = new ChangeWalletCurrencyCommandHandler(repository, Substitute.For<IWalletsUnitOfWork>(), HistorySources(true, false), CurrencyLookupReturning(true), NoReservations(), ViewBuilder());

        var act = () => handler.Handle(new ChangeWalletCurrencyCommand(wallet.Id.Value, Guid.NewGuid()), CancellationToken.None);

        await act.Should().ThrowAsync<WalletCurrencyChangeNotAllowedException>();
    }

    [Fact]
    public async Task ChangeWalletCurrency_NoHistory_ChangesCurrencyAndSaves()
    {
        var wallet = CreateWallet();
        var repository = RepositoryReturning(wallet);
        var unitOfWork = Substitute.For<IWalletsUnitOfWork>();
        var handler = new ChangeWalletCurrencyCommandHandler(repository, unitOfWork, HistorySources(false, false), CurrencyLookupReturning(true), NoReservations(), ViewBuilder());
        var newCurrencyId = Guid.NewGuid();

        var dto = await handler.Handle(new ChangeWalletCurrencyCommand(wallet.Id.Value, newCurrencyId), CancellationToken.None);

        dto.CurrencyId.Should().Be(newCurrencyId);
        await unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    // ---- Lock order: the wallet advisory lock precedes the wallet row (its subscribers take the lock again) ----

    private static (IWalletRepository Repository, IWalletsUnitOfWork UnitOfWork, List<string> Calls) RecordedCalls(Wallet? wallet)
    {
        var calls = new List<string>();
        var repository = RepositoryReturning(wallet);
        repository.When(r => r.GetByIdAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>())).Do(_ => calls.Add("read-wallet"));
        var unitOfWork = Substitute.For<IWalletsUnitOfWork>();
        unitOfWork.When(u => u.AcquireWalletLockAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>())).Do(_ => calls.Add("lock"));
        unitOfWork.When(u => u.SaveChangesAsync(Arg.Any<CancellationToken>())).Do(_ => calls.Add("save"));
        return (repository, unitOfWork, calls);
    }

    [Fact]
    public async Task DeleteWallet_TakesTheWalletLockBeforeReadingTheWalletAndBeforeSaving()
    {
        var wallet = CreateWallet(isFirstWallet: false);
        var (repository, unitOfWork, calls) = RecordedCalls(wallet);
        var handler = new DeleteWalletCommandHandler(repository, unitOfWork, HistorySources(false, false), NoReservations());

        await handler.Handle(new DeleteWalletCommand(wallet.Id.Value), CancellationToken.None);

        calls.Should().Equal("lock", "read-wallet", "save");
        await unitOfWork.Received(1).AcquireWalletLockAsync(wallet.Id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteWallet_UnknownWallet_StillTakesTheLockFirst()
    {
        var (repository, unitOfWork, calls) = RecordedCalls(null);
        var handler = new DeleteWalletCommandHandler(repository, unitOfWork, HistorySources(false), NoReservations());

        var act = () => handler.Handle(new DeleteWalletCommand(Guid.NewGuid()), CancellationToken.None);

        await act.Should().ThrowAsync<WalletNotFoundException>();
        calls.Should().Equal("lock", "read-wallet");
    }

    [Fact]
    public async Task ChangeWalletCurrency_TakesTheWalletLockBeforeReadingTheWalletAndBeforeSaving()
    {
        var wallet = CreateWallet();
        var (repository, unitOfWork, calls) = RecordedCalls(wallet);
        var handler = new ChangeWalletCurrencyCommandHandler(repository, unitOfWork, HistorySources(false, false), CurrencyLookupReturning(true), NoReservations(), ViewBuilder());

        await handler.Handle(new ChangeWalletCurrencyCommand(wallet.Id.Value, Guid.NewGuid()), CancellationToken.None);

        calls.Should().Equal("lock", "read-wallet", "save");
        await unitOfWork.Received(1).AcquireWalletLockAsync(wallet.Id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ChangeWalletCurrency_UnknownWalletAndUnknownCurrency_ReportsTheWalletFirst()
    {
        var handler = new ChangeWalletCurrencyCommandHandler(
            RepositoryReturning(null), Substitute.For<IWalletsUnitOfWork>(), HistorySources(true), CurrencyLookupReturning(false), NoReservations(), ViewBuilder());

        var act = () => handler.Handle(new ChangeWalletCurrencyCommand(Guid.NewGuid(), Guid.NewGuid()), CancellationToken.None);

        await act.Should().ThrowAsync<WalletNotFoundException>("404 comes before the 400 about the currency");
    }

    [Fact]
    public async Task ChangeWalletCurrency_UnknownCurrencyAndWalletWithHistory_ReportsTheCurrencyBeforeTheHistory()
    {
        var wallet = CreateWallet();
        var sources = HistorySources(true).ToList();
        var handler = new ChangeWalletCurrencyCommandHandler(
            RepositoryReturning(wallet), Substitute.For<IWalletsUnitOfWork>(), sources, CurrencyLookupReturning(false), NoReservations(), ViewBuilder());

        var act = () => handler.Handle(new ChangeWalletCurrencyCommand(wallet.Id.Value, Guid.NewGuid()), CancellationToken.None);

        await act.Should().ThrowAsync<CurrencyReferenceNotFoundException>("400 comes before the 409 about the history");
        await sources[0].DidNotReceiveWithAnyArgs().HasHistoryAsync(default, default);
    }

    // ---- Fund reserves (ADR-0010 §4, IWalletReservationProbe) ----

    [Fact]
    public async Task ArchiveWallet_WithActiveReservations_ThrowsAndDoesNotArchive()
    {
        var wallet = CreateWallet(isFirstWallet: false);
        var unitOfWork = Substitute.For<IWalletsUnitOfWork>();
        var handler = new ArchiveWalletCommandHandler(RepositoryReturning(wallet), unitOfWork, Reservations(false, true), ViewBuilder());

        var act = () => handler.Handle(new ArchiveWalletCommand(wallet.Id.Value), CancellationToken.None);

        await act.Should().ThrowAsync<WalletHasActiveReservationsException>();
        wallet.IsArchived.Should().BeFalse();
        await unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ArchiveWallet_TakesTheWalletLockBeforeReadingTheWallet()
    {
        var wallet = CreateWallet(isFirstWallet: false);
        var (repository, unitOfWork, calls) = RecordedCalls(wallet);
        var handler = new ArchiveWalletCommandHandler(repository, unitOfWork, NoReservations(), ViewBuilder());

        await handler.Handle(new ArchiveWalletCommand(wallet.Id.Value), CancellationToken.None);

        calls.Should().Equal("lock", "read-wallet", "save");
    }

    [Fact]
    public async Task ArchiveWallet_NoReservationProbes_IsAConfigurationError()
    {
        var wallet = CreateWallet(isFirstWallet: false);
        var handler = new ArchiveWalletCommandHandler(
            RepositoryReturning(wallet), Substitute.For<IWalletsUnitOfWork>(), Array.Empty<IWalletReservationProbe>(), ViewBuilder());

        var act = () => handler.Handle(new ArchiveWalletCommand(wallet.Id.Value), CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task DeleteWallet_WithActiveReservations_ThrowsAndDoesNotDelete()
    {
        var wallet = CreateWallet(isFirstWallet: false);
        var repository = RepositoryReturning(wallet);
        var handler = new DeleteWalletCommandHandler(
            repository, Substitute.For<IWalletsUnitOfWork>(), HistorySources(false), Reservations(true));

        var act = () => handler.Handle(new DeleteWalletCommand(wallet.Id.Value), CancellationToken.None);

        await act.Should().ThrowAsync<WalletHasActiveReservationsException>();
        repository.DidNotReceive().Remove(Arg.Any<Wallet>());
    }

    [Fact]
    public async Task ChangeWalletCurrency_WithActiveReservations_ThrowsAndKeepsTheCurrency()
    {
        var wallet = CreateWallet();
        var currencyId = wallet.DisplayCurrencyId;
        var handler = new ChangeWalletCurrencyCommandHandler(
            RepositoryReturning(wallet), Substitute.For<IWalletsUnitOfWork>(), HistorySources(false), CurrencyLookupReturning(true), Reservations(true), ViewBuilder());

        var act = () => handler.Handle(new ChangeWalletCurrencyCommand(wallet.Id.Value, Guid.NewGuid()), CancellationToken.None);

        await act.Should().ThrowAsync<WalletHasActiveReservationsException>();
        wallet.DisplayCurrencyId.Should().Be(currencyId);
    }

    [Fact]
    public async Task ChangeWalletCurrency_SameCurrency_DoesNotAskTheReservationProbes()
    {
        var wallet = CreateWallet();
        var probes = Reservations(true).ToList();
        var handler = new ChangeWalletCurrencyCommandHandler(
            RepositoryReturning(wallet), Substitute.For<IWalletsUnitOfWork>(), HistorySources(false), CurrencyLookupReturning(true), probes, ViewBuilder());

        await handler.Handle(new ChangeWalletCurrencyCommand(wallet.Id.Value, wallet.DisplayCurrencyId.Value), CancellationToken.None);

        await probes[0].DidNotReceiveWithAnyArgs().HasActiveReservationsAsync(default, default);
    }
}
