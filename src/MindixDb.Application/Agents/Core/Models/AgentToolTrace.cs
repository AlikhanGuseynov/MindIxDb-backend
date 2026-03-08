namespace MindixDb.Application.Agents.Core.Models;

public class AgentToolTrace
{
    public Guid RunId { get; set; }
    public string StepId { get; set; } = string.Empty;
    public string ToolName { get; set; } = string.Empty;
    public AgentToolCategory Category { get; set; } = AgentToolCategory.Other;
    public DateTime StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public double? DurationMs { get; set; }
    public bool Succeeded { get; set; }
    public string? Error { get; set; }
}
