using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Read-only port published by Funds for Planning (ADR-0020 §2, R1b; ADR-0001 §2, way c): what an explicit link of a
/// planned payment to a fund needs to be validated — existence, status, currency and the link of the fund to a loan.
/// </summary>
public interface IFundLinkLookup
{
    /// <summary>The fund or null when it does not exist.</summary>
    Task<FundLinkInfo?> GetAsync(FundId fundId, CancellationToken cancellationToken);
}

/// <param name="LinkedLoanId">The fund is the reserve of this loan: its payments go by the loan schedule.</param>
public sealed record FundLinkInfo(FundId FundId, string Name, CurrencyId CurrencyId, bool IsActive, Guid? LinkedLoanId)
{
    /// <summary>#125: Goal, Debt or Unclassified (the name of <see cref="Domain.FundKind"/>).</summary>
    public string Kind { get; init; } = "Unclassified";
}
