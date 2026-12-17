using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Debts.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.Wallets.Domain;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LupexWallet.Debts.Infrastructure;

/// <summary>Composition root of the Debts module (schema "debts", ADR-0010 §3) — called from Host/Program.cs.</summary>
public static class DebtsModuleExtensions
{
    public static IServiceCollection AddDebtsModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("LupexWallet")
            ?? throw new InvalidOperationException(
                "Не задана строка подключения ConnectionStrings:LupexWallet — требуется всем модулям (ADR-0001: одна база, схема на модуль).");

        services.AddScoped<DispatchDomainEventsInterceptor>();

        services.AddDbContext<DebtsDbContext>((provider, options) => options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", "debts"))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(provider.GetRequiredService<DispatchDomainEventsInterceptor>()));

        services.AddScoped<ICreditorRepository, CreditorRepository>();
        services.AddScoped<ILoanRepository, LoanRepository>();
        services.AddScoped<IDebtsUnitOfWork, DebtsUnitOfWork>();
        services.AddScoped<PaymentFactsReader>();
        services.AddScoped<LockedPaymentFactsReader>();
        services.AddScoped<ExpensePaymentRecorder>();
        services.AddScoped<DebtsReferenceValidator>();

        // ADR-0010 §4, §7: Debts-owned read port for Funds and Reporting.
        services.AddScoped<IDebtObligationsLookup, DebtObligationsLookup>();

        // ADR-0017 §6, §8: full loan schedules for the financial plan of Reporting.
        services.AddScoped<ILoanScheduleSource, LoanScheduleSource>();

        // ADR-0020 §2 (R1b): loan facts for the explicit plan ↔ loan link of Planning; default wallet unlinked on deletion.
        services.AddScoped<ILoanLinkLookup, LoanLinkLookup>();
        services.AddScoped<INotificationHandler<DomainEventNotification<WalletDeleted>>, DebtsWalletDeletedHandler>();

        // ADR-0002 §4: currencies referenced by loans are in use.
        services.AddScoped<IReferenceItemUsageProbe, DebtsReferenceItemUsageProbe>();

        return services;
    }
}
