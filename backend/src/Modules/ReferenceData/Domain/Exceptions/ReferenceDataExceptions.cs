namespace LupexWallet.ReferenceData.Domain;

public abstract class ReferenceDataDomainException(string message) : Exception(message);

public sealed class ReferenceItemNameRequiredException() : ReferenceDataDomainException("Название элемента справочника обязательно.");

public sealed class CurrencyCodeRequiredException() : ReferenceDataDomainException("Код валюты обязателен.");

public sealed class CurrencyCodeAlreadyExistsException(string code)
    : ReferenceDataDomainException($"Валюта {code} уже добавлена в активные.")
{
    public string Code { get; } = code;
}

public sealed class CurrencyNotAvailableException(string code)
    : ReferenceDataDomainException($"Валюта с кодом '{code}' недоступна: её нет в списке, полученном от сервиса курсов.")
{
    public string Code { get; } = code;
}

/// <summary>The id stays in <see cref="ItemId"/>; the message is shown to the user and carries no identifiers.</summary>
public class ReferenceItemInUseException : ReferenceDataConflictException
{
    public ReferenceItemInUseException(string itemKind, Guid id, string name)
        : this(id, $"{itemKind} «{name}» уже используется — удаление невозможно, используйте деактивацию.")
    {
    }

    protected ReferenceItemInUseException(Guid id, string message)
        : base(message)
    {
        ItemId = id;
    }

    public Guid ItemId { get; }
}

/// <summary>Currency has no deactivated state (ADR-0004 §7), so the message does not suggest it.</summary>
public sealed class CurrencyInUseException(Guid id, string code)
    : ReferenceItemInUseException(id, $"Валюта {code} используется кошельком или операцией (включая удалённые) — убрать её из активных нельзя.");

/// <summary>
/// An operation type may only have the Income, Expense or DeltaAdjustment behavior (ADR-0014 §2): a transfer and a
/// stated-balance correction have no operation type.
/// </summary>
public sealed class OperationTypeBehaviorNotAllowedException(string? behavior)
    : ReferenceDataDomainException(
        $"Поведение типа операции «{behavior}» недопустимо: выберите доход, расход или ручную корректировку.")
{
    public OperationTypeBehaviorNotAllowedException(LupexWallet.SharedKernel.OperationKind behavior)
        : this(behavior.ToString())
    {
    }
}

/// <summary>
/// A business conflict with the current state of the data (HTTP 409 <c>reference-data-conflict</c>), as opposed to an
/// invalid request (400). ADR-0018: cycles, sibling names, archived parent, children on delete, merge conflicts.
/// </summary>
public abstract class ReferenceDataConflictException(string message) : ReferenceDataDomainException(message);

/// <summary>Invalid icon, color or name length of an operation type (ADR-0018 §3).</summary>
public sealed class OperationTypeAppearanceInvalidException(string message) : ReferenceDataDomainException(message);

/// <summary>The parent node does not exist (ADR-0018 §1).</summary>
public sealed class OperationTypeParentNotFoundException(Guid parentId)
    : ReferenceDataDomainException("Родительский тип операции не найден.")
{
    public Guid ParentId { get; } = parentId;
}

/// <summary>Parent and child must have the same behavior; DeltaAdjustment types are roots only (ADR-0018 §1).</summary>
public sealed class OperationTypeDirectionMismatchException(string message) : ReferenceDataDomainException(message);

/// <summary>The node itself or one of its descendants was chosen as the new parent / merge target (ADR-0018 §1, §4).</summary>
public sealed class OperationTypeCycleException(string message) : ReferenceDataConflictException(message);

/// <summary>An archived parent cannot receive new children; an archived merge target is not allowed.</summary>
public sealed class OperationTypeInactiveException(string message) : ReferenceDataConflictException(message);

/// <summary>An active sibling (same parent and behavior) already has this name (ADR-0018 §5 п. 4).</summary>
public sealed class OperationTypeNameConflictException(string name)
    : ReferenceDataConflictException($"Тип операции «{name}» уже есть среди активных типов на этом уровне.")
{
    public string Name { get; } = name;
}

/// <summary>Physical deletion is allowed only for a node without children (ADR-0018 §4).</summary>
public sealed class OperationTypeHasChildrenException(string name)
    : ReferenceDataConflictException($"У типа операции «{name}» есть подкатегории — удаление невозможно, используйте архивирование.");

/// <summary>Merge is rejected as a whole (ADR-0018 §5 п. 3): budget membership or child name conflict.</summary>
public sealed class OperationTypeMergeConflictException(IReadOnlyList<string> reasons)
    : ReferenceDataConflictException("Объединение невозможно: " + string.Join(" ", reasons))
{
    public IReadOnlyList<string> Reasons { get; } = reasons;
}

/// <summary>The merge target does not exist (400).</summary>
public sealed class OperationTypeMergeTargetNotFoundException(Guid targetId)
    : ReferenceDataDomainException("Тип операции — цель объединения не найден.")
{
    public Guid TargetId { get; } = targetId;
}

/// <summary>ADR-0020 §1: the time zone must be a known IANA id (e.g. Europe/Belgrade).</summary>
public sealed class InvalidTimeZoneIdException(string? timeZoneId)
    : ReferenceDataDomainException($"Неизвестный часовой пояс «{timeZoneId}». Укажите идентификатор IANA, например Europe/Belgrade.")
{
    public string? TimeZoneId { get; } = timeZoneId;
}
