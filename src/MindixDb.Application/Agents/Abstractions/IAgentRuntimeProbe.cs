using MindixDb.Application.Agents.Core;

namespace MindixDb.Application.Agents.Abstractions;

public interface IAgentRuntimeProbe
{
    Task<AgentRuntimeProbeResult> RunAsync(
        string message,
        long chatId,
        Guid? userId = null,
        CancellationToken cancellationToken = default);
}
