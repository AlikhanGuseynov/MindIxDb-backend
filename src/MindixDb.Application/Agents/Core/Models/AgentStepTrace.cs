namespace MindixDb.Application.Agents.Core.Models;

public class AgentStepTrace
{
    public Guid RunId { get; set; }
    public string StepId { get; set; } = string.Empty;
    public AgentStepType StepType { get; set; }
    public string ToolName { get; set; } = string.Empty;
    public AgentStepStatus Status { get; set; } = AgentStepStatus.Pending;
    public DateTime StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public double? DurationMs { get; set; }
    public string? Error { get; set; }
}
