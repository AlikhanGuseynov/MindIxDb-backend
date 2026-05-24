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
        var heuristic = BuildHeuristicObservation(step, executionResult, context.UserInput);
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

    public async Task<string> BuildFinalAnswerAsync(
        AgentExecutionContext context,
        FinalAnswerPresentationContext presentationContext,
        CancellationToken ct)
    {
        var successfulObservations = context.Results.Values
            .Where(x => string.Equals(x.Outcome, "Success", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (successfulObservations.Length == 0)
        {
            return presentationContext.ChartBuildFailed && presentationContext.HasVisibleFallbackArtifact
                ? BuildStructuredArtifactFallbackText(context.UserInput, presentationContext)
                : BuildNoReliableAnswerText(context.UserInput);
        }

        try
        {
            var ai = _aiFactory.GetProvider(AiModel.Gpt41Mini);
            var prompt = _promptBuilder.BuildFinalAnswerPrompt(context.UserInput, successfulObservations, presentationContext);
            var answer = await ai.GenerateAnswerAsync(prompt, ct);
            var finalAnswer = string.IsNullOrWhiteSpace(answer)
                ? successfulObservations.Last().Text ?? BuildNoReliableAnswerText(context.UserInput)
                : answer.Trim();

            if (ShouldUseChartFailureFallback(finalAnswer, presentationContext))
                return BuildStructuredArtifactFallbackText(context.UserInput, presentationContext);

            return ShouldSuppressTabularFinalAnswer(finalAnswer, presentationContext)
                ? BuildStructuredArtifactFallbackText(context.UserInput, presentationContext)
                : finalAnswer;
        }
        catch
        {
            var fallback = successfulObservations.Last().Text ?? BuildNoReliableAnswerText(context.UserInput);
            if (ShouldUseChartFailureFallback(fallback, presentationContext))
                return BuildStructuredArtifactFallbackText(context.UserInput, presentationContext);

            return ShouldSuppressTabularFinalAnswer(fallback, presentationContext)
                ? BuildStructuredArtifactFallbackText(context.UserInput, presentationContext)
                : fallback;
        }
    }

    private static AgentStepObservation BuildHeuristicObservation(AgentExecutionStep step, string executionResult, string userInput)
    {
        var useRussian = ContainsCyrillic(userInput);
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
                    Text = useRussian
                        ? "\u0417\u0430\u043f\u0440\u043e\u0441 \u043d\u0435 \u0432\u0435\u0440\u043d\u0443\u043b \u0441\u0442\u0440\u043e\u043a \u0434\u043b\u044f \u044d\u0442\u043e\u0433\u043e \u0448\u0430\u0433\u0430."
                        : "The query returned no rows for this step.",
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
                Text = useRussian
                    ? $"\u0428\u0430\u0433 \u0432\u0435\u0440\u043d\u0443\u043b {rowCount} \u0441\u0442\u0440\u043e\u043a \u0434\u0430\u043d\u043d\u044b\u0445 \u043f\u0440\u043e\u0435\u043a\u0442\u0430."
                    : $"The step returned {rowCount} rows of project data.",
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
                Text = useRussian
                    ? "\u0420\u0435\u0437\u0443\u043b\u044c\u0442\u0430\u0442 \u0437\u0430\u043f\u0440\u043e\u0441\u0430 \u043d\u0435 \u0443\u0434\u0430\u043b\u043e\u0441\u044c \u0438\u043d\u0442\u0435\u0440\u043f\u0440\u0435\u0442\u0438\u0440\u043e\u0432\u0430\u0442\u044c."
                    : "The query result could not be interpreted.",
                RetryRecommended = true,
                ReplanRecommended = true,
                ConfidenceScore = 0.0,
                Data = executionResult
            };
        }
    }

    private static string BuildNoReliableAnswerText(string userInput)
    {
        return ContainsCyrillic(userInput)
            ? "\u041d\u0435 \u0443\u0434\u0430\u043b\u043e\u0441\u044c \u043f\u043e\u043b\u0443\u0447\u0438\u0442\u044c \u043d\u0430\u0434\u0435\u0436\u043d\u044b\u0439 \u043e\u0442\u0432\u0435\u0442 \u043d\u0430 \u043e\u0441\u043d\u043e\u0432\u0435 \u0434\u043e\u0441\u0442\u0443\u043f\u043d\u044b\u0445 \u0434\u0430\u043d\u043d\u044b\u0445 \u043f\u0440\u043e\u0435\u043a\u0442\u0430."
            : "A reliable answer could not be produced from the available project data.";
    }

    private static bool ShouldSuppressTabularFinalAnswer(
        string answer,
        FinalAnswerPresentationContext presentationContext)
    {
        return presentationContext.HasVisibleStructuredArtifact && LooksLikeMarkdownTable(answer);
    }

    private static bool LooksLikeMarkdownTable(string answer)
    {
        var lines = answer
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToArray();

        var pipeRowCount = lines.Count(line => line.Count(c => c == '|') >= 2);
        if (pipeRowCount >= 2)
            return true;

        if (answer.Count(c => c == '|') >= 6)
            return true;

        return lines.Any(line =>
            line.Contains('|') &&
            line.Contains("---", StringComparison.Ordinal));
    }

    private static string BuildStructuredArtifactFallbackText(
        string userInput,
        FinalAnswerPresentationContext presentationContext)
    {
        var useRussian = ContainsCyrillic(userInput);
        var artifactKind = presentationContext.PrimaryArtifactKind;
        var chartFailureReason = presentationContext.ChartFailureReason;

        if (useRussian)
        {
            if (presentationContext.UserAskedForChart &&
                presentationContext.ChartBuildFailed &&
                presentationContext.HasVisibleFallbackArtifact)
            {
                return string.IsNullOrWhiteSpace(chartFailureReason)
                    ? "\u0413\u0440\u0430\u0444\u0438\u043a \u043d\u0435 \u0443\u0434\u0430\u043b\u043e\u0441\u044c \u043f\u043e\u0441\u0442\u0440\u043e\u0438\u0442\u044c. \u041f\u043e\u0434\u0433\u043e\u0442\u043e\u0432\u043b\u0435\u043d\u043d\u044b\u0435 \u0434\u0430\u043d\u043d\u044b\u0435 \u043f\u043e\u043a\u0430\u0437\u0430\u043d\u044b \u0432 \u0442\u0430\u0431\u043b\u0438\u0446\u0435."
                    : $"\u0413\u0440\u0430\u0444\u0438\u043a \u043d\u0435 \u0443\u0434\u0430\u043b\u043e\u0441\u044c \u043f\u043e\u0441\u0442\u0440\u043e\u0438\u0442\u044c: {ShortenReason(chartFailureReason)}. \u041f\u043e\u0434\u0433\u043e\u0442\u043e\u0432\u043b\u0435\u043d\u043d\u044b\u0435 \u0434\u0430\u043d\u043d\u044b\u0435 \u043f\u043e\u043a\u0430\u0437\u0430\u043d\u044b \u0432 \u0442\u0430\u0431\u043b\u0438\u0446\u0435.";
            }

            return string.Equals(artifactKind, "chart", StringComparison.OrdinalIgnoreCase)
                ? "\u0413\u0440\u0430\u0444\u0438\u043a \u0441 \u0440\u0435\u0437\u0443\u043b\u044c\u0442\u0430\u0442\u043e\u043c \u043f\u043e\u0441\u0442\u0440\u043e\u0435\u043d. \u0420\u0430\u0441\u0447\u0435\u0442 \u0432\u044b\u043f\u043e\u043b\u043d\u0435\u043d \u043f\u043e \u0434\u043e\u0441\u0442\u0443\u043f\u043d\u044b\u043c \u0434\u0430\u043d\u043d\u044b\u043c; \u0434\u0435\u0442\u0430\u043b\u0438 \u043f\u0440\u043e\u043c\u0435\u0436\u0443\u0442\u043e\u0447\u043d\u044b\u0445 \u0448\u0430\u0433\u043e\u0432 \u0434\u043e\u0441\u0442\u0443\u043f\u043d\u044b \u0432 \"\u0428\u0430\u0433\u0430\u0445 \u0430\u043d\u0430\u043b\u0438\u0437\u0430\"."
                : "\u0422\u0430\u0431\u043b\u0438\u0446\u0430 \u0441 \u0440\u0435\u0437\u0443\u043b\u044c\u0442\u0430\u0442\u043e\u043c \u043f\u043e\u0441\u0442\u0440\u043e\u0435\u043d\u0430. \u0420\u0430\u0441\u0447\u0435\u0442 \u0432\u044b\u043f\u043e\u043b\u043d\u0435\u043d \u043f\u043e \u0434\u043e\u0441\u0442\u0443\u043f\u043d\u044b\u043c \u0434\u0430\u043d\u043d\u044b\u043c; \u0434\u0435\u0442\u0430\u043b\u0438 \u043f\u0440\u043e\u043c\u0435\u0436\u0443\u0442\u043e\u0447\u043d\u044b\u0445 \u0448\u0430\u0433\u043e\u0432 \u0434\u043e\u0441\u0442\u0443\u043f\u043d\u044b \u0432 \"\u0428\u0430\u0433\u0430\u0445 \u0430\u043d\u0430\u043b\u0438\u0437\u0430\".";
        }

        if (presentationContext.UserAskedForChart &&
            presentationContext.ChartBuildFailed &&
            presentationContext.HasVisibleFallbackArtifact)
        {
            return string.IsNullOrWhiteSpace(chartFailureReason)
                ? "The chart could not be built. The prepared data is shown in the table."
                : $"The chart could not be built: {ShortenReason(chartFailureReason)}. The prepared data is shown in the table.";
        }

        return string.Equals(artifactKind, "chart", StringComparison.OrdinalIgnoreCase)
            ? "The result chart has been built. The calculation uses the available data; intermediate details are available in Analysis steps."
            : "The result table has been built. The calculation uses the available data; intermediate details are available in Analysis steps.";
    }

    private static bool ShouldUseChartFailureFallback(
        string answer,
        FinalAnswerPresentationContext presentationContext)
    {
        if (!presentationContext.UserAskedForChart ||
            !presentationContext.ChartBuildFailed ||
            !presentationContext.HasVisibleFallbackArtifact)
        {
            return false;
        }

        return string.IsNullOrWhiteSpace(answer) || LooksLikeGenericNoReliableAnswer(answer);
    }

    private static bool LooksLikeGenericNoReliableAnswer(string answer)
    {
        var normalized = answer.Trim().ToLowerInvariant();
        return normalized.Contains("reliable answer could not be produced") ||
               normalized.Contains("\u043d\u0435 \u0443\u0434\u0430\u043b\u043e\u0441\u044c \u043f\u043e\u043b\u0443\u0447\u0438\u0442\u044c \u043d\u0430\u0434\u0435\u0436\u043d\u044b\u0439 \u043e\u0442\u0432\u0435\u0442");
    }

    private static string ShortenReason(string reason)
    {
        var cleaned = reason.Trim().TrimEnd('.', ';');
        return cleaned.Length <= 160 ? cleaned : cleaned[..157] + "...";
    }

    private static bool ContainsCyrillic(string text)
    {
        return text.Any(c => c >= '\u0400' && c <= '\u04FF');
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
