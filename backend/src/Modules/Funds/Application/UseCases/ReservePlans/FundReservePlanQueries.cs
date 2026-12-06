using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Funds.Application;

/// <summary>GET /funds/{fundId}/reserve-plans: all plans of the fund by creation time; null — no such fund.</summary>
public sealed record ListFundReservePlansQuery(Guid FundId) : IRequest<IReadOnlyList<FundReservePlanDto>?>, IQuery<IReadOnlyList<FundReservePlanDto>?>;

/// <summary>GET /funds/{fundId}/reserve-plans/{id}; null — no such fund or plan.</summary>
public sealed record GetFundReservePlanQuery(Guid FundId, Guid ReservePlanId) : IRequest<FundReservePlanDto?>, IQuery<FundReservePlanDto?>;

public sealed class ListFundReservePlansQueryHandler(IFundRepository repository, FundReservePlanViewBuilder viewBuilder)
    : IRequestHandler<ListFundReservePlansQuery, IReadOnlyList<FundReservePlanDto>?>
{
    public async Task<IReadOnlyList<FundReservePlanDto>?> Handle(ListFundReservePlansQuery request, CancellationToken cancellationToken)
    {
        var fund = await repository.GetByIdAsync(new FundId(request.FundId), cancellationToken);
        return fund is null ? null : await viewBuilder.BuildAsync(fund.ReservePlans, cancellationToken);
    }
}

public sealed class GetFundReservePlanQueryHandler(IFundRepository repository, FundReservePlanViewBuilder viewBuilder)
    : IRequestHandler<GetFundReservePlanQuery, FundReservePlanDto?>
{
    public async Task<FundReservePlanDto?> Handle(GetFundReservePlanQuery request, CancellationToken cancellationToken)
    {
        var fund = await repository.GetByIdAsync(new FundId(request.FundId), cancellationToken);
        if (fund?.FindReservePlan(new FundReservePlanId(request.ReservePlanId)) is not { } plan)
        {
            return null;
        }

        return (await viewBuilder.BuildAsync([plan], cancellationToken))[0];
    }
}
