using MindIxDb.Application.Orchestration;

public interface IAgentPlanner
{
    Task<AgentExecutionPlan> CreateInitialPlanAsync(AgentExecutionContext context, CancellationToken ct);
    Task<AgentExecutionPlan> RefinePlanAsync(AgentExecutionContext context, string reason, CancellationToken ct);
}
