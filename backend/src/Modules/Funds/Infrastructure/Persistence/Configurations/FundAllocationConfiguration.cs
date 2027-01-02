using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>
/// Maps FundAllocation (a reserve position, ADR-0032 §2) to funds.fund_allocations (schema.md). WalletId and AccountId are
/// plain ids, no FK across schemas. Issue #157 (migration ReservePositions): the key is the stable id of the position (the
/// former surrogate column id, kept where it was set and filled for the rest); account_id is nullable (a general position of
/// the whole wallet); currency_id — the currency of the position. One position per fund, scope and currency, also with a NULL
/// account: two partial unique indexes (<see cref="AccountPositionIndexName"/>, <see cref="WalletPositionIndexName"/>).
/// </summary>
public sealed class FundAllocationConfiguration : IEntityTypeConfiguration<FundAllocation>
{
    public const string PrimaryKeyName = "pk_fund_allocations";

    /// <summary>Two concurrent first reserves of one fund on one account in one currency collide on this index.</summary>
    public const string AccountPositionIndexName = "ux_fund_allocations_account_position";

    /// <summary>Two concurrent first general reserves of one fund in one wallet and currency collide on this index.</summary>
    public const string WalletPositionIndexName = "ux_fund_allocations_wallet_position";

    public void Configure(EntityTypeBuilder<FundAllocation> builder)
    {
        builder.ToTable("fund_allocations", table =>
        {
            table.HasCheckConstraint("ck_fund_allocations_amount_non_negative", "amount >= 0");
            table.HasCheckConstraint("ck_fund_allocations_initial_amount_non_negative", "initial_amount >= 0");
        });

        builder.HasKey(a => a.Id).HasName(PrimaryKeyName);
        builder.Property(a => a.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(a => a.FundId)
            .HasConversion(id => id.Value, value => new FundId(value))
            .HasColumnName("fund_id")
            .IsRequired();

        builder.Property(a => a.WalletId)
            .HasConversion(id => id.Value, value => new WalletId(value))
            .HasColumnName("wallet_id")
            .IsRequired();

        // A converter of the non-nullable id on the nullable property (EF never passes null to it): an id list parameter of a
        // query (ids.Contains(a.AccountId.Value)) then gets the element mapping of AccountId.
        builder.Property(a => a.AccountId)
            .HasConversion(new ValueConverter<AccountId, Guid>(id => id.Value, value => new AccountId(value)))
            .HasColumnName("account_id");

        builder.Property(a => a.CurrencyId)
            .HasConversion(id => id.Value, value => new CurrencyId(value))
            .HasColumnName("currency_id")
            .IsRequired();

        builder.Property(a => a.Amount).HasColumnName("amount").HasColumnType("numeric").IsRequired();
        // Release blocker #97: the reserve at the R3 cutoff, set by the migration (0 for later allocations).
        builder.Property(a => a.InitialAmount).HasColumnName("initial_amount").HasColumnType("numeric").IsRequired();
        builder.Property(a => a.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(a => a.UpdatedAt).HasColumnName("updated_at").IsRequired();

        builder.Ignore(a => a.IsWalletWide);

        builder.HasIndex(a => new { a.FundId, a.AccountId, a.CurrencyId })
            .IsUnique()
            .HasFilter("account_id IS NOT NULL")
            .HasDatabaseName(AccountPositionIndexName);
        builder.HasIndex(a => new { a.FundId, a.WalletId, a.CurrencyId })
            .IsUnique()
            .HasFilter("account_id IS NULL")
            .HasDatabaseName(WalletPositionIndexName);
        builder.HasIndex(a => a.AccountId).HasDatabaseName("ix_fund_allocations_account");
        builder.HasIndex(a => a.WalletId).HasDatabaseName("ix_fund_allocations_wallet");
    }
}
