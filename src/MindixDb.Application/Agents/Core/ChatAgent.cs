using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Core;

public class ChatAgent : IChatAgent
{
    private readonly IAgentExecutionPlanValidator _executionPlanValidator;
    private readonly IAgentObservabilityService _observability;
    private readonly IAgentRuntimeSafetyPolicy _runtimeSafetyPolicy;
    private readonly IAgentOrchestrator _orchestrator;
    private readonly IAgentPlanner _planner;
    private readonly ILogger<ChatAgent> _logger;
    private readonly IConfiguration _configuration;

    public ChatAgent(
        IAgentPlanner planner,
        IAgentOrchestrator orchestrator,
        IAgentExecutionPlanValidator executionPlanValidator,
        IAgentObservabilityService observability,
        IAgentRuntimeSafetyPolicy runtimeSafetyPolicy,
        IConfiguration configuration,
        ILogger<ChatAgent> logger)
    {
        _planner = planner;
        _orchestrator = orchestrator;
        _executionPlanValidator = executionPlanValidator;
        _observability = observability;
        _runtimeSafetyPolicy = runtimeSafetyPolicy;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<ChatAgentResult> RunAsync(
        long chatId,
        string userMessage,
        Guid? userId = null,
        CancellationToken cancellationToken = default)
    {
        var plannerMode = _configuration.GetValue<string>("AgentRuntime:PlannerMode") ?? "RuleBased";

        var context = new AgentExecutionContext
        {
            ChatId = chatId,
            ProjectId = 0,
            DatabaseId = 0,
            UserId = userId ?? Guid.Empty,
            UserMessage = userMessage,
            PlannerMode = plannerMode,
            RuntimeMode = "chat-agent"
        };

        AgentExecutionPlan? plan = null;
        AgentExecutionPlanValidationResult? validation = null;
        var runTrace = _observability.StartRun(context, plannerMode, context.RuntimeMode);

        _logger.LogInformation(
            "ChatAgent run started. RunId: {RunId}, ChatId: {ChatId}, HasUserId: {HasUserId}, MessageLength: {MessageLength}",
            context.RunId,
            chatId,
            userId.HasValue,
            userMessage?.Length ?? 0);

        try
        {
            _observability.RecordPlannerSelection(context, plannerMode, fallbackUsed: false);

            var runtimeSafety = _runtimeSafetyPolicy.GetEffectivePolicy(context);
            ApplySafetyPolicy(context, runtimeSafety);
            _observability.RecordSafetyPolicyApplied(context, runtimeSafety, "run");

            plan = await _planner.BuildPlanAsync(context, cancellationToken);
            _observability.RecordPlanBuilt(context, plan, context.PlannerMode);

            _logger.LogInformation(
                "ChatAgent plan created. RunId: {RunId}, ChatId: {ChatId}, PlanId: {PlanId}, StepCount: {StepCount}",
                context.RunId,
                chatId,
                plan.PlanId,
                plan.Steps.Count);

            _logger.LogInformation(
                "ChatAgent plan validation started. RunId: {RunId}, ChatId: {ChatId}, PlanId: {PlanId}",
                context.RunId,
                chatId,
                plan.PlanId);

            validation = _executionPlanValidator.Validate(plan, context);

            context.Metadata["plan_validation_mode"] = "strict-runtime";
            context.Metadata["plan_validation_errors"] = validation.Errors;
            context.Metadata["plan_validation_warnings"] = validation.Warnings;
            context.Metadata["validated_step_count"] = validation.NormalizedPlan.Steps.Count;

            if (!validation.IsValid)
            {
                context.Errors.AddRange(validation.Errors);

                _logger.LogWarning(
                    "ChatAgent plan validation failed. RunId: {RunId}, ChatId: {ChatId}, PlanId: {PlanId}, ErrorCount: {ErrorCount}",
                    context.RunId,
                    chatId,
                    plan.PlanId,
                    validation.Errors.Count);

                _observability.CompleteRun(context, runTrace, AgentRunStatus.Failed);
                return BuildResult(validation.NormalizedPlan, context, AgentRunStatus.Failed, validation, runTrace, _observability);
            }

            if (validation.Warnings.Count > 0)
            {
                _logger.LogWarning(
                    "ChatAgent plan validation warnings. RunId: {RunId}, ChatId: {ChatId}, PlanId: {PlanId}, WarningCount: {WarningCount}",
                    context.RunId,
                    chatId,
                    plan.PlanId,
                    validation.Warnings.Count);
            }
            else
            {
                _logger.LogInformation(
                    "ChatAgent plan validation succeeded. RunId: {RunId}, ChatId: {ChatId}, PlanId: {PlanId}, StepCount: {StepCount}",
                    context.RunId,
                    chatId,
                    plan.PlanId,
                    validation.NormalizedPlan.Steps.Count);
            }

            plan = validation.NormalizedPlan;

            var planSafety = _runtimeSafetyPolicy.EvaluatePlan(context, plan);
            ApplySafetyPolicy(context, planSafety);
            if (!planSafety.IsAllowed)
            {
                context.BlockedBySafetyPolicy = true;
                context.SafetyErrors.AddRange(planSafety.Errors);
                context.Errors.AddRange(planSafety.Errors);
                context.Metadata["safety_policy_blocked"] = true;
                _observability.RecordSafetyPolicyBlocked(context, planSafety, "plan");
                _observability.CompleteRun(context, runTrace, AgentRunStatus.Failed);
                return BuildResult(plan, context, AgentRunStatus.Failed, validation, runTrace, _observability);
            }

            _observability.RecordOrchestrationStarted(context, plan);
            await _orchestrator.ExecuteAsync(plan, context, cancellationToken);
            _observability.RecordOrchestrationCompleted(context, plan);

            var status = ResolveStatus(context);
            _observability.CompleteRun(context, runTrace, status);

            var result = BuildResult(plan, context, status, validation, runTrace, _observability);

            _logger.LogInformation(
                "ChatAgent run completed. RunId: {RunId}, ChatId: {ChatId}, PlanId: {PlanId}, Status: {Status}, ErrorCount: {ErrorCount}, FinalAnswerLength: {FinalAnswerLength}",
                context.RunId,
                chatId,
                result.PlanId,
                result.Status,
                result.Errors.Count,
                result.FinalAnswer?.Length ?? 0);

            return result;
        }
        catch (Exception ex)
        {
            context.Errors.Add($"ChatAgent fatal error: {ex.Message}");

            _logger.LogError(
                ex,
                "ChatAgent run failed. RunId: {RunId}, ChatId: {ChatId}, PlanId: {PlanId}",
                context.RunId,
                chatId,
                plan?.PlanId);

            _observability.CompleteRun(context, runTrace, AgentRunStatus.Failed);

            var failedResult = BuildResult(plan, context, AgentRunStatus.Failed, validation, runTrace, _observability);

            _logger.LogInformation(
                "ChatAgent failure result returned. RunId: {RunId}, ChatId: {ChatId}, ErrorCount: {ErrorCount}",
                context.RunId,
                chatId,
                failedResult.Errors.Count);

            return failedResult;
        }
    }

    private static ChatAgentResult BuildResult(
        AgentExecutionPlan? plan,
        AgentExecutionContext context,
        AgentRunStatus status,
        AgentExecutionPlanValidationResult? validation,
        AgentRunTrace runTrace,
        IAgentObservabilityService observability)
    {
        var effectivePlan = plan ?? new AgentExecutionPlan();
        var fallbackUsed = context.Metadata.TryGetValue("planner_fallback_used", out var fallbackObj)
                           && fallbackObj is bool fallbackBool
                           && fallbackBool;

        return new ChatAgentResult
        {
            RunId = context.RunId,
            PlanId = effectivePlan.PlanId,
            PlannerModeUsed = context.PlannerMode,
            FallbackUsed = fallbackUsed,
            ExecutedStepCount = effectivePlan.Steps.Count(step => step.Status == AgentStepStatus.Completed),
            TraceSummary = observability.BuildTraceSummary(context, runTrace),
            FinalAnswer = context.FinalAnswer,
            GeneratedSql = context.GeneratedSql,
            ValidatedSql = context.ValidatedSql,
            ResultRowCount = context.ResultRowCount,
            ResultColumns = context.ResultColumns.ToList(),
            QueryResult = context.QueryResult,
            Context = context,
            Plan = effectivePlan,
            Errors = context.Errors.ToList(),
            PlanValidationErrors = validation?.Errors.ToList() ?? new List<string>(),
            PlanValidationWarnings = validation?.Warnings.ToList() ?? new List<string>(),
            StepOutputs = context.StepOutputs.ToList(),
            LastStepOutput = context.LastStepOutput,
            ReusableOutputCount = context.StepOutputs.Count(output => output.IsReusable),
            StepTraces = context.StepTraces.ToList(),
            ToolTraces = context.ToolTraces.ToList(),
            SafetyPolicyApplied = context.SafetyPolicyApplied,
            EffectiveRowLimit = context.EffectiveRowLimit,
            EffectiveTimeoutSeconds = context.EffectiveTimeoutSeconds,
            BlockedBySafetyPolicy = context.BlockedBySafetyPolicy,
            SafetyWarnings = context.SafetyWarnings.ToList(),
            SafetyErrors = context.SafetyErrors.ToList(),
            Status = status
        };
    }

    private static void ApplySafetyPolicy(AgentExecutionContext context, AgentRuntimeSafetyPolicyResult policy)
    {
        context.SafetyPolicyApplied = true;
        context.EffectiveRowLimit = policy.EffectiveRowLimit;
        context.EffectiveTimeoutSeconds = policy.EffectiveTimeoutSeconds;

        foreach (var warning in policy.Warnings)
            context.SafetyWarnings.Add(warning);

        context.Metadata["safety_max_step_count"] = policy.MaxStepCount;
        context.Metadata["safety_max_result_rows"] = policy.EffectiveRowLimit;
        context.Metadata["safety_timeout_seconds"] = policy.EffectiveTimeoutSeconds;
        context.Metadata["safety_allowed_tool_count"] = policy.AllowedToolNames.Count;
    }

    private static AgentRunStatus ResolveStatus(AgentExecutionContext context)
    {
        if (context.Errors.Count == 0)
            return AgentRunStatus.Succeeded;

        if (!string.IsNullOrWhiteSpace(context.FinalAnswer) || !string.IsNullOrWhiteSpace(context.QueryResult))
            return AgentRunStatus.Partial;

        return AgentRunStatus.Failed;
    }
}
