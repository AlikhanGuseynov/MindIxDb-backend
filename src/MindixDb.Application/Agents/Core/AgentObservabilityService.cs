using System.Diagnostics;
using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Core;

public class AgentObservabilityService : IAgentObservabilityService
{
    private static readonly ActivitySource ActivitySource = new("MindIxDb.AI");
    private readonly ILogger<AgentObservabilityService> _logger;

    public AgentObservabilityService(ILogger<AgentObservabilityService> logger)
    {
        _logger = logger;
    }

    public AgentRunTrace StartRun(AgentExecutionContext context, string plannerMode, string runtimeMode)
    {
        var runId = context.RunId == Guid.Empty ? Guid.NewGuid() : context.RunId;
        context.RunId = runId;
        context.PlannerMode = plannerMode;
        context.RuntimeMode = runtimeMode;

        context.Metadata["agent_run_id"] = runId;
        context.Metadata["planner_mode_used"] = plannerMode;
        context.Metadata["runtime_mode"] = runtimeMode;

        var trace = new AgentRunTrace
        {
            RunId = runId,
            ChatId = context.ChatId,
            UserId = context.UserId,
            PlannerMode = plannerMode,
            RuntimeMode = runtimeMode,
            StartedAt = DateTime.UtcNow
        };

        context.Metadata["agent_run_trace"] = trace;

        using var activity = ActivitySource.StartActivity("agent.run.start", ActivityKind.Internal);
        activity?.SetTag("agent.run.id", runId.ToString());
        activity?.SetTag("agent.chat.id", context.ChatId);
        activity?.SetTag("agent.planner.mode", plannerMode);

        _logger.LogInformation(
            "Agent run trace started. RunId: {RunId}, ChatId: {ChatId}, PlannerMode: {PlannerMode}, RuntimeMode: {RuntimeMode}",
            runId,
            context.ChatId,
            plannerMode,
            runtimeMode);

        return trace;
    }

    public void RecordPlannerSelection(AgentExecutionContext context, string plannerMode, bool fallbackUsed, string? fallbackReason = null)
    {
        context.PlannerMode = plannerMode;
        context.Metadata["planner_mode_used"] = plannerMode;
        context.Metadata["planner_fallback_used"] = fallbackUsed;
        if (!string.IsNullOrWhiteSpace(fallbackReason))
            context.Metadata["planner_fallback_reason"] = fallbackReason;

        using var activity = ActivitySource.StartActivity("agent.planner.selected", ActivityKind.Internal);
        activity?.SetTag("agent.run.id", context.RunId.ToString());
        activity?.SetTag("planner.mode", plannerMode);
        activity?.SetTag("planner.fallback", fallbackUsed);

        _logger.LogInformation(
            "Agent planner selection traced. RunId: {RunId}, PlannerMode: {PlannerMode}, FallbackUsed: {FallbackUsed}",
            context.RunId,
            plannerMode,
            fallbackUsed);
    }

    public void RecordPlanBuilt(AgentExecutionContext context, AgentExecutionPlan plan, string plannerMode)
    {
        context.Metadata["planner_mode_used"] = plannerMode;
        context.Metadata["planned_step_count"] = plan.Steps.Count;

        using var activity = ActivitySource.StartActivity("agent.plan.built", ActivityKind.Internal);
        activity?.SetTag("agent.run.id", context.RunId.ToString());
        activity?.SetTag("agent.plan.id", plan.PlanId.ToString());
        activity?.SetTag("agent.plan.steps", plan.Steps.Count);

        _logger.LogInformation(
            "Agent plan built traced. RunId: {RunId}, PlanId: {PlanId}, StepCount: {StepCount}, PlannerMode: {PlannerMode}",
            context.RunId,
            plan.PlanId,
            plan.Steps.Count,
            plannerMode);
    }

