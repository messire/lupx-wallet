using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using Xunit;

namespace LupexWallet.IntegrationTests.Operations;

// DTO для десериализации ответов Transfers API (docs/api/openapi.yaml).
public sealed record TransferMoneyResponse(string Amount, Guid CurrencyId);
public sealed record TransferResponse(
    Guid Id, Guid SourceWalletId, Guid TargetWalletId, Guid SourceAccountId, Guid TargetAccountId,
    TransferMoneyResponse Amount, TransferMoneyResponse TargetAmount, string Rate, bool IsManualRate, DateOnly TransferDate,
    DateTimeOffset CreatedAt, bool IsDeleted, DateTimeOffset? DeletedAt);

/// <summary>
/// Transfers API (docs/api/openapi.yaml, тег Transfers) — UC-16, ADR-0014 §3: перевод — одна транзакция вида Transfer с
/// двумя проводками; создаётся, удаляется и восстанавливается целиком (в том числе через /operations/{id}), не
/// редактируется; удаление реверсирует обе проводки.
/// </summary>
public sealed class TransfersApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private async Task<decimal> GetWalletBalanceAsync(Guid walletId)
    {
        var response = await Client.GetAsync($"/api/v1/wallets/{walletId}");
        response.EnsureSuccessStatusCode();
        var wallet = await response.Content.ReadFromJsonAsync<WalletResponse>();
        return decimal.Parse(wallet!.CurrentBalance.Amount, CultureInfo.InvariantCulture);
    }

    private async Task<(WalletResponse Source, WalletResponse Target)> CreateWalletPairAsync(decimal sourceBalance, decimal targetBalance)
    {
        var currency = await Client.CreateCurrencyAsync("TRF" + Guid.NewGuid().ToString("N")[..5].ToUpperInvariant(), "Тестовая валюта");
        var walletType = await Client.CreateWalletTypeAsync();
        var source = await Client.CreateWalletAsync(sourceBalance, name: "Источник", walletTypeId: walletType.Id, currencyId: currency.Id);
        var target = await Client.CreateWalletAsync(targetBalance, name: "Назначение", walletTypeId: walletType.Id, currencyId: currency.Id);
        // Тип операции для перевода не нужен (ADR-0014 §3).
        return (source, target);
    }

    [Fact]
    public async Task CreateTransfer_MovesAmountAtomicallyBetweenWallets()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(sourceBalance: 500m, targetBalance: 100m);

        var response = await Client.PostAsJsonAsync("/api/v1/transfers", new
        {
            SourceAccountId = source.Id,
            TargetWalletId = target.Id,
            Amount = 150m,
            TransferDate = DateOnly.FromDateTime(DateTime.UtcNow),
        });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<TransferResponse>();
        body!.Amount.Amount.Should().Be("150");

        (await GetWalletBalanceAsync(source.Id)).Should().Be(350m);
        (await GetWalletBalanceAsync(target.Id)).Should().Be(250m);
    }

    [Fact]
    public async Task CreateTransfer_SameAccount_ReturnsConflict()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(100m);

        await Client.CreateOperationTypeIdAsync("Transfer");

        var response = await Client.PostAsJsonAsync("/api/v1/transfers", new
        {
            SourceAccountId = wallet.Id,
            TargetAccountId = wallet.Id,
            Amount = 10m,
            TransferDate = DateOnly.FromDateTime(DateTime.UtcNow),
        });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task CreateTransfer_DifferentCurrenciesWithoutRateAndTargetAmount_ReturnsRateRequired()
    {
        // ADR-0012 М2 cancels Q9: different currencies are no longer a conflict; without a rate the client must send targetAmount.
        await AuthenticateAsync();
        var walletType = await Client.CreateWalletTypeAsync();
        var currencyA = await Client.CreateCurrencyAsync("AAA", "Валюта A");
        var currencyB = await Client.CreateCurrencyAsync("BBB", "Валюта B");
        var source = await Client.CreateWalletAsync(100m, walletTypeId: walletType.Id, currencyId: currencyA.Id);
        var target = await Client.CreateWalletAsync(100m, walletTypeId: walletType.Id, currencyId: currencyB.Id);
        await Client.CreateOperationTypeIdAsync("Transfer");

        var response = await Client.PostAsJsonAsync("/api/v1/transfers", new
        {
            SourceAccountId = source.Id,
            TargetAccountId = target.Id,
            Amount = 10m,
            TransferDate = DateOnly.FromDateTime(DateTime.UtcNow),
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("https://lupexwallet/errors/rate-required");
        (await GetWalletBalanceAsync(source.Id)).Should().Be(100m);
    }

    [Fact]
    public async Task CreateTransfer_DifferentCurrenciesWithTargetAmount_CreditsItAndReportsTheRate()
    {
        await AuthenticateAsync();
        var walletType = await Client.CreateWalletTypeAsync();
        var currencyA = await Client.CreateCurrencyAsync("AAB", "Валюта A");
        var currencyB = await Client.CreateCurrencyAsync("BBC", "Валюта B");
        var source = await Client.CreateWalletAsync(100m, walletTypeId: walletType.Id, currencyId: currencyA.Id);
        var target = await Client.CreateWalletAsync(100m, walletTypeId: walletType.Id, currencyId: currencyB.Id);
        await Client.CreateOperationTypeIdAsync("Transfer");

        var response = await Client.PostAsJsonAsync("/api/v1/transfers", new
        {
            SourceAccountId = source.Id,
            TargetAccountId = target.Id,
            Amount = 10m,
            TargetAmount = 12.5m,
            TransferDate = DateOnly.FromDateTime(DateTime.UtcNow),
        });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<TransferResponse>();
        body!.SourceAccountId.Should().Be(source.Id, "the account of a migrated wallet has the wallet's id");
        body.TargetAccountId.Should().Be(target.Id);
        body.TargetAmount.Amount.Should().Be("12.5");
        body.TargetAmount.CurrencyId.Should().Be(currencyB.Id);
        body.Rate.Should().Be("1.25");
        body.IsManualRate.Should().BeTrue("there is no rate for the pair: the credited amount is the user's");
        (await GetWalletBalanceAsync(source.Id)).Should().Be(90m);
        (await GetWalletBalanceAsync(target.Id)).Should().Be(112.5m);
    }

    [Fact]
    public async Task UpdateOperation_Transfer_ReturnsConflict()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(sourceBalance: 500m, targetBalance: 0m);
        var transferResponse = await Client.PostAsJsonAsync("/api/v1/transfers", new
        {
            SourceAccountId = source.Id,
            TargetWalletId = target.Id,
            Amount = 100m,
            TransferDate = DateOnly.FromDateTime(DateTime.UtcNow),
        });
        var transfer = (await transferResponse.Content.ReadFromJsonAsync<TransferResponse>())!;
        var incomeTypeId = await Client.CreateOperationTypeIdAsync("Income");

        // Перевод не редактируется: удалите его и создайте заново (ADR-0014 §3) — 409 раньше остальных проверок.
        var updateResponse = await Client.PatchAsJsonAsync($"/api/v1/operations/{transfer.Id}", new
        {
            WalletId = source.Id,
            OperationTypeId = incomeTypeId,
            Amount = 999m,
            OperationDate = DateOnly.FromDateTime(DateTime.UtcNow),
            AdjustmentMode = (string?)null,
        });

        updateResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await updateResponse.Content.ReadAsStringAsync()).Should().Contain("Перевод не редактируется");
        (await GetWalletBalanceAsync(source.Id)).Should().Be(400m);
    }

    [Fact]
    public async Task UpdateOperation_Transfer_ChangingWallet_ReturnsConflict()
    {
        // Перенос перевода на другой кошелёк через /operations — тоже правка: 409 (ADR-0014 §3).
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(sourceBalance: 500m, targetBalance: 0m);
        var otherWallet = await Client.CreateWalletAsync(initialBalanceAmount: 0m, currencyId: source.CurrencyId);
        var transferResponse = await Client.PostAsJsonAsync("/api/v1/transfers", new
        {
            SourceAccountId = source.Id,
            TargetWalletId = target.Id,
            Amount = 100m,
            TransferDate = DateOnly.FromDateTime(DateTime.UtcNow),
        });
        var transfer = (await transferResponse.Content.ReadFromJsonAsync<TransferResponse>())!;
        var incomeTypeId = await Client.CreateOperationTypeIdAsync("Income");

        var updateResponse = await Client.PatchAsJsonAsync($"/api/v1/operations/{transfer.Id}", new
        {
            WalletId = otherWallet.Id,
            OperationTypeId = incomeTypeId,
            Amount = 100m,
            OperationDate = DateOnly.FromDateTime(DateTime.UtcNow),
            AdjustmentMode = (string?)null,
        });

        updateResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task DeleteOperation_Transfer_DeletesItAsAWhole()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(sourceBalance: 500m, targetBalance: 0m);
        var transfer = await CreateTransferAsync(source.Id, target.Id, 100m, Today);

        var deleteResponse = await Client.DeleteAsync($"/api/v1/operations/{transfer.Id}");

        deleteResponse.StatusCode.Should().Be(HttpStatusCode.NoContent, "DELETE /operations/{id} of a transfer = DELETE /transfers/{id}");
        (await GetTransferAsync(transfer.Id)).IsDeleted.Should().BeTrue();
        (await GetWalletBalanceAsync(source.Id)).Should().Be(500m);
        (await GetWalletBalanceAsync(target.Id)).Should().Be(0m);
    }

    [Fact]
    public async Task DeleteTransfer_ReversesBothPostingsAndSoftDeletesTransfer()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(sourceBalance: 500m, targetBalance: 100m);
        var transferResponse = await Client.PostAsJsonAsync("/api/v1/transfers", new
        {
            SourceAccountId = source.Id,
            TargetWalletId = target.Id,
            Amount = 150m,
            TransferDate = DateOnly.FromDateTime(DateTime.UtcNow),
        });
        var transfer = (await transferResponse.Content.ReadFromJsonAsync<TransferResponse>())!;

        var deleteResponse = await Client.DeleteAsync($"/api/v1/transfers/{transfer.Id}");

        deleteResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await GetWalletBalanceAsync(source.Id)).Should().Be(500m);
        (await GetWalletBalanceAsync(target.Id)).Should().Be(100m);

        var getOperation = await Client.GetAsync($"/api/v1/operations/{transfer.Id}");
        getOperation.StatusCode.Should().Be(HttpStatusCode.OK, "удаление перевода мягкое — транзакция с проводками остаётся");
        var asOperation = (await getOperation.Content.ReadFromJsonAsync<OperationResponse>())!;
        asOperation.IsDeleted.Should().BeTrue();
        asOperation.Kind.Should().Be("Transfer");
        asOperation.Postings.Select(p => p.Role).Should().Equal("TransferSource", "TransferTarget");
    }

    [Fact]
    public async Task DeleteTransfer_DatedBeforeToday_ReturnsNoContentAndMarksDeleted()
    {
        // ADR-0002, §3: прежнее правило «граница — сегодня» отменено, удаление допустимо с любой датой.
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(sourceBalance: 500m, targetBalance: 100m);
        var yesterday = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1);
        var transferResponse = await Client.PostAsJsonAsync("/api/v1/transfers", new
        {
            SourceAccountId = source.Id,
            TargetWalletId = target.Id,
            Amount = 150m,
            TransferDate = yesterday,
        });
        var transfer = (await transferResponse.Content.ReadFromJsonAsync<TransferResponse>())!;

        var deleteResponse = await Client.DeleteAsync($"/api/v1/transfers/{transfer.Id}");

        deleteResponse.StatusCode.Should().Be(HttpStatusCode.NoContent, "удаление допустимо с любой датой (ADR-0002, §3)");
        var getResponse = await Client.GetAsync($"/api/v1/transfers/{transfer.Id}");
        var deleted = (await getResponse.Content.ReadFromJsonAsync<TransferResponse>())!;
        deleted.IsDeleted.Should().BeTrue();
        deleted.DeletedAt.Should().NotBeNull();
    }

    // ---- Soft delete / restore of a transfer as a whole (ADR-0002, §3) ----

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    /// <param name="sourceId">The source wallet: its first account has the wallet's id.</param>
    private async Task<TransferResponse> CreateTransferAsync(Guid sourceId, Guid targetId, decimal amount, DateOnly date)
    {
        var response = await Client.PostAsJsonAsync("/api/v1/transfers", new
        {
            SourceAccountId = sourceId,
            TargetWalletId = targetId,
            Amount = amount,
            TransferDate = date,
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TransferResponse>())!;
    }

    private async Task<TransferResponse> GetTransferAsync(Guid id)
    {
        var response = await Client.GetAsync($"/api/v1/transfers/{id}");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<TransferResponse>())!;
    }

    private async Task<OperationResponse> GetOperationAsync(Guid id)
    {
        var response = await Client.GetAsync($"/api/v1/operations/{id}");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<OperationResponse>())!;
    }

    [Fact]
    public async Task DeleteTransfer_PastDate_MarksTheTransactionDeletedAndRevertsBothBalances()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(sourceBalance: 500m, targetBalance: 100m);
        var transfer = await CreateTransferAsync(source.Id, target.Id, 150m, Today.AddDays(-4));

        var response = await Client.DeleteAsync($"/api/v1/transfers/{transfer.Id}");

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var deletedTransfer = await GetTransferAsync(transfer.Id);
        var asOperation = await GetOperationAsync(transfer.Id);
        deletedTransfer.IsDeleted.Should().BeTrue();
        deletedTransfer.DeletedAt.Should().NotBeNull();
        asOperation.IsDeleted.Should().BeTrue();
        asOperation.DeletedAt.Should().Be(deletedTransfer.DeletedAt, "one transaction, one deletion moment");
        (await GetWalletBalanceAsync(source.Id)).Should().Be(500m);
        (await GetWalletBalanceAsync(target.Id)).Should().Be(100m);
    }

    [Fact]
    public async Task RestoreTransfer_Deleted_ReturnsOkAndRestoresBothBalances()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(sourceBalance: 500m, targetBalance: 100m);
        var transfer = await CreateTransferAsync(source.Id, target.Id, 150m, Today.AddDays(-4));
        await Client.DeleteAsync($"/api/v1/transfers/{transfer.Id}");

        var response = await Client.PostAsync($"/api/v1/transfers/{transfer.Id}/restore", null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var restored = (await response.Content.ReadFromJsonAsync<TransferResponse>())!;
        restored.Id.Should().Be(transfer.Id);
        restored.IsDeleted.Should().BeFalse();
        restored.DeletedAt.Should().BeNull();
        (await GetOperationAsync(transfer.Id)).IsDeleted.Should().BeFalse();
        (await GetWalletBalanceAsync(source.Id)).Should().Be(350m);
        (await GetWalletBalanceAsync(target.Id)).Should().Be(250m);
    }

    [Fact]
    public async Task DeleteTransfer_AlreadyDeleted_ReturnsConflictAndDoesNotReverseTwice()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(sourceBalance: 500m, targetBalance: 100m);
        var transfer = await CreateTransferAsync(source.Id, target.Id, 150m, Today);
        await Client.DeleteAsync($"/api/v1/transfers/{transfer.Id}");
        var deletedAt = (await GetTransferAsync(transfer.Id)).DeletedAt;

        var response = await Client.DeleteAsync($"/api/v1/transfers/{transfer.Id}");

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await GetWalletBalanceAsync(source.Id)).Should().Be(500m);
        (await GetWalletBalanceAsync(target.Id)).Should().Be(100m);
        (await GetTransferAsync(transfer.Id)).DeletedAt.Should().Be(deletedAt);
    }

    [Fact]
    public async Task RestoreTransfer_NotDeleted_ReturnsConflictAndDoesNotApplyTwice()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(sourceBalance: 500m, targetBalance: 100m);
        var transfer = await CreateTransferAsync(source.Id, target.Id, 150m, Today);

        var response = await Client.PostAsync($"/api/v1/transfers/{transfer.Id}/restore", null);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await GetWalletBalanceAsync(source.Id)).Should().Be(350m);
        (await GetWalletBalanceAsync(target.Id)).Should().Be(250m);
    }

    [Fact]
    public async Task RestoreTransfer_UnknownId_ReturnsNotFound()
    {
        await AuthenticateAsync();

        var response = await Client.PostAsync($"/api/v1/transfers/{Guid.NewGuid()}/restore", null);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task RestoreViaOperations_DeletedTransfer_RestoresItAsAWhole()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(sourceBalance: 500m, targetBalance: 100m);
        var transfer = await CreateTransferAsync(source.Id, target.Id, 150m, Today.AddDays(-2));
        await Client.DeleteAsync($"/api/v1/transfers/{transfer.Id}");

        var restore = await Client.PostAsync($"/api/v1/operations/{transfer.Id}/restore", null);

        restore.StatusCode.Should().Be(HttpStatusCode.OK);
        (await restore.Content.ReadFromJsonAsync<OperationResponse>())!.Kind.Should().Be("Transfer");
        (await GetTransferAsync(transfer.Id)).IsDeleted.Should().BeFalse();
        (await GetWalletBalanceAsync(source.Id)).Should().Be(350m);
        (await GetWalletBalanceAsync(target.Id)).Should().Be(250m);
    }

    [Fact]
    public async Task RestoreViaOperations_ActiveTransfer_ReturnsConflict()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(sourceBalance: 500m, targetBalance: 100m);
        var transfer = await CreateTransferAsync(source.Id, target.Id, 150m, Today);

        var response = await Client.PostAsync($"/api/v1/operations/{transfer.Id}/restore", null);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task UpdateViaOperations_DeletedTransfer_ReturnsConflict()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(sourceBalance: 500m, targetBalance: 100m);
        var transfer = await CreateTransferAsync(source.Id, target.Id, 150m, Today);
        await Client.DeleteAsync($"/api/v1/transfers/{transfer.Id}");
        var incomeTypeId = await Client.CreateOperationTypeIdAsync("Income");

        var response = await Client.PatchAsJsonAsync($"/api/v1/operations/{transfer.Id}", new
        {
            WalletId = source.Id,
            OperationTypeId = incomeTypeId,
            Amount = 1m,
            OperationDate = Today,
            AdjustmentMode = (string?)null,
        });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await GetWalletBalanceAsync(source.Id)).Should().Be(500m);
    }

    [Fact]
    public async Task OperationsOfKindTransfer_AreListedOnBothWallets_AndAreNotFoundAsAnotherKindUnderTransfers()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(sourceBalance: 500m, targetBalance: 100m);
        var transfer = await CreateTransferAsync(source.Id, target.Id, 150m, Today);
        var incomeTypeId = await Client.CreateOperationTypeIdAsync("Income");
        var incomeId = await Client.CreateOperationReturningIdAsync(source.Id, incomeTypeId, 5m, Today);

        (await Client.ListOperationsAsync(source.Id)).Should().Contain(o => o.Id == transfer.Id && o.Kind == "Transfer");
        (await Client.ListOperationsAsync(target.Id)).Should().Contain(o => o.Id == transfer.Id);
        (await Client.ListOperationsAsync(source.Id, extraQuery: "&kind=Transfer")).Select(o => o.Id).Should().Equal(transfer.Id);
        (await Client.GetAsync($"/api/v1/transfers/{incomeId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Client.DeleteAsync($"/api/v1/transfers/{incomeId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ListTransfers_IncludesDeletedTransferWithIsDeletedFlag()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(sourceBalance: 500m, targetBalance: 100m);
        var kept = await CreateTransferAsync(source.Id, target.Id, 10m, Today.AddDays(-2));
        var removed = await CreateTransferAsync(source.Id, target.Id, 20m, Today.AddDays(-1));
        var idsBefore = (await ListTransfersAsync()).Select(t => t.Id).ToList();
        await Client.DeleteAsync($"/api/v1/transfers/{removed.Id}");

        var after = await ListTransfersAsync();

        after.Select(t => t.Id).Should().Equal(idsBefore, "deleted transfers are not hidden and keep their place");
        after.Single(t => t.Id == removed.Id).IsDeleted.Should().BeTrue();
        after.Single(t => t.Id == removed.Id).DeletedAt.Should().NotBeNull();
        after.Single(t => t.Id == kept.Id).IsDeleted.Should().BeFalse();
    }

    [Fact]
    public async Task ListTransfers_IsSortedNewestFirstAcrossPages()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(sourceBalance: 500m, targetBalance: 100m);
        var older = await CreateTransferAsync(source.Id, target.Id, 10m, Today.AddDays(-3));
        var newest = await CreateTransferAsync(source.Id, target.Id, 20m, Today.AddDays(-1));
        var middle = await CreateTransferAsync(source.Id, target.Id, 30m, Today.AddDays(-2));

        var collected = new List<TransferResponse>();
        string? cursor = null;
        do
        {
            var url = $"/api/v1/transfers?walletId={source.Id}&limit=1" + (cursor is null ? "" : $"&cursor={Uri.EscapeDataString(cursor)}");
            var page = (await (await Client.GetAsync(url)).Content.ReadFromJsonAsync<TransferPageResponse>())!;
            collected.AddRange(page.Data);
            cursor = page.Pagination.HasMore ? page.Pagination.NextCursor : null;
        }
        while (cursor is not null);

        collected.Select(t => t.Id).Should().Equal([newest.Id, middle.Id, older.Id], "newest first, no gaps or duplicates between pages");
    }

    private async Task<IReadOnlyList<TransferResponse>> ListTransfersAsync()
    {
        var response = await Client.GetAsync("/api/v1/transfers?limit=100");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<TransferPageResponse>())!.Data;
    }

    private sealed record TransferPageMeta(string? NextCursor, bool HasMore);
    private sealed record TransferPageResponse(IReadOnlyList<TransferResponse> Data, TransferPageMeta Pagination);

    [Fact]
    public async Task DeleteTransfer_UnknownId_ReturnsNotFound()
    {
        await AuthenticateAsync();

        var response = await Client.DeleteAsync($"/api/v1/transfers/{Guid.NewGuid()}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CreateTransfer_WithoutAnyOperationTypes_Succeeds()
    {
        // A transfer has no operation type (ADR-0014 §3): nothing in the reference data is needed.
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(sourceBalance: 100m, targetBalance: 0m);

        var response = await Client.PostAsJsonAsync("/api/v1/transfers", new
        {
            SourceAccountId = source.Id,
            TargetWalletId = target.Id,
            Amount = 40m,
            TransferDate = DateOnly.FromDateTime(DateTime.UtcNow),
        });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        (await GetWalletBalanceAsync(target.Id)).Should().Be(40m);
    }

    [Fact]
    public async Task CreateTransfer_WithoutSourceAccount_Returns400AccountRequired()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(sourceBalance: 100m, targetBalance: 0m);

        var response = await Client.PostAsJsonAsync("/api/v1/transfers", new
        {
            SourceWalletId = source.Id,
            TargetWalletId = target.Id,
            Amount = 40m,
            TransferDate = DateOnly.FromDateTime(DateTime.UtcNow),
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await GetWalletBalanceAsync(source.Id)).Should().Be(100m);
    }
}
