using System.Text.RegularExpressions;
using LupexWallet.SharedKernel;

namespace LupexWallet.ReferenceData.Domain;

/// <summary>
/// User-extensible operation type reference (ddd-model.md, §2.2; requirements §3). Its
/// <see cref="Behavior"/> is the <see cref="OperationKind"/> of the transactions it creates (ADR-0014 §2):
/// Income, Expense or DeltaAdjustment. A transfer and a stated-balance correction have no operation type.
/// <para>
/// ADR-0018: a node of the tree of its <see cref="Behavior"/> — an optional parent of the same behavior and a manual
/// order among the siblings (<see cref="SortOrder"/>). Invariants that need the whole tree (no cycles, sibling names,
/// active parent) are enforced by <see cref="OperationTypeTree"/>; the mutators that change the position or the
/// activity are internal to the domain and called only by it.
/// </para>
/// </summary>
public sealed partial class OperationType : AggregateRoot<OperationTypeId>
{
    public const int MaxNameLength = 200;

    public string Name { get; private set; } = null!;

    /// <summary>
    /// Immutable after creation (ddd-model.md, §5) — changing it retroactively would change the meaning of
    /// all existing operations of this type. Stored as a stable code (<c>operation_types.behavior_kind</c>).
    /// <see cref="OperationKind.Transfer"/> occurs only on legacy rows (the pre-#46 system "Перевод" type and
    /// types created with the Transfer behavior); migration <c>OperationBehaviorAsCode</c> deactivated them
    /// and <see cref="Create"/> does not allow it.
    /// </summary>
    public OperationKind Behavior { get; private set; }

    /// <summary>Parent node of the same <see cref="Behavior"/> (ADR-0018 §1); null — a root.</summary>
    public OperationTypeId? ParentId { get; private set; }

    /// <summary>Manual order among the siblings (same parent and behavior), ascending.</summary>
    public int SortOrder { get; private set; }

    /// <summary>Key of the UI icon set, <c>^[a-z0-9-]{1,40}$</c>; null — no icon.</summary>
    public string? Icon { get; private set; }

    /// <summary>Color <c>#RRGGBB</c>; null — no color.</summary>
    public string? Color { get; private set; }

    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private OperationType()
    {
        // Только для EF Core.
    }

    /// <summary>
    /// Creates a root without appearance. A node with a parent, an icon or a color is created through
    /// <see cref="OperationTypeTree.AddNew"/>, which checks the parent and the sibling names.
    /// </summary>
    public static OperationType Create(OperationTypeId id, string name, OperationKind behavior) =>
        Create(id, name, behavior, parentId: null, sortOrder: 0, icon: null, color: null);

    internal static OperationType Create(
        OperationTypeId id, string name, OperationKind behavior, OperationTypeId? parentId, int sortOrder, string? icon, string? color)
    {
        var normalizedName = NormalizeName(name);

        if (!behavior.IsOperationTypeBehavior())
        {
            throw new OperationTypeBehaviorNotAllowedException(behavior);
        }

        var now = DateTimeOffset.UtcNow;
        var operationType = new OperationType
        {
            Id = id,
            Name = normalizedName,
            Behavior = behavior,
            ParentId = parentId,
            SortOrder = sortOrder,
            Icon = NormalizeIcon(icon),
            Color = NormalizeColor(color),
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now,
        };

        operationType.Raise(new OperationTypeCreated(id));
        return operationType;
    }