    public void RecordPlanValidation(AgentExecutionContext context, AgentExecutionPlanValidationResult validation)
    {
        context.Metadata["validated_step_count"] = validation.NormalizedPlan.Steps.Count;
        context.Metadata["plan_validation_warning_count"] = validation.Warnings.Count;
        context.Metadata["plan_validation_error_count"] = validation.Errors.Count;

        using var activity = ActivitySource.StartActivity("agent.plan.validation", ActivityKind.Internal);
        activity?.SetTag("agent.run.id", context.RunId.ToString());
        activity?.SetTag("plan.valid", validation.IsValid);
        activity?.SetTag("plan.errors", validation.Errors.Count);
        activity?.SetTag("plan.warnings", validation.Warnings.Count);

        _logger.LogInformation(
            "Agent plan validation traced. RunId: {RunId}, IsValid: {IsValid}, ErrorCount: {ErrorCount}, WarningCount: {WarningCount}",
            context.RunId,
            validation.IsValid,
            validation.Errors.Count,
            validation.Warnings.Count);
    }

    public void RecordOrchestrationStarted(AgentExecutionContext context, AgentExecutionPlan plan)
    {
        using var activity = ActivitySource.StartActivity("agent.orchestration.start", ActivityKind.Internal);
        activity?.SetTag("agent.run.id", context.RunId.ToString());
        activity?.SetTag("agent.plan.id", plan.PlanId.ToString());
        activity?.SetTag("agent.plan.steps", plan.Steps.Count);

        _logger.LogInformation(
            "Agent orchestration started trace. RunId: {RunId}, PlanId: {PlanId}, StepCount: {StepCount}",
            context.RunId,
            plan.PlanId,
            plan.Steps.Count);
    }

    public void RecordOrchestrationCompleted(AgentExecutionContext context, AgentExecutionPlan plan)
    {
        context.Metadata["executed_step_count"] = plan.Steps.Count(step => step.Status == AgentStepStatus.Completed);

        using var activity = ActivitySource.StartActivity("agent.orchestration.end", ActivityKind.Internal);
        activity?.SetTag("agent.run.id", context.RunId.ToString());
        activity?.SetTag("agent.executed.steps", Convert.ToInt32(context.Metadata["executed_step_count"]));

        _logger.LogInformation(
            "Agent orchestration completed trace. RunId: {RunId}, PlanId: {PlanId}, ExecutedSteps: {ExecutedSteps}",
            context.RunId,
            plan.PlanId,
            context.Metadata["executed_step_count"]);
    }

    public AgentStepTrace RecordStepStarted(AgentExecutionContext context, AgentExecutionStep step)
    {
        var trace = new AgentStepTrace
        {
            RunId = context.RunId,
            StepId = step.StepId,
            StepType = step.StepType,
            ToolName = step.ToolName ?? string.Empty,
            Status = AgentStepStatus.Running,
            StartedAt = DateTime.UtcNow
        };

        context.StepTraces.Add(trace);

        using var activity = ActivitySource.StartActivity("agent.step.start", ActivityKind.Internal);
        activity?.SetTag("agent.run.id", context.RunId.ToString());
        activity?.SetTag("agent.step.id", step.StepId);
        activity?.SetTag("agent.step.type", step.StepType.ToString());

        _logger.LogInformation(
            "Agent step trace started. RunId: {RunId}, StepId: {StepId}, StepType: {StepType}, ToolName: {ToolName}",
            context.RunId,
            step.StepId,
            step.StepType,
            step.ToolName);

        return trace;
    }

    public void RecordStepCompleted(AgentExecutionContext context, AgentStepTrace trace, AgentExecutionStep step, string outputKind)
    {
        trace.Status = AgentStepStatus.Completed;
        trace.FinishedAt = DateTime.UtcNow;
        trace.DurationMs = (trace.FinishedAt.Value - trace.StartedAt).TotalMilliseconds;

        context.Metadata["last_tool_name"] = step.ToolName;
        context.Metadata["last_step_output_kind"] = outputKind;

        using var activity = ActivitySource.StartActivity("agent.step.end", ActivityKind.Internal);
        activity?.SetTag("agent.run.id", context.RunId.ToString());
        activity?.SetTag("agent.step.id", step.StepId);
        activity?.SetTag("agent.step.duration_ms", trace.DurationMs);
        activity?.SetTag("agent.step.output_kind", outputKind);

        _logger.LogInformation(
            "Agent step trace completed. RunId: {RunId}, StepId: {StepId}, DurationMs: {DurationMs}, OutputKind: {OutputKind}",
            context.RunId,
            step.StepId,
            trace.DurationMs,
            outputKind);
    }

