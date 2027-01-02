namespace LupexWallet.Wallets.Domain;

public abstract class WalletDomainException(string message) : Exception(message);

public sealed class WalletNameRequiredException() : WalletDomainException("Название кошелька обязательно.");

public sealed class CannotArchivePrimaryWalletException()
    : WalletDomainException("Нельзя архивировать основной кошелек — сначала назначьте другой основным.");

public sealed class CannotSetArchivedWalletAsPrimaryException()
    : WalletDomainException("Нельзя назначить архивный кошелек основным.");

public sealed class CannotDeletePrimaryWalletException()
    : WalletDomainException("Нельзя удалить основной кошелек — сначала назначьте другой основным.");

public sealed class WalletDeletionNotAllowedException()
    : WalletDomainException("Нельзя удалить кошелек — у кошелька есть операции (включая удалённые). Используйте архивирование.");

public sealed class WalletNotFoundException() : WalletDomainException("Кошелек не найден.");

/// <summary>Reference validation on wallet create/update, mirroring
/// Operations.Domain.WalletReferenceNotFoundException/OperationTypeReferenceNotFoundException.</summary>
public sealed class WalletTypeReferenceNotFoundException() : WalletDomainException("Тип кошелька не найден.");

public sealed class WalletTypeReferenceInactiveException()
    : WalletDomainException("Тип кошелька деактивирован — нельзя ссылаться на него в новом/изменяемом кошельке.");

/// <summary>ADR-0010 §4: the wallet holds a reserve of an active fund (archive, delete).</summary>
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

/// <summary>The last account (delete) or the last not archived account (delete, archive; К10 «Б»).</summary>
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

/// <summary>ADR-0032 §1: the primary account must be an account of this wallet.</summary>
public sealed class PrimaryAccountNotInWalletException()
    : WalletDomainException("Основным можно выбрать только счёт этого кошелька.");

/// <summary>ADR-0032 §1: an archived account cannot be primary.</summary>
public sealed class PrimaryAccountArchivedException()
    : WalletDomainException("Архивный счёт нельзя сделать основным.");

/// <summary>ADR-0032 §1: the primary account is archived or deleted only with a replacement.</summary>
public sealed class PrimaryAccountReplacementRequiredException()
    : WalletDomainException("Это основной счёт кошелька. Сначала выберите другой активный счёт основным.");

/// <summary>Compatibility of the deprecated displayCurrencyId (ADR-0032 §1): the wallet has no active account in that currency.</summary>
public sealed class DisplayCurrencyWithoutAccountException()
    : WalletDomainException("В кошельке нет активного счёта в этой валюте. Валюта кошелька — валюта основного счёта.");