    /// <summary>Trimmed name; blank or longer than <see cref="MaxNameLength"/> is rejected.</summary>
    public static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ReferenceItemNameRequiredException();
        }

        var trimmed = name.Trim();
        if (trimmed.Length > MaxNameLength)
        {
            throw new OperationTypeAppearanceInvalidException($"Название не длиннее {MaxNameLength} символов.");
        }

        return trimmed;
    }

    /// <summary>Blank → null; otherwise must match <c>^[a-z0-9-]{1,40}$</c>.</summary>
    public static string? NormalizeIcon(string? icon)
    {
        if (string.IsNullOrWhiteSpace(icon))
        {
            return null;
        }

        var trimmed = icon.Trim();
        return IconPattern().IsMatch(trimmed)
            ? trimmed
            : throw new OperationTypeAppearanceInvalidException(
                "Иконка — ключ из набора иконок: строчные латинские буквы, цифры и дефис, до 40 символов.");
    }

    /// <summary>Blank → null; otherwise must be <c>#RRGGBB</c>; stored in upper case.</summary>
    public static string? NormalizeColor(string? color)
    {
        if (string.IsNullOrWhiteSpace(color))
        {
            return null;
        }

        var trimmed = color.Trim();
        return ColorPattern().IsMatch(trimmed)
            ? trimmed.ToUpperInvariant()
            : throw new OperationTypeAppearanceInvalidException("Цвет задаётся в формате #RRGGBB.");
    }

    /// <summary>Case-insensitive key of a sibling name (ADR-0018 §5 п. 4: trimmed, case ignored).</summary>
    public static string NameKey(string name) => name.Trim().ToLowerInvariant();

    internal void Rename(string normalizedName)
    {
        if (string.Equals(Name, normalizedName, StringComparison.Ordinal))
        {
            return;
        }

        Name = normalizedName;
        Touch();
        Raise(new OperationTypeUpdated(Id));
    }

    public void ChangeAppearance(string? icon, string? color)
    {
        var newIcon = NormalizeIcon(icon);
        var newColor = NormalizeColor(color);
        if (newIcon == Icon && newColor == Color)
        {
            return;
        }

        Icon = newIcon;
        Color = newColor;
        Touch();
        Raise(new OperationTypeUpdated(Id));
    }

    /// <summary>Attaches the node to another parent (or the root) — only through <see cref="OperationTypeTree"/>.</summary>
    internal void MoveTo(OperationTypeId? parentId, int sortOrder)
    {
        ParentId = parentId;
        SortOrder = sortOrder;
        Touch();
        Raise(new OperationTypeMoved(Id, parentId));
    }

    /// <summary>Renumbering of the siblings after a move or an insertion — no event, the order is not a business fact.</summary>
    internal void SetSortOrder(int sortOrder) => SortOrder = sortOrder;

    /// <summary>Archives only this node (kept for the single-node callers; the API archives the whole branch).</summary>
    public void Deactivate() => Archive();

    /// <summary>Archives this node (ADR-0002 §4; the branch — <see cref="OperationTypeTree.ArchiveBranch"/>).</summary>
    internal void Archive()
    {
        if (!IsActive)
        {
            return;
        }

        IsActive = false;
        Touch();
        Raise(new OperationTypeDeactivated(Id));
    }

    internal void Restore()
    {
        if (IsActive)
        {
            return;
        }

        IsActive = true;
        Touch();
        Raise(new OperationTypeRestored(Id));
    }

    /// <summary>The merged source is archived with one <see cref="OperationTypeMerged"/> event (no separate deactivation).</summary>
    internal void ArchiveAsMergedInto(OperationTypeId targetId, int movedOperations, int movedPlans, int movedChildren)
    {
        IsActive = false;
        Touch();
        Raise(new OperationTypeMerged(Id, targetId, movedOperations, movedPlans, movedChildren));
    }

    public void EnsureCanBeDeleted(bool isUsed)
    {
        if (isUsed)
        {
            throw new ReferenceItemInUseException("Тип операции", Id.Value, Name);
        }
    }

    public void EnsureCanBeDeleted(bool isUsed, bool hasChildren)
    {
        if (hasChildren)
        {
            throw new OperationTypeHasChildrenException(Name);
        }

        EnsureCanBeDeleted(isUsed);
    }

    public void MarkAsDeleted() => Raise(new OperationTypeDeleted(Id));

    private void Touch() => UpdatedAt = DateTimeOffset.UtcNow;

    [GeneratedRegex("^[a-z0-9-]{1,40}$")]
    private static partial Regex IconPattern();

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex ColorPattern();
}
