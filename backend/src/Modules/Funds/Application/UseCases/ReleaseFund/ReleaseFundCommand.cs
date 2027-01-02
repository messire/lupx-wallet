using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Funds.Application;

/// <summary>
/// POST /funds/{id}/release: decreases the allocation on an account by the amount, in the account currency
/// (ADR-0010 §4; ADR-0012 М3). The account is required (issue #46, Р3: the deprecated wallet-only form is removed).
/// <paramref name="AllocationId"/> (#158, application level; the HTTP form follows with #159) releases that position in its own
/// currency (ADR-0032 §4) — a release needs no rate (ADR-0032 §3); the coverage of the wallet is recomputed on the next read.
/// </summary>
public sealed record ReleaseFundCommand(Guid FundId, Guid AccountId, decimal Amount, Guid? AllocationId = null)
    : IRequest<FundDto>, ICommand<FundDto>;

public sealed class ReleaseFundCommandHandler(
    IFundRepository repository,
    IFundsUnitOfWork unitOfWork,
    FundAccountResolver accountResolver,
    FundViewBuilder viewBuilder) : IRequestHandler<ReleaseFundCommand, FundDto>
{
    public async Task<FundDto> Handle(ReleaseFundCommand request, CancellationToken cancellationToken)
    {
        if (request.AllocationId is { } positionId)
        {
            var owner = await repository.GetByIdAsync(new FundId(request.FundId), cancellationToken) ?? throw new FundNotFoundException();
            var position = owner.FindPosition(positionId) ?? throw new FundReleaseExceedsAllocationException(0m);
            await unitOfWork.AcquireWalletLockAsync(position.WalletId, cancellationToken);
            owner.Release(positionId, request.Amount);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return await viewBuilder.BuildAsync(owner, cancellationToken);
        }

        var account = await accountResolver.ResolveAsync(new AccountId(request.AccountId), cancellationToken);
        await unitOfWork.AcquireWalletLockAsync(account.WalletId, cancellationToken);

        var fund = await repository.GetByIdAsync(new FundId(request.FundId), cancellationToken)
            ?? throw new FundNotFoundException();

        fund.Release(account.Id, request.Amount);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await viewBuilder.BuildAsync(fund, cancellationToken);
    }
}
