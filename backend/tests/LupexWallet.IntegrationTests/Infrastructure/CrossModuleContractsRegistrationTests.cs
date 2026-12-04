using FluentAssertions;
using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Operations.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.Wallets.Application;
using LupexWallet.Wallets.Domain;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LupexWallet.IntegrationTests.Infrastructure;

/// <summary>
/// ADR-0001, §2, «Обязательное условие: пустой список реализаций — ошибка, не «false»».
///
/// Каждый порт, реализуемый модулями-владельцами через <c>IEnumerable&lt;TPort&gt;</c>,
/// фиксирует ОЖИДАЕМОЕ число зарегистрированных реализаций (известное на этапе компоновки Host).
/// Проверка `Count == 0` в самих обработчиках (см. <see cref="IWalletHistorySource"/>,
/// <see cref="IReferenceItemUsageProbe"/>) ловит только случай «забыли зарегистрировать ВСЕ»
/// реализации — если забыть зарегистрировать ОДНУ из нескольких (например, `AddWalletsModule`
/// перестанет регистрировать `WalletsReferenceItemUsageProbe`, а `OperationsReferenceItemUsageProbe`
/// останется), список останется непустым и проверка `Count == 0` не сработает: конфигурационная
/// ошибка тихо приведёт к неполной агрегации (`isUsed` может вернуть `false`, хотя
/// фактически использование есть).
///
/// Этот тест — регрессионный guard на количество регистраций в композиции Host: если кто-то
/// добавит или уберёт реализацию, тест упадёт с понятным сообщением о несовпадении
/// количества вместо тихого пропуска проблемы.
/// </summary>
public sealed class CrossModuleContractsRegistrationTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    /// <summary>
    /// ADR-0002, §2: <see cref="IWalletHistorySource"/> — ровно 1 реализация, владелец данных истории
    /// (историей считаются только операции, слепки — нет):
    /// <c>Operations.Infrastructure.OperationsWalletHistorySource</c>.
    /// </summary>
    [Fact]
    public void WalletHistorySource_HasExactlyExpectedNumberOfRegisteredImplementations()
    {
        using var scope = Fixture.Factory.Services.CreateScope();

        var sources = scope.ServiceProvider.GetServices<IWalletHistorySource>();

        sources.Should().HaveCount(1,
            "ADR-0002 §2 ожидает ровно 1 владельца данных истории кошелька (Operations; " +
            "слепки BalanceHistory историей не считаются) — если число изменилось, кто-то " +
            "зарегистрировал лишнюю реализацию либо забыл зарегистрировать OperationsWalletHistorySource " +
            "в AddOperationsModule, либо ожидание в этом тесте устарело и должно быть обновлено " +
            "осознанно вместе с ADR-0002");
    }

    /// <summary>
    /// ADR-0002, §4: <see cref="IReferenceItemUsageProbe"/> — реализации-владельцы:
    /// <c>Wallets.Infrastructure.WalletsReferenceItemUsageProbe</c> и
    /// <c>Operations.Infrastructure.OperationsReferenceItemUsageProbe</c> (курсы валют использованием не считаются);
    /// с ADR-0010 — ещё Budgeting (типы операций в категориях, валюта бюджета), Funds (валюта фонда), Debts (валюта долга/кредита) и Planning (тип операции и валюта плана).
    /// </summary>
    [Fact]
    public void ReferenceItemUsageProbe_HasExactlyExpectedNumberOfRegisteredImplementations()
    {
        using var scope = Fixture.Factory.Services.CreateScope();

        var probes = scope.ServiceProvider.GetServices<IReferenceItemUsageProbe>();

        probes.Should().HaveCount(6,
            "ADR-0002 §4 ожидает ровно 6 владельцев данных использования элементов справочника " +
            "(Wallets, Operations, Budgeting, Funds, Debts, Planning; курсы ExchangeRates использованием не считаются) — если число " +
            "изменилось, кто-то зарегистрировал лишний пробник либо забыл зарегистрировать " +
            "пробник в Add<Owner>Module, либо ожидание в этом тесте устарело и должно быть " +
            "обновлено осознанно вместе с ADR-0002");
    }

    /// <summary>
    /// ADR-0001, §2, способ (c): порты записи, которые ReferenceData публикует для Wallets (<see cref="ICurrencyActivation"/>)
    /// и ExchangeRates (<see cref="IAvailableCurrencyCatalog"/>), — ровно по одной реализации, разрешаемой из DI
    /// (забытая регистрация проявилась бы только при первом создании кошелька / первом обновлении курсов).
    /// </summary>
    [Fact]
    public void ReferenceDataWritePorts_ResolveExactlyOneImplementationEach()
    {
        using var scope = Fixture.Factory.Services.CreateScope();

        scope.ServiceProvider.GetServices<ICurrencyActivation>().Should().ContainSingle(
            "ADR-0004 §7: активация валюты при создании кошелька — один порт (c) ReferenceData");
        scope.ServiceProvider.GetServices<IAvailableCurrencyCatalog>().Should().ContainSingle(
            "ADR-0004 §7: замена списка доступных валют — один порт (c) ReferenceData");
    }

    /// <summary>
    /// ADR-0002, §2; ADR-0003, §6: Operations subscribes to the Wallets events by hand (its handlers live in
    /// Infrastructure, MediatR scans only *.Application): a forgotten registration would leave the corrections of a
    /// deleted wallet behind, and nothing but a delete request would show it. Both modules react to the same event;
    /// each handler is registered exactly once. The wallet currency change is removed (ADR-0014 §7): BalanceHistory and
    /// ExchangeRates no longer subscribe to WalletCurrencyChanged.
    /// </summary>
    [Fact]
    public void WalletEvents_AreHandledByOperationsAndBalanceHistoryExactlyOnceEach()
    {
        using var scope = Fixture.Factory.Services.CreateScope();

        var deleted = scope.ServiceProvider
            .GetServices<INotificationHandler<DomainEventNotification<WalletDeleted>>>().Select(h => h.GetType()).ToList();
#pragma warning disable CS0618 // WalletCurrencyChanged is obsolete (ADR-0014 §7); the check makes sure nobody new reacts to it.
        var currencyChanged = scope.ServiceProvider
            .GetServices<INotificationHandler<DomainEventNotification<WalletCurrencyChanged>>>().Select(h => h.GetType()).ToList();
#pragma warning restore CS0618

        deleted.Should().ContainSingle(t => t == typeof(LupexWallet.Operations.Infrastructure.WalletDeletedHandler));
        deleted.Should().ContainSingle(t => t == typeof(LupexWallet.BalanceHistory.Infrastructure.WalletDeletedHandler));
        currencyChanged.Should().NotContain(t => t.Namespace == "LupexWallet.Operations.Infrastructure"
            || t.Namespace == "LupexWallet.BalanceHistory.Infrastructure"
            || t.Namespace == "LupexWallet.ExchangeRates.Infrastructure",
            "ADR-0014 §7: the account currency is immutable, nobody follows a wallet currency change");
    }

    /// <summary>
    /// ADR-0003, §6, ADR-0006: a system recalculation of a correction reaches BalanceHistory (cascade) and Audit
    /// (Recalculated); a removal and a currency change reach Audit only and must not start a cascade.
    /// </summary>
    [Fact]
    public void CorrectionEvents_AreHandledByTheExpectedModulesOnly()
    {
        using var scope = Fixture.Factory.Services.CreateScope();

        var recalculated = scope.ServiceProvider
            .GetServices<INotificationHandler<DomainEventNotification<CorrectionRecalculated>>>().Select(h => h.GetType().Namespace).ToList();
        var removed = scope.ServiceProvider
            .GetServices<INotificationHandler<DomainEventNotification<CorrectionRemoved>>>().Select(h => h.GetType().Namespace).ToList();
        var currencyChanged = scope.ServiceProvider
            .GetServices<INotificationHandler<DomainEventNotification<CorrectionCurrencyChanged>>>().Select(h => h.GetType().Namespace).ToList();

        recalculated.Should().BeEquivalentTo(["LupexWallet.Audit.Infrastructure", "LupexWallet.BalanceHistory.Infrastructure"]);
        removed.Should().BeEquivalentTo(["LupexWallet.Audit.Infrastructure"], "snapshots are removed by BalanceHistory's own WalletDeleted handler");
        currencyChanged.Should().BeEmpty("ADR-0014 §7: CorrectionCurrencyChanged is no longer raised nor handled");
    }

    // ---- Funds (ADR-0010 §4) ----

    /// <summary>ADR-0010 §4: <see cref="IWalletReservationProbe"/> — exactly one implementation, Funds.Infrastructure.FundsWalletReservationProbe.</summary>
    [Fact]
    public void WalletReservationProbe_HasExactlyOneRegisteredImplementation()
    {
        using var scope = Fixture.Factory.Services.CreateScope();

        scope.ServiceProvider.GetServices<IWalletReservationProbe>().Should().ContainSingle(
            "ADR-0010 §4: резервы кошелька хранит только модуль Funds");
    }
}
