using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LupexWallet.Reporting.Infrastructure;

/// <summary>
/// Composition root of the Reporting module (no schema of its own — reads only through other
/// modules' contracts) — called from Host/Program.cs. Registers only SpendingPlanPacingReader (ADR-0019) and the shared
/// projection service (ADR-0020 §2); otherwise Reporting.Application
/// references Wallets.Application.IWalletTotalsSource, BalanceHistory.Application.IWalletBalanceOnDateLookup
/// and ExchangeRates.Application.IExchangeRateLookup directly, and their implementations are already
/// registered by AddWalletsModule/AddBalanceHistoryModule/AddExchangeRatesModule (top-down direction,
/// not the consumer-owned port of ADR-0001, §2, way d). The same holds for the ADR-0010 §7 ports:
/// Funds.Application.IFundReservationsLookup, Debts.Application.IDebtObligationsLookup and
/// Planning.Application.IPlannedOccurrencesSource (registered by AddFunds/AddDebts/AddPlanningModule).
/// GetTotalAmountQueryHandler lives in Reporting.Application and is picked up by
/// MediatR.RegisterServicesFromAssembly in Program.cs via the already-registered AssemblyMarker.
/// </summary>
public static class ReportingModuleExtensions
{
    public static IServiceCollection AddReportingModule(this IServiceCollection services, IConfiguration configuration)
    {
        // ADR-0019: adapter of the owners' ports to the spending-plan calculator, shared by the list and the detail queries.
        services.AddScoped<LupexWallet.Reporting.Application.SpendingPlanPacingReader>();
        // ADR-0020 §2 (R1a): the shared projection for R1b/R2 consumers — one calculator, one snapshot.
        services.AddScoped<LupexWallet.Reporting.Application.IFinancialProjectionService, LupexWallet.Reporting.Application.FinancialProjectionService>();
        // ADR-0020 §5 (R4): expansion of a saved plan — the rolling forecast and Planning's reverse port for the baseline.
        services.AddScoped<LupexWallet.Reporting.Application.SavedPlanFundFacts>();
        services.AddScoped<LupexWallet.Reporting.Application.FinancialPlanExpansionService>();
        services.AddScoped<LupexWallet.Planning.Application.IFinancialPlanExpansion>(
            provider => provider.GetRequiredService<LupexWallet.Reporting.Application.FinancialPlanExpansionService>());
        return services;
    }
}
