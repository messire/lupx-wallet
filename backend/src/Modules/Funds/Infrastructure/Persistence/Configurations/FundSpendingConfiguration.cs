using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>
/// Maps FundSpending to funds.fund_spendings (schema.md; the former debts.debt_repayments). OperationId, WalletId and
/// AccountId are plain ids, no FK across schemas. Stage 2 (ADR-0012 М8): account_id — account C of the operation,
/// currency_id — the operation currency of the amount, manual_rate — units of the fund currency per one unit of it.
/// </summary>
public sealed class FundSpendingConfiguration : IEntityTypeConfiguration<FundSpending>
{
    public void Configure(EntityTypeBuilder<FundSpending> builder)
    {
        builder.ToTable("fund_spendings", table =>
        {
            table.HasCheckConstraint("ck_fund_spendings_amount_positive", "amount > 0");
            table.HasCheckConstraint("ck_fund_spendings_manual_rate_positive", "manual_rate IS NULL OR manual_rate > 0");
        });

        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(s => s.FundId)
            .HasConversion(id => id.Value, value => new FundId(value))
            .HasColumnName("fund_id")
            .IsRequired();

        builder.Property(s => s.OperationId)
            .HasConversion(id => id.Value, value => new OperationId(value))
            .HasColumnName("operation_id")
            .IsRequired();

        builder.Property(s => s.WalletId)
            .HasConversion(id => id.Value, value => new WalletId(value))
            .HasColumnName("wallet_id")
            .IsRequired();

        builder.Property(s => s.AccountId)
            .HasConversion(id => id.Value, value => new AccountId(value))
            .HasColumnName("account_id")
            .IsRequired();

        builder.Property(s => s.Amount).HasColumnName("amount").HasColumnType("numeric").IsRequired();

        builder.Property(s => s.CurrencyId)
            .HasConversion(id => id.Value, value => new CurrencyId(value))
            .HasColumnName("currency_id")
            .IsRequired();

        builder.Property(s => s.ManualRate).HasColumnName("manual_rate").HasColumnType("numeric");
        builder.Property(s => s.SpendingDate).HasColumnName("spending_date").IsRequired();
        builder.Property(s => s.CreatedAt).HasColumnName("created_at").IsRequired();

        // One operation is a spending of at most one fund.
        builder.HasIndex(s => s.OperationId).IsUnique().HasDatabaseName("ux_fund_spendings_operation");
        builder.HasIndex(s => s.FundId).HasDatabaseName("ix_fund_spendings_fund");
    }
}
