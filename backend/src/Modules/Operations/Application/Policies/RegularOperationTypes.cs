using LupexWallet.Operations.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Application;

/// <summary>The operation type of an income, expense or delta adjustment and the kind it gives (ADR-0014 §2).</summary>
public static class RegularOperationTypes
{
    /// <summary>
    /// The behavior of the active type as the transaction kind. The type must exist and be active; a behavior other than
    /// Income/Expense/DeltaAdjustment (a deactivated legacy "Transfer" type) is refused by
    /// <see cref="Operation.ValidateRegularInput"/>.
    /// </summary>
    public static async Task<OperationKind> ResolveKindAsync(
        IOperationTypeLookup operationTypeLookup, OperationTypeId operationTypeId, CancellationToken cancellationToken)
    {
        var operationType = await operationTypeLookup.GetAsync(operationTypeId, cancellationToken)
            ?? throw new OperationTypeReferenceNotFoundException(operationTypeId.Value);

        if (!operationType.IsActive)
        {
            throw new OperationTypeReferenceInactiveException(operationTypeId.Value);
        }

        return operationType.Behavior;
    }
}
