using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Funds.Application;

/// <summary>
/// POST /funds/{id}/spendings (ADR-0010 §4, B13; the former debt repayment): in one transaction creates a regular
/// expense (through Operations — balance, history, audit, account and spill as POST /operations), links it to the fund
/// and releases the fund's reserve on every account the operation touched (account C and the accounts of its parts), by
/// the operation's part on that account, not more than the allocation (B9; ADR-0013 §5). What was released is kept per
/// operation and account (FundLinkedRelease), so a soft delete of the expense brings it back
/// (RestoreLinkedReserveCommand). An account without a reserve of the fund is allowed (open question 4, variant A).
/// Stage 2 (ADR-0012 М8): any wallet; the currency is <see cref="CurrencyId"/> (default — the fund currency); the
/// amount is converted into the fund currency by <see cref="ManualRate"/> or the current rate (400 rate-required
/// without either) and must not exceed the remaining amount in the fund currency.
/// </summary>
public sealed record RecordFundSpendingCommand(Guid FundId, Guid WalletId, Guid OperationTypeId, decimal Amount, DateOnly SpendingDate)
    : IRequest<FundDto>, ICommand<FundDto>
{
    /// <summary>The spending currency; null — the fund currency.</summary>
    public Guid? CurrencyId { get; init; }

    /// <summary>Units of the fund currency per one unit of the spending currency; null — the current rate.</summary>
    public decimal? ManualRate { get; init; }

    /// <summary>Explicit spill parts from other accounts (ADR-0012 М7); null — the server computes them.</summary>
    public IReadOnlyList<OperationPartInput>? Parts { get; init; }

    /// <summary>Issue #130 (critic N8): the optional description of the expense (≤ 255 characters after trimming; blank — none).</summary>
    public string? Description { get; init; }
}

public sealed class RecordFundSpendingCommandHandler(FundSpendingWorkflow workflow, FundViewBuilder viewBuilder)
    : IRequestHandler<RecordFundSpendingCommand, FundDto>
{
    public async Task<FundDto> Handle(RecordFundSpendingCommand request, CancellationToken cancellationToken)
    {
        var (fund, _) = await workflow.RunAsync(
            new FundSpendingInput(
                new FundId(request.FundId),
                new WalletId(request.WalletId),
                new OperationTypeId(request.OperationTypeId),
                request.Amount,
                request.SpendingDate,
                request.CurrencyId is { } currencyId ? new CurrencyId(currencyId) : null,
                request.ManualRate,
                request.Parts,
                request.Description),
            cancellationToken);

        return await viewBuilder.BuildAsync(fund, cancellationToken);
    }
}
