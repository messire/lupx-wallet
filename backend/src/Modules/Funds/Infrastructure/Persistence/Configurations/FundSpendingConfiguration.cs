using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>
/// Maps FundSpending to funds.fund_spendings (schema.md; the former debts.debt_repayments). OperationId is a plain id, no
/// FK across schemas, and the key (one operation is a spending of at most one fund). Issue #46 (Р5, migration
/// NaturalKeysAndFactsOnly): the former copies of the operation — id, wallet_id, account_id, amount, currency_id,
/// spending_date — stay in the table as nullable columns and are no longer mapped (dropped by a later contract
/// migration); manual_rate_currency_id — the currency the manual rate is given for, set only with a manual rate.
/// </summary>
public sealed class FundSpendingConfiguration : IEntityTypeConfiguration<FundSpending>
{
    public void Configure(EntityTypeBuilder<FundSpending> builder)
    {
        builder.ToTable("fund_spendings", table =>
        {
            table.HasCheckConstraint("ck_fund_spendings_manual_rate_positive", "manual_rate IS NULL OR manual_rate > 0");
            table.HasCheckConstraint("ck_fund_spendings_fund_kind", "fund_kind IN ('Unclassified', 'Goal', 'Debt')");
        });

        builder.HasKey(s => s.OperationId).HasName("pk_fund_spendings");

        builder.Property(s => s.FundId)
            .HasConversion(id => id.Value, value => new FundId(value))
            .HasColumnName("fund_id")
            .IsRequired();

        builder.Property(s => s.OperationId)
            .HasConversion(id => id.Value, value => new OperationId(value))
            .HasColumnName("operation_id")
            .ValueGeneratedNever();

        builder.Property(s => s.ManualRate).HasColumnName("manual_rate").HasColumnType("numeric");

        builder.Property(s => s.ManualRateCurrencyId)
            .HasConversion(id => id!.Value.Value, value => new CurrencyId(value))
            .HasColumnName("manual_rate_currency_id");

        builder.Property(s => s.CreatedAt).HasColumnName("created_at").IsRequired();

        // Critic C2 (#125/#126): the fund type when the spending was recorded — a debt return stays a debt return; the existing rows
        // (recorded before the types existed) are Unclassified.
        builder.Property(s => s.FundKind).HasColumnName("fund_kind").HasConversion<string>().HasMaxLength(16)
            .HasDefaultValue(FundKind.Unclassified).HasSentinel(FundKind.Unclassified).IsRequired();

        builder.HasIndex(s => s.FundId).HasDatabaseName("ix_fund_spendings_fund");
    }
}
