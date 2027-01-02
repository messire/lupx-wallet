using LupexWallet.ExchangeRates.Application;
using LupexWallet.Funds.Application;
using LupexWallet.Operations.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;

namespace LupexWallet.UnitTests.Operations;

/// <summary>
/// Stage 2 (ADR-0012, ADR-0013): the Operations handlers work on accounts through the account members of
/// IWalletBalanceGateway. A migrated wallet has one account with the wallet's id (ADR-0013 §2); these helpers arrange
/// such wallets (and multi-account ones) on a mocked gateway and build the stage-2 collaborators with fakes of other
/// modules' ports (reserves — Funds, rates — ExchangeRates, active currencies — ReferenceData).
/// </summary>
internal static class AccountTestSupport
{
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    /// <summary>The account of a migrated (single-account) wallet: id = wallet id.</summary>
    public static AccountId AccountOf(WalletId walletId) => new(walletId.Value);

    public static AccountBalanceInfo Account(
        WalletId walletId, CurrencyId currencyId, decimal currentBalance = 0m, decimal initialBalance = 0m,
        DateOnly? accountingStartDate = null, bool isArchived = false, AccountId? id = null) => new(
        id ?? AccountId.New(), walletId, currencyId, new Money(initialBalance, currencyId), new Money(currentBalance, currencyId),
        accountingStartDate ?? Today.AddYears(-1), isArchived, IsWalletArchived: false);

    /// <summary>A wallet with one account whose id is the wallet id (a migrated wallet).</summary>
    public static AccountBalanceInfo ArrangeSingleAccountWallet(
        this IWalletBalanceGateway gateway, WalletId walletId, CurrencyId currencyId,
        decimal initialBalance = 0m, decimal currentBalance = 0m, DateOnly? accountingStartDate = null)
    {
        var account = Account(walletId, currencyId, currentBalance, initialBalance, accountingStartDate, id: AccountOf(walletId));
        gateway.ArrangeAccounts(walletId, account);
        return account;
    }

    /// <summary>The wallet's accounts for GetAccountsAsync and each account for GetAccountAsync.</summary>
    public static void ArrangeAccounts(this IWalletBalanceGateway gateway, WalletId walletId, params AccountBalanceInfo[] accounts)
    {
        gateway.GetAccountsAsync(walletId, Arg.Any<CancellationToken>()).Returns(accounts);
        foreach (var account in accounts)
        {
            gateway.GetAccountAsync(account.Id, Arg.Any<CancellationToken>()).Returns(account);
        }
    }

    /// <summary>Every currency is active.</summary>
    public static ICurrencyLookup AllCurrenciesActive()
    {
        var lookup = Substitute.For<ICurrencyLookup>();
        lookup.GetAsync(Arg.Any<CurrencyId>(), Arg.Any<CancellationToken>())
            .Returns(call => new CurrencyLookupResult(call.ArgAt<CurrencyId>(0), "XXX"));
        return lookup;
    }

    public static OperationAccountResolver Resolver(IWalletBalanceGateway gateway, ICurrencyLookup? currencyLookup = null) =>
        new(gateway, currencyLookup ?? AllCurrenciesActive());

    /// <summary>No reserves (unless given) and no rates (unless given).</summary>
    public static ExpenseSplitPlanner Planner(IAccountReservedAmountSource? reserved = null, IExchangeRateLookup? rates = null) =>
        new(reserved ?? NoReserves(), rates ?? Substitute.For<IExchangeRateLookup>());

    public static IAccountReservedAmountSource NoReserves() => Reserves(new Dictionary<AccountId, decimal>());

    public static IAccountReservedAmountSource Reserves(IReadOnlyDictionary<AccountId, decimal> reserves)
    {
        var source = Substitute.For<IAccountReservedAmountSource>();
        // As the Funds implementation for addressed reserves in the account currency: free by the single calculator (#158).
        source.GetFreeAsync(Arg.Any<WalletId>(), Arg.Any<IReadOnlyList<ReserveCoverageAccount>>(), Arg.Any<CancellationToken>())
            .Returns(call => new AccountFreeFunds(
                ReservationCoverage.FreeByAccount(
                    call.Arg<IReadOnlyList<ReserveCoverageAccount>>().ToDictionary(a => a.AccountId, a => a.Balance), reserves),
                new HashSet<AccountId>()));
        return source;
    }

    /// <summary>
    /// A regular transaction on the single account of a migrated wallet: an income (+amount), an expense (−amount, no
    /// spill) or a delta adjustment (the signed amount).
    /// </summary>
    public static Operation CreateOperation(
        WalletId walletId, OperationKind kind, Money amount, DateOnly date, OperationTypeId? operationTypeId = null)
    {
        var id = OperationId.New();
        var typeId = operationTypeId ?? OperationTypeId.New();
        return kind switch
        {
            OperationKind.Income => Operation.CreateIncome(id, walletId, AccountOf(walletId), typeId, amount, date),
            OperationKind.Expense => Operation.CreateExpense(id, walletId, AccountOf(walletId), typeId, amount, date, []),
            OperationKind.DeltaAdjustment => Operation.CreateDeltaAdjustment(id, walletId, AccountOf(walletId), typeId, amount, date),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    /// <summary>A regular transaction whose posting on the account is <paramref name="delta"/>: an income or an expense by its sign.</summary>
    public static Operation CreateWithDelta(WalletId walletId, CurrencyId currencyId, DateOnly date, decimal delta) =>
        CreateOperation(walletId, delta >= 0 ? OperationKind.Income : OperationKind.Expense, new Money(Math.Abs(delta), currencyId), date);

    /// <summary>A stated-balance correction on the single account of a migrated wallet.</summary>
    public static Operation CreateCorrection(WalletId walletId, CurrencyId currencyId, DateOnly date, decimal statedBalance) =>
        Operation.CreateStatedBalanceCorrection(OperationId.New(), walletId, AccountOf(walletId), currencyId, date, statedBalance);

    /// <summary>A transfer between the single accounts of two migrated wallets, in one currency.</summary>
    public static Operation CreateTransfer(WalletId sourceWalletId, WalletId targetWalletId, Money amount, DateOnly date) =>
        Operation.CreateTransfer(
            OperationId.New(), sourceWalletId, AccountOf(sourceWalletId), targetWalletId, AccountOf(targetWalletId),
            amount, amount, date, isManualRate: false);
}
