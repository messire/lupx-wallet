using LupexWallet.SharedKernel;

namespace LupexWallet.ExchangeRates.Application;

/// <summary>
/// Request-scoped memo of the reads <see cref="ExchangeRateResolver"/> makes (issue #174, R1). One instance per DI scope
/// (HTTP request / background pass), never a singleton: another request always reads the database again.
/// Keys are the legs the resolver needs — every pair is resolved through the primary currency P (ADR-0013 §6):
/// <list type="bullet">
/// <item>the primary currency itself (only a known one; "no primary" is not kept);</item>
/// <item>latest leg currency→P (mode "latest", used by the plain rate and by "rate with date");</item>
/// <item>historical leg currency→P on or before a date (mode "on date");</item>
/// <item>historical legs currency→P for a range of dates (mode "range").</item>
/// </list>
/// A cross or inverse pair (from→to through P) is derived from these legs deterministically, so the pair, the mode and
/// the date are all covered by the leg keys. A missing leg (no rate) is kept as well, under the same key.
/// Any write of rates in the scope (refresh, manual rate, history load, currency deletion) and any change of the primary
/// currency (PrimaryWalletChanged, WalletDisplayCurrencyChanged) calls <see cref="Invalidate"/>.
/// </summary>
public sealed class ExchangeRateRequestCache
{
    private CurrencyId? _primary;
    private readonly Dictionary<(CurrencyId From, CurrencyId To), Leg?> _latest = new();
    private readonly Dictionary<(CurrencyId From, CurrencyId To, DateOnly OnOrBefore), Leg?> _historical = new();
    private readonly Dictionary<(CurrencyId From, CurrencyId To, DateOnly FromDate, DateOnly ToDate), Leg?[]> _ranges = new();

    /// <summary>A stored rate of currency→primary with the date it applies to (fetch date or rate date).</summary>
    public readonly record struct Leg(decimal Rate, DateOnly Date);

    public async Task<CurrencyId?> GetPrimaryAsync(Func<Task<CurrencyId?>> load)
    {
        if (_primary is { } cached)
        {
            return cached;
        }

        _primary = await load();
        return _primary;
    }

    public Task<Leg?> GetLatestLegAsync(CurrencyId from, CurrencyId to, Func<Task<Leg?>> load) =>
        GetOrLoadAsync(_latest, (from, to), load);

    public Task<Leg?> GetHistoricalLegAsync(CurrencyId from, CurrencyId to, DateOnly onOrBefore, Func<Task<Leg?>> load) =>
        GetOrLoadAsync(_historical, (from, to, onOrBefore), load);

    public Task<Leg?[]> GetRangeLegsAsync(
        CurrencyId from, CurrencyId to, DateOnly fromDate, DateOnly toDate, Func<Task<Leg?[]>> load) =>
        GetOrLoadAsync(_ranges, (from, to, fromDate, toDate), load);

    /// <summary>Forgets everything: the next lookup in this scope reads the database again.</summary>
    public void Invalidate()
    {
        _primary = null;
        _latest.Clear();
        _historical.Clear();
        _ranges.Clear();
    }

    private static async Task<TValue> GetOrLoadAsync<TKey, TValue>(
        Dictionary<TKey, TValue> store, TKey key, Func<Task<TValue>> load)
        where TKey : notnull
    {
        if (store.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var loaded = await load();
        store[key] = loaded;
        return loaded;
    }
}
