using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Creates or increases a reserve position (ADR-0032 §2, §3; #158). The legacy request of POST /funds/{id}/reserve —
/// <paramref name="AccountId"/> and <paramref name="Amount"/> — is an addressed position in the account currency (ADR-0010 §4,
/// B7; ADR-0012 М3). <paramref name="CurrencyId"/> — a position in another currency; <paramref name="AccountId"/> null with
/// <paramref name="WalletId"/> — a general position of the whole wallet. The check is the coverage of ADR-0032 §3
/// (<see cref="ReservationPolicy"/>). The HTTP contract exposes only the legacy request until the consumers of #160/#161 follow
/// (criterion «new write scenarios ship with the updated consumers»).
/// </summary>
public sealed record ReserveFundCommand(Guid FundId, Guid? AccountId, decimal Amount, Guid? WalletId = null, Guid? CurrencyId = null)
    : IRequest<FundDto>, ICommand<FundDto>;

public sealed class ReserveFundCommandHandler(
    IFundRepository repository,
    IFundsUnitOfWork unitOfWork,
    FundAccountResolver accountResolver,
    ReservationPolicy reservationPolicy,
    FundViewBuilder viewBuilder) : IRequestHandler<ReserveFundCommand, FundDto>
{
    public async Task<FundDto> Handle(ReserveFundCommand request, CancellationToken cancellationToken)
    {
        var target = await ResolveTargetAsync(request, cancellationToken);

        // Serializes all reserves of this wallet (and wallet/account archive/delete); ReservationPolicy reads the data again.
        await unitOfWork.AcquireWalletLockAsync(target.WalletId, cancellationToken);

        var fund = await repository.GetByIdAsync(new FundId(request.FundId), cancellationToken)
            ?? throw new FundNotFoundException();

        await reservationPolicy.ReserveAsync(fund, target, request.Amount, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await viewBuilder.BuildAsync(fund, cancellationToken);
    }

    private async Task<ReserveTarget> ResolveTargetAsync(ReserveFundCommand request, CancellationToken cancellationToken)
    {
        if (request.AccountId is { } accountId)
        {
            var account = await accountResolver.ResolveAsync(new AccountId(accountId), cancellationToken);
            if (request.WalletId is { } walletId && walletId != account.WalletId.Value)
            {
                throw new FundAccountNotInWalletException();
            }

            return new ReserveTarget(
                account.WalletId, account.Id, request.CurrencyId is { } currency ? new CurrencyId(currency) : account.CurrencyId);
        }

        if (request.WalletId is not { } wallet)
        {
            throw new FundWalletNotFoundException();
        }

        if (request.CurrencyId is not { } positionCurrency)
        {
            throw new FundCurrencyNotFoundException();
        }

        return new ReserveTarget(new WalletId(wallet), null, new CurrencyId(positionCurrency));
    }
}
