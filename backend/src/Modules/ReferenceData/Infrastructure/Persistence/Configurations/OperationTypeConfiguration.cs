using LupexWallet.ReferenceData.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LupexWallet.ReferenceData.Infrastructure;

/// <summary>
/// Maps OperationType to reference_data.operation_types (schema.md). The behavior is a stable code in
/// <c>behavior_kind</c> (ADR-0014 §2, migration <c>OperationBehaviorAsCode</c>); the legacy column
/// <c>behavior_kind_id</c> and the table <c>operation_behavior_kinds</c> stay in the database (nullable,
/// unmapped) until the contract migration (issue #46, question 1).
/// </summary>
public sealed class OperationTypeConfiguration : IEntityTypeConfiguration<OperationType>
{
    /// <summary>Codes allowed by <c>ck_operation_types_behavior_kind</c>: Transfer only for the deactivated legacy rows.</summary>
    public const string BehaviorKindCheckSql =
        "behavior_kind IN ('Income', 'Expense', 'DeltaAdjustment', 'Transfer')";

    public void Configure(EntityTypeBuilder<OperationType> builder)
    {
        builder.ToTable("operation_types", t => t.HasCheckConstraint("ck_operation_types_behavior_kind", BehaviorKindCheckSql));

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id)
            .HasConversion(id => id.Value, value => new OperationTypeId(value))
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(200).IsRequired();

        builder.Property(x => x.Behavior)
            .HasConversion<string>()
            .HasColumnName("behavior_kind")
            .HasColumnType("text")
            .IsRequired();

        builder.Property(x => x.IsActive).HasColumnName("is_active").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();

        builder.HasIndex(x => x.Name)
            .HasDatabaseName("ux_operation_types_active_name")
            .IsUnique()
            .HasFilter("is_active");
    }
}
