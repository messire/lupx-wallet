using LupexWallet.Audit.Application;
using LupexWallet.BalanceHistory.Domain;
using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Debts.Domain;
using LupexWallet.ExchangeRates.Domain;
using LupexWallet.Funds.Domain;
using LupexWallet.Operations.Domain;
using LupexWallet.ReferenceData.Domain;
using LupexWallet.Wallets.Domain;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LupexWallet.Audit.Infrastructure;

/// <summary>
/// Composition root of the Audit module (schema "audit") — called from Host/Program.cs.
/// Registers the DbContext, the repository, and subscribers to domain events of all modules
/// (ADR-0006) — handlers live in Infrastructure and are registered manually (not via
/// MediatR.RegisterServicesFromAssembly, which in Program.cs only scans *.Application
/// assemblies, see ADR-0001/OperationEventHandlers.cs).
/// </summary>
public static class AuditModuleExtensions
{
    public static IServiceCollection AddAuditModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("LupexWallet")
            ?? throw new InvalidOperationException(
                "Не задана строка подключения ConnectionStrings:LupexWallet — требуется всем модулям (ADR-0001: одна база, схема на модуль).");

        // AuditEntry не поднимает собственных доменных событий (append-only, ADR-0006) —
        // DispatchDomainEventsInterceptor на AuditDbContext не подключается, но сам класс
        // интерцептора (общий на весь DI-scope, см. ADR-0001/ADR-0006) внедряется в
        // AuditRecorder напрямую как обычный Scoped-сервис — регистрация ниже.
        services.AddDbContext<AuditDbContext>((_, options) => options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", "audit"))
            .UseSnakeCaseNamingConvention());

        services.AddScoped<IAuditEntryRepository, AuditEntryRepository>();
        services.AddScoped<IAuditUnitOfWork, AuditUnitOfWork>();
        services.AddScoped<AuditRecorder>();

        RegisterEventHandlers(services);

        // Planning (ADR-0010 §6, §8)
        PlanningAuditHandlers.Register(services);
        SpendingPlanAuditHandlers.Register(services);
        FinancialPlanAuditHandlers.Register(services);

        return services;
    }

    private static void RegisterEventHandlers(IServiceCollection services)
    {
        // Wallets (WalletCreated/Updated/Archived/Deleted, PrimaryWalletChanged, WalletBalanceChanged).
        services.AddScoped<INotificationHandler<DomainEventNotification<WalletCreated>>, WalletCreatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<WalletUpdated>>, WalletUpdatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<WalletArchived>>, WalletArchivedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<WalletDeleted>>, WalletDeletedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<PrimaryWalletChanged>>, PrimaryWalletChangedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<WalletBalanceChanged>>, WalletBalanceChangedAuditHandler>();
        // Stage 2: accounts and the display currency (ADR-0013 §1; К10 = Б — AccountUnarchived).
        services.AddScoped<INotificationHandler<DomainEventNotification<AccountAdded>>, AccountAddedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<AccountRemoved>>, AccountRemovedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<AccountArchived>>, AccountArchivedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<AccountUnarchived>>, AccountUnarchivedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<WalletDisplayCurrencyChanged>>, WalletDisplayCurrencyChangedAuditHandler>();

        // ReferenceData (3 типа x create/deactivate/delete = 9 событий).
        services.AddScoped<INotificationHandler<DomainEventNotification<WalletTypeCreated>>, WalletTypeCreatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<WalletTypeDeactivated>>, WalletTypeDeactivatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<WalletTypeDeleted>>, WalletTypeDeletedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<UserSettingsUpdated>>, UserSettingsUpdatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<OperationTypeCreated>>, OperationTypeCreatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<OperationTypeDeactivated>>, OperationTypeDeactivatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<OperationTypeDeleted>>, OperationTypeDeletedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<OperationTypeUpdated>>, OperationTypeUpdatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<OperationTypeMoved>>, OperationTypeMovedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<OperationTypeRestored>>, OperationTypeRestoredAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<OperationTypeMerged>>, OperationTypeMergedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<CurrencyCreated>>, CurrencyCreatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<CurrencyRenamed>>, CurrencyRenamedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<CurrencyDeleted>>, CurrencyDeletedAuditHandler>();

        // Operations (OperationCreated/Updated/Deleted/Restored — a transfer is recorded as "Transfer" by its kind,
        // ADR-0014 §6; CorrectionRecalculated/Removed).
        services.AddScoped<INotificationHandler<DomainEventNotification<OperationCreated>>, OperationCreatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<OperationUpdated>>, OperationUpdatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<OperationDeleted>>, OperationDeletedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<OperationRestored>>, OperationRestoredAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<CorrectionRecalculated>>, CorrectionRecalculatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<CorrectionRemoved>>, CorrectionRemovedAuditHandler>();

        // BalanceHistory (BalanceSnapshotCreated/Updated/Deleted).
        services.AddScoped<INotificationHandler<DomainEventNotification<BalanceSnapshotCreated>>, BalanceSnapshotCreatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<BalanceSnapshotUpdated>>, BalanceSnapshotUpdatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<BalanceSnapshotDeleted>>, BalanceSnapshotDeletedAuditHandler>();

        // ExchangeRates (ExchangeRatesUpdated, ExchangeRateUpdateFailed, ExchangeRateHistoryLoaded).
        services.AddScoped<INotificationHandler<DomainEventNotification<ExchangeRatesUpdated>>, ExchangeRatesUpdatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<ExchangeRateUpdateFailed>>, ExchangeRateUpdateFailedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<ExchangeRateHistoryLoaded>>, ExchangeRateHistoryLoadedAuditHandler>();

        // Debts (ADR-0010 §3, §8): creditors, loans; payments/schedule enrich the owner's record.
        services.AddScoped<INotificationHandler<DomainEventNotification<CreditorCreated>>, CreditorCreatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<CreditorRenamed>>, CreditorRenamedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<CreditorDeactivated>>, CreditorDeactivatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<CreditorDeleted>>, CreditorDeletedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<LoanCreated>>, LoanCreatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<LoanUpdated>>, LoanUpdatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<LoanCancelled>>, LoanCancelledAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<LoanDeleted>>, LoanDeletedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<LoanScheduleChanged>>, LoanScheduleChangedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<LoanPaymentRecorded>>, LoanPaymentRecordedAuditHandler>();

        // Budgeting (ExpenseCategory*, Budget*) — ADR-0010 §8.
        services.AddBudgetingAuditHandlers();

        // ---- Funds (ADR-0010 §4, §8): FundCreated/Updated/Closed/Deleted, FundReserved/Released, FundSpendingRecorded ----
        services.AddScoped<INotificationHandler<DomainEventNotification<FundCreated>>, FundCreatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<FundUpdated>>, FundUpdatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<FundClosed>>, FundClosedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<FundDeleted>>, FundDeletedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<FundReserved>>, FundReservedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<FundReleased>>, FundReleasedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<FundSpendingRecorded>>, FundSpendingRecordedAuditHandler>();
        // ADR-0017 §14: reserve plans of a fund.
        services.AddScoped<INotificationHandler<DomainEventNotification<FundReservePlanCreated>>, FundReservePlanCreatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<FundReservePlanUpdated>>, FundReservePlanUpdatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<FundReservePlanDeleted>>, FundReservePlanDeletedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<FundContributionChanged>>, FundContributionChangedAuditHandler>();
    }
}
