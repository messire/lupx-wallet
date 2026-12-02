using LupexWallet.Operations.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Operations.Application;

/// <summary>
/// POST /operations/expense-split (docs/api/openapi.yaml; ADR-0012 §2, ADR-0013 §5): the parts an expense would be
/// split into, computed exactly as POST /operations does without parts — nothing is saved, no account is created.
/// <paramref name="OperationId"/> — an edit: the current effect of that operation is taken out of the balances.
/// <paramref name="OperationDate"/> — optional (review W3 N4): accounts whose accounting starts after it are not proposed,
/// as POST /operations would reject them (invalid-parts); without it the start dates are not checked.
/// </summary>
public sealed record ProposeExpenseSplitQuery(
    Guid WalletId, Guid CurrencyId, decimal Amount, Guid? OperationId = null, DateOnly? OperationDate = null)
    : IRequest<ExpenseSplitProposalDto>, IQuery<ExpenseSplitProposalDto>;

/// <param name="Parts">Account C first (AccountId null when it does not exist yet, К1), then the accounts in spilling order.</param>
public sealed record ExpenseSplitProposalDto(
    Guid WalletId,
    Guid CurrencyId,
    decimal Amount,
    IReadOnlyList<ExpenseSplitProposalPartDto> Parts,
    decimal UncoveredAmount,
    IReadOnlyList<Guid> AccountsWithoutRate,
    DateOnly? RatesAsOfDate);

/// <param name="Amount">Taken from the account, signed, in the account currency.</param>
/// <param name="CoveredAmount">Covered, in the operation currency.</param>
/// <param name="Free">Free funds of the account before the operation (balance − reserves, К2), in the account currency.</param>
public sealed record ExpenseSplitProposalPartDto(
    Guid? AccountId, Guid CurrencyId, decimal Amount, decimal CoveredAmount, decimal Rate, decimal Free);

public sealed class ProposeExpenseSplitQueryHandler(
    IOperationRepository repository,
    IWalletBalanceGateway walletBalanceGateway,
    ICurrencyLookup currencyLookup,
    ExpenseSplitPlanner splitPlanner) : IRequestHandler<ProposeExpenseSplitQuery, ExpenseSplitProposalDto>
{
    public async Task<ExpenseSplitProposalDto> Handle(ProposeExpenseSplitQuery request, CancellationToken cancellationToken)
    {
        if (request.Amount <= 0m)
        {
            throw new OperationAmountMustBePositiveException();
        }

        var walletId = new WalletId(request.WalletId);
        var currencyId = new CurrencyId(request.CurrencyId);

        var accounts = await walletBalanceGateway.GetAccountsAsync(walletId, cancellationToken);
        if (accounts.Count == 0)
        {
            throw new WalletReferenceNotFoundException(request.WalletId);
        }

        var own = accounts.FirstOrDefault(a => a.CurrencyId == currencyId);
        if (own is null && await currencyLookup.GetAsync(currencyId, cancellationToken) is null)
        {
            throw new CurrencyReferenceNotFoundException(request.CurrencyId);
        }

        IReadOnlyDictionary<AccountId, decimal> excludedEffects = new Dictionary<AccountId, decimal>();
        if (request.OperationId is { } operationGuid)
        {
            var operation = await repository.GetByIdAsync(new OperationId(operationGuid), cancellationToken)
                ?? throw new KeyNotFoundException($"Operation {operationGuid} не найдена.");
            excludedEffects = OperationSpillRules.EffectOf(operation);
        }

        // Without operationDate (optional in openapi ExpenseSplitRequest) the accounting start dates are not checked.
        var plan = await splitPlanner.ComputeAsync(
            accounts, own?.Id, currencyId, request.Amount, request.OperationDate, excludedEffects, cancellationToken);
        var split = plan.Split;

        var ownCovered = request.Amount - split.CoveredByParts;
        var parts = new List<ExpenseSplitProposalPartDto>
        {
            new(own?.Id.Value, currencyId.Value, -ownCovered, ownCovered, 1m, plan.OwnAccountFree),
        };
        parts.AddRange(split.Parts.Select(p => new ExpenseSplitProposalPartDto(
            p.AccountId.Value, p.CurrencyId.Value, -p.Taken, p.Covered, p.Rate, p.Free)));

        return new ExpenseSplitProposalDto(
            request.WalletId,
            request.CurrencyId,
            request.Amount,
            parts,
            split.Uncovered,
            split.AccountsWithoutRate.Select(a => a.Value).ToList(),
            split.RatesAsOfDate);
    }
}
