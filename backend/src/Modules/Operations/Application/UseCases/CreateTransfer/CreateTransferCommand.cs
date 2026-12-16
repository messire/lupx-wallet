using LupexWallet.ExchangeRates.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Operations.Application;

/// <summary>
/// UC-16 (docs/api/openapi.yaml: POST /transfers; ADR-0012 §3, ADR-0013 §7, ADR-0014 §3): one transaction of kind
/// Transfer with two postings. Source: an account (required; the deprecated source wallet is removed, ADR-0014 §7).
/// Target: an account, or a wallet + currency (default — the source currency; the account is created when missing, К7).
/// A transfer has no operation type and no spill. <c>Amount</c> is the transfer amount N — converted or, within one
/// currency, credited; an optional fee F (issue #120, owner's decision of 2026-12-16) is charged on top of it in the
/// source currency, so the source account is debited G = N + F.
/// </summary>
/// <param name="Amount">The transfer amount N in the source currency (without a fee — the debited amount, as before).</param>
/// <param name="TargetAmount">
/// Credited amount in the target currency; null — N at the current rate, exactly (М2); within one currency it must be N.
/// </param>
/// <param name="Fee">The fee as entered (mode and value); null or a zero value — no fee. F is computed by the server.</param>
public sealed record CreateTransferCommand(
    Guid SourceAccountId,
    Guid? TargetWalletId,
    decimal Amount,
    DateOnly TransferDate,
    Guid? TargetAccountId = null,
    Guid? TargetCurrencyId = null,
    decimal? TargetAmount = null,
    TransferFeeInput? Fee = null) : IRequest<TransferDto>, ICommand<TransferDto>;

/// <summary>The fee of a transfer as entered (issue #120): a fixed amount in the source currency or a percent of N.</summary>
public sealed record TransferFeeInput(TransferFeeMode Mode, decimal Value);

