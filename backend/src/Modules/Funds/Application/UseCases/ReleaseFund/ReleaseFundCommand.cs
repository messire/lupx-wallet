using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Funds.Application;

/// <summary>
/// POST /funds/{id}/release: decreases the allocation on an account by the amount, in the account currency
/// (ADR-0010 §4; ADR-0012 М3). The account is required (issue #46, Р3: the deprecated wallet-only form is removed).
/// </summary>
public sealed record ReleaseFundCommand(Guid FundId, Guid AccountId, decimal Amount) : IRequest<FundDto>, ICommand<FundDto>;

public sealed class ReleaseFundCommandHandler(
    IFundRepository repository,
    IFundsUnitOfWork unitOfWork,
    FundAccountResolver accountResolver,
    FundViewBuilder viewBuilder) : IRequestHandler<ReleaseFundCommand, FundDto>
{
    public async Task<FundDto> Handle(ReleaseFundCommand request, CancellationToken cancellationToken)
    {
        var account = await accountResolver.ResolveAsync(new AccountId(request.AccountId), cancellationToken);
        await unitOfWork.AcquireWalletLockAsync(account.WalletId, cancellationToken);

        var fund = await repository.GetByIdAsync(new FundId(request.FundId), cancellationToken)
            ?? throw new FundNotFoundException();

        fund.Release(account.Id, request.Amount);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await viewBuilder.BuildAsync(fund, cancellationToken);
    }
}
