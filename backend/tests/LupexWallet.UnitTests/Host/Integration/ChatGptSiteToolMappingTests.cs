using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using LupexWallet.Api.Auth.Integration;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace LupexWallet.UnitTests.Host.Integration;

/// <summary>
/// #169, ADR-0034: the reference tool mapping of the ChatGPT Site adapter (docs/integrations/chatgpt-site/tool-mapping.json)
/// stays inside the integration allowlist — every tool is a read-only GET of an allowlisted operationId with the same route,
/// the outputs are plain JSON Pointers (no computed fields), the inputs are strict, and the four reads of #169 are covered.
/// A tool mapped outside the allowlist fails <see cref="ToolMappingRules.Violations"/>. The observed interface of the
/// connected Site (observedSite) is kept apart from the reference: its operations are unconfirmed candidates, the mock
/// connection test has no operationId and never counts as HTTP evidence (<see cref="ToolMappingRules.ObservedViolations"/>).
/// </summary>
public sealed class ChatGptSiteToolMappingTests
{
    private static JsonObject Mapping() => ToolMappingRules.Load();

    [Fact]
    public void The_reference_mapping_has_no_violations()
    {
        ToolMappingRules.Violations(Mapping()).Should().BeEmpty();
    }

    [Fact]
    public void The_four_reads_of_the_issue_and_the_currency_list_are_mapped_to_the_documented_operations()
    {
        var tools = Mapping()["tools"]!.AsArray().ToDictionary(t => (string)t!["name"]!, t => t!.AsObject());

        tools.Keys.Should().BeEquivalentTo(
            "wallet_currencies", "wallet_get_balance", "wallet_get_daily_limit", "wallet_get_expenses", "wallet_get_plan");
        tools.Keys.Should().NotContain("wallet_connection_test", "the connection test of the Site is a mock, not a reference read");
        ((string)tools["wallet_currencies"]["operationId"]!).Should().Be("listCurrencies");
        ((string)tools["wallet_get_balance"]["operationId"]!).Should().Be("getDailyFinance");
        ((string)tools["wallet_get_daily_limit"]["operationId"]!).Should().Be("getDailyFinance");
        ((string)tools["wallet_get_expenses"]["operationId"]!).Should().Be("getFinancialPlan");
        ((string)tools["wallet_get_plan"]["operationId"]!).Should().Be("getFinancialPlan");

        // Expenses are the ready total of the plan at the operation-date rate — not a sum the adapter builds from listOperations.
        ((string)tools["wallet_get_expenses"]["output"]!["expense"]!).Should().Be("/totals/actual/expenseHistorical");
        ((string)tools["wallet_get_daily_limit"]["output"]!["dailyLimit"]!).Should().Be("/dailyLimit/amount");
        ((string)tools["wallet_get_balance"]["output"]!["free"]!).Should().Be("/balances/free");
    }

    // ---- observed Site interface (GPT_FIX 0201): kept apart from the reference, unconfirmed until reconciliation ----

    [Fact]
    public void The_observed_site_interface_has_no_violations_and_stays_unconfirmed()
    {
        var observed = Mapping()["observedSite"]!.AsObject();
        ToolMappingRules.ObservedViolations(Mapping()).Should().BeEmpty();
        ((string)observed["status"]!).Should().Be("unconfirmed", "routes and the stand are unconfirmed until the Railway log reconciliation");
        observed["tools"]!.AsArray().Where(t => (string)t!["kind"]! == "read")
            .Should().OnlyContain(t => (string)t!["status"]! == "unconfirmed");
        observed["tools"]!.AsArray().Select(t => (string)t!["name"]!).Should().BeEquivalentTo(
            "wallet_connection_test", "wallet_currencies", "wallet_daily_finance", "wallet_financial_plan");
    }

