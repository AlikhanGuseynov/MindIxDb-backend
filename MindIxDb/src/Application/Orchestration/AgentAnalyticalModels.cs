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

    public bool TryTransitionTo(string nextStatus)
    {
        if (!HypothesisStatusPolicy.CanTransition(Status, nextStatus))
            return false;

        Status = HypothesisStatusPolicy.Normalize(nextStatus);
        return true;
    }
}

public static class HypothesisStatusPolicy
{
    public const string Proposed = "Proposed";
    public const string Testing = "Testing";
    public const string Supported = "Supported";
    public const string Weakened = "Weakened";
    public const string Rejected = "Rejected";
    public const string Unresolved = "Unresolved";

    private static readonly HashSet<string> KnownStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        Proposed,
        Testing,
        Supported,
        Weakened,
        Rejected,
        Unresolved
    };

    private static readonly Dictionary<string, string[]> AllowedTransitions = new(StringComparer.OrdinalIgnoreCase)
    {
        [Proposed] = new[] { Testing, Supported, Weakened, Rejected, Unresolved },
        [Testing] = new[] { Supported, Weakened, Rejected, Unresolved },
        [Supported] = new[] { Weakened, Rejected, Unresolved },
        [Weakened] = new[] { Testing, Supported, Rejected, Unresolved },
        [Rejected] = new[] { Testing, Unresolved },
        [Unresolved] = new[] { Testing, Supported, Weakened, Rejected }
    };

    public static bool IsKnown(string status)
    {
        return KnownStatuses.Contains(status);
    }

    public static string Normalize(string status)
    {
        return KnownStatuses.FirstOrDefault(known => string.Equals(known, status, StringComparison.OrdinalIgnoreCase))
               ?? Proposed;
    }

    public static bool CanTransition(string currentStatus, string nextStatus)
    {
        var current = Normalize(currentStatus);
        var next = Normalize(nextStatus);

        if (string.Equals(current, next, StringComparison.OrdinalIgnoreCase))
            return true;

        return AllowedTransitions.TryGetValue(current, out var allowed) &&
               allowed.Any(status => string.Equals(status, next, StringComparison.OrdinalIgnoreCase));
    }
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
    public List<string> ReasonCodes { get; init; } = new();
}

public sealed class NextBestAnalysis
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Description { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public double ExpectedInformationGain { get; set; }
    public double ExpectedUncertaintyReduction { get; set; }
    public double BusinessImpact { get; set; }
    public double EstimatedCost { get; set; }
    public bool DependencyReady { get; set; } = true;
    public double PriorityScore { get; set; }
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
    public List<string> EvidenceIds { get; init; } = new();
    public bool IsEvidenceBackedHighConfidence =>
        string.Equals(Level, ConfidenceLevels.High, StringComparison.OrdinalIgnoreCase) &&
        EvidenceIds.Count > 0 &&
        !ReasonCodes.Contains(ConfidenceReasonCodes.OpenContradiction, StringComparer.OrdinalIgnoreCase) &&
        !ReasonCodes.Contains(ConfidenceReasonCodes.MissingRequiredData, StringComparer.OrdinalIgnoreCase);

    public static ConfidenceAssessment Low(string reason) => new()
    {
        Level = ConfidenceLevels.Low,
        Score = 0.3,
        Reason = reason,
        ReasonCodes = { ConfidenceReasonCodes.NoValidatedEvidence }
    };

    public static ConfidenceAssessment Medium(string reason) => new()
    {
        Level = ConfidenceLevels.Medium,
        Score = 0.6,
        Reason = reason,
        ReasonCodes = { ConfidenceReasonCodes.PartialEvidence }
    };

    public static ConfidenceAssessment High(string reason, IEnumerable<string> evidenceIds) => new()
    {
        Level = ConfidenceLevels.High,
        Score = 0.85,
        Reason = reason,
        ReasonCodes = { ConfidenceReasonCodes.ValidatedEvidence },
        EvidenceIds = evidenceIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList()
    };
}

public static class ConfidenceLevels
{
    public const string Low = "Low";
    public const string Medium = "Medium";
    public const string High = "High";
}

public static class ConfidenceReasonCodes
{
    public const string NoValidatedEvidence = "no_validated_evidence";
    public const string PartialEvidence = "partial_evidence";
    public const string ValidatedEvidence = "validated_evidence";
    public const string DirectMetricEvidence = "direct_metric_evidence";
    public const string RobustnessCheckPassed = "robustness_check_passed";
    public const string OpenContradiction = "open_contradiction";
    public const string MissingRequiredData = "missing_required_data";
    public const string AssumptionRequired = "assumption_required";
    public const string PartialPeriod = "partial_period";
    public const string LowInformationGain = "low_information_gain";
}

public static class UncertaintyReasonCodes
{
    public const string AmbiguousMetric = "ambiguous_metric";
    public const string AmbiguousTimeframe = "ambiguous_timeframe";
    public const string MissingData = "missing_data";
    public const string PartialCoverage = "partial_coverage";
    public const string UnvalidatedFinding = "unvalidated_finding";
    public const string OpenContradiction = "open_contradiction";
    public const string CausalLimit = "causal_limit";
}
