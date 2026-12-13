using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Debts.Application;
using LupexWallet.Debts.Domain;
using LupexWallet.Funds.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.Wallets.Application;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>Composition root of the Funds module (schema "funds", ADR-0010 §4) — called from Host/Program.cs.</summary>
public static class FundsModuleExtensions
{
    public static IServiceCollection AddFundsModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("LupexWallet")
            ?? throw new InvalidOperationException(
                "Не задана строка подключения ConnectionStrings:LupexWallet — требуется всем модулям (ADR-0001: одна база, схема на модуль).");

        services.AddScoped<DispatchDomainEventsInterceptor>();

        services.AddDbContext<FundsDbContext>((provider, options) => options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", "funds"))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(provider.GetRequiredService<DispatchDomainEventsInterceptor>()));

        services.AddScoped<IFundRepository, FundRepository>();
        services.AddScoped<IFundsUnitOfWork, FundsUnitOfWork>();
        services.AddScoped<ReservationPolicy>();
        services.AddScoped<FundAccountResolver>();

        // ADR-0012 М3, М8: reserves and spendings in other currencies are converted at the current rates (per request cache).
        services.AddScoped<CurrentRateConverter>();
        services.AddScoped<FundViewBuilder>();
        services.AddScoped<FundLinkValidator>();
        services.AddScoped<FundSpendingRecorder>();
        services.AddScoped<FundSpendingWorkflow>();

        // Operation facts behind spendings (a deleted operation stops counting); the same reader Debts uses for loans.
        services.TryAddScoped<PaymentFactsReader>();
        services.AddScoped<IFundReservationsLookup, FundReservationsLookup>();

        // ADR-0017 §8: active funds with targets, remaining amounts and allocations for the financial plan (Reporting).
        services.AddScoped<FundReserveViewBuilder>();
        services.AddScoped<IFundReservesSource, FundReservesSource>();

        // ADR-0017 §8, §14: reserve plans of a fund (CRUD) and their occurrences for the financial plan (Reporting).
        services.AddScoped<FundReservePlanInputResolver>();
        services.AddScoped<FundReservePlanViewBuilder>();
        services.AddScoped<IFundReservePlansSource, FundReservePlansSource>();

        // ADR-0020 §4 (R3): strategies, the schedule rule and the execution of its occurrences.
        services.AddScoped<FundScheduleBuilder>();
        services.AddScoped<FundPlanningValidator>();
        services.AddScoped<FundContributionResolver>();

        // ADR-0020 §2 (R1b): fund facts for the explicit link of a planned payment (Planning).
        services.AddScoped<IFundLinkLookup, FundLinkLookup>();
        services.AddScoped<IFundPaymentRecorder, FundPaymentRecorder>();

        // ADR-0010 §4, B9: a linked loan payment releases the reserve (a spending of the fund releases it in its command);
        // deleting/restoring the expense of either undoes/redoes it.
        services.AddScoped<INotificationHandler<DomainEventNotification<LoanPaymentRecorded>>, FundsLoanPaymentRecordedHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<OperationDeleted>>, FundsOperationDeletedHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<OperationRestored>>, FundsOperationRestoredHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<OperationUpdated>>, FundsOperationUpdatedHandler>();

        // ADR-0010 §4: the only implementation of Wallets.Application.IWalletReservationProbe.
        services.AddScoped<IWalletReservationProbe, FundsWalletReservationProbe>();

        // ADR-0013 §3: the only implementations of Wallets.Application.IAccountReservationProbe (К8: an account with a
        // reserve is neither deleted nor archived) and Operations.Application.IAccountReservedAmountSource (К2 = Б: the
        // expense spill takes only free funds).
        services.AddScoped<IAccountReservationProbe, FundsAccountReservationProbe>();
        services.AddScoped<LupexWallet.Operations.Application.IAccountReservedAmountSource, FundsAccountReservedAmountSource>();

        // ADR-0002 §4: one of the implementations of ReferenceData.Application.IReferenceItemUsageProbe.
        services.AddScoped<IReferenceItemUsageProbe, FundsReferenceItemUsageProbe>();

        return services;
    }
}
