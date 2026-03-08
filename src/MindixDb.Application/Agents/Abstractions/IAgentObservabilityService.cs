using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core;
using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Abstractions;

public interface IAgentObservabilityService
{
    AgentRunTrace StartRun(AgentExecutionContext context, string plannerMode, string runtimeMode);
    void RecordPlannerSelection(AgentExecutionContext context, string plannerMode, bool fallbackUsed, string? fallbackReason = null);
    void RecordPlanBuilt(AgentExecutionContext context, AgentExecutionPlan plan, string plannerMode);
    void RecordPlanValidation(AgentExecutionContext context, AgentExecutionPlanValidationResult validation);
    void RecordOrchestrationStarted(AgentExecutionContext context, AgentExecutionPlan plan);
    void RecordOrchestrationCompleted(AgentExecutionContext context, AgentExecutionPlan plan);

    AgentStepTrace RecordStepStarted(AgentExecutionContext context, AgentExecutionStep step);
    void RecordStepCompleted(AgentExecutionContext context, AgentStepTrace trace, AgentExecutionStep step, string outputKind);
    void RecordStepFailed(AgentExecutionContext context, AgentStepTrace trace, AgentExecutionStep step, string error);

    AgentToolTrace RecordToolStarted(AgentExecutionContext context, AgentExecutionStep step, IAgentTool tool);
    void RecordToolCompleted(AgentExecutionContext context, AgentToolTrace trace, IAgentTool tool);
    void RecordToolFailed(AgentExecutionContext context, AgentToolTrace trace, IAgentTool tool, string error);

    void RecordFallback(AgentExecutionContext context, string fromComponent, string toComponent, string reason);
    void RecordLlmAnswerGenerationStarted(AgentExecutionContext context, int promptTokenEstimate);
    void RecordLlmAnswerGenerationSuccess(AgentExecutionContext context, int promptTokenEstimate, double durationMs, bool fallbackUsed);
    void RecordLlmAnswerGenerationFailed(AgentExecutionContext context, int promptTokenEstimate, double durationMs, bool fallbackUsed, string error);

    void RecordSafetyPolicyApplied(AgentExecutionContext context, AgentRuntimeSafetyPolicyResult policyResult, string scope);
    void RecordSafetyPolicyBlocked(AgentExecutionContext context, AgentRuntimeSafetyPolicyResult policyResult, string scope);
    void CompleteRun(AgentExecutionContext context, AgentRunTrace runTrace, AgentRunStatus status);

    string BuildTraceSummary(AgentExecutionContext context, AgentRunTrace? runTrace = null);
}
