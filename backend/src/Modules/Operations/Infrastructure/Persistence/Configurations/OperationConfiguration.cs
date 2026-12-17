using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LupexWallet.Operations.Infrastructure;

/// <summary>
/// Maps the financial transaction (ADR-0014 §1) → operations.transactions, its postings → operations.postings (an owned
/// collection: loaded, saved, deleted and restored with the transaction). The pre-#46 tables operations.operations,
/// operation_spill_parts and transfers stay in the database untouched and are no longer mapped (migration
/// UnifiedTransactions, ADR-0014 §8).
/// <para>
/// postings.operation_date and postings.transaction_kind repeat the transaction's values (written only by the
/// aggregate): they carry the index (account_id, operation_date) and the database-level uniqueness of a stated balance
/// per account and date (ux_postings_correction_account_date) — a partial index cannot look at another table.
/// </para>
/// </summary>
public sealed class OperationConfiguration : IEntityTypeConfiguration<Operation>
{
    public const string CorrectionDateIndex = "ux_postings_correction_account_date";

    private const string Kinds = "'Income', 'Expense', 'Transfer', 'DeltaAdjustment', 'StatedBalanceCorrection'";

    public void Configure(EntityTypeBuilder<Operation> builder)
    {
        builder.ToTable("transactions", table =>
        {
            table.HasCheckConstraint("ck_transactions_kind", $"kind IN ({Kinds})");
            table.HasCheckConstraint(
                "ck_transactions_stated_balance", "(kind = 'StatedBalanceCorrection') = (stated_balance_amount IS NOT NULL)");
            table.HasCheckConstraint(
                "ck_transactions_operation_type", "(kind IN ('Transfer', 'StatedBalanceCorrection')) = (operation_type_id IS NULL)");
            table.HasCheckConstraint(
                "ck_transactions_correction_not_deleted", "kind <> 'StatedBalanceCorrection' OR deleted_at IS NULL");
            table.HasCheckConstraint(
                "ck_transactions_amount_positive", "kind NOT IN ('Income', 'Expense', 'Transfer') OR amount > 0");

            // Transfer fee (issue #120, ADR-0014 §3): all three columns or none, only on a transfer; amount is the debit
            // G = N + F, so 0 < F < G; a fixed fee is its value, a percent fee is exactly N × value / 100 with
            // N = amount − fee_amount (numeric is exact). The postings (another table) are −G / +T and T = N within one
            // currency — kept by the aggregate, like Q10 before.
            table.HasCheckConstraint(
                "ck_transactions_fee_shape",
                "(fee_mode IS NULL) = (fee_value IS NULL) AND (fee_mode IS NULL) = (fee_amount IS NULL)");
            table.HasCheckConstraint("ck_transactions_fee_transfer_only", "fee_mode IS NULL OR kind = 'Transfer'");
            table.HasCheckConstraint("ck_transactions_fee_mode", "fee_mode IS NULL OR fee_mode IN ('Fixed', 'Percent')");
            table.HasCheckConstraint(
                "ck_transactions_fee_amount", "fee_mode IS NULL OR (fee_value > 0 AND fee_amount > 0 AND fee_amount < amount)");
            table.HasCheckConstraint("ck_transactions_fee_fixed", "fee_mode IS DISTINCT FROM 'Fixed' OR fee_amount = fee_value");
            table.HasCheckConstraint(
                "ck_transactions_fee_percent",
                "fee_mode IS DISTINCT FROM 'Percent' OR (fee_value < 100 AND fee_amount * 100 = (amount - fee_amount) * fee_value)");

            // Issue #130: the description of an income or an expense only; stored trimmed and never empty (blank → NULL).
            // The length (≤ 255 characters = code points) is the varchar limit, checked by the domain before.
            table.HasCheckConstraint(
                "ck_transactions_description_kind", "description IS NULL OR kind IN ('Income', 'Expense')");
            table.HasCheckConstraint("ck_transactions_description_not_blank", "description IS NULL OR btrim(description) <> ''");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id)
            .HasConversion(id => id.Value, value => new OperationId(value))
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(x => x.Kind)
            .HasConversion<string>()
            .HasColumnName("kind")
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.OperationTypeId)
            .HasConversion(id => id == null ? (Guid?)null : id.Value.Value, value => value == null ? null : new OperationTypeId(value.Value))
            .HasColumnName("operation_type_id");

        builder.Property<decimal>("_amount").HasColumnName("amount").HasColumnType("numeric").IsRequired();
        builder.Property<decimal?>("_statedBalanceAmount").HasColumnName("stated_balance_amount").HasColumnType("numeric");

        builder.Property(x => x.CurrencyId)
            .HasConversion(id => id.Value, value => new CurrencyId(value))
            .HasColumnName("currency_id")
            .IsRequired();

        builder.Property(x => x.FeeMode).HasConversion<string>().HasColumnName("fee_mode").HasMaxLength(16);
        builder.Property(x => x.FeeValue).HasColumnName("fee_value").HasColumnType("numeric");
        builder.Property(x => x.FeeAmount).HasColumnName("fee_amount").HasColumnType("numeric");

        builder.Property(x => x.Description).HasColumnName("description").HasMaxLength(OperationDescription.MaxLength);

        builder.Property(x => x.OperationDate).HasColumnName("operation_date").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();

        // Soft delete (ADR-0002, §3): NULL = active. No HasQueryFilter — deleted rows stay visible to lists and to the
        // history/usage ports; balance reads exclude them explicitly. It is also the concurrency token: UPDATE is guarded
        // by `deleted_at IS NULL` / `= <loaded value>`, so of two concurrent delete/restore/edit requests only the first
        // succeeds and the balance delta is applied once (one row for a whole transfer).
        builder.Property(x => x.DeletedAt).HasColumnName("deleted_at").IsConcurrencyToken();

        builder.Ignore(x => x.Amount);
        builder.Ignore(x => x.StatedBalance);
        builder.Ignore(x => x.PrimaryPosting);
        builder.Ignore(x => x.WalletId);
        builder.Ignore(x => x.AccountId);
        builder.Ignore(x => x.SpillPostings);
        builder.Ignore(x => x.TransferTarget);
        builder.Ignore(x => x.AffectedAccountIds);
        builder.Ignore(x => x.WalletIds);
        builder.Ignore(x => x.AdjustmentMode);
        builder.Ignore(x => x.Fee);
        builder.Ignore(x => x.TransferAmount);

        builder.HasIndex(x => x.OperationDate).HasDatabaseName("ix_transactions_date");
        builder.HasIndex(x => x.OperationTypeId).HasDatabaseName("ix_transactions_operation_type");

        builder.OwnsMany(x => x.Postings, ConfigurePostings);
        builder.Navigation(x => x.Postings).HasField("_postings").UsePropertyAccessMode(PropertyAccessMode.Field);
    }

