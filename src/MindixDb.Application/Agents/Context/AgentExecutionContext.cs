using System.Text.Json;
using MindixDb.Application.Agents.Core;
using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Context;

public class AgentExecutionContext
{
    public long ChatId { get; set; }
    public long ProjectId { get; set; }
    public long DatabaseId { get; set; }
    public Guid UserId { get; set; }
    public string UserMessage { get; set; } = string.Empty;

    public string? ChatName { get; set; }
    public string? DatabaseType { get; set; }

    public Guid RunId { get; set; }
    public string PlannerMode { get; set; } = string.Empty;
    public string RuntimeMode { get; set; } = "chat-agent";

    public List<AgentTableInfo> AvailableTables { get; set; } = new();
    public List<AgentColumnInfo> AvailableColumns { get; set; } = new();
    public List<string> RelevantTables { get; set; } = new();
    public List<string> RelevantColumns { get; set; } = new();

    public string? DetectedIntent { get; set; }
    public string? GeneratedSql { get; set; }
    public string? ValidatedSql { get; set; }
    public string? QueryResult { get; set; }
    public string? FinalAnswer { get; set; }

    public List<string> GeneratedTables { get; set; } = new();
    public List<string> GeneratedColumns { get; set; } = new();
    public string? SqlGenerationReasoningSummary { get; set; }

    public List<string> ResultColumns { get; set; } = new();
    public int? ResultRowCount { get; set; }
    public bool? ResultTruncated { get; set; }

    public List<AgentStepOutput> StepOutputs { get; } = new();
    public Dictionary<string, AgentStepOutput> StepOutputIndex { get; } = new(StringComparer.OrdinalIgnoreCase);
    public AgentStepOutput? LastStepOutput { get; private set; }

    public List<AgentStepTrace> StepTraces { get; } = new();
    public List<AgentToolTrace> ToolTraces { get; } = new();

    public bool SafetyPolicyApplied { get; set; }
    public int? EffectiveRowLimit { get; set; }
    public int? EffectiveTimeoutSeconds { get; set; }
    public bool BlockedBySafetyPolicy { get; set; }
    public List<string> SafetyWarnings { get; } = new();
    public List<string> SafetyErrors { get; } = new();

    public List<string> Errors { get; } = new();
    public Dictionary<string, object?> Metadata { get; } = new(StringComparer.OrdinalIgnoreCase);

    public void RecordStepOutput(AgentStepOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);

        StepOutputs.Add(output);
        StepOutputIndex[output.StepId] = output;
        LastStepOutput = output;
    }

    public AgentStepOutput? GetStepOutput(string stepId)
    {
        if (string.IsNullOrWhiteSpace(stepId))
            return null;

        return StepOutputIndex.TryGetValue(stepId, out var output) ? output : null;
    }

    public AgentStepOutput? GetLatestOutputByKind(string outputKind)
    {
        if (string.IsNullOrWhiteSpace(outputKind))
            return null;

        return StepOutputs.LastOrDefault(output =>
            string.Equals(output.OutputKind, outputKind, StringComparison.OrdinalIgnoreCase));
    }

    public AgentStepOutput? GetLatestReusableOutput(string? outputKind = null)
    {
        return StepOutputs.LastOrDefault(output =>
            output.IsReusable
            && (string.IsNullOrWhiteSpace(outputKind)
                || string.Equals(output.OutputKind, outputKind, StringComparison.OrdinalIgnoreCase)));
    }

    public static string SerializeStepOutputPayload(object? payload)
    {
        return payload is null ? "{}" : JsonSerializer.Serialize(payload);
    }
}
