using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Core;

public class AgentExecutionPlanValidator : IAgentExecutionPlanValidator
{
    private readonly ILogger<AgentExecutionPlanValidator> _logger;
    private readonly IAgentObservabilityService _observability;
    private readonly AgentToolRegistry _toolRegistry;

    public AgentExecutionPlanValidator(
        AgentToolRegistry toolRegistry,
        IAgentObservabilityService observability,
        ILogger<AgentExecutionPlanValidator> logger)
    {
        _toolRegistry = toolRegistry;
        _observability = observability;
        _logger = logger;
    }

    public AgentExecutionPlanValidationResult Validate(AgentExecutionPlan? plan, AgentExecutionContext? context = null)
    {
        _logger.LogInformation("Agent execution plan validation started. RunId: {RunId}", context?.RunId);

        var result = new AgentExecutionPlanValidationResult
        {
            IsValid = false,
            NormalizedPlan = new AgentExecutionPlan
            {
                PlanId = plan?.PlanId ?? Guid.NewGuid(),
                CreatedAt = plan?.CreatedAt ?? DateTime.UtcNow,
                Steps = new List<AgentExecutionStep>()
            }
        };

        if (plan is null)
        {
            result.Errors.Add("Plan is null.");
            LogResult(result);
            context?.Errors.AddRange(result.Errors);
            if (context is not null)
                _observability.RecordPlanValidation(context, result);
            return result;
        }

        if (plan.Steps is null || plan.Steps.Count == 0)
        {
            result.Errors.Add("Plan must contain at least one step.");
            LogResult(result);
            context?.Errors.AddRange(result.Errors);
            if (context is not null)
                _observability.RecordPlanValidation(context, result);
            return result;
        }

        var seenStepIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var index = 0; index < plan.Steps.Count; index++)
        {
            var originalStep = plan.Steps[index];
            var normalizedStep = NormalizeStep(originalStep, index + 1, result.Warnings);
            result.NormalizedPlan.Steps.Add(normalizedStep);

            if (string.IsNullOrWhiteSpace(normalizedStep.StepId))
            {
                result.Errors.Add($"Step at index {index + 1} has empty StepId after normalization.");
                continue;
            }

            if (!seenStepIds.Add(normalizedStep.StepId))
                result.Errors.Add($"Duplicate StepId '{normalizedStep.StepId}' is not allowed.");

            if (!Enum.IsDefined(normalizedStep.StepType))
            {
                result.Errors.Add($"Step '{normalizedStep.StepId}' has invalid StepType '{normalizedStep.StepType}'.");
                continue;
            }

            if (normalizedStep.Status != AgentStepStatus.Pending)
                result.Errors.Add($"Step '{normalizedStep.StepId}' status must be Pending before execution.");

            if (string.IsNullOrWhiteSpace(normalizedStep.ToolName))
            {
                result.Errors.Add($"Step '{normalizedStep.StepId}' has empty ToolName.");
                continue;
            }

            IAgentTool tool;
            try
            {
                tool = _toolRegistry.Resolve(normalizedStep.ToolName);
            }
            catch (Exception)
            {
                result.Errors.Add($"Step '{normalizedStep.StepId}' references unknown tool '{normalizedStep.ToolName}'.");
                _logger.LogWarning(
                    "Plan validation found unknown tool. RunId: {RunId}, StepId: {StepId}, ToolName: {ToolName}",
                    context?.RunId,
                    normalizedStep.StepId,
                    normalizedStep.ToolName);
                continue;
            }

            if (!tool.IsEnabled)
                result.Errors.Add($"Step '{normalizedStep.StepId}' uses disabled tool '{tool.Name}'.");

            if (!tool.AllowedStepTypes.Contains(normalizedStep.StepType))
            {
                result.Errors.Add(
                    $"Step '{normalizedStep.StepId}' type '{normalizedStep.StepType}' is not allowed for tool '{tool.Name}'.");

                _logger.LogWarning(
                    "Plan validation type/tool mismatch. RunId: {RunId}, StepId: {StepId}, StepType: {StepType}, ToolName: {ToolName}",
                    context?.RunId,
                    normalizedStep.StepId,
                    normalizedStep.StepType,
                    tool.Name);
            }
        }

