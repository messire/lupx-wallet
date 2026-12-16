using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LupexWallet.Planning.Infrastructure;

/// <summary>
/// Maps FinancialPlan to planning.financial_plans (schema.md, ADR-0020 §5, R4). The template versions and month overrides are
/// jsonb columns of the plan row: one row per plan, a regular source is one element, the audit diff sees the change, and the
/// version column is the optimistic concurrency token. #114 (ADR-0024 §2): one non-archived plan per calendar month and scope —
/// checked by the commands under an advisory lock and guarded by the trigger trg_financial_plans_open_period (migration
/// OpenFinancialPlans; 23P01 ex_financial_plans_open_period); legacy_status keeps the status before #114 (dry-run, rollback).
/// </summary>
public sealed class FinancialPlanConfiguration : IEntityTypeConfiguration<FinancialPlan>
{
    /// <summary>Name the trigger reports with SQLSTATE 23P01 when a plan would occupy a month already occupied in its scope.</summary>
    public const string OpenPeriodGuard = "ex_financial_plans_open_period";

    public const string OpenPeriodIndex = "ix_financial_plans_open_period";

    /// <summary>Shadow column: the status before the migration of #114 (Draft/Active/Archived); null for plans created after it.</summary>
    public const string LegacyStatus = "LegacyStatus";

    public void Configure(EntityTypeBuilder<FinancialPlan> builder)
    {
        builder.ToTable("financial_plans", table =>
        {
            table.HasCheckConstraint(
                "ck_financial_plans_period",
                "period_from <= period_to AND extract(day from period_from) = 1 AND period_to - period_from < 366");
            table.HasCheckConstraint("ck_financial_plans_status", "status IN ('Open', 'Archived')");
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

        builder.Property<string?>(LegacyStatus).HasColumnName("legacy_status").HasMaxLength(16);

        builder.Ignore(x => x.IsDeleted);
        builder.Ignore(x => x.IsEmpty);
        builder.Ignore(x => x.OccupiesPeriod);
        builder.Ignore(x => x.TemplateEntryCount);

        builder.HasIndex(x => new { x.Scope, x.PeriodFrom, x.PeriodTo })
            .HasDatabaseName(OpenPeriodIndex)
            .HasFilter("status = 'Open' AND deleted_at IS NULL");
    }
}

/// <summary>
/// Maps FinancialPlanRevision to planning.financial_plan_revisions: the immutable history of a plan, one number per plan —
/// approved revisions made before #114 and the automatic Change records (ADR-0024 §1).
/// </summary>
public sealed class FinancialPlanRevisionConfiguration : IEntityTypeConfiguration<FinancialPlanRevision>
{
    public void Configure(EntityTypeBuilder<FinancialPlanRevision> builder)
    {
        builder.ToTable("financial_plan_revisions", table =>
        {
            table.HasCheckConstraint("ck_financial_plan_revisions_number", "number >= 1");
            table.HasCheckConstraint(
                "ck_financial_plan_revisions_kind",
                "(kind = 'Approved' AND approved_at IS NOT NULL AND expansion IS NOT NULL) OR (kind = 'Change' AND action IS NOT NULL)");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.FinancialPlanId)
            .HasConversion(id => id.Value, value => new FinancialPlanId(value))
            .HasColumnName("financial_plan_id")
            .IsRequired();
        builder.Property(x => x.Number).HasColumnName("number").IsRequired();
        builder.Property(x => x.Kind).HasColumnName("kind").HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(x => x.Action).HasColumnName("action").HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.PlanVersion).HasColumnName("plan_version");
        builder.Property(x => x.RecordedAt).HasColumnName("recorded_at").IsRequired();
        builder.Property(x => x.AsOf).HasColumnName("as_of").IsRequired();
        builder.Property(x => x.ApprovedAt).HasColumnName("approved_at");
        builder.Property(x => x.ParametersJson).HasColumnName("parameters").HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.ExpansionJson).HasColumnName("expansion").HasColumnType("jsonb");
        builder.Property(x => x.ChangesJson).HasColumnName("changes").HasColumnType("jsonb");

        builder.HasOne<FinancialPlan>().WithMany().HasForeignKey(x => x.FinancialPlanId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.FinancialPlanId, x.Number }).IsUnique().HasDatabaseName("ux_financial_plan_revisions_number");
    }
}

/// <summary>
/// planning.financial_plan_intents (ADR-0024 §5, #114 for #115): captured planned intents of the months of a plan — a service table
/// of Planning, written only by the background capture; FK Restrict to the plan (soft delete keeps them).
/// </summary>
public sealed class FinancialPlanIntentConfiguration : IEntityTypeConfiguration<FinancialPlanIntent>
{
    public void Configure(EntityTypeBuilder<FinancialPlanIntent> builder)
    {
        builder.ToTable("financial_plan_intents", table =>
        {
            table.HasCheckConstraint(
                "ck_financial_plan_intents_state",
                "state IN ('Known', 'Removed', 'NotApplicable', 'Captured', 'Unknown')");
            table.HasCheckConstraint(
                "ck_financial_plan_intents_amount",
                "(state = 'Known' AND amount IS NOT NULL AND currency_id IS NOT NULL) OR (state <> 'Known' AND amount IS NULL)");
        });
        builder.HasKey(x => new { x.FinancialPlanId, x.Month, x.Kind, x.SourceId, x.OccurrenceKey });
        builder.Property(x => x.FinancialPlanId)
            .HasConversion(id => id.Value, value => new FinancialPlanId(value))
            .HasColumnName("financial_plan_id");
        builder.Property(x => x.Month).HasColumnName("month");
        builder.Property(x => x.Kind).HasColumnName("kind").HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.SourceId).HasColumnName("source_id");
        builder.Property(x => x.OccurrenceKey).HasColumnName("occurrence_key").HasMaxLength(100).IsRequired();
        builder.Property(x => x.OccurrenceDate).HasColumnName("occurrence_date");
        builder.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric");
        builder.Property(x => x.CurrencyId).HasColumnName("currency_id");
        builder.Property(x => x.State).HasColumnName("state").HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(x => x.CapturedAt).HasColumnName("captured_at").IsRequired();
        builder.Property(x => x.CapturedAsOf).HasColumnName("captured_as_of").IsRequired();

        builder.HasOne<FinancialPlan>().WithMany().HasForeignKey(x => x.FinancialPlanId).OnDelete(DeleteBehavior.Restrict);
    }
}
