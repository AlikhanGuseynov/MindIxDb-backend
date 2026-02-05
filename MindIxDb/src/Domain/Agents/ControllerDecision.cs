namespace MindixDb.Domain.Agents;

public sealed class ControllerDecision
{
    public ControllerDecisionType Decision { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string? TriggerStepId { get; set; }
    public List<string>? Notes { get; set; }
    public List<PlanOp>? ReplanOps { get; set; }
    public AskUserQuestion? AskUser { get; set; }
    public ControllerStopInfo? Stop { get; set; }
}

public enum ControllerDecisionType
{
    Continue,
    Replan,
    AskUser,
    Stop
}

public sealed class ControllerStopInfo
{
    public FinalCheckStatus Status { get; set; }
    public string? Why { get; set; }
}
