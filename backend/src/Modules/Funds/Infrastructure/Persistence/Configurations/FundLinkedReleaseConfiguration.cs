using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>
/// Maps FundLinkedRelease to funds.fund_linked_releases (schema.md). OperationId, WalletId and AccountId are
/// plain ids, no FK across schemas. Issue #157 (migration ReservePositions): one record per fund, operation and reserve
/// position (allocation_id → fund_allocations.id); account_id — the position's account, null for a general position. The
/// former surrogate column id (issue #46) stays nullable and unmapped.
/// </summary>
public sealed class FundLinkedReleaseConfiguration : IEntityTypeConfiguration<FundLinkedRelease>
{
    public void Configure(EntityTypeBuilder<FundLinkedRelease> builder)
    {
        builder.ToTable("fund_linked_releases", table =>
            table.HasCheckConstraint("ck_fund_linked_releases_amount_non_negative", "amount >= 0"));

        builder.HasKey(r => new { r.FundId, r.OperationId, r.AllocationId }).HasName("pk_fund_linked_releases");

        builder.Property(r => r.AllocationId).HasColumnName("allocation_id").IsRequired();

        builder.Property(r => r.FundId)
            .HasConversion(id => id.Value, value => new FundId(value))
            .HasColumnName("fund_id")
            .IsRequired();

        builder.Property(r => r.OperationId)
            .HasConversion(id => id.Value, value => new OperationId(value))
            .HasColumnName("operation_id")
            .IsRequired();

        builder.Property(r => r.WalletId)
            .HasConversion(id => id.Value, value => new WalletId(value))
            .HasColumnName("wallet_id")
            .IsRequired();

        builder.Property(r => r.AccountId)
            .HasConversion(id => id == null ? (Guid?)null : id.Value.Value, value => value == null ? null : new AccountId(value.Value))
            .HasColumnName("account_id");

        builder.Property(r => r.Amount).HasColumnName("amount").HasColumnType("numeric").IsRequired();
        builder.Property(r => r.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(r => r.UpdatedAt).HasColumnName("updated_at").IsRequired();

        builder.HasIndex(r => r.OperationId).HasDatabaseName("ix_fund_linked_releases_operation");
        builder.HasIndex(r => r.AllocationId).HasDatabaseName("ix_fund_linked_releases_allocation");
        builder.HasOne<FundAllocation>()
            .WithMany()
            .HasForeignKey(r => r.AllocationId)
            .HasConstraintName("fk_fund_linked_releases_allocation")
            .OnDelete(DeleteBehavior.Cascade);
    }
}
