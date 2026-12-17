namespace LupexWallet.Planning.Domain;

/// <summary>Base of Planning errors; the message goes to Problem.detail as is. Plain subclasses map to 400.</summary>
public abstract class PlanningDomainException(string message) : Exception(message);

/// <summary>Breaks a lifecycle or state invariant; maps to 409.</summary>
public abstract class PlanningConflictException(string message) : PlanningDomainException(message);

/// <summary>Maps to 404.</summary>
public abstract class PlanningNotFoundException(string message) : PlanningDomainException(message);

// ---- 404 ----

public sealed class PlannedTransactionNotFoundException() : PlanningNotFoundException("Плановая операция не найдена.");

public sealed class PlannedOccurrenceNotFoundException(DateOnly occurrenceDate)
    : PlanningNotFoundException($"У плановой операции нет наступления на дату {occurrenceDate:yyyy-MM-dd}.");

// ---- 400 ----

public sealed class RecurrenceRuleInvalidException(string message) : PlanningDomainException(message);

public sealed class PlannedAmountMustBePositiveException()
    : PlanningDomainException("Сумма плановой операции должна быть положительной — направление определяется типом операции.");

public sealed class PlannedDescriptionTooLongException(int maxLength)
    : PlanningDomainException($"Описание плановой операции — не длиннее {maxLength} символов.");

public sealed class RecurrenceUntilBeforeStartException()
    : PlanningDomainException("Дата окончания повторения не может быть раньше даты первого наступления.");

/// <summary>A Monthly rule with a day of month needs a first occurrence date on that day (ADR-0010 §6).</summary>
public sealed class StartDateNotOnDayOfMonthException()
    : PlanningDomainException("Дата первого наступления должна приходиться на выбранное число месяца.");

public sealed class PlannedOperationTypeNotFoundException() : PlanningDomainException("Тип операции не найден.");

public sealed class PlannedOperationTypeInactiveException()
    : PlanningDomainException("Тип операции деактивирован — выберите активный тип.");

public sealed class PlannedOperationTypeBehaviorNotSupportedException()
    : PlanningDomainException("Плановой может быть только операция дохода или расхода.");

public sealed class PlannedCurrencyNotFoundException() : PlanningDomainException("Валюта не найдена среди активных.");

public sealed class PlannedWalletNotFoundException() : PlanningDomainException("Кошелёк не найден.");

public sealed class PlannedExecutionWalletRequiredException()
    : PlanningDomainException("Укажите кошелёк, из которого исполняется плановая операция.");

public sealed class PlannedExecutionDateOutOfRangeException(DateOnly date, DateOnly accountingStartDate, DateOnly today)
    : PlanningDomainException(
        $"Дата операции ({date:yyyy-MM-dd}) должна быть не раньше даты начала учёта счёта ({accountingStartDate:yyyy-MM-dd}) " +
        $"и не позже сегодняшнего дня ({today:yyyy-MM-dd}).");

public sealed class PlannedOccurrenceRangeInvalidException(string message) : PlanningDomainException(message);

public sealed class PlannedLoanNotFoundException() : PlanningDomainException("Кредит не найден.");

public sealed class PlannedFundNotFoundException() : PlanningDomainException("Фонд не найден.");

public sealed class PlannedLinkRequiresExpenseException()
    : PlanningDomainException("Связать с кредитом или фондом можно только плановый расход.");

public sealed class PlannedLoanLinkCurrencyMismatchException()
    : PlanningDomainException("Подтвердить связь можно только для плана в валюте кредита.");

public sealed class PlannedFundLinkedToLoanException()
    : PlanningDomainException("Фонд связан с кредитом — его платежи идут по графику кредита, свяжите план с кредитом.");

/// <summary>A request field is missing or has an unknown value (e.g. an enum name).</summary>
public sealed class PlanningRequestInvalidException(string message) : PlanningDomainException(message);

// ---- 409 ----

public sealed class PlannedTransactionFinishedException()
    : PlanningConflictException("Плановая операция завершена — изменять её и её наступления нельзя.");

public sealed class PlannedScheduleChangeConflictException()
    : PlanningConflictException(
        "Нельзя изменить расписание: по наступлению, которого не будет в новом расписании, уже есть исполнение. " +
        "Завершите плановую операцию и создайте новую.");

