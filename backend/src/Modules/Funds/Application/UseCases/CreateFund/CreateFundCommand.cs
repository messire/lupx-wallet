using LupexWallet.Funds.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Funds.Application;

/// <summary>
/// POST /funds (ADR-0010 §4). The currency must be active; a loan link is checked by FundLinkValidator.
/// The creditor is free text (B15), the start date is optional.
/// </summary>
public sealed record CreateFundCommand(
    string Name,
    decimal TargetAmount,
    Guid CurrencyId,
    string? CreditorName,
    DateOnly? StartDate,
    Guid? LinkedLoanId) : IRequest<FundDto>, ICommand<FundDto>
{
    /// <summary>R3 (ADR-0020 §4): target date, priority, strategy and its schedule; null — Manual with priority 0.</summary>
    public FundPlanningValues? Planning { get; init; }
}

public sealed class CreateFundCommandHandler(
    IFundRepository repository,
    IFundsUnitOfWork unitOfWork,
    ICurrencyLookup currencyLookup,
    FundLinkValidator linkValidator,
    FundViewBuilder viewBuilder,
    FundPlanningValidator? planningValidator = null,
    IBusinessDateProvider? businessDateProvider = null) : IRequestHandler<CreateFundCommand, FundDto>
{
    public async Task<FundDto> Handle(CreateFundCommand request, CancellationToken cancellationToken)
    {
        var currencyId = new CurrencyId(request.CurrencyId);
        _ = await currencyLookup.GetAsync(currencyId, cancellationToken) ?? throw new FundCurrencyNotFoundException();

        var planning = request.Planning ?? FundPlanningValues.Default;
        Fund.ValidatePlanning(planning);
        if (planningValidator is not null)
        {
            await planningValidator.EnsureAccountAsync(planning, cancellationToken);
        }

        var today = businessDateProvider is null ? (DateOnly?)null : (await businessDateProvider.GetAsync(cancellationToken)).Today;
        var fund = Fund.Create(
            FundId.New(), request.Name, request.TargetAmount, currencyId, request.CreditorName, request.StartDate, request.LinkedLoanId,
            planning, today);
        await linkValidator.EnsureValidAsync(request.LinkedLoanId, currencyId, isNewLink: true, cancellationToken);

        repository.Add(fund);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await viewBuilder.BuildAsync(fund, cancellationToken);
    }
}
