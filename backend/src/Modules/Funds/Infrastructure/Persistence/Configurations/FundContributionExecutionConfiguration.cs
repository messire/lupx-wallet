using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>
/// Maps FundContributionExecution to funds.fund_contribution_executions (schema.md; ADR-0020 §4, R3). One row per occurrence
/// key — the unique index makes a concurrent first execution of the same occurrence fail instead of doubling it.
/// schedule_id is a plain id (a reserve plan or the fund itself); the row outlives a deleted reserve plan (history).
/// </summary>
public sealed class FundContributionExecutionConfiguration : IEntityTypeConfiguration<FundContributionExecution>
{
    public void Configure(EntityTypeBuilder<FundContributionExecution> builder)
    {
        builder.ToTable("fund_contribution_executions", table =>
        {
            table.HasCheckConstraint("ck_fund_contribution_executions_kind", "schedule_kind IN ('ReservePlan', 'Strategy')");
            table.HasCheckConstraint("ck_fund_contribution_executions_revision", "revision >= 1");
            table.HasCheckConstraint("ck_fund_contribution_executions_executed", "executed_amount >= 0");
            table.HasCheckConstraint(
                "ck_fund_contribution_executions_planned",
                "planned_amount IS NULL OR (planned_amount > 0 AND executed_amount <= planned_amount)");
            table.HasCheckConstraint(
                "ck_fund_contribution_executions_reconciled",
                "reconciled_amount >= 0 AND reconciled_amount <= executed_amount AND (is_reconciliation OR reconciled_amount = 0)");
            table.HasCheckConstraint(
                "ck_fund_contribution_executions_awaits_reconciliation",
                "NOT awaits_reconciliation OR (is_reconciliation AND executed_amount = 0 AND reconciled_amount = 0)");
        });

        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id)
            .HasConversion(id => id.Value, value => new FundContributionExecutionId(value))
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(e => e.FundId)
            .HasConversion(id => id.Value, value => new FundId(value))
            .HasColumnName("fund_id")
            .IsRequired();

        builder.Property(e => e.ScheduleId).HasColumnName("schedule_id").IsRequired();
        builder.Property(e => e.ScheduleKind).HasColumnName("schedule_kind").HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(e => e.Revision).HasColumnName("revision").IsRequired();
        builder.Property(e => e.OriginalDate).HasColumnName("original_date").IsRequired();

        builder.Property(e => e.AccountId)
            .HasConversion(id => id.Value, value => new AccountId(value))
            .HasColumnName("account_id")
            .IsRequired();

        builder.Property(e => e.CurrencyId)
            .HasConversion(id => id.Value, value => new CurrencyId(value))
            .HasColumnName("currency_id")
            .IsRequired();

        builder.Property(e => e.PlannedAmount).HasColumnName("planned_amount").HasColumnType("numeric");
        builder.Property(e => e.ExecutedAmount).HasColumnName("executed_amount").HasColumnType("numeric").IsRequired();
        // Release blocker #97: the part of executed_amount bound to the initial reserve by a reconciliation.
        builder.Property(e => e.ReconciledAmount).HasColumnName("reconciled_amount").HasColumnType("numeric").IsRequired();
        builder.Property(e => e.IsReconciliation).HasColumnName("is_reconciliation").IsRequired();
        // Release blocker #97 (ADR-0023 §6): a kept unreconciled cutoff of a legacy plan (old key), until its reconciliation.
        builder.Property(e => e.AwaitsReconciliation).HasColumnName("awaits_reconciliation").HasDefaultValue(false).IsRequired();
        builder.Property(e => e.RemainderCancelled).HasColumnName("remainder_cancelled").IsRequired();
        builder.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(e => e.UpdatedAt).HasColumnName("updated_at").IsRequired();

        builder.Ignore(e => e.Key);
        builder.Ignore(e => e.Outstanding);
        builder.Ignore(e => e.Status);

        builder.HasIndex(e => new { e.FundId, e.ScheduleId, e.Revision, e.OriginalDate })
            .IsUnique()
            .HasDatabaseName("ux_fund_contribution_executions_key");
    }
}
