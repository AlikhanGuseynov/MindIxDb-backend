using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Core;

public class AgentExecutionStep
{
    public string StepId { get; set; } = string.Empty;
    public AgentStepType StepType { get; set; }
    public string? ToolName { get; set; }
    public string? ArgumentsJson { get; set; }
    public List<AgentStepOutputReference> InputReferences { get; set; } = new();
    public AgentStepStatus Status { get; set; } = AgentStepStatus.Pending;
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public string? Error { get; set; }
}
