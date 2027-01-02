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

/// <summary>ADR-0032 §2: the account of an addressed reserve position must belong to the position's wallet.</summary>
public sealed class FundAccountNotInWalletException() : FundValidationException("Счёт не принадлежит кошельку резерва.");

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

/// <summary>
/// ADR-0032 §3: a reserve increase needs a rate the coverage of the wallet cannot do without — the availability is not proven.
/// </summary>
public sealed class FundReserveRateMissingException(IReadOnlyList<(Guid FromCurrencyId, Guid ToCurrencyId, decimal Amount)> pairs)
    : FundConflictException(
        "Нет текущего курса для проверки покрытия резервов кошелька, увеличение резерва невозможно: "
        + string.Join("; ", pairs.Select(p => $"{p.FromCurrencyId}→{p.ToCurrencyId} ({p.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture)})"))
        + ".")
{
    public IReadOnlyList<(Guid FromCurrencyId, Guid ToCurrencyId, decimal Amount)> Pairs { get; } = pairs;
}

public sealed class FundReleaseExceedsAllocationException(decimal allocated)
    : FundConflictException(
        $"Нельзя снять больше, чем зарезервировано в фонде по этому счёту: зарезервировано {allocated.ToString(System.Globalization.CultureInfo.InvariantCulture)}.")
{
    public decimal Allocated { get; } = allocated;
}

/// <summary>A payment release line names a position that is not of this fund (ADR-0032 §4, #159).</summary>
public sealed class FundReleasePositionNotFoundException(Guid allocationId)
    : FundConflictException($"Позиция резерва {allocationId} не принадлежит фонду.")
{
    public Guid AllocationId { get; } = allocationId;
}

/// <summary>
/// ADR-0032 §4 (#159): the release of a linked payment needs a rate (the payment rate, the manual rate of the spending or the
/// rate on the operation date) that is not known — nothing is written (no partial write): the operation, its release lines and
/// the journal roll back together. The pairs (currency codes) and the amounts of the paying parts are named.
/// </summary>
public sealed class FundReleaseRateMissingException(IReadOnlyList<(string From, string To, decimal Amount)> pairs)
    : FundConflictException(
        "Нет курса для освобождения резерва связанным платежом, операция не записана: "
        + string.Join("; ", pairs.Select(p => $"{p.From}→{p.To} ({p.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture)} {p.From})"))
        + ".")
{
    public IReadOnlyList<(string From, string To, decimal Amount)> Pairs { get; } = pairs;
}

/// <summary>
/// ADR-0032 §4 (#159, clarification 1 of #174): the cancellation of a linked payment must restore every line of it, but part of
/// the lines are on a position of an archived account or wallet (no reserve can come back there). Restoring only the rest would
/// silently skip part of the operation — the whole change is refused instead (nothing is written).
/// </summary>
public sealed class FundPaymentRestoreBlockedException(IReadOnlyList<Guid> allocationIds)
    : FundConflictException(
        "Нельзя отменить освобождение резерва этой операцией: часть позиций на архивном счёте или в архивном кошельке ("
        + string.Join(", ", allocationIds) + "). Верните счёт или кошелёк из архива.")
{
    public IReadOnlyList<Guid> AllocationIds { get; } = allocationIds;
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

// ---- Planning (ADR-0020 §4) ----

public sealed class FundPriorityOutOfRangeException(int min, int max)
    : FundValidationException($"Приоритет фонда — целое число от {min} до {max}.");

/// <summary>#125: a fund type that is not allowed (unknown, a creditor of a goal, a loan-linked debt, back to unclassified).</summary>
public sealed class FundKindInvalidException(string message) : FundValidationException(message);

/// <summary>#125: new Fund → Loan links are not created any more (the legacy link of an existing fund is kept as is).</summary>
public sealed class FundLoanLinkNotAllowedException()
    : FundValidationException("Новая связь фонда с кредитом не создаётся: банковский кредит ведётся отдельно (#125).");
