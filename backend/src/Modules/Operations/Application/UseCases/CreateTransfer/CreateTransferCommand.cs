using LupexWallet.ExchangeRates.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Operations.Application;

/// <summary>
/// UC-16 (docs/api/openapi.yaml: POST /transfers; ADR-0012 §3, ADR-0013 §7). Source: an account, or (deprecated) a
/// wallet with one account. Target: an account, or a wallet + currency (default — the source currency; the account is
/// created when missing, К7), or (compatibility) a wallet with one account of another currency.
/// </summary>
/// <param name="TargetAmount">Credited amount in the target currency; null — at the current rate (М2).</param>
public sealed record CreateTransferCommand(
    Guid? SourceWalletId,
    Guid? TargetWalletId,
    decimal Amount,
    DateOnly TransferDate,
    Guid? SourceAccountId = null,
    Guid? TargetAccountId = null,
    Guid? TargetCurrencyId = null,
    decimal? TargetAmount = null) : IRequest<TransferDto>, ICommand<TransferDto>;

public sealed class CreateTransferCommandHandler(
    IOperationRepository operationRepository,
    ITransferRepository transferRepository,
    IOperationsUnitOfWork unitOfWork,
    IOperationTypeLookup operationTypeLookup,
    IWalletBalanceGateway walletBalanceGateway,
    IAccountCorrectionsReconciler correctionsReconciler,
    OperationAccountResolver accountResolver,
    IExchangeRateLookup exchangeRateLookup) : IRequestHandler<CreateTransferCommand, TransferDto>
{
    public async Task<TransferDto> Handle(CreateTransferCommand request, CancellationToken cancellationToken)
    {
        // The wallets are found first (an account never changes its wallet), so that both locks are taken before
        // anything else is used.
        var sourceAccountRef = request.SourceAccountId is { } sourceAccountGuid
            ? await FindAccountAsync(sourceAccountGuid, request.SourceWalletId, cancellationToken)
            : null;
        var sourceWalletId = sourceAccountRef?.WalletId
            ?? (request.SourceWalletId is { } sw ? new WalletId(sw) : throw new AccountRequiredException("Укажите счёт списания (sourceAccountId)."));

        var targetAccountRef = request.TargetAccountId is { } targetAccountGuid
            ? await FindAccountAsync(targetAccountGuid, request.TargetWalletId, cancellationToken)
            : null;
        var targetWalletId = targetAccountRef?.WalletId
            ?? (request.TargetWalletId is { } tw ? new WalletId(tw) : throw new AccountRequiredException("Укажите счёт или кошелёк зачисления (targetAccountId или targetWalletId)."));

        await unitOfWork.AcquireWalletLocksAsync([sourceWalletId, targetWalletId], cancellationToken);

        // Re-read under the locks (review W3 C1): what was read above only gave the lock keys; the balance and the archive
        // flag may have been changed by a command that held the lock meanwhile.
        if (sourceAccountRef is not null)
        {
            sourceAccountRef = await FindAccountAsync(sourceAccountRef.Id.Value, request.SourceWalletId, cancellationToken);
        }

        if (targetAccountRef is not null)
        {
            targetAccountRef = await FindAccountAsync(targetAccountRef.Id.Value, request.TargetWalletId, cancellationToken);
        }

        var source = await ResolveSourceAsync(sourceAccountRef, sourceWalletId, cancellationToken);
        var target = await ResolveTargetAsync(request, targetAccountRef, targetWalletId, source, cancellationToken);
        if (source.Id == target.Id)
        {
            throw new TransferSameAccountException();
        }

        // К10 «Б»: a leg written to an archived account returns it from the archive.
        source = await ArchivedAccountRules.PrepareForNewEntryAsync(walletBalanceGateway, source, cancellationToken);
        target = await ArchivedAccountRules.PrepareForNewEntryAsync(walletBalanceGateway, target, cancellationToken);

        // The date must be valid for BOTH accounts: the later of the two accounting start dates is the lower bound.
        var effectiveAccountingStartDate = source.AccountingStartDate > target.AccountingStartDate
            ? source.AccountingStartDate
            : target.AccountingStartDate;
        OperationDateValidator.EnsureInRange(request.TransferDate, effectiveAccountingStartDate);

        var operationType = await operationTypeLookup.FindActiveByBehaviorKindCodeAsync("Transfer", cancellationToken)
            ?? throw new NoActiveOperationTypeForTransferException();

        var amount = new Money(request.Amount, source.CurrencyId);
        var targetAmount = new Money(await TargetAmountAsync(request, source, target, cancellationToken), target.CurrencyId);

        var (transfer, sourceOperation, targetOperation) = Transfer.Create(
            TransferId.New(), source.WalletId, source.Id, target.WalletId, target.Id, operationType.Id,
            amount, targetAmount, request.TransferDate);

        // One net delta per account: the leg itself plus the change of that account's balance corrections.
        Operation[] legs = [sourceOperation, targetOperation];
        await new AccountBalanceChanges().Add(sourceOperation, 1).Add(targetOperation, 1)
            .ApplyAsync(walletBalanceGateway, correctionsReconciler, legs, cancellationToken);

        operationRepository.Add(sourceOperation);
        operationRepository.Add(targetOperation);
        transferRepository.Add(transfer);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return TransferDto.FromDomain(transfer);
    }

    /// <summary>The account by id; a wallet given together with it must be the account's wallet.</summary>
    private async Task<AccountBalanceInfo> FindAccountAsync(Guid accountId, Guid? walletId, CancellationToken cancellationToken)
    {
        var account = await walletBalanceGateway.GetAccountAsync(new AccountId(accountId), cancellationToken)
            ?? throw new AccountReferenceNotFoundException(accountId);

        if (walletId is { } wallet && account.WalletId.Value != wallet)
        {
            throw new AccountReferenceNotFoundException(accountId);
        }

        return account;
    }

    private async Task<AccountBalanceInfo> ResolveSourceAsync(
        AccountBalanceInfo? sourceAccount, WalletId sourceWalletId, CancellationToken cancellationToken)
    {
        if (sourceAccount is not null)
        {
            return sourceAccount;
        }

        // Deprecated form: the source wallet must have exactly one account.
        var accounts = await accountResolver.GetWalletAccountsAsync(sourceWalletId, cancellationToken);
        return accounts.Count == 1
            ? accounts[0]
            : throw new AccountRequiredException("В кошельке-источнике несколько счетов — укажите счёт списания (sourceAccountId).");
    }

    private async Task<AccountBalanceInfo> ResolveTargetAsync(
        CreateTransferCommand request, AccountBalanceInfo? targetAccount, WalletId targetWalletId, AccountBalanceInfo source,
        CancellationToken cancellationToken)
    {
        if (targetAccount is not null)
        {
            return targetAccount;
        }

        var accounts = await accountResolver.GetWalletAccountsAsync(targetWalletId, cancellationToken);
        CurrencyId currencyId;
        if (request.TargetCurrencyId is { } requested)
        {
            currencyId = new CurrencyId(requested);
        }
        else if (accounts.Any(a => a.CurrencyId == source.CurrencyId))
        {
            currencyId = source.CurrencyId;
        }
        else if (request.SourceAccountId is null && accounts.Count == 1)
        {
            // The deprecated form without accounts (openapi createTransfer; ADR-0013 §10): the two single accounts, a
            // target of another currency receives on its account at the rate.
            return accounts[0];
        }
        else
        {
            currencyId = source.CurrencyId;
        }

        var existing = accounts.FirstOrDefault(a => a.CurrencyId == currencyId);
        if (existing is not null)
        {
            return existing;
        }

        // М15, К7: the target wallet has no account of the currency — it is created within the transfer.
        var (created, _) = await accountResolver.PrepareAsync(targetWalletId, accounts, currencyId, cancellationToken);
        return created;
    }

    /// <summary>One currency — the debited amount (Q10); otherwise the client's amount (М2) or the current rate.</summary>
    private async Task<decimal> TargetAmountAsync(
        CreateTransferCommand request, AccountBalanceInfo source, AccountBalanceInfo target, CancellationToken cancellationToken)
    {
        if (request.TargetAmount is { } targetAmount)
        {
            return targetAmount;
        }

        if (source.CurrencyId == target.CurrencyId)
        {
            return request.Amount;
        }

        var rate = await exchangeRateLookup.GetRateAsync(source.CurrencyId, target.CurrencyId, cancellationToken)
            ?? throw new RateRequiredException("Для пары валют перевода нет курса — укажите сумму зачисления (targetAmount).");
        return request.Amount * rate;
    }
}
