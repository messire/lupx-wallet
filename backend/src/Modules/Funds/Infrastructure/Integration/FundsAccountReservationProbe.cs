using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>
/// The only implementation of Wallets.Application.IAccountReservationProbe (ADR-0010 §4; ADR-0013 §3, §9): true if an
/// active fund holds a non-zero allocation on the account — such an account cannot be deleted or archived (К8).
/// Released (zero) allocations do not count.
/// </summary>
public sealed class FundsAccountReservationProbe(FundsDbContext dbContext) : IAccountReservationProbe
{
    public Task<bool> HasActiveReservationsAsync(AccountId accountId, CancellationToken cancellationToken) =>
        (from allocation in dbContext.FundAllocations
         join fund in dbContext.Funds on allocation.FundId equals fund.Id
         where fund.Status == FundStatus.Active && allocation.AccountId == accountId && allocation.Amount != 0m
         select allocation.AccountId).AnyAsync(cancellationToken);
}
