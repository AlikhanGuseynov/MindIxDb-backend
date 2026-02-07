using System.Text.Json;
using System.Text.Json.Serialization;

namespace MindIxDb.Application.Orchestration;

/// <summary>
/// Result of intent analysis phase — what the user actually wants.
/// </summary>
public sealed class StructuredIntent
{
    [JsonPropertyName("type")]
    public string Type { get; init; } = "data_query";

    [JsonPropertyName("metric")]
    public string? Metric { get; init; }

    [JsonPropertyName("groupBy")]
    public string? GroupBy { get; init; }

    [JsonPropertyName("timePeriod")]
    public string? TimePeriod { get; init; }

    [JsonPropertyName("parameters")]
    public Dictionary<string, JsonElement> Parameters { get; init; } = new();

    [JsonPropertyName("ambiguities")]
    public List<string> Ambiguities { get; init; } = new();

    [JsonPropertyName("confidence")]
    public double Confidence { get; init; } = 1.0;

    [JsonPropertyName("reasoning")]
    public string? Reasoning { get; init; }

    public bool NeedsClarification => Ambiguities.Count > 0 && Confidence < 0.7;
}

/// <summary>
/// Pre-flight check report — what could go wrong before we even run SQL.
/// </summary>
public sealed class PreflightReport
{
    public bool CanProceed { get; init; } = true;
    public List<string> Blockers { get; init; } = new();
    public List<string> Warnings { get; init; } = new();
    public List<string> Suggestions { get; init; } = new();
    public List<EdgeCase> PredictedEdgeCases { get; init; } = new();
    public int EstimatedRowCount { get; init; }
}

/// <summary>
/// Predicted edge case that may occur during execution.
/// </summary>
public sealed class EdgeCase
{
    public string Code { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public EdgeCaseSeverity Severity { get; init; } = EdgeCaseSeverity.Info;
    public string Mitigation { get; init; } = string.Empty;
}

public enum EdgeCaseSeverity
{
    Info,
    Warning,
    Error
}

/// <summary>
/// Validated execution plan ready for step-by-step execution.
/// </summary>
public sealed class ExecutionPlan
{
    public List<PlannedStep> Steps { get; init; } = new();
    public List<string> ValidationErrors { get; init; } = new();
    public bool IsValid => ValidationErrors.Count == 0 && Steps.Count > 0;
}

/// <summary>
/// A single step in the execution plan with dependency tracking.
/// </summary>
public sealed class PlannedStep
{
    public Step Step { get; init; } = null!;
    public List<string> DependsOn { get; init; } = new();
    public bool Skipped { get; set; }
    public string? SkipReason { get; set; }
}

/// <summary>
/// Result of a step execution with additional metadata.
/// </summary>
public sealed class StepExecutionResult
{
    public StepResult? Result { get; init; }
    public bool Success { get; init; }
    public string? Error { get; init; }
    public List<string> Notes { get; init; } = new();
    public TimeSpan Duration { get; init; }
}
