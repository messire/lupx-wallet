using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>
/// Maps FundReservePlan to funds.fund_reserve_plans (schema.md; ADR-0017 §14). Deleted with the fund (FK cascade).
/// account_id is a plain id (no FK across schemas); currency_id — the account currency, kept with the plan.
/// </summary>
public sealed class FundReservePlanConfiguration : IEntityTypeConfiguration<FundReservePlan>
{
    public void Configure(EntityTypeBuilder<FundReservePlan> builder)
    {
        builder.ToTable("fund_reserve_plans", table =>
        {
            table.HasCheckConstraint("ck_fund_reserve_plans_amount_positive", "amount > 0");
            table.HasCheckConstraint("ck_fund_reserve_plans_frequency", "frequency IN ('Once', 'Monthly')");
            table.HasCheckConstraint(
                "ck_fund_reserve_plans_end_date",
                "end_date IS NULL OR (frequency = 'Monthly' AND end_date >= start_date)");
        });

        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id)
            .HasConversion(id => id.Value, value => new FundReservePlanId(value))
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(p => p.FundId)
            .HasConversion(id => id.Value, value => new FundId(value))
            .HasColumnName("fund_id")
            .IsRequired();

        builder.Property(p => p.AccountId)
            .HasConversion(id => id.Value, value => new AccountId(value))
            .HasColumnName("account_id")
            .IsRequired();

        builder.Property(p => p.CurrencyId)
            .HasConversion(id => id.Value, value => new CurrencyId(value))
            .HasColumnName("currency_id")
            .IsRequired();

        builder.Property(p => p.Amount).HasColumnName("amount").HasColumnType("numeric").IsRequired();
        builder.Property(p => p.Frequency).HasColumnName("frequency").HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(p => p.StartDate).HasColumnName("start_date").IsRequired();
        builder.Property(p => p.EndDate).HasColumnName("end_date");
        // R3: revision, its first date and the tracking cutoff (backfilled by the migration for the existing plans).
        builder.Property(p => p.Revision).HasColumnName("revision").HasDefaultValue(1).HasSentinel(0).IsRequired();
        builder.Property(p => p.EffectiveFrom).HasColumnName("effective_from").IsRequired();
        builder.Property(p => p.TrackingStart).HasColumnName("tracking_start").IsRequired();
        builder.Property(p => p.ReconcileOnTrackingStart).HasColumnName("reconcile_on_tracking_start").HasDefaultValue(false).IsRequired();
        builder.Property(p => p.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(p => p.UpdatedAt).HasColumnName("updated_at").IsRequired();

        builder.Ignore(p => p.Values);

        builder.HasIndex(p => p.FundId).HasDatabaseName("ix_fund_reserve_plans_fund");
    }
}
