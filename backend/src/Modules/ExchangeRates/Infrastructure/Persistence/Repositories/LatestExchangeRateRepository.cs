using LupexWallet.ExchangeRates.Application;
using LupexWallet.ExchangeRates.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.ExchangeRates.Infrastructure;

public sealed class LatestExchangeRateRepository(ExchangeRatesDbContext dbContext) : ILatestExchangeRateRepository
{
    public void Add(ExchangeRateQuote quote) => dbContext.LatestExchangeRates.Add(quote);

    /// <summary>Removes the tracked instance of the same pair if there is one (a no-tracking read would otherwise clash on the key).</summary>
    public void Remove(ExchangeRateQuote quote)
    {
        var tracked = dbContext.LatestExchangeRates.Local.FirstOrDefault(
            q => q.FromCurrencyId == quote.FromCurrencyId && q.ToCurrencyId == quote.ToCurrencyId);
        dbContext.LatestExchangeRates.Remove(tracked ?? quote);
    }

    public Task<ExchangeRateQuote?> FindAsync(CurrencyId from, CurrencyId to, CancellationToken cancellationToken) =>
        dbContext.LatestExchangeRates.FirstOrDefaultAsync(
            q => q.FromCurrencyId == from && q.ToCurrencyId == to, cancellationToken);

    public async Task<IReadOnlyList<ExchangeRateQuote>> GetAllAsync(CancellationToken cancellationToken) =>
        await dbContext.LatestExchangeRates.AsNoTracking().ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ExchangeRateQuote>> GetFromAsync(
        IReadOnlyCollection<CurrencyId> fromCurrencyIds, CancellationToken cancellationToken)
    {
        // At most two source currencies: one query each keeps the value-converted ids out of an IN list.
        var result = new List<ExchangeRateQuote>();
        foreach (var from in fromCurrencyIds.Distinct())
        {
            result.AddRange(await dbContext.LatestExchangeRates.AsNoTracking()
                .Where(q => q.FromCurrencyId == from)
                .ToListAsync(cancellationToken));
        }

        return result;
    }

    public Task RemoveAllForCurrencyAsync(CurrencyId currencyId, CancellationToken cancellationToken) =>
        dbContext.LatestExchangeRates
            .Where(q => q.FromCurrencyId == currencyId || q.ToCurrencyId == currencyId)
            .ExecuteDeleteAsync(cancellationToken);
}
