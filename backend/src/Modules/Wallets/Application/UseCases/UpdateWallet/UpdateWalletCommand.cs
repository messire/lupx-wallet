using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Domain;
using MediatR;

namespace LupexWallet.Wallets.Application;

/// <summary>
/// UC-02 (docs/api/openapi.yaml: PATCH /wallets/{id}, WalletUpdateRequest). Not a partial merge despite the
/// PATCH verb — all listed fields are passed in full by the caller, same convention as
/// Operations.UpdateOperationCommand. IncludeInTotal stays true for the primary wallet (silent coercion, not a
/// 409; Q8) — already implemented by Wallet.UpdateDetails. The optional DisplayCurrencyId changes the display
/// currency to any active currency (ADR-0012 М4, М14, К6); null keeps it (compatibility with the old client).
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
    Guid? DisplayCurrencyId = null) : IRequest<WalletDto>, ICommand<WalletDto>;

public sealed class UpdateWalletCommandHandler(
    IWalletRepository repository,
    IWalletsUnitOfWork unitOfWork,
    IWalletTypeLookup walletTypeLookup,
    ICurrencyLookup currencyLookup,
    WalletViewBuilder viewBuilder) : IRequestHandler<UpdateWalletCommand, WalletDto>
{
    public async Task<WalletDto> Handle(UpdateWalletCommand request, CancellationToken cancellationToken)
    {
        var wallet = await repository.GetByIdAsync(new WalletId(request.Id), cancellationToken)
            ?? throw new WalletNotFoundException();

        // walletTypeId проверяется на существование и активность.
        var walletTypeId = new WalletTypeId(request.WalletTypeId);
        var walletType = await walletTypeLookup.GetAsync(walletTypeId, cancellationToken)
            ?? throw new WalletTypeReferenceNotFoundException();
        if (!walletType.IsActive)
        {
            throw new WalletTypeReferenceInactiveException();
        }

        CurrencyId? displayCurrencyId = null;
        if (request.DisplayCurrencyId is { } requestedDisplayCurrencyId)
        {
            // ICurrencyLookup knows active currencies only (ADR-0004 §7) — an inactive or unknown id is a 400.
            displayCurrencyId = new CurrencyId(requestedDisplayCurrencyId);
            _ = await currencyLookup.GetAsync(displayCurrencyId.Value, cancellationToken)
                ?? throw new CurrencyReferenceNotFoundException();
        }

        wallet.UpdateDetails(
            request.Name,
            walletTypeId,
            request.PurposeDescription,
            request.IncludeInTotal,
            request.DisplayOrder,
            request.Color,
            request.Icon);

        if (displayCurrencyId is { } newDisplayCurrencyId)
        {
            wallet.ChangeDisplayCurrency(newDisplayCurrencyId);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await viewBuilder.BuildAsync(wallet, cancellationToken);
    }
}
