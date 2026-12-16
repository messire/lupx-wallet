using System.Text;
using System.Text.Json;
using FluentAssertions;

namespace LupexWallet.IntegrationTests.Reporting;

/// <summary>
/// Сверка ответа GET /reporting/financial-plan со схемами FinancialPlan* из docs/api/openapi.yaml (источник истины,
/// issue #58 P2.6). Читается только раздел components.schemas с именами FinancialPlan* — подмножество YAML этого файла
/// (блочные отображения, однострочные flow-отображения и списки, свёрнутые описания, `oneOf` из `$ref` и `type: "null"`).
/// Проверка в обе стороны: каждое поле схемы есть в ответе (и required, и необязательные), лишних полей нет; типы,
/// nullable, enum, массивы. <see cref="Seen"/> — пути полей, хотя бы раз встреченных с непустым значением (для сверки
/// «каждое поле схемы проверено на живом ответе»).
/// </summary>
internal sealed class FinancialPlanContract
{
    private static readonly Lazy<Dictionary<string, Dictionary<string, object?>>> Schemas = new(Load);

    private readonly Dictionary<string, Dictionary<string, object?>> _schemas;

    private FinancialPlanContract(Dictionary<string, Dictionary<string, object?>> schemas) => _schemas = schemas;

    /// <summary>Новый проверяющий со своим <see cref="Seen"/>; схемы читаются один раз на процесс.</summary>
    public static FinancialPlanContract Create() => new(Schemas.Value);

    /// <summary>Пути "Схема.поле" (вложенные — через точку, элемент массива — "[]"), встреченные с непустым значением.</summary>
    public HashSet<string> Seen { get; } = [];

    /// <summary>Все пути полей схем FinancialPlan*, достижимых из FinancialPlan.</summary>
    public IReadOnlyCollection<string> AllPaths()
    {
        var paths = new HashSet<string>();
        foreach (var (name, schema) in _schemas.Where(s => s.Key.StartsWith("FinancialPlan", StringComparison.Ordinal)))
        {
            CollectPaths(name, schema, paths);
        }

        return paths;
    }

    public void Validate(JsonElement plan) => ValidateRef("FinancialPlan", plan, "$");

    /// <summary>R2: GET /reporting/daily-finance against the DailyFinance* schemas of the same file.</summary>
    public void ValidateDailyFinance(JsonElement model) => ValidateRef("DailyFinance", model, "$");

    /// <summary>R3: GET /reporting/fund-contributions against the FundContributions schema.</summary>
    public void ValidateFundContributions(JsonElement model) => ValidateRef("FundContributions", model, "$");

    /// <summary>R3: an element of GET /funds/contribution-executions against the FundContributionExecution schema.</summary>
    public void ValidateFundContributionExecution(JsonElement model) => ValidateRef("FundContributionExecution", model, "$");

    /// <summary>R4: a saved financial plan (GET/POST/PATCH/PUT /financial-plans…) against the SavedFinancialPlan schema.</summary>
    public void ValidateSavedPlan(JsonElement model) => ValidateRef("SavedFinancialPlan", model, "$");

    /// <summary>R4: an approved revision against the SavedFinancialPlanRevision schema.</summary>
    public void ValidateSavedPlanRevision(JsonElement model) => ValidateRef("SavedFinancialPlanRevision", model, "$");

    /// <summary>R4: GET /reporting/financial-plans/{id}/rolling-forecast against the SavedFinancialPlanExpansion schema.</summary>
    public void ValidateSavedPlanExpansion(JsonElement model) => ValidateRef("SavedFinancialPlanExpansion", model, "$");

    /// <summary>R5: GET /reporting/financial-plans/{id}/matrix against the SavedFinancialPlanMatrix schema.</summary>
    public void ValidateSavedPlanMatrix(JsonElement model) => ValidateRef("SavedFinancialPlanMatrix", model, "$");

    // ---- Валидация ----

    private void ValidateRef(string name, JsonElement value, string where)
    {
        switch (name)
        {
            case "Money":
                value.ValueKind.Should().Be(JsonValueKind.Object, $"{where}: Money");
                value.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(["amount", "currencyId"], $"{where}: поля Money");
                decimal.TryParse(value.GetProperty("amount").GetString(), System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.InvariantCulture, out _).Should().BeTrue($"{where}.amount — десятичная строка");
                value.GetProperty("currencyId").TryGetGuid(out _).Should().BeTrue($"{where}.currencyId — uuid");
                return;
            case "NullableMoney":
                if (value.ValueKind != JsonValueKind.Null)
                {
                    ValidateRef("Money", value, where);
                }

                return;
        }

        _schemas.Should().ContainKey(name, $"{where}: схема {name} есть в openapi.yaml");
        Validate(_schemas[name], value, where, name);
    }

