using System.Text.Json.Serialization;
using MindixDb.Domain.Agents;

namespace MindixDb.Application.Agents;

public sealed class ControllerV2Response
{
    [JsonPropertyName("decision")]
    public string Decision { get; set; } = string.Empty;

    [JsonPropertyName("reason")]
    public string Reason { get; set; } = string.Empty;

    [JsonPropertyName("replanOps")]
    public List<ControllerV2ReplanOp>? ReplanOps { get; set; }

    [JsonPropertyName("askUser")]
    public ControllerV2AskUser? AskUser { get; set; }

    [JsonPropertyName("stop")]
    public ControllerV2Stop? Stop { get; set; }
}

public sealed class ControllerV2ReplanOp
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("triggerStepId")]
    public string? TriggerStepId { get; set; }

    [JsonPropertyName("reason")]
    public string? Reason { get; set; }

    [JsonPropertyName("payload")]
    public ControllerV2PlanOpPayload Payload { get; set; } = new();
}

public sealed class ControllerV2PlanOpPayload
{
    [JsonPropertyName("afterStepId")]
    public string? AfterStepId { get; set; }

    [JsonPropertyName("targetStepId")]
    public string? TargetStepId { get; set; }

    [JsonPropertyName("step")]
    public PlanStep? Step { get; set; }

    [JsonPropertyName("expectedOutput")]
    public string? ExpectedOutput { get; set; }
}

public sealed class ControllerV2AskUser
{
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    [JsonPropertyName("reason")]
    public string Reason { get; set; } = string.Empty;

    [JsonPropertyName("relatedStepId")]
    public string RelatedStepId { get; set; } = string.Empty;

    [JsonPropertyName("options")]
    public List<string>? Options { get; set; }
}

public sealed class ControllerV2Stop
{
    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("why")]
    public string Why { get; set; } = string.Empty;
}
