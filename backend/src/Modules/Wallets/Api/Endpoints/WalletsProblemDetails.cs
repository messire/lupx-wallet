using LupexWallet.Wallets.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace LupexWallet.Wallets.Api;

/// <summary>
/// Problem Details of Wallets errors raised inside another module's command (docs/api/api-design.md, «Ошибки вложенных
/// команд»). Since stage 2 Operations, Funds, Debts and Planning write through IWalletBalanceGateway
/// (EnsureAccountAsync, ApplyAccountDeltaAsync, ADR-0013 §3), so a Wallets domain error can reach the Host middleware
/// (ModuleExceptionMapping). The answer is the one the Wallets endpoints give for the same error. "Not found" errors
/// are not mapped (500), as for the other modules: the calling module checks its references itself.
/// </summary>
public static class WalletsProblemDetails
{
    public const string ValidationType = "https://lupexwallet/errors/wallet-validation-error";
    public const string ConflictType = "https://lupexwallet/errors/wallet-conflict";
    public const string AccountCurrencyExistsType = "https://lupexwallet/errors/account-currency-exists";
    public const string ReservationsConflictType = "https://lupexwallet/errors/wallet-has-reservations";

    public static ProblemDetails? TryCreate(Exception exception) => exception switch
    {
        WalletNotFoundException or AccountNotFoundException or WalletTypeReferenceNotFoundException => null,
        AccountCurrencyExistsException ex =>
            Create(StatusCodes.Status409Conflict, "Account currency exists", ex.Message, AccountCurrencyExistsType),
        WalletHasActiveReservationsException ex =>
            Create(StatusCodes.Status409Conflict, "Wallet has fund reservations", ex.Message, ReservationsConflictType),
        WalletDomainException ex when IsConflict(ex) => Create(StatusCodes.Status409Conflict, "Wallet conflict", ex.Message, ConflictType),
        WalletDomainException ex => Create(StatusCodes.Status400BadRequest, "Wallet validation failed", ex.Message, ValidationType),
        _ => null,
    };

    private static bool IsConflict(WalletDomainException ex) => ex is
        CannotArchivePrimaryWalletException or CannotSetArchivedWalletAsPrimaryException or CannotDeletePrimaryWalletException
        or WalletCurrencyChangeNotAllowedException or WalletDeletionNotAllowedException or WalletHasSeveralAccountsException
        or AccountHasHistoryException or AccountIsLastException or AccountHasReservationsException;

    private static ProblemDetails Create(int status, string title, string detail, string type) =>
        new() { Status = status, Title = title, Detail = detail, Type = type };
}
