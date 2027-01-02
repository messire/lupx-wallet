using LupexWallet.SharedKernel;

namespace LupexWallet.Wallets.Domain;

/// <summary>
/// Wallet aggregate (ddd-model.md, §2.1; ADR-0012 §1, ADR-0013 §1): a set of accounts in different
/// currencies (<see cref="Account"/>, a child entity) with one primary account (ADR-0032 §1) whose currency is the
/// wallet (display) currency. The wallet balance is not
/// stored — it is the sum of the accounts converted into the display currency on read (ADR-0013 §4).
/// The legacy columns currency_id / initial_balance_amount / current_balance_amount stay in the database
/// (a snapshot at migration time) but are not mapped. An account currency is immutable (ADR-0014 §7): the
/// primary account is changed instead, and an account in another currency is added (explicitly or
/// automatically, <see cref="EnsureAccount"/>).
/// </summary>
public sealed class Wallet : AggregateRoot<WalletId>
{
    private readonly List<Account> _accounts = [];

    public string Name { get; private set; } = null!;
    public WalletTypeId WalletTypeId { get; private set; }
    public string? PurposeDescription { get; private set; }

    /// <summary>
    /// ADR-0032 §1: the primary account — exactly one, not archived, of this wallet. Its currency is the wallet currency
    /// (<see cref="DisplayCurrencyId"/>) and the default currency of a new operation. Changed only by
    /// <see cref="ChangePrimaryAccount"/>; archiving or deleting it needs a replacement.
    /// </summary>
    public AccountId PrimaryAccountId { get; private set; }

    /// <summary>
    /// Wallet currency = the currency of the primary account (ADR-0032 §1; the independent choice of ADR-0012 М14 is gone).
    /// Stored denormalized (display_currency_id) and kept equal to the primary account currency by this aggregate and by the
    /// deferrable FK fk_wallets_primary_account (wallet id, primary account id, currency) in the database.
    /// </summary>
    public CurrencyId DisplayCurrencyId { get; private set; }

    /// <summary>Accounting start date of the wallet; the account created with the wallet and automatic accounts get it (К4).</summary>
    public DateOnly AccountingStartDate { get; private set; }

    public bool IncludeInTotal { get; private set; }
    public bool IsPrimary { get; private set; }
    public bool IsArchived { get; private set; }
    public int DisplayOrder { get; private set; }
    public string? Color { get; private set; }
    public string? Icon { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>All accounts, archived included, in creation order.</summary>
    public IReadOnlyList<Account> Accounts => _accounts.OrderBy(a => a.CreatedAt).ThenBy(a => a.Id.Value).ToList();

    private Wallet()
    {
        // Только для EF Core — материализация через backing fields.
    }

    private void Touch() => UpdatedAt = DateTimeOffset.UtcNow;

    /// <summary>
    /// Creates a wallet with one account in the currency of <paramref name="initialBalance"/> (UC-01, ADR-0012 §1);
    /// the display currency is that currency. The first account reuses the wallet id (ADR-0013 §2: the same rule
    /// as for migrated wallets, so a single-account wallet looks the same whether it was migrated or created).
    /// <paramref name="isFirstWallet"/> is determined by the caller (Application layer, via
    /// IWalletRepository.AnyExistsAsync) — the aggregate itself cannot know whether other wallets exist.
    /// </summary>
    public static Wallet Create(
        WalletId id,
        string name,
        WalletTypeId walletTypeId,
        Money initialBalance,
        DateOnly accountingStartDate,
        string? purposeDescription,
        bool includeInTotal,
        int displayOrder,
        string? color,
        string? icon,
        bool isFirstWallet)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new WalletNameRequiredException();
        }

        var isPrimary = isFirstWallet;
        var now = DateTimeOffset.UtcNow;
        var wallet = new Wallet
        {
            Id = id,
            Name = name.Trim(),
            WalletTypeId = walletTypeId,
            DisplayCurrencyId = initialBalance.CurrencyId,
            AccountingStartDate = accountingStartDate,
            PurposeDescription = purposeDescription,
            // Решено, Q8: основной кошелек всегда включен в общую сумму.
            IncludeInTotal = isPrimary || includeInTotal,
            IsPrimary = isPrimary,
            IsArchived = false,
            DisplayOrder = displayOrder,
            Color = color,
            Icon = icon,
            CreatedAt = now,
            UpdatedAt = now,
        };

        var account = Account.Create(AccountId.OfMigratedWallet(id), id, initialBalance, accountingStartDate, now);
        wallet._accounts.Add(account);
        // ADR-0032 §1: the first account is the primary one.
        wallet.PrimaryAccountId = account.Id;

        wallet.Raise(new WalletCreated(id));
        wallet.Raise(new AccountAdded(id, account.Id, account.CurrencyId, account.InitialBalance, accountingStartDate, IsAutomatic: false));
        if (isPrimary)
        {
            wallet.Raise(new PrimaryWalletChanged(id, PreviousPrimaryWalletId: null));
        }

