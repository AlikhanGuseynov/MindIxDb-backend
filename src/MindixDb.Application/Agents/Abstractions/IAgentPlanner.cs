using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core;

namespace MindixDb.Application.Agents.Abstractions;

public interface IAgentPlanner
{
    Task<AgentExecutionPlan> BuildPlanAsync(AgentExecutionContext context, CancellationToken cancellationToken = default);
}
