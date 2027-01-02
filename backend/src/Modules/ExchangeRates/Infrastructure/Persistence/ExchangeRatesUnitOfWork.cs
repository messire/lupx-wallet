using LupexWallet.ExchangeRates.Application;

namespace LupexWallet.ExchangeRates.Infrastructure;

public sealed class ExchangeRatesUnitOfWork(ExchangeRatesDbContext dbContext, ExchangeRateRequestCache cache) : IExchangeRatesUnitOfWork
{
    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        // A rate written in this scope must be visible to the next lookup of the same scope (issue #174 R1).
        cache.Invalidate();
        await dbContext.SaveChangesAsync(cancellationToken);
        cache.Invalidate();
    }

    public void ClearChangeTracker() => dbContext.ChangeTracker.Clear();
}
