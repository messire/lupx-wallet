using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LupexWallet.Operations.Infrastructure;

/// <summary>
/// Maps Transfer → operations.transfers (schema.md). source_operation_id/target_operation_id
/// are plain columns with no EF-level relationship; the FK to operations.operations and their
/// UNIQUE constraints are added as raw SQL in the migration (see OperationConfiguration — same
/// cyclic dependency).
/// </summary>
public sealed class TransferConfiguration : IEntityTypeConfiguration<Transfer>
{
    public void Configure(EntityTypeBuilder<Transfer> builder)
    {
        builder.ToTable("transfers", table =>
        {
            table.HasCheckConstraint("ck_transfers_distinct_accounts", "source_account_id <> target_account_id");
            table.HasCheckConstraint("ck_transfers_amount_positive", "amount > 0");
            table.HasCheckConstraint("ck_transfers_target_amount_positive", "target_amount > 0");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id)
            .HasConversion(id => id.Value, value => new TransferId(value))
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(x => x.SourceWalletId)
            .HasConversion(id => id.Value, value => new WalletId(value))
            .HasColumnName("source_wallet_id")
            .IsRequired();

        builder.Property(x => x.TargetWalletId)
            .HasConversion(id => id.Value, value => new WalletId(value))
            .HasColumnName("target_wallet_id")
            .IsRequired();

        builder.Property(x => x.SourceOperationId)
            .HasConversion(id => id.Value, value => new OperationId(value))
            .HasColumnName("source_operation_id")
            .IsRequired();

        builder.Property(x => x.TargetOperationId)
            .HasConversion(id => id.Value, value => new OperationId(value))
            .HasColumnName("target_operation_id")
            .IsRequired();

        builder.Property<decimal>("_amount")
            .HasColumnName("amount")
            .HasColumnType("numeric")
            .IsRequired();

        builder.Property(x => x.CurrencyId)
            .HasConversion(id => id.Value, value => new CurrencyId(value))
            .HasColumnName("currency_id")
            .IsRequired();

        // ADR-0013 §7; migrated rows: accounts = wallets, target_amount = amount, target_currency_id = currency_id.
        builder.Property(x => x.SourceAccountId)
            .HasConversion(id => id.Value, value => new AccountId(value))
            .HasColumnName("source_account_id")
            .IsRequired();

        builder.Property(x => x.TargetAccountId)
            .HasConversion(id => id.Value, value => new AccountId(value))
            .HasColumnName("target_account_id")
            .IsRequired();

        builder.Property<decimal>("_targetAmount")
            .HasColumnName("target_amount")
            .HasColumnType("numeric")
            .IsRequired();

        builder.Property(x => x.TargetCurrencyId)
            .HasConversion(id => id.Value, value => new CurrencyId(value))
            .HasColumnName("target_currency_id")
            .IsRequired();

        builder.Ignore(x => x.Rate);
        builder.Ignore(x => x.TargetAmount);

        builder.Property(x => x.TransferDate).HasColumnName("transfer_date").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();

        // Soft delete (ADR-0002, §3): NULL = active; shared with both legs. Concurrency token, as on
        // operations: a concurrent second delete/restore of the same transfer fails instead of
        // applying the balance deltas twice.
        builder.Property(x => x.DeletedAt).HasColumnName("deleted_at").IsConcurrencyToken();

        builder.HasIndex(x => x.SourceWalletId).HasDatabaseName("ix_transfers_source_wallet");
        builder.HasIndex(x => x.TargetWalletId).HasDatabaseName("ix_transfers_target_wallet");
        builder.HasIndex(x => x.SourceAccountId).HasDatabaseName("ix_transfers_source_account");
        builder.HasIndex(x => x.TargetAccountId).HasDatabaseName("ix_transfers_target_account");
    }
}
