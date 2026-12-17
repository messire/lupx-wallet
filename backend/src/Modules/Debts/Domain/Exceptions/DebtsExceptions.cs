namespace LupexWallet.Debts.Domain;

/// <summary>Base of all Debts domain errors; the message goes to Problem.detail as is.</summary>
public abstract class DebtsDomainException(string message) : Exception(message);

/// <summary>Invalid input or reference (HTTP 400).</summary>
public abstract class DebtsValidationException(string message) : DebtsDomainException(message);

/// <summary>Violates the current state of an aggregate (HTTP 409).</summary>
public abstract class DebtsConflictException(string message) : DebtsDomainException(message);

// ---- 400 ----

public sealed class DebtsNameRequiredException() : DebtsValidationException("Название обязательно.");

public sealed class DebtsAmountMustBePositiveException() : DebtsValidationException("Сумма должна быть больше нуля.");

public sealed class CreditorReferenceNotFoundException() : DebtsValidationException("Кредитор не найден.");

public sealed class CreditorReferenceInactiveException()
    : DebtsValidationException("Кредитор деактивирован — нельзя ссылаться на него в новом или изменяемом кредите.");

public sealed class DebtsCurrencyReferenceNotFoundException() : DebtsValidationException("Валюта не найдена среди активных.");

public sealed class PaymentWalletNotFoundException() : DebtsValidationException("Кошелек не найден.");

public sealed class PaymentOperationTypeNotFoundException() : DebtsValidationException("Тип операции не найден.");

public sealed class PaymentOperationTypeInactiveException()
    : DebtsValidationException("Тип операции деактивирован — нельзя использовать его для платежа.");

public sealed class PaymentOperationTypeNotExpenseException()
    : DebtsValidationException("Платёж по кредиту фиксируется расходом — выберите тип операции с поведением «Расход».");

public sealed class PaymentDateOutOfRangeException(DateOnly date, DateOnly accountingStartDate, DateOnly today)
    : DebtsValidationException(
        $"Дата платежа ({date:yyyy-MM-dd}) должна быть не раньше даты начала учета счёта " +
        $"({accountingStartDate:yyyy-MM-dd}) и не позже сегодняшнего дня ({today:yyyy-MM-dd}).");

public sealed class LoanDefaultWalletNotFoundException() : DebtsValidationException("Кошелёк платежей по умолчанию не найден.");

public sealed class LoanDefaultWalletArchivedException()
    : DebtsValidationException("Кошелёк платежей по умолчанию в архиве — выберите другой кошелёк.");

public sealed class LoanExpenseTypeNotFoundException() : DebtsValidationException("Тип расхода кредита не найден.");

public sealed class LoanExpenseTypeInactiveException()
    : DebtsValidationException("Тип расхода кредита деактивирован — выберите активный тип.");

public sealed class LoanExpenseTypeNotExpenseException()
    : DebtsValidationException("Тип расхода кредита должен иметь поведение «Расход».");

public sealed class LoanScheduleItemAmountMustBePositiveException()
    : DebtsValidationException("Сумма каждого платежа графика должна быть больше нуля.");

public sealed class LoanScheduleGenerationCountOutOfRangeException(int max)
    : DebtsValidationException($"Число платежей графика должно быть от 1 до {max}.");

public sealed class LoanScheduleTermsAmbiguousException()
    : DebtsValidationException("Укажите ровно одно: количество платежей или дату последнего платежа.");

public sealed class LoanLastPaymentBeforeFirstException()
    : DebtsValidationException("Дата последнего платежа не может быть раньше даты первого платежа.");

public sealed class LoanTwoDatesInOneMonthException()
    : DebtsValidationException("Первый и последний платежи в одном месяце — это один платёж: даты должны совпадать.");

public sealed class LoanScheduleTotalOverflowException()
    : DebtsValidationException("Сумма к выплате (сумма платежей графика) слишком велика.");

public sealed class LoanScheduleAmountPrecisionException()
    : DebtsValidationException("Слишком много знаков в сумме платежа: сумму к выплате нельзя рассчитать точно. Уменьшите число знаков после запятой.");