public sealed class CreateTransferCommandHandler(
    IOperationRepository repository,
    IOperationsUnitOfWork unitOfWork,
    IWalletBalanceGateway walletBalanceGateway,
    IAccountCorrectionsReconciler correctionsReconciler,
    OperationAccountResolver accountResolver,
    IExchangeRateLookup exchangeRateLookup,
    ICurrencyLookup currencyLookup,
    IBusinessDateProvider businessDateProvider) : IRequestHandler<CreateTransferCommand, TransferDto>
{
    public async Task<TransferDto> Handle(CreateTransferCommand request, CancellationToken cancellationToken)
    {
        // The fee and G = N + F are checked before anything is read, locked, created or unarchived (issue #120).
        if (request.Amount <= 0)
        {
            throw new OperationAmountMustBePositiveException();
        }

        var transferAmount = request.Amount;
        var fee = request.Fee is { } feeInput ? TransferFee.Create(feeInput.Mode, feeInput.Value, transferAmount) : null;
        _ = TransferFee.DebitOf(transferAmount, fee);

        // The wallets are found first (an account never changes its wallet), so that both locks are taken before
        // anything else is used.
        var sourceAccountRef = await FindAccountAsync(request.SourceAccountId, walletId: null, cancellationToken);

        var targetAccountRef = request.TargetAccountId is { } targetAccountGuid
            ? await FindAccountAsync(targetAccountGuid, request.TargetWalletId, cancellationToken)
            : null;
        var targetWalletId = targetAccountRef?.WalletId
            ?? (request.TargetWalletId is { } tw ? new WalletId(tw) : throw new AccountRequiredException("Укажите счёт или кошелёк зачисления."));

        await unitOfWork.AcquireWalletLocksAsync([sourceAccountRef.WalletId, targetWalletId], cancellationToken);

        // Re-read under the locks (review W3 C1): what was read above only gave the lock keys; the balance and the archive
        // flag may have been changed by a command that held the lock meanwhile.
        var source = await FindAccountAsync(request.SourceAccountId, walletId: null, cancellationToken);
        if (targetAccountRef is not null)
        {
            targetAccountRef = await FindAccountAsync(targetAccountRef.Id.Value, request.TargetWalletId, cancellationToken);
        }

        var target = await ResolveTargetAsync(request, targetAccountRef, targetWalletId, source, cancellationToken);
        if (source.Id == target.Id)
        {
            throw new TransferSameAccountException();
        }

        // К10 «Б»: a posting written to an archived account returns it from the archive.
        source = await ArchivedAccountRules.PrepareForNewEntryAsync(walletBalanceGateway, source, cancellationToken);
        target = await ArchivedAccountRules.PrepareForNewEntryAsync(walletBalanceGateway, target, cancellationToken);

        // The date must be valid for BOTH accounts: the later of the two accounting start dates is the lower bound.
        var effectiveAccountingStartDate = source.AccountingStartDate > target.AccountingStartDate
            ? source.AccountingStartDate
            : target.AccountingStartDate;
        OperationDateValidator.EnsureInRange(request.TransferDate, effectiveAccountingStartDate, (await businessDateProvider.GetAsync(cancellationToken)).Today);

        var (targetAmount, isManualRate) = await TargetAmountAsync(request, transferAmount, source, target, cancellationToken);

        var transfer = Operation.CreateTransfer(
            OperationId.New(), source.WalletId, source.Id, target.WalletId, target.Id,
            new Money(transferAmount, source.CurrencyId), new Money(targetAmount, target.CurrencyId), request.TransferDate,
            isManualRate, fee);

        // One net delta per account: the posting itself plus the change of that account's balance corrections.
        await new AccountBalanceChanges().Add(transfer, 1)
            .ApplyAsync(walletBalanceGateway, correctionsReconciler, [transfer], cancellationToken);

        repository.Add(transfer);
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

    private async Task<AccountBalanceInfo> ResolveTargetAsync(
        CreateTransferCommand request, AccountBalanceInfo? targetAccount, WalletId targetWalletId, AccountBalanceInfo source,
        CancellationToken cancellationToken)
    {
        if (targetAccount is not null)
        {
            return targetAccount;
        }

        var accounts = await accountResolver.GetWalletAccountsAsync(targetWalletId, cancellationToken);
        var currencyId = request.TargetCurrencyId is { } requested ? new CurrencyId(requested) : source.CurrencyId;

        var existing = accounts.FirstOrDefault(a => a.CurrencyId == currencyId);
        if (existing is not null)
        {
            return existing;
        }

        // М15, К7: the target wallet has no account of the currency — it is created within the transfer.
        var (created, _) = await accountResolver.PrepareAsync(targetWalletId, accounts, currencyId, cancellationToken);
        return created;
    }

    /// <summary>
    /// One currency — the transfer amount N (Q10; a fee is charged on top of it), never a manual rate;
    /// otherwise the client's amount, stored as sent (М2; manual unless <see cref="TransferRateClassifier"/> finds it at
    /// the current rate), or N at the current rate, exactly.
    /// </summary>
    private async Task<(decimal Amount, bool IsManualRate)> TargetAmountAsync(
        CreateTransferCommand request, decimal transferAmount, AccountBalanceInfo source, AccountBalanceInfo target,
        CancellationToken cancellationToken)
    {
        if (source.CurrencyId == target.CurrencyId)
        {
            return (request.TargetAmount ?? transferAmount, false);
        }

        var rate = await exchangeRateLookup.GetRateAsync(source.CurrencyId, target.CurrencyId, cancellationToken);
        if (request.TargetAmount is { } targetAmount)
        {
            if (rate is null)
            {
                return (targetAmount, true);
            }

            var targetCode = (await currencyLookup.GetAsync(target.CurrencyId, cancellationToken))?.Code;
            var atRate = TransferRateClassifier.IsAtRate(targetAmount, transferAmount, rate, CurrencyMinorUnits.Of(targetCode));
            return (targetAmount, !atRate);
        }

        if (rate is not { } current)
        {
            throw new RateRequiredException("Для пары валют перевода нет курса — укажите сумму зачисления (targetAmount).");
        }

        try
        {
            return (checked(transferAmount * current), false);
        }
        catch (OverflowException)
        {
            throw new TransferAmountOutOfRangeException();
        }
    }
}
