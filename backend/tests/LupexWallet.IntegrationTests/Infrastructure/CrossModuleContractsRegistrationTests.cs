using FluentAssertions;
using LupexWallet.BalanceHistory.Application;
using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Funds.Application;
using LupexWallet.Operations.Application;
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
    /// each handler is registered exactly once. (ADR-0014 §7: the type WalletCurrencyChanged is
    /// removed, a wallet currency never changes.)
    /// </summary>
    [Fact]
    public void WalletEvents_AreHandledByOperationsAndBalanceHistoryExactlyOnceEach()
    {
        using var scope = Fixture.Factory.Services.CreateScope();

        var deleted = scope.ServiceProvider
            .GetServices<INotificationHandler<DomainEventNotification<WalletDeleted>>>().Select(h => h.GetType()).ToList();

        deleted.Should().ContainSingle(t => t == typeof(LupexWallet.Operations.Infrastructure.WalletDeletedHandler));
        deleted.Should().ContainSingle(t => t == typeof(LupexWallet.BalanceHistory.Infrastructure.WalletDeletedHandler));
    }

    /// <summary>
    /// ADR-0003, §6, ADR-0006: a system recalculation of a correction reaches BalanceHistory (cascade) and Audit
    /// (Recalculated); a removal reaches Audit only and must not start a cascade.
    /// </summary>
    [Fact]
    public void CorrectionEvents_AreHandledByTheExpectedModulesOnly()
    {
        using var scope = Fixture.Factory.Services.CreateScope();

        var recalculated = scope.ServiceProvider
            .GetServices<INotificationHandler<DomainEventNotification<CorrectionRecalculated>>>().Select(h => h.GetType().Namespace).ToList();
        var removed = scope.ServiceProvider
            .GetServices<INotificationHandler<DomainEventNotification<CorrectionRemoved>>>().Select(h => h.GetType().Namespace).ToList();

        recalculated.Should().BeEquivalentTo(["LupexWallet.Audit.Infrastructure", "LupexWallet.BalanceHistory.Infrastructure"]);
        removed.Should().BeEquivalentTo(["LupexWallet.Audit.Infrastructure"], "snapshots are removed by BalanceHistory's own WalletDeleted handler");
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

    /// <summary>
    /// #174 R3: one reserve coverage read port — <see cref="IFundReservationsLookup"/> (Reporting) and
    /// <see cref="IAccountReservedAmountSource"/> (Operations) have exactly one registration each and resolve to the same
    /// scoped instance of Funds.Infrastructure.FundReserveCoverageSource.
    /// </summary>
    [Fact]
    public void ReserveCoverageSource_IsOneImplementationBehindBothPorts()
    {
        using var scope = Fixture.Factory.Services.CreateScope();

        var forReporting = scope.ServiceProvider.GetServices<IFundReservationsLookup>().Should().ContainSingle().Subject;
        var forOperations = scope.ServiceProvider.GetServices<IAccountReservedAmountSource>().Should().ContainSingle().Subject;

        forReporting.GetType().FullName.Should().Be("LupexWallet.Funds.Infrastructure.FundReserveCoverageSource");
        forOperations.Should().BeSameAs(forReporting, "#174 R3: Operations и Reporting читают резервы через одну реализацию");
    }

    // ---- Planning (issue #58, ADR-0017 §8) ----

    /// <summary>ADR-0017 §8: <see cref="LupexWallet.Planning.Application.IPlanScheduleSource"/> — exactly one implementation, Planning.Infrastructure.PlanScheduleSource.</summary>
    [Fact]
    public void PlanScheduleSource_HasExactlyOneRegisteredImplementation()
    {
        using var scope = Fixture.Factory.Services.CreateScope();

        scope.ServiceProvider.GetServices<LupexWallet.Planning.Application.IPlanScheduleSource>().Should().ContainSingle(
            "ADR-0017 §8: расписание планов отдаёт только модуль Planning");
    }

    /// <summary>
    /// ADR-0019 §1: <see cref="LupexWallet.Planning.Application.ISpendingPlansSource"/> — exactly one implementation,
    /// Planning.Infrastructure.SpendingPlansSource; the read-model queries are snapshot queries (ADR-0017 §9).
    /// </summary>
    [Fact]
    public void SpendingPlansSource_HasExactlyOneRegisteredImplementation_AndPacingQueriesUseSnapshot()
    {
        using var scope = Fixture.Factory.Services.CreateScope();

        scope.ServiceProvider.GetServices<LupexWallet.Planning.Application.ISpendingPlansSource>().Should().ContainSingle(
            "ADR-0019 §1: параметры планов расходов отдаёт только модуль Planning");
        scope.ServiceProvider.GetRequiredService<LupexWallet.Reporting.Application.SpendingPlanPacingReader>().Should().NotBeNull();

        foreach (var (query, response) in new[]
                 {
                     (typeof(LupexWallet.Reporting.Application.GetSpendingPlansSummaryQuery), typeof(LupexWallet.Reporting.Application.SpendingPlanListView)),
                     (typeof(LupexWallet.Reporting.Application.GetSpendingPlanPacingQuery), typeof(LupexWallet.Reporting.Application.SpendingPlanDetailView)),
                 })
        {
            scope.ServiceProvider.GetServices(typeof(IRequestHandler<,>).MakeGenericType(query, response)).Should().ContainSingle();
            scope.ServiceProvider.GetServices(typeof(IPipelineBehavior<,>).MakeGenericType(query, response))
                .Should().Contain(b => b!.GetType().IsGenericType && b.GetType().GetGenericTypeDefinition() == typeof(SnapshotQueryBehavior<,>));
        }
    }

    // ---- Debts (ADR-0017 §8) ----

    /// <summary>ADR-0017 §6, §8: <see cref="LupexWallet.Debts.Application.ILoanScheduleSource"/> — exactly one implementation, Debts.Infrastructure.LoanScheduleSource.</summary>
    [Fact]
    public void LoanScheduleSource_HasExactlyOneRegisteredImplementation()
    {
        using var scope = Fixture.Factory.Services.CreateScope();

        scope.ServiceProvider.GetServices<LupexWallet.Debts.Application.ILoanScheduleSource>().Should().ContainSingle(
            "ADR-0017 §8: полный график кредитов отдаёт только модуль Debts")
            .Which.Should().BeOfType<LupexWallet.Debts.Infrastructure.LoanScheduleSource>();
    }

    // ---- Финансовый план (ADR-0017 §8) ----

    /// <summary>
    /// ADR-0017 §8: read-only порты модулей-владельцев для проекции финансового плана — ровно по одной реализации:
    /// Funds (<see cref="IFundReservesSource"/>, <see cref="IFundContributionFactsSource"/>), Operations (<see cref="IOperationLedgerLookup"/>), Wallets
    /// (<see cref="IWalletScopeSource"/>), BalanceHistory (<see cref="IAccountClosingBalancesLookup"/>), Budgeting
    /// (<c>IBudgetAnalyticsSource</c>).
    /// </summary>
    [Fact]
    public void FinancialPlanPorts_ResolveExactlyOneImplementationEach()
    {
        using var scope = Fixture.Factory.Services.CreateScope();

        scope.ServiceProvider.GetServices<IFundReservesSource>().Should().ContainSingle("ADR-0017 §8: резервы фондов — модуль Funds");
        scope.ServiceProvider.GetServices<IFundContributionFactsSource>().Should().ContainSingle(
            "#139, ADR-0027 §4: факты взносов фондов (движения журнала резервов) — модуль Funds")
            .Which.Should().BeOfType<LupexWallet.Funds.Infrastructure.FundContributionFactsSource>();
        scope.ServiceProvider.GetServices<IOperationLedgerLookup>().Should().ContainSingle("ADR-0017 §8: журнал транзакций — модуль Operations");
        scope.ServiceProvider.GetServices<IWalletScopeSource>().Should().ContainSingle("ADR-0017 §8: кошельки и счета — модуль Wallets");
        scope.ServiceProvider.GetServices<IAccountClosingBalancesLookup>().Should().ContainSingle(
            "ADR-0017 §8: остатки на конец дня — модуль BalanceHistory");
        scope.ServiceProvider.GetServices<LupexWallet.Budgeting.Application.IBudgetAnalyticsSource>().Should().ContainSingle(
            "ADR-0017 §8: исполнение бюджетов и членство категорий — модуль Budgeting")
            .Which.Should().BeOfType<LupexWallet.Budgeting.Infrastructure.BudgetAnalyticsSource>();
    }

    /// <summary>
    /// P1.9: обработчик GET /reporting/financial-plan собирается из DI со всеми портами и часами (TimeProvider), а
    /// снимочный запрос проходит через <see cref="SnapshotQueryBehavior{TRequest,TResponse}"/> (ADR-0017 §9).
    /// </summary>
    [Fact]
    public void FinancialPlanQuery_HandlerAndSnapshotBehaviorResolve()
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        var query = typeof(LupexWallet.Reporting.Application.GetFinancialPlanQuery);
        var response = typeof(LupexWallet.Reporting.Application.FinancialPlanQueryResult);

        scope.ServiceProvider.GetServices(typeof(IRequestHandler<,>).MakeGenericType(query, response)).Should().ContainSingle();
        scope.ServiceProvider.GetServices(typeof(IPipelineBehavior<,>).MakeGenericType(query, response))
            .Should().Contain(b => b!.GetType().IsGenericType && b.GetType().GetGenericTypeDefinition() == typeof(SnapshotQueryBehavior<,>));
    }
}
