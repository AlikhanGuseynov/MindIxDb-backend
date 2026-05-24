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
                        : null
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
            return trimmed;

        var lines = trimmed
            .Split('\n')
            .Where(line => !line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            .ToArray();
        return string.Join('\n', lines).Trim();
    }
}