    public void RecordStepFailed(AgentExecutionContext context, AgentStepTrace trace, AgentExecutionStep step, string error)
    {
        trace.Status = AgentStepStatus.Failed;
        trace.Error = error;
        trace.FinishedAt = DateTime.UtcNow;
        trace.DurationMs = (trace.FinishedAt.Value - trace.StartedAt).TotalMilliseconds;

        using var activity = ActivitySource.StartActivity("agent.step.failed", ActivityKind.Internal);
        activity?.SetTag("agent.run.id", context.RunId.ToString());
        activity?.SetTag("agent.step.id", step.StepId);
        activity?.SetTag("agent.step.duration_ms", trace.DurationMs);
        activity?.SetTag("agent.step.error", error);

        _logger.LogWarning(
            "Agent step trace failed. RunId: {RunId}, StepId: {StepId}, DurationMs: {DurationMs}, Error: {Error}",
            context.RunId,
            step.StepId,
            trace.DurationMs,
            error);
    }

    public AgentToolTrace RecordToolStarted(AgentExecutionContext context, AgentExecutionStep step, IAgentTool tool)
    {
        var trace = new AgentToolTrace
        {
            RunId = context.RunId,
            StepId = step.StepId,
            ToolName = tool.Name,
            Category = tool.Category,
            StartedAt = DateTime.UtcNow,
            Succeeded = false
        };

        context.ToolTraces.Add(trace);

        context.Metadata["last_tool_name"] = tool.Name;
        context.Metadata["last_tool_category"] = tool.Category.ToString();

        using var activity = ActivitySource.StartActivity("agent.tool.start", ActivityKind.Internal);
        activity?.SetTag("agent.run.id", context.RunId.ToString());
        activity?.SetTag("agent.step.id", step.StepId);
        activity?.SetTag("agent.tool.name", tool.Name);
        activity?.SetTag("agent.tool.category", tool.Category.ToString());

        _logger.LogInformation(
            "Agent tool trace started. RunId: {RunId}, StepId: {StepId}, ToolName: {ToolName}, Category: {Category}",
            context.RunId,
            step.StepId,
            tool.Name,
            tool.Category);

        return trace;
    }

    public void RecordToolCompleted(AgentExecutionContext context, AgentToolTrace trace, IAgentTool tool)
    {
        trace.Succeeded = true;
        trace.FinishedAt = DateTime.UtcNow;
        trace.DurationMs = (trace.FinishedAt.Value - trace.StartedAt).TotalMilliseconds;

        using var activity = ActivitySource.StartActivity("agent.tool.end", ActivityKind.Internal);
        activity?.SetTag("agent.run.id", context.RunId.ToString());
        activity?.SetTag("agent.step.id", trace.StepId);
        activity?.SetTag("agent.tool.name", tool.Name);
        activity?.SetTag("agent.tool.duration_ms", trace.DurationMs);

        _logger.LogInformation(
            "Agent tool trace completed. RunId: {RunId}, StepId: {StepId}, ToolName: {ToolName}, DurationMs: {DurationMs}",
            context.RunId,
            trace.StepId,
            tool.Name,
            trace.DurationMs);
    }

    public void RecordToolFailed(AgentExecutionContext context, AgentToolTrace trace, IAgentTool tool, string error)
    {
        trace.Succeeded = false;
        trace.Error = error;
        trace.FinishedAt = DateTime.UtcNow;
        trace.DurationMs = (trace.FinishedAt.Value - trace.StartedAt).TotalMilliseconds;

        using var activity = ActivitySource.StartActivity("agent.tool.failed", ActivityKind.Internal);
        activity?.SetTag("agent.run.id", context.RunId.ToString());
        activity?.SetTag("agent.step.id", trace.StepId);
        activity?.SetTag("agent.tool.name", tool.Name);
        activity?.SetTag("agent.tool.error", error);

        _logger.LogWarning(
            "Agent tool trace failed. RunId: {RunId}, StepId: {StepId}, ToolName: {ToolName}, Error: {Error}",
            context.RunId,
            trace.StepId,
            tool.Name,
            error);
    }

