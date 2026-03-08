namespace MindixDb.Application.Agents.Core;

public class AgentExecutionPlan
{
    public Guid PlanId { get; set; } = Guid.NewGuid();
    public List<AgentExecutionStep> Steps { get; set; } = new();
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
