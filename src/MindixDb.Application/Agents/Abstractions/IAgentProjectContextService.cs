using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Abstractions;

public interface IAgentProjectContextService
{
    Task<AgentProjectContextResult> LoadAsync(long chatId, CancellationToken cancellationToken = default);
}
