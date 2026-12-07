using LupexWallet.BalanceHistory.Application;
using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Operations.Domain;
using LupexWallet.Wallets.Domain;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LupexWallet.BalanceHistory.Infrastructure;

/// <summary>
/// Composition root of the BalanceHistory module (schema "balance_history") — invoked from
/// Host/Program.cs. Registers the DbContext, the repository, the recalculation service, the
/// background job (ADR-0003), and the Operations and Wallets domain event subscribers (ADR-0002, ADR-0003) — the
/// latter are registered manually (not via MediatR.RegisterServicesFromAssembly, which in
/// Program.cs only scans *.Application assemblies, while the handlers live in Infrastructure,
/// see OperationEventHandlers.cs, WalletEventHandlers.cs).
/// </summary>
public static class BalanceHistoryModuleExtensions
{
    public static IServiceCollection AddBalanceHistoryModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("LupexWallet")
            ?? throw new InvalidOperationException(
                "Не задана строка подключения ConnectionStrings:LupexWallet — требуется всем модулям (ADR-0001: одна база, схема на модуль).");

        services.AddScoped<DispatchDomainEventsInterceptor>();

        services.AddDbContext<BalanceHistoryDbContext>((provider, options) => options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", "balance_history"))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(provider.GetRequiredService<DispatchDomainEventsInterceptor>()));

        services.AddScoped<IBalanceSnapshotRepository, BalanceSnapshotRepository>();
        services.AddScoped<IBalanceHistoryUnitOfWork, BalanceHistoryUnitOfWork>();
        services.AddScoped<BalanceRecalculationService>();
        services.AddScoped<AccountBalanceOnDateCalculator>();
        services.AddScoped<WalletDisplayBalanceCalculator>();

        // Направление "сверху вниз" для Reporting (порт у владельца — ADR-0001, §2, способ c) — см. IWalletBalanceOnDateLookup.
        services.AddScoped<IWalletBalanceOnDateLookup, WalletBalanceOnDateLookup>();

        // ADR-0017 §8: batch end-of-day balances per (account, date) for the financial plan (Reporting).
        services.AddScoped<IAccountClosingBalancesLookup, AccountClosingBalancesLookup>();

        services.AddScoped<INotificationHandler<DomainEventNotification<OperationCreated>>, OperationCreatedHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<OperationUpdated>>, OperationUpdatedHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<OperationDeleted>>, OperationDeletedHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<OperationRestored>>, OperationRestoredHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<CorrectionRecalculated>>, CorrectionRecalculatedHandler>();

        // ADR-0002, §2: snapshots are not wallet history — removed with the wallet (the account currency is immutable,
        // ADR-0014 §7, so there is no currency-change subscriber).
        services.AddScoped<INotificationHandler<DomainEventNotification<WalletDeleted>>, WalletDeletedHandler>();

        // К8, ADR-0013 §9: an account without operations is removed together with its snapshots.
        services.AddScoped<INotificationHandler<DomainEventNotification<AccountRemoved>>, AccountRemovedHandler>();

        services.AddHostedService<BalanceSnapshotSchedulerHostedService>();

        return services;
    }
}