    private void Validate(Dictionary<string, object?> schema, JsonElement value, string where, string path)
    {
        if (schema.TryGetValue("$ref", out var reference))
        {
            ValidateRef(RefName(reference), value, where);
            return;
        }

        if (schema.TryGetValue("oneOf", out var oneOf))
        {
            var alternatives = ((List<object?>)oneOf!).Cast<Dictionary<string, object?>>().ToList();
            if (value.ValueKind == JsonValueKind.Null)
            {
                alternatives.Should().Contain(a => Types(a).Contains("null"), $"{where}: null допустим");
                return;
            }

            Validate(alternatives.Single(a => !Types(a).Contains("null")), value, where, path);
            return;
        }

        var types = Types(schema);
        if (value.ValueKind == JsonValueKind.Null)
        {
            types.Should().Contain("null", $"{where}: null недопустим по схеме");
            return;
        }

        if (schema.TryGetValue("properties", out var properties) || types.Contains("object"))
        {
            value.ValueKind.Should().Be(JsonValueKind.Object, where);
            if (properties is null && schema.TryGetValue("additionalProperties", out var open) && open is "true" or true)
            {
                // A free-form object (e.g. the per-action history diff of #114): its shape depends on the action.
                return;
            }

            var declared = (Dictionary<string, object?>)(properties ?? new Dictionary<string, object?>());
            var required = schema.TryGetValue("required", out var r) ? ((List<object?>)r!).Cast<string>().ToList() : [];
            var actual = value.EnumerateObject().Select(p => p.Name).ToList();
            actual.Should().BeEquivalentTo(declared.Keys, $"{where}: набор полей ответа = набор полей схемы {path}");
            required.Should().BeSubsetOf(declared.Keys, $"{path}: required ⊆ properties");
            foreach (var (name, child) in declared)
            {
                var element = value.GetProperty(name);
                if (element.ValueKind != JsonValueKind.Null && !(element.ValueKind == JsonValueKind.Array && element.GetArrayLength() == 0))
                {
                    Seen.Add($"{path}.{name}");
                }

                Validate((Dictionary<string, object?>)child!, element, $"{where}.{name}", $"{path}.{name}");
            }

            return;
        }

        if (types.Contains("array"))
        {
            value.ValueKind.Should().Be(JsonValueKind.Array, where);
            var items = (Dictionary<string, object?>)schema["items"]!;
            var index = 0;
            foreach (var item in value.EnumerateArray())
            {
                Validate(items, item, $"{where}[{index++}]", $"{path}[]");
            }

            return;
        }

        if (schema.TryGetValue("enum", out var values))
        {
            value.ValueKind.Should().Be(JsonValueKind.String, where);
            ((List<object?>)values!).Cast<string>().Should().Contain(value.GetString(), $"{where}: значение из enum");
            return;
        }

        if (types.Contains("string"))
        {
            value.ValueKind.Should().Be(JsonValueKind.String, where);
            switch (schema.GetValueOrDefault("format") as string)
            {
                case "uuid":
                    value.TryGetGuid(out _).Should().BeTrue($"{where}: uuid");
                    break;
                case "date":
                    DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", out _).Should().BeTrue($"{where}: date");
                    break;
            }
        }
        else if (types.Contains("integer"))
        {
            value.TryGetInt64(out _).Should().BeTrue($"{where}: integer");
        }
        else if (types.Contains("boolean"))
        {
            value.ValueKind.Should().BeOneOf([JsonValueKind.True, JsonValueKind.False], where);
        }
    }

    private static List<string> Types(Dictionary<string, object?> schema) =>
        schema.GetValueOrDefault("type") switch
        {
            string single => [single],
            List<object?> many => many.Cast<string>().ToList(),
            _ => [],
        };

    private static string RefName(object? reference) => ((string)reference!).Split('/').Last();

    private void CollectPaths(string path, Dictionary<string, object?> schema, HashSet<string> paths)
    {
        if (schema.TryGetValue("properties", out var properties))
        {
            foreach (var (name, child) in (Dictionary<string, object?>)properties!)
            {
                paths.Add($"{path}.{name}");
                CollectPaths($"{path}.{name}", (Dictionary<string, object?>)child!, paths);
            }
        }

        if (schema.TryGetValue("items", out var items))
        {
            CollectPaths($"{path}[]", (Dictionary<string, object?>)items!, paths);
        }
    }

    // ---- Подмножество YAML ----

