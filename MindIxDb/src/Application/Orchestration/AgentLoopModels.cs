using System.Text.Json;

namespace MindIxDb.Application.Orchestration;

public enum AgentPlanStatus
{
    Active,
    Paused,
    Completed,
    Failed,
    Cancelled
}

public enum AgentPlanStepStatus
{
    Pending,
    Running,
    Success,
    Failed,
    Skipped,
    Blocked
}

public enum DoneCriteriaType
{
    HasSqlResult,
    HasExplanation,
    HasFinalSummary,
    AnsweredUserQuestion,
    UserInputRequired,
    CustomBoolean
}

public enum DoneCriteriaStatus
{
    Pending,
    Satisfied,
    Unsatisfied,
    Blocked
}

public enum AgentStepResultStatus
{
    Success,
    Failed,
    Skipped,
    Blocked
}

public enum ControllerDecisionType
{
    Continue,
    Replan,
    AskUser,
    Stop
}

public enum FinalCheckStatus
{
    Complete,
    Partial,
    Blocked
}

public enum PlanOpType
{
    AddStep,
    ReplaceStep,
    SkipStep,
    UpdateExpectedOutput
}

public enum AskUserMode
{
    Blocking,
    NonBlocking
}

public sealed record AgentGoal(
    string GoalId,
    long ChatId,
    Guid MessageId,
    string UserPrompt,
    string NormalizedObjective,
    DateTime CreatedAtUtc,
    string CreatedBy);

public sealed record AgentDoneCriteria(
    string CriteriaId,
    DoneCriteriaType Type,
    JsonElement? Target,
    bool Required,
    DoneCriteriaStatus Status,
    DateTime? EvaluatedAtUtc,
    IReadOnlyList<string> EvidenceRefs);

public sealed record AgentPlan(
    string PlanId,
    int Version,
    AgentPlanStatus Status,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    IReadOnlyList<string> StepOrder,
    string? ActiveStepId);

public sealed record AgentPlanStep(
    string StepId,
    string Type,
    JsonElement Args,
    JsonElement? ExpectedOutput,
    IReadOnlyList<string> DependsOn,
    AgentPlanStepStatus Status,
    int Attempt,
    DateTime? StartedAtUtc,
    DateTime? FinishedAtUtc,
    string? FailureReason);

public sealed record LlmSafeTableSummary(
    IReadOnlyList<string> Columns,
    IReadOnlyList<object?[]> PreviewRows,
    int PreviewRowsLimit,
    int RowCount,
    bool Truncated,
    object? AggregateSummary,
    object? SamplingManifest);

public sealed record AgentLoopStepResult(
    string StepId,
    string StepType,
    AgentStepResultStatus Status,
    string? TextSummary,
    object? Metrics,
    IReadOnlyList<string> QualityFlags,
    object? LlmPayload,
    object? AuditRef,
    DateTime CreatedAtUtc);

public sealed record PlanHistoryOperation(
    Guid OpId,
    string PlanId,
    string? TriggerStepId,
    PlanOpType OpType,
    string ReasonCode,
    string ReasonText,
    string PayloadJson,
    string AppliedBy,
    DateTime CreatedAtUtc,
    int PlanVersionBefore,
    int PlanVersionAfter);

public sealed record ReplanOperation(
    PlanOpType OpType,
    string StepId,
    string? TargetStepId,
    JsonElement? StepPayload,
    JsonElement? ExpectedOutput,
    string ReasonCode,
    string ReasonText);

public sealed record AskUserPayload(
    string CorrelationId,
    AskUserMode Mode,
    string Question,
    string? Context,
    string? StepId);

public sealed record AgentControllerDecision(
    Guid DecisionId,
    string? StepId,
    ControllerDecisionType Decision,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<ReplanOperation> ReplanOps,
    AskUserPayload? AskUserPayload,
    DateTime CreatedAtUtc,
    string Source);

public sealed record AgentFinalCheckResult(
    Guid CheckId,
    string PlanId,
    FinalCheckStatus Status,
    IReadOnlyList<AgentDoneCriteria> CriteriaResults,
    IReadOnlyList<string> MissingCriteria,
    IReadOnlyList<string> BlockingReasons,
    object EvidenceDigest,
    DateTime CreatedAtUtc,
    decimal CompletenessScore);

public sealed class AgentExecutionState
{
    public AgentGoal Goal { get; set; } = null!;
    public List<AgentDoneCriteria> DoneCriteria { get; set; } = new();
    public AgentPlan Plan { get; set; } = null!;
    public Dictionary<string, AgentPlanStep> Steps { get; set; } = new();
    public Dictionary<string, AgentLoopStepResult> StepResults { get; set; } = new();
    public AskUserPayload? PendingQuestion { get; set; }
    public string? LastCompletedStepId { get; set; }
    public List<string> ResumeInputs { get; set; } = new();
    public DateTime UpdatedAtUtc { get; set; }
}
