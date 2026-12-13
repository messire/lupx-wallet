using LupexWallet.Funds.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Funds.Application;

/// <summary>
/// PATCH /funds/{id}: all editable fields are passed in full. The currency can change only
/// before the first reserve and the first spending; a new currency must be active. A changed link (or
/// currency) is checked by FundLinkValidator; a cancelled loan may stay linked but cannot be linked anew.
/// </summary>
public sealed record UpdateFundCommand(
    Guid Id,
    string Name,
    decimal TargetAmount,
    Guid CurrencyId,
    string? CreditorName,
    DateOnly? StartDate,
    Guid? LinkedLoanId) : IRequest<FundDto>, ICommand<FundDto>
{
    /// <summary>R3 (ADR-0020 §4): passed in full like the other fields; null — Manual with priority 0.</summary>
    public FundPlanningValues? Planning { get; init; }
}

public sealed class UpdateFundCommandHandler(
    IFundRepository repository,
    IFundsUnitOfWork unitOfWork,
    ICurrencyLookup currencyLookup,
    FundLinkValidator linkValidator,
    FundViewBuilder viewBuilder,
    FundPlanningValidator? planningValidator = null,
    IBusinessDateProvider? businessDateProvider = null) : IRequestHandler<UpdateFundCommand, FundDto>
{
    public async Task<FundDto> Handle(UpdateFundCommand request, CancellationToken cancellationToken)
    {
        var fund = await repository.GetByIdAsync(new FundId(request.Id), cancellationToken)
            ?? throw new FundNotFoundException();

        var currencyId = new CurrencyId(request.CurrencyId);
        if (currencyId != fund.CurrencyId)
        {
            _ = await currencyLookup.GetAsync(currencyId, cancellationToken) ?? throw new FundCurrencyNotFoundException();
        }

        var linkChanged = request.LinkedLoanId != fund.LinkedLoanId;
        var currencyChanged = currencyId != fund.CurrencyId;
        var planning = request.Planning ?? FundPlanningValues.Default;
        Fund.ValidatePlanning(planning);
        if (planning.IsAutomatic
            && (planning.ContributionWalletId != fund.ContributionWalletId || planning.ContributionCurrencyId != fund.ContributionCurrencyId
                || fund.Strategy == FundStrategy.Manual))
        {
            if (planningValidator is not null)
            {
                await planningValidator.EnsureAccountAsync(planning, cancellationToken);
            }
        }

        var today = businessDateProvider is null ? (DateOnly?)null : (await businessDateProvider.GetAsync(cancellationToken)).Today;
        fund.Update(
            request.Name, request.TargetAmount, currencyId, request.CreditorName, request.StartDate, request.LinkedLoanId, planning, today);
        if (linkChanged || currencyChanged)
        {
            await linkValidator.EnsureValidAsync(request.LinkedLoanId, currencyId, isNewLink: linkChanged, cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await viewBuilder.BuildAsync(fund, cancellationToken);
    }
}
