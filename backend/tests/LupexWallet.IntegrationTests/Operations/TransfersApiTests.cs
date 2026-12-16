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
    DateTimeOffset CreatedAt, bool IsDeleted, DateTimeOffset? DeletedAt, TransferFeeResponse? Fee = null,
    TransferMoneyResponse? TransferAmount = null, string? ConversionRate = null);
public sealed record TransferFeeResponse(string Mode, string Value, TransferMoneyResponse Amount);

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

    // ---- Issue #120: optional fee (ADR-0012 §3, ADR-0014 §3) ----

    private static DateOnly TodayDate => DateOnly.FromDateTime(DateTime.UtcNow);

    private Task<HttpResponseMessage> PostFeeTransferAsync(
        Guid sourceAccountId, Guid targetWalletId, object amount, object? fee, object? targetAmount = null, DateOnly? date = null,
        Guid? targetCurrencyId = null) =>
        Client.PostAsJsonAsync("/api/v1/transfers", new
        {
            SourceAccountId = sourceAccountId,
            TargetWalletId = targetWalletId,
            TargetCurrencyId = targetCurrencyId,
            Amount = amount,
            TargetAmount = targetAmount,
            Fee = fee,
            TransferDate = date ?? TodayDate,
        });

    private static async Task<TransferResponse> CreatedAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.Created, text);
        return System.Text.Json.JsonSerializer.Deserialize<TransferResponse>(
            text, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
    }

    private static decimal Dec(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);

    private async Task<long> CountAsync(string sql)
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)(await command.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task CreateTransfer_OldRequestShape_FeeNull_TransferAmountIsAmount_ConversionRateIsRate()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(500m, 0m);

        var body = await CreatedAsync(await PostFeeTransferAsync(source.Id, target.Id, "100", fee: null));

        body.Fee.Should().BeNull();
        body.TransferAmount!.Amount.Should().Be(body.Amount.Amount);
        body.Amount.Amount.Should().Be("100");
        body.ConversionRate.Should().Be(body.Rate);
        body.TargetAmount.Amount.Should().Be("100");
        body.IsManualRate.Should().BeFalse();
        var operation = await Client.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/v1/operations/{body.Id}");
        var info = operation.GetProperty("transfer");
        info.GetProperty("fee").ValueKind.Should().Be(System.Text.Json.JsonValueKind.Null);
        info.GetProperty("transferAmount").GetProperty("amount").GetString().Should().Be("100");
        operation.GetProperty("amount").GetProperty("amount").GetString().Should().Be("100");
        info.GetProperty("conversionRate").GetString().Should().Be(info.GetProperty("rate").GetString());
    }

    [Theory]
    [InlineData("Fixed", "2")]
    [InlineData("Percent", "2")]
    [InlineData("fixed", "2.00")]
    public async Task CreateTransfer_SameCurrencyFee2_Debits102Credits100_AndShowsTheFee(string mode, string value)
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(500m, 0m);

        var body = await CreatedAsync(await PostFeeTransferAsync(source.Id, target.Id, "100", new { Mode = mode, Value = value }));

        Dec(body.Amount.Amount).Should().Be(102m, "amount is the debit G = N + F");
        Dec(body.TransferAmount!.Amount).Should().Be(100m, "transferAmount is the amount of the request");
        Dec(body.TargetAmount.Amount).Should().Be(100m);
        body.Fee!.Mode.Should().Be(char.ToUpperInvariant(mode[0]) + mode[1..]);
        Dec(body.Fee.Value).Should().Be(Dec(value));
        Dec(body.Fee.Amount.Amount).Should().Be(2m);
        body.Fee.Amount.CurrencyId.Should().Be(body.Amount.CurrencyId, "the fee is in the source currency");
        Dec(body.ConversionRate!).Should().Be(1m);
        Dec(body.Rate).Should().Be(100m / 102m, "rate stays targetAmount / amount — the effective one");
        body.IsManualRate.Should().BeFalse();
        (await GetWalletBalanceAsync(source.Id)).Should().Be(398m);
        (await GetWalletBalanceAsync(target.Id)).Should().Be(100m);

        var reread = await Client.GetFromJsonAsync<TransferResponse>($"/api/v1/transfers/{body.Id}");
        reread!.Fee.Should().BeEquivalentTo(body.Fee);
        var operation = await Client.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/v1/operations/{body.Id}");
        operation.GetProperty("postings").GetArrayLength().Should().Be(2, "the fee is not a third posting");
        var info = operation.GetProperty("transfer");
        Dec(info.GetProperty("fee").GetProperty("amount").GetProperty("amount").GetString()!).Should().Be(2m);
        Dec(info.GetProperty("transferAmount").GetProperty("amount").GetString()!).Should().Be(100m);
        Dec(info.GetProperty("conversionRate").GetString()!).Should().Be(1m);
        Dec(operation.GetProperty("amount").GetProperty("amount").GetString()!).Should().Be(102m);
        operation.GetProperty("postings").EnumerateArray().Select(p => Dec(p.GetProperty("amount").GetProperty("amount").GetString()!))
            .Should().Equal(-102m, 100m);
        await Fixture.AssertWalletInvariantAsync(source.Id);
        await Fixture.AssertWalletInvariantAsync(target.Id);
    }

    [Fact]
    public async Task CreateTransfer_SameCurrency_Owner100Fee5_Debits105Credits100_AndZeroFeeIsNoFee()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(500m, 0m);

        // The owner's example (2026-12-16): transfer 100 USD with a fee of 5 USD — 105 leave the source, 100 arrive.
        var withFee = await CreatedAsync(await PostFeeTransferAsync(source.Id, target.Id, "100", new { Mode = "Fixed", Value = "5" }));
        var zero = await CreatedAsync(await PostFeeTransferAsync(source.Id, target.Id, "100", new { Mode = "Percent", Value = "0" }));

        Dec(withFee.Amount.Amount).Should().Be(105m);
        Dec(withFee.TargetAmount.Amount).Should().Be(100m);
        Dec(zero.Amount.Amount).Should().Be(100m);
        Dec(zero.TargetAmount.Amount).Should().Be(100m);
        zero.Fee.Should().BeNull("a zero fee is no fee");
        (await GetWalletBalanceAsync(source.Id)).Should().Be(500m - 105m - 100m);
        (await GetWalletBalanceAsync(target.Id)).Should().Be(200m);
        (await CountAsync($"SELECT count(*) FROM operations.transactions WHERE id = '{zero.Id}' AND fee_mode IS NULL AND fee_value IS NULL AND fee_amount IS NULL"))
            .Should().Be(1);
    }

    [Fact]
    public async Task CreateTransfer_Percent25Of9999_KeepsExactFeeAndDebit_AfterReload()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(500m, 0m);

        var body = await CreatedAsync(await PostFeeTransferAsync(source.Id, target.Id, "99.99", new { Mode = "Percent", Value = "2.5" }));

        body.Fee!.Amount.Amount.Should().Be("2.49975");
        body.Amount.Amount.Should().Be("102.48975");
        body.TransferAmount!.Amount.Should().Be("99.99");
        body.TargetAmount.Amount.Should().Be("99.99");

        // A new request scope reads it back from the database: not rounded to the currency digits.
        var reread = await Client.GetFromJsonAsync<TransferResponse>($"/api/v1/transfers/{body.Id}");
        reread!.Fee!.Amount.Amount.Should().Be("2.49975");
        reread.Fee.Value.Should().Be("2.5");
        reread.Amount.Amount.Should().Be("102.48975");
        reread.TransferAmount!.Amount.Should().Be("99.99");
        var operation = await Client.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/v1/operations/{body.Id}");
        operation.GetProperty("transfer").GetProperty("fee").GetProperty("amount").GetProperty("amount").GetString().Should().Be("2.49975");
        operation.GetProperty("transfer").GetProperty("transferAmount").GetProperty("amount").GetString().Should().Be("99.99");
        operation.GetProperty("amount").GetProperty("amount").GetString().Should().Be("102.48975");
        (await GetWalletBalanceAsync(source.Id)).Should().Be(500m - 102.48975m);
        (await GetWalletBalanceAsync(target.Id)).Should().Be(99.99m);
    }

    public static TheoryData<string, object> InvalidFees => new()
    {
        { "mode without value", new { Mode = "Fixed" } },
        { "value without mode", new { Value = "2" } },
        { "unknown mode", new { Mode = "Bank", Value = "2" } },
        { "numeric mode", new { Mode = "1", Value = "2" } },
        { "negative", new { Mode = "Fixed", Value = "-2" } },
        { "percent 100", new { Mode = "Percent", Value = "100" } },
        { "percent above 100", new { Mode = "Percent", Value = "150" } },
        { "not a number", new { Mode = "Fixed", Value = "abc" } },
        { "exponent", new { Mode = "Percent", Value = "1e1" } },
        { "too precise", new { Mode = "Percent", Value = "0.12345678901234567890123456789" } },
        { "overflow", new { Mode = "Fixed", Value = "79228162514264337593543950336" } },
        { "boolean", new { Mode = "Fixed", Value = true } },
    };

    [Theory]
    [MemberData(nameof(InvalidFees))]
    public async Task CreateTransfer_InvalidFee_Returns400TransferFeeInvalid_AndChangesNothing(string reason, object fee)
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(500m, 0m);
        var transactionsBefore = await CountAsync("SELECT count(*) FROM operations.transactions");

        var response = await PostFeeTransferAsync(source.Id, target.Id, "100", fee);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, reason);
        var problem = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        problem.GetProperty("type").GetString().Should().Be("https://lupexwallet/errors/transfer-fee-invalid", reason);
        (await GetWalletBalanceAsync(source.Id)).Should().Be(500m);
        (await GetWalletBalanceAsync(target.Id)).Should().Be(0m);
        (await CountAsync("SELECT count(*) FROM operations.transactions")).Should().Be(transactionsBefore);
    }

    [Fact]
    public async Task CreateTransfer_FeeValueAsJsonNumber_IsParsedExactly()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(500m, 0m);

        var response = await Client.PostAsync("/api/v1/transfers", new StringContent(
            "{\"sourceAccountId\":\"" + source.Id + "\",\"targetWalletId\":\"" + target.Id +
            "\",\"amount\":\"99.99\",\"transferDate\":\"" + TodayDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) +
            "\",\"fee\":{\"mode\":\"Percent\",\"value\":2.5}}",
            System.Text.Encoding.UTF8, "application/json"));
        var body = await CreatedAsync(response);

        body.Fee!.Amount.Amount.Should().Be("2.49975");
    }

    [Fact]
    public async Task CreateTransfer_SameCurrencyWrongTargetWithFee_Returns400_AndChangesNothing()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(500m, 0m);

        var response = await PostFeeTransferAsync(source.Id, target.Id, "100", new { Mode = "Fixed", Value = "2" }, targetAmount: "98");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await GetWalletBalanceAsync(source.Id)).Should().Be(500m);
        (await GetWalletBalanceAsync(target.Id)).Should().Be(0m);
    }

    /// <summary>
    /// Atomic rollback (issue #120): an error raised after the target account was created (К7) leaves no new account, no
    /// transaction, no posting and no audit entry.
    /// </summary>
    [Fact]
    public async Task CreateTransfer_ErrorAfterTheTargetAccountWasCreated_RollsEverythingBack()
    {
        await AuthenticateAsync();
        var currency = await Client.CreateCurrencyAsync("TRF" + Guid.NewGuid().ToString("N")[..5].ToUpperInvariant(), "Валюта А");
        var other = await Client.CreateCurrencyAsync("TRG" + Guid.NewGuid().ToString("N")[..5].ToUpperInvariant(), "Валюта Б");
        var source = await Client.CreateWalletAsync(500m, name: "Источник", currencyId: currency.Id);
        var target = await Client.CreateWalletAsync(0m, name: "Без валюты источника", currencyId: other.Id);
        var transactionsBefore = await CountAsync("SELECT count(*) FROM operations.transactions");
        var postingsBefore = await CountAsync("SELECT count(*) FROM operations.postings");
        var auditBefore = await CountAsync("SELECT count(*) FROM audit.audit_entries");

        // Same currency (the target wallet gets a new account of the source currency), but T ≠ N: the domain refuses
        // after the account was created inside the command.
        var response = await PostFeeTransferAsync(
            source.Id, target.Id, "100", new { Mode = "Percent", Value = "2.5" }, targetAmount: "97.5", targetCurrencyId: currency.Id);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync());
        var wallet = await Client.GetFromJsonAsync<WalletResponse>($"/api/v1/wallets/{target.Id}");
        wallet!.Accounts.Should().ContainSingle("no new account is left behind");
        (await CountAsync("SELECT count(*) FROM operations.transactions")).Should().Be(transactionsBefore);
        (await CountAsync("SELECT count(*) FROM operations.postings")).Should().Be(postingsBefore);
        (await CountAsync("SELECT count(*) FROM audit.audit_entries")).Should().Be(auditBefore);
        (await GetWalletBalanceAsync(source.Id)).Should().Be(500m);
    }

    [Fact]
    public async Task DeleteAndRestoreTransferWithFee_ReturnsTheFullDebit_AndRestoresOnce()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(500m, 0m);
        var body = await CreatedAsync(await PostFeeTransferAsync(source.Id, target.Id, "100", new { Mode = "Fixed", Value = "2" }));

        (await Client.DeleteAsync($"/api/v1/transfers/{body.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await GetWalletBalanceAsync(source.Id)).Should().Be(500m, "deletion returns the full debit G");
        (await GetWalletBalanceAsync(target.Id)).Should().Be(0m);
        (await Client.DeleteAsync($"/api/v1/transfers/{body.Id}")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await GetWalletBalanceAsync(source.Id)).Should().Be(500m);

        var restored = await Client.PostAsync($"/api/v1/transfers/{body.Id}/restore", null);
        restored.StatusCode.Should().Be(HttpStatusCode.OK);
        (await restored.Content.ReadFromJsonAsync<TransferResponse>())!.Fee!.Amount.Amount.Should().Be("2");
        (await Client.PostAsync($"/api/v1/transfers/{body.Id}/restore", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await GetWalletBalanceAsync(source.Id)).Should().Be(398m);
        (await GetWalletBalanceAsync(target.Id)).Should().Be(100m);
        await Fixture.AssertWalletInvariantAsync(source.Id);
        await Fixture.AssertWalletInvariantAsync(target.Id);
    }

    [Fact]
    public async Task BackdatedTransferWithFee_BeforeStatedBalances_KeepsTheStatedBalancesOfBothAccounts()
    {
        await AuthenticateAsync();
        var currency = await Client.CreateCurrencyAsync("TRF" + Guid.NewGuid().ToString("N")[..5].ToUpperInvariant(), "Тестовая валюта");
        var source = await Client.CreateWalletAsync(500m, TodayDate.AddDays(-20), "Источник", currencyId: currency.Id);
        var target = await Client.CreateWalletAsync(100m, TodayDate.AddDays(-20), "Назначение", currencyId: currency.Id);
        await Client.SetStatedBalanceAsync(source.Id, TodayDate.AddDays(-3), 400m);
        await Client.SetStatedBalanceAsync(target.Id, TodayDate.AddDays(-3), 100m);

        var body = await CreatedAsync(await PostFeeTransferAsync(
            source.Id, target.Id, "100", new { Mode = "Fixed", Value = "2" }, date: TodayDate.AddDays(-5)));

        (await GetWalletBalanceAsync(source.Id)).Should().Be(400m, "the stated balance after the transfer stays");
        (await GetWalletBalanceAsync(target.Id)).Should().Be(100m);
        await Fixture.AssertWalletInvariantAsync(source.Id);
        await Fixture.AssertWalletInvariantAsync(target.Id);

        (await Client.DeleteAsync($"/api/v1/transfers/{body.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await GetWalletBalanceAsync(source.Id)).Should().Be(400m);
        (await GetWalletBalanceAsync(target.Id)).Should().Be(100m);
        await Fixture.AssertWalletInvariantAsync(source.Id);
        await Fixture.AssertWalletInvariantAsync(target.Id);
    }

    [Fact]
    public async Task TransferWithFee_WithinOneWallet_IsOneOperationOnBothAccounts()
    {
        await AuthenticateAsync();
        var world = await LupexWallet.IntegrationTests.MultiCurrency.MultiCurrencyWorld.CreateAsync(Client, Fixture);
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 200m), (world.Usd, 0m));

        var response = await world.PostTransferAsync(
            wallet.Account(world.Eur).Id, 100m, targetAccountId: wallet.Account(world.Usd).Id, fee: new { Mode = "Fixed", Value = "2" });
        var body = await CreatedAsync(response);

        Dec(body.Amount.Amount).Should().Be(102m);
        Dec(body.TargetAmount.Amount).Should().Be(100m * 1.25m, "the fee does not change T");
        var page = await Client.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/v1/operations?walletId={wallet.Id}");
        page.GetProperty("data").EnumerateArray().Count(o => o.GetProperty("id").GetGuid() == body.Id).Should().Be(1, "no second row");
        var after = await world.GetWalletAsync(wallet.Id);
        after.Balance(world.Eur).Should().Be(98m);
        after.Balance(world.Usd).Should().Be(125m);
    }

    [Fact]
    public async Task TransferWithFee_TotalAmount_FallsByTheFeeOnly_WhenBothWalletsAreIncluded()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(500m, 100m);
        var before = await Client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/reporting/total-amount");

        await CreatedAsync(await PostFeeTransferAsync(source.Id, target.Id, "100", new { Mode = "Fixed", Value = "2" }));

        var after = await Client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/reporting/total-amount");
        static decimal Actual(System.Text.Json.JsonElement e) => Dec(e.GetProperty("actualAmount").GetProperty("amount").GetString()!);
        (Actual(before) - Actual(after)).Should().Be(2m, "the fee leaves the total exactly once");
    }

    [Fact]
    public async Task CreateTransfer_DebitNotRepresentable_Returns400_AndChangesNothing()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(500m, 0m);
        var transactionsBefore = await CountAsync("SELECT count(*) FROM operations.transactions");

        // G = N + F does not fit a decimal exactly: a validation error, not a 500 and not a rounded debit.
        var response = await PostFeeTransferAsync(source.Id, target.Id, "79228162514264337593543950335", new { Mode = "Fixed", Value = "0.5" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync());
        (await CountAsync("SELECT count(*) FROM operations.transactions")).Should().Be(transactionsBefore);
        (await GetWalletBalanceAsync(source.Id)).Should().Be(500m);
    }

    // ---- Review #120 R2: amount / targetAmount are parsed exactly, like fee.value ----

    private Task<HttpResponseMessage> PostRawTransferAsync(Guid sourceAccountId, Guid targetWalletId, string amountJson, string? extra = null) =>
        Client.PostAsync("/api/v1/transfers", new StringContent(
            "{\"sourceAccountId\":\"" + sourceAccountId + "\",\"targetWalletId\":\"" + targetWalletId +
            "\",\"amount\":" + amountJson + ",\"transferDate\":\"" + TodayDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) +
            "\"" + (extra ?? string.Empty) + "}",
            System.Text.Encoding.UTF8, "application/json"));

    public static TheoryData<string, string> NotRepresentableAmounts => new()
    {
        { "string, 29 fraction digits", "\"100.0000000000000000000000000001\"" },
        { "number, 29 fraction digits", "100.0000000000000000000000000001" },
        { "too small for decimal", "\"0.00000000000000000000000000001\"" },
        { "31 significant digits", "\"1.234567890123456789012345678912\"" },
        { "too large", "\"79228162514264337593543950336\"" },
        { "not a number", "\"abc\"" },
        { "boolean", "true" },
        { "null", "null" },
    };

    [Theory]
    [MemberData(nameof(NotRepresentableAmounts))]
    public async Task CreateTransfer_AmountNotRepresentableExactly_Returns400_InsteadOfRounding(string reason, string amountJson)
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(500m, 0m);
        var transactionsBefore = await CountAsync("SELECT count(*) FROM operations.transactions");

        var response = await PostRawTransferAsync(source.Id, target.Id, amountJson, ",\"fee\":{\"mode\":\"Fixed\",\"value\":\"1\"}");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, reason);
        var problem = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        problem.GetProperty("type").GetString().Should().Be("https://lupexwallet/errors/operation-validation-error", reason);
        (await CountAsync("SELECT count(*) FROM operations.transactions")).Should().Be(transactionsBefore);
        (await GetWalletBalanceAsync(source.Id)).Should().Be(500m);
    }

    [Theory]
    [InlineData("\"100.00\"", "100.00")]
    [InlineData("100", "100")]
    [InlineData("100.50", "100.50")]
    [InlineData("1e2", "100")]
    [InlineData("\"1.005E+2\"", "100.5")]
    [InlineData("\"0.0000000000000000000000000001\"", "0.0000000000000000000000000001")]
    public async Task CreateTransfer_OrdinaryAmounts_WithoutFee_AreAcceptedAsBefore(string amountJson, string expected)
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(500m, 0m);

        var body = await CreatedAsync(await PostRawTransferAsync(source.Id, target.Id, amountJson));

        body.Amount.Amount.Should().Be(expected);
        body.TransferAmount!.Amount.Should().Be(expected);
        body.Fee.Should().BeNull();
    }

    [Fact]
    public async Task CreateTransfer_TargetAmountNotRepresentableExactly_Returns400()
    {
        await AuthenticateAsync();
        var (source, target) = await CreateWalletPairAsync(500m, 0m);

        var response = await PostFeeTransferAsync(source.Id, target.Id, "100", fee: null, targetAmount: "100.0000000000000000000000000001");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        problem.GetProperty("detail").GetString().Should().Contain("targetAmount");
        (await GetWalletBalanceAsync(source.Id)).Should().Be(500m);
    }
}
