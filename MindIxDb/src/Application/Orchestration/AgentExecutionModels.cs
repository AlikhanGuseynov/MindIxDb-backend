using System.Text.Json;

namespace MindIxDb.Application.Orchestration;

public sealed class AgentExecutionContext
{
    public long ChatId { get; init; }
    public Guid MessageId { get; init; }
    public long ProjectId { get; init; }
    public long DatabaseId { get; init; }
    public Guid UserId { get; init; }
    public string UserInput { get; init; } = string.Empty;
    public int DefaultRowLimit { get; init; } = 200;
    public AgentExecutionPlan? Plan { get; set; }
    public List<AgentExecutionPlan> PlanHistory { get; } = new();
    public AgentRunState RunState { get; } = new();
    public Dictionary<string, AgentStepObservation> Results { get; } = new();
    public Dictionary<string, AgentDatasetDescriptor> ResultDatasets { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, object?> Artifacts { get; } = new();
    public AgentInvestigationState Investigation { get; } = new();
    public string? FinalAnswer { get; set; }
}

public sealed class AgentExecutionPlan
{
    public string Version { get; init; } = "1.0";
    public string Summary { get; init; } = string.Empty;
    public int Revision { get; init; } = 1;
    public DateTime CreatedAtUtc { get; init; } = DateTime.UtcNow;
    public DateTime? UpdatedAtUtc { get; set; }
    public AiModel PlannerModel { get; init; } = AiModel.Gpt41Mini;
    public string Status { get; set; } = "Planned";
    public string? InvestigationGoal { get; init; }
    public string? BusinessQuestion { get; init; }
    public string? MetricDefinition { get; init; }
    public List<AgentExecutionStep> Steps { get; init; } = new();
}

public sealed class AgentExecutionStep
{
    public string Id { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public string Goal { get; init; } = string.Empty;
    public List<string> DependsOn { get; init; } = new();
    public JsonElement? Args { get; init; }
    public string Status { get; set; } = "Pending";
    public int AttemptCount { get; set; }
    public string ToolKind { get; init; } = "SqlExecution";
    public Dictionary<string, string?> Metadata { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public string? LastObservationId { get; set; }
}

public sealed class AgentRunState
{
    public int IterationCount { get; set; }
    public string? CurrentStepId { get; set; }
    public int RecoverableFailureCount { get; set; }
    public string CompletionStatus { get; set; } = "Running";
    public string? StopReason { get; set; }
    public bool ShouldReplan { get; set; }
    public double? ConfidenceScore { get; set; }
}

public sealed record AgentToolRequest(
    string StepId,
    string Tool,
    string Sql,
    int RowLimit,
    int AttemptNumber,
    IReadOnlyDictionary<string, string?> Metadata);

public sealed class AgentStepObservation
{
    public string ObservationId { get; init; } = Guid.NewGuid().ToString("N");
    public string StepId { get; init; } = string.Empty;
    public string Outcome { get; init; } = "Success";
    public string? Text { get; init; }
    public object? Data { get; init; }
    public string? Hypothesis { get; init; }
    public string? HypothesisStatus { get; init; }
    public List<string> Findings { get; init; } = new();
    public List<string> Evidence { get; init; } = new();
    public List<string> Assumptions { get; init; } = new();
    public List<string> Contradictions { get; init; } = new();
    public List<string> RemainingUnknowns { get; init; } = new();
    public string? NextBestAction { get; init; }
    public bool RetryRecommended { get; init; }
    public bool ReplanRecommended { get; init; }
    public bool NeedsClarification { get; init; }
    public string? ClarificationQuestion { get; init; }
    public bool AnswerReady { get; init; }
    public double? InformationGain { get; init; }
    public double? ConfidenceDelta { get; init; }
    public double? ContradictionRisk { get; init; }
    public double? ConfidenceScore { get; init; }
    public DateTime OccurredAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed record AgentObservationDecision(
    string Action,
    string? Detail = null,
    bool Finish = false,
    bool Retry = false,
    bool Replan = false);

public sealed record AgentRunOutcome(bool Success, string? FinalAnswer, string? ErrorMessage = null);

public sealed class AgentInvestigationState
{
    public string? InvestigationGoal { get; set; }
    public string? BusinessQuestion { get; set; }
    public List<string> MetricDefinitions { get; } = new();
    public List<string> Assumptions { get; } = new();
    public List<string> Hypotheses { get; } = new();
    public List<string> Evidence { get; } = new();
    public List<string> Findings { get; } = new();
    public List<string> Contradictions { get; } = new();
    public List<string> RemainingUnknowns { get; } = new();
    public List<string> NextBestAnalyses { get; } = new();
    public List<string> DecisionRecommendations { get; } = new();
}
