namespace LupexWallet.Funds.Domain;

public abstract class FundDomainException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>Validation errors (HTTP 400).</summary>
public abstract class FundValidationException(string message) : FundDomainException(message);

/// <summary>Conflicts with the current state (HTTP 409).</summary>
public abstract class FundConflictException(string message, Exception? innerException = null)
    : FundDomainException(message, innerException);

public sealed class FundNotFoundException() : FundDomainException("Фонд не найден.");

public sealed class FundNameRequiredException() : FundValidationException("Название фонда обязательно.");

public sealed class FundNameTooLongException(int maxLength)
    : FundValidationException($"Название фонда не длиннее {maxLength} символов.");

public sealed class FundTargetAmountMustBePositiveException()
    : FundValidationException("Целевая сумма фонда должна быть больше нуля.");

public sealed class FundCreditorNameTooLongException(int maxLength)
    : FundValidationException($"Кредитор фонда — не длиннее {maxLength} символов.");

public sealed class FundLinkedLoanNotFoundException() : FundValidationException("Связанный кредит не найден.");

public sealed class FundLinkCurrencyMismatchException()
    : FundValidationException("Валюта связанного кредита должна совпадать с валютой фонда.");

public sealed class FundLinkedObligationCancelledException()
    : FundConflictException("Нельзя связать фонд с отменённым кредитом.");

public sealed class FundCurrencyNotFoundException()
    : FundValidationException("Валюта не найдена среди активных.");

public sealed class FundAmountMustBePositiveException()
    : FundValidationException("Сумма должна быть больше нуля.");

public sealed class FundWalletNotFoundException() : FundValidationException("Кошелек не найден.");

public sealed class FundAccountNotFoundException() : FundValidationException("Счёт не найден.");

/// <summary>
/// ADR-0012 М8: a spending in another currency without a known current rate to the fund currency and without a
/// manual rate (HTTP 400, type rate-required).
/// </summary>
public sealed class FundRateRequiredException()
    : FundValidationException("Нет курса валюты расхода к валюте фонда — укажите курс вручную (manualRate).");

public sealed class FundManualRateMustBePositiveException()
    : FundValidationException("Курс вручную должен быть больше нуля.");

public sealed class FundAccountArchivedException()
    : FundConflictException("Нельзя резервировать деньги архивного счёта.");

public sealed class FundWalletArchivedException()
    : FundConflictException("Нельзя резервировать деньги архивного кошелька.");

public sealed class FundInsufficientFreeFundsException(decimal free)
    : FundConflictException(
        $"Недостаточно свободных средств счёта: доступно {free.ToString(System.Globalization.CultureInfo.InvariantCulture)}.")
{
    public decimal Free { get; } = free;
}

public sealed class FundReleaseExceedsAllocationException(decimal allocated)
    : FundConflictException(
        $"Нельзя снять больше, чем зарезервировано в фонде по этому счёту: зарезервировано {allocated.ToString(System.Globalization.CultureInfo.InvariantCulture)}.")
{
    public decimal Allocated { get; } = allocated;
}

public sealed class FundClosedException() : FundConflictException("Фонд закрыт — изменить его нельзя.");

public sealed class FundCurrencyChangeNotAllowedException()
    : FundConflictException("Нельзя изменить валюту фонда — по нему уже были резервы или расходы.");

public sealed class FundDeletionNotAllowedException()
    : FundConflictException("Нельзя удалить фонд — по нему уже были резервы или расходы. Закройте фонд.");

public sealed class FundSpendingOperationTypeNotFoundException() : FundValidationException("Тип операции не найден.");

public sealed class FundSpendingOperationTypeInactiveException()
    : FundValidationException("Тип операции деактивирован — нельзя использовать его для расхода.");

public sealed class FundSpendingOperationTypeNotExpenseException()
    : FundValidationException("Расход в счёт фонда фиксируется расходом — выберите тип операции с поведением «Расход».");

public sealed class FundSpendingDateOutOfRangeException(DateOnly date, DateOnly accountingStartDate, DateOnly today)
    : FundValidationException(
        $"Дата расхода ({date:yyyy-MM-dd}) должна быть не раньше даты начала учета счёта " +
        $"({accountingStartDate:yyyy-MM-dd}) и не позже сегодняшнего дня ({today:yyyy-MM-dd}).");