    public void RecordFallback(AgentExecutionContext context, string fromComponent, string toComponent, string reason)
    {
        context.Metadata["planner_fallback_used"] = true;
        context.Metadata["planner_fallback_from"] = fromComponent;
        context.Metadata["planner_fallback_to"] = toComponent;
        context.Metadata["planner_fallback_reason"] = reason;

        using var activity = ActivitySource.StartActivity("agent.fallback", ActivityKind.Internal);
        activity?.SetTag("agent.run.id", context.RunId.ToString());
        activity?.SetTag("agent.fallback.from", fromComponent);
        activity?.SetTag("agent.fallback.to", toComponent);

        _logger.LogWarning(
            "Agent fallback traced. RunId: {RunId}, From: {FromComponent}, To: {ToComponent}, Reason: {Reason}",
            context.RunId,
            fromComponent,
            toComponent,
            reason);
    }

    public void RecordLlmAnswerGenerationStarted(AgentExecutionContext context, int promptTokenEstimate)
    {
        context.Metadata["llm_answer_generation_started"] = true;
        context.Metadata["llm_answer_prompt_tokens"] = promptTokenEstimate;

        using var activity = ActivitySource.StartActivity("llm_answer_generation_started", ActivityKind.Internal);
        activity?.SetTag("agent.run.id", context.RunId.ToString());
        activity?.SetTag("llm.answer.prompt_tokens", promptTokenEstimate);

        _logger.LogInformation(
            "LLM answer generation started. RunId: {RunId}, PromptTokensEstimate: {PromptTokensEstimate}",
            context.RunId,
            promptTokenEstimate);
    }

    public void RecordLlmAnswerGenerationSuccess(AgentExecutionContext context, int promptTokenEstimate, double durationMs, bool fallbackUsed)
    {
        context.Metadata["llm_answer_generation_success"] = true;
        context.Metadata["llm_answer_prompt_tokens"] = promptTokenEstimate;
        context.Metadata["llm_answer_duration_ms"] = durationMs;
        context.Metadata["llm_answer_fallback_used"] = fallbackUsed;

        using var activity = ActivitySource.StartActivity("llm_answer_generation_success", ActivityKind.Internal);
        activity?.SetTag("agent.run.id", context.RunId.ToString());
        activity?.SetTag("llm.answer.prompt_tokens", promptTokenEstimate);
        activity?.SetTag("llm.answer.duration_ms", durationMs);
        activity?.SetTag("llm.answer.fallback_used", fallbackUsed);

        _logger.LogInformation(
            "LLM answer generation succeeded. RunId: {RunId}, PromptTokensEstimate: {PromptTokensEstimate}, DurationMs: {DurationMs}, FallbackUsed: {FallbackUsed}",
            context.RunId,
            promptTokenEstimate,
            durationMs,
            fallbackUsed);
    }

    public void RecordLlmAnswerGenerationFailed(AgentExecutionContext context, int promptTokenEstimate, double durationMs, bool fallbackUsed, string error)
    {
        context.Metadata["llm_answer_generation_failed"] = true;
        context.Metadata["llm_answer_prompt_tokens"] = promptTokenEstimate;
        context.Metadata["llm_answer_duration_ms"] = durationMs;
        context.Metadata["llm_answer_fallback_used"] = fallbackUsed;
        context.Metadata["llm_answer_error"] = error;

        using var activity = ActivitySource.StartActivity("llm_answer_generation_failed", ActivityKind.Internal);
        activity?.SetTag("agent.run.id", context.RunId.ToString());
        activity?.SetTag("llm.answer.prompt_tokens", promptTokenEstimate);
        activity?.SetTag("llm.answer.duration_ms", durationMs);
        activity?.SetTag("llm.answer.fallback_used", fallbackUsed);
        activity?.SetTag("llm.answer.error", error);

        _logger.LogWarning(
            "LLM answer generation failed. RunId: {RunId}, PromptTokensEstimate: {PromptTokensEstimate}, DurationMs: {DurationMs}, FallbackUsed: {FallbackUsed}, Error: {Error}",
            context.RunId,
            promptTokenEstimate,
            durationMs,
            fallbackUsed,
            error);
    }

