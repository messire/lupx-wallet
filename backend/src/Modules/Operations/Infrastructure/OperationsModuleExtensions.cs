using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Operations.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.Wallets.Application;
using LupexWallet.Wallets.Domain;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LupexWallet.Operations.Infrastructure;

/// <summary>
/// Composition root of the Operations module (schema "operations") — called from
/// Host/Program.cs. Registers the DbContext, repositories, and command/query handlers.
/// </summary>
public static class OperationsModuleExtensions
{
    public static IServiceCollection AddOperationsModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("LupexWallet")
            ?? throw new InvalidOperationException(
                "Не задана строка подключения ConnectionStrings:LupexWallet — требуется всем модулям (ADR-0001: одна база, схема на модуль).");

        services.AddScoped<DispatchDomainEventsInterceptor>();

        services.AddDbContext<OperationsDbContext>((provider, options) => options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", "operations"))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(provider.GetRequiredService<DispatchDomainEventsInterceptor>()));

        services.AddScoped<IOperationRepository, OperationRepository>();
        services.AddScoped<IOperationsUnitOfWork, OperationsUnitOfWork>();
        services.AddScoped<IWalletOperationsLookup, WalletOperationsLookup>();
        services.AddScoped<IOperationRecorder, OperationRecorder>();
        services.AddScoped<IOperationFactsLookup, OperationFactsLookup>();

        // ADR-0026 §6: facts held unchanged until the commit of a loan schedule write (share row locks, ascending id).
        services.AddScoped<IOperationFactLocks, OperationFactLocks>();

        // ADR-0017 §8: the full ledger of a date range (every kind, with postings) for the financial plan (Reporting).
        services.AddScoped<IOperationLedgerLookup, OperationLedgerLookup>();
        services.AddScoped<IAccountCorrectionsReconciler, AccountCorrectionsReconciler>();

        // Stage 2 (ADR-0012 §2, ADR-0013 §5): the account of an operation and the spill of an expense.
        services.AddScoped<OperationAccountResolver>();
        services.AddScoped<ExpenseSplitPlanner>();

        // ADR-0002, §2: единственная реализация Wallets.Application.IWalletHistorySource
        // (удалённые операции считаются историей).
        services.AddScoped<IWalletHistorySource, OperationsWalletHistorySource>();

        // ADR-0013 §3, К8: единственная реализация Wallets.Application.IAccountHistorySource
        // (операции на счёте и части списания с него, удалённые тоже).
        services.AddScoped<IAccountHistorySource, OperationsAccountHistorySource>();

        // ADR-0002, §4: одна из двух реализаций ReferenceData.Application.IReferenceItemUsageProbe
        // (удалённые операции считаются использованием).
        services.AddScoped<IReferenceItemUsageProbe, OperationsReferenceItemUsageProbe>();
        // ADR-0018: usage, merge previews and merge re-pointing of operation-type references.
        services.AddScoped<IOperationTypeOperationsPort, OperationsOperationTypePort>();

        // ADR-0002, §2; ADR-0013 §9: balance corrections are removed with the wallet or the account.
        // Registered manually: MediatR scans only *.Application assemblies in Program.cs.
        services.AddScoped<INotificationHandler<DomainEventNotification<WalletDeleted>>, WalletDeletedHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<AccountRemoved>>, AccountRemovedHandler>();

        // ADR-0003, §6: startup reconciliation of the balance corrections.
        services.AddHostedService<StatedBalanceReconciliationHostedService>();

        return services;
    }
}
