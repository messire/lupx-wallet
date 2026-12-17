using LupexWallet.Debts.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LupexWallet.Debts.Infrastructure;

// Schema "debts" (schema.md). Ids of other modules (currency, wallet, operation) are plain uuid
// columns without FK (ADR-0001); FKs are used only inside the schema. The tables debts.debts and
// debts.debt_repayments are no longer mapped: debts were merged into funds (ADR-0010 B13, B16) and the
// Funds migration MergeDebtsIntoFunds copied their rows; the tables are kept until the owner approves
// dropping them (an irreversible change).

/// <summary>debts.creditors.</summary>
public sealed class CreditorConfiguration : IEntityTypeConfiguration<Creditor>
{
    public void Configure(EntityTypeBuilder<Creditor> builder)
    {
        builder.ToTable("creditors");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasConversion(id => id.Value, v => new CreditorId(v)).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
        builder.Property(x => x.IsActive).HasColumnName("is_active").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();
        builder.HasIndex(x => new { x.Name, x.CreatedAt }).HasDatabaseName("ix_creditors_name");
    }
}

/// <summary>debts.loans with its child tables debts.loan_schedule_items (owned values) and debts.loan_payments.</summary>
public sealed class LoanConfiguration : IEntityTypeConfiguration<Loan>
{
    public void Configure(EntityTypeBuilder<Loan> builder)
    {
        builder.ToTable("loans", t => t.HasCheckConstraint("ck_loans_amount_to_repay_positive", "amount_to_repay > 0"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasConversion(id => id.Value, v => new LoanId(v)).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.CreditorId).HasConversion(id => id.Value, v => new CreditorId(v)).HasColumnName("creditor_id").IsRequired();
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
        builder.Property(x => x.CurrencyId).HasConversion(id => id.Value, v => new CurrencyId(v)).HasColumnName("currency_id").IsRequired();
        builder.Property<decimal>("_amountToRepay").HasColumnName("amount_to_repay").HasColumnType("numeric").IsRequired();
        // ADR-0026 §4 (review #121 N4): the next free schedule position — positions are never reused.
        builder.Property<int>("_nextSchedulePosition").HasColumnName("next_schedule_position").IsRequired();
        builder.Property(x => x.StartDate).HasColumnName("start_date").IsRequired();
        builder.Property(x => x.CancelledAt).HasColumnName("cancelled_at");
        // R1b (ADR-0020 §2): nullable, ids of other modules without FK (ADR-0001).
        builder.Property(x => x.DefaultWalletId)
            .HasConversion(id => id == null ? (Guid?)null : id.Value.Value, v => v == null ? null : new WalletId(v.Value)).HasColumnName("default_wallet_id");
        builder.Property(x => x.ExpenseOperationTypeId)
            .HasConversion(id => id == null ? (Guid?)null : id.Value.Value, v => v == null ? null : new OperationTypeId(v.Value)).HasColumnName("expense_operation_type_id");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();
        builder.Ignore(x => x.AmountToRepay);
        builder.Ignore(x => x.IsCancelled);

        builder.HasOne<Creditor>().WithMany().HasForeignKey(x => x.CreditorId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_loans_creditor");
        builder.HasIndex(x => x.CreditorId).HasDatabaseName("ix_loans_creditor");
        builder.HasIndex(x => x.CurrencyId).HasDatabaseName("ix_loans_currency");
        builder.HasIndex(x => x.CreatedAt).HasDatabaseName("ix_loans_created_at");

        // Issue #46 (Р9): the schedule is a collection of values keyed by (loan_id, position); the former surrogate
        // column id stays nullable and unmapped (migration LoanValuesAndFactsOnly).
        builder.OwnsMany(x => x.Schedule, schedule =>
        {
            schedule.ToTable("loan_schedule_items", t => t.HasCheckConstraint("ck_loan_schedule_items_amount_positive", "amount > 0"));
            schedule.WithOwner().HasForeignKey("LoanId").HasConstraintName("fk_loan_schedule_items_loan");
            schedule.Property<LoanId>("LoanId").HasConversion(id => id.Value, v => new LoanId(v)).HasColumnName("loan_id");
            schedule.Property(x => x.Position).HasColumnName("position").ValueGeneratedNever();
            schedule.HasKey("LoanId", nameof(LoanScheduleEntry.Position)).HasName("pk_loan_schedule_items");
            schedule.Property(x => x.DueDate).HasColumnName("due_date").IsRequired();
            schedule.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric").IsRequired();

            // ADR-0026 §10: executed at creation (due before the business date), settled without payments. Existing rows — false.
            schedule.Property(x => x.IsExecuted).HasColumnName("is_executed").IsRequired();
            schedule.HasIndex("LoanId", nameof(LoanScheduleEntry.DueDate)).HasDatabaseName("ix_loan_schedule_items_loan_date");
        });
        builder.Navigation(x => x.Schedule).HasField("_schedule").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasMany(x => x.Payments).WithOne().HasForeignKey("LoanId")
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_loan_payments_loan");
        builder.Navigation(x => x.Payments).UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
    }
}

public sealed class LoanPaymentConfiguration : IEntityTypeConfiguration<LoanPayment>
{
    public void Configure(EntityTypeBuilder<LoanPayment> builder)
    {
        // Issue #46 (Р5): keyed by the operation (one operation pays at most one loan); the former columns id, wallet_id,
        // amount and payment_date stay nullable and unmapped (migration LoanValuesAndFactsOnly).
        builder.ToTable("loan_payments");
        builder.HasKey(x => x.OperationId).HasName("pk_loan_payments");
        builder.Property<LoanId>("LoanId").HasConversion(id => id.Value, v => new LoanId(v)).HasColumnName("loan_id").IsRequired();
        builder.Property(x => x.OperationId).HasConversion(id => id.Value, v => new OperationId(v)).HasColumnName("operation_id").ValueGeneratedNever();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();

        builder.HasIndex("LoanId").HasDatabaseName("ix_loan_payments_loan");
    }
}