        return wallet;
    }

    public void UpdateDetails(
        string name,
        WalletTypeId walletTypeId,
        string? purposeDescription,
        bool includeInTotal,
        int displayOrder,
        string? color,
        string? icon)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new WalletNameRequiredException();
        }

        Name = name.Trim();
        WalletTypeId = walletTypeId;
        PurposeDescription = purposeDescription;
        // Решено, Q8: у основного кошелька признак нельзя выключить.
        IncludeInTotal = IsPrimary || includeInTotal;
        DisplayOrder = displayOrder;
        Color = color;
        Icon = icon;
        Touch();

        Raise(new WalletUpdated(Id));
    }

    /// <summary>
    /// ADR-0032 §1: makes <paramref name="accountId"/> the primary account — atomically, without moving money or rewriting
    /// history. The account must belong to this wallet and be active. The wallet currency follows the account currency.
    /// </summary>
    public void ChangePrimaryAccount(AccountId accountId)
    {
        var account = FindAccount(accountId) ?? throw new PrimaryAccountNotInWalletException();
        if (account.IsArchived)
        {
            throw new PrimaryAccountArchivedException();
        }

        if (account.Id == PrimaryAccountId)
        {
            return;
        }

        var previousAccountId = PrimaryAccountId;
        var oldCurrencyId = DisplayCurrencyId;
        PrimaryAccountId = account.Id;
        DisplayCurrencyId = account.CurrencyId;
        Touch();
        Raise(new WalletPrimaryAccountChanged(Id, previousAccountId, account.Id));
        if (oldCurrencyId != account.CurrencyId)
        {
            Raise(new WalletDisplayCurrencyChanged(Id, oldCurrencyId, account.CurrencyId));
        }
    }

    /// <summary>The primary account (ADR-0032 §1).</summary>
    public Account PrimaryAccount => GetAccount(PrimaryAccountId);

    public void Archive()
    {
        if (IsPrimary)
        {
            throw new CannotArchivePrimaryWalletException();
        }

        IsArchived = true;
        Touch();
        Raise(new WalletArchived(Id));
    }

    /// <summary>Called by PrimaryWalletPolicy on the new primary wallet.</summary>
    public void MarkAsPrimary(WalletId? previousPrimaryWalletId)
    {
        if (IsArchived)
        {
            throw new CannotSetArchivedWalletAsPrimaryException();
        }

        IsPrimary = true;
        IncludeInTotal = true;
        Touch();
        Raise(new PrimaryWalletChanged(Id, previousPrimaryWalletId));
    }

    /// <summary>Called by PrimaryWalletPolicy on the previous primary wallet.</summary>
    public void UnmarkAsPrimary()
    {
        IsPrimary = false;
        Touch();
    }

    // ---------------- Accounts (ADR-0012 §1, ADR-0013 §1, §9) ----------------

    public Account? FindAccount(AccountId accountId) => _accounts.FirstOrDefault(a => a.Id == accountId);

    public Account? FindAccountByCurrency(CurrencyId currencyId) => _accounts.FirstOrDefault(a => a.CurrencyId == currencyId);

    public Account GetAccount(AccountId accountId) => FindAccount(accountId) ?? throw new AccountNotFoundException();

    /// <summary>
    /// Adds an account (М1: at most one per currency, an archived account occupies its currency too).
    /// Explicit addition — any initial balance and start date (К4); automatic — see <see cref="EnsureAccount"/>.
    /// </summary>
    public Account AddAccount(AccountId accountId, Money initialBalance, DateOnly accountingStartDate)
    {
        var account = AddAccountCore(accountId, initialBalance, accountingStartDate, isAutomatic: false);
        Touch();
        return account;
    }

    /// <summary>
    /// The account in <paramref name="currencyId"/> for a new operation or transfer; created when missing
    /// (М9, М15; К1, К7, question 8): initial balance 0, accounting start date = the wallet's (К4). An archived
    /// account of that currency is used and automatically returned from the archive (К10 = Б, see
    /// <see cref="ArchivedAccountRules"/>), raising <see cref="AccountUnarchived"/>.
    /// </summary>
    public Account EnsureAccount(CurrencyId currencyId, AccountId newAccountId)
    {
        var existing = FindAccountByCurrency(currencyId);
        if (existing is not null)
        {
            if (existing.IsArchived)
            {
                ArchivedAccountRules.ForNewOperation(existing);
                Touch();
                Raise(new AccountUnarchived(Id, existing.Id));
            }

            return existing;
        }

        var account = AddAccountCore(newAccountId, Money.Zero(currencyId), AccountingStartDate, isAutomatic: true);
        Touch();
        return account;
    }

    /// <summary>
    /// Deletes an account without history (М16, К8). The account is removed from the aggregate (EF deletes the
    /// orphan row); snapshots and corrections are removed by the subscribers of <see cref="AccountRemoved"/>.
    /// </summary>
    public void RemoveAccount(
        AccountId accountId, bool hasHistory, bool hasActiveReservations, AccountId? replacementPrimaryAccountId = null)
    {
        var account = GetAccount(accountId);

        if (_accounts.Count == 1)
        {
            throw AccountIsLastException.ForDelete();
        }

        ArchivedAccountRules.EnsureNotLastActive(this, account);

        if (hasHistory)
        {
            throw new AccountHasHistoryException();
        }

        if (hasActiveReservations)
        {
            throw new AccountHasReservationsException();
        }

        ReplacePrimaryIfNeeded(account, replacementPrimaryAccountId);
        _accounts.Remove(account);
        Touch();
        Raise(new AccountRemoved(Id, account.Id, account.CurrencyId));
    }

    /// <summary>Archives an account (К8). Repeated archiving is a no-op (returns false, no event).</summary>
    public bool ArchiveAccount(AccountId accountId, bool hasActiveReservations, AccountId? replacementPrimaryAccountId = null)
    {
        var account = GetAccount(accountId);
        if (account.IsArchived)
        {
            return false;
        }

        if (hasActiveReservations)
        {
            throw new AccountHasReservationsException();
        }

        ArchivedAccountRules.EnsureNotLastActive(this, account);
        ReplacePrimaryIfNeeded(account, replacementPrimaryAccountId);

        account.Archive();
        Touch();
        Raise(new AccountArchived(Id, account.Id));
        return true;
    }

    /// <summary>Applies a signed delta to the account balance; the delta currency must equal the account currency.</summary>
    public void ApplyAccountDelta(AccountId accountId, Money delta)
    {
        var account = GetAccount(accountId);
        account.ApplyDelta(delta);
        Touch();
        Raise(new WalletBalanceChanged(Id, delta, account.Id));
    }

    /// <summary>
    /// Validates deletion is allowed. <paramref name="hasHistory"/> is computed by the
    /// Application layer (ADR-0001, IWalletHistorySource), since the aggregate cannot know
    /// about other modules' Operation/BalanceSnapshot data; IsPrimary is own state, checked
    /// directly.
    /// </summary>
    public void EnsureCanBeDeleted(bool hasHistory)
    {
        if (IsPrimary)
        {
            throw new CannotDeletePrimaryWalletException();
        }

        if (hasHistory)
        {
            throw new WalletDeletionNotAllowedException();
        }
    }

    public void MarkAsDeleted() => Raise(new WalletDeleted(Id));

    /// <summary>
    /// ADR-0032 §1: the primary account is archived or deleted only together with the choice of its replacement
    /// (another active account of this wallet); a replacement given for a non-primary account is ignored.
    /// </summary>
    private void ReplacePrimaryIfNeeded(Account account, AccountId? replacementPrimaryAccountId)
    {
        if (account.Id != PrimaryAccountId)
        {
            return;
        }

        if (replacementPrimaryAccountId is not { } replacement)
        {
            throw new PrimaryAccountReplacementRequiredException();
        }

        if (replacement == account.Id)
        {
            throw new PrimaryAccountReplacementRequiredException();
        }

        ChangePrimaryAccount(replacement);
    }

    private Account AddAccountCore(AccountId accountId, Money initialBalance, DateOnly accountingStartDate, bool isAutomatic)
    {
        if (FindAccountByCurrency(initialBalance.CurrencyId) is not null)
        {
            throw new AccountCurrencyExistsException();
        }

        var account = Account.Create(accountId, Id, initialBalance, accountingStartDate, DateTimeOffset.UtcNow);
        _accounts.Add(account);
        Raise(new AccountAdded(Id, account.Id, account.CurrencyId, account.InitialBalance, accountingStartDate, isAutomatic));
        return account;
    }
}

/// <summary>
/// Rules of an archived account (docs/PROGRESS.md, К10 — owner's answer: variant Б), kept in one place:
/// <list type="bullet">
/// <item>an operation or transfer in the currency of an archived account goes to that account and returns it
/// from the archive automatically (<see cref="ForNewOperation"/>, called by <see cref="Wallet.EnsureAccount"/>);
/// changes of existing operations (delete, restore, edit) applied by account id do not unarchive;</item>
/// <item>the last not archived account of a wallet cannot be archived or deleted (<see cref="EnsureNotLastActive"/>);</item>
/// <item>there is no explicit unarchive endpoint.</item>
/// </list>
/// Archived accounts are not used for spill-over (§2) — that rule lives in Operations (ExpenseSplitPolicy).
/// </summary>
public static class ArchivedAccountRules
{
    /// <summary>К10-Б: the archived account of the requested currency is returned from the archive.</summary>
    public static void ForNewOperation(Account archivedAccount) => archivedAccount.Unarchive();

    public static void EnsureNotLastActive(Wallet wallet, Account account)
    {
        if (!account.IsArchived && wallet.Accounts.Count(a => !a.IsArchived) == 1)
        {
            throw AccountIsLastException.ForLastActive();
        }
    }
}