public sealed class LoanScheduleDateOutOfRangeException()
    : DebtsValidationException("Дата платежа графика вне допустимого диапазона.");

public sealed class LoanScheduleEmptyException() : DebtsValidationException("График не может быть пустым.");

public sealed class LoanScheduleUnknownPositionException()
    : DebtsValidationException("Строка графика указана неверно: позиция не найдена или повторяется.");

public sealed class LoanScheduleGenerateFromTotalRemovedException()
    : DebtsValidationException(
        "Генерация графика из общей суммы больше не поддерживается: укажите сумму ежемесячного платежа и срок.");

public sealed class LoanAmountToRepayNotEditableException()
    : DebtsValidationException("Сумма к выплате вычисляется из графика и не задаётся отдельно.");

// ---- 404 (unknown schedule item; mapped like an unknown id) ----

public sealed class LoanSchedulePositionNotFoundException(int position)
    : KeyNotFoundException($"Платёж графика с позицией {position} не найден.");

// ---- 409 ----

public sealed class CreditorInUseException()
    : DebtsConflictException("Кредитор используется в кредитах (или в долгах до их переноса в фонды) — его можно только деактивировать.");

public sealed class LoanNotActiveException()
    : DebtsConflictException("Кредит отменён — изменять его и вносить платежи нельзя.");

public sealed class LoanAlreadyCancelledException() : DebtsConflictException("Кредит уже отменён.");

public sealed class LoanHasPaymentsException()
    : DebtsConflictException("По кредиту есть платежи — его нельзя удалить, можно только отменить.");

/// <summary>The payment amount is not in the loan currency (the payment expense is always recorded in it, К9).</summary>
public sealed class PaymentCurrencyMismatchException()
    : DebtsConflictException("Платёж по кредиту фиксируется в валюте кредита.");

public sealed class PaymentExceedsRemainingException(decimal remaining)
    : DebtsConflictException($"Сумма платежа больше остатка ({remaining.ToString(System.Globalization.CultureInfo.InvariantCulture)}).");

public sealed class NothingToRepayException() : DebtsConflictException("Остаток равен нулю — погашать нечего.");

public sealed class LoanRepaidException() : DebtsConflictException("Кредит погашен — изменять его график нельзя.");

public sealed class LoanScheduleItemNotOpenException()
    : DebtsConflictException("Платёж уже оплачен — его сумму изменить нельзя.");

/// <summary>ADR-0026 §10: an executed item (settled at creation without payments) is not edited.</summary>
public sealed class LoanScheduleItemExecutedException()
    : DebtsConflictException("Платёж исполнен — его сумму изменить нельзя.");

public sealed class LoanScheduleAmountBelowPaidException(decimal paid)
    : DebtsConflictException(
        $"Новая сумма платежа меньше уже оплаченной части ({paid.ToString(System.Globalization.CultureInfo.InvariantCulture)}) — изменение не применено.");

public sealed class LoanSchedulePaidItemProtectedException()
    : DebtsConflictException("Оплаченные и исполненные платежи графика нельзя удалять, переносить, перенумеровывать или опережать новыми строками.");

public sealed class LoanScheduleOverpaymentException(decimal paid)
    : DebtsConflictException(
        $"Сумма графика меньше уже учтённых платежей ({paid.ToString(System.Globalization.CultureInfo.InvariantCulture)}) — измените параметры.");

public sealed class LoanScheduleNotEmptyException()
    : DebtsConflictException("График уже заполнен — меняйте суммы или строки графика.");

/// <summary>A legacy loan is written only with an explicit acceptance of the new invariant (ADR-0026 §7).</summary>
public sealed class LoanLegacyReconciliationRequiredException()
    : DebtsConflictException("Сумма к выплате кредита не совпадает с графиком — подтвердите согласование: итог станет равен сумме графика.");

/// <summary>The confirmed state (schedule, total, status, payment facts) changed since the preview (ADR-0026 §6).</summary>
public sealed class LoanScheduleRevisionMismatchException()
    : DebtsConflictException("График или платежи кредита изменились — обновите данные и подтвердите изменение снова.");
