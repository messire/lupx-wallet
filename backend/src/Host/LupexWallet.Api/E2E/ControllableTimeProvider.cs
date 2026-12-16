namespace LupexWallet.Api.E2E;

/// <summary>
/// Clock of the application for the e2e stand (ADR-0020 §1, норма от 2026-12-16, #116): the system time shifted by an offset
/// that a test sets while the host runs (<c>PUT /api/v1/e2e/clock</c>) — the time keeps flowing from the set instant. Registered
/// instead of <see cref="TimeProvider.System"/> only in Development with <c>E2E:ControllableClock=true</c> (<see cref="E2EClock"/>).
/// </summary>
public sealed class ControllableTimeProvider : TimeProvider
{
    private readonly TimeProvider _inner;
    private long _offsetTicks;

    public ControllableTimeProvider(TimeProvider? inner = null) => _inner = inner ?? System;

    /// <summary>From now on «now» is <paramref name="utcNow"/> (and flows on from it).</summary>
    public void SetUtcNow(DateTimeOffset utcNow) =>
        Interlocked.Exchange(ref _offsetTicks, (utcNow.ToUniversalTime() - _inner.GetUtcNow()).Ticks);

    /// <summary>Back to the system time.</summary>
    public void Reset() => Interlocked.Exchange(ref _offsetTicks, 0);

    public override DateTimeOffset GetUtcNow() => _inner.GetUtcNow().AddTicks(Interlocked.Read(ref _offsetTicks));

    public override TimeZoneInfo LocalTimeZone => _inner.LocalTimeZone;
}
