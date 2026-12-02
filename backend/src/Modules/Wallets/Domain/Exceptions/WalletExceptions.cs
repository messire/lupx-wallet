namespace LupexWallet.Wallets.Domain;

public abstract class WalletDomainException(string message) : Exception(message);

public sealed class WalletNameRequiredException() : WalletDomainException("Название кошелька обязательно.");

public sealed class WalletCurrencyMismatchException()
    : WalletDomainException("В кошельке нет счёта в валюте суммы.");

public sealed class CannotArchivePrimaryWalletException()
    : WalletDomainException("Нельзя архивировать основной кошелек — сначала назначьте другой основным.");

public sealed class CannotSetArchivedWalletAsPrimaryException()
    : WalletDomainException("Нельзя назначить архивный кошелек основным.");

public sealed class CannotDeletePrimaryWalletException()
    : WalletDomainException("Нельзя удалить основной кошелек — сначала назначьте другой основным.");

public sealed class WalletCurrencyChangeNotAllowedException()
    : WalletDomainException("Нельзя изменить валюту кошелька — по нему уже есть операции (включая удалённые).");

public sealed class WalletDeletionNotAllowedException()
    : WalletDomainException("Нельзя удалить кошелек — у кошелька есть операции (включая удалённые). Используйте архивирование.");

public sealed class WalletNotFoundException() : WalletDomainException("Кошелек не найден.");

/// <summary>Reference validation on wallet create/update, mirroring
/// Operations.Domain.WalletReferenceNotFoundException/OperationTypeReferenceNotFoundException.</summary>
public sealed class WalletTypeReferenceNotFoundException() : WalletDomainException("Тип кошелька не найден.");

public sealed class WalletTypeReferenceInactiveException()
    : WalletDomainException("Тип кошелька деактивирован — нельзя ссылаться на него в новом/изменяемом кошельке.");

/// <summary>ADR-0010 §4: the wallet holds a reserve of an active fund (archive, delete, currency change).</summary>
public sealed class WalletHasActiveReservationsException()
    : WalletDomainException("В кошельке есть деньги, зарезервированные в фондах. Сначала снимите резерв.");

/// <summary>The currency is neither active nor (for creation by code) available.</summary>
public sealed class CurrencyReferenceNotFoundException() : WalletDomainException("Валюта не найдена или недоступна.");

// ---- Stage 2: accounts (ADR-0012 §1, М1, М16; ADR-0013 §1, §9; К8, К10) ----

public sealed class AccountNotFoundException() : WalletDomainException("Счёт не найден.");

public sealed class AccountCurrencyMismatchException()
    : WalletDomainException("Валюта суммы должна совпадать с валютой счёта.");

/// <summary>М1: one account per currency in a wallet; an archived account occupies its currency too.</summary>
public sealed class AccountCurrencyExistsException()
    : WalletDomainException("В кошельке уже есть счёт в этой валюте (в том числе архивный).");

/// <summary>М16, К8: an account with operations is archived, not deleted.</summary>
public sealed class AccountHasHistoryException()
    : WalletDomainException("Нельзя удалить счёт — по нему есть операции (включая удалённые). Используйте архивирование.");

/// <summary>The last account (delete) or the last not archived account (delete, archive — К10, proposal A).</summary>
public sealed class AccountIsLastException(string message) : WalletDomainException(message)
{
    public static AccountIsLastException ForDelete() =>
        new("Нельзя удалить последний счёт кошелька.");

    public static AccountIsLastException ForLastActive() =>
        new("Нельзя удалить или архивировать последний неархивный счёт кошелька.");
}

/// <summary>ADR-0010 §4 for an account: a reserve of an active fund blocks delete and archive.</summary>
public sealed class AccountHasReservationsException()
    : WalletDomainException("Деньги счёта зарезервированы в фондах. Сначала снимите резерв.");

/// <summary>Deprecated PUT /wallets/{id}/currency works for a single-account wallet only (ADR-0013 §10).</summary>
public sealed class WalletHasSeveralAccountsException()
    : WalletDomainException("В кошельке несколько счетов — валюту кошелька сменить нельзя. Добавьте счёт в нужной валюте.");
