using MindixDb.Application.Agents.Core;
using MindixDb.Application.Agents.Context;

namespace MindixDb.Application.Agents.Core.Models;

public class ChatAgentResult
{
    public Guid RunId { get; set; }
    public Guid? PlanId { get; set; }
    public string? PlannerModeUsed { get; set; }
    public bool FallbackUsed { get; set; }
    public int ExecutedStepCount { get; set; }
    public string? TraceSummary { get; set; }
    public string? FinalAnswer { get; set; }
    public string? GeneratedSql { get; set; }
    public string? ValidatedSql { get; set; }
    public int? ResultRowCount { get; set; }
    public List<string> ResultColumns { get; set; } = new();
    public string? QueryResult { get; set; }
    public AgentExecutionContext Context { get; set; } = new();
    public AgentExecutionPlan Plan { get; set; } = new();
    public List<string> Errors { get; set; } = new();
    public List<string> PlanValidationErrors { get; set; } = new();
    public List<string> PlanValidationWarnings { get; set; } = new();
    public List<AgentStepOutput> StepOutputs { get; set; } = new();
    public AgentStepOutput? LastStepOutput { get; set; }
    public int ReusableOutputCount { get; set; }
    public List<AgentStepTrace> StepTraces { get; set; } = new();
    public List<AgentToolTrace> ToolTraces { get; set; } = new();
    public bool SafetyPolicyApplied { get; set; }
    public int? EffectiveRowLimit { get; set; }
    public int? EffectiveTimeoutSeconds { get; set; }
    public bool BlockedBySafetyPolicy { get; set; }
    public List<string> SafetyWarnings { get; set; } = new();
    public List<string> SafetyErrors { get; set; } = new();
    public AgentRunStatus Status { get; set; }
}
