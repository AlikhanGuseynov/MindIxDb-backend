using MindixDb.Application.Agents.Context;

namespace MindixDb.Application.Agents.Abstractions;

public interface IAgentAnswerGenerator
{
    Task<string> GenerateAnswerAsync(
        AgentExecutionContext context,
        CancellationToken cancellationToken);
}
