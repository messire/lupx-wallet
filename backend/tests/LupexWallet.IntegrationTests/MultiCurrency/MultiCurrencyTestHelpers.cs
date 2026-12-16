using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using Npgsql;

namespace LupexWallet.IntegrationTests.MultiCurrency;

public sealed record McMoney(string Amount, Guid CurrencyId)
{
    public decimal Value => decimal.Parse(Amount, CultureInfo.InvariantCulture);
}

public sealed record McAccount(
    Guid Id, Guid WalletId, Guid CurrencyId, McMoney InitialBalance, McMoney CurrentBalance, DateOnly AccountingStartDate,
    bool HasHistory, bool IsArchived);

public sealed record McWallet(
    Guid Id, Guid WalletTypeId, Guid DisplayCurrencyId, McMoney CurrentBalance, DateOnly? BalanceRatesAsOfDate,
    List<Guid> ExcludedAccountIds, List<McAccount> Accounts, bool IsPrimary)
{
    public McAccount Account(Guid currencyId) => Accounts.Single(a => a.CurrencyId == currencyId);

    public decimal Balance(Guid currencyId) => Account(currencyId).CurrentBalance.Value;
}

public sealed record McPart(Guid AccountId, McMoney Amount, McMoney CoveredAmount, string Rate, bool IsManualRate)
{
    public decimal RateValue => decimal.Parse(Rate, CultureInfo.InvariantCulture);
}

public sealed record McPosting(
    string Role, Guid WalletId, Guid AccountId, McMoney Amount, McMoney? CoveredAmount, string? Rate, bool IsManualRate);

/// <summary>A transaction (ADR-0014 §1): <see cref="Parts"/> are its Spill postings, <see cref="Main"/> the posting on account C.</summary>
public sealed record McOperation(
    Guid Id, string Kind, Guid WalletId, Guid AccountId, McMoney Amount, List<McPosting> Postings, DateOnly OperationDate, bool IsDeleted)
{
    public McPosting Main => Postings.Single(p => p.Role is "Main" or "TransferSource");

    public List<McPart> Parts => Postings
        .Where(p => p.Role == "Spill")
        .Select(p => new McPart(p.AccountId, p.Amount, p.CoveredAmount!, p.Rate!, p.IsManualRate))
        .ToList();
}

public sealed record McTransfer(
    Guid Id, Guid SourceWalletId, Guid TargetWalletId, Guid SourceAccountId, Guid TargetAccountId, McMoney Amount, McMoney TargetAmount,
    string Rate, bool IsDeleted, bool IsManualRate = false, McTransferFee? Fee = null, McMoney? TransferAmount = null,
    string? ConversionRate = null)
{
    public decimal RateValue => decimal.Parse(Rate, CultureInfo.InvariantCulture);

    public decimal ConversionRateValue => decimal.Parse(ConversionRate!, CultureInfo.InvariantCulture);
}

/// <summary>Transfer fee of the response (issue #120).</summary>
public sealed record McTransferFee(string Mode, string Value, McMoney Amount);

public sealed record McProblem(string Type, int Status, string? Detail);

/// <summary>
/// Arrange/act helpers of the stage 2 end-to-end scenarios (ADR-0012, ADR-0013): three real currencies, quotes to EUR
/// (the primary currency: the display currency of the first, primary wallet) seeded straight into the ExchangeRates
/// tables (the API reads the database only, ADR-0004 §8). USD→EUR 0.8 and GBP→EUR 1.25 give exact decimals for every
/// pair: EUR→USD 1.25, EUR→GBP 0.8, GBP→USD 1.5625, USD→GBP 0.64.
/// </summary>
public sealed class MultiCurrencyWorld
{
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private readonly HttpClient _client;
    private readonly ApiTestFixture _fixture;

    private MultiCurrencyWorld(HttpClient client, ApiTestFixture fixture, Guid eur, Guid usd, Guid gbp, Guid expense, Guid income)
    {
        _client = client;
        _fixture = fixture;
        Eur = eur;
        Usd = usd;
        Gbp = gbp;
        ExpenseTypeId = expense;
        IncomeTypeId = income;
    }

    public Guid Eur { get; }

    public Guid Usd { get; }

    public Guid Gbp { get; }

    public Guid ExpenseTypeId { get; }

    public Guid IncomeTypeId { get; }

    public static async Task<MultiCurrencyWorld> CreateAsync(HttpClient client, ApiTestFixture fixture, bool seedRates = true)
    {
        var eur = await client.CreateCurrencyAsync("EUR", "Евро");
        var usd = await client.CreateCurrencyAsync("USD", "Доллар США");
        var gbp = await client.CreateCurrencyAsync("GBP", "Фунт стерлингов");
        var expense = await client.CreateOperationTypeIdAsync("Expense", "Расход");
        var income = await client.CreateOperationTypeIdAsync("Income", "Доход");
        // A transfer has no operation type (ADR-0014 §2).
        var world = new MultiCurrencyWorld(client, fixture, eur.Id, usd.Id, gbp.Id, expense, income);
        if (seedRates)
        {
            await world.SetLatestRateAsync(world.Usd, world.Eur, 0.8m);
            await world.SetLatestRateAsync(world.Gbp, world.Eur, 1.25m);
        }

        return world;
    }

    public string CodeOf(Guid currencyId) =>
        currencyId == Eur ? "EUR" : currencyId == Usd ? "USD" : currencyId == Gbp ? "GBP" : throw new ArgumentOutOfRangeException(nameof(currencyId));

    // ---- Rates ----

