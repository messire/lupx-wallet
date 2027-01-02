using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Domain;

/// <summary>
/// The processed facts of one linked payment (a fund spending or a loan payment; ADR-0032 §4, #159 — critic GPT_FIX 0201 of #174):
/// the payment as a whole was distributed over the reserves of its funds, whatever that released (all, part or nothing — the
/// uncovered rest of the payment stays unreleased). <see cref="Fingerprint"/> — a hash of the payment facts the distribution was
/// planned from (wallet, currency, date, every posting with its account, currency, amount, role, covered amount and rate, the
/// manual rate of the spending; <c>PaymentReleaseService.FingerprintOf</c>); the rates on the date and the positions of the funds
/// are not facts of the payment. A repeated request with the same facts is a no-op even when the funds could now release more
/// (a reserve top-up, another rate); changed facts cancel the previous distribution of every fund and plan it again.
/// <see cref="IsReleased"/> — the distribution counts now; false after the cancellation of the operation (deleted or no longer an
/// expense), so a restore distributes it again once. One row per operation (funds.payment_release_facts); kept with the fund lines
/// (<see cref="FundLinkedRelease"/>) but outside the Fund aggregate — one payment can release several funds.
/// </summary>
public sealed class PaymentReleaseFact
{
    public OperationId OperationId { get; private set; }
    public string Fingerprint { get; private set; } = null!;
    public bool IsReleased { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private PaymentReleaseFact()
    {
        // EF Core only.
    }

    public static PaymentReleaseFact Create(OperationId operationId, string fingerprint, DateTimeOffset now) => new()
    {
        OperationId = operationId,
        Fingerprint = fingerprint,
        IsReleased = true,
        CreatedAt = now,
        UpdatedAt = now,
    };

    /// <summary>The payment was distributed (again) from these facts. Returns whether anything changed.</summary>
    public bool Released(string fingerprint, DateTimeOffset now)
    {
        if (IsReleased && Fingerprint == fingerprint)
        {
            return false;
        }

        Fingerprint = fingerprint;
        IsReleased = true;
        UpdatedAt = now;
        return true;
    }

    /// <summary>The operation was cancelled: its distribution no longer counts; the fingerprint stays as the history.</summary>
    public bool Cancelled(DateTimeOffset now)
    {
        if (!IsReleased)
        {
            return false;
        }

        IsReleased = false;
        UpdatedAt = now;
        return true;
    }
}
