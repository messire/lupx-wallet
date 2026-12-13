using LupexWallet.Budgeting.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LupexWallet.Budgeting.Infrastructure;

/// <summary>Maps ExpenseCategory to budgeting.expense_categories + expense_category_operation_types.</summary>
public sealed class ExpenseCategoryConfiguration : IEntityTypeConfiguration<ExpenseCategory>
{
    public const string OperationTypeUniqueIndex = "ux_expense_category_operation_types_operation_type";
    public const string ActiveNameUniqueIndex = "ux_expense_categories_active_name";

    public void Configure(EntityTypeBuilder<ExpenseCategory> builder)
    {
        builder.ToTable("expense_categories");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id)
            .HasConversion(id => id.Value, value => new ExpenseCategoryId(value))
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(ExpenseCategory.NameMaxLength).IsRequired();
        builder.Property(x => x.IsActive).HasColumnName("is_active").IsRequired();
        // R1b (ADR-0020 §2): add-only, existing categories get false (discretionary).
        builder.Property(x => x.IsNecessary).HasColumnName("is_necessary").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();

        builder.Ignore(x => x.OperationTypeIds);

        builder.HasIndex(x => x.Name)
            .HasDatabaseName(ActiveNameUniqueIndex)
            .IsUnique()
            .HasFilter("is_active");

        // Р10 (issue #46): the domain holds a set of OperationTypeId; the owned rows are a mapping detail reached
        // through the private field (no public navigation). The table and keys are unchanged.
        builder.OwnsMany<ExpenseCategoryMember>(ExpenseCategory.MembersField, member =>
        {
            member.ToTable("expense_category_operation_types");
            member.WithOwner().HasForeignKey("ExpenseCategoryId").HasConstraintName("fk_expense_category_operation_types_category");
            member.Property<ExpenseCategoryId>("ExpenseCategoryId")
                .HasConversion(id => id.Value, value => new ExpenseCategoryId(value))
                .HasColumnName("expense_category_id");
            member.Property(x => x.OperationTypeId)
                .HasConversion(id => id.Value, value => new OperationTypeId(value))
                .HasColumnName("operation_type_id")
                .ValueGeneratedNever();
            member.HasKey("ExpenseCategoryId", nameof(ExpenseCategoryMember.OperationTypeId));

            // ADR-0010 §5: an operation type belongs to at most one category.
            member.HasIndex(x => x.OperationTypeId).HasDatabaseName(OperationTypeUniqueIndex).IsUnique();
        });

        builder.Navigation(ExpenseCategory.MembersField).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

/// <summary>Maps Budget to budgeting.budgets + budget_category_limits.</summary>
public sealed class BudgetConfiguration : IEntityTypeConfiguration<Budget>
{
    public const string MonthCurrencyUniqueIndex = "ux_budgets_month_currency";

    public void Configure(EntityTypeBuilder<Budget> builder)
    {
        builder.ToTable("budgets", table =>
            table.HasCheckConstraint("ck_budgets_month_first_day", "EXTRACT(DAY FROM month) = 1"));

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id)
            .HasConversion(id => id.Value, value => new BudgetId(value))
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(x => x.Month).HasColumnName("month").IsRequired();
        builder.Property(x => x.CurrencyId)
            .HasConversion(id => id.Value, value => new CurrencyId(value))
            .HasColumnName("currency_id")
            .IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();

        builder.Ignore(x => x.BudgetMonth);

        builder.HasIndex(x => new { x.Month, x.CurrencyId }).HasDatabaseName(MonthCurrencyUniqueIndex).IsUnique();
        builder.HasIndex(x => x.CurrencyId).HasDatabaseName("ix_budgets_currency");

        builder.OwnsMany(x => x.Limits, limit =>
        {
            limit.ToTable("budget_category_limits", table =>
                table.HasCheckConstraint("ck_budget_category_limits_limit_non_negative", "limit_amount >= 0"));
            limit.WithOwner().HasForeignKey("BudgetId").HasConstraintName("fk_budget_category_limits_budget");
            limit.Property<BudgetId>("BudgetId")
                .HasConversion(id => id.Value, value => new BudgetId(value))
                .HasColumnName("budget_id");
            limit.Property(x => x.ExpenseCategoryId)
                .HasConversion(id => id.Value, value => new ExpenseCategoryId(value))
                .HasColumnName("expense_category_id")
                .ValueGeneratedNever();
            // numeric without precision: arbitrary precision (ADR-0005).
            limit.Property(x => x.Limit).HasColumnName("limit_amount").HasColumnType("numeric").IsRequired();
            limit.HasKey("BudgetId", nameof(CategoryLimit.ExpenseCategoryId));

            limit.HasOne<ExpenseCategory>()
                .WithMany()
                .HasForeignKey(x => x.ExpenseCategoryId)
                .HasConstraintName("fk_budget_category_limits_expense_category")
                .OnDelete(DeleteBehavior.Restrict);
            limit.HasIndex(x => x.ExpenseCategoryId).HasDatabaseName("ix_budget_category_limits_category");
        });

        builder.Navigation(x => x.Limits).HasField("_limits").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

/// <summary>budgeting.budget_month_selections (ADR-0020 §2, R1b): one row per month with the chosen budget ids (uuid[]).</summary>
public sealed class BudgetMonthSelectionConfiguration : IEntityTypeConfiguration<BudgetMonthSelection>
{
    public const string MonthUniqueIndex = "ux_budget_month_selections_month";

    public void Configure(EntityTypeBuilder<BudgetMonthSelection> builder)
    {
        builder.ToTable("budget_month_selections", t =>
            t.HasCheckConstraint("ck_budget_month_selections_first_day", "date_part('day', month) = 1"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.Month).HasColumnName("month").IsRequired();
        builder.Property<List<Guid>>("_budgetIds").HasColumnName("budget_ids").HasColumnType("uuid[]").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();
        builder.Ignore(x => x.BudgetIds);
        builder.HasIndex(x => x.Month).HasDatabaseName(MonthUniqueIndex).IsUnique();
    }
}
