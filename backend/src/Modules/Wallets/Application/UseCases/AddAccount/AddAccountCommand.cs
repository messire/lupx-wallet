using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Domain;
using MediatR;

namespace LupexWallet.Wallets.Application;

/// <summary>
/// POST /wallets/{walletId}/accounts (ADR-0012 §1, М1, М12; К4). The currency is given by code, like on
/// wallet creation: an available inactive currency becomes active in this command's transaction (ADR-0004 §7).
/// The accounting start date defaults to today (the business date, ADR-0020 §1).
/// </summary>
public sealed record AddAccountCommand(
    Guid WalletId,
    string CurrencyCode,
    decimal InitialBalanceAmount,
    DateOnly? AccountingStartDate) : IRequest<AccountDto>, ICommand<AccountDto>;

public sealed class AddAccountCommandHandler(
    IWalletRepository repository,
    IWalletsUnitOfWork unitOfWork,
    ICurrencyActivation currencyActivation,
    IBusinessDateProvider businessDateProvider) : IRequestHandler<AddAccountCommand, AccountDto>
{
    public async Task<AccountDto> Handle(AddAccountCommand request, CancellationToken cancellationToken)
    {
        var walletId = new WalletId(request.WalletId);

        // Subscribers of AccountAdded (BalanceHistory) take this lock in the same transaction.
        await unitOfWork.AcquireWalletLockAsync(walletId, cancellationToken);

        var wallet = await repository.GetByIdAsync(walletId, cancellationToken)
            ?? throw new WalletNotFoundException();

        var currency = await currencyActivation.EnsureActiveAsync(request.CurrencyCode, cancellationToken)
            ?? throw new CurrencyReferenceNotFoundException();

        var account = wallet.AddAccount(
            AccountId.New(),
            new Money(request.InitialBalanceAmount, currency.Id),
            request.AccountingStartDate ?? (await businessDateProvider.GetAsync(cancellationToken)).Today);

        await unitOfWork.SaveChangesAsync(cancellationToken);

        // A new account has no operations yet.
        return AccountDto.FromDomain(account, hasHistory: false);
    }
}
