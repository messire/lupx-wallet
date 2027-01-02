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
/// A tool mapped outside the allowlist fails <see cref="ToolMappingRules.Violations"/>.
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
    public void The_four_reads_of_the_issue_and_the_connection_test_are_mapped_to_the_documented_operations()
    {
        var tools = Mapping()["tools"]!.AsArray().ToDictionary(t => (string)t!["name"]!, t => t!.AsObject());

        tools.Keys.Should().BeEquivalentTo(
            "wallet_connection_test", "wallet_get_balance", "wallet_get_daily_limit", "wallet_get_expenses", "wallet_get_plan");
        ((string)tools["wallet_connection_test"]["operationId"]!).Should().Be("listCurrencies");
        ((string)tools["wallet_get_balance"]["operationId"]!).Should().Be("getDailyFinance");
        ((string)tools["wallet_get_daily_limit"]["operationId"]!).Should().Be("getDailyFinance");
        ((string)tools["wallet_get_expenses"]["operationId"]!).Should().Be("getFinancialPlan");
        ((string)tools["wallet_get_plan"]["operationId"]!).Should().Be("getFinancialPlan");

        // Expenses are the ready total of the plan at the operation-date rate — not a sum the adapter builds from listOperations.
        ((string)tools["wallet_get_expenses"]["output"]!["expense"]!).Should().Be("/totals/actual/expenseHistorical");
        ((string)tools["wallet_get_daily_limit"]["output"]!["dailyLimit"]!).Should().Be("/dailyLimit/amount");
        ((string)tools["wallet_get_balance"]["output"]!["free"]!).Should().Be("/balances/free");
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

    /// <summary>RFC 6901 pointer with plain property/index tokens — no wildcards, functions or expressions.</summary>
    private static bool IsJsonPointer(string text) =>
        System.Text.RegularExpressions.Regex.IsMatch(text, @"^(/[A-Za-z0-9_]+)+$");
}
