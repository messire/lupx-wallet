using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Operations.Infrastructure;

/// <summary>
/// ADR-0013 §3, К8 — the only implementation of Wallets.Application.IAccountHistorySource: true if an operation is
/// recorded on the account or a spill part is taken from it. Soft-deleted operations and transfer legs count
/// (restoration must stay possible); balance corrections do not (system rows, ADR-0002, §1). Registered in
/// AddOperationsModule.
/// </summary>
public sealed class OperationsAccountHistorySource(OperationsDbContext dbContext) : IAccountHistorySource
{
    public async Task<bool> HasHistoryAsync(AccountId accountId, CancellationToken cancellationToken) =>
        await dbContext.Operations.AnyAsync(x => x.AccountId == accountId && !x.IsCorrection, cancellationToken)
        || await dbContext.Operations.AnyAsync(x => x.SpillParts.Any(p => p.AccountId == accountId), cancellationToken);
}
