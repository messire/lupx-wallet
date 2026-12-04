using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using LupexWallet.IntegrationTests.Infrastructure;

namespace LupexWallet.IntegrationTests.Funds;

/// <summary>Stage 2 (ADR-0012 М8): AccountId, ManualRate and ConvertedAmount (in the fund currency) were added.</summary>
public sealed record FundSpendingResponse(
    Guid OperationId,
    Guid WalletId,
    MoneyResponse Amount,
    DateOnly SpendingDate,
    bool IsCounted,
    Guid AccountId = default,
    string? ManualRate = null,
    MoneyResponse? ConvertedAmount = null);

/// <summary>Stage 2 (ADR-0012 М3): the amount is in the account currency; ConvertedAmount — in the fund currency, null without a rate.</summary>
public sealed record FundAllocationResponse(
    Guid WalletId, MoneyResponse Amount, MoneyResponse Deficit, Guid AccountId = default, MoneyResponse? ConvertedAmount = null);

/// <summary>Fund as in docs/api/openapi.yaml (schema Fund) after debts were merged into funds (ADR-0010 B13).</summary>
public sealed record FundResponse(
    Guid Id,
    string Name,
    Guid CurrencyId,
    MoneyResponse TargetAmount,
    MoneyResponse Reserved,
    MoneyResponse Spent,
    string Progress,
    MoneyResponse Remaining,
    MoneyResponse ToReserve,
    MoneyResponse Deficit,
    bool IsReached,
    string? CreditorName,
    DateOnly? StartDate,
    Guid? LinkedLoanId,
    string Status,
    bool HasAllocationHistory,
    bool HasSpendings,
    List<FundAllocationResponse> Allocations,
    List<FundSpendingResponse> Spendings,
    DateTimeOffset? ClosedAt,
    DateOnly? RatesAsOfDate = null,
    List<Guid>? MissingRateCurrencyIds = null);

/// <summary>Arrange helpers for fund spendings (POST /funds/{id}/spendings).</summary>
public static class FundsTestHelpers
{
    public static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    public static async Task<FundResponse> CreateFundAsync(
        this HttpClient client, Guid currencyId, decimal target, string name = "Долг", string? creditorName = null,
        DateOnly? startDate = null, Guid? linkedLoanId = null)
    {
        var response = await client.PostAsJsonAsync("/api/v1/funds", new
        {
            Name = name,
            TargetAmount = target.ToString(CultureInfo.InvariantCulture),
            CurrencyId = currencyId,
            CreditorName = creditorName,
            StartDate = startDate,
            LinkedLoanId = linkedLoanId,
        });
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        }

        return (await response.Content.ReadFromJsonAsync<FundResponse>())!;
    }

    public static Task<HttpResponseMessage> SpendAsync(
        this HttpClient client, Guid fundId, Guid walletId, Guid operationTypeId, decimal amount, DateOnly? date = null) =>
        client.PostAsJsonAsync($"/api/v1/funds/{fundId}/spendings", new
        {
            WalletId = walletId,
            OperationTypeId = operationTypeId,
            Amount = amount.ToString(CultureInfo.InvariantCulture),
            SpendingDate = date ?? Today,
        });

    /// <summary>
    /// Reserves on the only account of the wallet: the request needs the account (issue #46, Р3 — the deprecated
    /// walletId form is removed), so the helper reads it from GET /wallets/{id}.
    /// </summary>
    public static async Task ReserveFundAsync(this HttpClient client, Guid fundId, Guid walletId, decimal amount)
    {
        var accountId = await client.SingleAccountIdAsync(walletId);
        var response = await client.PostAsJsonAsync(
            $"/api/v1/funds/{fundId}/reserve", new { AccountId = accountId, Amount = amount.ToString(CultureInfo.InvariantCulture) });
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        }
    }

    /// <summary>The id of the wallet's only account (GET /wallets/{id}, field accounts).</summary>
    public static async Task<Guid> SingleAccountIdAsync(this HttpClient client, Guid walletId)
    {
        using var wallet = JsonDocument.Parse(await client.GetStringAsync($"/api/v1/wallets/{walletId}"));
        return wallet.RootElement.GetProperty("accounts").EnumerateArray().Single().GetProperty("id").GetGuid();
    }

    public static async Task<FundResponse> GetFundAsync(this HttpClient client, Guid fundId) =>
        (await client.GetFromJsonAsync<FundResponse>($"/api/v1/funds/{fundId}"))!;
}