    public void RecordSafetyPolicyApplied(AgentExecutionContext context, AgentRuntimeSafetyPolicyResult policyResult, string scope)
    {
        context.Metadata["safety_policy_applied"] = true;

        using var activity = ActivitySource.StartActivity("agent.safety.applied", ActivityKind.Internal);
        activity?.SetTag("agent.run.id", context.RunId.ToString());
        activity?.SetTag("agent.safety.scope", scope);
        activity?.SetTag("agent.safety.max_steps", policyResult.MaxStepCount);
        activity?.SetTag("agent.safety.max_rows", policyResult.EffectiveRowLimit);
        activity?.SetTag("agent.safety.timeout_seconds", policyResult.EffectiveTimeoutSeconds);

        _logger.LogInformation(
            "Safety policy applied. RunId: {RunId}, Scope: {Scope}, MaxSteps: {MaxSteps}, MaxRows: {MaxRows}, TimeoutSeconds: {TimeoutSeconds}, WarningCount: {WarningCount}",
            context.RunId,
            scope,
            policyResult.MaxStepCount,
            policyResult.EffectiveRowLimit,
            policyResult.EffectiveTimeoutSeconds,
            policyResult.Warnings.Count);
    }

    public void RecordSafetyPolicyBlocked(AgentExecutionContext context, AgentRuntimeSafetyPolicyResult policyResult, string scope)
    {
        context.Metadata["safety_policy_blocked"] = true;

        using var activity = ActivitySource.StartActivity("agent.safety.blocked", ActivityKind.Internal);
        activity?.SetTag("agent.run.id", context.RunId.ToString());
        activity?.SetTag("agent.safety.scope", scope);
        activity?.SetTag("agent.safety.error_count", policyResult.Errors.Count);

        _logger.LogWarning(
            "Safety policy blocked execution. RunId: {RunId}, Scope: {Scope}, ErrorCount: {ErrorCount}, Errors: {Errors}",
            context.RunId,
            scope,
            policyResult.Errors.Count,
            string.Join(" | ", policyResult.Errors));
    }

    public void CompleteRun(AgentExecutionContext context, AgentRunTrace runTrace, AgentRunStatus status)
    {
        runTrace.Status = status;
        runTrace.FinishedAt = DateTime.UtcNow;
        runTrace.ErrorCount = context.Errors.Count;
        runTrace.StepCount = context.StepOutputs.Count;
        runTrace.Metadata["executed_step_count"] = context.StepOutputs.Count;
        runTrace.Metadata["tool_trace_count"] = context.ToolTraces.Count;
        runTrace.Metadata["step_trace_count"] = context.StepTraces.Count;

        context.Metadata["final_runtime_status"] = status.ToString();
        context.Metadata["error_count"] = context.Errors.Count;

        using var activity = ActivitySource.StartActivity("agent.run.end", ActivityKind.Internal);
        activity?.SetTag("agent.run.id", runTrace.RunId.ToString());
        activity?.SetTag("agent.run.status", status.ToString());
        activity?.SetTag("agent.run.errors", runTrace.ErrorCount);
        activity?.SetTag("agent.run.steps", runTrace.StepCount);

        _logger.LogInformation(
            "Agent run trace completed. RunId: {RunId}, Status: {Status}, ErrorCount: {ErrorCount}, StepCount: {StepCount}",
            runTrace.RunId,
            status,
            runTrace.ErrorCount,
            runTrace.StepCount);
    }

    public string BuildTraceSummary(AgentExecutionContext context, AgentRunTrace? runTrace = null)
    {
        var fallbackUsed = context.Metadata.TryGetValue("planner_fallback_used", out var value)
            && value is bool boolValue
            && boolValue;

        var plannerMode = context.Metadata.TryGetValue("planner_mode_used", out var plannerModeValue)
            ? plannerModeValue?.ToString() ?? context.PlannerMode
            : context.PlannerMode;

        var status = runTrace?.Status.ToString() ?? context.Metadata.GetValueOrDefault("final_runtime_status")?.ToString() ?? "Unknown";

        return $"run={context.RunId};planner={plannerMode};fallback={fallbackUsed};status={status};steps={context.StepOutputs.Count};tools={context.ToolTraces.Count};errors={context.Errors.Count}";
    }
}
