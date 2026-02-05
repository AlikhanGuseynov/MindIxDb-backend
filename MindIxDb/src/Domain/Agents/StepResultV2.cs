using System.Text.Json.Serialization;

namespace MindixDb.Domain.Agents;

public sealed class StepResultV2
{
    [JsonPropertyName("stepId")]
    public string? StepId { get; set; }
    [JsonPropertyName("rowCount")]
    public int RowCount { get; set; }

    [JsonPropertyName("schema")]
    public List<StepResultColumnSchema> Schema { get; set; } = new();

    [JsonPropertyName("summaryTables")]
    public List<StepResultSummaryTable>? SummaryTables { get; set; }

    [JsonPropertyName("previewRows")]
    public List<object?[]>? PreviewRows { get; set; }

    [JsonPropertyName("qualityFlags")]
    public List<StepResultQualityFlag> QualityFlags { get; set; } = new();

    [JsonPropertyName("dataVolume")]
    public StepResultDataVolume DataVolume { get; set; }

    [JsonPropertyName("llmPayload")]
    public StepResultLlmPayload? LlmPayload { get; set; }
}

public sealed class StepResultColumnSchema
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;
}

public sealed class StepResultSummaryTable
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("columns")]
    public List<string> Columns { get; set; } = new();

    [JsonPropertyName("rows")]
    public List<object?[]> Rows { get; set; } = new();
}

public sealed class StepResultLlmPayload
{
    [JsonPropertyName("keyFindings")]
    public List<string> KeyFindings { get; set; } = new();

    [JsonPropertyName("metrics")]
    public List<StepResultMetric>? Metrics { get; set; }

    [JsonPropertyName("notes")]
    public List<string>? Notes { get; set; }
}

public sealed class StepResultMetric
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("value")]
    public object? Value { get; set; }
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum StepResultQualityFlag
{
    Empty,
    WeakSignal,
    Ambiguous,
    Error
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum StepResultDataVolume
{
    Small,
    Medium,
    Large
}
