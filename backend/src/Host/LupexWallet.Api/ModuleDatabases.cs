using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Api;

/// <summary>
/// DbContext'ы всех модулей в порядке применения миграций при старте (каждый — своя схема, ADR-0001).
/// Порядок важен: часть миграций одного модуля читает данные другого (например, перенос долгов в фонды,
/// ADR-0010 В13–В16), поэтому тот же порядок используется и копированием с прода (ADR-0016).
/// </summary>
public static class ModuleDatabases
{
    public static readonly IReadOnlyList<Type> InMigrationOrder =
    [
        typeof(LupexWallet.Wallets.Infrastructure.WalletsDbContext),
        typeof(LupexWallet.ReferenceData.Infrastructure.ReferenceDataDbContext),
        typeof(LupexWallet.Operations.Infrastructure.OperationsDbContext),
        typeof(LupexWallet.BalanceHistory.Infrastructure.BalanceHistoryDbContext),
        typeof(LupexWallet.ExchangeRates.Infrastructure.ExchangeRatesDbContext),
        typeof(LupexWallet.Audit.Infrastructure.AuditDbContext),
        typeof(LupexWallet.Budgeting.Infrastructure.BudgetingDbContext),

        // ---- ADR-0010 modules ----
        typeof(LupexWallet.Funds.Infrastructure.FundsDbContext),
        typeof(LupexWallet.Debts.Infrastructure.DebtsDbContext),
        typeof(LupexWallet.Planning.Infrastructure.PlanningDbContext),
    ];

    public static IEnumerable<DbContext> Resolve(IServiceProvider services) =>
        InMigrationOrder.Select(type => (DbContext)services.GetRequiredService(type));

    public static async Task MigrateAllAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        foreach (var context in Resolve(services))
        {
            await context.Database.MigrateAsync(cancellationToken);
        }
    }
}
