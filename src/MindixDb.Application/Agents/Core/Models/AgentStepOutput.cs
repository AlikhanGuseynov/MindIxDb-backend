namespace MindixDb.Application.Agents.Core.Models;

public class AgentStepOutput
{
    public string StepId { get; set; } = string.Empty;
    public AgentStepType StepType { get; set; }
    public string ToolName { get; set; } = string.Empty;
    public string OutputKind { get; set; } = AgentOutputKind.Other;
    public string PayloadJson { get; set; } = "{}";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public bool IsReusable { get; set; } = true;
}
