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
    public List<string> Assumptions { get; init; } = new();
    public List<string> AmbiguityRisks { get; init; } = new();
    public string? ValidationStrategy { get; init; }
    public AgentClarificationPolicy ClarificationPolicy { get; init; } = new();
    public AgentPlanStopCriteria StopCriteria { get; init; } = new();
    public AgentPlanScore Score { get; set; } = new();
    public List<AgentExecutionStep> Steps { get; init; } = new();
}

public sealed class AgentClarificationPolicy
{
    public bool ShouldAskUser { get; init; }
    public string? ClarificationQuestion { get; init; }
    public List<string> HighImpactAmbiguities { get; init; } = new();
    public List<string> SafeAssumptions { get; init; } = new();
}

public sealed class AgentPlanStopCriteria
{
    public string EnoughEvidence { get; init; } = string.Empty;
    public List<string> MustNotAnswerIf { get; init; } = new();
    public List<string> RequiredChecks { get; init; } = new();
}

public sealed class AgentPlanScore
{
    public double Overall { get; set; }
    public double IntentCoverage { get; set; }
    public double DataProfilingCoverage { get; set; }
    public double HypothesisCoverage { get; set; }
    public double EvidenceCoverage { get; set; }
    public double ValidationCoverage { get; set; }
    public double SynthesisCoverage { get; set; }
    public List<string> Strengths { get; init; } = new();
    public List<string> Weaknesses { get; init; } = new();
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
    public int SqlQueryCount { get; set; }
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
    public List<string> Hypotheses { get; init; } = new();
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
    public InvestigationGoal? Goal { get; private set; }
    public BusinessQuestion? Question { get; private set; }
    public List<MetricDefinition> MetricDefinitions { get; } = new();
    public List<Assumption> Assumptions { get; } = new();
    public List<Hypothesis> Hypotheses { get; } = new();
    public List<Evidence> Evidence { get; } = new();
    public List<Finding> Findings { get; } = new();
    public List<Contradiction> Contradictions { get; } = new();
    public List<Uncertainty> RemainingUnknowns { get; } = new();
    public List<NextBestAnalysis> NextBestAnalyses { get; } = new();
    public List<DecisionRecommendation> DecisionRecommendations { get; } = new();

    public void SetInvestigationGoal(string? statement)
    {
        if (string.IsNullOrWhiteSpace(statement))
            return;

        Goal ??= new InvestigationGoal();
        Goal.Statement = statement;
    }

    public void SetBusinessQuestion(string originalQuestion, string? normalizedQuestion)
    {
        if (string.IsNullOrWhiteSpace(normalizedQuestion))
            return;

        Question ??= new BusinessQuestion
        {
            OriginalQuestion = originalQuestion
        };
        Question.NormalizedQuestion = normalizedQuestion;
    }

    public void AddMetricDefinition(string? definition)
    {
        if (string.IsNullOrWhiteSpace(definition) ||
            MetricDefinitions.Any(existing => string.Equals(existing.Formula, definition, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        MetricDefinitions.Add(new MetricDefinition
        {
            Name = "Runtime metric",
            Formula = definition
        });
    }

    public void AddHypothesis(string? statement, string? status)
    {
        if (string.IsNullOrWhiteSpace(statement))
            return;

        var existing = Hypotheses.FirstOrDefault(x => string.Equals(x.Statement, statement, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            if (!string.IsNullOrWhiteSpace(status))
                existing.TryTransitionTo(status);
            return;
        }

        Hypotheses.Add(new Hypothesis
        {
            Statement = statement,
            Status = string.IsNullOrWhiteSpace(status)
                ? HypothesisStatusPolicy.Proposed
                : HypothesisStatusPolicy.Normalize(status)
        });
    }

    public void AddHypotheses(IEnumerable<string> hypotheses, string? status)
    {
        foreach (var hypothesis in hypotheses)
        {
            AddHypothesis(hypothesis, status);
        }
    }

    public void AddEvidence(IEnumerable<string> evidence, string stepId, string? hypothesis)
    {
        foreach (var statement in evidence)
        {
            if (string.IsNullOrWhiteSpace(statement) ||
                Evidence.Any(existing => string.Equals(existing.Statement, statement, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            Evidence.Add(new Evidence
            {
                Statement = statement,
                StepId = stepId,
                HypothesisId = ResolveHypothesisId(hypothesis),
                SourceType = "AgentStepObservation"
            });
        }
    }

    public void AddFindings(IEnumerable<string> findings)
    {
        foreach (var statement in findings)
        {
            if (string.IsNullOrWhiteSpace(statement) ||
                Findings.Any(existing => string.Equals(existing.Statement, statement, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            Findings.Add(new Finding
            {
                Statement = statement
            });
        }
    }

    public void AddAssumptions(IEnumerable<string> assumptions)
    {
        foreach (var statement in assumptions)
        {
            if (string.IsNullOrWhiteSpace(statement) ||
                Assumptions.Any(existing => string.Equals(existing.Statement, statement, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            Assumptions.Add(new Assumption
            {
                Statement = statement
            });
        }
    }

    public void AddContradictions(IEnumerable<string> contradictions)
    {
        foreach (var statement in contradictions)
        {
            if (string.IsNullOrWhiteSpace(statement) ||
                Contradictions.Any(existing => string.Equals(existing.Statement, statement, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            Contradictions.Add(new Contradiction
            {
                Statement = statement
            });
        }
    }

    public void AddRemainingUnknowns(IEnumerable<string> unknowns)
    {
        foreach (var statement in unknowns)
        {
            if (string.IsNullOrWhiteSpace(statement) ||
                RemainingUnknowns.Any(existing => string.Equals(existing.Statement, statement, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            RemainingUnknowns.Add(new Uncertainty
            {
                Statement = statement,
                BlocksHighConfidence = true,
                ReasonCodes = { UncertaintyReasonCodes.UnvalidatedFinding }
            });
        }
    }

    public void AddNextBestAnalysis(string? description)
    {
        if (string.IsNullOrWhiteSpace(description) ||
            NextBestAnalyses.Any(existing => string.Equals(existing.Description, description, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        NextBestAnalyses.Add(new NextBestAnalysis
        {
            Description = description,
            Reason = "Recommended by the latest agent observation",
            ExpectedInformationGain = 0.5,
            ExpectedUncertaintyReduction = 0.5,
            BusinessImpact = 0.5,
            EstimatedCost = 0.5,
            DependencyReady = true,
            PriorityScore = 0.5
        });
    }

    public void AddDecisionRecommendation(string? recommendation)
    {
        if (string.IsNullOrWhiteSpace(recommendation) ||
            DecisionRecommendations.Any(existing => string.Equals(existing.Recommendation, recommendation, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        DecisionRecommendations.Add(new DecisionRecommendation
        {
            Recommendation = recommendation,
            Rationale = "Observation marked the answer as ready"
        });
    }

    private string? ResolveHypothesisId(string? statement)
    {
        if (string.IsNullOrWhiteSpace(statement))
            return null;

        return Hypotheses.FirstOrDefault(x => string.Equals(x.Statement, statement, StringComparison.OrdinalIgnoreCase))?.Id;
    }
}
