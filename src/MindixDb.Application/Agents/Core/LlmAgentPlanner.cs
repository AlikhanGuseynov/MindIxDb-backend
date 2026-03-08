using System.Text.Json;
using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Context;

namespace MindixDb.Application.Agents.Core;

public class LlmAgentPlanner : ILlmAgentPlanner
{
    private static readonly HashSet<AgentStepType> AllowedStepTypes =
    [
        AgentStepType.DetectIntent,
        AgentStepType.FindSchemaContext,
        AgentStepType.GenerateSql,
        AgentStepType.ValidateSql,
        AgentStepType.ExecuteSql,
        AgentStepType.SummarizeResult
    ];

    private readonly IAiProviderFactory _aiProviderFactory;
    private readonly IAgentToolDescriptorProvider _descriptorProvider;
    private readonly IAgentObservabilityService _observability;
    private readonly ILogger<LlmAgentPlanner> _logger;
    private readonly IAgentPlanningPromptBuilder _promptBuilder;

    public LlmAgentPlanner(
        IAiProviderFactory aiProviderFactory,
        IAgentPlanningPromptBuilder promptBuilder,
        IAgentToolDescriptorProvider descriptorProvider,
        IAgentObservabilityService observability,
        ILogger<LlmAgentPlanner> logger)
    {
        _aiProviderFactory = aiProviderFactory;
        _promptBuilder = promptBuilder;
        _descriptorProvider = descriptorProvider;
        _observability = observability;
        _logger = logger;
    }

    public async Task<AgentExecutionPlan> BuildPlanAsync(
        AgentExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        _logger.LogInformation("LLM planner started. RunId: {RunId}, ChatId: {ChatId}", context.RunId, context.ChatId);

        var prompt = _promptBuilder.BuildPrompt(context);
        _logger.LogInformation("LLM planning prompt built. RunId: {RunId}, ChatId: {ChatId}, PromptLength: {PromptLength}", context.RunId, context.ChatId, prompt.Length);

        var allowedToolNames = _descriptorProvider
            .GetDescriptors(enabledOnly: true)
            .Where(descriptor => descriptor.AllowedStepTypes.Any(stepType => AllowedStepTypes.Contains(stepType)))
            .Select(descriptor => descriptor.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        _logger.LogInformation(
            "LLM planner validation catalog prepared. RunId: {RunId}, ChatId: {ChatId}, AllowedToolCount: {AllowedToolCount}",
            context.RunId,
            context.ChatId,
            allowedToolNames.Count);

        var ai = _aiProviderFactory.GetProvider(AiModel.Gpt41Mini);
        var raw = await ai.GenerateAnswerAsync(prompt, cancellationToken);

        AgentExecutionPlan plan;
        try
        {
            plan = ParsePlan(raw, allowedToolNames);
        }
        catch (Exception ex)
        {
            context.Metadata["llm_planner_parse_failed"] = true;
            context.Metadata["llm_planner_parse_error"] = ex.Message;
            _logger.LogWarning(
                ex,
                "LLM planner parse failed. RunId: {RunId}, ChatId: {ChatId}",
                context.RunId,
                context.ChatId);
            throw;
        }

        _logger.LogInformation(
            "LLM planner parsing succeeded. RunId: {RunId}, ChatId: {ChatId}, PlanId: {PlanId}, StepCount: {StepCount}",
            context.RunId,
            context.ChatId,
            plan.PlanId,
            plan.Steps.Count);

        context.Metadata["llmPlannerRaw"] = raw;
        context.Metadata["llm_planner_step_count"] = plan.Steps.Count;
        _observability.RecordPlanBuilt(context, plan, "Llm");

        return plan;
    }

    private AgentExecutionPlan ParsePlan(string raw, HashSet<string> allowedToolNames)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;

            if (!root.TryGetProperty("steps", out var stepsEl) || stepsEl.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException("LLM planner response must contain array property 'steps'.");

            var plan = new AgentExecutionPlan
            {
                PlanId = Guid.NewGuid(),
                CreatedAt = DateTime.UtcNow
            };

            var index = 1;
            foreach (var stepEl in stepsEl.EnumerateArray())
            {
                var step = ParseStep(stepEl, index, allowedToolNames);
                plan.Steps.Add(step);
                index++;
            }

            if (plan.Steps.Count == 0)
                throw new InvalidOperationException("LLM planner returned empty steps array.");

            return plan;
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Failed to parse LLM planner JSON response.");
            throw new InvalidOperationException("LLM planner response is not valid JSON.", ex);
        }
    }

    private static AgentExecutionStep ParseStep(JsonElement stepEl, int index, HashSet<string> allowedToolNames)
    {
        var typeValue = stepEl.TryGetProperty("type", out var typeEl) && typeEl.ValueKind == JsonValueKind.String
            ? typeEl.GetString()
            : null;

        if (string.IsNullOrWhiteSpace(typeValue) || !Enum.TryParse<AgentStepType>(typeValue, true, out var stepType))
            throw new InvalidOperationException($"Unknown or missing step type at index {index}.");

        if (!AllowedStepTypes.Contains(stepType))
            throw new InvalidOperationException($"Step type '{stepType}' is not allowed at index {index}.");

        var toolName = stepEl.TryGetProperty("toolName", out var toolEl) && toolEl.ValueKind == JsonValueKind.String
            ? toolEl.GetString()
            : null;

        if (string.IsNullOrWhiteSpace(toolName) || !allowedToolNames.Contains(toolName))
            throw new InvalidOperationException($"Unknown or missing toolName at index {index}: '{toolName}'.");

        var stepId = stepEl.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
            ? idEl.GetString()
            : null;

        if (string.IsNullOrWhiteSpace(stepId))
            stepId = $"s{index}";

        var argsJson = "{}";
        if (stepEl.TryGetProperty("arguments", out var argsEl))
        {
            argsJson = argsEl.ValueKind == JsonValueKind.Object
                ? argsEl.GetRawText()
                : "{}";
        }

        return new AgentExecutionStep
        {
            StepId = stepId,
            StepType = stepType,
            ToolName = toolName,
            ArgumentsJson = argsJson,
            Status = AgentStepStatus.Pending
        };
    }
}
