using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LupexWallet.Wallets.Infrastructure;

/// <summary>
/// Maps Account (child entity of Wallet, ADR-0013 §1) to wallets.accounts. ux_accounts_wallet_currency enforces
/// М1 (one account per currency in a wallet, archived included) in the database as well.
/// </summary>
public sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> builder)
    {
        builder.ToTable("accounts");

        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id)
            .HasConversion(id => id.Value, value => new AccountId(value))
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(a => a.WalletId)
            .HasConversion(id => id.Value, value => new WalletId(value))
            .HasColumnName("wallet_id")
            .IsRequired();

        builder.Property(a => a.CurrencyId)
            .HasConversion(id => id.Value, value => new CurrencyId(value))
            .HasColumnName("currency_id")
            .IsRequired();

        builder.Property<decimal>("_initialBalanceAmount")
            .HasColumnName("initial_balance_amount")
            .HasColumnType("numeric")
            .IsRequired();

        builder.Property<decimal>("_currentBalanceAmount")
            .HasColumnName("current_balance_amount")
            .HasColumnType("numeric")
            .IsRequired();

        builder.Property(a => a.AccountingStartDate).HasColumnName("accounting_start_date").IsRequired();
        builder.Property(a => a.IsArchived).HasColumnName("is_archived").IsRequired();
        builder.Property(a => a.CreatedAt).HasColumnName("created_at").IsRequired();

        builder.Ignore(a => a.InitialBalance);
        builder.Ignore(a => a.CurrentBalance);

        builder.HasIndex(a => new { a.WalletId, a.CurrencyId })
            .HasDatabaseName("ux_accounts_wallet_currency")
            .IsUnique();
        builder.HasIndex(a => a.CurrencyId).HasDatabaseName("ix_accounts_currency");

        // ADR-0032 §1: the target of the deferrable FK fk_wallets_primary_account (migration PrimaryAccount).
        builder.HasIndex(a => new { a.WalletId, a.Id, a.CurrencyId }).HasDatabaseName("ux_accounts_wallet_id_currency").IsUnique();
    }
}
