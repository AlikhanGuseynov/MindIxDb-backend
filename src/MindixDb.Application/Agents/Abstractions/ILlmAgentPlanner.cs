using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core;

namespace MindixDb.Application.Agents.Abstractions;

public interface ILlmAgentPlanner
{
    Task<AgentExecutionPlan> BuildPlanAsync(AgentExecutionContext context, CancellationToken cancellationToken = default);
}