        ValidateOrdering(result.NormalizedPlan.Steps, result.Errors, context?.RunId, _logger);
        ValidateInputReferences(result.NormalizedPlan.Steps, result.Errors, context?.RunId);

        result.IsValid = result.Errors.Count == 0;

        LogResult(result);

        if (context is not null)
            _observability.RecordPlanValidation(context, result);

        return result;
    }

    private static AgentExecutionStep NormalizeStep(AgentExecutionStep? source, int index, List<string> warnings)
    {
        if (source is null)
        {
            warnings.Add($"Null step found at index {index}; placeholder step generated.");
            return new AgentExecutionStep
            {
                StepId = $"s{index}",
                StepType = AgentStepType.DetectIntent,
                ToolName = "detect_intent",
                ArgumentsJson = "{}",
                InputReferences = new List<AgentStepOutputReference>(),
                Status = AgentStepStatus.Pending
            };
        }

        var stepId = string.IsNullOrWhiteSpace(source.StepId) ? $"s{index}" : source.StepId.Trim();
        if (string.IsNullOrWhiteSpace(source.StepId))
            warnings.Add($"Step at index {index} had missing StepId; generated '{stepId}'.");

        var toolName = source.ToolName?.Trim();
        if (!string.Equals(source.ToolName, toolName, StringComparison.Ordinal))
            warnings.Add($"Step '{stepId}' ToolName was trimmed during normalization.");

        var refs = source.InputReferences ?? new List<AgentStepOutputReference>();

        return new AgentExecutionStep
        {
            StepId = stepId,
            StepType = source.StepType,
            ToolName = toolName,
            ArgumentsJson = string.IsNullOrWhiteSpace(source.ArgumentsJson) ? "{}" : source.ArgumentsJson,
            InputReferences = refs
                .Where(reference => reference is not null)
                .Select(reference => new AgentStepOutputReference
                {
                    SourceStepId = reference.SourceStepId?.Trim() ?? string.Empty,
                    SourceOutputKind = string.IsNullOrWhiteSpace(reference.SourceOutputKind)
                        ? AgentOutputKind.Other
                        : reference.SourceOutputKind.Trim(),
                    Purpose = reference.Purpose?.Trim() ?? string.Empty,
                    IsRequired = reference.IsRequired
                })
                .ToList(),
            Status = AgentStepStatus.Pending,
            StartedAt = null,
            FinishedAt = null,
            Error = null
        };
    }

    private static void ValidateOrdering(IReadOnlyList<AgentExecutionStep> steps, List<string> errors, Guid? runId, ILogger logger)
    {
        var indexByType = new Dictionary<AgentStepType, int>();

        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];

            if (!indexByType.TryAdd(step.StepType, i))
                errors.Add($"Repeated step type '{step.StepType}' is not supported in current runtime.");
        }

        static bool AppearsBefore(Dictionary<AgentStepType, int> map, AgentStepType first, AgentStepType second)
        {
            return map.TryGetValue(first, out var a) && map.TryGetValue(second, out var b) && a < b;
        }

        if (indexByType.ContainsKey(AgentStepType.GenerateSql) && !AppearsBefore(indexByType, AgentStepType.FindSchemaContext, AgentStepType.GenerateSql))
        {
            errors.Add("GenerateSql must appear after FindSchemaContext.");
            logger.LogWarning("Plan ordering invalid. RunId: {RunId}, Reason: GenerateSql before FindSchemaContext", runId);
        }

        if (indexByType.ContainsKey(AgentStepType.ValidateSql) && !AppearsBefore(indexByType, AgentStepType.GenerateSql, AgentStepType.ValidateSql))
        {
            errors.Add("ValidateSql must appear after GenerateSql.");
            logger.LogWarning("Plan ordering invalid. RunId: {RunId}, Reason: ValidateSql before GenerateSql", runId);
        }

        if (indexByType.ContainsKey(AgentStepType.ExecuteSql) && !AppearsBefore(indexByType, AgentStepType.ValidateSql, AgentStepType.ExecuteSql))
        {
            errors.Add("ExecuteSql must appear after ValidateSql.");
            logger.LogWarning("Plan ordering invalid. RunId: {RunId}, Reason: ExecuteSql before ValidateSql", runId);
        }

        if (!indexByType.TryGetValue(AgentStepType.SummarizeResult, out var summarizeIndex))
            return;

        if (summarizeIndex == 0)
        {
            errors.Add("SummarizeResult must not be the first step.");
            logger.LogWarning("Plan ordering invalid. RunId: {RunId}, Reason: SummarizeResult first", runId);
        }

        var hasOperationalBefore = steps.Take(summarizeIndex).Any(step =>
            step.StepType is AgentStepType.DetectIntent
                or AgentStepType.FindSchemaContext
                or AgentStepType.GenerateSql
                or AgentStepType.ValidateSql
                or AgentStepType.ExecuteSql);

        if (hasOperationalBefore)
            return;

        errors.Add("SummarizeResult must have at least one operational step before it.");
        logger.LogWarning("Plan ordering invalid. RunId: {RunId}, Reason: no operational steps before summarize", runId);
    }

    private void ValidateInputReferences(IReadOnlyList<AgentExecutionStep> steps, List<string> errors, Guid? runId)
    {
        var indexById = steps
            .Select((step, index) => new { step.StepId, Index = index })
            .ToDictionary(entry => entry.StepId, entry => entry.Index, StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            if (step.InputReferences.Count == 0)
                continue;

            foreach (var reference in step.InputReferences)
            {
                if (string.IsNullOrWhiteSpace(reference.SourceStepId))
                {
                    errors.Add($"Step '{step.StepId}' contains input reference with empty SourceStepId.");
                    _logger.LogWarning(
                        "Invalid input reference: empty source. RunId: {RunId}, StepId: {StepId}",
                        runId,
                        step.StepId);
                    continue;
                }

                if (!indexById.TryGetValue(reference.SourceStepId, out var sourceIndex))
                {
                    errors.Add($"Step '{step.StepId}' references unknown source step '{reference.SourceStepId}'.");
                    _logger.LogWarning(
                        "Invalid input reference: unknown source step. RunId: {RunId}, StepId: {StepId}, SourceStepId: {SourceStepId}",
                        runId,
                        step.StepId,
                        reference.SourceStepId);
                    continue;
                }

                if (sourceIndex < i)
                    continue;

                errors.Add($"Step '{step.StepId}' has forward/non-prior input reference to '{reference.SourceStepId}'.");
                _logger.LogWarning(
                    "Invalid input reference: forward reference. RunId: {RunId}, StepId: {StepId}, SourceStepId: {SourceStepId}",
                    runId,
                    step.StepId,
                    reference.SourceStepId);
            }
        }
    }

    private void LogResult(AgentExecutionPlanValidationResult result)
    {
        if (result.IsValid)
        {
            _logger.LogInformation(
                "Agent execution plan validation succeeded. StepCount: {StepCount}, WarningCount: {WarningCount}",
                result.NormalizedPlan.Steps.Count,
                result.Warnings.Count);
            return;
        }

        _logger.LogWarning(
            "Agent execution plan validation failed. ErrorCount: {ErrorCount}, WarningCount: {WarningCount}, Errors: {Errors}",
            result.Errors.Count,
            result.Warnings.Count,
            string.Join(" | ", result.Errors));
    }
}