    [Fact]
    public void The_mock_connection_test_has_no_operation_and_is_excluded_from_http_success_evidence()
    {
        var mock = ToolMappingRules.Observed(Mapping(), "wallet_connection_test");

        ((string)mock["kind"]!).Should().Be("mock");
        mock["operationId"].Should().BeNull("the mock does not call Wallet");
        mock["candidateOperationId"].Should().BeNull();
        mock["sample"]!.GetValue<bool>().Should().BeTrue();
        mock["callsWallet"]!.GetValue<bool>().Should().BeFalse();
        ToolMappingRules.HttpEvidenceTools(Mapping()).Should().NotContain("wallet_connection_test")
            .And.BeEquivalentTo("wallet_currencies", "wallet_daily_finance", "wallet_financial_plan");
    }

    [Fact]
    public void The_four_reads_map_onto_two_real_site_tools_with_the_same_operations()
    {
        var mapping = Mapping();
        var reference = mapping["tools"]!.AsArray().ToDictionary(t => (string)t!["name"]!, t => (string)t!["operationId"]!);
        var daily = ToolMappingRules.Observed(mapping, "wallet_daily_finance");
        var plan = ToolMappingRules.Observed(mapping, "wallet_financial_plan");

        ToolMappingRules.ReferenceTools(daily).Should().BeEquivalentTo("wallet_get_balance", "wallet_get_daily_limit");
        ToolMappingRules.ReferenceTools(plan).Should().BeEquivalentTo("wallet_get_expenses", "wallet_get_plan");
        ToolMappingRules.ReferenceTools(daily).Should().OnlyContain(r => reference[r] == "getDailyFinance");
        ToolMappingRules.ReferenceTools(plan).Should().OnlyContain(r => reference[r] == "getFinancialPlan");
        ((string)plan["reconciliation"]!["scope"]!).Should().Be("SpendableIncluded");
    }

    [Fact]
    public void The_observed_parameters_are_query_parameters_of_the_candidate_operation_in_openapi()
    {
        ToolMappingRules.OpenApiQueryParameters("getFinancialPlan").Should().BeEquivalentTo("from", "to", "currencyId", "scope", "walletIds");
        ToolMappingRules.OpenApiQueryParameters("getDailyFinance").Should().BeEquivalentTo("currencyId");
        ToolMappingRules.OpenApiQueryParameters("listCurrencies").Should().BeEquivalentTo("cursor", "limit");

        var plan = ToolMappingRules.Observed(Mapping(), "wallet_financial_plan");
        plan["params"]!.AsArray().Select(p => (string)p!["name"]!).Should().Contain("walletIds");
        IntegrationAllowlist.Find((string)plan["candidateOperationId"]!)!.Route.Should().Be((string)plan["candidateRoute"]!);
    }