public sealed class PlannedCurrencyChangeNotAllowedException()
    : PlanningConflictException("Нельзя изменить валюту — у плановой операции уже есть исполнения.");

public sealed class PlannedDirectionChangeNotAllowedException()
    : PlanningConflictException("Нельзя сменить доход на расход или наоборот — у плановой операции уже есть исполнения.");

public sealed class PlannedTransactionHasExecutionsException()
    : PlanningConflictException("У плановой операции есть исполнения — её можно только завершить.");

public sealed class PlannedOccurrenceAlreadyExecutedException()
    : PlanningConflictException("Наступление уже исполнено полностью.");

public sealed class PlannedOccurrenceSkippedException()
    : PlanningConflictException("Наступление пропущено — сначала отмените пропуск.");

public sealed class PlannedOccurrenceNotSkippedException()
    : PlanningConflictException("Наступление не пропущено — отменять нечего.");

/// <summary>The plan's default wallet changed while the execution waited for its lock (review v0.4.0, R7).</summary>
/// <summary>ADR-0020 §2 (R1b): a plan confirmed as the loan schedule is executed only by the loan payment form.</summary>
public sealed class PlannedLinkedToLoanExecutionException()
    : PlanningConflictException("План подтверждён как платёж по кредиту — внесите платёж в форме кредита.");

/// <summary>ADR-0020 §2 (R1b): Confirmed is refused while separate executions exist; the history is not changed.</summary>
public sealed class PlannedLoanLinkIncompatibleExecutionsException(int count)
    : PlanningConflictException(
        $"У плана есть исполнения, не являющиеся платежами по кредиту ({count}). " +
        "Оставьте связь «Возможный дубль» или «Независимо», либо завершите план и создайте новый — история исполнений не меняется.");

public sealed class PlannedLoanCancelledException() : PlanningConflictException("Кредит отменён — связать с ним план нельзя.");

public sealed class PlannedFundClosedException() : PlanningConflictException("Фонд закрыт — связать с ним план нельзя.");

/// <summary>A plan is either a loan payment (Pending/Confirmed) or a fund payment, not both.</summary>
public sealed class PlannedLinkConflictException(string message) : PlanningConflictException(message);

public sealed class PlannedTransactionModifiedConcurrentlyException()
    : PlanningConflictException("Плановая операция изменена параллельно — обновите данные и повторите.");

// ---- SpendingPlan (ADR-0019) ----

public sealed class SpendingPlanNotFoundException() : PlanningNotFoundException("План расходов не найден.");

public sealed class SpendingPlanNameRequiredException() : PlanningDomainException("Укажите название плана расходов.");

public sealed class SpendingPlanNameTooLongException(int maxLength)
    : PlanningDomainException($"Название плана расходов — не длиннее {maxLength} символов.");

public sealed class SpendingPlanAmountMustBePositiveException()
    : PlanningDomainException("Сумма плана расходов должна быть больше нуля.");

public sealed class SpendingPlanDatesTogetherException()
    : PlanningDomainException("Даты начала и окончания задаются вместе.");

public sealed class SpendingPlanStartAfterEndException()
    : PlanningDomainException("Дата начала не может быть позже даты окончания.");

public sealed class SpendingPlanPeriodTooLongException(int maxDays)
    : PlanningDomainException($"Период плана расходов не может быть длиннее {maxDays} дней.");

public sealed class SpendingPlanOperationTypeNotFoundException(Guid id)
    : PlanningDomainException($"Тип операции не найден: {id}.");

public sealed class SpendingPlanOperationTypeNotExpenseException(Guid id)
    : PlanningDomainException($"В плане расходов можно выбрать только расходные типы операций: {id}.");

public sealed class SpendingPlanOperationTypeArchivedException(Guid id)
    : PlanningDomainException($"Тип операции в архиве — выберите активный тип: {id}.");

public sealed class SpendingPlanWalletNotFoundException(Guid id)
    : PlanningDomainException($"Кошелёк не найден: {id}.");

public sealed class SpendingPlanTooManyIdsException(string field, int max)
    : PlanningDomainException($"Поле {field} — не больше {max} элементов.");

/// <summary>A base parameter changed without confirmRecalculation = true (ADR-0019 §8).</summary>
public sealed class SpendingPlanRecalculationNotConfirmedException()
    : PlanningConflictException(
        "Показатели плана будут пересчитаны по новым параметрам — подтвердите изменение (confirmRecalculation = true).");

