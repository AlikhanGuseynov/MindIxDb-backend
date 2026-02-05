namespace MindixDb.Domain.Agents;

public sealed class ControllerDecision
{
    public ControllerDecisionType Decision { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string? TriggerStepId { get; set; }
    public List<string>? Notes { get; set; }
}

public enum ControllerDecisionType
{
    Continue,
    Replan,
    AskUser,
    Stop
}
