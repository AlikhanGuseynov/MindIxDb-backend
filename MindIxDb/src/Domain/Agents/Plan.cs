namespace MindixDb.Domain.Agents;

public sealed class Plan
{
    public List<PlanStep> Steps { get; set; } = new();
}

public sealed class PlanStep
{
    public string StepId { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Intent { get; set; } = string.Empty;
    public string ExpectedOutput { get; set; } = string.Empty;
    public PlanStepStatus Status { get; set; } = PlanStepStatus.Pending;
    public List<string>? DependsOn { get; set; }
    public DataVolumeHint? DataVolume { get; set; }
}

public enum PlanStepStatus
{
    Pending,
    InProgress,
    Done,
    Skipped,
    Failed
}

public enum DataVolumeHint
{
    Small,
    Medium,
    Large
}
