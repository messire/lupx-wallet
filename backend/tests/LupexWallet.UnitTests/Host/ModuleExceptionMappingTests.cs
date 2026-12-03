using FluentAssertions;
using LupexWallet.Api;
using LupexWallet.Wallets.Domain;
using Xunit;

namespace LupexWallet.UnitTests.Host;

/// <summary>
/// Stage 2: Wallets errors raised by the account writes of IWalletBalanceGateway inside another module's command
/// (EnsureAccountAsync, ApplyAccountDeltaAsync) are answered like the Wallets endpoints answer them
/// (docs/api/api-design.md, «Ошибки вложенных команд»); "not found" stays unmapped (500).
/// </summary>
public sealed class ModuleExceptionMappingTests
{
    [Fact]
    public void WalletsValidationError_InNestedCommand_Is400WalletValidationError()
    {
        var problem = ModuleExceptionMapping.TryMap(new AccountCurrencyMismatchException());

        problem!.Status.Should().Be(400);
        problem.Type.Should().Be("https://lupexwallet/errors/wallet-validation-error");
    }

    [Fact]
    public void InactiveCurrencyOfANewAccount_InNestedCommand_Is400WalletValidationError()
    {
        var problem = ModuleExceptionMapping.TryMap(new CurrencyReferenceNotFoundException());

        problem!.Status.Should().Be(400);
        problem.Type.Should().Be("https://lupexwallet/errors/wallet-validation-error");
    }

    [Fact]
    public void AccountConflict_InNestedCommand_Is409WalletConflict()
    {
        var problem = ModuleExceptionMapping.TryMap(AccountIsLastException.ForLastActive());

        problem!.Status.Should().Be(409);
        problem.Type.Should().Be("https://lupexwallet/errors/wallet-conflict");
    }

    [Fact]
    public void AccountCurrencyExists_InNestedCommand_Is409WithItsOwnType()
    {
        var problem = ModuleExceptionMapping.TryMap(new AccountCurrencyExistsException());

        problem!.Status.Should().Be(409);
        problem.Type.Should().Be("https://lupexwallet/errors/account-currency-exists");
    }

    [Fact]
    public void WalletsNotFound_IsNotMapped()
    {
        ModuleExceptionMapping.TryMap(new WalletNotFoundException()).Should().BeNull();
        ModuleExceptionMapping.TryMap(new AccountNotFoundException()).Should().BeNull();
    }
}
