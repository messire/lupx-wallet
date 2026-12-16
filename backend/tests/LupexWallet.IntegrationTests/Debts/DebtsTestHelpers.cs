using System.Net.Http.Json;
using LupexWallet.IntegrationTests.Infrastructure;

namespace LupexWallet.IntegrationTests.Debts;

public sealed record CreditorResponse(Guid Id, string Name, bool IsActive);
public sealed record CreditorPage(List<CreditorResponse> Data, PageMeta Pagination);
public sealed record PageMeta(string? NextCursor, bool HasMore);

/// <summary>Payment of openapi.yaml: keyed by operationId, no id of its own (issue #46).</summary>
public sealed record PaymentResponse(
    Guid OperationId, Guid WalletId, MoneyResponse Amount, DateOnly PaymentDate, bool IsCounted, bool IsOperationDeleted);

public sealed record LoanScheduleItemResponse(
    DateOnly DueDate, MoneyResponse Amount, MoneyResponse PaidAmount, MoneyResponse OutstandingAmount, string Status,
    int Position = 0, bool CanChangeAmount = false, string? ChangeAmountUnavailableReason = null, bool IsExecuted = false);

public sealed record LoanResponse(
    Guid Id, Guid CreditorId, string Name, Guid CurrencyId, MoneyResponse AmountToRepay, MoneyResponse PaidAmount,
    MoneyResponse RemainingAmount, MoneyResponse ScheduledAmount, DateOnly StartDate, string Status,
    LoanScheduleItemResponse? NextPayment, List<LoanScheduleItemResponse> Schedule, List<PaymentResponse> Payments,
    Guid? DefaultWalletId = null, Guid? ExpenseOperationTypeId = null,
    string ScheduleRevision = "", bool IsLegacy = false, string? LegacyKind = null, DateTimeOffset UpdatedAt = default,
    MoneyResponse? ExecutedAmount = null);

public sealed record LoanScheduleTotalsResponse(
    MoneyResponse AmountToRepay, MoneyResponse ScheduledAmount, MoneyResponse PaidAmount, MoneyResponse RemainingAmount,
    MoneyResponse? ExecutedAmount = null);

public sealed record LoanScheduleChangeRowResponse(
    int Position, DateOnly? OldDueDate, MoneyResponse? OldAmount, DateOnly? NewDueDate, MoneyResponse? NewAmount,
    MoneyResponse PaidAmount, string? Status, bool Affected, bool IsExecuted = false);

public sealed record LoanScheduleChangePreviewResponse(
    Guid LoanId, string Kind, string ScheduleRevision, bool IsLegacy, string? LegacyKind, bool RequiresLegacyReconciliation,
    int AffectedCount, int ExcludedPaidCount, LoanScheduleTotalsResponse Before, LoanScheduleTotalsResponse After,
    List<LoanScheduleChangeRowResponse> Rows);

public sealed record LoanPage(List<LoanResponse> Data, PageMeta Pagination);

