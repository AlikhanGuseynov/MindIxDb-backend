using System.Text;
using System.Text.Json;
using MindIxDb.Application.Orchestration;
using MindIxDb.Shared.Utils;

public sealed class SqlGenerationTool : ISqlGenerationTool
{
    private readonly IAiProviderFactory _aiFactory;
    private readonly IPromptBuilder _promptBuilder;

    public SqlGenerationTool(IAiProviderFactory aiFactory, IPromptBuilder promptBuilder)
    {
        _aiFactory = aiFactory;
        _promptBuilder = promptBuilder;
    }

    public async Task<AgentToolRequest> GenerateAsync(AgentExecutionContext context, AgentExecutionStep step, CancellationToken ct)
    {
        var ai = _aiFactory.GetProvider(AiModel.Gpt41Mini);
        var schema = await _promptBuilder.BuildSchemaDescription(context.ProjectId, context.DatabaseId, context.UserId);
        var priorObservations = context.Results.Values.Where(x => step.DependsOn.Contains(x.StepId)).ToArray();
        var prompt = _promptBuilder.BuildSqlGenerationPrompt(
            context.UserInput,
            schema,
            step,
            priorObservations,
            context.DefaultRowLimit);

        var raw = await ai.GenerateAnswerAsync(prompt, ct);
        var normalized = NormalizeJson(raw);

        try
        {
            using var doc = JsonDocument.Parse(normalized);
            var root = doc.RootElement;
            var sql = root.GetProperty("sql").GetString() ?? throw new InvalidOperationException("SQL is required");
            sql = KeepFirstSqlStatement(sql);
            var rowLimit = root.TryGetProperty("rowLimit", out var rowLimitEl) && rowLimitEl.ValueKind == JsonValueKind.Number
                ? rowLimitEl.GetInt32()
                : context.DefaultRowLimit;
            var safeSql = SqlGuard.EnsureSelectWithLimit(sql, rowLimit);

            return new AgentToolRequest(
                step.Id,
                "SqlExecution",
                safeSql,
                rowLimit,
                step.AttemptCount,
                new Dictionary<string, string?>
                {
                    ["goal"] = step.Goal,
                    ["stepType"] = step.Type,
                    ["analyticalPurpose"] = step.Metadata.TryGetValue("analyticalPurpose", out var purpose)
                        ? purpose
                        : null,
                    ["hypothesisId"] = step.Metadata.TryGetValue("hypothesisId", out var hypothesisId)
                        ? hypothesisId
                        : null,
                    ["hypothesis"] = ReadStepArgString(step, "hypothesis"),
                    ["expectedEvidence"] = ReadStepArgString(step, "expectedEvidence")
                });
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Failed to generate valid SQL for step '{step.Id}': {ex.Message}", ex);
        }
    }

    private static string NormalizeJson(string raw)
    {
        var trimmed = raw.Trim();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal))
            return EscapeControlCharactersInsideJsonStrings(trimmed);

        var lines = trimmed
            .Split('\n')
            .Where(line => !line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            .ToArray();
        return EscapeControlCharactersInsideJsonStrings(string.Join('\n', lines).Trim());
    }

    private static string EscapeControlCharactersInsideJsonStrings(string json)
    {
        var sb = new StringBuilder(json.Length);
        var inString = false;
        var escaped = false;

        foreach (var ch in json)
        {
            if (escaped)
            {
                sb.Append(ch);
                escaped = false;
                continue;
            }

            if (ch == '\\' && inString)
            {
                sb.Append(ch);
                escaped = true;
                continue;
            }

            if (ch == '"')
            {
                inString = !inString;
                sb.Append(ch);
                continue;
            }

            if (inString)
            {
                sb.Append(ch switch
                {
                    '\n' => "\\n",
                    '\r' => "\\r",
                    '\t' => "\\t",
                    _ when char.IsControl(ch) => $"\\u{(int)ch:x4}",
                    _ => ch
                });
                continue;
            }

            sb.Append(ch);
        }

        return sb.ToString();
    }

    private static string KeepFirstSqlStatement(string sql)
    {
        var trimmed = sql.Trim();
        var firstSeparator = FindFirstStatementSeparator(trimmed);
        if (firstSeparator < 0)
            return trimmed.TrimEnd(';');

        return trimmed[..firstSeparator].Trim();
    }

    private static int FindFirstStatementSeparator(string sql)
    {
        var inSingleQuote = false;
        var inDoubleQuote = false;
        var escaped = false;

        for (var i = 0; i < sql.Length; i++)
        {
            var ch = sql[i];

            if (escaped)
            {
                escaped = false;
                continue;
            }

            if (ch == '\\' && (inSingleQuote || inDoubleQuote))
            {
                escaped = true;
                continue;
            }

            if (ch == '\'' && !inDoubleQuote)
            {
                inSingleQuote = !inSingleQuote;
                continue;
            }

            if (ch == '"' && !inSingleQuote)
            {
                inDoubleQuote = !inDoubleQuote;
                continue;
            }

            if (ch != ';' || inSingleQuote || inDoubleQuote)
                continue;

            var rest = sql[(i + 1)..];
            if (string.IsNullOrWhiteSpace(rest))
                return -1;

            return i;
        }

        return -1;
    }

    private static string? ReadStepArgString(AgentExecutionStep step, string propertyName)
    {
        if (!step.Args.HasValue)
            return null;

        var args = step.Args.Value;
        return args.ValueKind == JsonValueKind.Object &&
               args.TryGetProperty(propertyName, out var element) &&
               element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;
    }
}
