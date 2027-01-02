using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using LupexWallet.Api.Auth.Integration;

namespace LupexWallet.IntegrationTests.Auth;

/// <summary>
/// #169: a reference, test-only implementation of the ChatGPT Site adapter driven by
/// docs/integrations/chatgpt-site/tool-mapping.json (the single source the owner compares the Site with). It validates the
/// tool input strictly, calls the mapped allowlisted GET with the read credential, copies the response values by JSON
/// Pointer without any recalculation and maps HTTP errors to tool errors. It is not deployed anywhere: the real adapter
/// lives in the owner's ChatGPT Site; this class only makes the mapping executable on synthetic data.
/// </summary>
internal sealed class ReferenceSiteAdapter(HttpClient http, JsonObject mapping)
{
    public static JsonObject LoadMapping()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "docs", "api", "openapi.yaml")))
        {
            directory = directory.Parent;
        }

        var path = Path.Combine(directory!.FullName, "docs", "integrations", "chatgpt-site", "tool-mapping.json");
        return JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    }

    /// <summary>
    /// A tool result counts as HTTP success evidence of a Site → Wallet call only if it is not a sample, names an
    /// operationId and carries HTTP 200 with a correlation id (the key of the Railway access-log line). A mock never does.
    /// </summary>
    public static bool IsHttpSuccessEvidence(JsonObject result) =>
        result["sample"]?.GetValue<bool>() == false
        && !string.IsNullOrEmpty((string?)result["operationId"])
        && result["httpStatus"]?.GetValue<int>() == 200
        && !string.IsNullOrEmpty((string?)result["correlationId"])
        && result["error"] is null;

    /// <summary>
    /// Emulates a tool of the observed Site interface (observedSite in the mapping): the mock connection test answers a
    /// sample without any request; a read sends its parameters as query to the candidate route and returns the raw body.
    /// Test-only: it shows which Wallet call such a tool would leave in the log, not what the real Site does.
    /// </summary>
    public async Task<JsonObject> CallObservedAsync(string toolName, IReadOnlyList<KeyValuePair<string, string>>? input = null)
    {
        var tool = mapping["observedSite"]!["tools"]!.AsArray().Select(t => t!.AsObject()).Single(t => (string)t["name"]! == toolName);
        if ((string?)tool["kind"] == "mock")
        {
            return new JsonObject
            {
                ["tool"] = toolName, ["operationId"] = null, ["httpStatus"] = null, ["correlationId"] = null, ["sample"] = true,
                ["data"] = new JsonObject { ["message"] = "sample" },
            };
        }

        var query = (input ?? []).Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}").ToList();
        using var response = await http.GetAsync((string)tool["candidateRoute"]! + (query.Count == 0 ? string.Empty : "?" + string.Join('&', query)));
        var body = await response.Content.ReadAsStringAsync();
        return new JsonObject
        {
            ["tool"] = toolName,
            ["operationId"] = (string)tool["candidateOperationId"]!,
            ["httpStatus"] = (int)response.StatusCode,
            ["correlationId"] = response.Headers.TryGetValues(IntegrationProblems.CorrelationHeader, out var ids) ? ids.Single() : null,
            ["sample"] = false,
            ["data"] = response.StatusCode == HttpStatusCode.OK ? JsonNode.Parse(body) : null,
        };
    }

    /// <summary>The value at a reference output pointer of <paramref name="referenceTool"/> inside a raw Wallet response.</summary>
    public JsonNode? ReferenceOutput(string referenceTool, string field, JsonNode? response) =>
        Resolve(response, (string)Tool(referenceTool)["output"]![field]!);

    public JsonObject Tool(string name) =>
        mapping["tools"]!.AsArray().Select(t => t!.AsObject()).Single(t => (string)t["name"]! == name);

    /// <summary>The request URL (route + query) the tool sends for the input — relative to the fixed Wallet API origin.</summary>
    public string BuildUrl(JsonObject tool, IReadOnlyDictionary<string, string> input)
    {
        var query = new List<string>();
        foreach (var parameter in tool["query"]!.AsArray())
        {
            var name = (string)parameter!["name"]!;
            string? value = parameter["value"] is { } fixedValue
                ? (string)fixedValue!
                : input.TryGetValue((string)parameter["fromInput"]!, out var given) ? given : null;
            if (value is not null)
            {
                query.Add($"{Uri.EscapeDataString(name)}={Uri.EscapeDataString(value)}");
            }
        }

        return (string)tool["route"]! + (query.Count == 0 ? string.Empty : "?" + string.Join('&', query));
    }

    public async Task<JsonObject> CallAsync(string toolName, IReadOnlyDictionary<string, string>? input = null)
    {
        input ??= new Dictionary<string, string>();
        var tool = Tool(toolName);
        var operationId = (string)tool["operationId"]!;
        var result = new JsonObject { ["tool"] = toolName, ["operationId"] = operationId, ["sample"] = false };

        var inputError = ValidateInput(tool, input);
        if (inputError is not null)
        {
            result["httpStatus"] = null;
            result["correlationId"] = null;
            result["error"] = new JsonObject { ["code"] = "invalid_input", ["detail"] = inputError };
            return result;
        }

        HttpResponseMessage response;
        try
        {
            response = await http.GetAsync(BuildUrl(tool, input));
        }
        catch (TaskCanceledException)
        {
            result["httpStatus"] = null;
            result["correlationId"] = null;
            result["error"] = new JsonObject { ["code"] = ErrorCode(null) };
            return result;
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            var status = (int)response.StatusCode;
            result["httpStatus"] = status;
            result["correlationId"] = response.Headers.TryGetValues(IntegrationProblems.CorrelationHeader, out var ids) ? ids.Single() : null;

            if (response.StatusCode == HttpStatusCode.OK)
            {
                var json = JsonNode.Parse(body);
                var data = new JsonObject();
                foreach (var (field, pointer) in tool["output"]!.AsObject())
                {
                    data[field] = Resolve(json, (string)pointer!)?.DeepClone();
                }

                result["data"] = data;
                return result;
            }

            var error = new JsonObject { ["code"] = ErrorCode(status) };
            JsonObject? problem = null;
            try
            {
                problem = string.IsNullOrWhiteSpace(body) ? null : JsonNode.Parse(body) as JsonObject;
            }
            catch (JsonException)
            {
                // A non-JSON error body is not passed through.
            }

            foreach (var field in PassThrough(status))
            {
                if (field == "Retry-After")
                {
                    error["retryAfterSeconds"] = response.Headers.RetryAfter?.Delta is { } delta
                        ? (int)delta.TotalSeconds
                        : null;
                }
                else if (problem?[field] is { } value)
                {
                    error[field] = value.DeepClone();
                }
            }

            result["error"] = error;
            return result;
        }
    }

    private JsonObject? ErrorEntry(int? status) =>
        mapping["errors"]!.AsArray().Select(e => e!.AsObject()).SingleOrDefault(e => status switch
        {
            null => e["httpStatus"] is null,
            >= 500 => e["httpStatus"]?.ToJsonString() == "\"5xx\"",
            _ => e["httpStatus"]?.ToJsonString() == status.Value.ToString(CultureInfo.InvariantCulture),
        });

    private string ErrorCode(int? status) => (string?)ErrorEntry(status)?["code"] ?? "unexpected_status";

    private IEnumerable<string> PassThrough(int status) =>
        ErrorEntry(status)?["passThrough"]?.AsArray().Select(f => (string)f!) ?? [];

    private static string? ValidateInput(JsonObject tool, IReadOnlyDictionary<string, string> input)
    {
        var schema = tool["input"]!.AsObject();
        var properties = schema["properties"]!.AsObject();
        foreach (var key in input.Keys)
        {
            if (!properties.ContainsKey(key))
            {
                return $"unknown input {key}";
            }
        }

        foreach (var required in schema["required"]!.AsArray().Select(r => (string)r!))
        {
            if (!input.ContainsKey(required))
            {
                return $"missing input {required}";
            }
        }

        foreach (var (key, value) in input)
        {
            var valid = (string?)properties[key]!["format"] switch
            {
                _ when (string?)properties[key]!["type"] == "integer" => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _),
                "date" => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
                "uuid" => Guid.TryParseExact(value, "D", out _),
                _ => true,
            };
            if (!valid)
            {
                return $"invalid {key}";
            }
        }

        return null;
    }

    /// <summary>RFC 6901 pointer (plain tokens). A missing property means the contract drifted — the test fails loudly.</summary>
    private static JsonNode? Resolve(JsonNode? json, string pointer)
    {
        var current = json;
        foreach (var token in pointer.Split('/').Skip(1))
        {
            current = current switch
            {
                JsonObject obj when obj.ContainsKey(token) => obj[token],
                JsonArray array when int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i < array.Count => array[i],
                _ => throw new InvalidOperationException($"pointer {pointer} does not resolve in the Wallet API response"),
            };
        }

        return current;
    }
}
