using MindixDb.Application.Agents.Context;

namespace MindixDb.Application.Agents.Core.Models;

public class AgentToolExecutionRequest
{
    public Guid RunId { get; set; }
    public string StepId { get; set; } = string.Empty;
    public string ToolName { get; set; } = string.Empty;
    public AgentStepType StepType { get; set; }
    public string ArgumentsJson { get; set; } = "{}";
    public AgentExecutionContext Context { get; set; } = new();
}
