using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LupexWallet.Planning.Infrastructure;

/// <summary>
/// Maps SpendingPlan to planning.spending_plans (schema.md, ADR-0019 §1). The scopes are uuid[] columns (ids in their
/// order, without duplicates; empty — all): they are read whole with the plan and re-pointed in one UPDATE on a type merge.
/// </summary>
public sealed class SpendingPlanConfiguration : IEntityTypeConfiguration<SpendingPlan>
{
    public void Configure(EntityTypeBuilder<SpendingPlan> builder)
    {
        builder.ToTable("spending_plans", table =>
        {
            table.HasCheckConstraint("ck_spending_plans_amount_positive", "amount > 0");
            table.HasCheckConstraint("ck_spending_plans_period", "start_date <= end_date AND end_date - start_date < 366");
            table.HasCheckConstraint(
                "ck_spending_plans_finished_on", "finished_on IS NULL OR (finished_on >= start_date AND finished_on <= end_date)");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id)
            .HasConversion(id => id.Value, value => new SpendingPlanId(value))
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(SpendingPlan.NameMaxLength).IsRequired();
        builder.Property(x => x.CurrencyId)
            .HasConversion(id => id.Value, value => new CurrencyId(value))
            .HasColumnName("currency_id")
            .IsRequired();
        builder.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric").IsRequired();
        builder.Property(x => x.StartDate).HasColumnName("start_date").IsRequired();
        builder.Property(x => x.EndDate).HasColumnName("end_date").IsRequired();
        builder.Property(x => x.FinishedOn).HasColumnName("finished_on");
        builder.Property(x => x.WalletIds).HasColumnName("wallet_ids").HasColumnType("uuid[]").IsRequired();
        builder.Property(x => x.OperationTypeIds).HasColumnName("operation_type_ids").HasColumnType("uuid[]").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();
        builder.Property(x => x.DeletedAt).HasColumnName("deleted_at");

        builder.Ignore(x => x.IsDeleted);
        builder.Ignore(x => x.DaysTotal);

        builder.HasIndex(x => x.CurrencyId).HasDatabaseName("ix_spending_plans_currency");
        builder.HasIndex(x => x.OperationTypeIds).HasDatabaseName("ix_spending_plans_operation_types").HasMethod("gin");
    }
}
