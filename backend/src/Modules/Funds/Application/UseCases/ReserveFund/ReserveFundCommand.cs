using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Funds.Application;

/// <summary>
/// POST /funds/{id}/reserve: creates or increases the allocation on an account of any currency, in the account currency
/// (ADR-0010 §4, B7; ADR-0012 М3). <see cref="AccountId"/>, or the deprecated <see cref="WalletId"/> of a wallet with one
/// account (ADR-0013 §10).
/// </summary>
public sealed record ReserveFundCommand(Guid FundId, Guid? AccountId, Guid? WalletId, decimal Amount) : IRequest<FundDto>, ICommand<FundDto>;

public sealed class ReserveFundCommandHandler(
    IFundRepository repository,
    IFundsUnitOfWork unitOfWork,
    FundAccountResolver accountResolver,
    ReservationPolicy reservationPolicy,
    FundViewBuilder viewBuilder) : IRequestHandler<ReserveFundCommand, FundDto>
{
    public async Task<FundDto> Handle(ReserveFundCommand request, CancellationToken cancellationToken)
    {
        var resolved = await accountResolver.ResolveAsync(request.AccountId, request.WalletId, cancellationToken);

        // Serializes all reserves on the accounts of this wallet (and wallet/account archive/delete), see ReservationPolicy.
        await unitOfWork.AcquireWalletLockAsync(resolved.WalletId, cancellationToken);
        var account = await accountResolver.ReloadAsync(resolved.Id, cancellationToken);

        var fund = await repository.GetByIdAsync(new FundId(request.FundId), cancellationToken)
            ?? throw new FundNotFoundException();

        await reservationPolicy.ReserveAsync(fund, account, request.Amount, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await viewBuilder.BuildAsync(fund, cancellationToken);
    }
}