    /// <summary>Upserts the latest quote (units of <paramref name="to"/> per one <paramref name="from"/>), fetched today.</summary>
    public async Task SetLatestRateAsync(Guid from, Guid to, decimal rate)
    {
        await using var connection = await _fixture.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            "INSERT INTO exchange_rates.latest_exchange_rates (from_currency_id, to_currency_id, rate, fetched_at) VALUES (@f, @t, @r, now()) " +
            "ON CONFLICT (from_currency_id, to_currency_id) DO UPDATE SET rate = excluded.rate, fetched_at = excluded.fetched_at",
            connection);
        command.Parameters.AddWithValue("f", from);
        command.Parameters.AddWithValue("t", to);
        command.Parameters.AddWithValue("r", rate);
        await command.ExecuteNonQueryAsync();
    }

    public async Task SetHistoricalRateAsync(Guid from, Guid to, DateOnly date, decimal rate)
    {
        await using var connection = await _fixture.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            "INSERT INTO exchange_rates.historical_exchange_rates (from_currency_id, to_currency_id, rate_date, rate, fetched_at) " +
            "VALUES (@f, @t, @d, @r, now()) ON CONFLICT (from_currency_id, to_currency_id, rate_date) DO UPDATE SET rate = excluded.rate",
            connection);
        command.Parameters.AddWithValue("f", from);
        command.Parameters.AddWithValue("t", to);
        command.Parameters.AddWithValue("d", date);
        command.Parameters.AddWithValue("r", rate);
        await command.ExecuteNonQueryAsync();
    }

    // ---- Wallets and accounts ----

    /// <summary>A wallet whose first account (id = wallet id) is <paramref name="accounts"/>[0]; the others are added explicitly.</summary>
    public async Task<McWallet> CreateWalletAsync(string name, params (Guid CurrencyId, decimal Initial)[] accounts)
    {
        var start = Today.AddDays(-10);
        var wallet = await _client.CreateWalletAsync(
            initialBalanceAmount: accounts[0].Initial, accountingStartDate: start, name: name, currencyCode: CodeOf(accounts[0].CurrencyId));
        foreach (var (currencyId, initial) in accounts.Skip(1))
        {
            await AddAccountAsync(wallet.Id, currencyId, initial, start);
        }

        return await GetWalletAsync(wallet.Id);
    }

    public async Task<Guid> AddAccountAsync(Guid walletId, Guid currencyId, decimal initial, DateOnly? start = null)
    {
        var response = await _client.PostAsJsonAsync($"/api/v1/wallets/{walletId}/accounts", new
        {
            CurrencyCode = CodeOf(currencyId),
            InitialBalanceAmount = initial.ToString(CultureInfo.InvariantCulture),
            AccountingStartDate = start ?? Today.AddDays(-10),
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    public async Task<McWallet> GetWalletAsync(Guid walletId)
    {
        var response = await _client.GetAsync($"/api/v1/wallets/{walletId}");
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<McWallet>())!;
    }

    public async Task<HttpResponseMessage> ArchiveAccountAsync(Guid walletId, Guid accountId) =>
        await _client.PostAsync($"/api/v1/wallets/{walletId}/accounts/{accountId}/archive", null);

    public async Task<HttpResponseMessage> DeleteAccountAsync(Guid walletId, Guid accountId) =>
        await _client.DeleteAsync($"/api/v1/wallets/{walletId}/accounts/{accountId}");

    // ---- Operations and transfers ----

    public Task<HttpResponseMessage> PostOperationAsync(
        Guid walletId, Guid typeId, Guid? currencyId, decimal amount, object[]? parts = null, DateOnly? date = null) =>
        _client.PostAsJsonAsync("/api/v1/operations", new
        {
            WalletId = walletId,
            OperationTypeId = typeId,
            Amount = amount.ToString(CultureInfo.InvariantCulture),
            OperationDate = date ?? Today,
            CurrencyId = currencyId,
            Parts = parts,
        });

    public async Task<McOperation> ExpenseAsync(Guid walletId, Guid currencyId, decimal amount, object[]? parts = null, DateOnly? date = null) =>
        await ReadAsync<McOperation>(await PostOperationAsync(walletId, ExpenseTypeId, currencyId, amount, parts, date), HttpStatusCode.Created);

    public async Task<McOperation> IncomeAsync(Guid walletId, Guid currencyId, decimal amount, DateOnly? date = null) =>
        await ReadAsync<McOperation>(await PostOperationAsync(walletId, IncomeTypeId, currencyId, amount, null, date), HttpStatusCode.Created);

    public static object Part(Guid accountId, decimal amount, decimal coveredAmount) =>
        new { AccountId = accountId, Amount = amount.ToString(CultureInfo.InvariantCulture), CoveredAmount = coveredAmount.ToString(CultureInfo.InvariantCulture) };

    public Task<HttpResponseMessage> PostTransferAsync(
        Guid sourceAccountId, decimal amount, Guid? targetAccountId = null, Guid? targetWalletId = null, Guid? targetCurrencyId = null,
        decimal? targetAmount = null, object? fee = null) =>
        _client.PostAsJsonAsync("/api/v1/transfers", new
        {
            Fee = fee,
            SourceAccountId = sourceAccountId,
            TargetAccountId = targetAccountId,
            TargetWalletId = targetWalletId,
            TargetCurrencyId = targetCurrencyId,
            Amount = amount.ToString(CultureInfo.InvariantCulture),
            TargetAmount = targetAmount?.ToString(CultureInfo.InvariantCulture),
            TransferDate = Today,
        });

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected)
    {
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(expected, text);
        return JsonSerializer.Deserialize<T>(text, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    public static async Task<McProblem> ProblemAsync(HttpResponseMessage response, HttpStatusCode expected) =>
        await ReadAsync<McProblem>(response, expected);
}
