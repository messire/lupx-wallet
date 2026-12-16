using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Planning.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.Wallets.Domain;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LupexWallet.Planning.Infrastructure;

/// <summary>Composition root of the Planning module (schema "planning", ADR-0010 §6) — called from Host/Program.cs.</summary>
public static class PlanningModuleExtensions
{
    public static IServiceCollection AddPlanningModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("LupexWallet")
            ?? throw new InvalidOperationException(
                "Не задана строка подключения ConnectionStrings:LupexWallet — требуется всем модулям (ADR-0001: одна база, схема на модуль).");

        services.AddScoped<DispatchDomainEventsInterceptor>();

        services.AddDbContext<PlanningDbContext>((provider, options) => options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", PlanningDbContext.Schema))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(provider.GetRequiredService<DispatchDomainEventsInterceptor>()));

        services.AddScoped<IPlannedTransactionRepository, PlannedTransactionRepository>();
        services.AddScoped<IPlanningUnitOfWork, PlanningUnitOfWork>();
        services.AddScoped<PlannedTransactionReferences>();
        services.AddScoped<PlannedOccurrenceReader>();

        // ADR-0019: spending plans — storage, reference validation and the read port for Reporting.
        services.AddScoped<ISpendingPlanRepository, SpendingPlanRepository>();
        services.AddScoped<SpendingPlanReferences>();
        services.AddScoped<ISpendingPlansSource, SpendingPlansSource>();

        // R4 (ADR-0020 §5): saved financial plans, reference checks and the read port for Reporting.
        services.AddScoped<IFinancialPlanRepository, FinancialPlanRepository>();
        services.AddScoped<FinancialPlanReferences>();
        services.AddScoped<FinancialPlanHistory>();
        services.AddScoped<FinancialPlanViews>();
        services.AddScoped<IFinancialPlansSource, FinancialPlansSource>();

        // ADR-0024 §5 (#114 for #115): the capture of planned intents — post-commit signals of the sources and the only writer, a
        // background service (startup + daily 12:00 UTC).
        services.AddFinancialPlanIntentSignals();

        // ADR-0010 §7: read-only port for Reporting.
        services.AddScoped<IPlannedOccurrencesSource, PlannedOccurrencesSource>();

        // Issue #58 (ADR-0017 §8): full schedule with a passed asOf for Reporting's financial plan.
        services.AddScoped<PlanScheduleReader>();
        services.AddScoped<IPlanScheduleSource, PlanScheduleSource>();

        // ADR-0002 §4: an operation type or currency of a plan counts as used.
        services.AddScoped<IReferenceItemUsageProbe, PlanningReferenceItemUsageProbe>();
        // ADR-0018: usage, merge previews and merge re-pointing of operation-type references.
        services.AddScoped<IOperationTypePlansPort, PlanningOperationTypePort>();

        // Registered manually: MediatR scans only *.Application assemblies in Program.cs.
        services.AddScoped<INotificationHandler<DomainEventNotification<WalletDeleted>>, PlanningWalletDeletedHandler>();
        // R1b (ADR-0020 §2): a deleted loan or fund is unlinked from the plans.
        services.AddScoped<INotificationHandler<DomainEventNotification<Debts.Domain.LoanDeleted>>, PlanningLoanDeletedHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<Funds.Domain.FundDeleted>>, PlanningFundDeletedHandler>();

        // Stage 2 (ADR-0012 «Последствия»): a plan may reference a wallet of any currency. An account currency is
        // immutable (ADR-0014 §7: Wallet.ChangeCurrency and WalletCurrencyChanged are removed), so there is no
        // currency-change subscriber.

        return services;
    }
}
