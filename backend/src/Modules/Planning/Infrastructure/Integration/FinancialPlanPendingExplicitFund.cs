using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LupexWallet.Planning.Infrastructure;

/// <summary>
/// An explicit change of the planning of a fund (ADR-0024 §5, rule C4) not yet applied by the capture — a service record of
/// Planning (not an aggregate, not audited). Written by the subscriber in the transaction of the fund command, so the explicit
/// signal survives a failed capture and a restart of the process; deleted by the capture once applied. <see cref="FinancialPlanId"/>
/// null — every plan referencing the fund; set — only that plan (the capture of the other plans succeeded, this one failed).
/// </summary>
public sealed class FinancialPlanPendingExplicitFund
{
    public Guid Id { get; private set; }
    public Guid FundId { get; private set; }
    public Guid? FinancialPlanId { get; private set; }
    public DateTimeOffset RequestedAt { get; private set; }

    private FinancialPlanPendingExplicitFund()
    {
        // EF Core only.
    }

    public static FinancialPlanPendingExplicitFund Create(Guid fundId, Guid? planId, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        FundId = fundId,
        FinancialPlanId = planId,
        RequestedAt = now,
    };
}

/// <summary>planning.financial_plan_pending_explicit_funds (ADR-0024 §5): the explicit fund signals awaiting the capture.</summary>
public sealed class FinancialPlanPendingExplicitFundConfiguration : IEntityTypeConfiguration<FinancialPlanPendingExplicitFund>
{
    public void Configure(EntityTypeBuilder<FinancialPlanPendingExplicitFund> builder)
    {
        builder.ToTable("financial_plan_pending_explicit_funds");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.FundId).HasColumnName("fund_id");
        builder.Property(x => x.FinancialPlanId).HasColumnName("financial_plan_id");
        builder.Property(x => x.RequestedAt).HasColumnName("requested_at").IsRequired();
    }
}
