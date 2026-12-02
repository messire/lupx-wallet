using LupexWallet.BalanceHistory.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LupexWallet.BalanceHistory.Infrastructure;

/// <summary>
/// Mapping of BalanceSnapshot → balance_history.balance_snapshots (schema.md) — composite
/// primary key (account_id, snapshot_date) since stage 2 (ADR-0013 §8, migration SnapshotsPerAccount),
/// no surrogate id (see the comment in BalanceHistory.Domain.BalanceSnapshot). wallet_id stays a
/// required column (listing and removal by wallet).
/// </summary>
public sealed class BalanceSnapshotConfiguration : IEntityTypeConfiguration<BalanceSnapshot>
{
    public void Configure(EntityTypeBuilder<BalanceSnapshot> builder)
    {
        builder.ToTable("balance_snapshots");

        builder.HasKey(x => new { x.AccountId, x.SnapshotDate });

        builder.Property(x => x.AccountId)
            .HasConversion(id => id.Value, value => new AccountId(value))
            .HasColumnName("account_id")
            .IsRequired();

        builder.Property(x => x.WalletId)
            .HasConversion(id => id.Value, value => new WalletId(value))
            .HasColumnName("wallet_id")
            .IsRequired();

        builder.Property(x => x.SnapshotDate).HasColumnName("snapshot_date").IsRequired();

        builder.Property<decimal>("_balanceAmount").HasColumnName("balance_amount").HasColumnType("numeric").IsRequired();

        builder.Property(x => x.CurrencyId)
            .HasConversion(id => id.Value, value => new CurrencyId(value))
            .HasColumnName("currency_id")
            .IsRequired();

        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();

        builder.HasIndex(x => new { x.WalletId, x.SnapshotDate }).HasDatabaseName("ix_balance_snapshots_wallet_date_desc").IsDescending(false, true);
    }
}
