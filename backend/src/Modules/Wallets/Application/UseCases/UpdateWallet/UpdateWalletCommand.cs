using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Domain;
using MediatR;

namespace LupexWallet.Wallets.Application;

/// <summary>
/// UC-02 (docs/api/openapi.yaml: PATCH /wallets/{id}, WalletUpdateRequest). Not a partial merge despite the
/// PATCH verb — all listed fields are passed in full by the caller, same convention as
/// Operations.UpdateOperationCommand. IncludeInTotal stays true for the primary wallet (silent coercion, not a
/// 409; Q8) — already implemented by Wallet.UpdateDetails. ADR-0032 §1: the optional PrimaryAccountId changes the primary
/// account (and so the wallet currency); null keeps it. The deprecated DisplayCurrencyId (ADR-0012 М14, the independent
/// choice is gone) is accepted for the old client only as "make the active account of this currency primary"; a currency
/// without an active account of the wallet is a 400. The wallet lock serializes this with archive/delete of an account,
/// so a concurrent change never leaves an archived or removed primary account.
/// </summary>
public sealed record UpdateWalletCommand(
    Guid Id,
    string Name,
    Guid WalletTypeId,
    string? PurposeDescription,
    bool IncludeInTotal,
    int DisplayOrder,
    string? Color,
    string? Icon,
    Guid? DisplayCurrencyId = null,
    Guid? PrimaryAccountId = null) : IRequest<WalletDto>, ICommand<WalletDto>;

public sealed class UpdateWalletCommandHandler(
    IWalletRepository repository,
    IWalletsUnitOfWork unitOfWork,
    IWalletTypeLookup walletTypeLookup,
    WalletViewBuilder viewBuilder) : IRequestHandler<UpdateWalletCommand, WalletDto>
{
    public async Task<WalletDto> Handle(UpdateWalletCommand request, CancellationToken cancellationToken)
    {
        var walletId = new WalletId(request.Id);
        await unitOfWork.AcquireWalletLockAsync(walletId, cancellationToken);
        var wallet = await repository.GetByIdAsync(walletId, cancellationToken)
            ?? throw new WalletNotFoundException();

        // walletTypeId проверяется на существование и активность.
        var walletTypeId = new WalletTypeId(request.WalletTypeId);
        var walletType = await walletTypeLookup.GetAsync(walletTypeId, cancellationToken)
            ?? throw new WalletTypeReferenceNotFoundException();
        if (!walletType.IsActive)
        {
            throw new WalletTypeReferenceInactiveException();
        }

        AccountId? primaryAccountId = request.PrimaryAccountId is { } requestedPrimary ? new AccountId(requestedPrimary) : null;
        if (request.DisplayCurrencyId is { } requestedDisplayCurrencyId)
        {
            var byCurrency = wallet.FindAccountByCurrency(new CurrencyId(requestedDisplayCurrencyId));
            if (byCurrency is null || byCurrency.IsArchived || (primaryAccountId is { } explicitPrimary && explicitPrimary != byCurrency.Id))
            {
                throw new DisplayCurrencyWithoutAccountException();
            }

            primaryAccountId = byCurrency.Id;
        }

        wallet.UpdateDetails(
            request.Name,
            walletTypeId,
            request.PurposeDescription,
            request.IncludeInTotal,
            request.DisplayOrder,
            request.Color,
            request.Icon);

        if (primaryAccountId is { } newPrimaryAccountId)
        {
            wallet.ChangePrimaryAccount(newPrimaryAccountId);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await viewBuilder.BuildAsync(wallet, cancellationToken);
    }
}
