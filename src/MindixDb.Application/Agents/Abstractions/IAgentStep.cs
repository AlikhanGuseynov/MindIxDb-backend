using MindixDb.Application.Agents.Context;

namespace MindixDb.Application.Agents.Abstractions;

public interface IAgentStep
{
    Task ExecuteAsync(AgentExecutionContext context, CancellationToken cancellationToken = default);
}
