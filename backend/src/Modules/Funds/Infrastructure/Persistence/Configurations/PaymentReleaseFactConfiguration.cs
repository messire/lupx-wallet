using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>
/// Maps PaymentReleaseFact to funds.payment_release_facts (schema.md; #159, migration PaymentReleaseLines): one row per linked
/// payment operation (operation_id — a plain id, no FK across schemas), the fingerprint of the processed payment facts and whether
/// the distribution counts now (is_released).
/// </summary>
public sealed class PaymentReleaseFactConfiguration : IEntityTypeConfiguration<PaymentReleaseFact>
{
    public void Configure(EntityTypeBuilder<PaymentReleaseFact> builder)
    {
        builder.ToTable("payment_release_facts");
        builder.HasKey(f => f.OperationId).HasName("pk_payment_release_facts");
        builder.Property(f => f.OperationId)
            .HasConversion(id => id.Value, value => new OperationId(value))
            .HasColumnName("operation_id")
            .ValueGeneratedNever();
        builder.Property(f => f.Fingerprint).HasColumnName("fingerprint").HasMaxLength(64).IsRequired();
        builder.Property(f => f.IsReleased).HasColumnName("is_released").IsRequired();
        builder.Property(f => f.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(f => f.UpdatedAt).HasColumnName("updated_at").IsRequired();
    }
}