public sealed class FundSpendingExceedsRemainingException(decimal remaining)
    : FundConflictException(
        $"Сумма расхода больше остатка до цели ({remaining.ToString(System.Globalization.CultureInfo.InvariantCulture)}).");

public sealed class FundNothingToSpendException() : FundConflictException("Цель фонда достигнута — остаток до цели равен нулю.");

public sealed class FundModifiedConcurrentlyException(Exception innerException)
    : FundConflictException("Фонд изменен параллельно — повторите запрос.", innerException);

// ---- Reserve plans (ADR-0017 §14) ----

public sealed class FundReservePlanNotFoundException() : FundDomainException("План резервирования не найден.");

public sealed class FundReservePlanFrequencyInvalidException()
    : FundValidationException("Недопустимая периодичность плана резервирования: ожидается Once или Monthly.");

public sealed class FundReservePlanEndDateNotAllowedException()
    : FundValidationException("Дата окончания задаётся только для ежемесячного плана резервирования.");

public sealed class FundReservePlanEndDateBeforeStartException()
    : FundValidationException("Дата окончания плана резервирования не может быть раньше даты начала.");

// ---- Strategies and contribution executions (ADR-0020 §4, R3) ----

public sealed class FundStrategyInvalidException()
    : FundValidationException("Недопустимая стратегия фонда: ожидается Manual, Fixed, Deadline или Surplus.");

public sealed class FundPriorityOutOfRangeException(int min, int max)
    : FundValidationException($"Приоритет фонда — целое число от {min} до {max}.");

public sealed class FundDeadlineRequiresTargetDateException()
    : FundValidationException("Для стратегии «К сроку» укажите срок фонда.");

public sealed class FundContributionAccountRequiredException()
    : FundValidationException("Для автоматической стратегии укажите кошелёк и валюту счёта взносов.");

public sealed class FundContributionDayInvalidException()
    : FundValidationException("День взноса — число от 1 до 31.");

public sealed class FundContributionAmountRequiredException()
    : FundValidationException("Для фиксированной стратегии укажите сумму взноса больше нуля.");

public sealed class FundContributionAccountNotFoundException()
    : FundValidationException("В выбранном кошельке нет счёта в этой валюте.");

public sealed class FundContributionNotFoundException() : FundDomainException("Взнос не найден.");

public sealed class FundContributionNotExecutableException(string reason) : FundConflictException(reason);

public sealed class FundContributionAmountInvalidException()
    : FundValidationException("Исполненная сумма взноса не может быть отрицательной.");

public sealed class FundContributionExceedsPlannedException(decimal planned)
    : FundValidationException(
        $"Исполненная сумма больше суммы взноса ({planned.ToString(System.Globalization.CultureInfo.InvariantCulture)}).");

public sealed class FundContributionExceedsReserveException(decimal available)
    : FundConflictException(
        $"Сверка не может привязать больше несверенного начального резерва счёта: {available.ToString(System.Globalization.CultureInfo.InvariantCulture)}.");

public sealed class FundContributionBelowReconciledException(decimal reconciled)
    : FundConflictException(
        $"Исполнение не может снять сверенную часть взноса ({reconciled.ToString(System.Globalization.CultureInfo.InvariantCulture)}) — исправьте сверку.");

/// <summary>
/// Release blocker #97 (ADR-0023 §6, default variant): a change that would replace the schedule revision of a reserve plan
/// (or suspend the manual plans) while the cutoff occurrence of a legacy plan is not settled.
/// </summary>
public sealed class FundReconciliationPendingException(DateOnly date, bool started)
    : FundConflictException(started
        ? $"Сначала исполните или отмените остаток взноса от {date:dd.MM.yyyy}."
        : $"Сначала сверьте взнос от {date:dd.MM.yyyy}.")
{
    public DateOnly Date { get; } = date;
}

public sealed class FundContributionRemainderCancelledException()
    : FundConflictException("Остаток взноса отменён — сначала верните его.");

public sealed class FundContributionNotReconcilableException()
    : FundConflictException("Сверка возможна только для взноса на дату перехода, требующего сверки.");

public sealed class FundContributionNothingToCancelException() : FundConflictException("У взноса нет остатка для отмены.");

public sealed class FundContributionNothingToRestoreException() : FundConflictException("Остаток взноса не отменён.");
