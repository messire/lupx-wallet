using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Audit;
using LupexWallet.IntegrationTests.Infrastructure;
using Xunit;

namespace LupexWallet.IntegrationTests.Debts;

/// <summary>
/// Loans end-to-end (ADR-0010 §3; issue #8; ADR-0026, issue #121): a loan is created with its schedule from the monthly
/// payment and the term; «change the payment amount» (Single / ThisAndFollowing) with the confirmed revision; payments as
/// real expenses matched against the earliest unpaid items; the paid part is protected on every write route.
/// </summary>
public sealed class LoansApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly DateOnly Today = DebtsTestHelpers.Today;
    private static readonly decimal[] FourBy500EightBy300 = [500m, 500m, 500m, 500m, 300m, 300m, 300m, 300m, 300m, 300m, 300m, 300m];

    private async Task<(WalletResponse Wallet, Guid ExpenseTypeId, CreditorResponse Creditor)> ArrangeAsync()
    {
        await AuthenticateAsync();
        var wallet = await Client.CreateWalletAsync(initialBalanceAmount: 10_000m);
        var expenseTypeId = await Client.CreateOperationTypeIdAsync("Expense", "Платёж по кредиту");
        var creditor = await Client.CreateCreditorAsync("Банк");
        return (wallet, expenseTypeId, creditor);
    }

    private Task<HttpResponseMessage> PostLoanAsync(Guid creditorId, Guid currencyId, object terms) =>
        Client.PostAsJsonAsync("/api/v1/loans", Merge(new { CreditorId = creditorId, Name = "Автокредит", CurrencyId = currencyId }, terms));

    private static System.Text.Json.Nodes.JsonObject Merge(object a, object b)
    {
        var options = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
        var result = System.Text.Json.JsonSerializer.SerializeToNode(a, options)!.AsObject();
        foreach (var (key, value) in System.Text.Json.JsonSerializer.SerializeToNode(b, options)!.AsObject().ToList())
        {
            result[key] = value?.DeepClone();
        }

        return result;
    }

    private async Task<int> LoanCountAsync() => (await (await Client.GetAsync("/api/v1/loans?limit=100")).ReadAsync<LoanPage>()).Data.Count;

    /// <summary>12 × 500 from three months ago with four real payments (2000).</summary>
    private async Task<(WalletResponse Wallet, Guid ExpenseTypeId, LoanResponse Loan)> TwelveBy500With4PaidAsync()
    {
        var (wallet, expenseTypeId, creditor) = await ArrangeAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 500m, Today.AddMonths(-3), numberOfPayments: 12);
        await DebtsTestHelpers.CreatedEarlierAsync(Fixture.ConnectionString, loan.Id);
        loan = await Client.GetLoanAsync(loan.Id);
        foreach (var _ in Enumerable.Range(0, 4))
        {
            loan = await (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, expenseTypeId, 500m)).ReadAsync<LoanResponse>();
        }

        return (wallet, expenseTypeId, loan);
    }

    // ---- 1. Creation in one action ----

    [Fact]
    public async Task Create_500x12_TwelveItems_6000_Remaining6000_ByLastDateTheSame_NoSecondStep()
    {
        var (wallet, _, creditor) = await ArrangeAsync();
        var first = new DateOnly(2027, 1, 15);

        var byCount = await (await PostLoanAsync(creditor.Id, wallet.CurrencyId,
            new { MonthlyPaymentAmount = "500", FirstPaymentDate = first, NumberOfPayments = 12 })).ReadAsync<LoanResponse>();
        var byLast = await (await PostLoanAsync(creditor.Id, wallet.CurrencyId,
            new { MonthlyPaymentAmount = 500m, FirstPaymentDate = first, LastPaymentDate = new DateOnly(2027, 12, 15) })).ReadAsync<LoanResponse>();

        byCount.Schedule.Should().HaveCount(12).And.OnlyContain(x => x.Amount.Value() == 500m && x.Status == "Expected" && x.CanChangeAmount);
        byCount.Schedule.Select(x => x.Position).Should().Equal(Enumerable.Range(0, 12));
        (byCount.AmountToRepay.Value(), byCount.ScheduledAmount.Value(), byCount.RemainingAmount.Value()).Should().Be((6000m, 6000m, 6000m));
        byCount.StartDate.Should().Be(first);
        byCount.IsLegacy.Should().BeFalse();
        byCount.ScheduleRevision.Should().NotBeNullOrEmpty();
        byLast.Schedule.Select(x => (x.Position, x.DueDate, x.Amount.Value())).Should().Equal(byCount.Schedule.Select(x => (x.Position, x.DueDate, x.Amount.Value())));

        var preview = await (await Client.PostAsJsonAsync("/api/v1/loans/schedule-preview",
            new { MonthlyPaymentAmount = 500m, FirstPaymentDate = first, NumberOfPayments = 12 })).ReadAsync<SchedulePreview>();
        (preview.NumberOfPayments, preview.LastPaymentDate, preview.TotalAmount).Should().Be((12, new DateOnly(2027, 12, 15), "6000"));
    }

    [Fact]
    public async Task Create_Jan31ToApr15_LeapYear_FourItems_LastExactly_SingleAndMaxCountWork()
    {
        var (wallet, _, creditor) = await ArrangeAsync();

        var loan = await (await PostLoanAsync(creditor.Id, wallet.CurrencyId,
            new { MonthlyPaymentAmount = 100m, FirstPaymentDate = new DateOnly(2028, 1, 31), LastPaymentDate = new DateOnly(2028, 4, 15) })).ReadAsync<LoanResponse>();
        loan.Schedule.Select(x => x.DueDate).Should().Equal(
            new DateOnly(2028, 1, 31), new DateOnly(2028, 2, 29), new DateOnly(2028, 3, 31), new DateOnly(2028, 4, 15));
        loan.AmountToRepay.Value().Should().Be(400m);

        (await PostLoanAsync(creditor.Id, wallet.CurrencyId, new { MonthlyPaymentAmount = 100m, FirstPaymentDate = Today, NumberOfPayments = 1 }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        (await PostLoanAsync(creditor.Id, wallet.CurrencyId, new { MonthlyPaymentAmount = 100m, FirstPaymentDate = Today, LastPaymentDate = Today }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        var max = await (await PostLoanAsync(creditor.Id, wallet.CurrencyId, new { MonthlyPaymentAmount = 1m, FirstPaymentDate = Today, NumberOfPayments = 600 }))
            .ReadAsync<LoanResponse>();
        max.Schedule.Should().HaveCount(600);
    }

    public static TheoryData<string> InvalidTerms() => new()
    {
        """{"monthlyPaymentAmount":"500","firstPaymentDate":"2027-01-15","numberOfPayments":0}""",
        """{"monthlyPaymentAmount":"500","firstPaymentDate":"2027-01-15","numberOfPayments":601}""",
        """{"monthlyPaymentAmount":"500","firstPaymentDate":"2027-01-15","numberOfPayments":12,"lastPaymentDate":"2027-12-15"}""",
        """{"monthlyPaymentAmount":"500","firstPaymentDate":"2027-01-15"}""",
        """{"monthlyPaymentAmount":"500","firstPaymentDate":"2027-03-15","lastPaymentDate":"2027-02-15"}""",
        """{"monthlyPaymentAmount":"500","firstPaymentDate":"2027-03-01","lastPaymentDate":"2027-03-20"}""",
        """{"monthlyPaymentAmount":"0","firstPaymentDate":"2027-01-15","numberOfPayments":3}""",
        """{"monthlyPaymentAmount":"-1","firstPaymentDate":"2027-01-15","numberOfPayments":3}""",
        """{"monthlyPaymentAmount":"39614081257132168796771975168","firstPaymentDate":"2027-01-15","numberOfPayments":3}""",
        """{"firstPaymentDate":"2027-01-15","numberOfPayments":3}""",
        """{"monthlyPaymentAmount":"500","firstPaymentDate":"2027-01-15","numberOfPayments":3,"amountToRepay":"1500"}""",
    };

    [Theory]
    [MemberData(nameof(InvalidTerms))]
    public async Task Create_InvalidTerms_400_NoLoanWritten(string termsJson)
    {
        var (wallet, _, creditor) = await ArrangeAsync();
        var body = System.Text.Json.Nodes.JsonNode.Parse(termsJson)!.AsObject();
        body["creditorId"] = creditor.Id;
        body["name"] = "Кредит";
        body["currencyId"] = wallet.CurrencyId;

        var response = await Client.PostAsJsonAsync("/api/v1/loans", body);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync());
        (await LoanCountAsync()).Should().Be(0);
    }

    // ---- 2. Change the payment amount ----

    /// <summary>
    /// Acceptance: 12 × 500, 4 paid (2000); an independent early repayment 1000 is an ordinary expense and does not touch the
    /// loan; «this and following» from the 5th → 300: 4 × 500 + 8 × 300 = 4400, remaining 2400; dates, positions and the
    /// payment operations are kept; the 1000 is recorded once and is not subtracted from 2400 again.
    /// </summary>
    [Fact]
    public async Task ThisAndFollowing_From5th_To300_Gives4400_2400_IndependentExpenseCountedOnce()
    {
        var (wallet, expenseTypeId, loan) = await TwelveBy500With4PaidAsync();
        var otherType = await Client.CreateOperationTypeIdAsync("Expense", "Досрочное погашение");
        await Client.CreateOperationReturningIdAsync(wallet.Id, otherType, 1000m, Today);
        var afterExpense = await Client.GetLoanAsync(loan.Id);
        afterExpense.ScheduleRevision.Should().Be(loan.ScheduleRevision, "an unlinked expense does not touch the loan");
        (afterExpense.PaidAmount.Value(), afterExpense.RemainingAmount.Value()).Should().Be((2000m, 4000m));

        var preview = await (await Client.PostAsJsonAsync($"/api/v1/loans/{loan.Id}/schedule/4/amount/preview",
            new { Amount = 300m, Scope = "ThisAndFollowing" })).ReadAsync<LoanScheduleChangePreviewResponse>();
        (preview.AffectedCount, preview.ExcludedPaidCount, preview.IsLegacy).Should().Be((8, 0, false));
        (preview.Before.AmountToRepay.Value(), preview.Before.RemainingAmount.Value()).Should().Be((6000m, 4000m));
        (preview.After.AmountToRepay.Value(), preview.After.RemainingAmount.Value()).Should().Be((4400m, 2400m));
        preview.ScheduleRevision.Should().Be(loan.ScheduleRevision);

        var changed = await (await Client.ChangeAmountAsync(loan.Id, 4, 300m, "ThisAndFollowing", revision: preview.ScheduleRevision))
            .ReadAsync<LoanResponse>();

        changed.Schedule.Select(x => x.Amount.Value()).Should().Equal(FourBy500EightBy300);
        changed.Schedule.Select(x => (x.Position, x.DueDate)).Should().Equal(loan.Schedule.Select(x => (x.Position, x.DueDate)));
        (changed.AmountToRepay.Value(), changed.ScheduledAmount.Value(), changed.PaidAmount.Value(), changed.RemainingAmount.Value())
            .Should().Be((4400m, 4400m, 2000m, 2400m));
        changed.Payments.Select(p => p.OperationId).Should().Equal(loan.Payments.Select(p => p.OperationId));
        changed.Schedule.Take(4).Should().OnlyContain(x => x.Status == "Paid" && !x.CanChangeAmount && x.ChangeAmountUnavailableReason == "ItemPaid");

        var walletAfter = await (await Client.GetAsync($"/api/v1/wallets/{wallet.Id}")).ReadAsync<WalletResponse>();
        walletAfter.CurrentBalance.Value().Should().Be(10_000m - 2000m - 1000m, "the 1000 is recorded exactly once");
        (await Client.GetLoanAsync(loan.Id)).RemainingAmount.Value().Should().Be(2400m);
    }

    [Fact]
    public async Task Individual350_OverwrittenByBulk300_Then7th320_Gives4420_2420_BulkOverwritesAgain()
    {
        var (_, _, loan) = await TwelveBy500With4PaidAsync();

        (await (await Client.ChangeAmountAsync(loan.Id, 5, 350m)).ReadAsync<LoanResponse>()).Schedule[5].Amount.Value().Should().Be(350m);
        var bulk = await (await Client.ChangeAmountAsync(loan.Id, 4, 300m, "ThisAndFollowing")).ReadAsync<LoanResponse>();
        bulk.Schedule.Select(x => x.Amount.Value()).Should().Equal(FourBy500EightBy300);

        var single = await (await Client.ChangeAmountAsync(loan.Id, 6, 320m)).ReadAsync<LoanResponse>();
        (single.AmountToRepay.Value(), single.RemainingAmount.Value()).Should().Be((4420m, 2420m));
        single.Schedule.Where(x => x.Position >= 4 && x.Position != 6).Should().OnlyContain(x => x.Amount.Value() == 300m);

        var again = await (await Client.ChangeAmountAsync(loan.Id, 4, 300m, "ThisAndFollowing")).ReadAsync<LoanResponse>();
        again.Schedule[6].Amount.Value().Should().Be(300m);
        again.AmountToRepay.Value().Should().Be(4400m);
    }

    [Fact]
    public async Task SameDates_TargetByPosition_StableAfterReload_OverdueEditable_PaidNot()
    {
        var (wallet, expenseTypeId, creditor) = await ArrangeAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 100m, Today.AddMonths(-2), numberOfPayments: 2);
        await DebtsTestHelpers.CreatedEarlierAsync(Fixture.ConnectionString, loan.Id);
        loan = await Client.GetLoanAsync(loan.Id);
        var due = Today.AddMonths(1);
        var keep = loan.Schedule.Select(x => new { x.Position, x.DueDate, Amount = x.Amount.Value() });
        loan = await (await Client.PutScheduleAsync(loan.Id, new
        {
            Items = keep.Cast<object>().Concat([new { DueDate = due, Amount = 100m }, new { DueDate = due, Amount = 100m }]).ToArray(),
        })).ReadAsync<LoanResponse>();
        loan.Schedule.Select(x => x.Position).Should().Equal(0, 1, 2, 3);
        await (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, expenseTypeId, 100m)).ReadAsync<LoanResponse>();

        await (await Client.ChangeAmountAsync(loan.Id, 3, 175m)).ReadAsync<LoanResponse>();
        var reloaded = await Client.GetLoanAsync(loan.Id);
        reloaded.Schedule.Select(x => (x.Position, x.DueDate, x.Amount.Value())).Should().Equal(
            (0, Today.AddMonths(-2), 100m), (1, Today.AddMonths(-1), 100m), (2, due, 100m), (3, due, 175m));

        reloaded.Schedule[1].Status.Should().Be("Overdue");
        (await Client.ChangeAmountAsync(loan.Id, 1, 120m)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Client.ChangeAmountAsync(loan.Id, 0, 120m)).StatusCode.Should().Be(HttpStatusCode.Conflict, "a paid item is not editable");
        (await Client.ChangeAmountAsync(loan.Id, 99, 120m)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Client.ChangeAmountAsync(loan.Id, 2, 0m)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Client.PatchAsJsonAsync($"/api/v1/loans/{loan.Id}/schedule/2/amount", new { Amount = 10m, Scope = "Single" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "expectedRevision is required");
        (await Client.ChangeAmountAsync(loan.Id, 2, 10m, "All")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Partial150Of500_NewAmount300_LeavesExactly150_100Rejected_BulkRejectedAsAWhole()
    {
        var (wallet, expenseTypeId, creditor) = await ArrangeAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 500m, Today.AddMonths(1), numberOfPayments: 3);
        loan = await (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, expenseTypeId, 150m)).ReadAsync<LoanResponse>();
        loan.Schedule[0].Status.Should().Be("Partial");

        var rejected = await Client.ChangeAmountAsync(loan.Id, 0, 100m, "ThisAndFollowing");
        rejected.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var unchanged = await Client.GetLoanAsync(loan.Id);
        unchanged.Schedule.Select(x => x.Amount.Value()).Should().Equal(500m, 500m, 500m);
        unchanged.ScheduleRevision.Should().Be(loan.ScheduleRevision, "nothing was written");

        var changed = await (await Client.ChangeAmountAsync(loan.Id, 0, 300m)).ReadAsync<LoanResponse>();
        changed.Schedule[0].OutstandingAmount.Value().Should().Be(150m);
        changed.RemainingAmount.Value().Should().Be(1150m);
    }

    /// <summary>Alternative write routes cannot set the total apart from the schedule or bypass the paid-part protection.</summary>
    [Fact]
    public async Task AlternativeWriteRoutes_CannotChangeTotalIndependently_OrBypassPaidProtection()
    {
        var (wallet, expenseTypeId, creditor) = await ArrangeAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 100m, Today.AddMonths(-1), numberOfPayments: 3);
        await DebtsTestHelpers.CreatedEarlierAsync(Fixture.ConnectionString, loan.Id);
        loan = await Client.GetLoanAsync(loan.Id);
        loan = await (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, expenseTypeId, 100m)).ReadAsync<LoanResponse>();

        (await Client.PatchAsJsonAsync($"/api/v1/loans/{loan.Id}", new { CreditorId = creditor.Id, Name = "x", AmountToRepay = 999m }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var renamed = await (await Client.PatchAsJsonAsync($"/api/v1/loans/{loan.Id}", new { CreditorId = creditor.Id, Name = "Ипотека" }))
            .ReadAsync<LoanResponse>();
        (renamed.Name, renamed.AmountToRepay.Value(), renamed.StartDate, renamed.ScheduleRevision)
            .Should().Be(("Ипотека", 300m, loan.StartDate, loan.ScheduleRevision));

        var d = loan.Schedule.Select(x => x.DueDate).ToList();
        object[][] bypasses =
        [
            [new { Position = 1, DueDate = d[1], Amount = 100m }, new { Position = 2, DueDate = d[2], Amount = 100m }],
            [new { DueDate = d[0], Amount = 100m }, new { Position = 1, DueDate = d[1], Amount = 100m }, new { Position = 2, DueDate = d[2], Amount = 100m }],
            [new { Position = 0, DueDate = d[0].AddDays(3), Amount = 100m }, new { Position = 1, DueDate = d[1], Amount = 100m }],
            [new { Position = 0, DueDate = d[0], Amount = 50m }, new { Position = 1, DueDate = d[1], Amount = 100m }],
            [new { DueDate = d[0].AddDays(-5), Amount = 10m }, new { Position = 0, DueDate = d[0], Amount = 100m }],
        ];
        foreach (var items in bypasses)
        {
            (await Client.PutScheduleAsync(loan.Id, new { Items = items })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        (await Client.PutAsJsonAsync($"/api/v1/loans/{loan.Id}/schedule", new { Items = new[] { new { Position = 0, DueDate = d[0], Amount = 100m } } }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "expectedRevision is required");
        (await Client.PostAsJsonAsync($"/api/v1/loans/{loan.Id}/schedule/generate", new { FirstPaymentDate = Today, NumberOfPayments = 3 }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "generation from the total is removed");
        (await Client.PostAsJsonAsync($"/api/v1/loans/{loan.Id}/schedule/generate", new
        {
            MonthlyPaymentAmount = 100m, FirstPaymentDate = Today, NumberOfPayments = 3, ExpectedRevision = loan.ScheduleRevision, AcceptLegacyReconciliation = true,
        })).StatusCode.Should().Be(HttpStatusCode.Conflict, "the schedule of a loan of the new model is not regenerated");

        var structural = await (await Client.PutScheduleAsync(loan.Id, new
        {
            Items = new object[] { new { Position = 0, DueDate = d[0], Amount = 100m }, new { Position = 2, DueDate = d[2].AddDays(2), Amount = 80m } },
        })).ReadAsync<LoanResponse>();
        structural.Schedule.Select(x => (x.Position, x.Amount.Value())).Should().Equal((0, 100m), (2, 80m));
        (structural.AmountToRepay.Value(), structural.RemainingAmount.Value(), structural.IsLegacy).Should().Be((180m, 80m, false));
    }

    // ---- Revision: stale confirmations ----

    [Fact]
    public async Task StaleRevision_TwoChanges_SecondIs409_NothingWritten_RetryAfterReloadWorks()
    {
        var (_, _, loan) = await TwelveBy500With4PaidAsync();
        var revision = loan.ScheduleRevision;

        (await Client.ChangeAmountAsync(loan.Id, 6, 450m, revision: revision)).StatusCode.Should().Be(HttpStatusCode.OK);
        var stale = await Client.ChangeAmountAsync(loan.Id, 4, 300m, "ThisAndFollowing", revision: revision);

        stale.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await stale.Content.ReadAsStringAsync()).Should().Contain("debts-schedule-revision-conflict");
        (await Client.GetLoanAsync(loan.Id)).AmountToRepay.Value().Should().Be(5950m);

        (await Client.ChangeAmountAsync(loan.Id, 4, 300m, "ThisAndFollowing")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>
    /// An edit, a soft delete and a restore of a linked operation between the preview and the save change only the payment
    /// facts (Loan.UpdatedAt stays) — the save is still rejected with 409 and nothing is written.
    /// </summary>
    [Fact]
    public async Task LinkedOperation_EditDeleteRestore_BetweenPreviewAndSave_Is409_ZeroChanges()
    {
        var (wallet, expenseTypeId, loan) = await TwelveBy500With4PaidAsync();
        var operationId = loan.Payments[^1].OperationId;

        async Task AssertStaleAsync(Func<Task> otherWindow)
        {
            var before = await Client.GetLoanAsync(loan.Id);
            await otherWindow();
            var afterOther = await Client.GetLoanAsync(loan.Id);
            afterOther.UpdatedAt.Should().Be(before.UpdatedAt, "the operation change does not touch the loan row");
            afterOther.ScheduleRevision.Should().NotBe(before.ScheduleRevision);

            var stale = await Client.ChangeAmountAsync(loan.Id, 8, 250m, "ThisAndFollowing", revision: before.ScheduleRevision);
            stale.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await Client.GetLoanAsync(loan.Id)).Schedule.Select(x => x.Amount.Value()).Should().OnlyContain(x => x == 500m);
        }

        await AssertStaleAsync(async () => (await Client.PatchAsJsonAsync($"/api/v1/operations/{operationId}", new
        {
            WalletId = wallet.Id, OperationTypeId = expenseTypeId, Amount = 450m, OperationDate = Today, CurrencyId = wallet.CurrencyId,
        })).EnsureSuccessStatusCode());
        await AssertStaleAsync(async () => (await Client.DeleteAsync($"/api/v1/operations/{operationId}")).EnsureSuccessStatusCode());
        await AssertStaleAsync(async () => (await Client.PostAsync($"/api/v1/operations/{operationId}/restore", null)).EnsureSuccessStatusCode());

        var fresh = await Client.GetLoanAsync(loan.Id);
        var applied = await (await Client.ChangeAmountAsync(loan.Id, 8, 250m, "ThisAndFollowing", revision: fresh.ScheduleRevision)).ReadAsync<LoanResponse>();
        (applied.PaidAmount.Value(), applied.AmountToRepay.Value()).Should().Be((1950m, 5000m));
    }

    [Fact]
    public async Task CancelledAndRepaidLoans_AreRejected()
    {
        var (wallet, expenseTypeId, creditor) = await ArrangeAsync();
        var repaid = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 100m, Today.AddMonths(1), numberOfPayments: 1);
        repaid = await (await Client.PayAsync($"/api/v1/loans/{repaid.Id}/payments", wallet.Id, expenseTypeId, 100m)).ReadAsync<LoanResponse>();
        repaid.Status.Should().Be("Repaid");
        (await Client.ChangeAmountAsync(repaid.Id, 0, 150m)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var cancelled = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 100m, Today.AddMonths(1), numberOfPayments: 2);
        cancelled = await (await Client.PostAsync($"/api/v1/loans/{cancelled.Id}/cancel", null)).ReadAsync<LoanResponse>();
        cancelled.Schedule.Should().OnlyContain(x => !x.CanChangeAmount && x.ChangeAmountUnavailableReason == "LoanCancelled");
        (await Client.ChangeAmountAsync(cancelled.Id, 0, 150m)).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    // ---- Payments (unchanged behaviour) ----

    [Fact]
    public async Task Payments_MatchEarliestUnpaidItems_StatusesOverdueAndPartial_NextPaymentAndRemaining()
    {
        var (wallet, expenseTypeId, creditor) = await ArrangeAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 100m, Today.AddMonths(-2), numberOfPayments: 3);
        await DebtsTestHelpers.CreatedEarlierAsync(Fixture.ConnectionString, loan.Id);
        loan = await Client.GetLoanAsync(loan.Id);
        await (await Client.PutScheduleAsync(loan.Id, new
        {
            Items = new object[]
            {
                new { Position = 0, DueDate = Today.AddMonths(-2), Amount = 100m },
                new { Position = 1, DueDate = Today.AddMonths(-1), Amount = 100m },
                new { Position = 2, DueDate = Today.AddMonths(1), Amount = 100m },
            },
        })).ReadAsync<LoanResponse>();

        var afterFirst = await (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, expenseTypeId, 150m)).ReadAsync<LoanResponse>();

        afterFirst.Schedule.Select(x => x.Status).Should().Equal("Paid", "Overdue", "Expected");
        afterFirst.Schedule[1].PaidAmount.Value().Should().Be(50m);
        afterFirst.NextPayment!.DueDate.Should().Be(Today.AddMonths(-1));
        afterFirst.NextPayment.OutstandingAmount.Value().Should().Be(50m);
        afterFirst.RemainingAmount.Value().Should().Be(150m);
        afterFirst.Payments.Should().ContainSingle(p => p.IsCounted);

        var afterSecond = await (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, expenseTypeId, 80m)).ReadAsync<LoanResponse>();
        afterSecond.Schedule.Select(x => x.Status).Should().Equal("Paid", "Paid", "Partial");
        afterSecond.NextPayment!.OutstandingAmount.Value().Should().Be(70m);

        (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, expenseTypeId, 70.01m)).StatusCode
            .Should().Be(HttpStatusCode.Conflict);

        var repaid = await (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, expenseTypeId, 70m)).ReadAsync<LoanResponse>();
        repaid.Status.Should().Be("Repaid");
        repaid.NextPayment.Should().BeNull();

        var walletAfter = await (await Client.GetAsync($"/api/v1/wallets/{wallet.Id}")).ReadAsync<WalletResponse>();
        walletAfter.CurrentBalance.Value().Should().Be(9_700m);
    }

    [Fact]
    public async Task SoftDeletedPayment_ReturnsItemsToUnpaid_RestoreCountsAgain()
    {
        var (wallet, expenseTypeId, creditor) = await ArrangeAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 100m, Today.AddMonths(1), numberOfPayments: 2);
        var paid = await (await Client.PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, expenseTypeId, 100m)).ReadAsync<LoanResponse>();
        paid.Schedule[0].Status.Should().Be("Paid");
        var operationId = paid.Payments.Single().OperationId;

        (await Client.DeleteAsync($"/api/v1/operations/{operationId}")).EnsureSuccessStatusCode();

        var after = await Client.GetLoanAsync(loan.Id);
        after.Schedule.Select(x => x.Status).Should().Equal("Expected", "Expected");
        after.PaidAmount.Value().Should().Be(0m);
        after.AmountToRepay.Value().Should().Be(200m, "deleting a fact changes only facts and statuses");
        after.Payments.Single().IsCounted.Should().BeFalse();

        (await Client.PostAsync($"/api/v1/operations/{operationId}/restore", null)).EnsureSuccessStatusCode();
        var restored = await Client.GetLoanAsync(loan.Id);
        restored.Schedule.Select(x => x.Status).Should().Equal("Paid", "Expected");
        (restored.AmountToRepay.Value(), restored.RemainingAmount.Value()).Should().Be((200m, 100m));
    }

    /// <summary>
    /// Review S7, R3 (issue #46 Р9): a schedule may hold equal items (same date and amount), keyed by (loan_id, position): both
    /// are stored and read back; the total follows the schedule (ADR-0026).
    /// </summary>
    [Fact]
    public async Task EditSchedule_TwoEqualItems_AreStoredAndReplacedAsTwoItems()
    {
        var (wallet, _, creditor) = await ArrangeAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 300m);
        var due = Today.AddMonths(1);

        async Task<LoanResponse> PutAsync(params (DateOnly DueDate, decimal Amount)[] items) =>
            await (await Client.PutScheduleAsync(loan.Id, new { Items = items.Select(i => new { i.DueDate, i.Amount }).ToArray() }))
                .ReadAsync<LoanResponse>();

        await PutAsync((due, 100m), (due, 100m));
        var read = await Client.GetLoanAsync(loan.Id);
        read.Schedule.Select(x => (x.DueDate, x.Amount.Value())).Should().Equal((due, 100m), (due, 100m));
        (read.ScheduledAmount.Value(), read.AmountToRepay.Value()).Should().Be((200m, 200m));

        await PutAsync((due, 100m), (due, 100m), (due, 100m));
        read = await Client.GetLoanAsync(loan.Id);
        read.Schedule.Should().HaveCount(3);
        read.AmountToRepay.Value().Should().Be(300m);

        await PutAsync((due.AddMonths(1), 150m), (due, 50m));
        read = await Client.GetLoanAsync(loan.Id);
        read.Schedule.Select(x => (x.DueDate, x.Amount.Value())).Should().Equal((due, 50m), (due.AddMonths(1), 150m));
        read.AmountToRepay.Value().Should().Be(200m);
    }

    [Fact]
    public async Task ScheduleWrites_AreAudited_CreatedCarriesTheSchedule()
    {
        var (wallet, _, creditor) = await ArrangeAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 100m, Today.AddMonths(1), numberOfPayments: 2);
        await (await Client.ChangeAmountAsync(loan.Id, 1, 150m)).ReadAsync<LoanResponse>();
        await (await Client.PatchAsJsonAsync($"/api/v1/loans/{loan.Id}", new { CreditorId = creditor.Id, Name = "Ипотека" })).ReadAsync<LoanResponse>();

        var entries = await (await Client.GetAsync($"/api/v1/audit-entries?entityType=Loan&entityId={loan.Id}&limit=50")).ReadAsync<AuditEntryPageResponse>();
        entries.Data.Select(e => e.Action).Should().BeEquivalentTo(["Created", "ScheduleChanged", "Updated"]);
        entries.Data.Single(e => e.Action == "Created").Changes.Should().Contain(c => c.Field == "Schedule" && c.NewValue != null);
        var changed = entries.Data.Single(e => e.Action == "ScheduleChanged");
        changed.Changes.Should().Contain(c => c.Field == "Schedule" && c.OldValue!.Contains(":100") && c.NewValue!.Contains(":150"));
        changed.Changes.Should().Contain(c => c.Field.Contains("mountToRepay") && c.NewValue == "250");
    }

    [Fact]
    public async Task Lifecycle_DeleteWithScheduleOnly_CancelWithPayments()
    {
        var (wallet, expenseTypeId, creditor) = await ArrangeAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 50m, Today.AddMonths(1), numberOfPayments: 2);
        (await Client.DeleteAsync($"/api/v1/loans/{loan.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var withPayment = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 100m);
        (await Client.PayAsync($"/api/v1/loans/{withPayment.Id}/payments", wallet.Id, expenseTypeId, 10m)).EnsureSuccessStatusCode();
        (await Client.DeleteAsync($"/api/v1/loans/{withPayment.Id}")).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var cancelled = await (await Client.PostAsync($"/api/v1/loans/{withPayment.Id}/cancel", null)).ReadAsync<LoanResponse>();
        cancelled.Status.Should().Be("Cancelled");
        cancelled.NextPayment.Should().BeNull();
        (await Client.PayAsync($"/api/v1/loans/{withPayment.Id}/payments", wallet.Id, expenseTypeId, 10m)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var list = await (await Client.GetAsync("/api/v1/loans")).ReadAsync<LoanPage>();
        list.Data.Should().ContainSingle(l => l.Id == withPayment.Id);
    }

    [Fact]
    public async Task ConcurrentPayments_DoNotExceedRemaining()
    {
        var (wallet, expenseTypeId, creditor) = await ArrangeAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, wallet.CurrencyId, 100m);

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
            Fixture.Factory.CreateClient().WithToken(Fixture.Token).PayAsync($"/api/v1/loans/{loan.Id}/payments", wallet.Id, expenseTypeId, 60m)));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1);
        responses.Where(r => r.StatusCode != HttpStatusCode.Created).Should().OnlyContain(r => r.StatusCode == HttpStatusCode.Conflict);

        var after = await Client.GetLoanAsync(loan.Id);
        after.PaidAmount.Value().Should().Be(60m);
    }

    private sealed record SchedulePreview(int NumberOfPayments, DateOnly FirstPaymentDate, DateOnly LastPaymentDate, string TotalAmount);
}

internal static class AuthorizedClient
{
    public static HttpClient WithToken(this HttpClient client, string token)
    {
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
