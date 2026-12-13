using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LupexWallet.Planning.Infrastructure;

/// <summary>
/// Maps FinancialPlan to planning.financial_plans (schema.md, ADR-0020 §5, R4). The template versions and month overrides are
/// jsonb columns of the plan row: one row per plan, a regular source is one element, the audit diff sees the change, and the
/// version column is the optimistic concurrency token. At most one non-deleted plan is Active (unique partial index).
/// </summary>
public sealed class FinancialPlanConfiguration : IEntityTypeConfiguration<FinancialPlan>
{
    public const string SingleActiveIndex = "ux_financial_plans_single_active";

    public void Configure(EntityTypeBuilder<FinancialPlan> builder)
    {
        builder.ToTable("financial_plans", table =>
        {
            table.HasCheckConstraint(
                "ck_financial_plans_period",
                "period_from <= period_to AND extract(day from period_from) = 1 AND period_to - period_from < 366");
            table.HasCheckConstraint("ck_financial_plans_status", "status IN ('Draft', 'Active', 'Archived')");
            table.HasCheckConstraint("ck_financial_plans_scope", "scope IN ('SpendableIncluded', 'IncludedInTotal')");
            table.HasCheckConstraint("ck_financial_plans_version", "version >= 1 AND latest_revision >= 0");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id)
            .HasConversion(id => id.Value, value => new FinancialPlanId(value))
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(FinancialPlan.NameMaxLength).IsRequired();
        builder.Property(x => x.PeriodFrom).HasColumnName("period_from").IsRequired();
        builder.Property(x => x.PeriodTo).HasColumnName("period_to").IsRequired();
        builder.Property(x => x.CurrencyId)
            .HasConversion(id => id.Value, value => new CurrencyId(value))
            .HasColumnName("currency_id")
            .IsRequired();
        builder.Property(x => x.Scope).HasColumnName("scope").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(x => x.Version).HasColumnName("version").IsRequired().IsConcurrencyToken();
        builder.Property(x => x.LatestRevision).HasColumnName("latest_revision").IsRequired();
        builder.Property(x => x.ActivatedAt).HasColumnName("activated_at");
        builder.Property(x => x.ArchivedAt).HasColumnName("archived_at");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();
        builder.Property(x => x.DeletedAt).HasColumnName("deleted_at");
        builder.Property(x => x.TemplateJson).HasColumnName("template").HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.OverridesJson).HasColumnName("overrides").HasColumnType("jsonb").IsRequired();

        builder.Ignore(x => x.IsDeleted);
        builder.Ignore(x => x.TemplateEntryCount);

        builder.HasIndex(x => x.Status)
            .HasDatabaseName(SingleActiveIndex)
            .IsUnique()
            .HasFilter("status = 'Active' AND deleted_at IS NULL");
    }
}

/// <summary>Maps FinancialPlanRevision to planning.financial_plan_revisions: immutable, one number per plan.</summary>
public sealed class FinancialPlanRevisionConfiguration : IEntityTypeConfiguration<FinancialPlanRevision>
{
    public void Configure(EntityTypeBuilder<FinancialPlanRevision> builder)
    {
        builder.ToTable("financial_plan_revisions", table => table.HasCheckConstraint("ck_financial_plan_revisions_number", "number >= 1"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.FinancialPlanId)
            .HasConversion(id => id.Value, value => new FinancialPlanId(value))
            .HasColumnName("financial_plan_id")
            .IsRequired();
        builder.Property(x => x.Number).HasColumnName("number").IsRequired();
        builder.Property(x => x.AsOf).HasColumnName("as_of").IsRequired();
        builder.Property(x => x.ApprovedAt).HasColumnName("approved_at").IsRequired();
        builder.Property(x => x.ParametersJson).HasColumnName("parameters").HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.ExpansionJson).HasColumnName("expansion").HasColumnType("jsonb").IsRequired();

        builder.HasOne<FinancialPlan>().WithMany().HasForeignKey(x => x.FinancialPlanId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.FinancialPlanId, x.Number }).IsUnique().HasDatabaseName("ux_financial_plan_revisions_number");
    }
}
