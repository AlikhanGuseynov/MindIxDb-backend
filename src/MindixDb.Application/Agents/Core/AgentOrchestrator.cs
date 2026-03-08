using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Core;

public class AgentOrchestrator : IAgentOrchestrator
{
    private readonly ILogger<AgentOrchestrator> _logger;
    private readonly IAgentObservabilityService _observability;
    private readonly IAgentRuntimeSafetyPolicy _runtimeSafetyPolicy;
    private readonly IAgentToolExecutor _toolExecutor;

    public AgentOrchestrator(
        IAgentToolExecutor toolExecutor,
        IAgentObservabilityService observability,
        IAgentRuntimeSafetyPolicy runtimeSafetyPolicy,
        ILogger<AgentOrchestrator> logger)
    {
        _toolExecutor = toolExecutor;
        _observability = observability;
        _runtimeSafetyPolicy = runtimeSafetyPolicy;
        _logger = logger;
    }

    public async Task ExecuteAsync(
        AgentExecutionPlan plan,
        AgentExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(context);

        _logger.LogInformation(
            "Starting agent plan execution. RunId: {RunId}, PlanId: {PlanId}, Steps: {StepCount}, ChatId: {ChatId}",
            context.RunId,
            plan.PlanId,
            plan.Steps.Count,
            context.ChatId);

        foreach (var step in plan.Steps)
        {
            cancellationToken.ThrowIfCancellationRequested();

            step.Status = AgentStepStatus.Running;
            step.StartedAt = DateTime.UtcNow;
            step.Error = null;

            var stepTrace = _observability.RecordStepStarted(context, step);

            _logger.LogInformation(
                "Starting agent step. RunId: {RunId}, PlanId: {PlanId}, StepId: {StepId}, StepType: {StepType}, Tool: {ToolName}",
                context.RunId,
                plan.PlanId,
                step.StepId,
                step.StepType,
                step.ToolName);

            try
            {
                var toolName = step.ToolName
                               ?? throw new InvalidOperationException(
                                   $"Step '{step.StepId}' does not define ToolName.");

                // Keep orchestrator-level safety check (defense-in-depth).
                var effectivePolicy = _runtimeSafetyPolicy.GetEffectivePolicy(context);
                if (!effectivePolicy.AllowedToolNames.Contains(toolName, StringComparer.OrdinalIgnoreCase))
                {
                    context.BlockedBySafetyPolicy = true;
                    var blockedReason = $"Tool '{toolName}' is blocked by safety policy at orchestrator level.";
                    context.SafetyErrors.Add(blockedReason);
                    context.Metadata["safety_policy_blocked"] = true;
                    _observability.RecordSafetyPolicyBlocked(context, effectivePolicy, "orchestrator-step");
                    throw new InvalidOperationException(blockedReason);
                }

                _observability.RecordSafetyPolicyApplied(context, effectivePolicy, "orchestrator-step");

                var executionRequest = new AgentToolExecutionRequest
                {
                    RunId = context.RunId,
                    StepId = step.StepId,
                    ToolName = toolName,
                    StepType = step.StepType,
                    ArgumentsJson = step.ArgumentsJson ?? "{}",
                    Context = context
                };

                var executionResult = await _toolExecutor.ExecuteAsync(executionRequest, cancellationToken);

                if (!executionResult.Succeeded)
                    throw new InvalidOperationException(executionResult.Error ?? $"Tool '{toolName}' failed.");

                context.Metadata[$"step:{step.StepId}:result"] = executionResult.PayloadJson;
                context.Metadata["lastStepId"] = step.StepId;
                context.Metadata["lastStepType"] = step.StepType;
                context.Metadata["lastToolName"] = toolName;
                context.Metadata["lastStepResult"] = executionResult.PayloadJson;

                var output = new AgentStepOutput
                {
                    StepId = step.StepId,
                    StepType = step.StepType,
                    ToolName = toolName,
                    OutputKind = executionResult.OutputKind,
                    PayloadJson = executionResult.PayloadJson,
                    CreatedAt = DateTime.UtcNow,
                    IsReusable = executionResult.OutputKind is AgentOutputKind.Intent
                        or AgentOutputKind.SchemaContext
                        or AgentOutputKind.GeneratedSql
                        or AgentOutputKind.ValidatedSql
                        or AgentOutputKind.QueryResult
                };

                context.RecordStepOutput(output);
                context.Metadata["lastStepOutputKind"] = output.OutputKind;
                context.Metadata["last_tool_duration_ms"] = executionResult.DurationMs;

                _logger.LogInformation(
                    "Agent step output recorded. RunId: {RunId}, StepId: {StepId}, OutputKind: {OutputKind}, IsReusable: {IsReusable}, DurationMs: {DurationMs}",
                    context.RunId,
                    step.StepId,
                    output.OutputKind,
                    output.IsReusable,
                    executionResult.DurationMs);

                step.Status = AgentStepStatus.Completed;
                step.FinishedAt = DateTime.UtcNow;
                _observability.RecordStepCompleted(context, stepTrace, step, output.OutputKind);

                _logger.LogInformation(
                    "Agent step completed. RunId: {RunId}, PlanId: {PlanId}, StepId: {StepId}, StepType: {StepType}",
                    context.RunId,
                    plan.PlanId,
                    step.StepId,
                    step.StepType);
            }
            catch (Exception ex)
            {
                step.Status = AgentStepStatus.Failed;
                step.Error = ex.Message;
                step.FinishedAt = DateTime.UtcNow;

                context.Errors.Add($"Step {step.StepId} failed: {ex.Message}");
                context.Metadata["failedStepId"] = step.StepId;
                context.Metadata["failedStepType"] = step.StepType;
                _observability.RecordStepFailed(context, stepTrace, step, ex.Message);

                _logger.LogError(
                    ex,
                    "Agent step failed. RunId: {RunId}, PlanId: {PlanId}, StepId: {StepId}, StepType: {StepType}",
                    context.RunId,
                    plan.PlanId,
                    step.StepId,
                    step.StepType);

                break;
            }
        }
    }
}
