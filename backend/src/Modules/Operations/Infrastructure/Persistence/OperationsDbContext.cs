using LupexWallet.Operations.Domain;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Operations.Infrastructure;

/// <summary>Schema "operations" (schema.md) — one DbContext per module (ADR-0001); one aggregate: the transaction with postings (ADR-0014).</summary>
public sealed class OperationsDbContext(DbContextOptions<OperationsDbContext> options) : DbContext(options)
{
    public DbSet<Operation> Operations => Set<Operation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("operations");
        modelBuilder.ApplyConfiguration(new OperationConfiguration());
    }
}