    private static Dictionary<string, Dictionary<string, object?>> Load()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "docs", "api", "openapi.yaml")))
        {
            directory = directory.Parent;
        }

        directory.Should().NotBeNull("docs/api/openapi.yaml находится выше каталога сборки тестов");
        var lines = File.ReadAllLines(Path.Combine(directory!.FullName, "docs", "api", "openapi.yaml"));
        var schemas = new Dictionary<string, Dictionary<string, object?>>();
        var inSchemas = false;
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i] == "  schemas:")
            {
                inSchemas = true;
                continue;
            }

            if (!inSchemas || !(lines[i].StartsWith("    FinancialPlan", StringComparison.Ordinal) || lines[i].StartsWith("    DailyFinance", StringComparison.Ordinal) || lines[i].StartsWith("    FundContribution", StringComparison.Ordinal) || lines[i].StartsWith("    SavedFinancialPlan", StringComparison.Ordinal)) || !lines[i].EndsWith(':'))
            {
                continue;
            }

            var name = lines[i].Trim().TrimEnd(':');
            var block = new List<string>();
            for (var j = i + 1; j < lines.Length && (lines[j].Trim().Length == 0 || Indent(lines[j]) > 4); j++)
            {
                block.Add(lines[j]);
            }

            var position = 0;
            schemas[name] = ParseMap(block, ref position, 6);
        }

        schemas.Should().ContainKey("FinancialPlan");
        return schemas;
    }

    private static int Indent(string line) => line.Length - line.TrimStart(' ').Length;

    private static Dictionary<string, object?> ParseMap(List<string> lines, ref int position, int indent)
    {
        var map = new Dictionary<string, object?>();
        while (position < lines.Count)
        {
            var line = lines[position];
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith('#'))
            {
                position++;
                continue;
            }

            if (Indent(line) < indent)
            {
                break;
            }

            var text = line.Trim();
            var colon = KeyColon(text);
            var key = text[..colon].Trim().Trim('"');
            var rest = text[(colon + 1)..].Trim();
            position++;
            if (rest.Length == 0)
            {
                map[key] = NextIsSequence(lines, position, indent)
                    ? ParseSequence(lines, ref position, indent + 2)
                    : ParseMap(lines, ref position, indent + 2);
            }
            else
            {
                map[key] = rest is ">" or "|" or ">-" or "|-" ? "" : ParseFlow(rest);
                SkipContinuation(lines, ref position, indent);
            }
        }

        return map;
    }

    private static bool NextIsSequence(List<string> lines, int position, int indent)
    {
        while (position < lines.Count && lines[position].Trim().Length == 0)
        {
            position++;
        }

        return position < lines.Count && Indent(lines[position]) > indent && lines[position].TrimStart().StartsWith("- ", StringComparison.Ordinal);
    }

    private static List<object?> ParseSequence(List<string> lines, ref int position, int indent)
    {
        var list = new List<object?>();
        while (position < lines.Count && Indent(lines[position]) >= indent && lines[position].TrimStart().StartsWith("- ", StringComparison.Ordinal))
        {
            var item = lines[position].TrimStart()[2..].Trim();
            position++;
            list.Add(KeyColon(item) is var colon and > 0
                ? new Dictionary<string, object?> { [item[..colon].Trim()] = ParseFlow(item[(colon + 1)..].Trim()) }
                : ParseFlow(item));
        }

        return list;
    }

    private static void SkipContinuation(List<string> lines, ref int position, int indent)
    {
        while (position < lines.Count && (lines[position].Trim().Length == 0 || Indent(lines[position]) > indent))
        {
            position++;
        }
    }

    /// <summary>Позиция двоеточия ключа (вне кавычек и скобок); −1, если это не пара «ключ: значение».</summary>
    private static int KeyColon(string text)
    {
        var quote = '\0';
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quote != '\0')
            {
                if (c == quote)
                {
                    quote = '\0';
                }
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (c is '{' or '[')
            {
                return -1;
            }
            else if (c == ':' && (i + 1 == text.Length || text[i + 1] == ' '))
            {
                return i;
            }
        }

        return -1;
    }

    private static object? ParseFlow(string text)
    {
        var position = 0;
        return ParseFlowValue(text, ref position, plainStops: "");
    }

    private static object? ParseFlowValue(string text, ref int position, string plainStops)
    {
        while (position < text.Length && text[position] == ' ')
        {
            position++;
        }

        if (position >= text.Length)
        {
            return "";
        }

        switch (text[position])
        {
            case '{':
            {
                position++;
                var map = new Dictionary<string, object?>();
                while (true)
                {
                    SkipSpaces(text, ref position);
                    if (text[position] == '}')
                    {
                        position++;
                        return map;
                    }

                    var key = (string)ParseFlowValue(text, ref position, ":")!;
                    position++; // ':'
                    map[key] = ParseFlowValue(text, ref position, ",}");
                    SkipSpaces(text, ref position);
                    if (text[position] == ',')
                    {
                        position++;
                    }
                }
            }

            case '[':
            {
                position++;
                var list = new List<object?>();
                while (true)
                {
                    SkipSpaces(text, ref position);
                    if (text[position] == ']')
                    {
                        position++;
                        return list;
                    }

                    list.Add(ParseFlowValue(text, ref position, ",]"));
                    SkipSpaces(text, ref position);
                    if (text[position] == ',')
                    {
                        position++;
                    }
                }
            }

            case '"' or '\'':
            {
                var quote = text[position++];
                var builder = new StringBuilder();
                while (text[position] != quote)
                {
                    if (text[position] == '\\' && quote == '"')
                    {
                        position++;
                    }

                    builder.Append(text[position++]);
                }

                position++;
                return builder.ToString();
            }

            default:
            {
                var start = position;
                while (position < text.Length && !plainStops.Contains(text[position]))
                {
                    position++;
                }

                return text[start..position].Trim();
            }
        }
    }

    private static void SkipSpaces(string text, ref int position)
    {
        while (position < text.Length && text[position] == ' ')
        {
            position++;
        }
    }
}
