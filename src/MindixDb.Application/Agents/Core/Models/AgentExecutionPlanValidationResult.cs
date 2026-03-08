using MindixDb.Application.Agents.Core;

namespace MindixDb.Application.Agents.Core.Models;

public class AgentExecutionPlanValidationResult
{
    public bool IsValid { get; set; }
    public List<string> Errors { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public AgentExecutionPlan NormalizedPlan { get; set; } = new();
}
