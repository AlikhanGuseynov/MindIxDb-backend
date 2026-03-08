using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core;

namespace MindixDb.Application.Agents.Abstractions;

public interface IAgentOrchestrator
{
    Task ExecuteAsync(AgentExecutionPlan plan, AgentExecutionContext context, CancellationToken cancellationToken = default);
}
