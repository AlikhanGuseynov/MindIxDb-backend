using System.Text.Json;
using MindIxDb.Application.Orchestration;

public sealed class ResultInterpreter : IResultInterpreter
{
    private readonly IAiProviderFactory _aiFactory;
    private readonly IPromptBuilder _promptBuilder;

    public ResultInterpreter(IAiProviderFactory aiFactory, IPromptBuilder promptBuilder)
    {
        _aiFactory = aiFactory;
        _promptBuilder = promptBuilder;
    }

    public async Task<AgentStepObservation> InterpretAsync(
        AgentExecutionContext context,
        AgentExecutionStep step,
        AgentToolRequest request,
        string executionResult,
        CancellationToken ct)
    {
        var heuristic = BuildHeuristicObservation(step, executionResult);
        try
        {
            var ai = _aiFactory.GetProvider(AiModel.Gpt41Mini);
            var prompt = _promptBuilder.BuildObservationPrompt(context.UserInput, step, request.Sql, executionResult);
            var raw = await ai.GenerateAnswerAsync(prompt, ct);
            var normalized = NormalizeJson(raw);
            using var doc = JsonDocument.Parse(normalized);
            var root = doc.RootElement;

            return new AgentStepObservation
            {
                StepId = step.Id,
                Outcome = root.TryGetProperty("outcome", out var outcomeEl) ? outcomeEl.GetString() ?? heuristic.Outcome : heuristic.Outcome,
                Text = root.TryGetProperty("text", out var textEl) ? textEl.GetString() ?? heuristic.Text : heuristic.Text,
                RetryRecommended = root.TryGetProperty("retryRecommended", out var retryEl) && retryEl.ValueKind == JsonValueKind.True,
                ReplanRecommended = root.TryGetProperty("replanRecommended", out var replanEl) && replanEl.ValueKind == JsonValueKind.True,
                ConfidenceScore = root.TryGetProperty("confidenceScore", out var confidenceEl) && confidenceEl.ValueKind == JsonValueKind.Number
                    ? confidenceEl.GetDouble()
                    : heuristic.ConfidenceScore,
                Data = executionResult
            };
        }
        catch
        {
            return heuristic;
        }
    }

    public async Task<string> BuildFinalAnswerAsync(AgentExecutionContext context, CancellationToken ct)
    {
        var successfulObservations = context.Results.Values
            .Where(x => string.Equals(x.Outcome, "Success", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (successfulObservations.Length == 0)
            return "A reliable answer could not be produced from the available project data.";

        try
        {
            var ai = _aiFactory.GetProvider(AiModel.Gpt41Mini);
            var prompt = _promptBuilder.BuildFinalAnswerPrompt(context.UserInput, successfulObservations);
            var answer = await ai.GenerateAnswerAsync(prompt, ct);
            return string.IsNullOrWhiteSpace(answer)
                ? successfulObservations.Last().Text ?? "A reliable answer could not be produced from the available project data."
                : answer.Trim();
        }
        catch
        {
            return successfulObservations.Last().Text ?? "A reliable answer could not be produced from the available project data.";
        }
    }

    private static AgentStepObservation BuildHeuristicObservation(AgentExecutionStep step, string executionResult)
    {
        try
        {
            using var doc = JsonDocument.Parse(executionResult);
            var root = doc.RootElement;
            var rowCount = root.TryGetProperty("rowCount", out var rowCountEl) && rowCountEl.ValueKind == JsonValueKind.Number
                ? rowCountEl.GetInt32()
                : 0;

            if (rowCount == 0)
            {
                return new AgentStepObservation
                {
                    StepId = step.Id,
                    Outcome = "Empty",
                    Text = "The query returned no rows for this step.",
                    RetryRecommended = true,
                    ReplanRecommended = step.AttemptCount > 0,
                    ConfidenceScore = 0.1,
                    Data = executionResult
                };
            }

            return new AgentStepObservation
            {
                StepId = step.Id,
                Outcome = "Success",
                Text = $"The step returned {rowCount} rows of project data.",
                ConfidenceScore = rowCount > 0 ? 0.8 : 0.1,
                Data = executionResult
            };
        }
        catch
        {
            return new AgentStepObservation
            {
                StepId = step.Id,
                Outcome = "ExecutionFailed",
                Text = "The query result could not be interpreted.",
                RetryRecommended = true,
                ReplanRecommended = true,
                ConfidenceScore = 0.0,
                Data = executionResult
            };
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
