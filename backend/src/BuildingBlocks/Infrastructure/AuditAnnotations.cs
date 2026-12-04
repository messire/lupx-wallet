namespace LupexWallet.BuildingBlocks.Infrastructure;

/// <summary>
/// EF Core model annotations that opt an owned collection into the owner's audit diff (ADR-0006, ADR-0014 §6), read by
/// <see cref="DispatchDomainEventsInterceptor"/>. Without them an owned collection is not part of the diff.
/// </summary>
public static class AuditAnnotations
{
    /// <summary>On an owned entity type: the name of the property whose value labels an item (unique inside the owner).</summary>
    public const string OwnedCollectionLabel = "LupexWallet:AuditOwnedCollectionLabel";

    /// <summary>On an owned entity type: string[] of property names left out of the diff (e.g. values repeated from the owner).</summary>
    public const string ExcludedProperties = "LupexWallet:AuditExcludedProperties";
}
