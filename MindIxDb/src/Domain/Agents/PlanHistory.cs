namespace MindixDb.Domain.Agents;

public sealed class PlanHistory
{
    public List<PlanOp> Ops { get; set; } = new();
}

public sealed class PlanOp
{
    public string OpId { get; set; } = string.Empty;
    public PlanOpType Type { get; set; }
    public string? TriggerStepId { get; set; }
    public string? Reason { get; set; }
    public PlanOpPayload Payload { get; set; } = new();
    public DateTime TimestampUtc { get; set; }
}

public enum PlanOpType
{
    AddStep,
    ReplaceStep,
    SkipStep,
    UpdateExpectedOutput
}

public sealed class PlanOpPayload
{
    public string? AfterStepId { get; set; }
    public string? TargetStepId { get; set; }
    public PlanStep? Step { get; set; }
    public string? ExpectedOutput { get; set; }
}
