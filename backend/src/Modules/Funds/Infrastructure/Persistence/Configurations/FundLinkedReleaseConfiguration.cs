using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>
/// Maps FundLinkedRelease to funds.fund_linked_releases (schema.md). OperationId, WalletId, AccountId and SourceAccountId are
/// plain ids, no FK across schemas. Issue #157 (migration ReservePositions): the reserve position (allocation_id →
/// fund_allocations.id); account_id — the position's account, null for a general position. Issue #159 (migration
/// PaymentReleaseLines): one record per fund, operation, position and paying account (source_account_id — the idempotency key of
/// a release line), with the part of the payment used (source_amount, in the source account currency) and the rate (rate,
/// rate_kind, rate_date). The former surrogate column id (issue #46) stays nullable and unmapped.
/// </summary>
public sealed class FundLinkedReleaseConfiguration : IEntityTypeConfiguration<FundLinkedRelease>
{
    public void Configure(EntityTypeBuilder<FundLinkedRelease> builder)
    {
        builder.ToTable("fund_linked_releases", table =>
        {
            table.HasCheckConstraint("ck_fund_linked_releases_amount_non_negative", "amount >= 0");
            table.HasCheckConstraint("ck_fund_linked_releases_source_amount_non_negative", "source_amount >= 0");
            // A fact never uses the current rate (ADR-0004: that is the forecast only).
            table.HasCheckConstraint(
                "ck_fund_linked_releases_rate_kind", "rate_kind IN ('Same', 'Payment', 'Manual', 'Historical')");
        });

        builder.HasKey(r => new { r.FundId, r.OperationId, r.AllocationId, r.SourceAccountId }).HasName("pk_fund_linked_releases");

        builder.Property(r => r.SourceAccountId)
            .HasConversion(id => id.Value, value => new AccountId(value))
            .HasColumnName("source_account_id")
            .IsRequired();

        builder.Property(r => r.SourceAmount).HasColumnName("source_amount").HasColumnType("numeric").IsRequired();
        builder.Property(r => r.Rate).HasColumnName("rate").HasColumnType("numeric");
        builder.Property(r => r.RateKind).HasColumnName("rate_kind").HasConversion<string>().HasColumnType("text").IsRequired();
        builder.Property(r => r.RateDate).HasColumnName("rate_date");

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
