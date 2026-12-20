using LupexWallet.Funds.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Funds.Application;

/// <summary>
/// Critic M8: the fields absent from the PATCH body (true — absent, keep the stored value); an explicit null clears. Null on the command
/// (an internal caller) — every field is passed in full, as before.
/// </summary>
public sealed record FundUpdateOmissions(bool TargetDate, bool Priority, bool CreditorName);

/// <summary>
/// PATCH /funds/{id}: the editable fields are passed in full; critic M8 — targetDate, priority and creditorName
/// absent from the body keep their stored values (<see cref="UpdateFundCommand.Omitted"/>), an explicit null clears them. The currency can change only before the first reserve and the first
/// spending; a new currency must be active. #125: the type — omitted keeps the current one; the start date is not editable (the
/// stored one is kept); the legacy loan link is kept as is: an omitted/null link never clears it, another loan is 400 (no new links).
/// A changed currency of a linked fund is checked by FundLinkValidator.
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
    /// <summary>ADR-0020 §4: target date and priority, passed in full like the other fields; null — none and 0.</summary>
    public FundPlanningValues? Planning { get; init; }

    /// <summary>#125: Goal or Debt; null — keep the current type.</summary>
    public FundKind? Kind { get; init; }

    /// <summary>Critic M8: which fields the PATCH body did not contain (kept); null — all passed.</summary>
    public FundUpdateOmissions? Omitted { get; init; }
}

public sealed class UpdateFundCommandHandler(
    IFundRepository repository,
    IFundsUnitOfWork unitOfWork,
    ICurrencyLookup currencyLookup,
    FundLinkValidator linkValidator,
    FundViewBuilder viewBuilder) : IRequestHandler<UpdateFundCommand, FundDto>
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

        // #125: no new links; an omitted (null) link keeps the legacy one — never cleared silently.
        if (request.LinkedLoanId is { } requestedLink && requestedLink != fund.LinkedLoanId)
        {
            throw new FundLoanLinkNotAllowedException();
        }

        var linkedLoanId = fund.LinkedLoanId;
        var currencyChanged = currencyId != fund.CurrencyId;
        var planning = request.Planning ?? FundPlanningValues.Default;
        var creditorName = request.CreditorName;
        if (request.Omitted is { } omitted)
        {
            // Critic M8: an absent field keeps the stored value (a client sending only name/target/currency does not move the debt to
            // the end of the queue or drop its return date).
            planning = planning with
            {
                TargetDate = omitted.TargetDate ? fund.TargetDate : planning.TargetDate,
                Priority = omitted.Priority ? fund.Priority : planning.Priority,
            };

            // A goal has no creditor: an absent creditor of a fund that becomes a Goal is not kept (compatible with the clients that
            // send {name, targetAmount, currencyId, kind: Goal}); otherwise an absent creditor is kept.
            if (omitted.CreditorName && (request.Kind ?? fund.Kind) != FundKind.Goal)
            {
                creditorName = fund.CreditorName;
            }
        }

        Fund.ValidatePlanning(planning);
        fund.Update(
            request.Name, request.TargetAmount, currencyId, creditorName, fund.StartDate, linkedLoanId, planning, request.Kind);
        if (currencyChanged)
        {
            await linkValidator.EnsureValidAsync(linkedLoanId, currencyId, isNewLink: false, cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await viewBuilder.BuildAsync(fund, cancellationToken);
    }
}
