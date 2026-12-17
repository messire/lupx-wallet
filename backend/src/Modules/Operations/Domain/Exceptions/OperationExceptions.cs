namespace LupexWallet.Operations.Domain;

public abstract class OperationsDomainException(string message, Exception? innerException = null) : Exception(message, innerException);

public sealed class AdjustmentModeRequiredException()
    : OperationsDomainException("Для операции с поведением Adjustment обязателен способ ввода корректировки.");

/// <summary>
/// Setting an absolute balance through an operation is no longer supported; the user states the
/// balance for a date instead (ADR-0003, §6). Answered with 400.
/// </summary>
public sealed class AbsoluteAdjustmentNotSupportedException()
    : OperationsDomainException("Новое значение баланса задаётся действием „Указать баланс на дату“.");

/// <summary>The adjustmentMode value is not a name of <see cref="AdjustmentMode"/>; answered with 400.</summary>
public sealed class AdjustmentModeUnknownException()
    : OperationsDomainException("Неизвестный способ ввода корректировки (adjustmentMode).");

public sealed class AdjustmentModeNotAllowedException()
    : OperationsDomainException("Способ ввода корректировки (adjustmentMode) допустим только для операций с поведением Adjustment.");

public sealed class OperationAmountMustBePositiveException()
    : OperationsDomainException("Сумма операции дохода/расхода должна быть положительной — направление определяется поведением типа операции.");

/// <summary>
/// The operation type has a behavior that is not Income, Expense or DeltaAdjustment (a deactivated legacy "Transfer"
/// type, ADR-0014 §2): a transfer is created through /transfers and has no type. Answered with 400.
/// </summary>
public sealed class DirectOperationCreationNotAllowedForBehaviorException(string behaviorCode)
    : OperationsDomainException($"Операцию с поведением '{behaviorCode}' нельзя создать через /operations — перевод создаётся через /transfers и не имеет типа операции.");

public sealed class OperationCurrencyImmutableException()
    : OperationsDomainException("Валюта операции неизменяема после создания (совпадает с валютой кошелька на момент создания).");

/// <summary>A transfer needs two different accounts (ADR-0012 §3); answered with 409.</summary>
public sealed class TransferSameAccountException()
    : OperationsDomainException("Счёт списания и счёт зачисления перевода должны различаться.");

public sealed class TransferTargetAmountMustBePositiveException()
    : OperationsDomainException("Сумма зачисления перевода должна быть больше нуля.");

/// <summary>
/// Within one currency the credited amount equals the transfer amount N (ADR-0012 §3, Q10; a fee of issue #120 is
/// charged on top of N, not out of it); answered with 400.
/// </summary>
public sealed class TransferTargetAmountMismatchException()
    : OperationsDomainException("Перевод в той же валюте: сумма зачисления должна совпадать с суммой перевода.");

/// <summary>
/// type transfer-fee-invalid (issue #120): the fee of a transfer is malformed (mode without value, unknown mode, not a
/// decimal), negative, a percent of 100 or more, or not representable exactly. Answered with 400; checked before
/// anything is written.
/// </summary>
public sealed class TransferFeeInvalidException(string message)
    : OperationsDomainException(message);

/// <summary>
/// type operation-description-invalid (issue #130): the description of an operation is longer than
/// <see cref="OperationDescription.MaxLength"/> characters, is not a string or has a lone surrogate. Answered with 400.
/// </summary>
public sealed class OperationDescriptionInvalidException(string message)
    : OperationsDomainException(message);

/// <summary>
/// type operation-description-invalid (issue #130): a description is given for a transaction that has none — a delta
/// adjustment, a transfer or a stated-balance correction (only an income and an expense carry one). Answered with 400.
/// </summary>
public sealed class OperationDescriptionNotAllowedException()
    : OperationsDomainException("Описание бывает только у дохода и расхода — у переводов, корректировок и системных записей его нет.");

/// <summary>
/// An amount of a transfer computed by the server (G = N + F, N × rate) does not fit a decimal exactly; answered with 400.
/// </summary>
public sealed class TransferAmountOutOfRangeException()
    : OperationsDomainException("Сумма перевода вне допустимого диапазона.");

/// <summary>
/// An amount of a transfer request (amount, targetAmount) is missing, not a decimal, or cannot be held by a decimal
/// without rounding (review #120 R2, ADR-0005); answered with 400 operation-validation-error.
/// </summary>
public sealed class TransferAmountInvalidException(string message)
    : OperationsDomainException(message);

// Stage 2 (ADR-0012, ADR-0013; docs/api/api-design.md, «Счета и мультивалютность»): errors with their own problem
// type (https://lupexwallet/errors/<code>), all answered with 400.

/// <summary>type account-required: the wallet has several accounts, so the request must name one.</summary>
public sealed class AccountRequiredException(string message)
    : OperationsDomainException(message);

/// <summary>type currency-required: the operation must name its currency (ADR-0014 §7, issue #46 Р3).</summary>
public sealed class CurrencyRequiredException()
    : OperationsDomainException("Укажите валюту операции.");

/// <summary>type invalid-parts: explicit spill parts break a rule of ADR-0012 §2 (ADR-0013 §5).</summary>
public sealed class InvalidSpillPartsException(string message)
    : OperationsDomainException(message);