    private static void ConfigurePostings(OwnedNavigationBuilder<Operation, Posting> postings)
    {
        postings.ToTable("postings", table =>
        {
            table.HasCheckConstraint("ck_postings_role", "role IN ('Main', 'Spill', 'TransferSource', 'TransferTarget')");
            table.HasCheckConstraint("ck_postings_transaction_kind", $"transaction_kind IN ({Kinds})");
            table.HasCheckConstraint(
                "ck_postings_spill",
                "(role = 'Spill') = (covered_amount IS NOT NULL) AND (role <> 'Spill' OR (amount < 0 AND covered_amount > 0 AND rate > 0))");
            table.HasCheckConstraint("ck_postings_rate", "(role IN ('Spill', 'TransferTarget')) = (rate IS NOT NULL)");
            table.HasCheckConstraint("ck_postings_transfer_source_negative", "role <> 'TransferSource' OR amount < 0");
            table.HasCheckConstraint("ck_postings_transfer_target_positive", "role <> 'TransferTarget' OR (amount > 0 AND rate > 0)");
        });

        // ADR-0014 §6: the postings are part of the audit diff of the transaction ("Postings[<account id>].Amount", …) —
        // a move to another wallet or account and both sides of a transfer stay visible in the audit. The account is
        // unique inside a transaction (ux_postings_transaction_account); date and kind repeat the transaction's values.
        postings.HasAnnotation(AuditAnnotations.OwnedCollectionLabel, nameof(Posting.AccountId));
        postings.HasAnnotation(
            AuditAnnotations.ExcludedProperties, new[] { nameof(Posting.OperationDate), nameof(Posting.TransactionKind) });

        postings.WithOwner().HasForeignKey("TransactionId");
        postings.Property<OperationId>("TransactionId")
            .HasConversion(id => id.Value, value => new OperationId(value))
            .HasColumnName("transaction_id");

        postings.HasKey(p => p.Id);
        postings.Property(p => p.Id).HasColumnName("id").ValueGeneratedNever();
        postings.Property(p => p.Role).HasConversion<string>().HasColumnName("role").HasMaxLength(32).IsRequired();
        postings.Property(p => p.WalletId)
            .HasConversion(id => id.Value, value => new WalletId(value))
            .HasColumnName("wallet_id")
            .IsRequired();
        postings.Property(p => p.AccountId)
            .HasConversion(id => id.Value, value => new AccountId(value))
            .HasColumnName("account_id")
            .IsRequired();
        postings.Property(p => p.CurrencyId)
            .HasConversion(id => id.Value, value => new CurrencyId(value))
            .HasColumnName("currency_id")
            .IsRequired();
        postings.Property(p => p.Amount).HasColumnName("amount").HasColumnType("numeric").IsRequired();
        postings.Property(p => p.Position).HasColumnName("position").IsRequired();
        postings.Property(p => p.CoveredAmount).HasColumnName("covered_amount").HasColumnType("numeric");
        postings.Property(p => p.Rate).HasColumnName("rate").HasColumnType("numeric");
        postings.Property(p => p.IsManualRate).HasColumnName("is_manual_rate").IsRequired();
        postings.Property(p => p.OperationDate).HasColumnName("operation_date").IsRequired();
        postings.Property(p => p.TransactionKind)
            .HasConversion<string>()
            .HasColumnName("transaction_kind")
            .HasMaxLength(32)
            .IsRequired();

        postings.HasIndex(p => new { p.AccountId, p.OperationDate }).HasDatabaseName("ix_postings_account_date");
        postings.HasIndex(p => new { p.WalletId, p.OperationDate }).HasDatabaseName("ix_postings_wallet_date");
        // ADR-0014 §6: one posting per account in a transaction — protects against counting one account twice. Its leading
        // column transaction_id also serves the owner foreign key (no separate index on transaction_id).
        postings.HasIndex("TransactionId", nameof(Posting.AccountId))
            .HasDatabaseName("ux_postings_transaction_account")
            .IsUnique();

        // One stated balance per account and date; replacing it updates the same row (ADR-0003, §6; ADR-0013 §8). The kind
        // column is in the key only so that EF Core tells this index from ix_postings_account_date (an owned type has no
        // named HasIndex); the filter fixes it, so the uniqueness is per (account, date).
        postings.HasIndex(p => new { p.AccountId, p.OperationDate, p.TransactionKind })
            .HasDatabaseName(CorrectionDateIndex)
            .HasFilter("role = 'Main' AND transaction_kind = 'StatedBalanceCorrection'")
            .IsUnique();
    }
}