/// <summary>Arrange helpers for Debts integration tests.</summary>
public static class DebtsTestHelpers
{
    public static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    public static async Task<CreditorResponse> CreateCreditorAsync(this HttpClient client, string name = "Банк")
    {
        var response = await client.PostAsJsonAsync("/api/v1/creditors", new { Name = name });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CreditorResponse>())!;
    }

    /// <summary>
    /// ADR-0026 §2: a loan is created with its schedule. By default — one payment of <paramref name="amount"/> a month from
    /// today (amountToRepay = amount, as before).
    /// </summary>
    public static async Task<LoanResponse> CreateLoanAsync(
        this HttpClient client, Guid creditorId, Guid currencyId, decimal amount, DateOnly? firstPaymentDate = null, int numberOfPayments = 1,
        string name = "Кредит")
    {
        var response = await client.PostAsJsonAsync("/api/v1/loans", new
        {
            CreditorId = creditorId, Name = name, CurrencyId = currencyId, MonthlyPaymentAmount = amount,
            FirstPaymentDate = firstPaymentDate ?? Today.AddMonths(1), NumberOfPayments = numberOfPayments,
        });
        return await response.ReadAsync<LoanResponse>();
    }

    public static async Task<LoanResponse> GetLoanAsync(this HttpClient client, Guid loanId) =>
        await (await client.GetAsync($"/api/v1/loans/{loanId}")).ReadAsync<LoanResponse>();

    /// <summary>
    /// PUT schedule with the current revision (ADR-0026 §6). <paramref name="body"/> is <c>new { Items = … }</c>; items without a
    /// position replace the open items. A legacy loan is reconciled (acceptLegacyReconciliation) when <paramref name="acceptLegacy"/>.
    /// </summary>
    public static async Task<HttpResponseMessage> PutScheduleAsync(this HttpClient client, Guid loanId, object body, bool acceptLegacy = false)
    {
        var loan = await client.GetLoanAsync(loanId);
        var json = System.Text.Json.JsonSerializer.SerializeToNode(body, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!.AsObject();
        json["expectedRevision"] = loan.ScheduleRevision;
        json["acceptLegacyReconciliation"] = acceptLegacy;
        return await client.PutAsJsonAsync($"/api/v1/loans/{loanId}/schedule", json);
    }

    /// <summary>PATCH schedule/{position}/amount with the current revision.</summary>
    public static async Task<HttpResponseMessage> ChangeAmountAsync(
        this HttpClient client, Guid loanId, int position, decimal amount, string scope = "Single", bool acceptLegacy = false, string? revision = null)
    {
        revision ??= (await client.GetLoanAsync(loanId)).ScheduleRevision;
        return await client.PatchAsJsonAsync($"/api/v1/loans/{loanId}/schedule/{position}/amount", new
        {
            Amount = amount, Scope = scope, ExpectedRevision = revision, AcceptLegacyReconciliation = acceptLegacy,
        });
    }

    /// <summary>
    /// Turns a loan into a legacy record of the data that existed before ADR-0026 (§7): the stored amount to repay is set as
    /// given and, when <paramref name="clearSchedule"/>, the schedule rows are removed. Test-only SQL, like the migration tests.
    /// </summary>
    public static async Task MakeLegacyAsync(string connectionString, Guid loanId, decimal amountToRepay, bool clearSchedule = false)
    {
        await using var connection = new Npgsql.NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        // Legacy rows predate ADR-0026 §10: none of them is executed.
        command.CommandText = (clearSchedule ? "DELETE FROM debts.loan_schedule_items WHERE loan_id = @id; " : string.Empty)
            + "UPDATE debts.loan_schedule_items SET is_executed = false WHERE loan_id = @id; "
            + "UPDATE debts.loans SET amount_to_repay = @amount WHERE id = @id";
        command.Parameters.AddWithValue("id", loanId);
        command.Parameters.AddWithValue("amount", amountToRepay);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// A loan created before its items became past (ADR-0026 §10): the items stored executed at creation are made open, as for
    /// a loan created on an earlier business date. Test-only SQL; past unpaid items are then overdue (a date is not a payment).
    /// </summary>
    public static async Task CreatedEarlierAsync(string connectionString, Guid loanId)
    {
        await using var connection = new Npgsql.NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE debts.loan_schedule_items SET is_executed = false WHERE loan_id = @id";
        command.Parameters.AddWithValue("id", loanId);
        await command.ExecuteNonQueryAsync();
    }

    public static Task<HttpResponseMessage> PayAsync(
        this HttpClient client, string url, Guid walletId, Guid operationTypeId, decimal amount, DateOnly? date = null) =>
        client.PostAsJsonAsync(url, new
        {
            WalletId = walletId, OperationTypeId = operationTypeId, Amount = amount, PaymentDate = date ?? Today,
        });

    public static async Task<T> ReadAsync<T>(this HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        }

        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    public static decimal Value(this MoneyResponse money) =>
        decimal.Parse(money.Amount, System.Globalization.CultureInfo.InvariantCulture);
}
