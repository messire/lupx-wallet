using LupexWallet.SharedKernel;

namespace LupexWallet.Reporting.Application;

/// <summary>
/// Account scope of a projection (ADR-0017 §3, ADR-0020 §2–§3). An explicit parameter of every shared policy: the
/// position (cash/reserved/free), the facts and the trajectory are always computed for one scope.
/// </summary>
public enum PlanScopeKind
{
    /// <summary>
    /// Legacy: every account of the wallets with IncludeInTotal = true — archived accounts and archived wallets included
    /// (К8, Q16). Default of the existing endpoints (total amount, free funds, cash-flow forecast, financial plan).
    /// </summary>
    IncludedInTotal,

    /// <summary>Every account of every wallet.</summary>
    AllWallets,

    /// <summary>Every account of the chosen wallets.</summary>
    Wallets,

    /// <summary>
    /// Operational scope (ADR-0020 §3): accounts that are not archived, of wallets that are not archived and have
    /// IncludeInTotal = true. No separate "liquidity" flag: a piggy-bank wallet is in only by IncludeInTotal and archive state.
    /// </summary>
    SpendableIncluded,
}

/// <summary>Membership of a scheduled item in the scope (FinancialPlanScheduleItem.scopeMembership).</summary>
public enum PlanScopeMembership
{
    InScope,
    OutsideScope,
    Unassigned,
}

/// <summary>
/// Resolved scope: <paramref name="WalletIds"/> are the wallets of the cash trajectory, <paramref name="OutsideWalletIds"/> the
/// other known wallets (their plans form the outsideScope subtotal). <paramref name="ExcludedAccountIds"/> are accounts of the
/// scope wallets that are nevertheless outside the scope (archived accounts in <see cref="PlanScopeKind.SpendableIncluded"/>);
/// empty for the legacy scopes, so their accounts are exactly the accounts of <paramref name="WalletIds"/>.
/// </summary>
public sealed record PlanScopeInput(
    PlanScopeKind Kind,
    IReadOnlySet<WalletId> WalletIds,
    IReadOnlySet<WalletId> OutsideWalletIds,
    IReadOnlySet<AccountId>? ExcludedAccountIds = null)
{
    private static readonly IReadOnlySet<AccountId> NoAccounts = new HashSet<AccountId>();

    /// <summary>Accounts of the scope wallets that are outside the scope (never null).</summary>
    public IReadOnlySet<AccountId> ExcludedAccounts => ExcludedAccountIds ?? NoAccounts;

    /// <summary>Plans without a wallet and loan payments enter the trajectory only outside the Wallets scope (ADR-0017 §3).</summary>
    public bool UnassignedInScope => Kind != PlanScopeKind.Wallets;

    /// <summary>The account (of the given wallet) is part of the scope: its balance, reserves and postings count.</summary>
    public bool ContainsAccount(WalletId walletId, AccountId accountId) =>
        WalletIds.Contains(walletId) && !ExcludedAccounts.Contains(accountId);

    /// <summary>
    /// Membership of a movement bound to a wallet (or to none): a walletless plan or a loan payment is in the scope unless
    /// the scope is a set of chosen wallets (then Unassigned); a movement of a wallet outside the scope is OutsideScope.
    /// </summary>
    public PlanScopeMembership MembershipOf(WalletId? walletId) =>
        walletId is not { } w
            ? UnassignedInScope ? PlanScopeMembership.InScope : PlanScopeMembership.Unassigned
            : WalletIds.Contains(w) ? PlanScopeMembership.InScope : PlanScopeMembership.OutsideScope;
}

/// <summary>A wallet as the scope policy sees it: inclusion and archive flags of the wallet and of its accounts.</summary>
public sealed record ScopeWallet(WalletId WalletId, bool IncludeInTotal, bool IsArchived, IReadOnlyList<ScopeAccount> Accounts);

/// <summary>An account as the scope policy sees it.</summary>
public sealed record ScopeAccount(AccountId AccountId, bool IsArchived);

/// <summary>
/// The single scope rule of Reporting (ADR-0020 §3): which wallets and accounts a scope contains. The legacy
/// <see cref="PlanScopeKind.IncludedInTotal"/> is kept exactly (archive flags are ignored, К8/Q16);
/// <see cref="PlanScopeKind.SpendableIncluded"/> additionally drops archived wallets and archived accounts.
/// </summary>
public static class ReportingScopePolicy
{
    /// <summary>Whether the wallet belongs to the scope (<paramref name="chosen"/> is used only by <see cref="PlanScopeKind.Wallets"/>).</summary>
    public static bool IncludesWallet(PlanScopeKind kind, ScopeWallet wallet, IReadOnlySet<WalletId>? chosen = null) => kind switch
    {
        PlanScopeKind.IncludedInTotal => wallet.IncludeInTotal,
        PlanScopeKind.SpendableIncluded => wallet.IncludeInTotal && !wallet.IsArchived,
        PlanScopeKind.AllWallets => true,
        PlanScopeKind.Wallets => chosen?.Contains(wallet.WalletId) ?? false,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>Whether an account of an included wallet belongs to the scope.</summary>
    public static bool IncludesAccount(PlanScopeKind kind, ScopeAccount account) =>
        kind != PlanScopeKind.SpendableIncluded || !account.IsArchived;

    /// <summary>Resolves the scope over every known wallet.</summary>
    public static PlanScopeInput Resolve(PlanScopeKind kind, IEnumerable<ScopeWallet> wallets, IReadOnlySet<WalletId>? chosen = null)
    {
        var all = wallets.ToList();
        var inScope = all.Where(w => IncludesWallet(kind, w, chosen)).ToList();
        var walletIds = inScope.Select(w => w.WalletId).ToHashSet();
        var excludedAccounts = inScope
            .SelectMany(w => w.Accounts)
            .Where(a => !IncludesAccount(kind, a))
            .Select(a => a.AccountId)
            .ToHashSet();
        return new PlanScopeInput(
            kind,
            walletIds,
            all.Select(w => w.WalletId).Where(w => !walletIds.Contains(w)).ToHashSet(),
            excludedAccounts);
    }
}
