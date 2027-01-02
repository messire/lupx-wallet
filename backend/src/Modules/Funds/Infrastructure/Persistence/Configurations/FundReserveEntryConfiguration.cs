using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>
/// #126: funds.fund_reserve_entries — the append-only reserve journal (no FK to the fund: the journal outlives a deleted fund).
/// #157: allocation_id — the reserve position of the line (no FK either, for the same reason); account_id null for a general
/// position; amount in the currency of the position.
/// </summary>
public sealed class FundReserveEntryConfiguration : IEntityTypeConfiguration<FundReserveEntry>
{
    public void Configure(EntityTypeBuilder<FundReserveEntry> builder)
    {
        builder.ToTable("fund_reserve_entries", table =>
        {
            table.HasCheckConstraint("ck_fund_reserve_entries_amount", "amount <> 0");
            table.HasCheckConstraint("ck_fund_reserve_entries_fund_kind", "fund_kind IN ('Unclassified', 'Goal', 'Debt')");
        });
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(e => e.FundId).HasConversion(id => id.Value, value => new FundId(value)).HasColumnName("fund_id").IsRequired();
        builder.Property(e => e.WalletId).HasConversion(id => id.Value, value => new WalletId(value)).HasColumnName("wallet_id").IsRequired();
        builder.Property(e => e.AllocationId).HasColumnName("allocation_id").IsRequired();
        builder.Property(e => e.AccountId)
            .HasConversion(id => id == null ? (Guid?)null : id.Value.Value, value => value == null ? null : new AccountId(value.Value))
            .HasColumnName("account_id");
        builder.Property(e => e.CurrencyId).HasConversion(id => id.Value, value => new CurrencyId(value)).HasColumnName("currency_id").IsRequired();
        builder.Property(e => e.Amount).HasColumnName("amount").HasColumnType("numeric").IsRequired();
        builder.Property(e => e.BusinessDate).HasColumnName("business_date").IsRequired();
        builder.Property(e => e.Reason).HasColumnName("reason").HasMaxLength(48).IsRequired();
        builder.Property(e => e.OperationId).HasColumnName("operation_id");
        builder.Property(e => e.RecordedAt).HasColumnName("recorded_at").IsRequired();
        // Critic C2: the fund type at the time of the line (the actual of a plan item is attributed by it).
        builder.Property(e => e.FundKind).HasColumnName("fund_kind").HasConversion<string>().HasMaxLength(16)
            .HasDefaultValue(FundKind.Unclassified).HasSentinel(FundKind.Unclassified).IsRequired();
        builder.HasIndex(e => e.BusinessDate).HasDatabaseName("ix_fund_reserve_entries_date");
        builder.HasIndex(e => e.FundId).HasDatabaseName("ix_fund_reserve_entries_fund");
        builder.HasIndex(e => e.AllocationId).HasDatabaseName("ix_fund_reserve_entries_allocation");
    }
}
