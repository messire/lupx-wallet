using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Read-only port published by Funds for Reporting (ADR-0001 §2, way c; #139, ADR-0027 §4): the actual contributions of the funds —
/// the dated movements of the reserve journal and the legacy history of the removed contribution schedules. Funds has no contribution
/// schedule any more (#139): nothing here is a future accrual, and the planned amounts of a fund are set by the financial plan.
/// </summary>
public interface IFundContributionFactsSource
{
    /// <summary>
    /// The reserve journal lines of every fund (closed ones included) dated in [<paramref name="from"/>, <paramref name="to"/>] that
    /// change what was set aside: a reserve by the user or by a legacy executed occurrence (positive), the undo of a legacy execution and
    /// a release by the user (negative, <see cref="FundReserveMovement.IsWithdrawal"/> for the latter). A release by a spending, a loan
    /// payment or the closing of the fund is a repayment, not a movement of the contribution, and is left out; so is a reserve given
    /// back by a deleted spending. The consumer nets them per fund and month and never lets the result go below 0 (a reserve moved
    /// between accounts — released on one, reserved on another — is not a new contribution). One query.
    /// </summary>
    Task<IReadOnlyList<FundReserveMovement>> ListReserveMovementsAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>
    /// #139: the legacy execution records (R3, removed by #139) of every fund, closed ones included, whose occurrence date is in
    /// [<paramref name="from"/>, <paramref name="to"/>] — key, account, currency, planned and executed amounts — with the part executed
    /// before the reserve journal of the fund started (<see cref="FundContributionRecord.PreJournalAmount"/>): that part is the historical
    /// fact of the occurrence date, the rest is already a journal movement and is never counted twice. Read-only history. Two queries.
    /// </summary>
    Task<IReadOnlyList<FundContributionRecord>> ListContributionRecordsAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);
}

/// <summary>
/// #139: a dated movement of what a fund set aside, in the position currency <paramref name="CurrencyId"/> (signed): on one account,
/// or — #160 (ADR-0032 §2), <paramref name="AccountId"/> null — on the whole wallet <see cref="WalletId"/>. <see cref="IsDebt"/> — the fund was
/// a Debt when the line was written (critic C2: by the type at the time, never the current one); <see cref="IsWithdrawal"/> — a release
/// by the user (it lowers the contribution of its month, never below 0).
/// </summary>
public sealed record FundReserveMovement(FundId FundId, AccountId? AccountId, CurrencyId CurrencyId, DateOnly Date, decimal Amount)
{
    /// <summary>#160: the wallet of the position (of the account for an addressed line).</summary>
    public WalletId WalletId { get; init; }

    public bool IsDebt { get; init; }

    public bool IsWithdrawal { get; init; }
}

/// <summary>
/// A legacy execution record of a contribution occurrence (R3, #115; read-only since #139): the fund, the key (schedule, revision,
/// original date), the account and its currency, the planned amount (null — Surplus), the executed amount, whether the rest was
/// cancelled and the part executed before the fund's reserve journal started (<see cref="PreJournalAmount"/>, account currency).
/// </summary>
public sealed record FundContributionRecord(
    FundId FundId,
    Guid ScheduleId,
    int Revision,
    DateOnly OriginalDate,
    AccountId AccountId,
    CurrencyId CurrencyId,
    decimal? PlannedAmount,
    decimal ExecutedAmount,
    bool RemainderCancelled)
{
    public decimal PreJournalAmount { get; init; }
}