/// <summary>
/// type rate-required: a conversion is needed but there is no rate for the pair — the spill of an expense over an
/// account without a rate to the operation currency (send the parts explicitly), or a transfer between currencies
/// without a rate (send targetAmount).
/// </summary>
public sealed class RateRequiredException(string message)
    : OperationsDomainException(message);

/// <summary>The account does not exist or does not belong to the given wallet.</summary>
public sealed class AccountReferenceNotFoundException(Guid accountId)
    : OperationsDomainException("Счёт не найден.")
{
    public Guid AccountId { get; } = accountId;
}

/// <summary>The currency of a new account is not an active currency (ADR-0004 §7).</summary>
public sealed class CurrencyReferenceNotFoundException(Guid currencyId)
    : OperationsDomainException("Валюта не найдена или не активна.")
{
    public Guid CurrencyId { get; } = currencyId;
}

// Soft-delete lifecycle conflicts (ADR-0002, §3) — all map to HTTP 409. The message goes to
// Problem.detail and is shown to the user as is, so it carries no identifiers.

/// <summary>
/// A transfer is not edited (requirements, section 4; ADR-0014 §3): delete it and create a new one. Answered with 409.
/// </summary>
public sealed class TransferNotEditableException(Guid transferId)
    : OperationsDomainException("Перевод не редактируется: удалите его и создайте заново.")
{
    public Guid TransferId { get; } = transferId;
}

public sealed class OperationAlreadyDeletedException(Guid operationId)
    : OperationsDomainException("Операция уже удалена.")
{
    public Guid OperationId { get; } = operationId;
}

public sealed class OperationNotDeletedException(Guid operationId)
    : OperationsDomainException("Операция не удалена — восстанавливать нечего.")
{
    public Guid OperationId { get; } = operationId;
}

/// <summary>A soft-deleted operation cannot be edited or moved until restored.</summary>
public sealed class OperationIsDeletedException(Guid operationId)
    : OperationsDomainException("Операция удалена — сначала восстановите её.")
{
    public Guid OperationId { get; } = operationId;
}

/// <summary>
/// A balance correction is calculated by the system (ADR-0003, §6) and is not soft-deletable
/// (ADR-0002, §3): editing, moving, deleting and restoring it is rejected with 409.
/// </summary>
public sealed class CorrectionNotEditableException(Guid operationId)
    : OperationsDomainException("Это корректирующая сумма — её рассчитывает система. Чтобы изменить сумму, добавьте недостающую операцию или исправьте существующую; чтобы заменить заявленный баланс, укажите его на ту же дату заново.")
{
    public Guid OperationId { get; } = operationId;
}

public sealed class TransferAlreadyDeletedException(Guid transferId)
    : OperationsDomainException("Перевод уже удалён.")
{
    public Guid TransferId { get; } = transferId;
}

public sealed class TransferNotDeletedException(Guid transferId)
    : OperationsDomainException("Перевод не удалён — восстанавливать нечего.")
{
    public Guid TransferId { get; } = transferId;
}

public sealed class OperationTypeReferenceNotFoundException(Guid operationTypeId)
    : OperationsDomainException("Тип операции не найден.")
{
    public Guid OperationTypeId { get; } = operationTypeId;
}

public sealed class OperationTypeReferenceInactiveException(Guid operationTypeId)
    : OperationsDomainException("Тип операции деактивирован — нельзя ссылаться на него в новой операции.")
{
    public Guid OperationTypeId { get; } = operationTypeId;
}

public sealed class WalletReferenceNotFoundException(Guid walletId)
    : OperationsDomainException("Кошелек не найден.")
{
    public Guid WalletId { get; } = walletId;
}

/// <summary>
/// Operation/transfer date must be within [Account.AccountingStartDate .. today] (business date, ADR-0020 §1; the account's own date since
/// stage 2, К4) — the
/// same bounds that already govern balance history materialization (Q13: "balance before
/// accounting_start_date is zero, snapshots are not materialized"; today is the upper bound
/// of the daily snapshot, requirements §5). Without this check, an out-of-range operation
/// would still change Wallet.CurrentBalance (synchronously, ADR-0001) but would not be
/// correctly reflected in the balance history — a discrepancy found while implementing
/// BalanceHistory (ADR-0003).
/// </summary>
public sealed class OperationDateOutOfRangeException(DateOnly operationDate, DateOnly accountingStartDate, DateOnly today)
    : OperationsDomainException(
        $"Дата операции ({operationDate:yyyy-MM-dd}) должна быть не раньше даты начала учета счёта " +
        $"({accountingStartDate:yyyy-MM-dd}) и не позже сегодняшнего дня ({today:yyyy-MM-dd}).");

/// <summary>Same bounds as <see cref="OperationDateOutOfRangeException"/>, worded for the date of a stated balance.</summary>
public sealed class StatedBalanceDateOutOfRangeException(DateOnly date, DateOnly accountingStartDate, DateOnly today)
    : OperationsDomainException(
        $"Дата баланса ({date:yyyy-MM-dd}) должна быть не раньше даты начала учета счёта " +
        $"({accountingStartDate:yyyy-MM-dd}) и не позже сегодняшнего дня ({today:yyyy-MM-dd}).");