public sealed class SpendingPlanFinishedException()
    : PlanningConflictException("План расходов завершён досрочно — можно изменить только название.");

public sealed class SpendingPlanNotActiveException()
    : PlanningConflictException("Завершить досрочно можно только активный план расходов.");

// ---- FinancialPlan (ADR-0020 §5, R4) ----

public sealed class FinancialPlanNotFoundException() : PlanningNotFoundException("Финансовый план не найден.");

public sealed class FinancialPlanRevisionNotFoundException() : PlanningNotFoundException("Ревизия плана не найдена.");

/// <summary>400: the period is not 1–12 full calendar months, longer than 366 days or beyond the horizon.</summary>
public sealed class FinancialPlanPeriodInvalidException(string message) : PlanningDomainException(message);

/// <summary>400: an entry of the template or of a month is invalid.</summary>
public sealed class FinancialPlanEntryInvalidException(string message) : PlanningDomainException(message);

/// <summary>400: two assignments of one month overlap by operation type (ADR-0020 §5).</summary>
public sealed class FinancialPlanAssignmentsOverlapException(string message) : PlanningDomainException(message);

/// <summary>409: the command was based on another version of the plan.</summary>
public sealed class FinancialPlanVersionConflictException(int currentVersion)
    : PlanningConflictException($"План изменён другим запросом (текущая версия {currentVersion}) — обновите данные и повторите.")
{
    public int CurrentVersion { get; } = currentVersion;
}

/// <summary>409: the plan was changed concurrently (database token).</summary>
public sealed class FinancialPlanModifiedConcurrentlyException(Exception inner)
    : PlanningConflictException("План изменён одновременно другим запросом — обновите данные и повторите.")
{
    public Exception Inner { get; } = inner;
}

/// <summary>A non-archived plan of the same scope occupying months of the requested period (ADR-0024 §2, #114).</summary>
public sealed record FinancialPlanPeriodConflict(Guid PlanId, string Name, DateOnly From, DateOnly To, IReadOnlyList<DateOnly> Months);

/// <summary>
/// 409 financial-plan-period-overlap (ADR-0024 §2, owner's decision 2026-12-16): one non-archived plan per calendar month and
/// scope — the conflicting plans and the months of the overlap are named (never empty: a guard conflict resolved meanwhile is
/// <see cref="FinancialPlanModifiedConcurrentlyException"/>).
/// </summary>
public sealed class FinancialPlanPeriodOverlapException(IReadOnlyList<FinancialPlanPeriodConflict> conflicts)
    : PlanningConflictException(Describe(conflicts))
{
    public IReadOnlyList<FinancialPlanPeriodConflict> Conflicts { get; } = conflicts;

    private static string Describe(IReadOnlyList<FinancialPlanPeriodConflict> conflicts) =>
        "Пересекается с " + string.Join(", ", conflicts.Select(c =>
            $"планом «{c.Name}» ({string.Join(", ", c.Months.Select(m => m.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture)))})"))
        + ". Измените период или переведите ненужный план в архив.";
}

/// <summary>409 financial-plan-parameters-locked (ADR-0024 §2, #114): the plan is filled or its first month is closed.</summary>
public sealed class FinancialPlanParametersLockedException(string message) : PlanningConflictException(message);

/// <summary>
/// 410 financial-plan-workflow-removed (ADR-0024 §2, #114): activation and approval were removed; for one release the old paths
/// answer this without changing anything.
/// </summary>
public sealed class FinancialPlanWorkflowRemovedException()
    : PlanningDomainException("Активация и утверждение планов отменены — план действует сразу после создания.");

/// <summary>409: a lifecycle transition is not allowed in the current status.</summary>
public sealed class FinancialPlanStatusConflictException(string message) : PlanningConflictException(message);

/// <summary>409: a closed month (its last day before today) keeps its assignments.</summary>
public sealed class FinancialPlanMonthClosedException()
    : PlanningConflictException("Закрытый месяц плана не изменяется.");

/// <summary>
/// 409 (#126/#127): another open plan (of the other scope) already has a debt repayment item — or a saving for the same goal — in a
/// month this plan would cover: the same debts must not be queued twice (never summed silently).
/// </summary>
public sealed class FinancialPlanFundBudgetConflictException(string message) : PlanningConflictException(message);
