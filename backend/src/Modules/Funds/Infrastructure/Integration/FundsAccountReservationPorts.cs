using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.Operations.Application;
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

/// <summary>
/// The only implementation of Operations.Application.IAccountReservedAmountSource (ADR-0012 М10, К2 = Б; ADR-0013 §3):
/// reserves of active funds per account, in the account currency, and free funds by the calculator
/// <see cref="ReservationCoverage"/> — the expense spill takes only free funds.
/// </summary>
public sealed class FundsAccountReservedAmountSource(IFundRepository repository) : IAccountReservedAmountSource
{
    public Task<IReadOnlyDictionary<AccountId, decimal>> GetReservedAsync(
        IReadOnlyCollection<AccountId> accountIds, CancellationToken cancellationToken) =>
        repository.GetReservedOnAccountsAsync(accountIds, cancellationToken);

    public async Task<IReadOnlyDictionary<AccountId, decimal>> GetFreeAsync(
        IReadOnlyDictionary<AccountId, decimal> balances, CancellationToken cancellationToken)
    {
        var reserved = await repository.GetReservedOnAccountsAsync(balances.Keys.ToList(), cancellationToken);
        return ReservationCoverage.FreeByAccount(balances, reserved);
    }
}
