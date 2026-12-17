using LupexWallet.Funds.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Funds.Application;

/// <summary>
/// POST /funds (ADR-0010 §4; #125). The currency must be active. #125: the type (Goal/Debt; omitted — Unclassified, the old API),
/// no new loan link (400 — the legacy links stay only on the funds that already have them), the start date is the business date of the
/// creation (a start date of the request is not used: the field is read-only). The creditor is free text (B15), only of a debt.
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

    /// <summary>#125: Goal or Debt; null — Unclassified (a request of the old API without a type).</summary>
    public FundKind? Kind { get; init; }
}

public sealed class CreateFundCommandHandler(
    IFundRepository repository,
    IFundsUnitOfWork unitOfWork,
    ICurrencyLookup currencyLookup,
    FundViewBuilder viewBuilder,
    FundPlanningValidator? planningValidator = null,
    IBusinessDateProvider? businessDateProvider = null) : IRequestHandler<CreateFundCommand, FundDto>
{
    public async Task<FundDto> Handle(CreateFundCommand request, CancellationToken cancellationToken)
    {
        if (request.LinkedLoanId is not null)
        {
            throw new FundLoanLinkNotAllowedException();
        }

        if (request.Kind == FundKind.Unclassified)
        {
            throw new FundKindInvalidException("Тип фонда можно выбрать только «Накопление» или «Долг».");
        }

        var currencyId = new CurrencyId(request.CurrencyId);
        _ = await currencyLookup.GetAsync(currencyId, cancellationToken) ?? throw new FundCurrencyNotFoundException();

        var planning = request.Planning ?? FundPlanningValues.Default;
        Fund.ValidatePlanning(planning);
        if (planningValidator is not null)
        {
            await planningValidator.EnsureAccountAsync(planning, cancellationToken);
        }

        var today = businessDateProvider is null ? (DateOnly?)null : (await businessDateProvider.GetAsync(cancellationToken)).Today;
        // #125: a new fund counts from the business date of its creation (the start date is no longer entered).
        var fund = Fund.Create(
            FundId.New(), request.Name, request.TargetAmount, currencyId, request.CreditorName,
            today ?? DateOnly.FromDateTime(DateTime.UtcNow), linkedLoanId: null, planning, today, request.Kind ?? FundKind.Unclassified);

        repository.Add(fund);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await viewBuilder.BuildAsync(fund, cancellationToken);
    }
}
