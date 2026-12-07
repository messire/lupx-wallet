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

    public const string IconCheckSql = "icon IS NULL OR icon ~ '^[a-z0-9-]{1,40}$'";
    public const string ColorCheckSql = "color IS NULL OR color ~ '^#[0-9A-Fa-f]{6}$'";

    public void Configure(EntityTypeBuilder<OperationType> builder)
    {
        builder.ToTable("operation_types", t =>
        {
            t.HasCheckConstraint("ck_operation_types_behavior_kind", BehaviorKindCheckSql);
            t.HasCheckConstraint("ck_operation_types_icon", IconCheckSql);
            t.HasCheckConstraint("ck_operation_types_color", ColorCheckSql);
            t.HasCheckConstraint("ck_operation_types_not_own_parent", "parent_id IS NULL OR parent_id <> id");
            t.HasCheckConstraint("ck_operation_types_sort_order", "sort_order >= 0");
        });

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

        // ADR-0018 §1: parent of the same tree; a node with children is never deleted (ON DELETE RESTRICT).
        builder.Property(x => x.ParentId)
            .HasConversion(id => id == null ? (Guid?)null : id.Value.Value, value => value == null ? null : new OperationTypeId(value.Value))
            .HasColumnName("parent_id");
        builder.HasOne<OperationType>()
            .WithMany()
            .HasForeignKey(x => x.ParentId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_operation_types_parent");
        builder.HasIndex(x => x.ParentId).HasDatabaseName("ix_operation_types_parent_id");

        builder.Property(x => x.SortOrder).HasColumnName("sort_order").IsRequired();
        builder.Property(x => x.Icon).HasColumnName("icon").HasMaxLength(40);
        builder.Property(x => x.Color).HasColumnName("color").HasMaxLength(7);

        // Names are unique among the ACTIVE siblings (ADR-0018 §5 п. 4): the expression index
        // ux_operation_types_active_sibling_name (behavior_kind, coalesce(parent_id, zero uuid), lower(name)) WHERE is_active
        // is created by SQL in migration OperationTypeHierarchy — EF Core cannot model an expression index.
    }
}
