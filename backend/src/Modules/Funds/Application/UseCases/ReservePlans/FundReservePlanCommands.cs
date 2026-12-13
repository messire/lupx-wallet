using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Funds.Application;

/// <summary>Fields of POST/PATCH /funds/{fundId}/reserve-plans[/{id}] (schema FundReservePlanRequest; PATCH — in full).</summary>
public sealed record FundReservePlanInput(
    Guid AccountId, decimal Amount, FundReservePlanFrequency Frequency, DateOnly StartDate, DateOnly? EndDate);

/// <summary>POST /funds/{fundId}/reserve-plans (ADR-0017 §14). Audit — ReservePlanCreated.</summary>
public sealed record CreateFundReservePlanCommand(Guid FundId, FundReservePlanInput Input)
    : IRequest<FundReservePlanDto>, ICommand<FundReservePlanDto>;

/// <summary>PATCH /funds/{fundId}/reserve-plans/{id}: all fields in full (ADR-0017 §14). Audit — ReservePlanUpdated.</summary>
public sealed record UpdateFundReservePlanCommand(Guid FundId, Guid ReservePlanId, FundReservePlanInput Input)
    : IRequest<FundReservePlanDto>, ICommand<FundReservePlanDto>;

/// <summary>DELETE /funds/{fundId}/reserve-plans/{id}: physical delete, a closed fund included (ADR-0017 §14).</summary>
public sealed record DeleteFundReservePlanCommand(Guid FundId, Guid ReservePlanId) : IRequest, ICommand<Unit>;

/// <summary>
/// Checks of a reserve plan request shared by create and update (ADR-0017 §14, the codes of POST /funds/{id}/reserve):
/// own fields and an unknown account — 400; a closed fund, an archived account or wallet — 409.
/// </summary>
public sealed class FundReservePlanInputResolver(FundAccountResolver accountResolver)
{
    public async Task<(FundReservePlanValues Values, WalletId WalletId)> ResolveAsync(
        Fund fund, FundReservePlanInput input, CancellationToken cancellationToken)
    {
        FundReservePlan.Validate(input.Amount, input.Frequency, input.StartDate, input.EndDate);
        var account = await accountResolver.ResolveAsync(new AccountId(input.AccountId), cancellationToken);

        if (!fund.IsActive)
        {
            throw new FundClosedException();
        }

        if (account.IsWalletArchived)
        {
            throw new FundWalletArchivedException();
        }

        if (account.IsArchived)
        {
            throw new FundAccountArchivedException();
        }

        var values = new FundReservePlanValues(
            account.Id, account.CurrencyId, input.Amount, input.Frequency, input.StartDate, input.EndDate);
        return (values, account.WalletId);
    }
}

public sealed class CreateFundReservePlanCommandHandler(
    IFundRepository repository,
    IFundsUnitOfWork unitOfWork,
    FundReservePlanInputResolver inputResolver,
    IBusinessDateProvider businessDateProvider)
    : IRequestHandler<CreateFundReservePlanCommand, FundReservePlanDto>
{
    public async Task<FundReservePlanDto> Handle(CreateFundReservePlanCommand request, CancellationToken cancellationToken)
    {
        var fund = await repository.GetByIdAsync(new FundId(request.FundId), cancellationToken)
            ?? throw new FundNotFoundException();

        var (values, walletId) = await inputResolver.ResolveAsync(fund, request.Input, cancellationToken);
        var today = (await businessDateProvider.GetAsync(cancellationToken)).Today;
        var plan = fund.AddReservePlan(FundReservePlanId.New(), values, today);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return FundReservePlanViewBuilder.Build(plan, walletId);
    }
}

public sealed class UpdateFundReservePlanCommandHandler(
    IFundRepository repository,
    IFundsUnitOfWork unitOfWork,
    FundReservePlanInputResolver inputResolver,
    IBusinessDateProvider businessDateProvider)
    : IRequestHandler<UpdateFundReservePlanCommand, FundReservePlanDto>
{
    public async Task<FundReservePlanDto> Handle(UpdateFundReservePlanCommand request, CancellationToken cancellationToken)
    {
        var fund = await repository.GetByIdAsync(new FundId(request.FundId), cancellationToken)
            ?? throw new FundNotFoundException();
        var planId = new FundReservePlanId(request.ReservePlanId);
        _ = fund.FindReservePlan(planId) ?? throw new FundReservePlanNotFoundException();

        var (values, walletId) = await inputResolver.ResolveAsync(fund, request.Input, cancellationToken);
        var today = (await businessDateProvider.GetAsync(cancellationToken)).Today;
        var plan = fund.UpdateReservePlan(planId, values, today);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return FundReservePlanViewBuilder.Build(plan, walletId);
    }
}

public sealed class DeleteFundReservePlanCommandHandler(IFundRepository repository, IFundsUnitOfWork unitOfWork)
    : IRequestHandler<DeleteFundReservePlanCommand>
{
    public async Task Handle(DeleteFundReservePlanCommand request, CancellationToken cancellationToken)
    {
        var fund = await repository.GetByIdAsync(new FundId(request.FundId), cancellationToken)
            ?? throw new FundNotFoundException();

        fund.RemoveReservePlan(new FundReservePlanId(request.ReservePlanId));
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
