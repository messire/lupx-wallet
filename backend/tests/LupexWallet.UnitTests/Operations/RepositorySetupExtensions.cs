using LupexWallet.Operations.Application;
using LupexWallet.Operations.Domain;
using NSubstitute;

namespace LupexWallet.UnitTests.Operations;

/// <summary>
/// Handlers first look up the wallets of a transaction without tracking (to take the wallet locks) and
/// only then load the aggregate; these helpers set up both reads for a mocked repository.
/// </summary>
internal static class RepositorySetupExtensions
{
    public static void Found(this IOperationRepository repository, Operation operation)
    {
        repository.FindWalletIdsAsync(operation.Id, Arg.Any<CancellationToken>()).Returns(operation.WalletIds);
        repository.GetByIdAsync(operation.Id, Arg.Any<CancellationToken>()).Returns(operation);
    }
}
