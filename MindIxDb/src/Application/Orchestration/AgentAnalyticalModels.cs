namespace MindIxDb.Application.Orchestration;

public sealed class InvestigationGoal
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Statement { get; set; } = string.Empty;
    public string? DecisionContext { get; set; }
    public string? RequestedOutput { get; set; }
    public List<string> SuccessCriteria { get; init; } = new();
}

public sealed class BusinessQuestion
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string OriginalQuestion { get; set; } = string.Empty;
    public string NormalizedQuestion { get; set; } = string.Empty;
    public string Intent { get; set; } = "analysis";
    public string? Timeframe { get; set; }
    public string? Baseline { get; set; }
    public string? Segment { get; set; }
    public string? Grain { get; set; }
}

public sealed class MetricDefinition
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Formula { get; set; } = string.Empty;
    public string? Grain { get; set; }
    public string? Timeframe { get; set; }
    public string? Baseline { get; set; }
    public List<string> Filters { get; init; } = new();
    public List<string> RequiredFields { get; init; } = new();
    public List<Assumption> Assumptions { get; init; } = new();
}

public sealed class DataProfile
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Scope { get; set; } = string.Empty;
    public string? DateRange { get; set; }
    public long? RowCount { get; set; }
    public List<string> KeyFields { get; init; } = new();
    public List<string> MissingnessFindings { get; init; } = new();
    public List<string> CardinalityFindings { get; init; } = new();
    public List<string> GrainFindings { get; init; } = new();
    public List<string> Caveats { get; init; } = new();
}

public sealed class Hypothesis
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Statement { get; set; } = string.Empty;
    public string Rationale { get; set; } = string.Empty;
    public string Status { get; set; } = "Proposed";
    public double? Priority { get; set; }
    public List<string> ExpectedEvidence { get; init; } = new();
    public List<string> SupportingEvidenceIds { get; init; } = new();
    public List<string> WeakeningEvidenceIds { get; init; } = new();
    public ConfidenceAssessment Confidence { get; set; } = ConfidenceAssessment.Low("Not tested yet");
}

public sealed class Evidence
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Statement { get; set; } = string.Empty;
    public string? HypothesisId { get; set; }
    public string? StepId { get; set; }
    public string? SourceType { get; set; }
    public string? SourceReference { get; set; }
    public string Strength { get; set; } = "Medium";
    public string Direction { get; set; } = "Neutral";
    public List<string> Caveats { get; init; } = new();
}

public sealed class Finding
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Statement { get; set; } = string.Empty;
    public List<string> EvidenceIds { get; init; } = new();
    public List<string> CaveatIds { get; init; } = new();
    public ConfidenceAssessment Confidence { get; set; } = ConfidenceAssessment.Low("No validation yet");
    public bool Validated { get; set; }
}

public sealed class Contradiction
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Statement { get; set; } = string.Empty;
    public List<string> EvidenceIds { get; init; } = new();
    public string Severity { get; set; } = "Medium";
    public string Status { get; set; } = "Open";
    public string? Resolution { get; set; }
}

public sealed class Assumption
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Statement { get; set; } = string.Empty;
    public string Impact { get; set; } = "Medium";
    public string Source { get; set; } = "Agent";
    public bool RequiresUserConfirmation { get; set; }
}

public sealed class Uncertainty
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Statement { get; set; } = string.Empty;
    public string Impact { get; set; } = "Medium";
    public string? ReductionPath { get; set; }
    public bool BlocksHighConfidence { get; set; }
}

public sealed class NextBestAnalysis
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Description { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public double ExpectedInformationGain { get; set; }
    public double BusinessImpact { get; set; }
    public double EstimatedCost { get; set; }
    public string? SuggestedStepType { get; set; }
}

public sealed class DecisionRecommendation
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Recommendation { get; set; } = string.Empty;
    public string Rationale { get; set; } = string.Empty;
    public List<string> FindingIds { get; init; } = new();
    public List<string> Caveats { get; init; } = new();
    public ConfidenceAssessment Confidence { get; set; } = ConfidenceAssessment.Low("Not enough evidence yet");
}

public sealed class ConfidenceAssessment
{
    public string Level { get; set; } = "Low";
    public double? Score { get; set; }
    public string Reason { get; set; } = string.Empty;
    public List<string> ReasonCodes { get; init; } = new();

    public static ConfidenceAssessment Low(string reason) => new()
    {
        Level = "Low",
        Score = 0.3,
        Reason = reason
    };

    public static ConfidenceAssessment Medium(string reason) => new()
    {
        Level = "Medium",
        Score = 0.6,
        Reason = reason
    };

    public static ConfidenceAssessment High(string reason) => new()
    {
        Level = "High",
        Score = 0.85,
        Reason = reason
    };
}

