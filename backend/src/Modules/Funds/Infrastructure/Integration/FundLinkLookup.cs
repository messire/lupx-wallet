using LupexWallet.Funds.Application;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>Implementation of the Funds-owned port <see cref="IFundLinkLookup"/> (ADR-0020 §2, R1b).</summary>
public sealed class FundLinkLookup(FundsDbContext dbContext) : IFundLinkLookup
{
    public async Task<FundLinkInfo?> GetAsync(FundId fundId, CancellationToken cancellationToken) =>
        await dbContext.Funds.AsNoTracking()
            .Where(f => f.Id == fundId)
            .Select(f => new { f.Id, f.Name, f.CurrencyId, Active = f.Status == Domain.FundStatus.Active, f.LinkedLoanId, f.Kind })
            .FirstOrDefaultAsync(cancellationToken) is { } f
            ? new FundLinkInfo(f.Id, f.Name, f.CurrencyId, f.Active, f.LinkedLoanId) { Kind = f.Kind.ToString() }
            : null;
}
