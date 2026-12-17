namespace LupexWallet.Funds.Domain;

/// <summary>Fund lifecycle (ADR-0010 §4, §8). Closed is final.</summary>
public enum FundStatus
{
    Active,
    Closed,
}

/// <summary>Why an allocation was decreased.</summary>
public enum FundReleaseReason
{
    /// <summary>The user released the reserve.</summary>
    Manual,

    /// <summary>The fund was closed and all allocations were released.</summary>
    FundClosed,

    /// <summary>A spending of the fund or a payment of the linked loan released the reserve (ADR-0010 §4, B9).</summary>
    LinkedPayment,

    /// <summary>The executed amount of a schedule occurrence was decreased or undone (R3).</summary>
    ContributionUndone,
}

/// <summary>Why an allocation was created or increased.</summary>
public enum FundReserveReason
{
    /// <summary>The user reserved money.</summary>
    Manual,

    /// <summary>
    /// The expense of a spending or a linked loan payment was soft-deleted and the reserve it had released
    /// came back (ADR-0010 §4, B9), within the wallet's free funds.
    /// </summary>
    LinkedPaymentDeleted,

    /// <summary>A schedule occurrence was executed (R3, ADR-0020 §4).</summary>
    Contribution,
}

/// <summary>
/// Explicit type of a fund (#125, the owner's decision of 2026-12-16 — replaces ADR-0010 B13 «у фонда нет видов»): a saving towards a
/// goal or an interest-free debt. <see cref="Unclassified"/> — a fund created before the type existed (or through the old API without
/// a type): never guessed from the name or the creditor, outside the debt repayment queue until the user chooses its type.
/// </summary>
public enum FundKind
{
    Unclassified,
    Goal,
    Debt,
}
