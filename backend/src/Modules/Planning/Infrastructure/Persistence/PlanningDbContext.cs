using LupexWallet.Planning.Domain;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Planning.Infrastructure;

/// <summary>Schema "planning" (schema.md) — a dedicated DbContext per module (ADR-0001).</summary>
public sealed class PlanningDbContext(DbContextOptions<PlanningDbContext> options) : DbContext(options)
{
    public const string Schema = "planning";

    public DbSet<PlannedTransaction> PlannedTransactions => Set<PlannedTransaction>();

    public DbSet<SpendingPlan> SpendingPlans => Set<SpendingPlan>();

    public DbSet<FinancialPlan> FinancialPlans => Set<FinancialPlan>();

    public DbSet<FinancialPlanRevision> FinancialPlanRevisions => Set<FinancialPlanRevision>();

    public DbSet<FinancialPlanIntent> FinancialPlanIntents => Set<FinancialPlanIntent>();

    public DbSet<FinancialPlanPendingExplicitFund> FinancialPlanPendingExplicitFunds => Set<FinancialPlanPendingExplicitFund>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfiguration(new PlannedTransactionConfiguration());
        modelBuilder.ApplyConfiguration(new OccurrenceOverrideConfiguration());
        modelBuilder.ApplyConfiguration(new OccurrenceExecutionConfiguration());
        modelBuilder.ApplyConfiguration(new PlannedAmountChangeConfiguration());
        modelBuilder.ApplyConfiguration(new SpendingPlanConfiguration());
        modelBuilder.ApplyConfiguration(new FinancialPlanConfiguration());
        modelBuilder.ApplyConfiguration(new FinancialPlanRevisionConfiguration());
        modelBuilder.ApplyConfiguration(new FinancialPlanIntentConfiguration());
        modelBuilder.ApplyConfiguration(new FinancialPlanPendingExplicitFundConfiguration());
    }
}