    [Fact]
    public void A_mock_counted_as_evidence_an_unknown_parameter_or_an_operation_outside_the_allowlist_is_a_violation()
    {
        var mapping = Mapping();
        var mock = ToolMappingRules.Observed(mapping, "wallet_connection_test");
        mock["operationId"] = "listCurrencies";
        mock["httpEvidence"] = true;
        ToolMappingRules.Observed(mapping, "wallet_financial_plan")["params"]!.AsArray().Add(new JsonObject { ["name"] = "walletId" });
        ToolMappingRules.Observed(mapping, "wallet_daily_finance")["candidateOperationId"] = "getUpcomingPayments";

        var violations = ToolMappingRules.ObservedViolations(mapping);
        violations.Should().Contain(v => v.Contains("wallet_connection_test", StringComparison.Ordinal) && v.Contains("operationId", StringComparison.Ordinal));
        violations.Should().Contain(v => v.Contains("wallet_connection_test", StringComparison.Ordinal) && v.Contains("evidence", StringComparison.Ordinal));
        violations.Should().Contain(v => v.Contains("wallet_financial_plan", StringComparison.Ordinal) && v.Contains("walletId ", StringComparison.Ordinal));
        violations.Should().Contain(v => v.Contains("wallet_daily_finance", StringComparison.Ordinal) && v.Contains("getUpcomingPayments", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_documented_error_status_has_a_tool_error_code()
    {
        var statuses = Mapping()["errors"]!.AsArray().Select(e => e!["httpStatus"]?.ToJsonString()).ToList();
        statuses.Should().BeEquivalentTo("400", "401", "403", "404", "429", "\"5xx\"", null);
        Mapping()["errors"]!.AsArray().Select(e => (string)e!["code"]!).Should().OnlyHaveUniqueItems();
    }

    [Theory]
    [InlineData("getUserSettings", "/api/v1/settings", "GET")] // owner-only read
    [InlineData("copyFromProduction", "/api/v1/maintenance/prod-copy", "POST")] // maintenance write
    [InlineData("getUpcomingPayments", "/api/v1/reporting/upcoming-payments", "GET")] // a read outside the allowlist
    public void A_tool_mapped_outside_the_allowlist_is_a_violation(string operationId, string route, string method)
    {
        var mapping = Mapping();
        var tool = mapping["tools"]![1]!.AsObject();
        tool["operationId"] = operationId;
        tool["route"] = route;
        tool["method"] = method;

        ToolMappingRules.Violations(mapping).Should().Contain(v => v.Contains(operationId, StringComparison.Ordinal));
    }

    [Fact]
    public void A_route_or_method_that_differs_from_the_allowlist_is_a_violation()
    {
        var mapping = Mapping();
        mapping["tools"]![1]!["route"] = "/api/v1/reporting/free-funds";
        mapping["tools"]![2]!["method"] = "POST";

        var violations = ToolMappingRules.Violations(mapping);
        violations.Should().Contain(v => v.Contains("wallet_get_balance", StringComparison.Ordinal) && v.Contains("route", StringComparison.Ordinal));
        violations.Should().Contain(v => v.Contains("wallet_get_daily_limit", StringComparison.Ordinal) && v.Contains("GET", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("sum(/data/*/amount)")]
    [InlineData("totals.actual.expense")]
    [InlineData("")]
    public void A_computed_or_non_pointer_output_is_a_violation(string expression)
    {
        var mapping = Mapping();
        mapping["tools"]![3]!["output"]!["expense"] = expression;

        ToolMappingRules.Violations(mapping).Should().Contain(v => v.Contains("wallet_get_expenses", StringComparison.Ordinal));
    }

    [Fact]
    public void A_query_parameter_not_backed_by_a_declared_input_or_a_loose_input_schema_is_a_violation()
    {
        var mapping = Mapping();
        mapping["tools"]![3]!["query"]!.AsArray().Add(new JsonObject { ["name"] = "walletIds", ["fromInput"] = "walletIds" });
        mapping["tools"]![4]!["input"]!["additionalProperties"] = true;

        var violations = ToolMappingRules.Violations(mapping);
        violations.Should().Contain(v => v.Contains("wallet_get_expenses", StringComparison.Ordinal) && v.Contains("walletIds", StringComparison.Ordinal));
        violations.Should().Contain(v => v.Contains("wallet_get_plan", StringComparison.Ordinal) && v.Contains("additionalProperties", StringComparison.Ordinal));
    }
}

/// <summary>Static rules of the #169 tool mapping (single source: docs/integrations/chatgpt-site/tool-mapping.json).</summary>
internal static class ToolMappingRules
{
    public static JsonObject Load()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "docs", "api", "openapi.yaml")))
        {
            directory = directory.Parent;
        }

        directory.Should().NotBeNull("the test runs inside the repository");
        var path = Path.Combine(directory!.FullName, "docs", "integrations", "chatgpt-site", "tool-mapping.json");
        return JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Disallow })!
            .AsObject();
    }

    public static IReadOnlyList<string> Violations(JsonObject mapping)
    {
        var violations = new List<string>();
        if (mapping["rules"]?["readOnly"]?.GetValue<bool>() != true)
        {
            violations.Add("rules.readOnly must be true");
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in mapping["tools"]!.AsArray())
        {
            var tool = node!.AsObject();
            var name = (string?)tool["name"] ?? "(unnamed)";
            if (!names.Add(name))
            {
                violations.Add($"{name}: duplicate tool name");
            }

            var operationId = (string?)tool["operationId"];
            var allowed = IntegrationAllowlist.Find(operationId);
            if (allowed is null)
            {
                violations.Add($"{name}: operationId {operationId} is not in the integration allowlist (ADR-0034 §3)");
            }
            else
            {
                if ((string?)tool["method"] != allowed.Method || allowed.Method != HttpMethods.Get)
                {
                    violations.Add($"{name}: method must be GET as in the allowlist, got {(string?)tool["method"]}");
                }

                if ((string?)tool["route"] != allowed.Route)
                {
                    violations.Add($"{name}: route {(string?)tool["route"]} differs from the allowlist route {allowed.Route}");
                }
            }

            var input = tool["input"]?.AsObject();
            if (input is null || (string?)input["type"] != "object" || input["additionalProperties"]?.GetValue<bool>() != false)
            {
                violations.Add($"{name}: input must be a strict object schema (additionalProperties: false)");
            }

            var declared = input?["properties"]?.AsObject().Select(p => p.Key).ToHashSet(StringComparer.Ordinal) ?? [];
            foreach (var required in input?["required"]?.AsArray().Select(r => (string)r!) ?? [])
            {
                if (!declared.Contains(required))
                {
                    violations.Add($"{name}: required input {required} is not declared");
                }
            }

            foreach (var parameter in tool["query"]?.AsArray() ?? [])
            {
                var fromInput = (string?)parameter!["fromInput"];
                var hasValue = parameter["value"] is not null;
                if (fromInput is null == !hasValue || (fromInput is not null && !declared.Contains(fromInput)))
                {
                    violations.Add($"{name}: query parameter {(string?)parameter["name"]} must be a fixed value or a declared input ({fromInput})");
                }
            }

            foreach (var (field, pointer) in tool["output"]?.AsObject() ?? [])
            {
                var text = pointer?.GetValueKind() == JsonValueKind.String ? (string)pointer! : null;
                if (text is null || !IsJsonPointer(text))
                {
                    violations.Add($"{name}: output {field} must be a JSON Pointer into the response, got '{text}'");
                }
            }
        }

        return violations;
    }

    public static JsonObject Observed(JsonObject mapping, string name) =>
        mapping["observedSite"]!["tools"]!.AsArray().Select(t => t!.AsObject()).Single(t => (string)t["name"]! == name);

    public static IReadOnlyList<string> ReferenceTools(JsonObject observedTool) =>
        observedTool["referenceTools"]?.AsArray().Select(r => (string)r!).ToList() ?? [];

    /// <summary>Observed Site tools whose call may count as HTTP success evidence (a real Wallet request, never a mock).</summary>
    public static IReadOnlyList<string> HttpEvidenceTools(JsonObject mapping) =>
        mapping["observedSite"]!["tools"]!.AsArray().Select(t => t!.AsObject())
            .Where(t => t["httpEvidence"]?.GetValue<bool>() == true && (string?)t["kind"] == "read" && t["sample"]?.GetValue<bool>() != true)
            .Select(t => (string)t["name"]!).ToList();

    /// <summary>
    /// The observed interface of the connected Site: a mock has no operation and is never evidence; a read names a candidate
    /// allowlisted operation with its route, takes only query parameters of that operation in docs/api/openapi.yaml and
    /// points to reference tools of the same operation.
    /// </summary>
    public static IReadOnlyList<string> ObservedViolations(JsonObject mapping)
    {
        var violations = new List<string>();
        var observed = mapping["observedSite"]?.AsObject();
        if (observed is null)
        {
            return ["observedSite is missing"];
        }

        var reference = mapping["tools"]!.AsArray().ToDictionary(t => (string)t!["name"]!, t => (string?)t!["operationId"]);
        foreach (var node in observed["tools"]!.AsArray())
        {
            var tool = node!.AsObject();
            var name = (string?)tool["name"] ?? "(unnamed)";
            var kind = (string?)tool["kind"];
            var evidence = tool["httpEvidence"]?.GetValue<bool>() == true;
            if (kind == "mock" || tool["sample"]?.GetValue<bool>() == true)
            {
                if (tool["operationId"] is not null || tool["candidateOperationId"] is not null)
                {
                    violations.Add($"{name}: a mock tool must not have an operationId");
                }

                if (evidence)
                {
                    violations.Add($"{name}: a mock tool is not HTTP success evidence");
                }

                continue;
            }

            var candidate = (string?)tool["candidateOperationId"];
            var allowed = IntegrationAllowlist.Find(candidate);
            if (allowed is null)
            {
                violations.Add($"{name}: candidate operationId {candidate} is not in the integration allowlist (ADR-0034 §3)");
                continue;
            }

            if ((string?)tool["candidateRoute"] != allowed.Route)
            {
                violations.Add($"{name}: candidate route {(string?)tool["candidateRoute"]} differs from the allowlist route {allowed.Route}");
            }

            var parameters = OpenApiQueryParameters(candidate!);
            foreach (var parameter in tool["params"]?.AsArray().Select(p => (string)p!["name"]!) ?? [])
            {
                if (!parameters.Contains(parameter))
                {
                    violations.Add($"{name}: parameter {parameter} is not a query parameter of {candidate} in docs/api/openapi.yaml");
                }
            }

            foreach (var referenceTool in ReferenceTools(tool))
            {
                if (!reference.TryGetValue(referenceTool, out var op) || op != candidate)
                {
                    violations.Add($"{name}: reference tool {referenceTool} is not a reference tool of {candidate}");
                }
            }
        }

        return violations;
    }

    /// <summary>Query parameter names of an operation in docs/api/openapi.yaml (inline and components/parameters refs).</summary>
    public static IReadOnlySet<string> OpenApiQueryParameters(string operationId)
    {
        var lines = File.ReadAllLines(Path.Combine(RepositoryRoot(), "docs", "api", "openapi.yaml"));
        var at = Array.FindIndex(lines, l => l.Trim() == $"operationId: {operationId}");
        at.Should().BeGreaterThan(0, $"{operationId} is in openapi.yaml");
        var start = at;
        while (!System.Text.RegularExpressions.Regex.IsMatch(lines[start], @"^    (get|post|put|patch|delete):"))
        {
            start--;
        }

        var result = new HashSet<string>(StringComparer.Ordinal);
        for (var i = start + 1; i < lines.Length && !System.Text.RegularExpressions.Regex.IsMatch(lines[i], @"^(  /|    (get|post|put|patch|delete):)"); i++)
        {
            var inline = System.Text.RegularExpressions.Regex.Match(lines[i], @"^        - name: (\w+)$");
            if (inline.Success && i + 1 < lines.Length && lines[i + 1].Trim() == "in: query")
            {
                result.Add(inline.Groups[1].Value);
            }

            var reference = System.Text.RegularExpressions.Regex.Match(lines[i], @"^        - \$ref: ""#/components/parameters/(\w+)""");
            if (reference.Success)
            {
                var definition = Array.FindIndex(lines, l => l == $"    {reference.Groups[1].Value}:");
                if (definition > 0 && lines[definition + 2].Trim() == "in: query")
                {
                    result.Add(lines[definition + 1].Trim()["name: ".Length..]);
                }
            }
        }

        return result;
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "docs", "api", "openapi.yaml")))
        {
            directory = directory.Parent;
        }

        directory.Should().NotBeNull("the test runs inside the repository");
        return directory!.FullName;
    }

    /// <summary>RFC 6901 pointer with plain property/index tokens — no wildcards, functions or expressions.</summary>
    private static bool IsJsonPointer(string text) =>
        System.Text.RegularExpressions.Regex.IsMatch(text, @"^(/[A-Za-z0-9_]+)+$");
}
