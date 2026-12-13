using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>
/// Maps FundAllocation to funds.fund_allocations (schema.md). WalletId and AccountId are plain ids, no FK across schemas.
/// Stage 2 (ADR-0012 М3, migration AllocationsPerAccount): one allocation per fund and account; currency_id — the
/// account currency of the amount; wallet_id stays as the account's wallet (denormalized). Issue #46 (Р7, migration
/// NaturalKeysAndFactsOnly): the key is (fund_id, account_id); the former surrogate column id stays nullable and unmapped.
/// </summary>
public sealed class FundAllocationConfiguration : IEntityTypeConfiguration<FundAllocation>
{
    /// <summary>Two concurrent first reserves of one fund on one account collide on this key.</summary>
    public const string PrimaryKeyName = "pk_fund_allocations";

    public void Configure(EntityTypeBuilder<FundAllocation> builder)
    {
        builder.ToTable("fund_allocations", table =>
        {
            table.HasCheckConstraint("ck_fund_allocations_amount_non_negative", "amount >= 0");
            table.HasCheckConstraint("ck_fund_allocations_initial_amount_non_negative", "initial_amount >= 0");
        });

        builder.HasKey(a => new { a.FundId, a.AccountId }).HasName(PrimaryKeyName);

        builder.Property(a => a.FundId)
            .HasConversion(id => id.Value, value => new FundId(value))
            .HasColumnName("fund_id")
            .IsRequired();

        builder.Property(a => a.WalletId)
            .HasConversion(id => id.Value, value => new WalletId(value))
            .HasColumnName("wallet_id")
            .IsRequired();

        builder.Property(a => a.AccountId)
            .HasConversion(id => id.Value, value => new AccountId(value))
            .HasColumnName("account_id")
            .IsRequired();

        builder.Property(a => a.CurrencyId)
            .HasConversion(id => id.Value, value => new CurrencyId(value))
            .HasColumnName("currency_id")
            .IsRequired();

        builder.Property(a => a.Amount).HasColumnName("amount").HasColumnType("numeric").IsRequired();
        // Release blocker #97: the reserve at the R3 cutoff, set by the migration (0 for later allocations).
        builder.Property(a => a.InitialAmount).HasColumnName("initial_amount").HasColumnType("numeric").IsRequired();
        builder.Property(a => a.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(a => a.UpdatedAt).HasColumnName("updated_at").IsRequired();

        builder.HasIndex(a => a.AccountId).HasDatabaseName("ix_fund_allocations_account");
        builder.HasIndex(a => a.WalletId).HasDatabaseName("ix_fund_allocations_wallet");
    }
}
