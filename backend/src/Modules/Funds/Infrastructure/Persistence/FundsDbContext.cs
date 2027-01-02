using LupexWallet.Funds.Domain;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>Schema "funds" (schema.md) — a dedicated DbContext per module (ADR-0001).</summary>
public sealed class FundsDbContext(DbContextOptions<FundsDbContext> options) : DbContext(options)
{
    public DbSet<Fund> Funds => Set<Fund>();
    public DbSet<FundAllocation> FundAllocations => Set<FundAllocation>();
    public DbSet<FundLinkedRelease> FundLinkedReleases => Set<FundLinkedRelease>();
    public DbSet<PaymentReleaseFact> PaymentReleaseFacts => Set<PaymentReleaseFact>();
    public DbSet<FundSpending> FundSpendings => Set<FundSpending>();
    public DbSet<FundReservePlan> FundReservePlans => Set<FundReservePlan>();
    public DbSet<FundContributionExecution> FundContributionExecutions => Set<FundContributionExecution>();
    public DbSet<FundReserveEntry> FundReserveEntries => Set<FundReserveEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("funds");
        modelBuilder.ApplyConfiguration(new FundConfiguration());
        modelBuilder.ApplyConfiguration(new FundAllocationConfiguration());
        modelBuilder.ApplyConfiguration(new FundLinkedReleaseConfiguration());
        modelBuilder.ApplyConfiguration(new PaymentReleaseFactConfiguration());
        modelBuilder.ApplyConfiguration(new FundSpendingConfiguration());
        modelBuilder.ApplyConfiguration(new FundReservePlanConfiguration());
        modelBuilder.ApplyConfiguration(new FundContributionExecutionConfiguration());
        modelBuilder.ApplyConfiguration(new FundReserveEntryConfiguration());
    }
}
