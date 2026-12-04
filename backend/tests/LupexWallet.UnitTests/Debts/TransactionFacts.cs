using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.UnitTests.Debts;

/// <summary>
/// Transaction facts for the Funds and Debts tests built with the target contract of ADR-0014 §4 (issue #46): an explicit
/// <see cref="OperationKind"/> and postings — never the obsolete "kind by the sign of the delta" constructors.
/// </summary>
internal static class TransactionFacts
{
    public static readonly DateOnly DefaultDate = new(2026, 1, 1);

    /// <summary>A spill posting: <paramref name="taken"/> (positive) from the account, covering <paramref name="covered"/>.</summary>
    public static PostingFact Spill(AccountId accountId, WalletId walletId, CurrencyId currencyId, decimal taken, decimal covered, bool isManualRate = false) =>
        new(accountId, walletId, currencyId, -taken, PostingRole.Spill, covered, taken / covered, isManualRate);

    /// <summary>
    /// An expense of <paramref name="amount"/> in <paramref name="currencyId"/> on account C, the rest of the amount not
    /// covered by <paramref name="spills"/> taken from account C (a Main posting of 0 when everything is covered).
    /// </summary>
    public static OperationFact Expense(
        OperationId id, WalletId walletId, AccountId accountId, CurrencyId currencyId, decimal amount,
        DateOnly? date = null, bool isDeleted = false, params PostingFact[] spills) =>
        Of(id, OperationKind.Expense, walletId, accountId, currencyId, amount,
            -(amount - spills.Sum(s => s.CoveredAmount ?? 0m)), date, isDeleted, spills);

    public static OperationFact Income(
        OperationId id, WalletId walletId, AccountId accountId, CurrencyId currencyId, decimal amount, DateOnly? date = null, bool isDeleted = false) =>
        Of(id, OperationKind.Income, walletId, accountId, currencyId, amount, amount, date, isDeleted);

    /// <summary>A delta adjustment: the signed <paramref name="delta"/> on account C (not an expense, whatever its sign).</summary>
    public static OperationFact DeltaAdjustment(
        OperationId id, WalletId walletId, AccountId accountId, CurrencyId currencyId, decimal delta, DateOnly? date = null, bool isDeleted = false) =>
        Of(id, OperationKind.DeltaAdjustment, walletId, accountId, currencyId, delta, delta, date, isDeleted);

    /// <summary>A recorded expense, as IOperationRecorder returns it.</summary>
    public static RecordedOperation Recorded(
        OperationId id, WalletId walletId, AccountId accountId, CurrencyId currencyId, decimal amount, DateOnly date, params PostingFact[] spills)
    {
        var fact = Expense(id, walletId, accountId, currencyId, amount, date, false, spills);
        return new RecordedOperation(id, OperationKind.Expense, amount, currencyId, date, fact.Postings);
    }

    private static OperationFact Of(
        OperationId id, OperationKind kind, WalletId walletId, AccountId accountId, CurrencyId currencyId, decimal amount,
        decimal mainAmount, DateOnly? date, bool isDeleted, params PostingFact[] spills) =>
        new(id, kind, OperationTypeId.New(), amount, currencyId, date ?? DefaultDate, isDeleted,
            [new PostingFact(accountId, walletId, currencyId, mainAmount, PostingRole.Main), .. spills]);
}
